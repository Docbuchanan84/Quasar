using Quasar.Server.Notifications;
using Quasar.Server.Persistence;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record SpawnVesselResponse(UniverseSessionStatus Status, SpawnedVesselResult Spawned);

public sealed partial class UniverseSession
{
    private readonly Dictionary<string, (long Revision, string SystemId, string ShipId, Action Commit)> previews = [];
    private readonly Dictionary<string, (long Revision, string SystemId, string ShipId, double Angle, int Duration)> sailPreviews = [];
    private bool running;
    private string stopReason = "Ready";
    private int durationSeconds = 3600;
    private string mode = "once";
    private bool realTime;
    private long playTimestamp;
    private long playElapsedTicks;
    private ScopedCampaignEventView? interrupt;
    private ScopedCampaignEventView? flightNotice;

    private void ResetClockAndPreviewsLocked()
    {
        running = false;
        stopReason = "Ready";
        durationSeconds = 3600;
        mode = "once";
        realTime = false;
        interrupt = null;
        flightNotice = null;
        previews.Clear();
        sailPreviews.Clear();
    }

    private void AdvanceRevisionLocked()
    {
        revision++;
        previews.Clear();
        sailPreviews.Clear();
    }

    public UniverseSessionStatus ExecuteClockCommand(SessionVersion expected, string operation,
        int? nextDurationSeconds = null, string? nextMode = null, bool nextRealTime = false)
    {
        lock (gate)
        {
            if (expected.InstanceId != instanceId || expected.Revision > revision
                || (operation != "stop" && expected.Revision != revision))
                throw new InvalidOperationException("Universe session changed. Refresh and review before trying again.");
            var current = RequireCampaignLocked();
            switch (operation)
            {
                case "configure":
                    if (running) throw new InvalidOperationException("Stop before changing time controls.");
                    if (!LabSession.Durations.Contains(nextDurationSeconds ?? -1) || nextMode is not ("once" or "continuous")
                        || (nextRealTime && nextDurationSeconds != 1))
                        throw new ArgumentException("Choose a supported duration and mode.");
                    durationSeconds = nextDurationSeconds!.Value;
                    mode = nextMode;
                    realTime = nextRealTime;
                    break;
                case "play":
                    if (running) throw new InvalidOperationException("Already processing time.");
                    interrupt = null;
                    flightNotice = null;
                    playElapsedTicks = current.AtTicks;
                    playTimestamp = playbackClock.GetTimestamp();
                    running = true;
                    stopReason = "Processing";
                    break;
                case "stop":
                    if (!running && interrupt is not null) return BuildStatusLocked();
                    running = false;
                    stopReason = "Player stopped";
                    break;
                default:
                    throw new ArgumentException("Unknown clock command.");
            }
            AdvanceRevisionLocked();
            return BuildStatusLocked();
        }
    }

    public void Tick() => TickWithArrival();

    internal string? TickWithArrival()
    {
        lock (gate)
        {
            if (!running || campaign is null) return null;
            string? arrivalNotice = null;
            try
            {
                var before = campaign.AtTicks;
                var deadline = realTime && mode == "continuous"
                    ? checked(playElapsedTicks + playbackClock.GetElapsedTime(playTimestamp).Ticks)
                    : checked(before + durationSeconds * TimeSpan.TicksPerSecond);
                if (deadline <= before) return null;

                // Capture destinations before advancing so arrival notifications can name the destination body.
                var destinationNames = new Dictionary<(string SystemId, string ShipId), string>();
                foreach (var sysId in campaign.Simulation.ActiveSystemIds)
                {
                    foreach (var (shipId, bodyName) in campaign.Simulation.PoweredCourseDestinations(sysId))
                        destinationNames[(sysId.Value, shipId)] = bodyName;
                }

                var advance = campaign.AdvanceTo(deadline, surveyPacks);
                if (advance.Events.Length > 0)
                {
                    foreach (var ev in advance.Events)
                    {
                        var entityName = campaign.TryGetPlanetaryEntityLabel(ev.Id.SpacecraftId)
                            ?? (TryParseSystemId(ev.Id.SystemId, out var evSys)
                                ? campaign.Simulation.SpacecraftDisplayName(evSys, ev.Id.SpacecraftId)
                                : ev.Id.SpacecraftId);
                        var view = new ScopedCampaignEventView(ev.Sequence, ev.AtTicks, ev.Id.SystemId, ev.Id.SpacecraftId,
                            ev.Kind, SystemFlightOperations.FormatEventMessage(entityName, ev.Kind));
                        var isTerrestrialInterrupt = ev.Kind is PlanetaryOperationsEngine.EventArrival
                            or PlanetaryOperationsEngine.EventObstruction
                            or PlanetaryOperationsEngine.EventEnvironmentalLimit;
                        if (SystemFlightOperations.ArrivalLabelOf(ev.Kind) is not null || (advance.Interrupted && isTerrestrialInterrupt))
                        {
                            interrupt = view;
                        }
                        else
                        {
                            flightNotice = view;
                        }
                    }
                }

                if (advance.Events.Length > 0 || campaign.AtTicks != before)
                    dirty = true;

                if (advance.Interrupted || interrupt is not null || mode == "once")
                {
                    running = false;
                    stopReason = interrupt is { } arrived
                        ? SystemFlightOperations.ArrivalLabelOf(arrived.Kind) ?? "Arrival"
                        : "Advance complete";
                    if (interrupt is { } arrival)
                    {
                        var shipName = TryParseSystemId(arrival.SystemId, out var evSys)
                            ? campaign.Simulation.SpacecraftDisplayName(evSys, arrival.ObjectId)
                            : arrival.ObjectId;
                        var destName = destinationNames.GetValueOrDefault((arrival.SystemId, arrival.ObjectId));
                        arrivalNotice = destName is null
                            ? arrival.Message
                            : arrival.Kind == "course-orbit-inserted"
                                ? $"{shipName} entered orbit at {destName}."
                                : $"{shipName} arrived at {destName}.";
                    }
                }
            }
            catch (OverflowException)
            {
                running = false;
                stopReason = "Simulation time limit reached";
            }

            AdvanceRevisionLocked();
            return arrivalNotice;
        }
    }

    public SpacecraftFlightForecast ForecastFlight(UniverseObserver observer, string systemIdText,
        SectorAddress? sectorHint, string shipId, CancellationToken cancellationToken)
    {
        var (current, currentInstance, summary, level, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireSpacecraftReadable(observer, level);
        string version;
        Func<CancellationToken, FlightForecast> predict;
        lock (gate)
        {
            if (current != campaign)
                throw new InvalidOperationException("Universe session changed. Refresh and try again.");
            (version, predict) = current.Simulation.CaptureFlightForecast(summary.Id, shipId);
        }
        return new(currentInstance, shipId, version, predict(cancellationToken));
    }

    public SailFlightPreview PreviewSail(UniverseObserver observer, string systemIdText, SectorAddress? sectorHint,
        string shipId, double? angleDegrees, int durationSeconds, CancellationToken cancellationToken)
    {
        var (current, _, summary, level, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireSpacecraftReadable(observer, level);
        lock (gate)
        {
            if (current != campaign)
                throw new InvalidOperationException("Universe session changed. Refresh and try again.");
            if (running)
                throw new InvalidOperationException("Stop time processing before previewing sail flight.");
            var result = current.Simulation.PreviewSail(summary.Id, shipId, angleDegrees, durationSeconds, cancellationToken);
            string? token = null;
            if (angleDegrees is { } angle)
            {
                token = Guid.NewGuid().ToString();
                if (sailPreviews.Count >= 32) sailPreviews.Remove(sailPreviews.Keys.First());
                sailPreviews.Add(token, (revision, summary.Id.Value, shipId, angle, durationSeconds));
            }
            return new(instanceId, revision, token, result.Coast, result.Trim, result.CoastFlybys, result.TrimFlybys, result.CoastWarning);
        }
    }

    public CourseAvailability CheckDestination(UniverseObserver observer, string systemIdText, SectorAddress? sectorHint,
        DestinationOrder order, string expectedInstance, long expectedRevision, CancellationToken cancellationToken) =>
        SearchDestination(observer, systemIdText, sectorHint, order with { CompareRoutes = false }, cancellationToken,
            choices => new CourseAvailability(instanceId, revision, choices.Fastest is not null),
            (expectedInstance, expectedRevision));

    public AutomaticCoursePreview PreviewDestination(UniverseObserver observer, string systemIdText, SectorAddress? sectorHint,
        DestinationOrder order, CancellationToken cancellationToken) =>
        SearchDestination<AutomaticCoursePreview>(observer, systemIdText, sectorHint, order, cancellationToken, choices =>
        {
            if (choices.Fastest is null) return new(null, null, choices.Reasons);
            var presented = new Dictionary<NavigationCandidate, CoursePreview>();
            CoursePreview? Retain(NavigationCandidate? route)
            {
                if (route is null) return null;
                if (presented.TryGetValue(route, out var existing)) return existing;
                var token = RetainPreviewLocked(systemIdText, order.ShipId, route.Commit);
                var preview = new CoursePreview(token, instanceId, revision, order.ShipId, order.DestinationId,
                    route.DistanceKm, [], route.Trajectory);
                presented.Add(route, preview);
                return preview;
            }
            return new(Retain(choices.Fastest), Retain(choices.Efficient), [], Retain(choices.Tuned), Retain(choices.Direct));
        });

    private T SearchDestination<T>(UniverseObserver observer, string systemIdText, SectorAddress? sectorHint,
        DestinationOrder order, CancellationToken cancellationToken, Func<DestinationRoutes, T> complete,
        (string Instance, long Revision)? expectedDeparture = null)
    {
        var (resolvedCampaign, _, summary, level, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireSpacecraftReadable(observer, level);

        (string Instance, long Revision) departure;
        Func<CancellationToken, DestinationRoutes> search;
        lock (gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (running) throw new InvalidOperationException("Pause before plotting a course.");
            if (resolvedCampaign != campaign)
                throw new InvalidOperationException("State changed during planning. Refresh state and recalculate.");
            departure = (instanceId, revision);
            if (expectedDeparture is { } expected && expected != departure)
                throw new InvalidOperationException("State changed during planning. Refresh state and recalculate.");
            search = resolvedCampaign.Simulation.CaptureDestinationOrder(summary.Id, order);
        }

        var choices = search(cancellationToken);

        lock (gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (running || resolvedCampaign != campaign || departure != (instanceId, revision))
                throw new InvalidOperationException("State changed during planning. Refresh state and recalculate.");
            return complete(choices);
        }
    }

    private string RetainPreviewLocked(string systemId, string shipId, Action commit)
    {
        if (previews.Count >= 32) previews.Remove(previews.Keys.First());
        var id = Guid.NewGuid().ToString();
        previews.Add(id, (revision, systemId, shipId, commit));
        return id;
    }

    public SpawnVesselResponse SpawnVessel(SessionVersion expected, string systemIdText, SectorAddress? sectorHint,
        string vesselClass, string? anchorBodyId = null, string? displayName = null, string? observerId = "civ-sol")
    {
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before spawning a vessel.");
            var current = RequireCampaignLocked();
            var id = ParseSystemId(systemIdText);
            var summary = current.ResolveSummary(id, sectorHint);
            var spawned = current.SpawnVessel(summary, vesselClass, anchorBodyId, displayName, explicitShipId: null,
                observerIdToMarkVisited: string.IsNullOrWhiteSpace(observerId) ? "civ-sol" : observerId.Trim());
            stopReason = $"{spawned.Name} deployed — ready for orders";
            AdvanceRevisionLocked();
            dirty = true;
            return new(BuildStatusLocked(), spawned);
        }
    }

    public UniverseSessionStatus ExecuteSpacecraftCommand(
        SessionVersion expected,
        string systemIdText,
        string operation,
        string? shipId = null,
        string? previewId = null,
        string? burnDirection = null,
        int? burnSeconds = null,
        FusionTorchDesign? torchDesign = null)
    {
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before issuing a spacecraft order.");
            var current = RequireCampaignLocked();
            var sysId = ParseSystemId(systemIdText);
            if (!current.Simulation.ContainsContext(sysId))
                throw new KeyNotFoundException($"System '{sysId.Value}' is not active.");
            var targetShip = string.IsNullOrWhiteSpace(shipId)
                ? throw new ArgumentException("shipId is required.", nameof(shipId))
                : shipId.Trim();

            switch (operation)
            {
                case "commit-course":
                    if (previewId is null || !previews.TryGetValue(previewId, out var preview)
                        || preview.Revision != revision)
                        throw new InvalidOperationException("Course preview expired. Recalculate and review before issuing an order.");
                    if (!string.Equals(preview.SystemId, sysId.Value, StringComparison.Ordinal)
                        || !string.Equals(preview.ShipId, targetShip, StringComparison.Ordinal))
                        throw new ArgumentException("This course belongs to a different ship or system.");
                    preview.Commit();
                    stopReason = "Course committed — ready to advance";
                    break;
                case "cancel-travel":
                    current.Simulation.MutateSystem(sysId, (_, movement) =>
                        SystemFlightOperations.CancelCourse(movement, targetShip));
                    stopReason = "Course cancelled — coasting";
                    break;
                case "start-burn":
                    current.Simulation.MutateSystem(sysId, (_, movement) =>
                        SystemFlightOperations.StartBurn(movement, targetShip, burnDirection ?? "", burnSeconds ?? 0));
                    stopReason = "Engine ignited — ready to advance";
                    break;
                case "cut-thrust":
                    current.Simulation.MutateSystem(sysId, (_, movement) =>
                        SystemFlightOperations.CutThrust(movement, targetShip));
                    stopReason = "Thrust cut — coasting";
                    break;
                case "start-sail-trim":
                    if (previewId is null || !sailPreviews.TryGetValue(previewId, out var sailDraft)
                        || sailDraft.Revision != revision)
                        throw new InvalidOperationException("Sail preview expired. Preview and review the trim again.");
                    if (!string.Equals(sailDraft.SystemId, sysId.Value, StringComparison.Ordinal)
                        || !string.Equals(sailDraft.ShipId, targetShip, StringComparison.Ordinal))
                        throw new ArgumentException("This sail trim belongs to a different ship or system.");
                    current.Simulation.MutateSystem(sysId, (_, movement) =>
                        SystemFlightOperations.StartSailTrim(movement, targetShip, sailDraft.Angle, sailDraft.Duration));
                    stopReason = "Sail trim set — ready to advance";
                    break;
                case "feather-sail":
                    current.Simulation.MutateSystem(sysId, (_, movement) =>
                        SystemFlightOperations.FeatherSail(movement, targetShip));
                    stopReason = "Sail feathered — coasting";
                    break;
                case "debug-refuel":
                    var refilled = current.Simulation.MutateSystem(sysId, (_, movement) =>
                        SystemFlightOperations.DebugRefuel(movement, targetShip));
                    if (!refilled) return BuildStatusLocked();
                    stopReason = "Propellant tank refilled";
                    break;
                case "fit-exploration-torch":
                    current.Simulation.MutateSystem(sysId, (_, movement) =>
                        SystemFlightOperations.FitExplorationTorch(movement, targetShip));
                    stopReason = "Exploration torch fitted — ready to plot a course";
                    break;
                case "fit-designed-torch":
                    current.Simulation.MutateSystem(sysId, (_, movement) =>
                        SystemFlightOperations.FitDesignedTorch(movement, targetShip,
                            torchDesign ?? throw new ArgumentException("Provide a torch design.")));
                    stopReason = "Fusion torch fitted — ready to plot a course";
                    break;
                default:
                    throw new ArgumentException("Unknown spacecraft command.");
            }

            AdvanceRevisionLocked();
            dirty = true;
            return BuildStatusLocked();
        }
    }

    private static void RequireSpacecraftReadable(UniverseObserver observer, SystemKnowledgeLevel level)
    {
        if (observer.Mode == UniverseViewMode.Civilization && level < SystemKnowledgeLevel.Visited)
            throw new KeyNotFoundException("Spacecraft telemetry is not visible for this system.");
    }
}

internal sealed class UniverseRunner(
    UniverseSession session,
    ArrivalNotifications notifications,
    PersistenceSettings settings,
    ILogger<UniverseRunner> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (session.TickWithArrival() is { } arrival) notifications.Enqueue(arrival);
            TryAutosave(force: false);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (settings.SaveOnShutdown)
            TryAutosave(force: true);
        await base.StopAsync(cancellationToken);
    }

    private void TryAutosave(bool force)
    {
        try
        {
            session.TryAutosaveIfDirty(settings.Autosave, force);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Seeded campaign autosave skipped.");
        }
    }
}
