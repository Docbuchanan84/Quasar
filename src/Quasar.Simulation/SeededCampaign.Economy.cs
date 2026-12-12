using System.Collections.Immutable;

namespace Quasar.Simulation;

public sealed partial class SeededCampaign
{
    public const long OrbitalCoarseScanDurationTicks = 6L * TimeSpan.TicksPerHour;
    public const long OrbitalDetailedScanDurationTicks = 24L * TimeSpan.TicksPerHour;
    public const long SurfaceProspectDurationTicks = 4L * TimeSpan.TicksPerHour;

    private readonly Dictionary<string, MutableObserverSurvey> resourceSurveys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ResourceSurveyOrder> activeSurveyOrders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> depositDepletions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ExtractionSiteRecord> extractionSites = new(StringComparer.Ordinal);
    private long nextSurveyOrderSeq = 1;

    private sealed class MutableObserverSurvey(string observerId)
    {
        public string ObserverId { get; } = observerId;
        public long Revision { get; set; }
        public Dictionary<string, BodyResourceSurveyLevel> BodyLevels { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, DepositSurveyRecord> ProspectedDeposits { get; } = new(StringComparer.Ordinal);

        public ObserverResourceSurveyState ToImmutable() => new(
            ObserverId,
            Revision,
            [.. BodyLevels.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new BodyResourceSurveyEntry(kv.Key, kv.Value))],
            [.. ProspectedDeposits.Values.OrderBy(v => v.DepositKey, StringComparer.Ordinal)]);
    }

    private void InitializeDefaultSolEconomyLocked()
    {
        var solId = GalacticSectorRegistry.AuthoredSol.Id.Value;
        var survey = GetOrCreateSurveyLocked("civ-sol");
        survey.BodyLevels[$"{solId}/planet-earth"] = BodyResourceSurveyLevel.OrbitalDetailed;
        survey.BodyLevels[$"{solId}/moon-moon"] = BodyResourceSurveyLevel.OrbitalCoarse;

        // Pre-prospect Luna's first 2 canonical starter deposits (Shackleton polar ice + Mare Tranquillitatis ilmenite)
        // so players have immediate verified industrial targets while the rest of Luna and outer Sol remain to be surveyed.
        var dep0Key = $"{solId}/moon-moon/moon-moon-dep-000";
        var dep1Key = $"{solId}/moon-moon/moon-moon-dep-001";
        survey.ProspectedDeposits[dep0Key] = new(dep0Key, DepositSurveyTier.Prospected, 0.95, 0);
        survey.ProspectedDeposits[dep1Key] = new(dep1Key, DepositSurveyTier.Prospected, 0.95, 0);
        survey.Revision = Math.Max(survey.Revision, 1);
    }

    private void RestoreEconomyLocked(EconomyStateDelta? delta, bool seedSolDefaultsIfEmpty)
    {
        resourceSurveys.Clear();
        activeSurveyOrders.Clear();
        depositDepletions.Clear();
        extractionSites.Clear();
        economicFacilities.Clear();
        ClearLogisticsStateLocked();
        ClearPopulationStateLocked();
        ClearEngineeringStateLocked();
        nextSurveyOrderSeq = 1;
        nextFacilityItemSeq = 1;

        if (delta is null || delta.IsEmpty)
        {
            if (seedSolDefaultsIfEmpty && knowledge.ContainsKey("civ-sol"))
                InitializeDefaultSolEconomyLocked();
            RebuildAllBoundariesLocked();
            return;
        }

        if (!delta.ResourceSurveys.IsDefaultOrEmpty)
        {
            foreach (var item in delta.ResourceSurveys)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.ObserverId))
                    throw new InvalidDataException("Invalid observer resource survey record in checkpoint.");
                var mutable = GetOrCreateSurveyLocked(item.ObserverId);
                mutable.Revision = Math.Max(0, item.SurveyRevision);
                if (!item.BodyLevels.IsDefaultOrEmpty)
                {
                    foreach (var entry in item.BodyLevels)
                    {
                        if (entry is null || string.IsNullOrWhiteSpace(entry.BodyKey) || !Enum.IsDefined(entry.Level))
                            throw new InvalidDataException("Invalid body resource survey entry in checkpoint.");
                        mutable.BodyLevels[entry.BodyKey] = entry.Level;
                    }
                }
                if (!item.ProspectedDeposits.IsDefaultOrEmpty)
                {
                    foreach (var dep in item.ProspectedDeposits)
                    {
                        if (dep is null || string.IsNullOrWhiteSpace(dep.DepositKey) || !Enum.IsDefined(dep.Tier))
                            throw new InvalidDataException("Invalid prospected deposit record in checkpoint.");
                        mutable.ProspectedDeposits[dep.DepositKey] = dep;
                    }
                }
            }
        }

        if (!delta.ActiveSurveyOrders.IsDefaultOrEmpty)
        {
            foreach (var order in delta.ActiveSurveyOrders)
            {
                if (order is null || string.IsNullOrWhiteSpace(order.OrderId) || !Enum.IsDefined(order.Kind))
                    throw new InvalidDataException("Invalid active resource survey order in checkpoint.");
                activeSurveyOrders[order.OrderId] = order;
                nextSurveyOrderSeq++;
            }
        }

        if (!delta.DepositDepletions.IsDefaultOrEmpty)
        {
            foreach (var dep in delta.DepositDepletions)
            {
                if (dep is null || string.IsNullOrWhiteSpace(dep.DepositKey)
                    || !double.IsFinite(dep.ExtractedMassKg) || dep.ExtractedMassKg < 0)
                    throw new InvalidDataException("Invalid deposit depletion record in checkpoint.");
                if (dep.ExtractedMassKg > 0)
                    depositDepletions[dep.DepositKey] = dep.ExtractedMassKg;
            }
        }

        if (!delta.ExtractionSites.IsDefaultOrEmpty)
        {
            foreach (var site in delta.ExtractionSites)
            {
                if (site is null || string.IsNullOrWhiteSpace(site.EntityId) || site.Config is null
                    || !Enum.IsDefined(site.Config.Mode) || !Enum.IsDefined(site.Bottleneck)
                    || !double.IsFinite(site.StoredOutputKg) || site.StoredOutputKg < 0)
                    throw new InvalidDataException("Invalid extraction site record in checkpoint.");
                extractionSites[site.EntityId] = site;
            }
        }

        RestoreFacilitiesLocked(delta.Facilities);
        RestoreLogisticsLocked(
            delta.TransportOrders,
            delta.InfrastructureLinks,
            delta.SpacecraftCargo,
            delta.SurfaceToOrbitTransfers,
            delta.ResupplyPolicies,
            delta.ScheduledCorridorServices);
        RestorePopulationLocked(delta.PopulationCohorts, delta.PassengerTransfers);
        RestoreEngineeringLocked(
            delta.TechnologyStates,
            delta.ResearchOrders,
            delta.ComponentDesigns,
            delta.AssemblyDesigns,
            delta.ManufacturedHardware);
        RebuildAllBoundariesLocked();
    }

    private EconomyStateDelta? ExportEconomyLocked()
    {
        var surveys = resourceSurveys.Values
            .OrderBy(s => s.ObserverId, StringComparer.Ordinal)
            .Select(s => s.ToImmutable())
            .ToImmutableArray();
        var orders = activeSurveyOrders.Values
            .OrderBy(o => o.CompletesAtTicks)
            .ThenBy(o => o.OrderId, StringComparer.Ordinal)
            .ToImmutableArray();
        var depletions = depositDepletions
            .Where(kv => kv.Value > 0)
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new DepositDepletionRecord(kv.Key, Math.Round(kv.Value, 4)))
            .ToImmutableArray();
        var sites = extractionSites.Values
            .OrderBy(s => s.SystemId, StringComparer.Ordinal)
            .ThenBy(s => s.BodyId, StringComparer.Ordinal)
            .ThenBy(s => s.EntityId, StringComparer.Ordinal)
            .ToImmutableArray();
        var facilities = ExportFacilitiesLocked();
        var (haulOrders, links, shipCargo, stoTransfers, policies, corridors) = ExportLogisticsLocked();
        var (cohorts, paxTransfers) = ExportPopulationLocked();
        var (tech, research, designs, assemblies, hardware) = ExportEngineeringLocked();

        var delta = new EconomyStateDelta(
            surveys, orders, depletions, sites, facilities,
            haulOrders, links, shipCargo, stoTransfers, policies, corridors,
            cohorts, paxTransfers,
            tech, research, designs, assemblies, hardware);
        return delta.IsEmpty ? null : delta;
    }

    private MutableObserverSurvey GetOrCreateSurveyLocked(string observerId)
    {
        if (!resourceSurveys.TryGetValue(observerId, out var found))
            resourceSurveys[observerId] = found = new MutableObserverSurvey(observerId);
        return found;
    }

    private void RemoveExtractionSiteLocked(string entityId)
    {
        if (extractionSites.Remove(entityId))
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.ExtractionSite, entityId, null);
    }

    /// <summary>Resolves the deterministic finite deposit index for a body (returns empty for pressure-level giants).</summary>
    public PlanetaryBodyDepositIndex GetBodyDepositIndex(SystemSummary summary, string localBodyId,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var cat = InspectSystem(summary);
        if (!cat.Definition.Catalogue.Bodies.TryGetValue(localBodyId, out var body))
            throw new KeyNotFoundException($"Body '{localBodyId}' does not exist in system '{summary.Id.Value}'.");
        cat.Descriptors.TryGetValue(localBodyId, out var descriptor);
        var world = InspectBodyGeography(summary, localBodyId, surveyPacks);
        var radiusKm = world.Shape?.GeodeticEquatorialRadiusKm ?? descriptor?.EquatorialRadiusKm ?? body.RadiusKm;
        if (world.SurveyedDeposits is not { } index)
            return PlanetaryResourceCatalog.ForBody(localBodyId, world.Seed, descriptor, radiusKm);

        return index.WithLegacyLookup(() =>
        {
            // Existing orders may reference either the old installed pack or the pre-installation fallback.
            // Both assigned the same fixed IDs to handcrafted sites. The fallback was the shipped default.
            var fallbackSeed = descriptor is null ? world.Seed
                : manifest.RandomFor(descriptor.BodyId, PlanetaryBackboneBuilder.StageName, "world-def").UInt64(0);
            return PlanetaryResourceCatalog.ForBody(localBodyId, fallbackSeed, descriptor, radiusKm);
        });
    }

    /// <summary>Builds an observer-gated <see cref="ResourceOverlayProjection"/> snapshot for geography & API queries.</summary>
    public ResourceOverlayProjection BuildResourceOverlayProjection(
        string observerId,
        bool isOmniscient,
        SystemSummary summary,
        string localBodyId,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        var depositIndex = GetBodyDepositIndex(summary, localBodyId, surveyPacks);
        var bodyKey = $"{summary.Id.Value}/{localBodyId}";
        var depositPrefix = $"{bodyKey}/";

        BodyResourceSurveyLevel bodyLevel;
        long surveyRevision;
        Dictionary<string, DepositSurveyRecord> prospected;
        Dictionary<string, double> depletions;

        lock (gate)
        {
            if (isOmniscient)
            {
                bodyLevel = BodyResourceSurveyLevel.OrbitalDetailed;
                surveyRevision = 0;
                prospected = new Dictionary<string, DepositSurveyRecord>(StringComparer.Ordinal);
            }
            else if (resourceSurveys.TryGetValue(observerId, out var survey))
            {
                bodyLevel = survey.BodyLevels.TryGetValue(bodyKey, out var lvl) ? lvl : BodyResourceSurveyLevel.None;
                surveyRevision = survey.Revision;
                prospected = new Dictionary<string, DepositSurveyRecord>(StringComparer.Ordinal);
                foreach (var (k, v) in survey.ProspectedDeposits)
                {
                    if (k.StartsWith(depositPrefix, StringComparison.Ordinal))
                        prospected[k] = v;
                }
            }
            else
            {
                bodyLevel = BodyResourceSurveyLevel.None;
                surveyRevision = 0;
                prospected = new Dictionary<string, DepositSurveyRecord>(StringComparer.Ordinal);
            }

            depletions = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (k, v) in depositDepletions)
            {
                if (k.StartsWith(depositPrefix, StringComparison.Ordinal))
                    depletions[k] = v;
            }
        }

        return new ResourceOverlayProjection(
            isOmniscient,
            summary.Id.Value,
            localBodyId,
            bodyLevel,
            surveyRevision,
            prospected,
            depletions,
            depositIndex);
    }

    public BodyResourceSurveyLevel GetBodySurveyLevel(string observerId, SystemId systemId, string localBodyId)
    {
        var bodyKey = $"{systemId.Value}/{localBodyId}";
        lock (gate)
        {
            return resourceSurveys.TryGetValue(observerId, out var survey)
                && survey.BodyLevels.TryGetValue(bodyKey, out var lvl)
                ? lvl
                : BodyResourceSurveyLevel.None;
        }
    }

    public long GetObserverSurveyRevision(string observerId)
    {
        lock (gate)
            return resourceSurveys.TryGetValue(observerId, out var survey) ? survey.Revision : 0;
    }

    public ImmutableArray<ResourceSurveyOrder> GetActiveSurveyOrders(string observerId, bool isOmniscient,
        SystemId systemId, string localBodyId)
    {
        lock (gate)
        {
            return [.. activeSurveyOrders.Values
                .Where(o => string.Equals(o.SystemId, systemId.Value, StringComparison.Ordinal)
                    && string.Equals(o.BodyId, localBodyId, StringComparison.Ordinal)
                    && (isOmniscient || string.Equals(o.ObserverId, observerId, StringComparison.Ordinal)))
                .OrderBy(o => o.CompletesAtTicks)
                .ThenBy(o => o.OrderId, StringComparer.Ordinal)];
        }
    }

    /// <summary>Starts a timed orbital scan or surface prospecting order that completes causally on clock advance.</summary>
    public ResourceSurveyOrder StartResourceSurvey(
        string observerId,
        SystemSummary summary,
        string localBodyId,
        ResourceSurveyOrderKind kind,
        double? latitudeDegrees = null,
        double? longitudeDegrees = null,
        string? targetDepositId = null,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        ArgumentNullException.ThrowIfNull(summary);
        if (string.IsNullOrWhiteSpace(observerId))
            throw new ArgumentException("Observer ID is required.", nameof(observerId));
        if (!Enum.IsDefined(kind))
            throw new ArgumentException("Invalid survey order kind.", nameof(kind));

        var depositIndex = GetBodyDepositIndex(summary, localBodyId, surveyPacks);
        if (kind == ResourceSurveyOrderKind.SurfaceProspect)
        {
            if (targetDepositId is not null)
            {
                if (!depositIndex.TryGetById(targetDepositId, out var dep))
                    throw new ArgumentException($"Deposit '{targetDepositId}' does not exist on body '{localBodyId}'.");
                latitudeDegrees ??= dep.CentreLatitudeDegrees;
                longitudeDegrees ??= dep.CentreLongitudeDegrees;
            }
            if (latitudeDegrees is null || longitudeDegrees is null
                || !double.IsFinite(latitudeDegrees.Value) || !double.IsFinite(longitudeDegrees.Value)
                || Math.Abs(latitudeDegrees.Value) > 90.0)
            {
                throw new ArgumentException("Surface prospecting requires valid latitude (-90..90) and longitude.");
            }
        }

        var duration = kind switch
        {
            ResourceSurveyOrderKind.OrbitalCoarseScan => OrbitalCoarseScanDurationTicks,
            ResourceSurveyOrderKind.OrbitalDetailedScan => OrbitalDetailedScanDurationTicks,
            ResourceSurveyOrderKind.SurfaceProspect => SurfaceProspectDurationTicks,
            _ => throw new ArgumentException("Unsupported survey kind."),
        };

        lock (gate)
        {
            var bodyKey = $"{summary.Id.Value}/{localBodyId}";
            var survey = GetOrCreateSurveyLocked(observerId);
            var currentLevel = survey.BodyLevels.TryGetValue(bodyKey, out var lvl) ? lvl : BodyResourceSurveyLevel.None;
            if (kind == ResourceSurveyOrderKind.OrbitalCoarseScan && currentLevel >= BodyResourceSurveyLevel.OrbitalCoarse)
                throw new InvalidOperationException($"Body '{localBodyId}' already has {currentLevel} orbital survey coverage.");
            if (kind == ResourceSurveyOrderKind.OrbitalDetailedScan && currentLevel >= BodyResourceSurveyLevel.OrbitalDetailed)
                throw new InvalidOperationException($"Body '{localBodyId}' already has detailed orbital survey coverage.");

            // Prevent duplicate identical in-flight orbital scans on the same body.
            if (kind is ResourceSurveyOrderKind.OrbitalCoarseScan or ResourceSurveyOrderKind.OrbitalDetailedScan)
            {
                var duplicate = activeSurveyOrders.Values.Any(o =>
                    string.Equals(o.ObserverId, observerId, StringComparison.Ordinal)
                    && string.Equals(o.SystemId, summary.Id.Value, StringComparison.Ordinal)
                    && string.Equals(o.BodyId, localBodyId, StringComparison.Ordinal)
                    && o.Kind == kind);
                if (duplicate)
                    throw new InvalidOperationException($"An {kind} order is already in progress for '{localBodyId}'.");
            }

            var now = simulation.AtTicks;
            var orderId = FormattableString.Invariant($"survey-{nextSurveyOrderSeq++:000000}");
            var order = new ResourceSurveyOrder(
                orderId,
                observerId,
                summary.Id.Value,
                localBodyId,
                kind,
                latitudeDegrees,
                longitudeDegrees,
                targetDepositId,
                now,
                checked(now + duration));
            activeSurveyOrders[orderId] = order;
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.SurveyOrder, orderId, order.CompletesAtTicks);
            return order;
        }
    }

    /// <summary>Configures or updates an extractor installed on an existing SurfaceFacility or SubterraneanFacility.</summary>
    public ExtractionSiteRecord ConfigureExtractor(
        string observerId,
        bool isOmniscient,
        SystemSummary summary,
        string localBodyId,
        string entityId,
        ExtractorConfiguration config,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(config);

        ScopedPlanetaryEntityRecord entity;
        lock (gate)
        {
            if (!planetaryEntities.TryGetValue(entityId, out entity!)
                || !string.Equals(entity.SystemId, summary.Id.Value, StringComparison.Ordinal)
                || !string.Equals(entity.BodyId, localBodyId, StringComparison.Ordinal))
            {
                throw new KeyNotFoundException($"Planetary facility '{entityId}' was not found on '{summary.Id.Value}/{localBodyId}'.");
            }
        }

        var world = InspectBodyGeography(summary, localBodyId, surveyPacks);
        var depositIndex = GetBodyDepositIndex(summary, localBodyId, surveyPacks);
        var projection = BuildResourceOverlayProjection(observerId, isOmniscient, summary, localBodyId, surveyPacks);
        var sample = PlanetaryEnvironment.At(world, entity.Location, Math.Max(5.0, entity.DepthMetres / 1_000.0 + 1.0));
        var validation = ExtractionEngine.ValidateConfiguration(world, entity, config, depositIndex, projection, sample);
        if (!validation.IsValid)
            throw new ArgumentException(validation.Error ?? "Invalid extractor configuration.");

        var resolvedConfig = config with { TargetDepositId = validation.ResolvedDepositId };

        lock (gate)
        {
            var now = simulation.AtTicks;
            var existingStored = 0.0;
            if (extractionSites.TryGetValue(entityId, out var existing)
                && string.Equals(existing.Config.CommodityId, resolvedConfig.CommodityId, StringComparison.Ordinal))
            {
                // Flush analytical extraction up to now before applying the new configuration.
                var remBefore = TryGetRemainingDepositLocked(existing, depositIndex);
                var (flushed, deltaKg, _) = ExtractionEngine.AdvanceToTick(existing, remBefore, now);
                if (deltaKg > 0 && flushed.Config.TargetDepositId is { } oldDepId)
                    AddDepositDepletionLocked(flushed.SystemId, flushed.BodyId, oldDepId, deltaKg);
                existingStored = Math.Min(flushed.StoredOutputKg, resolvedConfig.StorageCapacityKg);
            }

            var bottleneck = validation.InitialBottleneck;
            var statusMsg = validation.StatusMessage;
            if (bottleneck == ExtractionBottleneck.None && (resolvedConfig.StorageCapacityKg - existingStored) <= 1e-4)
            {
                bottleneck = ExtractionBottleneck.OutputStorageFull;
                statusMsg = $"Output buffer full ({existingStored:N0} / {resolvedConfig.StorageCapacityKg:N0} kg {resolvedConfig.CommodityId}).";
            }

            var record = new ExtractionSiteRecord(
                entityId,
                summary.Id.Value,
                localBodyId,
                observerId,
                resolvedConfig,
                Math.Round(existingStored, 4),
                validation.EffectiveRateKgPerHour,
                now,
                bottleneck,
                statusMsg);
            extractionSites[entityId] = record;
            var remNow = TryGetRemainingDepositLocked(record, depositIndex);
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.ExtractionSite, entityId, ExtractionEngine.NextCausalTick(record, remNow));
            return record;
        }
    }

    /// <summary>Withdraws stored extracted output from an extraction site, automatically resuming if it was storage-full.</summary>
    public double DrainExtractorOutput(string entityId, double requestedKg, PlanetarySurveyPacks? surveyPacks = null)
    {
        if (!double.IsFinite(requestedKg) || requestedKg <= 0)
            throw new ArgumentOutOfRangeException(nameof(requestedKg), "Requested drain mass must be positive.");

        ExtractionSiteRecord site;
        lock (gate)
        {
            if (!extractionSites.TryGetValue(entityId, out site!))
                throw new KeyNotFoundException($"No extractor configured on '{entityId}'.");
        }

        var summary = ResolveSummary(SystemId.Parse(site.SystemId));
        var depositIndex = GetBodyDepositIndex(summary, site.BodyId, surveyPacks);

        lock (gate)
        {
            if (!extractionSites.TryGetValue(entityId, out site!))
                throw new KeyNotFoundException($"No extractor configured on '{entityId}'.");
            var now = simulation.AtTicks;
            var rem = TryGetRemainingDepositLocked(site, depositIndex);
            var (flushed, deltaKg, _) = ExtractionEngine.AdvanceToTick(site, rem, now);
            if (deltaKg > 0 && flushed.Config.TargetDepositId is { } depId)
                AddDepositDepletionLocked(flushed.SystemId, flushed.BodyId, depId, deltaKg);

            var withdrawn = Math.Min(flushed.StoredOutputKg, requestedKg);
            var remainingStored = Math.Max(0.0, flushed.StoredOutputKg - withdrawn);
            var nextBottleneck = flushed.Bottleneck;
            var nextStatus = flushed.StatusMessage;
            if (nextBottleneck == ExtractionBottleneck.OutputStorageFull
                && flushed.Config.Enabled
                && (flushed.Config.StorageCapacityKg - remainingStored) > 1e-4)
            {
                nextBottleneck = ExtractionBottleneck.None;
                nextStatus = $"Resumed extracting {flushed.Config.CommodityId} at {flushed.EffectiveRateKgPerHour:N1} kg/hr.";
            }

            var updatedSite = flushed with
            {
                StoredOutputKg = Math.Round(remainingStored, 4),
                Bottleneck = nextBottleneck,
                StatusMessage = nextStatus,
            };
            extractionSites[entityId] = updatedSite;
            var remAfter = TryGetRemainingDepositLocked(updatedSite, depositIndex);
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.ExtractionSite, entityId, ExtractionEngine.NextCausalTick(updatedSite, remAfter));
            return withdrawn;
        }
    }

    /// <summary>Returns analytically sampled extraction sites on a body at the current campaign tick (read-only).</summary>
    public ImmutableArray<SampledExtractionState> GetBodyExtractionSites(SystemSummary summary, string localBodyId,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        List<ExtractionSiteRecord> bodySites;
        long atTicks;
        Dictionary<string, double> depletionsSnapshot;
        lock (gate)
        {
            atTicks = simulation.AtTicks;
            bodySites = extractionSites.Values
                .Where(s => string.Equals(s.SystemId, summary.Id.Value, StringComparison.Ordinal)
                    && string.Equals(s.BodyId, localBodyId, StringComparison.Ordinal))
                .OrderBy(s => s.EntityId, StringComparer.Ordinal)
                .ToList();
            if (bodySites.Count == 0)
                return [];
            depletionsSnapshot = new Dictionary<string, double>(depositDepletions, StringComparer.Ordinal);
        }

        var depositIndex = GetBodyDepositIndex(summary, localBodyId, surveyPacks);
        var result = ImmutableArray.CreateBuilder<SampledExtractionState>(bodySites.Count);
        foreach (var site in bodySites)
        {
            double? rem = null;
            if (site.Config.TargetDepositId is { } depId && depositIndex.TryGetExistingById(depId, out var dep))
            {
                var key = $"{site.SystemId}/{site.BodyId}/{depId}";
                var used = depletionsSnapshot.TryGetValue(key, out var d) ? d : 0.0;
                rem = Math.Max(0.0, dep.InitialReserveKg - used);
            }
            result.Add(ExtractionEngine.SampleAt(site, rem, atTicks));
        }
        return result.ToImmutable();
    }

    public double GetDepositRemainingMassKg(SystemSummary summary, string localBodyId, string depositId,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        var depositIndex = GetBodyDepositIndex(summary, localBodyId, surveyPacks);
        if (!depositIndex.TryGetById(depositId, out var dep))
            throw new KeyNotFoundException($"Deposit '{depositId}' was not found on '{localBodyId}'.");

        var key = $"{summary.Id.Value}/{localBodyId}/{depositId}";
        lock (gate)
        {
            var extracted = depositDepletions.TryGetValue(key, out var d) ? d : 0.0;
            // Include any un-flushed analytical extraction from active sites targeting this deposit.
            var now = simulation.AtTicks;
            foreach (var site in extractionSites.Values)
            {
                if (string.Equals(site.SystemId, summary.Id.Value, StringComparison.Ordinal)
                    && string.Equals(site.BodyId, localBodyId, StringComparison.Ordinal)
                    && string.Equals(site.Config.TargetDepositId, depositId, StringComparison.Ordinal))
                {
                    var rem = Math.Max(0.0, dep.InitialReserveKg - extracted);
                    var (_, delta, _) = ExtractionEngine.AdvanceToTick(site, rem, now);
                    extracted += delta;
                }
            }
            return Math.Max(0.0, dep.InitialReserveKg - extracted);
        }
    }

    private void CompleteDueSurveyOrders(
        HashSet<string> orderIds,
        long targetTicks,
        PlanetarySurveyPacks? surveyPacks,
        Dictionary<string, PlanetaryBodyDepositIndex> depositCache,
        List<TerrestrialEventSpec> pendingEvents)
    {
        List<ResourceSurveyOrder> dueOrders;
        lock (gate)
        {
            dueOrders = orderIds
                .Where(id => activeSurveyOrders.ContainsKey(id))
                .Select(id => activeSurveyOrders[id])
                .Where(o => o.CompletesAtTicks <= targetTicks)
                .OrderBy(o => o.CompletesAtTicks)
                .ThenBy(o => o.SystemId, StringComparer.Ordinal)
                .ThenBy(o => o.BodyId, StringComparer.Ordinal)
                .ThenBy(o => o.OrderId, StringComparer.Ordinal)
                .ToList();
        }

        foreach (var order in dueOrders)
        {
            var depositIndex = GetOrCacheDepositIndex(order.SystemId, order.BodyId, depositCache, surveyPacks);
            lock (gate)
            {
                if (!activeSurveyOrders.Remove(order.OrderId))
                    continue;
                ScheduleBoundaryLocked(ScheduledBoundaryDomain.SurveyOrder, order.OrderId, null);
                var survey = GetOrCreateSurveyLocked(order.ObserverId);
                var bodyKey = $"{order.SystemId}/{order.BodyId}";
                var currentLevel = survey.BodyLevels.TryGetValue(bodyKey, out var lvl) ? lvl : BodyResourceSurveyLevel.None;

                if (order.Kind == ResourceSurveyOrderKind.OrbitalCoarseScan)
                {
                    if (currentLevel < BodyResourceSurveyLevel.OrbitalCoarse)
                        survey.BodyLevels[bodyKey] = BodyResourceSurveyLevel.OrbitalCoarse;
                    survey.Revision++;
                    pendingEvents.Add(new(order.SystemId, order.BodyId, order.OrderId, order.CompletesAtTicks,
                        ExtractionEngine.EventSurveyCompleted,
                        $"Orbital coarse resource survey completed for '{order.BodyId}'.", ShouldInterrupt: false));
                }
                else if (order.Kind == ResourceSurveyOrderKind.OrbitalDetailedScan)
                {
                    if (currentLevel < BodyResourceSurveyLevel.OrbitalDetailed)
                        survey.BodyLevels[bodyKey] = BodyResourceSurveyLevel.OrbitalDetailed;
                    survey.Revision++;
                    pendingEvents.Add(new(order.SystemId, order.BodyId, order.OrderId, order.CompletesAtTicks,
                        ExtractionEngine.EventSurveyCompleted,
                        $"Orbital detailed resource survey completed for '{order.BodyId}'.", ShouldInterrupt: false));
                }
                else if (order.Kind == ResourceSurveyOrderKind.SurfaceProspect)
                {
                    var prospectedAny = false;
                    if (order.TargetDepositId is { } depId && depositIndex.TryGetExistingById(depId, out var targeted))
                    {
                        var depKey = $"{order.SystemId}/{order.BodyId}/{targeted.DepositId}";
                        survey.ProspectedDeposits[depKey] = new(depKey, DepositSurveyTier.Prospected, 0.95, order.CompletesAtTicks);
                        prospectedAny = true;
                    }
                    else if (order.LatitudeDegrees is { } lat && order.LongitudeDegrees is { } lon)
                    {
                        foreach (var dep in depositIndex.QueryAt(lat, lon))
                        {
                            var depKey = $"{order.SystemId}/{order.BodyId}/{dep.DepositId}";
                            survey.ProspectedDeposits[depKey] = new(depKey, DepositSurveyTier.Prospected, 0.95, order.CompletesAtTicks);
                            prospectedAny = true;
                        }
                    }
                    survey.Revision++;
                    pendingEvents.Add(new(order.SystemId, order.BodyId, order.OrderId, order.CompletesAtTicks,
                        ExtractionEngine.EventSurveyCompleted,
                        prospectedAny
                            ? $"Surface prospecting confirmed local deposit reserves on '{order.BodyId}'."
                            : $"Surface prospecting completed on '{order.BodyId}': no concentrated deposit at inspected point.",
                        ShouldInterrupt: false));
                }
            }
        }
    }

    private void AdvanceDueExtractionSites(
        HashSet<string> siteIds,
        long targetTicks,
        PlanetarySurveyPacks? surveyPacks,
        Dictionary<string, PlanetaryBodyDepositIndex> depositCache,
        List<TerrestrialEventSpec> pendingEvents)
    {
        List<ExtractionSiteRecord> sites;
        lock (gate)
        {
            sites = siteIds
                .Where(id => extractionSites.ContainsKey(id))
                .Select(id => extractionSites[id])
                .Where(s => s.LastUpdatedTicks < targetTicks
                    && s.Config.Enabled
                    && s.Bottleneck == ExtractionBottleneck.None
                    && s.EffectiveRateKgPerHour > 0)
                .OrderBy(s => s.SystemId, StringComparer.Ordinal)
                .ThenBy(s => s.BodyId, StringComparer.Ordinal)
                .ThenBy(s => s.EntityId, StringComparer.Ordinal)
                .ToList();
        }

        foreach (var site in sites)
        {
            var depositIndex = site.Config.TargetDepositId is not null
                ? GetOrCacheDepositIndex(site.SystemId, site.BodyId, depositCache, surveyPacks)
                : null;
            lock (gate)
            {
                if (!extractionSites.TryGetValue(site.EntityId, out var current))
                    continue;
                var rem = TryGetRemainingDepositLocked(current, depositIndex);
                var (updated, deltaKg, ev) = ExtractionEngine.AdvanceToTick(current, rem, targetTicks);
                if (deltaKg > 0 && updated.Config.TargetDepositId is { } depId)
                    AddDepositDepletionLocked(updated.SystemId, updated.BodyId, depId, deltaKg);

                // If a co-located EconomicFacility is bound to this entity, move extracted buffer into its LocationInventory cleanly.
                if (updated.StoredOutputKg > 1e-6 && economicFacilities.ContainsKey(updated.EntityId))
                {
                    var fac = FlushFacilityLocked(updated.EntityId);
                    var (nextInv, moved) = fac.Inventory.Deposit(updated.Config.CommodityId, updated.StoredOutputKg, allowPartial: true);
                    if (moved > 1e-6)
                    {
                        var nextFac = EconomicSimulationEngine.PullConstructionMaterials(fac with { Inventory = nextInv });
                        economicFacilities[updated.EntityId] = nextFac;
                        ScheduleFacilityLocked(nextFac);

                        var leftover = Math.Max(0.0, updated.StoredOutputKg - moved);
                        var nextBottleneck = updated.Bottleneck == ExtractionBottleneck.OutputStorageFull
                            && updated.Config.Enabled && (updated.Config.StorageCapacityKg - leftover) > 1e-4
                            ? ExtractionBottleneck.None
                            : updated.Bottleneck;
                        updated = updated with { StoredOutputKg = Math.Round(leftover, 4), Bottleneck = nextBottleneck };
                        if (nextBottleneck == ExtractionBottleneck.None)
                            ev = null;
                    }
                }

                extractionSites[site.EntityId] = updated;
                var remAfter = TryGetRemainingDepositLocked(updated, depositIndex);
                ScheduleBoundaryLocked(ScheduledBoundaryDomain.ExtractionSite, site.EntityId, ExtractionEngine.NextCausalTick(updated, remAfter));
                if (ev is { } emittedSpec)
                    pendingEvents.Add(emittedSpec);
            }
        }
    }

    private PlanetaryBodyDepositIndex GetOrCacheDepositIndex(
        string systemId,
        string bodyId,
        Dictionary<string, PlanetaryBodyDepositIndex> depositCache,
        PlanetarySurveyPacks? surveyPacks)
    {
        var key = BodyScopeKey(systemId, bodyId);
        if (!depositCache.TryGetValue(key, out var idx))
        {
            var summary = ResolveSummary(SystemId.Parse(systemId));
            idx = GetBodyDepositIndex(summary, bodyId, surveyPacks);
            depositCache[key] = idx;
        }
        return idx;
    }

    private double? TryGetRemainingDepositLocked(ExtractionSiteRecord site, PlanetaryBodyDepositIndex? depositIndex)
    {
        if (site.Config.TargetDepositId is not { } depId || depositIndex is null)
            return null;
        if (!depositIndex.TryGetExistingById(depId, out var dep))
            return 0.0;
        var key = $"{site.SystemId}/{site.BodyId}/{depId}";
        var used = depositDepletions.TryGetValue(key, out var d) ? d : 0.0;
        return Math.Max(0.0, dep.InitialReserveKg - used);
    }

    private void AddDepositDepletionLocked(string systemId, string bodyId, string depositId, double deltaKg)
    {
        var key = $"{systemId}/{bodyId}/{depositId}";
        depositDepletions[key] = (depositDepletions.TryGetValue(key, out var existing) ? existing : 0.0) + deltaKg;
    }
}
