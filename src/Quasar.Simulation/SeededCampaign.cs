using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Supported generator stage versions for pin verification during seeded campaign create and restore.</summary>
public sealed class UniverseGeneratorPins
{
    public static UniverseGeneratorPins Default { get; } = new(new Dictionary<string, ImmutableHashSet<uint>>(StringComparer.Ordinal)
    {
        [GalacticSectorRegistry.StageName] = [GalacticSectorRegistry.StageVersion],
        [StellarGenerator.StageName] = [StellarGenerator.StageVersion],
        [SystemFormationGenerator.StageName] = [SystemFormationGenerator.StageVersion],
        [SystemCatalogueBuilder.StageName] = [SystemCatalogueBuilder.StageVersion],
        [PlanetaryBackboneBuilder.StageName] = [1u, PlanetaryBackboneBuilder.StageVersion],
    });

    private readonly IReadOnlyDictionary<string, ImmutableHashSet<uint>> supported;

    public UniverseGeneratorPins(IReadOnlyDictionary<string, ImmutableHashSet<uint>> supportedVersions)
    {
        ArgumentNullException.ThrowIfNull(supportedVersions);
        supported = supportedVersions;
    }

    /// <summary>Validates that all required generator stages are pinned and executable in this build.</summary>
    public void Validate(UniverseManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var byStage = new Dictionary<string, GenerationStagePin>(StringComparer.Ordinal);
        foreach (var pin in manifest.Stages)
        {
            if (!byStage.TryAdd(pin.Name, pin))
                throw new InvalidDataException($"Duplicate generator pin for stage '{pin.Name}'.");
        }

        foreach (var (stage, versions) in supported)
        {
            if (!byStage.TryGetValue(stage, out var pin))
                throw new InvalidDataException(
                    $"Missing required generator pin for stage '{stage}'. Restore requires a manifest pinning stage '{stage}'.");
            if (!versions.Contains(pin.Version))
                throw new InvalidDataException(
                    $"Unsupported generator version {pin.Version} for stage '{stage}' (supported: {string.Join(", ", versions.Order())}). " +
                    "Use a compatible Quasar build or an explicit verified migration.");
        }

        foreach (var pin in manifest.Stages)
        {
            if (!supported.ContainsKey(pin.Name))
                throw new InvalidDataException(
                    $"Unknown generator stage pin '{pin.Name}' v{pin.Version}. Restore requires a compatible build.");
        }
    }
}

/// <summary>Sparse observer knowledge classification for a star system.</summary>
public enum SystemKnowledgeLevel
{
    Unknown = 0,
    Detected = 1,
    Visited = 2,
    Surveyed = 3,
}

/// <summary>Sparse durable knowledge record for one civilization or observer.</summary>
public sealed record CivilizationKnowledgeState(
    string ObserverId,
    ImmutableArray<string> DetectedSystems,
    ImmutableArray<string> VisitedSystems,
    ImmutableArray<string> SurveyedSystems,
    ImmutableArray<string> SurveyedBodies)
{
    public static CivilizationKnowledgeState CreateDefault(string observerId = "civ-sol")
    {
        if (string.IsNullOrWhiteSpace(observerId))
            throw new ArgumentException("Observer ID is required.", nameof(observerId));
        var sol = GalacticSectorRegistry.AuthoredSol.Id.Value;
        return new(observerId, [sol], [sol], [sol], []);
    }

    public SystemKnowledgeLevel SystemLevel(SystemId systemId)
    {
        var id = systemId.Value;
        if (!SurveyedSystems.IsDefault && SurveyedSystems.Contains(id, StringComparer.Ordinal))
            return SystemKnowledgeLevel.Surveyed;
        if (!VisitedSystems.IsDefault && VisitedSystems.Contains(id, StringComparer.Ordinal))
            return SystemKnowledgeLevel.Visited;
        if (!DetectedSystems.IsDefault && DetectedSystems.Contains(id, StringComparer.Ordinal))
            return SystemKnowledgeLevel.Detected;
        return SystemKnowledgeLevel.Unknown;
    }

    public bool IsBodySurveyed(ScopedBodyId bodyId) =>
        !SurveyedBodies.IsDefault && SurveyedBodies.Contains($"{bodyId.System.Value}/{bodyId.LocalId}", StringComparer.Ordinal);
}

/// <summary>
/// Sparse durable state for a single active system context.
/// Dormant generated systems have no delta entry at all (0 bytes persisted).
/// Generated systems omit body catalogues and reconstruct them deterministically from the pinned UniverseManifest.
/// </summary>
public sealed record SeededContextDelta(
    string SystemId,
    SectorAddress Sector,
    long ElapsedTicks,
    ImmutableArray<SpacecraftState> Spacecraft,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<CelestialBodyState> AuthoredBodies = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? PrimaryBodyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    SystemReferenceFrame? Frame = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? ReferenceEpoch = null);

/// <summary>Versioned checkpoint for a seeded multi-system campaign with bounded materialization.</summary>
public sealed record SeededCampaignCheckpoint(
    int FormatVersion,
    UniverseManifest Manifest,
    long AtTicks,
    long LastEventSequence,
    CampaignInterruption Interruption,
    ImmutableArray<SeededContextDelta> ActiveContexts,
    ImmutableArray<CampaignEvent> Events,
    ImmutableArray<CivilizationKnowledgeState> Knowledge,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<ScopedPlanetaryEntityRecord> PlanetaryEntities = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    EconomyStateDelta? Economy = null)
{
    public const int MinimumSupportedFormatVersion = 1;
    public const int CurrentFormatVersion = 2;
    public const int StorageFormatVersionBase = 1000;
    public static int CurrentStorageFormatVersion => StorageFormatVersionBase + CurrentFormatVersion;

    public static bool IsSeededStorageFormatVersion(int storageVersion) =>
        storageVersion >= StorageFormatVersionBase + MinimumSupportedFormatVersion
        && storageVersion <= StorageFormatVersionBase + CurrentFormatVersion;
}

/// <summary>
/// Headless seeded multi-system campaign combining deterministic lazy galaxy generation,
/// dynamic context activation/deactivation on the shared MultiSystemCampaign clock,
/// sparse civilization knowledge, and bounded manifest-based persistence without dormant catalogues.
/// </summary>
public sealed partial class SeededCampaign
{
    public const int DefaultMaxCachedCatalogues = 64;

    private readonly Lock gate = new();
    private readonly UniverseManifest manifest;
    private readonly GalacticSectorRegistry sectors;
    private readonly SystemCatalogueBuilder catalogueBuilder;
    private readonly PlanetaryBackboneCache backboneCache;
    private readonly MultiSystemCampaign simulation;
    private readonly Dictionary<string, SectorAddress> activeSectors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SectorAddress> knownSectors = new(StringComparer.Ordinal);
    private const int MaxKnownSectorEntries = 16_384;
    private readonly Dictionary<string, CivilizationKnowledgeState> knowledge = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScopedPlanetaryEntityRecord> planetaryEntities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, ScopedPlanetaryEntityRecord>> planetaryEntitiesByBody = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BodySpatialSlot> planetarySpatialIndexes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LinkedListNode<(string Key, GeneratedSystemCatalogue Catalogue)>> catalogueEntries = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Key, GeneratedSystemCatalogue Catalogue)> catalogueLru = new();
    private readonly int maxCachedCatalogues;
    private long cataloguesMaterialized;

    private SeededCampaign(
        UniverseManifest manifest,
        GalacticSectorRegistry sectors,
        SystemCatalogueBuilder catalogueBuilder,
        PlanetaryBackboneCache backboneCache,
        MultiSystemCampaign simulation,
        Dictionary<string, SectorAddress> activeSectors,
        Dictionary<string, CivilizationKnowledgeState> knowledge,
        Dictionary<string, ScopedPlanetaryEntityRecord> planetaryEntities,
        int maxCachedCatalogues)
    {
        this.manifest = manifest;
        this.sectors = sectors;
        this.catalogueBuilder = catalogueBuilder;
        this.backboneCache = backboneCache;
        this.simulation = simulation;
        this.activeSectors = activeSectors;
        this.knowledge = knowledge;
        this.planetaryEntities = planetaryEntities;
        foreach (var entity in planetaryEntities.Values)
            IndexBodyEntityLocked(entity);
        RebuildAllBoundariesLocked();
        this.maxCachedCatalogues = maxCachedCatalogues;
    }

    public UniverseManifest Manifest => manifest;
    public GalacticSectorRegistry Sectors => sectors;
    public PlanetaryBackboneCache Backbones => backboneCache;
    public MultiSystemCampaign Simulation => simulation;
    public long AtTicks => simulation.AtTicks;
    public long LastEventSequence => simulation.LastEventSequence;
    public int ActiveContextCount => simulation.ActiveContextCount;
    public int LoadedContextCount => simulation.LoadedContextCount;
    public long CataloguesMaterialized => Interlocked.Read(ref cataloguesMaterialized);

    public int CachedCatalogueCount
    {
        get { lock (gate) return catalogueEntries.Count; }
    }

    /// <summary>Creates a new seeded campaign, validating generator pins before returning.</summary>
    public static SeededCampaign Create(
        UniverseManifest manifest,
        CampaignInterruption interruption = CampaignInterruption.PauseOnArrival,
        UniverseGeneratorPins? supportedPins = null,
        bool includeDefaultSolKnowledge = true,
        int maxCachedCatalogues = DefaultMaxCachedCatalogues)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCachedCatalogues, 1);
        (supportedPins ?? UniverseGeneratorPins.Default).Validate(manifest);

        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);
        var backbones = new PlanetaryBackboneCache();
        var sim = MultiSystemCampaign.CreateForSeeded(0, 0, interruption, [], []);
        var knowledgeMap = new Dictionary<string, CivilizationKnowledgeState>(StringComparer.Ordinal);
        if (includeDefaultSolKnowledge)
        {
            var solCiv = CivilizationKnowledgeState.CreateDefault();
            knowledgeMap[solCiv.ObserverId] = solCiv;
        }
        var created = new SeededCampaign(manifest, sectors, builder, backbones, sim, new(StringComparer.Ordinal), knowledgeMap,
            new(StringComparer.Ordinal), maxCachedCatalogues);
        if (includeDefaultSolKnowledge)
        {
            lock (created.gate)
                created.InitializeDefaultSolEconomyLocked();
        }
        return created;
    }

    /// <summary>
    /// Lazily inspects a system's generated catalogue using a bounded LRU cache.
    /// Reading/inspecting a system NEVER activates a simulation context or alters the clock.
    /// </summary>
    public GeneratedSystemCatalogue InspectSystem(SystemSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        lock (gate)
        {
            if (catalogueEntries.TryGetValue(summary.Id.Value, out var node))
            {
                catalogueLru.Remove(node);
                catalogueLru.AddFirst(node);
                return node.Value.Catalogue;
            }
        }

        var built = catalogueBuilder.Build(summary);
        Interlocked.Increment(ref cataloguesMaterialized);

        lock (gate)
        {
            if (catalogueEntries.TryGetValue(summary.Id.Value, out var existing))
            {
                catalogueLru.Remove(existing);
                catalogueLru.AddFirst(existing);
                return existing.Value.Catalogue;
            }

            while (catalogueEntries.Count >= maxCachedCatalogues && catalogueLru.Last is { } victim)
            {
                catalogueLru.RemoveLast();
                catalogueEntries.Remove(victim.Value.Key);
            }
            var added = catalogueLru.AddFirst((summary.Id.Value, built));
            catalogueEntries[summary.Id.Value] = added;
            return built;
        }
    }

    /// <summary>Looks up a system by ID and optional sector hint, then inspects its catalogue lazily.</summary>
    public GeneratedSystemCatalogue InspectSystem(SystemId systemId, SectorAddress? sectorHint = null)
    {
        var summary = ResolveSummary(systemId, sectorHint);
        return InspectSystem(summary);
    }

    /// <summary>Resolves a body's planetary geography without activating a simulation context.</summary>
    public PlanetaryGeography.PlanetaryWorld InspectBodyGeography(SystemSummary summary, string localBodyId,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        var cat = InspectSystem(summary);
        IPlanetaryEnvironmentProviderRegistry registry = summary.IsAuthored && summary.Id == GalacticSectorRegistry.AuthoredSol.Id
            ? new CompositeSolEnvironmentRegistry(manifest, cat, backboneCache, surveyPacks)
            : new GeneratedPlanetaryEnvironmentRegistry(manifest, cat, backboneCache);
        var geography = new PlanetaryGeography(cat.Definition.Catalogue.Bodies, packs: surveyPacks, providers: registry);
        return geography.Resolve(localBodyId);
    }

    /// <summary>Dynamically activates a system on the shared simulation clock with optional spacecraft.</summary>
    public void ActivateSystem(SystemSummary summary, IEnumerable<SpacecraftState>? spacecraft = null)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var cat = InspectSystem(summary);
        var ships = spacecraft is null ? ImmutableArray<SpacecraftState>.Empty : [.. spacecraft];
        var atTicks = simulation.AtTicks;
        var movement = MovementExecution.RestoreWithCatalogue(cat.Definition.Catalogue, atTicks, ships);
        lock (gate)
        {
            simulation.ActivateContext(cat.Definition, movement);
            activeSectors[summary.Id.Value] = summary.Sector;
            RememberSectorLocked(summary.Id.Value, summary.Sector);
        }
    }

    /// <summary>
    /// Spawns a vessel of the requested class near an anchor body in any star system.
    /// Automatically activates a dormant system at the current campaign clock and marks it visited for the observer.
    /// </summary>
    public SpawnedVesselResult SpawnVessel(
        SystemSummary summary,
        string vesselClass,
        string? anchorBodyId = null,
        string? customName = null,
        string? explicitShipId = null,
        string? observerIdToMarkVisited = "civ-sol")
    {
        ArgumentNullException.ThrowIfNull(summary);
        var cat = InspectSystem(summary);
        SpawnedVesselResult spawned;
        lock (gate)
        {
            if (!simulation.ContainsContext(summary.Id))
            {
                var movement = MovementExecution.RestoreWithCatalogue(cat.Definition.Catalogue, simulation.AtTicks, []);
                simulation.ActivateContext(cat.Definition, movement);
                activeSectors[summary.Id.Value] = summary.Sector;
                RememberSectorLocked(summary.Id.Value, summary.Sector);
            }
            spawned = simulation.SpawnVessel(summary.Id, vesselClass, anchorBodyId, customName, explicitShipId);
        }

        if (!string.IsNullOrWhiteSpace(observerIdToMarkVisited))
        {
            var currentLevel = GetKnowledge(observerIdToMarkVisited).SystemLevel(summary.Id);
            if (currentLevel < SystemKnowledgeLevel.Visited)
                RecordKnowledge(observerIdToMarkVisited, summary.Id, SystemKnowledgeLevel.Visited, sectorHint: summary.Sector);
        }

        return spawned;
    }

    /// <summary>Deactivates a spacecraft-free system context, removing it from active scheduling and persistence.</summary>
    public bool DeactivateSystem(SystemId systemId)
    {
        lock (gate)
        {
            var removed = simulation.DeactivateContext(systemId);
            if (removed)
                activeSectors.Remove(systemId.Value);
            return removed;
        }
    }

    public CampaignAdvance AdvanceTo(long deadline) => AdvanceTo(deadline, surveyPacks: null);

    public CampaignAdvance AdvanceTo(long deadline, PlanetarySurveyPacks? surveyPacks)
    {
        if (deadline < simulation.AtTicks)
            throw new ArgumentOutOfRangeException(nameof(deadline), "Campaign clock cannot move backward.");

        // O(1) fast path: zero scheduled terrestrial, survey, extractor, or industrial boundaries -> zero overhead.
        bool hasAny;
        lock (gate)
            hasAny = HasScheduledBoundariesLocked();
        if (!hasAny)
            return simulation.AdvanceTo(deadline);

        var allEvents = ImmutableArray.CreateBuilder<CampaignEvent>();
        var totalProbes = 0;
        var totalCommits = 0;
        var worldCache = new Dictionary<string, PlanetaryGeography.PlanetaryWorld>(StringComparer.Ordinal);
        var depositCache = new Dictionary<string, PlanetaryBodyDepositIndex>(StringComparer.Ordinal);
        var iterations = 0;

        while (simulation.AtTicks < deadline && iterations++ < MaxSchedulerIterationsPerAdvance)
        {
            long? nextBoundary;
            lock (gate)
                nextBoundary = PeekNextBoundaryTickLocked(deadline);
            var stepTarget = nextBoundary is { } nb
                ? Math.Max(simulation.AtTicks, Math.Min(deadline, nb))
                : deadline;

            var sub = simulation.AdvanceTo(stepTarget);
            totalProbes += sub.ContextProbes;
            totalCommits += sub.ContextCommits;
            allEvents.AddRange(sub.Events);

            List<BoundaryKey> dueKeys;
            lock (gate)
                dueKeys = PopDueBoundariesLocked(sub.AtTicks);

            var domainInterrupted = false;
            if (dueKeys.Count > 0)
            {
                domainInterrupted = ProcessScheduledBoundariesAt(
                    sub.AtTicks, dueKeys, surveyPacks, worldCache, depositCache, allEvents);
            }

            if (sub.Interrupted || domainInterrupted)
            {
                FlushMovingPlanetaryEntitiesTo(sub.AtTicks, surveyPacks, worldCache, allEvents);
                return new(sub.AtTicks, true, allEvents.ToImmutable(), totalProbes, totalCommits);
            }

            if (sub.AtTicks >= deadline)
                break;
        }

        FlushMovingPlanetaryEntitiesTo(simulation.AtTicks, surveyPacks, worldCache, allEvents);
        return new(simulation.AtTicks, false, allEvents.ToImmutable(), totalProbes, totalCommits);
    }

    private void FlushMovingPlanetaryEntitiesTo(
        long targetTicks,
        PlanetarySurveyPacks? surveyPacks,
        Dictionary<string, PlanetaryGeography.PlanetaryWorld> worldCache,
        ImmutableArray<CampaignEvent>.Builder emitted)
    {
        HashSet<string>? movingIds = null;
        lock (gate)
        {
            foreach (var key in activeBoundaries.Keys)
            {
                if (key.Domain == ScheduledBoundaryDomain.PlanetaryEntity)
                    (movingIds ??= new HashSet<string>(StringComparer.Ordinal)).Add(key.Id);
            }
        }
        if (movingIds is null || movingIds.Count == 0)
            return;

        var pendingEvents = new List<TerrestrialEventSpec>();
        AdvanceSpecificPlanetaryEntities(movingIds, targetTicks, surveyPacks, worldCache, pendingEvents);
        if (pendingEvents.Count == 0)
            return;

        pendingEvents.Sort((a, b) =>
        {
            var cmp = a.AtTicks.CompareTo(b.AtTicks);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.SystemId, b.SystemId);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.EntityId, b.EntityId);
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(a.Kind, b.Kind);
        });
        foreach (var spec in pendingEvents)
            emitted.Add(simulation.AppendExternalEvent(spec.SystemId, spec.EntityId, spec.AtTicks, spec.Kind));
    }

    private void AdvanceSpecificPlanetaryEntities(
        HashSet<string> entityIds,
        long targetTicks,
        PlanetarySurveyPacks? surveyPacks,
        Dictionary<string, PlanetaryGeography.PlanetaryWorld> worldCache,
        List<TerrestrialEventSpec> pendingEvents)
    {
        List<ScopedPlanetaryEntityRecord> moving;
        lock (gate)
        {
            moving = new List<ScopedPlanetaryEntityRecord>(entityIds.Count);
            foreach (var id in entityIds)
            {
                if (planetaryEntities.TryGetValue(id, out var entity) && PlanetaryOperationsEngine.IsActiveMoving(entity))
                    moving.Add(entity);
            }
        }
        if (moving.Count == 0) return;

        // Deterministic entity order across bodies so simultaneous events commit identically on every run.
        moving.Sort((a, b) =>
        {
            var cmp = string.CompareOrdinal(a.SystemId, b.SystemId);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.BodyId, b.BodyId);
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(a.Id, b.Id);
        });

        var updatedList = new List<(ScopedPlanetaryEntityRecord Record, PlanetarySpatialRegion? Region, PlanetaryGeography.PlanetaryWorld World, bool Arrived)>(moving.Count);

        foreach (var entity in moving)
        {
            var bodyKey = BodyScopeKey(entity.SystemId, entity.BodyId);
            if (!worldCache.TryGetValue(bodyKey, out var world))
            {
                var summary = ResolveSummary(SystemId.Parse(entity.SystemId));
                world = InspectBodyGeography(summary, entity.BodyId, surveyPacks);
                worldCache[bodyKey] = world;
            }

            var updated = PlanetaryOperationsEngine.AdvanceEntityToTick(entity, world, targetTicks, pendingEvents);
            var arrived = entity.ActiveRoute is not null && updated.ActiveRoute is null;
            PlanetarySpatialRegion? region = null;
            if (world.Shape is { } shape && shape.SupportsGeodeticCoordinates())
            {
                var sampled = PlanetaryOperationsEngine.SampleEntity(updated, world, targetTicks);
                region = sampled.SpatialRegion;
            }
            updatedList.Add((updated, region, world, arrived));
        }

        // Commit updated records, reschedule next boundary in min-heap, and sync spatial slots cleanly.
        var slotUpdates = new List<(BodySpatialSlot Slot, PlanetarySpatialEntry Entry)>();
        lock (gate)
        {
            foreach (var (updated, region, _, _) in updatedList)
            {
                if (!planetaryEntities.ContainsKey(updated.Id)) continue;
                planetaryEntities[updated.Id] = updated;
                IndexBodyEntityLocked(updated);
                ScheduleBoundaryLocked(ScheduledBoundaryDomain.PlanetaryEntity, updated.Id, PlanetaryOperationsEngine.NextEventTick(updated));
                var bodyKey = BodyScopeKey(updated.SystemId, updated.BodyId);
                if (region is not null && planetarySpatialIndexes.TryGetValue(bodyKey, out var slot))
                    slotUpdates.Add((slot, new(updated.Id, updated.Kind, region)));
            }
        }
        foreach (var (slot, entry) in slotUpdates)
            slot.Upsert(entry);

        // Immediately advance any transport orders whose carrier just reached its waypoint/facility.
        foreach (var (updated, _, world, arrived) in updatedList)
        {
            if (arrived && CargoHoldSpec.IsPlanetaryCargoCarrier(updated.Kind))
                OnPlanetaryEntityArrivedForLogistics(updated.Id, world, targetTicks, pendingEvents);
        }
    }

    public string? TryGetPlanetaryEntityLabel(string entityId)
    {
        lock (gate)
            return planetaryEntities.TryGetValue(entityId, out var rec) ? rec.Label : null;
    }

    public BodyTerrestrialSummary GetBodyTerrestrialSummary(SystemId systemId, string bodyId)
    {
        var key = BodyScopeKey(systemId.Value, bodyId);
        lock (gate)
        {
            if (!planetaryEntitiesByBody.TryGetValue(key, out var map) || map.Count == 0)
                return BodyTerrestrialSummary.Empty(bodyId);
            return SummarizeBodyLocked(bodyId, map.Values);
        }
    }

    public SystemTerrestrialSummary GetSystemTerrestrialSummary(SystemId systemId, Func<string, bool>? isBodyVisible = null)
    {
        var sysPrefix = systemId.Value;
        var byBody = ImmutableArray.CreateBuilder<BodyTerrestrialSummary>();
        var entries = ImmutableArray.CreateBuilder<TerrestrialTreeEntry>();
        int ground = 0, ships = 0, subs = 0, air = 0, fac = 0, active = 0, total = 0;

        lock (gate)
        {
            var matchingBodies = new SortedDictionary<string, List<ScopedPlanetaryEntityRecord>>(StringComparer.Ordinal);
            foreach (var entity in planetaryEntities.Values)
            {
                if (!string.Equals(entity.SystemId, sysPrefix, StringComparison.Ordinal)) continue;
                if (isBodyVisible is not null && !isBodyVisible(entity.BodyId)) continue;
                if (!matchingBodies.TryGetValue(entity.BodyId, out var list))
                    matchingBodies[entity.BodyId] = list = new List<ScopedPlanetaryEntityRecord>();
                list.Add(entity);
            }

            foreach (var (bodyId, list) in matchingBodies)
            {
                var summary = SummarizeBodyLocked(bodyId, list);
                byBody.Add(summary);
                ground += summary.GroundUnits;
                ships += summary.SurfaceVessels;
                subs += summary.Submarines;
                air += summary.AtmosphericCraft;
                fac += summary.Facilities;
                active += summary.ActiveOrders;
                total += summary.TotalEntities;

                foreach (var rec in list.OrderBy(e => e.PlacedAtTicks).ThenBy(e => e.Id, StringComparer.Ordinal))
                {
                    entries.Add(new(
                        rec.Id,
                        rec.SystemId,
                        rec.BodyId,
                        PlanetaryEntityArchetypes.KeyOf(rec.Kind),
                        rec.EffectiveMobility.Domain.ToString(),
                        rec.Label,
                        rec.EffectiveQuantity,
                        rec.OperationalState.ToString(),
                        rec.EffectiveOwnerId,
                        rec.ParentOrganizationId));
                }
            }
        }

        return new(sysPrefix, ground, ships, subs, air, fac, active, total, byBody.ToImmutable(), entries.ToImmutable());
    }

    public ImmutableArray<SystemId> GetPlanetaryEntitySystemIds()
    {
        lock (gate)
        {
            if (planetaryEntities.Count == 0) return [];
            var seen = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var entity in planetaryEntities.Values)
                seen.Add(entity.SystemId);
            var builder = ImmutableArray.CreateBuilder<SystemId>(seen.Count);
            foreach (var idText in seen)
                builder.Add(SystemId.Parse(idText));
            return builder.MoveToImmutable();
        }
    }

    public int CountVisiblePlanetaryEntities(SystemId systemId, Func<string, bool>? isBodyVisible = null)
    {
        var sysPrefix = systemId.Value;
        var count = 0;
        lock (gate)
        {
            if (planetaryEntities.Count == 0) return 0;
            foreach (var entity in planetaryEntities.Values)
            {
                if (!string.Equals(entity.SystemId, sysPrefix, StringComparison.Ordinal)) continue;
                if (isBodyVisible is not null && !isBodyVisible(entity.BodyId)) continue;
                count++;
            }
        }
        return count;
    }

    private static BodyTerrestrialSummary SummarizeBodyLocked(string bodyId, IEnumerable<ScopedPlanetaryEntityRecord> items)
    {
        int ground = 0, ships = 0, subs = 0, air = 0, fac = 0, active = 0, total = 0;
        foreach (var rec in items)
        {
            total++;
            if (PlanetaryOperationsEngine.IsActiveMoving(rec)) active++;
            switch (rec.Kind)
            {
                case PlanetaryEntityKind.TankCompany:
                case PlanetaryEntityKind.GroundVehicle:
                case PlanetaryEntityKind.CargoRover:
                    ground++;
                    break;
                case PlanetaryEntityKind.NavalShip:
                case PlanetaryEntityKind.CargoShip:
                    ships++;
                    break;
                case PlanetaryEntityKind.Submarine:
                    subs++;
                    break;
                case PlanetaryEntityKind.AtmosphericCraft:
                case PlanetaryEntityKind.AtmosphericVehicle:
                case PlanetaryEntityKind.CargoAircraft:
                    air++;
                    break;
                default:
                    fac++;
                    break;
            }
        }
        return new(bodyId, ground, ships, subs, air, fac, active, total);
    }

    public CivilizationKnowledgeState GetKnowledge(string observerId)
    {
        lock (gate)
        {
            return knowledge.TryGetValue(observerId, out var state)
                ? state
                : new(observerId, [], [], [], []);
        }
    }

    public ImmutableArray<CivilizationKnowledgeState> AllKnowledge()
    {
        lock (gate)
            return [.. knowledge.Values.OrderBy(k => k.ObserverId, StringComparer.Ordinal)];
    }

    public void RecordKnowledge(string observerId, SystemId systemId, SystemKnowledgeLevel level,
        ScopedBodyId? surveyedBody = null, SectorAddress? sectorHint = null)
    {
        if (string.IsNullOrWhiteSpace(observerId))
            throw new ArgumentException("Observer ID is required.", nameof(observerId));
        if (!Enum.IsDefined(level))
            throw new ArgumentOutOfRangeException(nameof(level));
        lock (gate)
        {
            if (sectorHint is { } hint)
                RememberSectorLocked(systemId.Value, hint);
            var current = knowledge.TryGetValue(observerId, out var existing)
                ? existing
                : new CivilizationKnowledgeState(observerId, [], [], [], []);

            var detected = new SortedSet<string>(current.DetectedSystems.IsDefault ? [] : current.DetectedSystems, StringComparer.Ordinal);
            var visited = new SortedSet<string>(current.VisitedSystems.IsDefault ? [] : current.VisitedSystems, StringComparer.Ordinal);
            var surveyed = new SortedSet<string>(current.SurveyedSystems.IsDefault ? [] : current.SurveyedSystems, StringComparer.Ordinal);
            var bodies = new SortedSet<string>(current.SurveyedBodies.IsDefault ? [] : current.SurveyedBodies, StringComparer.Ordinal);

            if (level >= SystemKnowledgeLevel.Detected) detected.Add(systemId.Value);
            if (level >= SystemKnowledgeLevel.Visited) visited.Add(systemId.Value);
            if (level >= SystemKnowledgeLevel.Surveyed) surveyed.Add(systemId.Value);
            if (surveyedBody is { } body)
            {
                if (body.System != systemId)
                    throw new ArgumentException("Surveyed body belongs to a different system.", nameof(surveyedBody));
                bodies.Add($"{body.System.Value}/{body.LocalId}");
            }

            knowledge[observerId] = new(observerId, [.. detected], [.. visited], [.. surveyed], [.. bodies]);
        }
    }

    public ImmutableArray<ScopedPlanetaryEntityRecord> GetPlanetaryEntities(SystemId systemId, string bodyId)
    {
        var key = BodyScopeKey(systemId.Value, bodyId);
        lock (gate)
        {
            if (!planetaryEntitiesByBody.TryGetValue(key, out var bodyMap) || bodyMap.Count == 0)
                return [];
            return [.. bodyMap.Values
                .OrderBy(e => e.PlacedAtTicks)
                .ThenBy(e => e.Id, StringComparer.Ordinal)];
        }
    }

    public ScopedPlanetaryEntityRecord PlacePlanetaryEntity(
        SystemId systemId,
        string bodyId,
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryEntityKind kind,
        GeodeticPosition location,
        double headingRadians,
        double? depthMetres = null,
        string? label = null,
        int? quantity = null,
        double? altitudeKm = null,
        PlanetaryMobilityProfile? mobilityProfile = null,
        string? ownerId = null,
        string? parentOrganizationId = null,
        PlanetaryNotificationPreferences? notifications = null)
    {
        mobilityProfile?.Validate();
        var evaluation = ValidatePlanetaryPlacement(systemId, bodyId, world, kind, location, headingRadians, depthMetres,
            excludeEntityId: null, mobilityProfile, altitudeKm);
        if (!evaluation.IsValid || evaluation.SpatialRegion is null)
            throw new ArgumentException(evaluation.Reason);

        var archetype = PlanetaryEntityArchetypes.Get(kind);
        var effectiveMobility = mobilityProfile ?? archetype.Mobility;
        var datumId = world.Shape?.DatumId ?? $"{bodyId}-datum";
        var id = $"surface-{Guid.NewGuid():N}";
        var nowTicks = simulation.AtTicks;
        var isFixedWing = effectiveMobility.Domain == PlanetaryPlacementDomain.Atmospheric && !effectiveMobility.CanHover;
        var initialState = !effectiveMobility.IsMobile
            ? PlanetaryOperationalState.Stationary
            : isFixedWing
                ? PlanetaryOperationalState.Loitering
                : PlanetaryOperationalState.Holding;
        var initialSpeed = isFixedWing ? effectiveMobility.CruiseSpeedMps * 0.85 : 0.0;

        var record = new ScopedPlanetaryEntityRecord(
            Id: id,
            SystemId: systemId.Value,
            BodyId: bodyId,
            DatumId: datumId,
            Kind: kind,
            Label: string.IsNullOrWhiteSpace(label) ? archetype.Label : label.Trim(),
            Dimensions: archetype.DefaultDimensions,
            Location: evaluation.ResolvedLocation,
            HeadingRadians: PlanetaryGeodesics.NormalizeHeading(headingRadians),
            DepthMetres: evaluation.DepthMetres,
            PlacedAtTicks: nowTicks,
            OwnerId: string.IsNullOrWhiteSpace(ownerId) ? "civ-sol" : ownerId.Trim(),
            ParentOrganizationId: string.IsNullOrWhiteSpace(parentOrganizationId) ? null : parentOrganizationId.Trim(),
            Quantity: quantity is > 0 ? quantity.Value : archetype.DefaultQuantity,
            MobilityProfile: mobilityProfile,
            CurrentSpeedMps: initialSpeed,
            OrderedSpeedMps: initialSpeed,
            OrderedHeadingRadians: PlanetaryGeodesics.NormalizeHeading(headingRadians),
            TargetDepthMetres: archetype.AllowDepthControl ? evaluation.DepthMetres : null,
            TargetAltitudeKm: effectiveMobility.Domain == PlanetaryPlacementDomain.Atmospheric ? evaluation.ResolvedLocation.HeightKm : null,
            OperationalState: initialState,
            StatusReason: isFixedWing ? $"Airborne loiter at {evaluation.ResolvedLocation.HeightKm:0.2} km." : evaluation.Reason,
            Notifications: notifications ?? (CargoHoldSpec.IsPlanetaryCargoCarrier(kind)
                ? new PlanetaryNotificationPreferences(InterruptOnArrival: false, InterruptOnWaypoint: false, InterruptOnObstruction: true, InterruptOnVerticalComplete: false, RecordEvents: false)
                : PlanetaryNotificationPreferences.Default),
            LastUpdatedTicks: nowTicks,
            CargoHold: CargoHoldSpec.TryForPlanetaryEntity(kind) is { } holdSpec
                ? LocationInventory.CreateEmpty(id, string.IsNullOrWhiteSpace(ownerId) ? "civ-sol" : ownerId.Trim(),
                    holdSpec.ToPoolCapacities())
                : null);

        var bodyKey = BodyScopeKey(systemId.Value, bodyId);
        BodySpatialSlot? slot;
        lock (gate)
        {
            planetaryEntities[id] = record;
            IndexBodyEntityLocked(record);
            planetarySpatialIndexes.TryGetValue(bodyKey, out slot);
        }
        slot?.Upsert(new(id, kind, evaluation.SpatialRegion));
        return record;
    }

    public ScopedPlanetaryEntityRecord ConfigurePlanetaryEntity(
        SystemId systemId,
        string bodyId,
        string entityId,
        PlanetaryGeography.PlanetaryWorld world,
        string? label = null,
        int? quantity = null,
        PlanetaryMobilityProfile? mobilityProfile = null,
        string? parentOrganizationId = null,
        PlanetaryNotificationPreferences? notifications = null)
    {
        var existing = RequirePlanetaryEntity(systemId, bodyId, entityId);
        mobilityProfile?.Validate();

        var nextMobility = mobilityProfile ?? existing.MobilityProfile;
        if (mobilityProfile is not null)
        {
            var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, mobilityProfile, existing.Dimensions,
                existing.Location, existing.DepthMetres,
                mobilityProfile.Domain == PlanetaryPlacementDomain.Atmospheric ? existing.Location.HeightKm : null);
            if (!eval.IsTraversable)
                throw new ArgumentException($"Updated mobility profile is invalid at current location: {eval.Reason}");
        }

        var updated = existing with
        {
            Label = !string.IsNullOrWhiteSpace(label) ? label.Trim() : existing.Label,
            Quantity = quantity is > 0 ? quantity.Value : existing.Quantity,
            MobilityProfile = nextMobility,
            ParentOrganizationId = parentOrganizationId is not null
                ? (string.IsNullOrWhiteSpace(parentOrganizationId) ? null : parentOrganizationId.Trim())
                : existing.ParentOrganizationId,
            Notifications = notifications ?? existing.Notifications,
        };
        CommitPlanetaryEntityUpdate(updated, world);
        return updated;
    }

    public PlanetaryRoutePlan PreviewPlanetaryRoute(
        SystemId systemId,
        string bodyId,
        string entityId,
        PlanetaryGeography.PlanetaryWorld world,
        IReadOnlyList<PlanetaryWaypoint> waypoints,
        PlanetaryRouteMode mode,
        double? orderedSpeedMps = null,
        double? targetDepthMetres = null,
        double? targetAltitudeKm = null,
        CancellationToken cancellationToken = default)
    {
        var existing = RequirePlanetaryEntity(systemId, bodyId, entityId);
        var live = PlanetaryOperationsEngine.SampleEntity(existing, world, simulation.AtTicks);
        var normalized = orderedSpeedMps is { } s && s > 0
            ? waypoints.Select(w => w.SpeedMps is null ? w with { SpeedMps = s } : w).ToArray()
            : waypoints;
        return PlanetaryRouting.PlanRoute(
            world,
            existing.EffectiveMobility,
            existing.Dimensions,
            live.Location,
            normalized,
            mode,
            targetDepthMetres ?? live.DepthMetres,
            targetAltitudeKm ?? live.AltitudeKm,
            cancellationToken: cancellationToken);
    }

    public ScopedPlanetaryEntityRecord IssuePlanetaryDirectOrder(
        SystemId systemId,
        string bodyId,
        string entityId,
        PlanetaryGeography.PlanetaryWorld world,
        double headingDegrees,
        double orderedSpeedMps,
        double? targetDepthMetres = null,
        double? targetAltitudeKm = null)
    {
        var existing = RequirePlanetaryEntity(systemId, bodyId, entityId);
        var updated = PlanetaryOperationsEngine.IssueDirectOrder(existing, world, simulation.AtTicks,
            headingDegrees, orderedSpeedMps, targetDepthMetres, targetAltitudeKm);
        CommitPlanetaryEntityUpdate(updated, world);
        return updated;
    }

    public (ScopedPlanetaryEntityRecord Updated, PlanetaryRoutePlan Plan) IssuePlanetaryRouteOrder(
        SystemId systemId,
        string bodyId,
        string entityId,
        PlanetaryGeography.PlanetaryWorld world,
        IReadOnlyList<PlanetaryWaypoint> waypoints,
        PlanetaryRouteMode mode,
        double? orderedSpeedMps = null,
        double? targetDepthMetres = null,
        double? targetAltitudeKm = null,
        CancellationToken cancellationToken = default)
    {
        var existing = RequirePlanetaryEntity(systemId, bodyId, entityId);
        var (updated, plan) = PlanetaryOperationsEngine.IssueRouteOrder(existing, world, simulation.AtTicks,
            waypoints, mode, orderedSpeedMps, targetDepthMetres, targetAltitudeKm, cancellationToken);
        CommitPlanetaryEntityUpdate(updated, world);
        return (updated, plan);
    }

    public ScopedPlanetaryEntityRecord UpdatePlanetaryEntityControls(
        SystemId systemId,
        string bodyId,
        string entityId,
        PlanetaryGeography.PlanetaryWorld world,
        double? orderedSpeedMps = null,
        double? headingDegrees = null,
        double? targetDepthMetres = null,
        double? targetAltitudeKm = null)
    {
        var existing = RequirePlanetaryEntity(systemId, bodyId, entityId);
        var updated = PlanetaryOperationsEngine.UpdateActiveControls(existing, world, simulation.AtTicks,
            orderedSpeedMps, headingDegrees, targetDepthMetres, targetAltitudeKm);
        CommitPlanetaryEntityUpdate(updated, world);
        return updated;
    }

    public ScopedPlanetaryEntityRecord StopPlanetaryEntity(
        SystemId systemId,
        string bodyId,
        string entityId,
        PlanetaryGeography.PlanetaryWorld world,
        string action = "stop")
    {
        lock (gate)
        {
            var existing = RequirePlanetaryEntity(systemId, bodyId, entityId);
            var updated = PlanetaryOperationsEngine.IssueStopHoldLoiterCancel(existing, world, simulation.AtTicks, action);
            CommitPlanetaryEntityUpdate(updated, world);

            if (string.Equals(action?.Trim(), "cancel", StringComparison.OrdinalIgnoreCase)
                && FindActiveHaulLocked(entityId) is { } haul)
            {
                CancelTransportOrder(haul.OrderId);
            }

            return updated;
        }
    }

    public ScopedPlanetaryEntityRecord RepositionPlanetaryEntity(
        SystemId systemId,
        string bodyId,
        string entityId,
        PlanetaryGeography.PlanetaryWorld world,
        GeodeticPosition location,
        double headingRadians,
        double? depthMetres = null,
        double? altitudeKm = null)
    {
        var existing = RequirePlanetaryEntity(systemId, bodyId, entityId);
        var evaluation = ValidatePlanetaryPlacement(systemId, bodyId, world, existing.Kind, location, headingRadians,
            depthMetres ?? existing.DepthMetres, excludeEntityId: entityId, existing.MobilityProfile, altitudeKm);
        if (!evaluation.IsValid || evaluation.SpatialRegion is null)
            throw new ArgumentException(evaluation.Reason);

        var profile = existing.EffectiveMobility;
        var isFixedWing = profile.Domain == PlanetaryPlacementDomain.Atmospheric && !profile.CanHover;
        var updated = existing with
        {
            Location = evaluation.ResolvedLocation,
            HeadingRadians = PlanetaryGeodesics.NormalizeHeading(headingRadians),
            DepthMetres = evaluation.DepthMetres,
            CurrentSpeedMps = isFixedWing ? profile.CruiseSpeedMps * 0.85 : 0,
            OrderedSpeedMps = isFixedWing ? profile.CruiseSpeedMps * 0.85 : 0,
            OrderedHeadingRadians = PlanetaryGeodesics.NormalizeHeading(headingRadians),
            TargetDepthMetres = existing.Kind == PlanetaryEntityKind.Submarine ? evaluation.DepthMetres : existing.TargetDepthMetres,
            TargetAltitudeKm = profile.Domain == PlanetaryPlacementDomain.Atmospheric ? evaluation.ResolvedLocation.HeightKm : existing.TargetAltitudeKm,
            OperationalState = !profile.IsMobile ? PlanetaryOperationalState.Stationary : isFixedWing ? PlanetaryOperationalState.Loitering : PlanetaryOperationalState.Holding,
            StatusReason = "Developer repositioned.",
            ActiveRoute = null,
            DirectOrder = null,
            VerticalTransition = null,
            LastUpdatedTicks = simulation.AtTicks,
        };
        CommitPlanetaryEntityUpdate(updated, world, evaluation.SpatialRegion);
        return updated;
    }

    private ScopedPlanetaryEntityRecord RequirePlanetaryEntity(SystemId systemId, string bodyId, string entityId)
    {
        lock (gate)
        {
            if (!planetaryEntities.TryGetValue(entityId, out var existing)
                || !string.Equals(existing.SystemId, systemId.Value, StringComparison.Ordinal)
                || !string.Equals(existing.BodyId, bodyId, StringComparison.Ordinal))
                throw new KeyNotFoundException("Placed planetary entity was not found on this body.");
            return existing;
        }
    }

    private void CommitPlanetaryEntityUpdate(
        ScopedPlanetaryEntityRecord updated,
        PlanetaryGeography.PlanetaryWorld world,
        PlanetarySpatialRegion? precomputedRegion = null)
    {
        var region = precomputedRegion ?? (world.Shape is { } shape && shape.SupportsGeodeticCoordinates()
            ? PlanetaryOperationsEngine.SampleEntity(updated, world, simulation.AtTicks).SpatialRegion
            : null);

        var bodyKey = BodyScopeKey(updated.SystemId, updated.BodyId);
        BodySpatialSlot? slot;
        lock (gate)
        {
            planetaryEntities[updated.Id] = updated;
            IndexBodyEntityLocked(updated);
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.PlanetaryEntity, updated.Id, PlanetaryOperationsEngine.NextEventTick(updated));
            planetarySpatialIndexes.TryGetValue(bodyKey, out slot);
        }
        if (region is not null)
            slot?.Upsert(new(updated.Id, updated.Kind, region));
    }

    public bool RemovePlanetaryEntity(SystemId systemId, string bodyId, string entityId)
    {
        var bodyKey = BodyScopeKey(systemId.Value, bodyId);
        BodySpatialSlot? slot;
        var bodyEmptied = false;
        lock (gate)
        {
            if (!planetaryEntities.TryGetValue(entityId, out var existing)
                || !string.Equals(existing.SystemId, systemId.Value, StringComparison.Ordinal)
                || !string.Equals(existing.BodyId, bodyId, StringComparison.Ordinal))
                return false;
            planetaryEntities.Remove(entityId);
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.PlanetaryEntity, entityId, null);
            RemoveExtractionSiteLocked(entityId);
            RemoveEconomicFacilityLocked(entityId);
            if (planetaryEntitiesByBody.TryGetValue(bodyKey, out var bodyMap))
            {
                bodyMap.Remove(entityId);
                if (bodyMap.Count == 0)
                {
                    planetaryEntitiesByBody.Remove(bodyKey);
                    bodyEmptied = true;
                }
            }
            if (planetarySpatialIndexes.TryGetValue(bodyKey, out slot) && bodyEmptied)
                planetarySpatialIndexes.Remove(bodyKey);
        }
        slot?.Remove(entityId);
        return true;
    }

    public PlanetaryPlacementEvaluation ValidatePlanetaryPlacement(
        SystemId systemId,
        string bodyId,
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryEntityKind kind,
        GeodeticPosition location,
        double headingRadians,
        double? depthMetres = null,
        string? excludeEntityId = null,
        PlanetaryMobilityProfile? profileOverride = null,
        double? altitudeKm = null)
    {
        var slot = TryGetOrBuildSpatialSlot(systemId, bodyId, world.Shape);
        if (slot is null)
            return PlanetaryPlacementValidator.Evaluate(world, kind, location, headingRadians, depthMetres,
                spatialIndex: null, excludeEntityId, profileOverride, altitudeKm);

        return slot.Read(tree => PlanetaryPlacementValidator.Evaluate(world, kind, location, headingRadians, depthMetres,
            tree, excludeEntityId, profileOverride, altitudeKm));
    }

    /// <summary>
    /// Thread-safe hierarchical 2D/3D overlap query against the per-body spatial index.
    /// Materializes the index lazily only when the body has placed entities.
    /// </summary>
    public (ImmutableArray<string> Overlaps2d, ImmutableArray<string> Overlaps3d) FindPlanetaryOverlaps(
        SystemId systemId,
        string bodyId,
        BodyReferenceShape? shape,
        PlanetarySpatialRegion candidate,
        string? excludeEntityId = null)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var slot = TryGetOrBuildSpatialSlot(systemId, bodyId, shape);
        return slot is null ? ([], []) : slot.Read(tree => tree.FindOverlaps(candidate, excludeEntityId));
    }

    /// <summary>Thread-safe hierarchical point query against the per-body spatial index.</summary>
    public ImmutableArray<PlanetarySpatialEntry> QueryPlanetaryPoint(
        SystemId systemId,
        string bodyId,
        BodyReferenceShape? shape,
        GeodeticPosition point,
        bool checkVertical = false)
    {
        var slot = TryGetOrBuildSpatialSlot(systemId, bodyId, shape);
        return slot is null ? [] : slot.Read(tree => tree.QueryPoint(point, checkVertical));
    }

    /// <summary>Thread-safe hierarchical radius query against the per-body spatial index.</summary>
    public ImmutableArray<PlanetarySpatialEntry> QueryPlanetaryRadiusKm(
        SystemId systemId,
        string bodyId,
        BodyReferenceShape? shape,
        GeodeticPosition center,
        double radiusKm,
        double? minHeightKm = null,
        double? maxHeightKm = null)
    {
        var slot = TryGetOrBuildSpatialSlot(systemId, bodyId, shape);
        return slot is null ? [] : slot.Read(tree => tree.QueryRadiusKm(center, radiusKm, minHeightKm, maxHeightKm));
    }

    /// <summary>Returns structural telemetry for a body's spatial index if materialized, or <see langword="null"/> if unmaterialized.</summary>
    public PlanetarySpatialIndexStats? GetPlanetarySpatialIndexStats(SystemId systemId, string bodyId)
    {
        var bodyKey = BodyScopeKey(systemId.Value, bodyId);
        BodySpatialSlot? slot;
        lock (gate)
            planetarySpatialIndexes.TryGetValue(bodyKey, out slot);
        return slot?.Read(static tree => tree.GetStats());
    }

    public ImmutableArray<PlanetarySpatialEntry> BuildSpatialEntries(SystemId systemId, string bodyId, BodyReferenceShape? shape)
    {
        if (shape is null || !shape.SupportsGeodeticCoordinates())
            return [];
        var slot = TryGetOrBuildSpatialSlot(systemId, bodyId, shape);
        if (slot is null)
            return [];
        var list = GetPlanetaryEntities(systemId, bodyId);
        return slot.Read(tree =>
        {
            var entries = ImmutableArray.CreateBuilder<PlanetarySpatialEntry>(list.Length);
            foreach (var item in list)
            {
                if (tree.TryGet(item.Id, out var cached))
                {
                    entries.Add(cached);
                }
                else
                {
                    var region = PlanetarySpatialIndex.RegionForEntity(shape, item.Kind, item.Location, item.HeadingRadians,
                        item.Dimensions, item.DepthMetres);
                    entries.Add(new(item.Id, item.Kind, region));
                }
            }
            return entries.ToImmutable();
        });
    }

    private BodySpatialSlot? TryGetOrBuildSpatialSlot(SystemId systemId, string bodyId, BodyReferenceShape? shape)
    {
        if (shape is null || !shape.SupportsGeodeticCoordinates())
            return null;

        var bodyKey = BodyScopeKey(systemId.Value, bodyId);
        lock (gate)
        {
            if (!planetaryEntitiesByBody.TryGetValue(bodyKey, out var bodyMap) || bodyMap.Count == 0)
                return null;
            if (planetarySpatialIndexes.TryGetValue(bodyKey, out var existing))
                return existing;

            var tree = new PlanetarySpatialTree(shape, initialCapacity: bodyMap.Count);
            foreach (var item in bodyMap.Values)
            {
                var region = PlanetarySpatialIndex.RegionForEntity(shape, item.Kind, item.Location, item.HeadingRadians,
                    item.Dimensions, item.DepthMetres);
                tree.Upsert(new(item.Id, item.Kind, region));
            }
            var slot = new BodySpatialSlot(tree);
            planetarySpatialIndexes[bodyKey] = slot;
            return slot;
        }
    }

    private sealed class BodySpatialSlot(PlanetarySpatialTree tree)
    {
        private readonly ReaderWriterLockSlim rwLock = new(LockRecursionPolicy.NoRecursion);

        public T Read<T>(Func<PlanetarySpatialTree, T> action)
        {
            rwLock.EnterReadLock();
            try { return action(tree); }
            finally { rwLock.ExitReadLock(); }
        }

        public void Upsert(PlanetarySpatialEntry entry)
        {
            rwLock.EnterWriteLock();
            try { tree.Upsert(entry); }
            finally { rwLock.ExitWriteLock(); }
        }

        public void Remove(string entityId)
        {
            rwLock.EnterWriteLock();
            try { tree.Remove(entityId); }
            finally { rwLock.ExitWriteLock(); }
        }
    }

    private void IndexBodyEntityLocked(ScopedPlanetaryEntityRecord record)
    {
        var key = BodyScopeKey(record.SystemId, record.BodyId);
        if (!planetaryEntitiesByBody.TryGetValue(key, out var bodyMap))
            planetaryEntitiesByBody[key] = bodyMap = new(StringComparer.Ordinal);
        bodyMap[record.Id] = record;
    }

    private static string BodyScopeKey(string systemId, string bodyId) => $"{systemId}\0{bodyId}";

    public SeededCampaignCheckpoint ExportCheckpoint()
    {
        lock (gate)
        {
            var sparse = simulation.CaptureSparseContexts();
            var deltas = ImmutableArray.CreateBuilder<SeededContextDelta>(sparse.Length);
            foreach (var (definition, ticks, ships) in sparse)
            {
                // Persist only contexts that have mutable spacecraft state (dormant systems carry 0 bytes).
                if (ships.IsEmpty)
                    continue;
                var sector = activeSectors.TryGetValue(definition.Id.Value, out var s) ? s : default;
                deltas.Add(new(definition.Id.Value, sector, ticks, ships));
            }
            var entities = planetaryEntities.Count == 0
                ? default
                : ImmutableArray.CreateRange(planetaryEntities.Values
                    .OrderBy(e => e.SystemId, StringComparer.Ordinal)
                    .ThenBy(e => e.BodyId, StringComparer.Ordinal)
                    .ThenBy(e => e.Id, StringComparer.Ordinal));
            return new(
                SeededCampaignCheckpoint.CurrentFormatVersion,
                manifest,
                simulation.AtTicks,
                simulation.LastEventSequence,
                simulation.Interruption,
                deltas.ToImmutable(),
                simulation.AllEvents(),
                [.. knowledge.Values.OrderBy(k => k.ObserverId, StringComparer.Ordinal)],
                entities,
                ExportEconomyLocked());
        }
    }

    public byte[] Save() =>
        JsonSerializer.SerializeToUtf8Bytes(ExportCheckpoint(), SimulationStateJson.Options);

    /// <summary>
    /// Detached restore from UTF-8 checkpoint bytes. Validates format version, generator pins,
    /// sparse active contexts, and event history before returning a new SeededCampaign instance.
    /// Materializes ONLY active contexts (0 dormant catalogues built).
    /// </summary>
    public static SeededCampaignCheckpoint ParseCheckpoint(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return JsonSerializer.Deserialize<SeededCampaignCheckpoint>(bytes, SimulationStateJson.Options)
                ?? throw new InvalidDataException("Missing seeded campaign checkpoint.");
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or FormatException or ArithmeticException)
        {
            throw new InvalidDataException("Malformed seeded campaign checkpoint JSON.", exception);
        }
    }

    public static SeededCampaign Restore(ReadOnlySpan<byte> bytes, UniverseGeneratorPins? supportedPins = null,
        int maxCachedCatalogues = DefaultMaxCachedCatalogues) =>
        RestoreCheckpoint(ParseCheckpoint(bytes), supportedPins, maxCachedCatalogues);

    public static SeededCampaign RestoreCheckpoint(SeededCampaignCheckpoint checkpoint,
        UniverseGeneratorPins? supportedPins = null, int maxCachedCatalogues = DefaultMaxCachedCatalogues)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCachedCatalogues, 1);

        if (checkpoint.FormatVersion < SeededCampaignCheckpoint.MinimumSupportedFormatVersion
            || checkpoint.FormatVersion > SeededCampaignCheckpoint.CurrentFormatVersion)
            throw new InvalidDataException(
                $"Unsupported seeded campaign checkpoint format version {checkpoint.FormatVersion} (supported: {SeededCampaignCheckpoint.MinimumSupportedFormatVersion}..{SeededCampaignCheckpoint.CurrentFormatVersion}).");
        if (checkpoint.Manifest is null || checkpoint.AtTicks < 0 || checkpoint.LastEventSequence < 0
            || checkpoint.ActiveContexts.IsDefault || checkpoint.Events.IsDefault || checkpoint.Knowledge.IsDefault
            || !Enum.IsDefined(checkpoint.Interruption))
            throw new InvalidDataException("Invalid seeded campaign checkpoint structure.");

        (supportedPins ?? UniverseGeneratorPins.Default).Validate(checkpoint.Manifest);

        var sectors = new GalacticSectorRegistry(checkpoint.Manifest);
        var builder = new SystemCatalogueBuilder(checkpoint.Manifest);
        var backbones = new PlanetaryBackboneCache();

        var restoredContexts = new List<(SystemDefinition Definition, MovementExecution Movement)>(checkpoint.ActiveContexts.Length);
        var sectorMap = new Dictionary<string, SectorAddress>(StringComparer.Ordinal);
        long materialized = 0;

        foreach (var delta in checkpoint.ActiveContexts)
        {
            if (delta is null || string.IsNullOrWhiteSpace(delta.SystemId)
                || delta.ElapsedTicks < 0 || delta.ElapsedTicks > checkpoint.AtTicks
                || delta.Spacecraft.IsDefault)
                throw new InvalidDataException("Invalid active context delta in seeded campaign checkpoint.");

            SystemId id;
            try { id = SystemId.Parse(delta.SystemId); }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                throw new InvalidDataException($"Invalid system ID '{delta.SystemId}' in seeded checkpoint.", ex);
            }

            if (sectorMap.ContainsKey(id.Value))
                throw new InvalidDataException($"Duplicate active system '{id.Value}' in seeded checkpoint.");

            SystemDefinition definition;
            if (!delta.AuthoredBodies.IsDefaultOrEmpty)
            {
                var syntheticState = new SimulationState(SimulationState.CurrentFormatVersion, delta.ElapsedTicks,
                    delta.AuthoredBodies, delta.Spacecraft);
                var authoredMovement = MovementExecution.RestoreState(syntheticState);
                definition = new(id, authoredMovement.Catalogue, delta.PrimaryBodyId, delta.Frame, delta.ReferenceEpoch);
                restoredContexts.Add((definition, authoredMovement));
                sectorMap[id.Value] = delta.Sector;
                continue;
            }

            var summary = sectors.TryGetSystem(id, delta.Sector)
                ?? throw new InvalidDataException(
                    $"Active system '{id.Value}' was not found in sector ({delta.Sector.X}, {delta.Sector.Y}, {delta.Sector.Z}) for this pinned manifest.");
            var built = builder.Build(summary);
            materialized++;
            var movement = MovementExecution.RestoreWithCatalogue(built.Definition.Catalogue, delta.ElapsedTicks, delta.Spacecraft);
            restoredContexts.Add((built.Definition, movement));
            sectorMap[id.Value] = summary.Sector;
        }

        var knowledgeMap = new Dictionary<string, CivilizationKnowledgeState>(StringComparer.Ordinal);
        foreach (var entry in checkpoint.Knowledge)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.ObserverId) || !knowledgeMap.TryAdd(entry.ObserverId, entry))
                throw new InvalidDataException("Invalid or duplicate civilization knowledge entry in seeded checkpoint.");
        }

        var sim = MultiSystemCampaign.CreateForSeeded(
            checkpoint.AtTicks, checkpoint.LastEventSequence, checkpoint.Interruption,
            restoredContexts, checkpoint.Events);

        var restoredEntities = new Dictionary<string, ScopedPlanetaryEntityRecord>(StringComparer.Ordinal);
        if (!checkpoint.PlanetaryEntities.IsDefaultOrEmpty)
        {
            foreach (var item in checkpoint.PlanetaryEntities)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.SystemId)
                    || string.IsNullOrWhiteSpace(item.BodyId) || !Enum.IsDefined(item.Kind)
                    || !restoredEntities.TryAdd(item.Id, item))
                    throw new InvalidDataException("Invalid or duplicate planetary entity entry in seeded checkpoint.");
            }
        }

        var campaign = new SeededCampaign(checkpoint.Manifest, sectors, builder, backbones, sim, sectorMap, knowledgeMap,
            restoredEntities, maxCachedCatalogues);
        campaign.cataloguesMaterialized = materialized;
        lock (campaign.gate)
            campaign.RestoreEconomyLocked(checkpoint.Economy, seedSolDefaultsIfEmpty: checkpoint.FormatVersion == 1);
        return campaign;
    }

    public SystemSummary ResolveSummary(SystemId systemId, SectorAddress? sectorHint = null)
    {
        if (systemId == GalacticSectorRegistry.AuthoredSol.Id)
            return GalacticSectorRegistry.AuthoredSol;

        if (sectorHint is { } hint)
        {
            var found = sectors.TryGetSystem(systemId, hint);
            if (found is not null)
            {
                lock (gate) RememberSectorLocked(systemId.Value, found.Sector);
                return found;
            }
        }

        SectorAddress? cachedSector = null;
        lock (gate)
        {
            if (activeSectors.TryGetValue(systemId.Value, out var activeSector))
                cachedSector = activeSector;
            else if (knownSectors.TryGetValue(systemId.Value, out var knownSector))
                cachedSector = knownSector;
        }

        if (cachedSector is { } sector)
        {
            var found = sectors.TryGetSystem(systemId, sector);
            if (found is not null)
                return found;
        }

        // Bounded fallback search within the manifest's generation sphere.
        string? cursor = null;
        do
        {
            var page = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 500, cursor: cursor);
            foreach (var item in page.Items)
            {
                if (item.Id == systemId)
                {
                    lock (gate) RememberSectorLocked(systemId.Value, item.Sector);
                    return item;
                }
            }
            cursor = page.NextCursor;
        } while (cursor is not null);

        throw new KeyNotFoundException($"System '{systemId.Value}' was not found in the universe manifest.");
    }

    private void RememberSectorLocked(string systemId, SectorAddress sector)
    {
        if (knownSectors.Count >= MaxKnownSectorEntries && !knownSectors.ContainsKey(systemId))
            knownSectors.Clear();
        knownSectors[systemId] = sector;
    }
}
