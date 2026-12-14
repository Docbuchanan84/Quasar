using System.Collections.Immutable;

namespace Quasar.Simulation;

public sealed partial class SeededCampaign
{
    private enum ScheduledBoundaryDomain
    {
        PlanetaryEntity = 0,
        SurveyOrder = 1,
        ExtractionSite = 2,
        EconomicFacility = 3,
        TransportOrder = 4,
        SurfaceToOrbitTransfer = 5,
        ContinuousLink = 6,
        CorridorService = 7,
        ResupplyCheck = 8,
        PassengerTransfer = 9,
        ResearchOrder = 10,
        OperationsCheck = 11,
    }

    private readonly record struct BoundaryKey(ScheduledBoundaryDomain Domain, string Id);
    private readonly record struct HeapEntry(ScheduledBoundaryDomain Domain, string Id, long Generation);

    private readonly Dictionary<string, EconomicFacility> economicFacilities = new(StringComparer.Ordinal);
    private readonly PriorityQueue<HeapEntry, long> boundaryHeap = new();
    private readonly Dictionary<BoundaryKey, long> boundaryGenerations = new();
    private readonly Dictionary<BoundaryKey, long> activeBoundaries = new();
    private long nextFacilityItemSeq = 1;

    private const int MaxSchedulerIterationsPerAdvance = 1_000_000;

    private void ScheduleBoundaryLocked(ScheduledBoundaryDomain domain, string id, long? tick)
    {
        var key = new BoundaryKey(domain, id);
        var gen = boundaryGenerations.TryGetValue(key, out var existing) ? existing + 1 : 1L;
        boundaryGenerations[key] = gen;
        if (tick is { } t)
        {
            activeBoundaries[key] = t;
            boundaryHeap.Enqueue(new HeapEntry(domain, id, gen), t);
        }
        else
        {
            activeBoundaries.Remove(key);
        }
    }

    private void ClearBoundarySchedulerLocked()
    {
        boundaryHeap.Clear();
        boundaryGenerations.Clear();
        activeBoundaries.Clear();
    }

    private void RebuildAllBoundariesLocked(Dictionary<string, PlanetaryBodyDepositIndex>? depositCache = null,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        ClearBoundarySchedulerLocked();

        foreach (var entity in planetaryEntities.Values)
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.PlanetaryEntity, entity.Id, PlanetaryOperationsEngine.NextEventTick(entity));

        foreach (var order in activeSurveyOrders.Values)
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.SurveyOrder, order.OrderId, order.CompletesAtTicks);

        foreach (var site in extractionSites.Values)
        {
            // Conservative wake tick when deposit index isn't loaded yet: storage-capacity horizon is exact unless deposit is tiny.
            var next = ExtractionEngine.NextCausalTick(site, remainingDepositKg: null);
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.ExtractionSite, site.EntityId, next);
        }

        foreach (var fac in economicFacilities.Values)
            ScheduleFacilityLocked(fac);

        ScheduleAllLogisticsBoundariesLocked();
        ScheduleAllPopulationBoundariesLocked();
        ScheduleAllEngineeringBoundariesLocked();
        ScheduleAllOperationsBoundariesLocked();
    }

    private bool HasScheduledBoundariesLocked() => activeBoundaries.Count > 0;

    private long? PeekNextBoundaryTickLocked(long deadline)
    {
        while (boundaryHeap.TryPeek(out var entry, out var tick))
        {
            var key = new BoundaryKey(entry.Domain, entry.Id);
            if (!boundaryGenerations.TryGetValue(key, out var curGen) || curGen != entry.Generation
                || !activeBoundaries.TryGetValue(key, out var curTick) || curTick != tick)
            {
                boundaryHeap.Dequeue();
                continue;
            }
            return tick <= deadline ? tick : null;
        }
        return null;
    }

    private List<BoundaryKey> PopDueBoundariesLocked(long atTicks)
    {
        var due = new List<BoundaryKey>();
        while (boundaryHeap.TryPeek(out var entry, out var tick))
        {
            var key = new BoundaryKey(entry.Domain, entry.Id);
            if (!boundaryGenerations.TryGetValue(key, out var curGen) || curGen != entry.Generation
                || !activeBoundaries.TryGetValue(key, out var curTick) || curTick != tick)
            {
                boundaryHeap.Dequeue();
                continue;
            }
            if (tick > atTicks)
                break;
            boundaryHeap.Dequeue();
            activeBoundaries.Remove(key);
            due.Add(key);
        }
        return due;
    }

    private void RestoreFacilitiesLocked(ImmutableArray<EconomicFacility> restored)
    {
        economicFacilities.Clear();
        InvalidateWorkforceCacheLocked();
        if (restored.IsDefaultOrEmpty)
            return;
        foreach (var fac in restored)
        {
            if (fac is null || string.IsNullOrWhiteSpace(fac.FacilityId) || string.IsNullOrWhiteSpace(fac.SystemId)
                || string.IsNullOrWhiteSpace(fac.BodyId) || fac.Inventory is null
                || !Enum.IsDefined(fac.EnvironmentKind) || !Enum.IsDefined(fac.OperationalState))
                throw new InvalidDataException("Invalid economic facility entry in seeded checkpoint.");
            economicFacilities[fac.FacilityId] = fac;
            nextFacilityItemSeq += Math.Max(1, (fac.Modules.IsDefault ? 0 : fac.Modules.Length)
                + (fac.Orders.IsDefault ? 0 : fac.Orders.Length)
                + (fac.ConstructionQueue.IsDefault ? 0 : fac.ConstructionQueue.Length));
        }
    }

    private ImmutableArray<EconomicFacility> ExportFacilitiesLocked() =>
        economicFacilities.Count == 0
            ? default
            : [.. economicFacilities.Values
                .OrderBy(f => f.SystemId, StringComparer.Ordinal)
                .ThenBy(f => f.BodyId, StringComparer.Ordinal)
                .ThenBy(f => f.FacilityId, StringComparer.Ordinal)];

    private void RemoveEconomicFacilityLocked(string facilityId)
    {
        if (economicFacilities.Remove(facilityId))
        {
            InvalidateWorkforceCacheLocked();
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.EconomicFacility, facilityId, null);
        }
    }

    /// <summary>Canonical facility ID for an orbital station body such as station-oneill or station-staryard.</summary>
    public static string OrbitalFacilityId(SystemId systemId, string localBodyId) => $"{systemId.Value}/{localBodyId}";

    /// <summary>
    /// Initializes or returns an <see cref="EconomicFacility"/> bound to an existing planetary facility
    /// (<see cref="PlanetaryEntityKind.SurfaceFacility"/> / <see cref="PlanetaryEntityKind.SubterraneanFacility"/>)
    /// or an orbital station (<see cref="CelestialBodyKind.SpaceStation"/>).
    /// </summary>
    public EconomicFacility InitializeEconomicFacility(
        string observerId,
        SystemSummary summary,
        string localBodyId,
        string? entityId = null,
        string? nameOverride = null,
        IEnumerable<string>? starterModuleBlueprints = null,
        IEnumerable<CommodityQuantity>? initialStock = null,
        double seedWorkforceCapacity = 24.0,
        bool startOperational = true)
    {
        ArgumentNullException.ThrowIfNull(summary);
        if (string.IsNullOrWhiteSpace(observerId))
            throw new ArgumentException("Observer ID is required.", nameof(observerId));
        if (!double.IsFinite(seedWorkforceCapacity) || seedWorkforceCapacity < 0)
            throw new ArgumentOutOfRangeException(nameof(seedWorkforceCapacity));

        var cat = InspectSystem(summary);
        if (!cat.Definition.Catalogue.Bodies.TryGetValue(localBodyId, out var body))
            throw new KeyNotFoundException($"Body '{localBodyId}' does not exist in system '{summary.Id.Value}'.");

        FacilityEnvironmentKind envKind;
        string facilityId;
        string defaultName;

        if (body.Kind == CelestialBodyKind.Station && string.IsNullOrWhiteSpace(entityId))
        {
            envKind = FacilityEnvironmentKind.Orbital;
            facilityId = OrbitalFacilityId(summary.Id, localBodyId);
            defaultName = body.Name;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(entityId))
                throw new ArgumentException("Entity ID is required to initialize a planetary economic facility.", nameof(entityId));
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
            envKind = entity.Kind switch
            {
                PlanetaryEntityKind.SurfaceFacility => FacilityEnvironmentKind.Surface,
                PlanetaryEntityKind.SubterraneanFacility => FacilityEnvironmentKind.Subterranean,
                _ => throw new ArgumentException($"Entity '{entityId}' ({entity.Kind}) cannot host an industrial facility."),
            };
            facilityId = entity.Id;
            defaultName = string.IsNullOrWhiteSpace(entity.Label) ? $"{body.Name} Industrial Site" : entity.Label;
        }

        lock (gate)
        {
            if (economicFacilities.TryGetValue(facilityId, out var existing))
                return existing;

            var modules = ImmutableArray.CreateBuilder<InstalledFacilityModule>();
            var queue = ImmutableArray.CreateBuilder<ConstructionProject>();

            var blueprintList = starterModuleBlueprints?.ToArray() ?? [];
            foreach (var bpId in blueprintList)
            {
                var bp = ProductionCatalog.GetRequiredBlueprint(bpId);
                if (!bp.AllowedEnvironments.Contains(envKind))
                    throw new ArgumentException($"Module '{bp.Name}' cannot be installed in {envKind} environment.");
                var modId = FormattableString.Invariant($"mod-{nextFacilityItemSeq++:000000}");
                var modState = startOperational ? FacilityOperationalState.Operational : FacilityOperationalState.Planned;
                modules.Add(new(modId, bp.BlueprintId, Scale: 1.0, Enabled: true, State: modState));
                if (!startOperational)
                {
                    queue.Add(new(
                        FormattableString.Invariant($"proj-{nextFacilityItemSeq++:000000}"),
                        bp.BlueprintId,
                        modId,
                        CompletesFacility: queue.Count == 0,
                        bp.ConstructionBom,
                        [],
                        bp.ConstructionWorkHours,
                        0.0,
                        FacilityOperationalState.Planned));
                }
            }

            var opState = startOperational || queue.Count == 0
                ? FacilityOperationalState.Operational
                : FacilityOperationalState.Planned;
            var modArray = modules.ToImmutable();
            var caps = EconomicFacility.ComputeTotalStorageCapacities(envKind, modArray);
            var inv = LocationInventory.CreateEmpty(facilityId, observerId, caps);

            if (initialStock is not null)
            {
                foreach (var item in initialStock)
                {
                    if (item.MassKg > 0)
                        (inv, _) = inv.Deposit(item.CommodityId, item.MassKg, allowPartial: false);
                }
            }

            var created = new EconomicFacility(
                facilityId,
                summary.Id.Value,
                localBodyId,
                observerId,
                string.IsNullOrWhiteSpace(nameOverride) ? defaultName : nameOverride.Trim(),
                envKind,
                opState,
                modArray,
                [],
                queue.ToImmutable(),
                inv,
                seedWorkforceCapacity,
                simulation.AtTicks);
            created = EconomicSimulationEngine.PullConstructionMaterials(created);
            economicFacilities[facilityId] = created;
            InvalidateWorkforceCacheLocked();
            ScheduleFacilityLocked(created);
            return created;
        }
    }

    /// <summary>Queues a capacity- and material-limited module installation project on an existing facility.</summary>
    public EconomicFacility QueueFacilityModuleConstruction(string facilityId, string blueprintId, double scale = 1.0)
    {
        if (!double.IsFinite(scale) || scale <= 0 || scale > 10.0)
            throw new ArgumentOutOfRangeException(nameof(scale), "Module scale must be between 0 and 10.");
        var bp = ProductionCatalog.GetRequiredBlueprint(blueprintId);

        lock (gate)
        {
            var fac = FlushFacilityLocked(facilityId);
            if (!bp.AllowedEnvironments.Contains(fac.EnvironmentKind))
                throw new ArgumentException($"Module '{bp.Name}' cannot be constructed in {fac.EnvironmentKind} environment.");

            var modId = FormattableString.Invariant($"mod-{nextFacilityItemSeq++:000000}");
            var projId = FormattableString.Invariant($"proj-{nextFacilityItemSeq++:000000}");
            var scaledBom = bp.ConstructionBom
                .Select(q => new CommodityQuantity(q.CommodityId, Math.Round(q.MassKg * scale, 3)))
                .ToImmutableArray();
            var project = new ConstructionProject(
                projId,
                bp.BlueprintId,
                modId,
                CompletesFacility: fac.OperationalState != FacilityOperationalState.Operational && fac.ConstructionQueue.IsDefaultOrEmpty,
                scaledBom,
                [],
                Math.Round(bp.ConstructionWorkHours * scale, 3),
                0.0,
                FacilityOperationalState.Planned);

            var updated = fac with
            {
                Modules = fac.Modules.Add(new(modId, bp.BlueprintId, scale, Enabled: true, State: FacilityOperationalState.Planned)),
                ConstructionQueue = fac.ConstructionQueue.Add(project),
            };
            updated = EconomicSimulationEngine.PullConstructionMaterials(updated);
            economicFacilities[facilityId] = updated;
            InvalidateWorkforceCacheLocked();
            ScheduleFacilityLocked(updated);
            return updated;
        }
    }

    /// <summary>Adds or updates a production order on an existing facility.</summary>
    public EconomicFacility UpsertProductionOrder(
        string facilityId,
        string recipeId,
        int priority = 5,
        ProductionOrderMode mode = ProductionOrderMode.Continuous,
        double? targetBatches = null,
        bool enabled = true,
        string? existingOrderId = null)
    {
        _ = ProductionCatalog.GetRequiredRecipe(recipeId);
        if (priority is < 1 or > 9)
            throw new ArgumentOutOfRangeException(nameof(priority), "Order priority must be between 1 and 9.");
        if (mode == ProductionOrderMode.FixedBatches && (targetBatches is null || !double.IsFinite(targetBatches.Value) || targetBatches.Value <= 0))
            throw new ArgumentException("FixedBatches mode requires a positive batch count.");

        lock (gate)
        {
            var fac = FlushFacilityLocked(facilityId);
            ImmutableArray<ProductionOrder> nextOrders;
            if (!string.IsNullOrWhiteSpace(existingOrderId))
            {
                var found = false;
                var builder = ImmutableArray.CreateBuilder<ProductionOrder>(fac.Orders.Length);
                foreach (var o in fac.Orders)
                {
                    if (string.Equals(o.OrderId, existingOrderId, StringComparison.Ordinal))
                    {
                        builder.Add(o with
                        {
                            RecipeId = recipeId,
                            Priority = priority,
                            Mode = mode,
                            RemainingBatches = mode == ProductionOrderMode.FixedBatches ? targetBatches : null,
                            Enabled = enabled,
                        });
                        found = true;
                    }
                    else
                    {
                        builder.Add(o);
                    }
                }
                if (!found)
                    throw new KeyNotFoundException($"Production order '{existingOrderId}' was not found on '{facilityId}'.");
                nextOrders = builder.ToImmutable();
            }
            else
            {
                var orderId = FormattableString.Invariant($"ord-{nextFacilityItemSeq++:000000}");
                var order = new ProductionOrder(
                    orderId, recipeId, priority, mode,
                    mode == ProductionOrderMode.FixedBatches ? targetBatches : null,
                    enabled, 0.0);
                nextOrders = fac.Orders.Add(order);
            }

            var updated = fac with { Orders = nextOrders };
            economicFacilities[facilityId] = updated;
            InvalidateWorkforceCacheLocked();
            ScheduleFacilityLocked(updated);
            return updated;
        }
    }

    public EconomicFacility RemoveProductionOrder(string facilityId, string orderId)
    {
        lock (gate)
        {
            var fac = FlushFacilityLocked(facilityId);
            var nextOrders = fac.Orders.RemoveAll(o => string.Equals(o.OrderId, orderId, StringComparison.Ordinal));
            if (nextOrders.Length == fac.Orders.Length)
                throw new KeyNotFoundException($"Production order '{orderId}' was not found on '{facilityId}'.");
            var updated = fac with { Orders = nextOrders };
            economicFacilities[facilityId] = updated;
            InvalidateWorkforceCacheLocked();
            ScheduleFacilityLocked(updated);
            return updated;
        }
    }

    /// <summary>Atomically deposits stock into a facility inventory (e.g. scenario bootstrap or verified delivery).</summary>
    public double DepositFacilityStock(string facilityId, string commodityId, double massKg, bool allowPartial = false)
    {
        lock (gate)
        {
            var fac = FlushFacilityLocked(facilityId);
            var (nextInv, deposited) = fac.Inventory.Deposit(commodityId, massKg, allowPartial);
            var updated = EconomicSimulationEngine.PullConstructionMaterials(fac with { Inventory = nextInv });
            economicFacilities[facilityId] = updated;
            ScheduleFacilityLocked(updated);
            return deposited;
        }
    }

    /// <summary>Atomically transfers conserved commodity mass between two co-located facilities on the same body.</summary>
    public double TransferBetweenFacilities(string fromFacilityId, string toFacilityId, string commodityId, double massKg, bool allowPartial = false)
    {
        if (string.Equals(fromFacilityId, toFacilityId, StringComparison.Ordinal))
            throw new ArgumentException("Source and destination facilities must be distinct.");

        lock (gate)
        {
            var src = FlushFacilityLocked(fromFacilityId);
            var dst = FlushFacilityLocked(toFacilityId);
            if (!string.Equals(src.SystemId, dst.SystemId, StringComparison.Ordinal)
                || !string.Equals(src.BodyId, dst.BodyId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Direct facility transfers require both facilities to be on the same body; use transport logistics for cross-body shipping.");
            }
            var (nextSrcInv, nextDstInv, moved) = LocationInventory.Transfer(src.Inventory, dst.Inventory, commodityId, massKg, allowPartial: allowPartial);
            var nextSrc = src with { Inventory = nextSrcInv };
            var nextDst = EconomicSimulationEngine.PullConstructionMaterials(dst with { Inventory = nextDstInv });
            economicFacilities[fromFacilityId] = nextSrc;
            economicFacilities[toFacilityId] = nextDst;
            ScheduleFacilityLocked(nextSrc);
            ScheduleFacilityLocked(nextDst);
            return moved;
        }
    }

    /// <summary>Returns read-only analytically sampled facility states for one body (or orbital station) at the current clock.</summary>
    public ImmutableArray<SampledFacilityState> GetBodyFacilities(SystemId systemId, string localBodyId)
    {
        List<(EconomicFacility Fac, double PowerBonusKw, double? LaborOverride, ImmutableDictionary<string, double>? ExtCons, ProductionBottleneck ExtFlag)> list;
        long now;
        lock (gate)
        {
            now = simulation.AtTicks;
            list = economicFacilities.Values
                .Where(f => string.Equals(f.SystemId, systemId.Value, StringComparison.Ordinal)
                    && string.Equals(f.BodyId, localBodyId, StringComparison.Ordinal))
                .OrderBy(f => f.FacilityId, StringComparer.Ordinal)
                .Select(f =>
                {
                    var inputs = GetFacilityFlowInputsLocked(f);
                    return (f, inputs.PowerBonusKw, inputs.AllocatedWorkforce, inputs.ExternalConsumption, inputs.ExternalFlag);
                })
                .ToList();
        }
        if (list.Count == 0) return [];
        var result = ImmutableArray.CreateBuilder<SampledFacilityState>(list.Count);
        foreach (var (fac, bonus, labor, extCons, extFlag) in list)
            result.Add(EconomicSimulationEngine.SampleAt(fac, now, bonus, labor, extCons, extFlag));
        return result.ToImmutable();
    }

    public SampledFacilityState? TryGetFacilityState(string facilityId)
    {
        EconomicFacility? fac;
        (double PowerBonusKw, double? AllocatedWorkforce, ImmutableDictionary<string, double>? ExternalConsumption, ProductionBottleneck ExternalFlag) inputs = default;
        long now;
        lock (gate)
        {
            now = simulation.AtTicks;
            if (economicFacilities.TryGetValue(facilityId, out fac) && fac is not null)
                inputs = GetFacilityFlowInputsLocked(fac);
        }
        return fac is null
            ? null
            : EconomicSimulationEngine.SampleAt(fac, now, inputs.PowerBonusKw, inputs.AllocatedWorkforce, inputs.ExternalConsumption, inputs.ExternalFlag);
    }

    private EconomicFacility FlushFacilityLocked(string facilityId)
    {
        if (!economicFacilities.TryGetValue(facilityId, out var fac))
            throw new KeyNotFoundException($"Economic facility '{facilityId}' was not found.");
        var now = simulation.AtTicks;
        if (fac.LastMaterializedTicks < now)
        {
            var inputs = GetFacilityFlowInputsLocked(fac);
            var (updated, _) = EconomicSimulationEngine.AdvanceToTick(fac, now,
                inputs.PowerBonusKw, inputs.AllocatedWorkforce, inputs.ExternalConsumption, inputs.ExternalFlag);
            economicFacilities[facilityId] = updated;
            return updated;
        }
        return fac;
    }

    private void ScheduleFacilityLocked(EconomicFacility facility)
    {
        var (powerBonus, laborOverride, extCons, extFlag) = GetFacilityFlowInputsLocked(facility);
        var flow = EconomicSimulationEngine.SolveFlow(facility, powerBonus, laborOverride, extCons, extFlag);
        ScheduleBoundaryLocked(ScheduledBoundaryDomain.EconomicFacility, facility.FacilityId, flow.NextCausalTick);
    }

    /// <summary>
    /// Executes all due boundaries at <paramref name="atTicks"/> in canonical deterministic order across
    /// terrestrial mobility, resource surveys, extractors, and industrial facilities, then reschedules next boundaries.
    /// </summary>
    private bool ProcessScheduledBoundariesAt(
        long atTicks,
        List<BoundaryKey> dueKeys,
        PlanetarySurveyPacks? surveyPacks,
        Dictionary<string, PlanetaryGeography.PlanetaryWorld> worldCache,
        Dictionary<string, PlanetaryBodyDepositIndex> depositCache,
        ImmutableArray<CampaignEvent>.Builder emitted)
    {
        var pendingEvents = new List<TerrestrialEventSpec>();
        var dueEntities = new HashSet<string>(StringComparer.Ordinal);
        var dueSurveys = new HashSet<string>(StringComparer.Ordinal);
        var dueExtractors = new HashSet<string>(StringComparer.Ordinal);
        var dueFacilities = new HashSet<string>(StringComparer.Ordinal);
        var dueTransport = new HashSet<string>(StringComparer.Ordinal);
        var dueSto = new HashSet<string>(StringComparer.Ordinal);
        var dueContinuousLinks = new HashSet<string>(StringComparer.Ordinal);
        var dueCorridors = new HashSet<string>(StringComparer.Ordinal);
        var dueResupply = new HashSet<string>(StringComparer.Ordinal);
        var duePax = new HashSet<string>(StringComparer.Ordinal);
        var dueResearch = new HashSet<string>(StringComparer.Ordinal);
        var dueOperations = new HashSet<string>(StringComparer.Ordinal);

        foreach (var key in dueKeys)
        {
            switch (key.Domain)
            {
                case ScheduledBoundaryDomain.PlanetaryEntity: dueEntities.Add(key.Id); break;
                case ScheduledBoundaryDomain.SurveyOrder: dueSurveys.Add(key.Id); break;
                case ScheduledBoundaryDomain.ExtractionSite: dueExtractors.Add(key.Id); break;
                case ScheduledBoundaryDomain.EconomicFacility: dueFacilities.Add(key.Id); break;
                case ScheduledBoundaryDomain.TransportOrder: dueTransport.Add(key.Id); break;
                case ScheduledBoundaryDomain.SurfaceToOrbitTransfer: dueSto.Add(key.Id); break;
                case ScheduledBoundaryDomain.ContinuousLink: dueContinuousLinks.Add(key.Id); break;
                case ScheduledBoundaryDomain.CorridorService: dueCorridors.Add(key.Id); break;
                case ScheduledBoundaryDomain.ResupplyCheck: dueResupply.Add(key.Id); break;
                case ScheduledBoundaryDomain.PassengerTransfer: duePax.Add(key.Id); break;
                case ScheduledBoundaryDomain.ResearchOrder: dueResearch.Add(key.Id); break;
                case ScheduledBoundaryDomain.OperationsCheck: dueOperations.Add(key.Id); break;
            }
        }

        // 1. Due terrestrial/maritime/aerial mobility entities (triggers logistics transitions on arrival).
        if (dueEntities.Count > 0)
            AdvanceSpecificPlanetaryEntities(dueEntities, atTicks, surveyPacks, worldCache, pendingEvents);

        // 2. Due resource survey orders.
        if (dueSurveys.Count > 0)
            CompleteDueSurveyOrders(dueSurveys, atTicks, surveyPacks, depositCache, pendingEvents);

        // 3. Due extraction sites (bridging extracted output directly into co-located EconomicFacility inventory if present).
        if (dueExtractors.Count > 0)
            AdvanceDueExtractionSites(dueExtractors, atTicks, surveyPacks, depositCache, pendingEvents);

        // 4. Due continuous infrastructure links (pipelines & conveyors).
        if (dueContinuousLinks.Count > 0)
            AdvanceDueContinuousLinks(dueContinuousLinks, atTicks);

        // 5. Due industrial facilities.
        if (dueFacilities.Count > 0)
            AdvanceDueFacilities(dueFacilities, atTicks, pendingEvents);

        // 6. Due transport loading/unloading/retry boundaries.
        if (dueTransport.Count > 0)
            AdvanceDueTransportOrders(dueTransport, atTicks, surveyPacks, worldCache, pendingEvents);

        // 7. Due surface-to-orbit shuttle transfers.
        if (dueSto.Count > 0)
            AdvanceDueSurfaceToOrbitTransfers(dueSto, atTicks, pendingEvents);

        // 8. Due scheduled corridor services (analytical batched freight).
        if (dueCorridors.Count > 0)
            AdvanceDueCorridorServices(dueCorridors, atTicks, pendingEvents);

        // 9. Due automated demand-driven resupply checks.
        if (dueResupply.Count > 0)
            EvaluateDueResupplyPolicies(dueResupply, atTicks, surveyPacks, worldCache, pendingEvents);

        // 10. Due passenger cohort relocation transfers.
        if (duePax.Count > 0)
            AdvanceDuePassengerTransfers(duePax, atTicks, pendingEvents);

        // 11. Due technology research orders.
        if (dueResearch.Count > 0)
            AdvanceDueResearchOrders(dueResearch, atTicks, pendingEvents);

        // 12. Event-driven Operations, Missions, Order Queues, and Conditional Interrupt rules.
        if (dueOperations.Count > 0 || dueEntities.Count > 0 || dueFacilities.Count > 0
            || dueTransport.Count > 0 || dueSto.Count > 0 || dueCorridors.Count > 0 || dueSurveys.Count > 0)
        {
            AdvanceOperationsAt(atTicks, dueOperations, surveyPacks, worldCache, pendingEvents);
        }

        if (pendingEvents.Count == 0)
            return false;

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

        var interrupted = false;
        foreach (var spec in pendingEvents)
        {
            var ev = simulation.AppendExternalEvent(spec.SystemId, spec.EntityId, spec.AtTicks, spec.Kind);
            emitted.Add(ev);
            if (spec.ShouldInterrupt && simulation.Interruption == CampaignInterruption.PauseOnArrival)
                interrupted = true;
        }
        return interrupted;
    }

    private void AdvanceDueFacilities(HashSet<string> facilityIds, long targetTicks, List<TerrestrialEventSpec> pendingEvents)
    {
        List<string> ordered;
        lock (gate)
        {
            ordered = facilityIds
                .Where(id => economicFacilities.ContainsKey(id))
                .Select(id => economicFacilities[id])
                .OrderBy(f => f.SystemId, StringComparer.Ordinal)
                .ThenBy(f => f.BodyId, StringComparer.Ordinal)
                .ThenBy(f => f.FacilityId, StringComparer.Ordinal)
                .Select(f => f.FacilityId)
                .ToList();
        }

        foreach (var facId in ordered)
        {
            lock (gate)
            {
                if (!economicFacilities.TryGetValue(facId, out var current))
                    continue;
                var (powerBonus, laborOverride, extCons, extFlag) = GetFacilityFlowInputsLocked(current);
                var (updated, events) = EconomicSimulationEngine.AdvanceToTick(current, targetTicks, powerBonus, laborOverride, extCons, extFlag);
                economicFacilities[facId] = updated;
                if (updated.Modules != current.Modules || updated.OperationalState != current.OperationalState || updated.Orders != current.Orders)
                    InvalidateWorkforceCacheLocked();
                ScheduleFacilityLocked(updated);
                RescheduleContinuousLinksForFacilityLocked(facId);
                if (!events.IsDefaultOrEmpty)
                    pendingEvents.AddRange(events);
            }
        }
    }
}
