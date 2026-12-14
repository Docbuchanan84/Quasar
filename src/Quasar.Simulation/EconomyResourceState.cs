using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Observer-scoped planetary resource survey maturity for a single celestial body.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BodyResourceSurveyLevel>))]
public enum BodyResourceSurveyLevel
{
    None = 0,
    OrbitalCoarse = 1,
    OrbitalDetailed = 2,
}

/// <summary>Observer-scoped knowledge maturity for a specific finite resource deposit.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DepositSurveyTier>))]
public enum DepositSurveyTier
{
    None = 0,
    CoarseOrbital = 1,
    DetailedOrbital = 2,
    Prospected = 3,
}

/// <summary>Timed survey action scheduled on the campaign clock.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ResourceSurveyOrderKind>))]
public enum ResourceSurveyOrderKind
{
    OrbitalCoarseScan = 0,
    OrbitalDetailedScan = 1,
    SurfaceProspect = 2,
}

/// <summary>Three phase-compatible extraction modes enforced against local environment and deposit geometry.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ExtractionMode>))]
public enum ExtractionMode
{
    SolidExcavation = 0,
    LiquidPumping = 1,
    GasCollection = 2,
}

/// <summary>Explainable bottleneck preventing or limiting extraction at a facility.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ExtractionBottleneck>))]
public enum ExtractionBottleneck
{
    None = 0,
    Disabled = 1,
    SiteIncompatible = 2,
    DepositDepleted = 3,
    OutputStorageFull = 4,
    UnsurveyedTarget = 5,
    PowerInsufficient = 6,
}

/// <summary>Sparse record of a prospected finite deposit for one observer.</summary>
public sealed record DepositSurveyRecord(
    string DepositKey,
    DepositSurveyTier Tier,
    double Confidence,
    long ObservedAtTicks);

/// <summary>In-flight timed survey or surface prospecting order completing causally on the campaign clock.</summary>
public sealed record ResourceSurveyOrder(
    string OrderId,
    string ObserverId,
    string SystemId,
    string BodyId,
    ResourceSurveyOrderKind Kind,
    double? LatitudeDegrees,
    double? LongitudeDegrees,
    string? TargetDepositId,
    long StartedAtTicks,
    long CompletesAtTicks);

/// <summary>Sparse durable resource survey knowledge for one observer (0 bytes for unsurveyed worlds).</summary>
public sealed record ObserverResourceSurveyState(
    string ObserverId,
    long SurveyRevision,
    ImmutableArray<BodyResourceSurveyEntry> BodyLevels,
    ImmutableArray<DepositSurveyRecord> ProspectedDeposits)
{
    public static ObserverResourceSurveyState Empty(string observerId) =>
        new(observerId, 0, [], []);
}

/// <summary>Serializable body survey level entry keyed by "{systemId}/{bodyId}".</summary>
public sealed record BodyResourceSurveyEntry(
    string BodyKey,
    BodyResourceSurveyLevel Level);

/// <summary>Sparse mutable depletion record keyed by "{systemId}/{bodyId}/{depositId}" (0 bytes for untouched deposits).</summary>
public sealed record DepositDepletionRecord(
    string DepositKey,
    double ExtractedMassKg);

/// <summary>Player-authored extractor configuration installed on a planetary facility.</summary>
public sealed record ExtractorConfiguration(
    ExtractionMode Mode,
    string CommodityId,
    string? TargetDepositId,
    double NominalRateKgPerHour,
    double StorageCapacityKg,
    bool Enabled = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? InstalledDesignId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? InstalledDesignRevision = null);

/// <summary>Authoritative extraction state bound to a placed planetary facility.</summary>
public sealed record ExtractionSiteRecord(
    string EntityId,
    string SystemId,
    string BodyId,
    string OwnerId,
    ExtractorConfiguration Config,
    double StoredOutputKg,
    double EffectiveRateKgPerHour,
    long LastUpdatedTicks,
    ExtractionBottleneck Bottleneck,
    string? StatusMessage);

/// <summary>Analytically projected view of an extraction site at an arbitrary campaign tick.</summary>
public sealed record SampledExtractionState(
    ExtractionSiteRecord Site,
    double ProjectedStoredOutputKg,
    double ProjectedRemainingDepositKg,
    double EffectiveRateKgPerHour,
    ExtractionBottleneck ProjectedBottleneck,
    long? NextCausalTick);

/// <summary>
/// Sparse durable economy state attached to <see cref="SeededCampaignCheckpoint"/> v2 (state_format = 1002).
/// Persists only mutable survey progression, active survey orders, touched deposit depletions, and configured extractors.
/// </summary>
public sealed record EconomyStateDelta(
    ImmutableArray<ObserverResourceSurveyState> ResourceSurveys,
    ImmutableArray<ResourceSurveyOrder> ActiveSurveyOrders,
    ImmutableArray<DepositDepletionRecord> DepositDepletions,
    ImmutableArray<ExtractionSiteRecord> ExtractionSites,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<EconomicFacility> Facilities = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<TransportOrder> TransportOrders = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<InfrastructureLink> InfrastructureLinks = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<SpacecraftCargoRecord> SpacecraftCargo = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<SurfaceToOrbitTransfer> SurfaceToOrbitTransfers = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<ResupplyPolicy> ResupplyPolicies = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<ScheduledCorridorService> ScheduledCorridorServices = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<PopulationCohort> PopulationCohorts = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<PassengerTransferOrder> PassengerTransfers = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<ObserverTechnologyState> TechnologyStates = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<ResearchProjectOrder> ResearchOrders = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<ComponentDesignRecord> ComponentDesigns = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<AssemblyDesignRecord> AssemblyDesigns = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<ManufacturedHardwareItem> ManufacturedHardware = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    OperationsStateDelta? Operations = null)
{
    public static EconomyStateDelta Empty { get; } = new([], [], [], [], [], [], [], [], [], [], [], [], [], [], [], [], [], [], null);

    public bool IsEmpty =>
        ResourceSurveys.IsDefaultOrEmpty
        && ActiveSurveyOrders.IsDefaultOrEmpty
        && DepositDepletions.IsDefaultOrEmpty
        && ExtractionSites.IsDefaultOrEmpty
        && Facilities.IsDefaultOrEmpty
        && TransportOrders.IsDefaultOrEmpty
        && InfrastructureLinks.IsDefaultOrEmpty
        && SpacecraftCargo.IsDefaultOrEmpty
        && SurfaceToOrbitTransfers.IsDefaultOrEmpty
        && ResupplyPolicies.IsDefaultOrEmpty
        && ScheduledCorridorServices.IsDefaultOrEmpty
        && PopulationCohorts.IsDefaultOrEmpty
        && PassengerTransfers.IsDefaultOrEmpty
        && TechnologyStates.IsDefaultOrEmpty
        && ResearchOrders.IsDefaultOrEmpty
        && ComponentDesigns.IsDefaultOrEmpty
        && AssemblyDesigns.IsDefaultOrEmpty
        && ManufacturedHardware.IsDefaultOrEmpty
        && (Operations is null || Operations.IsEmpty);
}

/// <summary>Observer-gated view of one finite deposit after applying survey knowledge and depletion.</summary>
public sealed record ProjectedDepositView(
    string DepositId,
    string Name,
    string CommodityId,
    PlanetaryMaterialPhase Phase,
    double CentreLatitudeDegrees,
    double CentreLongitudeDegrees,
    double RadiusKm,
    double? TopDepthKm,
    double? BottomDepthKm,
    double? GradeMassFraction,
    double? RemainingReserveKg,
    double? InitialReserveKg,
    bool? RequiresSubterranean,
    DepositSurveyTier SurveyTier,
    double Confidence,
    GeographyEvidence Evidence,
    string Qualification);

/// <summary>
/// Observer-gated projection policy applied before serializing planetary geography tiles, point profiles,
/// or body resource listings so unsurveyed deposits can never leak through caches or HTTP responses.
/// </summary>
public sealed class ResourceOverlayProjection
{
    public static ResourceOverlayProjection Omniscient { get; } = new(
        isOmniscient: true,
        systemId: "",
        bodyId: "",
        bodyLevel: BodyResourceSurveyLevel.OrbitalDetailed,
        surveyRevision: 0,
        prospectedDeposits: ImmutableDictionary<string, DepositSurveyRecord>.Empty,
        depletions: ImmutableDictionary<string, double>.Empty,
        depositIndex: null);

    public ResourceOverlayProjection(
        bool isOmniscient,
        string systemId,
        string bodyId,
        BodyResourceSurveyLevel bodyLevel,
        long surveyRevision,
        IReadOnlyDictionary<string, DepositSurveyRecord> prospectedDeposits,
        IReadOnlyDictionary<string, double> depletions,
        PlanetaryBodyDepositIndex? depositIndex)
    {
        IsOmniscient = isOmniscient;
        SystemId = systemId;
        BodyId = bodyId;
        BodyLevel = isOmniscient ? BodyResourceSurveyLevel.OrbitalDetailed : bodyLevel;
        SurveyRevision = surveyRevision;
        ProspectedDeposits = prospectedDeposits;
        Depletions = depletions;
        DepositIndex = depositIndex;
    }

    public bool IsOmniscient { get; }
    public string SystemId { get; }
    public string BodyId { get; }
    public BodyResourceSurveyLevel BodyLevel { get; }
    public bool CanInspectReservoirs => BodyLevel >= BodyResourceSurveyLevel.OrbitalDetailed;
    public long SurveyRevision { get; }
    public IReadOnlyDictionary<string, DepositSurveyRecord> ProspectedDeposits { get; }
    public IReadOnlyDictionary<string, double> Depletions { get; }
    public PlanetaryBodyDepositIndex? DepositIndex { get; }

    public string DepositKey(string depositId) => $"{SystemId}/{BodyId}/{depositId}";

    public double RemainingReserveKg(ResourceDeposit deposit)
    {
        var extracted = Depletions.TryGetValue(DepositKey(deposit.DepositId), out var d) ? d : 0.0;
        return Math.Max(0.0, deposit.InitialReserveKg - extracted);
    }

    public (DepositSurveyTier Tier, double Confidence) VisibilityFor(ResourceDeposit deposit)
    {
        if (IsOmniscient)
            return (DepositSurveyTier.Prospected, 1.0);

        if (ProspectedDeposits.TryGetValue(DepositKey(deposit.DepositId), out var record))
            return (record.Tier, record.Confidence);

        if (BodyLevel == BodyResourceSurveyLevel.OrbitalDetailed)
            return (DepositSurveyTier.DetailedOrbital, 0.75);

        if (BodyLevel == BodyResourceSurveyLevel.OrbitalCoarse)
        {
            // Coarse orbital scans detect near-surface and major regional provinces, not deep narrow veins.
            if (!deposit.RequiresSubterranean || deposit.TopDepthKm <= 0.35)
                return (DepositSurveyTier.CoarseOrbital, 0.45);
        }

        return (DepositSurveyTier.None, 0.0);
    }

    internal double? MapPriority(ResourceDeposit deposit)
    {
        var (tier, _) = VisibilityFor(deposit);
        if (tier == DepositSurveyTier.None)
            return null;

        var access = tier >= DepositSurveyTier.DetailedOrbital && !deposit.RequiresSubterranean ? 1.0 : 0.0;
        return access + 2.0 * SurveyGrade(deposit, tier);
    }

    internal static double SurveyGrade(ResourceDeposit deposit, DepositSurveyTier tier) => tier switch
    {
        DepositSurveyTier.CoarseOrbital => Math.Round(deposit.GradeMassFraction * 20.0) / 20.0,
        DepositSurveyTier.DetailedOrbital => Math.Round(deposit.GradeMassFraction, 2),
        _ => deposit.GradeMassFraction,
    };

    public ProjectedDepositView? ProjectDeposit(ResourceDeposit deposit)
    {
        var (tier, confidence) = VisibilityFor(deposit);
        if (tier == DepositSurveyTier.None)
            return null;

        var remaining = RemainingReserveKg(deposit);
        if (tier == DepositSurveyTier.CoarseOrbital)
        {
            // Coarse orbital: commodity & footprint visible, grade coarsened to nearest 5%, depth & reserve hidden.
            var coarseGrade = SurveyGrade(deposit, tier);
            return new(
                deposit.DepositId,
                deposit.Name,
                deposit.CommodityId,
                deposit.Phase,
                deposit.CentreLatitudeDegrees,
                deposit.CentreLongitudeDegrees,
                deposit.RadiusKm,
                TopDepthKm: null,
                BottomDepthKm: null,
                GradeMassFraction: coarseGrade,
                RemainingReserveKg: null,
                InitialReserveKg: null,
                RequiresSubterranean: null,
                SurveyTier: tier,
                Confidence: confidence,
                Evidence: deposit.Evidence,
                Qualification: "Coarse orbital spectral detection — run Detailed Orbital Scan or Surface Prospect for exact depth and reserves.");
        }

        if (tier == DepositSurveyTier.DetailedOrbital)
        {
            // Detailed orbital: depth and grade known; reserve estimated to order-of-magnitude band.
            var orderMag = remaining > 0 ? Math.Pow(10.0, Math.Floor(Math.Log10(remaining))) : 0.0;
            var roundedReserve = orderMag > 0 ? Math.Round(remaining / orderMag, 1) * orderMag : 0.0;
            return new(
                deposit.DepositId,
                deposit.Name,
                deposit.CommodityId,
                deposit.Phase,
                deposit.CentreLatitudeDegrees,
                deposit.CentreLongitudeDegrees,
                deposit.RadiusKm,
                TopDepthKm: deposit.TopDepthKm,
                BottomDepthKm: deposit.BottomDepthKm,
                GradeMassFraction: SurveyGrade(deposit, tier),
                RemainingReserveKg: roundedReserve,
                InitialReserveKg: null,
                RequiresSubterranean: deposit.RequiresSubterranean,
                SurveyTier: tier,
                Confidence: confidence,
                Evidence: deposit.Evidence,
                Qualification: "Detailed orbital estimate — surface prospect to confirm exact mineable reserve.");
        }

        return new(
            deposit.DepositId,
            deposit.Name,
            deposit.CommodityId,
            deposit.Phase,
            deposit.CentreLatitudeDegrees,
            deposit.CentreLongitudeDegrees,
            deposit.RadiusKm,
            TopDepthKm: deposit.TopDepthKm,
            BottomDepthKm: deposit.BottomDepthKm,
            GradeMassFraction: deposit.GradeMassFraction,
            RemainingReserveKg: Math.Round(remaining, 1),
            InitialReserveKg: Math.Round(deposit.InitialReserveKg, 1),
            RequiresSubterranean: deposit.RequiresSubterranean,
            SurveyTier: tier,
            Confidence: confidence,
            Evidence: deposit.Evidence,
            Qualification: deposit.Qualification);
    }

    /// <summary>Filters a point geology profile so unsurveyed occurrences never leak to civilization observers.</summary>
    public PlanetaryGeologyProfile ProjectPointGeology(PlanetaryGeologyProfile profile, GeodeticPosition point)
    {
        if (DepositIndex is null || profile.MaximumDepthKm <= 0
            || (BodyLevel == BodyResourceSurveyLevel.None && ProspectedDeposits.Count == 0))
            return IsOmniscient ? profile : profile with { Occurrences = [] };

        var lat = double.RadiansToDegrees(point.LatitudeRadians);
        var lon = double.RadiansToDegrees(point.LongitudeRadians);
        var visible = ImmutableArray.CreateBuilder<PlanetaryOccurrence>();
        // Geological providers can include occurrences outside the economy catalogue.
        // Only the surveyed deposit index establishes what the observer has discovered.
        foreach (var deposit in DepositIndex.QueryAt(lat, lon, profile.MaximumDepthKm))
        {
            if (ProjectDeposit(deposit) is not { } projected)
                continue;
            visible.Add(deposit.ToOccurrence() with
            {
                TopDepthKm = projected.TopDepthKm,
                BottomDepthKm = projected.BottomDepthKm,
                GradeMassFraction = projected.GradeMassFraction,
                InPlaceMassKg = projected.RemainingReserveKg,
                Qualification = projected.Qualification,
            });
        }
        if (IsOmniscient)
        {
            foreach (var occurrence in profile.Occurrences)
            {
                if (!DepositIndex.TryGetById(occurrence.Id, out _))
                    visible.Add(occurrence);
            }
        }
        return profile with { Occurrences = visible.ToImmutable() };
    }
}
