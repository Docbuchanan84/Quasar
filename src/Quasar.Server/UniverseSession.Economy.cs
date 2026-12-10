using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record ResourceSurveyOrderView(
    string OrderId,
    string ObserverId,
    string SystemId,
    string BodyId,
    string Kind,
    double? LatitudeDegrees,
    double? LongitudeDegrees,
    string? TargetDepositId,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long StartedAtTicks,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long CompletesAtTicks);

public sealed record ExtractionSiteView(
    string EntityId,
    string SystemId,
    string BodyId,
    string OwnerId,
    string Mode,
    string CommodityId,
    string? TargetDepositId,
    double NominalRateKgPerHour,
    double EffectiveRateKgPerHour,
    double StorageCapacityKg,
    double StoredOutputKg,
    double? RemainingDepositKg,
    bool Enabled,
    string Bottleneck,
    string? StatusMessage,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long? NextCausalTick);

public sealed record BodyResourcesView(
    string InstanceId,
    long Revision,
    string SystemId,
    string BodyId,
    string Mode,
    string ObserverId,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    string BodySurveyLevel,
    long SurveyRevision,
    ImmutableArray<ProjectedDepositView> Deposits,
    ImmutableArray<EnvironmentalReservoir> EnvironmentalReservoirs,
    ImmutableArray<ResourceSurveyOrderView> ActiveSurveyOrders,
    ImmutableArray<ExtractionSiteView> ExtractionSites);

public sealed record EconomyMutationView(
    string InstanceId,
    long Revision,
    BodyResourcesView Resources,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ResourceSurveyOrderView? StartedOrder = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ExtractionSiteView? ConfiguredSite = null);

public sealed record EconomyCatalogView(
    ImmutableArray<EconomyCommodity> Materials,
    ImmutableArray<FacilityModuleBlueprint> ModuleBlueprints,
    ImmutableArray<ProductionRecipe> Recipes);

public sealed record FacilityView(
    string FacilityId,
    string SystemId,
    string BodyId,
    string OwnerId,
    string Name,
    string EnvironmentKind,
    string OperationalState,
    double SeedWorkforceCapacity,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long LastMaterializedTicks,
    double PowerGeneratedKw,
    double PowerDemandedKw,
    double LaborAvailable,
    double LaborUsed,
    double OverallThroughputFactor,
    string PrimaryBottleneck,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long? NextCausalTick,
    ImmutableArray<InstalledFacilityModule> Modules,
    ImmutableArray<ProductionOrder> Orders,
    ImmutableArray<EvaluatedOrderState> EvaluatedOrders,
    ImmutableArray<ConstructionProject> ConstructionQueue,
    EvaluatedConstructionState? ActiveConstruction,
    ImmutableArray<StoragePoolUsage> StoragePools,
    ImmutableArray<CommodityStock> Stocks);

public sealed record BodyFacilitiesView(
    string InstanceId,
    long Revision,
    string SystemId,
    string BodyId,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    ImmutableArray<FacilityView> Facilities);

public sealed record FacilityMutationView(
    string InstanceId,
    long Revision,
    BodyFacilitiesView BodyFacilities,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FacilityView? Facility = null);

public sealed record EconomyOverviewView(
    string InstanceId,
    long Revision,
    string Mode,
    string ObserverId,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    EconomyOverviewSnapshot Summary);

public sealed partial class UniverseSession
{
    public EconomyOverviewView GetEconomyOverview(UniverseObserver observer)
    {
        SeededCampaign current;
        string currentInstance;
        long currentRev;
        lock (gate)
        {
            current = RequireCampaignLocked();
            currentInstance = instanceId;
            currentRev = revision;
        }

        var isOmniscient = observer.Mode == UniverseViewMode.Omniscient;
        var summary = current.GetEconomyOverview(observer.ObserverId, isOmniscient);
        return new(
            currentInstance,
            currentRev,
            isOmniscient ? "omniscient" : "civilization",
            observer.ObserverId,
            summary.AtTicks,
            summary);
    }

    public BodyResourcesView GetBodyResources(
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint = null,
        double? latitudeDegrees = null,
        double? longitudeDegrees = null,
        double? heightKm = null)
    {
        if (string.IsNullOrWhiteSpace(localBodyId))
            throw new ArgumentException("Body ID is required.", nameof(localBodyId));

        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var scopedBody = new ScopedBodyId(summary.Id, localBodyId);
        if (observer.Mode == UniverseViewMode.Civilization
            && level < SystemKnowledgeLevel.Surveyed
            && !knowledge.IsBodySurveyed(scopedBody))
        {
            throw new KeyNotFoundException("Planetary resources are not visible to this observer.");
        }

        long currentRev;
        long atTicks;
        lock (gate)
        {
            currentRev = revision;
            atTicks = current.AtTicks;
        }

        var isOmniscient = observer.Mode == UniverseViewMode.Omniscient;
        var world = current.InspectBodyGeography(summary, localBodyId, surveyPacks);
        var overlay = current.BuildResourceOverlayProjection(observer.ObserverId, isOmniscient, summary, localBodyId, surveyPacks);

        var deposits = ImmutableArray.CreateBuilder<ProjectedDepositView>();
        if (overlay.DepositIndex is not null)
        {
            foreach (var dep in overlay.DepositIndex.Deposits)
            {
                if (overlay.ProjectDeposit(dep) is { } projected)
                    deposits.Add(projected);
            }
        }

        ImmutableArray<EnvironmentalReservoir> reservoirs = [];
        if (overlay.CanInspectReservoirs)
        {
            var samplePt = latitudeDegrees.HasValue && longitudeDegrees.HasValue
                ? PlanetaryCoordinates.Normalize(new GeodeticPosition(
                    double.DegreesToRadians(latitudeDegrees.Value),
                    double.DegreesToRadians(longitudeDegrees.Value % 360.0),
                    heightKm ?? 0.0))
                : new GeodeticPosition(0, 0, heightKm ?? 0.0);
            var pointSample = PlanetaryEnvironment.At(world, samplePt, 5.0);
            reservoirs = PlanetaryResourceCatalog.EvaluateEnvironmentalReservoirs(world, samplePt, pointSample);
        }

        var activeOrders = current.GetActiveSurveyOrders(observer.ObserverId, isOmniscient, summary.Id, localBodyId)
            .Select(ToOrderView)
            .ToImmutableArray();

        var sites = current.GetBodyExtractionSites(summary, localBodyId, surveyPacks)
            .Where(s => isOmniscient || string.Equals(s.Site.OwnerId, observer.ObserverId, StringComparison.Ordinal))
            .Select(ToSiteView)
            .ToImmutableArray();

        return new(
            currentInstance,
            currentRev,
            summary.Id.Value,
            localBodyId,
            isOmniscient ? "omniscient" : "civilization",
            observer.ObserverId,
            atTicks,
            overlay.BodyLevel.ToString(),
            overlay.SurveyRevision,
            deposits.ToImmutable(),
            reservoirs,
            activeOrders,
            sites);
    }

    public EconomyMutationView StartResourceSurvey(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string kindText,
        double? latitudeDegrees = null,
        double? longitudeDegrees = null,
        string? targetDepositId = null)
    {
        if (string.IsNullOrWhiteSpace(localBodyId))
            throw new ArgumentException("Body ID is required.", nameof(localBodyId));

        var kind = ParseSurveyKind(kindText);
        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var scopedBody = new ScopedBodyId(summary.Id, localBodyId);
        if (observer.Mode == UniverseViewMode.Civilization
            && level < SystemKnowledgeLevel.Surveyed
            && !knowledge.IsBodySurveyed(scopedBody))
        {
            throw new KeyNotFoundException("Body is not visible to this observer.");
        }

        var surveyOwner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        ResourceSurveyOrder started;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before starting a resource survey order.");
            if (targetDepositId is not null && kind == ResourceSurveyOrderKind.SurfaceProspect && observer.Mode == UniverseViewMode.Civilization)
            {
                var projection = current.BuildResourceOverlayProjection(surveyOwner, false, summary, localBodyId, surveyPacks);
                if (projection.DepositIndex is null || !projection.DepositIndex.TryGetById(targetDepositId, out var deposit)
                    || projection.VisibilityFor(deposit).Tier == DepositSurveyTier.None)
                    throw new ArgumentException("Choose a known deposit or prospect coordinates to discover resources.");
            }
            started = current.StartResourceSurvey(surveyOwner, summary, localBodyId, kind, latitudeDegrees, longitudeDegrees,
                targetDepositId, surveyPacks);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }

        var resources = GetBodyResources(observer, systemIdText, localBodyId, sectorHint, latitudeDegrees, longitudeDegrees);
        return new(currentInstance, nextRev, resources, StartedOrder: ToOrderView(started));
    }

    public EconomyMutationView ConfigureExtractor(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string entityId,
        string modeText,
        string commodityId,
        string? targetDepositId,
        double nominalRateKgPerHour,
        double storageCapacityKg,
        bool enabled)
    {
        if (string.IsNullOrWhiteSpace(localBodyId))
            throw new ArgumentException("Body ID is required.", nameof(localBodyId));
        if (string.IsNullOrWhiteSpace(entityId))
            throw new ArgumentException("Entity ID is required.", nameof(entityId));

        var mode = ParseExtractionMode(modeText);
        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var scopedBody = new ScopedBodyId(summary.Id, localBodyId);
        if (observer.Mode == UniverseViewMode.Civilization
            && level < SystemKnowledgeLevel.Surveyed
            && !knowledge.IsBodySurveyed(scopedBody))
        {
            throw new KeyNotFoundException("Body is not visible to this observer.");
        }

        var isOmniscient = observer.Mode == UniverseViewMode.Omniscient;
        var owner = isOmniscient ? "civ-sol" : observer.ObserverId;
        var config = new ExtractorConfiguration(mode, commodityId.Trim(),
            string.IsNullOrWhiteSpace(targetDepositId) ? null : targetDepositId.Trim(),
            nominalRateKgPerHour, storageCapacityKg, enabled);

        ExtractionSiteRecord configured;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before configuring an extractor.");
            configured = current.ConfigureExtractor(owner, isOmniscient, summary, localBodyId, entityId, config, surveyPacks);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }

        var resources = GetBodyResources(observer, systemIdText, localBodyId, sectorHint);
        var configuredView = resources.ExtractionSites.FirstOrDefault(s => string.Equals(s.EntityId, configured.EntityId, StringComparison.Ordinal));
        return new(currentInstance, nextRev, resources, ConfiguredSite: configuredView);
    }

    public EconomyCatalogView GetEconomyCatalog() =>
        new(EconomyMaterials.All, ProductionCatalog.ModuleBlueprints, ProductionCatalog.Recipes);

    public BodyFacilitiesView GetBodyFacilities(
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint = null)
    {
        if (string.IsNullOrWhiteSpace(localBodyId))
            throw new ArgumentException("Body ID is required.", nameof(localBodyId));

        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var scopedBody = new ScopedBodyId(summary.Id, localBodyId);
        if (observer.Mode == UniverseViewMode.Civilization
            && level < SystemKnowledgeLevel.Surveyed
            && !knowledge.IsBodySurveyed(scopedBody))
        {
            throw new KeyNotFoundException("Facility state is not visible to this observer.");
        }

        long currentRev;
        long atTicks;
        lock (gate)
        {
            currentRev = revision;
            atTicks = current.AtTicks;
        }

        var isOmniscient = observer.Mode == UniverseViewMode.Omniscient;
        var facilities = current.GetBodyFacilities(summary.Id, localBodyId)
            .Where(f => isOmniscient || string.Equals(f.ProjectedFacility.OwnerId, observer.ObserverId, StringComparison.Ordinal))
            .Select(ToFacilityView)
            .ToImmutableArray();

        return new(currentInstance, currentRev, summary.Id.Value, localBodyId, atTicks, facilities);
    }

    public FacilityMutationView InitializeFacility(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string? entityId,
        string? name,
        IReadOnlyList<string>? starterModuleBlueprints,
        double? seedWorkforceCapacity,
        bool startOperational)
    {
        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        if (observer.Mode == UniverseViewMode.Civilization
            && level < SystemKnowledgeLevel.Surveyed
            && !knowledge.IsBodySurveyed(new(summary.Id, localBodyId)))
        {
            throw new KeyNotFoundException("Body is not visible to this observer.");
        }

        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        EconomicFacility created;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before initializing a facility.");
            created = current.InitializeEconomicFacility(
                owner, summary, localBodyId, entityId, name, starterModuleBlueprints,
                initialStock: null, seedWorkforceCapacity: seedWorkforceCapacity ?? 24.0,
                startOperational: startOperational);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }

        var bodyFacilities = GetBodyFacilities(observer, systemIdText, localBodyId, sectorHint);
        var view = bodyFacilities.Facilities.FirstOrDefault(f => string.Equals(f.FacilityId, created.FacilityId, StringComparison.Ordinal));
        return new(currentInstance, nextRev, bodyFacilities, view);
    }

    public FacilityMutationView QueueFacilityModule(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string facilityId,
        string blueprintId,
        double scale)
    {
        var (current, currentInstance, _, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before queuing facility construction.");
            current.QueueFacilityModuleConstruction(facilityId, blueprintId, scale);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var bodyFacilities = GetBodyFacilities(observer, systemIdText, localBodyId, sectorHint);
        var view = bodyFacilities.Facilities.FirstOrDefault(f => string.Equals(f.FacilityId, facilityId, StringComparison.Ordinal));
        return new(currentInstance, nextRev, bodyFacilities, view);
    }

    public FacilityMutationView SetFacilityOrder(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string facilityId,
        string recipeId,
        int priority,
        string modeText,
        double? targetBatches,
        bool enabled,
        string? existingOrderId)
    {
        var (current, currentInstance, _, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var orderMode = string.Equals(modeText, "FixedBatches", StringComparison.OrdinalIgnoreCase)
            ? ProductionOrderMode.FixedBatches
            : ProductionOrderMode.Continuous;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before editing production orders.");
            current.UpsertProductionOrder(facilityId, recipeId, priority, orderMode, targetBatches, enabled, existingOrderId);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var bodyFacilities = GetBodyFacilities(observer, systemIdText, localBodyId, sectorHint);
        var view = bodyFacilities.Facilities.FirstOrDefault(f => string.Equals(f.FacilityId, facilityId, StringComparison.Ordinal));
        return new(currentInstance, nextRev, bodyFacilities, view);
    }

    public FacilityMutationView RemoveFacilityOrder(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string facilityId,
        string orderId)
    {
        var (current, currentInstance, _, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before removing production orders.");
            current.RemoveProductionOrder(facilityId, orderId);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var bodyFacilities = GetBodyFacilities(observer, systemIdText, localBodyId, sectorHint);
        var view = bodyFacilities.Facilities.FirstOrDefault(f => string.Equals(f.FacilityId, facilityId, StringComparison.Ordinal));
        return new(currentInstance, nextRev, bodyFacilities, view);
    }

    public FacilityMutationView TransferFacilityStock(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string fromFacilityId,
        string toFacilityId,
        string commodityId,
        double massKg,
        bool allowPartial)
    {
        var (current, currentInstance, _, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before transferring stock.");
            current.TransferBetweenFacilities(fromFacilityId, toFacilityId, commodityId, massKg, allowPartial);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var bodyFacilities = GetBodyFacilities(observer, systemIdText, localBodyId, sectorHint);
        var view = bodyFacilities.Facilities.FirstOrDefault(f => string.Equals(f.FacilityId, toFacilityId, StringComparison.Ordinal));
        return new(currentInstance, nextRev, bodyFacilities, view);
    }

    private static FacilityView ToFacilityView(SampledFacilityState sampled)
    {
        var f = sampled.ProjectedFacility;
        var flow = sampled.Flow;
        return new(
            f.FacilityId,
            f.SystemId,
            f.BodyId,
            f.OwnerId,
            f.Name,
            f.EnvironmentKind.ToString(),
            f.OperationalState.ToString(),
            f.SeedWorkforceCapacity,
            f.LastMaterializedTicks,
            flow.PowerGeneratedKw,
            flow.PowerDemandedKw,
            flow.LaborAvailable,
            flow.LaborUsed,
            flow.OverallThroughputFactor,
            flow.PrimaryBottleneck.ToString(),
            flow.NextCausalTick,
            f.Modules,
            f.Orders,
            flow.Orders,
            f.ConstructionQueue,
            flow.ActiveConstruction,
            sampled.StoragePools,
            f.Inventory.Stocks);
    }

    private static ResourceSurveyOrderKind ParseSurveyKind(string? text) =>
        (text?.Trim().ToLowerInvariant()) switch
        {
            "orbitalcoarse" or "orbitalcoarsescan" or "orbital-coarse" => ResourceSurveyOrderKind.OrbitalCoarseScan,
            "orbitaldetailed" or "orbitaldetailedscan" or "orbital-detailed" => ResourceSurveyOrderKind.OrbitalDetailedScan,
            "surfaceprospect" or "surface-prospect" or "prospect" => ResourceSurveyOrderKind.SurfaceProspect,
            _ => throw new ArgumentException("Survey kind must be 'OrbitalCoarseScan', 'OrbitalDetailedScan', or 'SurfaceProspect'."),
        };

    private static ExtractionMode ParseExtractionMode(string? text) =>
        (text?.Trim().ToLowerInvariant()) switch
        {
            "solid" or "solidexcavation" or "solid-excavation" => ExtractionMode.SolidExcavation,
            "liquid" or "liquidpumping" or "liquid-pumping" => ExtractionMode.LiquidPumping,
            "gas" or "gascollection" or "gas-collection" => ExtractionMode.GasCollection,
            _ => throw new ArgumentException("Extraction mode must be 'SolidExcavation', 'LiquidPumping', or 'GasCollection'."),
        };

    private static ResourceSurveyOrderView ToOrderView(ResourceSurveyOrder order) => new(
        order.OrderId,
        order.ObserverId,
        order.SystemId,
        order.BodyId,
        order.Kind.ToString(),
        order.LatitudeDegrees,
        order.LongitudeDegrees,
        order.TargetDepositId,
        order.StartedAtTicks,
        order.CompletesAtTicks);

    private static ExtractionSiteView ToSiteView(SampledExtractionState sampled) => new(
        sampled.Site.EntityId,
        sampled.Site.SystemId,
        sampled.Site.BodyId,
        sampled.Site.OwnerId,
        sampled.Site.Config.Mode.ToString(),
        sampled.Site.Config.CommodityId,
        sampled.Site.Config.TargetDepositId,
        sampled.Site.Config.NominalRateKgPerHour,
        sampled.EffectiveRateKgPerHour,
        sampled.Site.Config.StorageCapacityKg,
        sampled.ProjectedStoredOutputKg,
        double.IsFinite(sampled.ProjectedRemainingDepositKg) ? Math.Round(sampled.ProjectedRemainingDepositKg, 1) : null,
        sampled.Site.Config.Enabled,
        sampled.ProjectedBottleneck.ToString(),
        sampled.Site.StatusMessage,
        sampled.NextCausalTick);
}
