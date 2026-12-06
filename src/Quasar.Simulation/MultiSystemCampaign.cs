using System.Collections.Immutable;
using System.Text.Json;

namespace Quasar.Simulation;

public enum CampaignInterruption { PauseOnArrival, Continue }

public sealed record CampaignContextState(string SystemId, SimulationState Movement,
    string? PrimaryBodyId = null, SystemReferenceFrame? Frame = null, string? ReferenceEpoch = null)
{
    public static CampaignContextState Capture(SystemDefinition definition, MovementExecution movement)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(movement);
        if (!ReferenceEquals(definition.Catalogue, movement.Catalogue))
            throw new ArgumentException("The movement owner belongs to a different catalogue.", nameof(movement));
        return new(definition.Id.Value, movement.ExportState(), definition.PrimaryBodyId,
            definition.Frame, definition.ReferenceEpoch);
    }
}
public sealed record CampaignCheckpoint(int FormatVersion, long AtTicks, long LastEventSequence,
    CampaignInterruption Interruption, ImmutableArray<CampaignContextState> Contexts, ImmutableArray<CampaignEvent> Events)
{
    public const int CurrentFormatVersion = 1;
}

public sealed record CampaignAdvance(long AtTicks, bool Interrupted, ImmutableArray<CampaignEvent> Events,
    int ContextProbes, int ContextCommits);

/// <summary>Headless campaign clock and movement contexts for the two-system milestone.</summary>
public sealed class MultiSystemCampaign
{
    private sealed class Context(SystemDefinition definition, MovementExecution movement, long searchedThrough)
    {
        public SystemDefinition Definition { get; } = definition;
        public MovementExecution Movement { get; } = movement;
        public long SearchedThrough = searchedThrough;
        public MovementExecution.PreparedAdvance? Next;
        public long Generation;
    }

    private readonly Lock gate = new();
    private readonly SortedDictionary<string, Context> contexts = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, Context> active = new(StringComparer.Ordinal);
    private readonly PriorityQueue<(string Id, long Generation), long> boundaryHeap = new();
    private readonly CampaignInterruption interruption;
    private readonly List<CampaignEvent> events;
    private long elapsedTicks;
    private long lastEventSequence;

    public MultiSystemCampaign(IEnumerable<CampaignContextState> systems,
        CampaignInterruption interruption = CampaignInterruption.PauseOnArrival)
        : this(new(CampaignCheckpoint.CurrentFormatVersion, 0, 0, interruption, [.. systems], []))
    {
    }

    private MultiSystemCampaign(CampaignCheckpoint state)
    {
        if (state.FormatVersion != CampaignCheckpoint.CurrentFormatVersion || state.Contexts.IsDefaultOrEmpty
            || state.AtTicks < 0 || state.Events.IsDefault || state.LastEventSequence != state.Events.Length
            || !Enum.IsDefined(state.Interruption))
            throw new InvalidDataException("Invalid or unsupported multi-system checkpoint.");

        elapsedTicks = state.AtTicks;
        lastEventSequence = state.LastEventSequence;
        interruption = state.Interruption;
        events = [.. state.Events];
        foreach (var system in state.Contexts)
        {
            if (system is null || string.IsNullOrWhiteSpace(system.SystemId)
                || system.Movement is null || system.Movement.ElapsedTicks < 0 || system.Movement.ElapsedTicks > elapsedTicks)
                throw new InvalidDataException("Invalid campaign context or materialized tick.");
            var movement = MovementExecution.RestoreState(system.Movement);
            if (elapsedTicks > 0 && movement.HasSpacecraft &&
                movement.PrepareAdvance(movement.ElapsedTicks, elapsedTicks).HasBoundary)
                throw new InvalidDataException("A context has an unresolved boundary at or before the campaign clock.");
            var definition = RestoreDefinition(system, movement);
            AddContextInternal(definition, movement);
        }
        ValidateHistory();
    }

    private MultiSystemCampaign(long atTicks, long lastEventSequence, CampaignInterruption interruption,
        IEnumerable<(SystemDefinition Definition, MovementExecution Movement)> initialContexts,
        IEnumerable<CampaignEvent> initialEvents)
    {
        if (atTicks < 0 || lastEventSequence < 0 || !Enum.IsDefined(interruption))
            throw new InvalidDataException("Invalid multi-system campaign clock or interruption settings.");
        elapsedTicks = atTicks;
        this.lastEventSequence = lastEventSequence;
        this.interruption = interruption;
        events = [.. initialEvents];
        if (this.lastEventSequence != events.Count)
            throw new InvalidDataException("Event sequence count disagrees with campaign history.");
        foreach (var (definition, movement) in initialContexts)
        {
            if (movement.ElapsedTicks < 0 || movement.ElapsedTicks > elapsedTicks)
                throw new InvalidDataException("Invalid campaign context or materialized tick.");
            if (elapsedTicks > 0 && movement.HasSpacecraft &&
                movement.PrepareAdvance(movement.ElapsedTicks, elapsedTicks).HasBoundary)
                throw new InvalidDataException("A context has an unresolved boundary at or before the campaign clock.");
            AddContextInternal(definition, movement);
        }
        ValidateHistory(allowDeactivatedEventSystems: true);
    }

    internal static MultiSystemCampaign CreateForSeeded(long atTicks, long lastEventSequence,
        CampaignInterruption interruption,
        IEnumerable<(SystemDefinition Definition, MovementExecution Movement)> initialContexts,
        IEnumerable<CampaignEvent> initialEvents) =>
        new(atTicks, lastEventSequence, interruption, initialContexts, initialEvents);

    private void AddContextInternal(SystemDefinition definition, MovementExecution movement)
    {
        var context = new Context(definition, movement, elapsedTicks);
        if (!contexts.TryAdd(definition.Id.Value, context))
            throw new InvalidDataException("Duplicate system identity in the campaign.");
        if (movement.HasSpacecraft)
            active[definition.Id.Value] = context;
    }

    public CampaignInterruption Interruption => interruption;

    public long LastEventSequence
    {
        get { lock (gate) return lastEventSequence; }
    }

    public int LoadedContextCount
    {
        get { lock (gate) return contexts.Count; }
    }

    public int ActiveContextCount
    {
        get { lock (gate) return active.Count; }
    }

    public ImmutableArray<SystemId> LoadedSystemIds
    {
        get { lock (gate) return [.. contexts.Keys.Select(SystemId.Parse)]; }
    }

    public ImmutableArray<SystemId> ActiveSystemIds
    {
        get { lock (gate) return [.. active.Keys.Select(SystemId.Parse)]; }
    }

    public bool ContainsContext(SystemId systemId)
    {
        lock (gate) return contexts.ContainsKey(systemId.Value);
    }

    public bool IsActive(SystemId systemId)
    {
        lock (gate) return active.ContainsKey(systemId.Value);
    }

    /// <summary>Dynamically loads and activates a system context at the current campaign clock.</summary>
    public void ActivateContext(SystemDefinition definition, MovementExecution movement)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(movement);
        if (!ReferenceEquals(definition.Catalogue, movement.Catalogue))
            throw new ArgumentException("The movement owner belongs to a different catalogue.", nameof(movement));
        lock (gate)
        {
            if (movement.ElapsedTicks < 0 || movement.ElapsedTicks > elapsedTicks)
                throw new InvalidOperationException("Context elapsed ticks cannot exceed the campaign clock.");
            if (elapsedTicks > 0 && movement.HasSpacecraft
                && movement.PrepareAdvance(movement.ElapsedTicks, elapsedTicks).HasBoundary)
                throw new InvalidOperationException("Context has an unresolved boundary before the campaign clock.");
            if (contexts.ContainsKey(definition.Id.Value))
                throw new InvalidOperationException($"System context '{definition.Id.Value}' is already loaded.");
            AddContextInternal(definition, movement);
        }
    }

    /// <summary>Removes a dormant (spacecraft-free) system context from active scheduling and memory.</summary>
    public bool DeactivateContext(SystemId systemId)
    {
        lock (gate)
        {
            if (!contexts.TryGetValue(systemId.Value, out var context))
                return false;
            if (context.Movement.HasSpacecraft)
                throw new InvalidOperationException($"Cannot deactivate system '{systemId.Value}' while spacecraft remain active.");
            context.Generation++;
            context.Next = null;
            active.Remove(systemId.Value);
            contexts.Remove(systemId.Value);
            return true;
        }
    }

    public bool TryGetDefinition(SystemId systemId, out SystemDefinition? definition)
    {
        lock (gate)
        {
            if (contexts.TryGetValue(systemId.Value, out var context))
            {
                definition = context.Definition;
                return true;
            }
            definition = null;
            return false;
        }
    }

    public ImmutableArray<CampaignContextState> CaptureContexts()
    {
        lock (gate)
            return [.. contexts.Select(entry => CampaignContextState.Capture(entry.Value.Definition, entry.Value.Movement))];
    }

    internal ImmutableArray<(SystemDefinition Definition, long ElapsedTicks, ImmutableArray<SpacecraftState> Spacecraft)> CaptureSparseContexts()
    {
        lock (gate)
            return [.. contexts.Select(entry => (entry.Value.Definition, entry.Value.Movement.ElapsedTicks, entry.Value.Movement.ExportSpacecraft()))];
    }

    public ImmutableArray<string> SpacecraftIds(SystemId systemId)
    {
        lock (gate)
            return contexts.TryGetValue(systemId.Value, out var ctx)
                ? [.. ctx.Movement.ExportSpacecraft().Select(ship => ship.Id)]
                : [];
    }

    public ImmutableArray<CampaignEvent> AllEvents()
    {
        lock (gate) return [.. events];
    }

    internal CampaignEvent AppendExternalEvent(string systemId, string objectId, long atTicks, string kind)
    {
        lock (gate)
        {
            if (atTicks < 0 || atTicks > elapsedTicks)
                throw new ArgumentOutOfRangeException(nameof(atTicks), "External event tick must not exceed the campaign clock.");
            var ordinal = 0;
            for (var i = events.Count - 1; i >= 0 && events[i].AtTicks == atTicks; i--)
            {
                if (events[i].Id.SystemId == systemId && events[i].Id.SpacecraftId == objectId)
                    ordinal = Math.Max(ordinal, events[i].Id.Ordinal + 1);
            }
            var ev = new CampaignEvent(++lastEventSequence, atTicks, new(systemId, objectId, ordinal), null, kind);
            events.Add(ev);
            return ev;
        }
    }

    private static SystemDefinition RestoreDefinition(CampaignContextState state, MovementExecution movement)
    {
        try
        {
            return new(SystemId.Parse(state.SystemId), movement.Catalogue, state.PrimaryBodyId, state.Frame, state.ReferenceEpoch);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            throw new InvalidDataException("Invalid scoped system definition in campaign checkpoint.", exception);
        }
    }

    private void ValidateHistory(bool allowDeactivatedEventSystems = false)
    {
        long previousTick = 0;
        var sameTick = new List<PendingCampaignEvent>();
        for (var index = 0; index < events.Count; index++)
        {
            var entry = events[index];
            if (entry is null || entry.Id is null || entry.Sequence != index + 1 || entry.AtTicks < previousTick
                || entry.AtTicks > elapsedTicks || entry.Id.Ordinal < 0 || string.IsNullOrWhiteSpace(entry.Id.SystemId)
                || string.IsNullOrWhiteSpace(entry.Id.SpacecraftId) || string.IsNullOrWhiteSpace(entry.Kind))
                throw new InvalidDataException("Invalid multi-system event history.");
            if (contexts.TryGetValue(entry.Id.SystemId, out var context))
            {
                if (!allowDeactivatedEventSystems && !context.Movement.ContainsSpacecraft(entry.Id.SpacecraftId))
                    throw new InvalidDataException("Invalid multi-system event history.");
            }
            else if (!allowDeactivatedEventSystems)
            {
                throw new InvalidDataException("Invalid multi-system event history.");
            }
            if (entry.AtTicks != previousTick)
            {
                RequireCanonicalOrder();
                sameTick.Clear();
            }
            sameTick.Add(new(entry.Id, entry.Cause, entry.Kind));
            previousTick = entry.AtTicks;
        }
        RequireCanonicalOrder();

        void RequireCanonicalOrder()
        {
            if (sameTick.Count == 0) return;
            try
            {
                if (!sameTick.SequenceEqual(CampaignEventChain.Resolve(sameTick)))
                    throw new InvalidDataException("Multi-system events are out of canonical same-tick order.");
            }
            catch (InvalidOperationException exception)
            {
                throw new InvalidDataException("Invalid same-tick history dependency.", exception);
            }
        }
    }

    /// <summary>Read a bounded page of committed outcomes for presentation or notification.</summary>
    public ImmutableArray<CampaignEvent> EventsAfter(long sequence, int limit)
    {
        lock (gate)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(sequence);
            ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 1000);
            return sequence >= events.Count
                ? []
                : [.. events.GetRange((int)sequence, Math.Min(events.Count - (int)sequence, limit))];
        }
    }

    public long AtTicks
    {
        get { lock (gate) return elapsedTicks; }
    }

    public long MaterializedTick(SystemId systemId)
    {
        lock (gate) return contexts[systemId.Value].Movement.ElapsedTicks;
    }

    public CelestialState SpacecraftState(SystemId systemId, string spacecraftId)
    {
        lock (gate) return contexts[systemId.Value].Movement.StateAtSettledTick(spacecraftId, elapsedTicks);
    }

    public ImmutableArray<SpacecraftTelemetry> CaptureSystemSpacecraftTelemetry(SystemId systemId)
    {
        lock (gate)
        {
            if (!contexts.TryGetValue(systemId.Value, out var context))
                return [];
            var result = ImmutableArray.CreateBuilder<SpacecraftTelemetry>();
            foreach (var ship in context.Movement.ExportSpacecraft())
                result.Add(SystemFlightOperations.CaptureTelemetry(context.Definition, context.Movement, ship.Id, elapsedTicks));
            return result.ToImmutable();
        }
    }

    public string SpacecraftDisplayName(SystemId systemId, string spacecraftId)
    {
        lock (gate)
        {
            return contexts.TryGetValue(systemId.Value, out var context) && context.Movement.ContainsSpacecraft(spacecraftId)
                ? context.Movement.DisplayNameOf(spacecraftId)
                : spacecraftId;
        }
    }

    public Dictionary<string, string> PoweredCourseDestinations(SystemId systemId)
    {
        lock (gate)
        {
            if (!contexts.TryGetValue(systemId.Value, out var context))
                return new(StringComparer.Ordinal);
            return context.Movement.PoweredCourseDestinations()
                .ToDictionary(course => course.ShipId, course => context.Definition.Catalogue.Bodies[course.TargetId].Name, StringComparer.Ordinal);
        }
    }

    public Dictionary<string, string> FlightPathVersions(SystemId systemId)
    {
        lock (gate)
        {
            return contexts.TryGetValue(systemId.Value, out var context)
                ? context.Movement.FlightPathVersions()
                : new(StringComparer.Ordinal);
        }
    }

    public (string Version, Func<CancellationToken, FlightForecast> Forecast) CaptureFlightForecast(SystemId systemId, string shipId)
    {
        lock (gate)
        {
            var context = RequireContextLocked(systemId);
            context.Movement.SettleToTick(elapsedTicks);
            return SystemFlightOperations.CaptureFlightForecast(context.Movement, shipId);
        }
    }

    public Func<CancellationToken, DestinationRoutes> CaptureDestinationOrder(SystemId systemId, DestinationOrder order)
    {
        lock (gate)
        {
            var context = RequireContextLocked(systemId);
            context.Movement.SettleToTick(elapsedTicks);
            return SystemFlightOperations.CaptureDestinationOrder(context.Definition, context.Movement, order, commit =>
            {
                lock (gate)
                {
                    var live = RequireContextLocked(systemId);
                    live.Movement.SettleToTick(elapsedTicks);
                    commit();
                    InvalidateContextLocked(systemId.Value, live);
                }
            });
        }
    }

    public SailPreview PreviewSail(SystemId systemId, string shipId, double? angleDegrees, int durationSeconds,
        CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            var context = RequireContextLocked(systemId);
            context.Movement.SettleToTick(elapsedTicks);
            return SystemFlightOperations.PreviewSail(context.Movement, shipId, angleDegrees, durationSeconds, cancellationToken);
        }
    }

    public SpawnedVesselResult SpawnVessel(SystemId systemId, string vesselClass, string? anchorBodyId = null,
        string? customName = null, string? explicitShipId = null)
    {
        lock (gate)
        {
            var context = RequireContextLocked(systemId);
            context.Movement.SettleToTick(elapsedTicks);
            var spawned = SystemFlightOperations.SpawnVessel(context.Definition, context.Movement,
                vesselClass, anchorBodyId, customName, explicitShipId);
            InvalidateContextLocked(systemId.Value, context);
            return spawned;
        }
    }

    public void MutateSystem(SystemId systemId, Action<SystemDefinition, MovementExecution> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (gate)
        {
            var context = RequireContextLocked(systemId);
            context.Movement.SettleToTick(elapsedTicks);
            action(context.Definition, context.Movement);
            InvalidateContextLocked(systemId.Value, context);
        }
    }

    public T MutateSystem<T>(SystemId systemId, Func<SystemDefinition, MovementExecution, T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (gate)
        {
            var context = RequireContextLocked(systemId);
            context.Movement.SettleToTick(elapsedTicks);
            var value = action(context.Definition, context.Movement);
            InvalidateContextLocked(systemId.Value, context);
            return value;
        }
    }

    private Context RequireContextLocked(SystemId systemId) =>
        contexts.TryGetValue(systemId.Value, out var context)
            ? context
            : throw new KeyNotFoundException($"System '{systemId.Value}' is not active.");

    private void InvalidateContextLocked(string id, Context context)
    {
        context.Next = null;
        context.Generation++;
        context.SearchedThrough = elapsedTicks;
        if (context.Movement.HasSpacecraft)
            active[id] = context;
        else
            active.Remove(id);
    }

    public CelestialState BodyState(ScopedBodyId body)
    {
        lock (gate) return contexts[body.System.Value].Definition.BodyStateAt(body, elapsedTicks);
    }

    public SystemReferenceFrame? SystemFrame(SystemId systemId)
    {
        lock (gate) return contexts[systemId.Value].Definition.Frame;
    }

    /// <summary>Advance through due boundaries, publishing only completed same-tick chains.</summary>
    public CampaignAdvance AdvanceTo(long deadline)
    {
        lock (gate)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(deadline, elapsedTicks);
            var emitted = new List<CampaignEvent>();
            var probes = 0;
            var commits = 0;
            if (active.Count == 0)
            {
                elapsedTicks = deadline;
                return new(elapsedTicks, false, [], 0, 0);
            }

            // Probe active contexts whose known horizon falls short of deadline.
            foreach (var (id, context) in active)
                ProbeIfNeeded(id, context, deadline, ref probes);

            while (deadline > elapsedTicks)
            {
                // Discard stale heap entries from previous generations or deactivated contexts.
                while (boundaryHeap.TryPeek(out var top, out _)
                    && (!active.TryGetValue(top.Id, out var topCtx) || topCtx.Generation != top.Generation || topCtx.Next is null))
                {
                    boundaryHeap.Dequeue();
                }

                if (!boundaryHeap.TryPeek(out _, out var earliest) || earliest > deadline)
                {
                    elapsedTicks = deadline;
                    break;
                }

                var dueIds = new List<string>();
                while (boundaryHeap.TryPeek(out var candidate, out var atTicks) && atTicks == earliest)
                {
                    boundaryHeap.Dequeue();
                    if (active.TryGetValue(candidate.Id, out var ctx)
                        && ctx.Generation == candidate.Generation
                        && ctx.Next is { } next && next.AtTicks == earliest)
                    {
                        dueIds.Add(candidate.Id);
                    }
                }

                if (dueIds.Count == 0)
                    continue;

                dueIds.Sort(StringComparer.Ordinal);
                var staged = new List<(string Id, Context Context, MovementExecution Movement)>(dueIds.Count);
                var effects = new List<PendingCampaignEvent>();
                foreach (var id in dueIds)
                {
                    var context = active[id];
                    var next = context.Next!;
                    var movement = context.Movement.StageBoundary(next);
                    PrepareChain(id, movement, next, effects);
                    staged.Add((id, context, movement));
                }

                var resolved = CampaignEventChain.Resolve(effects);
                var finalSequence = checked(lastEventSequence + resolved.LongLength);
                var published = new CampaignEvent[resolved.Length];
                for (var index = 0; index < resolved.Length; index++)
                {
                    var effect = resolved[index];
                    published[index] = new(lastEventSequence + index + 1, earliest, effect.Id, effect.Cause, effect.Kind);
                }

                events.AddRange(published);
                emitted.AddRange(published);
                foreach (var (_, context, movement) in staged)
                {
                    context.Movement.CommitBoundary(movement);
                    context.Next = null;
                    context.Generation++;
                    context.SearchedThrough = earliest;
                }
                lastEventSequence = finalSequence;
                elapsedTicks = earliest;
                commits += staged.Count;
                if (interruption == CampaignInterruption.PauseOnArrival && resolved.Any(EndsFlight))
                    return new(elapsedTicks, true, [.. emitted], probes, commits);

                // Only re-probe the contexts that actually committed at this boundary.
                foreach (var (id, context, _) in staged)
                    ProbeIfNeeded(id, context, deadline, ref probes);
            }
            return new(elapsedTicks, false, [.. emitted], probes, commits);
        }
    }

    private void ProbeIfNeeded(string id, Context context, long deadline, ref int probes)
    {
        if (context.Next is null && context.SearchedThrough < deadline)
        {
            var prepared = context.Movement.PrepareAdvance(context.SearchedThrough, deadline);
            probes++;
            if (prepared.HasBoundary)
            {
                context.Next = prepared;
                context.Generation++;
                boundaryHeap.Enqueue((id, context.Generation), prepared.AtTicks);
            }
            else
            {
                context.SearchedThrough = deadline;
            }
        }
    }

    private static bool EndsFlight(PendingCampaignEvent effect) =>
        effect.Kind is "arrival" or "course-approach-complete" or "course-orbit-inserted" or "sail-flyby";

    private static void PrepareChain(string systemId, MovementExecution movement,
        MovementExecution.PreparedAdvance next, List<PendingCampaignEvent> effects)
    {
        var lastByShip = new Dictionary<string, CampaignEventId>(StringComparer.Ordinal);
        var enteredPrimaries = new HashSet<(string ShipId, string PrimaryId)>();
        do
        {
            var events = movement.ApplyAdvance(next);
            if (events.Length == 0)
                throw new InvalidOperationException("A due movement boundary produced no event.");
            foreach (var movementEvent in events)
            {
                if (effects.Count == CampaignEventChain.MaximumEventsPerTick)
                    throw new InvalidOperationException("Same-tick event limit exceeded.");
                lastByShip.TryGetValue(movementEvent.SpacecraftId, out var cause);
                var id = new CampaignEventId(systemId, movementEvent.SpacecraftId, cause is null ? 0 : cause.Ordinal + 1);
                if (movementEvent.Kind == "primary-change"
                    && !enteredPrimaries.Add((id.SpacecraftId, movement.PrimaryOf(id.SpacecraftId))))
                    throw new InvalidOperationException("Repeated automatic-primary transition at the same tick.");
                effects.Add(new(id, cause, movementEvent.Kind));
                lastByShip[id.SpacecraftId] = id;
            }
            var changedShips = events.Select(effect => effect.SpacecraftId).Distinct(StringComparer.Ordinal);
            next = movement.PrepareAdvance(next.AtTicks, next.AtTicks, coastsToCheck: changedShips);
        } while (next.HasBoundary);
    }

    public byte[] Save()
    {
        CampaignCheckpoint checkpoint;
        lock (gate)
            checkpoint = new(CampaignCheckpoint.CurrentFormatVersion, elapsedTicks, lastEventSequence,
                interruption, [.. contexts.Select(entry => CampaignContextState.Capture(entry.Value.Definition, entry.Value.Movement))], [.. events]);
        return JsonSerializer.SerializeToUtf8Bytes(checkpoint, SimulationStateJson.Options);
    }

    public static MultiSystemCampaign Restore(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var state = JsonSerializer.Deserialize<CampaignCheckpoint>(bytes, SimulationStateJson.Options)
                ?? throw new InvalidDataException("Missing multi-system checkpoint.");
            return new(state);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or FormatException or ArithmeticException)
        {
            throw new InvalidDataException("Malformed multi-system checkpoint JSON.", exception);
        }
    }
}
