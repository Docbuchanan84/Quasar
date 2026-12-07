using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Data-driven propulsion and operating envelope category for planetary entities.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PlanetaryPropulsionCategory>))]
public enum PlanetaryPropulsionCategory
{
    Stationary,
    TrackedArmor,
    WheeledGround,
    SurfaceDisplacement,
    Submersible,
    FixedWingAtmospheric,
    HoverAtmospheric,
}

/// <summary>Authoritative operational movement state of a planetary entity.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PlanetaryOperationalState>))]
public enum PlanetaryOperationalState
{
    Stationary,
    Holding,
    MovingDirect,
    FollowingRoute,
    Loitering,
    Blocked,
    EnvironmentalLimit,
}

/// <summary>Routing mode requested when planning or following a multi-waypoint course.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PlanetaryRouteMode>))]
public enum PlanetaryRouteMode
{
    Auto,
    Manual,
}

/// <summary>
/// Data-driven mobility and operating envelope parameters for a planetary entity.
/// Every parameter has an active deterministic simulation effect unless explicitly documented as a future hook.
/// </summary>
public sealed record PlanetaryMobilityProfile(
    PlanetaryPlacementDomain Domain,
    PlanetaryPropulsionCategory Propulsion,
    double MaxSpeedMps,
    double CruiseSpeedMps,
    double CreepSpeedMps,
    double MinAirspeedMps,
    double AccelerationMps2,
    double DecelerationMps2,
    double TurnRateDegPerSec,
    double MaxSlopeDegrees,
    double MinDraftMetres,
    double MinDepthMetres,
    double MaxDepthMetres,
    double VerticalRateMps,
    double MinAtmosphereDensityKgPerM3,
    double ReferenceAtmosphereDensityKgPerM3,
    double MaxAltitudeKm,
    double MinAglMetres,
    bool CanHover,
    bool CanCrossRivers,
    ImmutableArray<PlanetaryLiquid> EligibleLiquids,
    string ProfileName = "Standard")
{
    public static readonly PlanetaryMobilityProfile TankCompanyDefault = new(
        Domain: PlanetaryPlacementDomain.LandSurface,
        Propulsion: PlanetaryPropulsionCategory.TrackedArmor,
        MaxSpeedMps: 18.0,
        CruiseSpeedMps: 12.0,
        CreepSpeedMps: 5.0,
        MinAirspeedMps: 0,
        AccelerationMps2: 1.4,
        DecelerationMps2: 2.8,
        TurnRateDegPerSec: 18.0,
        MaxSlopeDegrees: 26.0,
        MinDraftMetres: 0,
        MinDepthMetres: 0,
        MaxDepthMetres: 0,
        VerticalRateMps: 0,
        MinAtmosphereDensityKgPerM3: 0,
        ReferenceAtmosphereDensityKgPerM3: 0,
        MaxAltitudeKm: 0,
        MinAglMetres: 0,
        CanHover: false,
        CanCrossRivers: false,
        EligibleLiquids: [],
        ProfileName: "Armored Tracked");

    public static readonly PlanetaryMobilityProfile NavalShipDefault = new(
        Domain: PlanetaryPlacementDomain.OceanSurface,
        Propulsion: PlanetaryPropulsionCategory.SurfaceDisplacement,
        MaxSpeedMps: 16.5,
        CruiseSpeedMps: 11.0,
        CreepSpeedMps: 4.5,
        MinAirspeedMps: 0,
        AccelerationMps2: 0.35,
        DecelerationMps2: 0.45,
        TurnRateDegPerSec: 4.5,
        MaxSlopeDegrees: 0,
        MinDraftMetres: 8.0,
        MinDepthMetres: 0,
        MaxDepthMetres: 0,
        VerticalRateMps: 0,
        MinAtmosphereDensityKgPerM3: 0,
        ReferenceAtmosphereDensityKgPerM3: 0,
        MaxAltitudeKm: 0,
        MinAglMetres: 0,
        CanHover: false,
        CanCrossRivers: false,
        EligibleLiquids: PlanetaryEntityArchetypes.AllOceanLiquids,
        ProfileName: "Surface Warship");

    public static readonly PlanetaryMobilityProfile SubmarineDefault = new(
        Domain: PlanetaryPlacementDomain.SubmergedLiquid,
        Propulsion: PlanetaryPropulsionCategory.Submersible,
        MaxSpeedMps: 14.0,
        CruiseSpeedMps: 8.5,
        CreepSpeedMps: 3.5,
        MinAirspeedMps: 0,
        AccelerationMps2: 0.25,
        DecelerationMps2: 0.35,
        TurnRateDegPerSec: 5.0,
        MaxSlopeDegrees: 0,
        MinDraftMetres: 20.0,
        MinDepthMetres: 20.0,
        MaxDepthMetres: 1_200.0,
        VerticalRateMps: 2.5,
        MinAtmosphereDensityKgPerM3: 0,
        ReferenceAtmosphereDensityKgPerM3: 0,
        MaxAltitudeKm: 0,
        MinAglMetres: 0,
        CanHover: false,
        CanCrossRivers: false,
        EligibleLiquids: PlanetaryEntityArchetypes.SubmarineWaterLiquids,
        ProfileName: "Attack Submarine");

    public static readonly PlanetaryMobilityProfile FixedWingAircraftDefault = new(
        Domain: PlanetaryPlacementDomain.Atmospheric,
        Propulsion: PlanetaryPropulsionCategory.FixedWingAtmospheric,
        MaxSpeedMps: 260.0,
        CruiseSpeedMps: 195.0,
        CreepSpeedMps: 110.0,
        MinAirspeedMps: 75.0,
        AccelerationMps2: 6.5,
        DecelerationMps2: 5.0,
        TurnRateDegPerSec: 12.0,
        MaxSlopeDegrees: 0,
        MinDraftMetres: 0,
        MinDepthMetres: 0,
        MaxDepthMetres: 0,
        VerticalRateMps: 22.0,
        MinAtmosphereDensityKgPerM3: 0.14,
        ReferenceAtmosphereDensityKgPerM3: 1.225,
        MaxAltitudeKm: 18.0,
        MinAglMetres: 120.0,
        CanHover: false,
        CanCrossRivers: true,
        EligibleLiquids: [],
        ProfileName: "Fixed-Wing Strike/Recon");

    public static readonly PlanetaryMobilityProfile HoverRotaryAircraftPreset = new(
        Domain: PlanetaryPlacementDomain.Atmospheric,
        Propulsion: PlanetaryPropulsionCategory.HoverAtmospheric,
        MaxSpeedMps: 88.0,
        CruiseSpeedMps: 65.0,
        CreepSpeedMps: 22.0,
        MinAirspeedMps: 0.0,
        AccelerationMps2: 4.5,
        DecelerationMps2: 5.0,
        TurnRateDegPerSec: 28.0,
        MaxSlopeDegrees: 0,
        MinDraftMetres: 0,
        MinDepthMetres: 0,
        MaxDepthMetres: 0,
        VerticalRateMps: 12.0,
        MinAtmosphereDensityKgPerM3: 0.25,
        ReferenceAtmosphereDensityKgPerM3: 1.225,
        MaxAltitudeKm: 7.5,
        MinAglMetres: 45.0,
        CanHover: true,
        CanCrossRivers: true,
        EligibleLiquids: [],
        ProfileName: "VTOL / Rotary-Wing");

    public static readonly PlanetaryMobilityProfile LowDensityAtmosphericPreset = new(
        Domain: PlanetaryPlacementDomain.Atmospheric,
        Propulsion: PlanetaryPropulsionCategory.FixedWingAtmospheric,
        MaxSpeedMps: 210.0,
        CruiseSpeedMps: 145.0,
        CreepSpeedMps: 90.0,
        MinAirspeedMps: 52.0,
        AccelerationMps2: 4.0,
        DecelerationMps2: 3.5,
        TurnRateDegPerSec: 9.0,
        MaxSlopeDegrees: 0,
        MinDraftMetres: 0,
        MinDepthMetres: 0,
        MaxDepthMetres: 0,
        VerticalRateMps: 14.0,
        MinAtmosphereDensityKgPerM3: 0.008,
        ReferenceAtmosphereDensityKgPerM3: 0.020,
        MaxAltitudeKm: 28.0,
        MinAglMetres: 150.0,
        CanHover: false,
        CanCrossRivers: true,
        EligibleLiquids: [],
        ProfileName: "Thin-Atmosphere High-Lift Wing");

    public static readonly PlanetaryMobilityProfile StationaryLandDefault = new(
        Domain: PlanetaryPlacementDomain.LandSurface,
        Propulsion: PlanetaryPropulsionCategory.Stationary,
        MaxSpeedMps: 0,
        CruiseSpeedMps: 0,
        CreepSpeedMps: 0,
        MinAirspeedMps: 0,
        AccelerationMps2: 0,
        DecelerationMps2: 0,
        TurnRateDegPerSec: 0,
        MaxSlopeDegrees: 35.0,
        MinDraftMetres: 0,
        MinDepthMetres: 0,
        MaxDepthMetres: 0,
        VerticalRateMps: 0,
        MinAtmosphereDensityKgPerM3: 0,
        ReferenceAtmosphereDensityKgPerM3: 0,
        MaxAltitudeKm: 0,
        MinAglMetres: 0,
        CanHover: false,
        CanCrossRivers: false,
        EligibleLiquids: [],
        ProfileName: "Stationary Facility");

    public static readonly PlanetaryMobilityProfile CargoRoverDefault = new(
        Domain: PlanetaryPlacementDomain.LandSurface,
        Propulsion: TankCompanyDefault.Propulsion,
        MaxSpeedMps: 14.0,
        CruiseSpeedMps: 11.0,
        CreepSpeedMps: 3.5,
        MinAirspeedMps: 0.0,
        AccelerationMps2: 1.2,
        DecelerationMps2: 2.0,
        TurnRateDegPerSec: 18.0,
        MaxSlopeDegrees: 28.0,
        MinDraftMetres: 0,
        MinDepthMetres: 0,
        MaxDepthMetres: 0,
        VerticalRateMps: 0,
        MinAtmosphereDensityKgPerM3: 0,
        ReferenceAtmosphereDensityKgPerM3: 0,
        MaxAltitudeKm: 0,
        MinAglMetres: 0,
        CanHover: false,
        CanCrossRivers: false,
        EligibleLiquids: [],
        ProfileName: "Civilian Cargo Rover (15 t)");

    public static readonly PlanetaryMobilityProfile CargoShipDefault = new(
        Domain: PlanetaryPlacementDomain.OceanSurface,
        Propulsion: NavalShipDefault.Propulsion,
        MaxSpeedMps: 14.0,
        CruiseSpeedMps: 11.5,
        CreepSpeedMps: 4.0,
        MinAirspeedMps: 0.0,
        AccelerationMps2: 0.12,
        DecelerationMps2: 0.16,
        TurnRateDegPerSec: 2.2,
        MaxSlopeDegrees: 0,
        MinDraftMetres: 6.0,
        MinDepthMetres: 0,
        MaxDepthMetres: 0,
        VerticalRateMps: 0,
        MinAtmosphereDensityKgPerM3: 0,
        ReferenceAtmosphereDensityKgPerM3: 0,
        MaxAltitudeKm: 0,
        MinAglMetres: 0,
        CanHover: false,
        CanCrossRivers: true,
        EligibleLiquids: PlanetaryEntityArchetypes.AllOceanLiquids,
        ProfileName: "Civilian Bulk Cargo Ship (500 t)");

    public static readonly PlanetaryMobilityProfile CargoAircraftDefault = new(
        Domain: PlanetaryPlacementDomain.Atmospheric,
        Propulsion: PlanetaryPropulsionCategory.FixedWingAtmospheric,
        MaxSpeedMps: 215.0,
        CruiseSpeedMps: 170.0,
        CreepSpeedMps: 85.0,
        MinAirspeedMps: 48.0,
        AccelerationMps2: 3.8,
        DecelerationMps2: 3.5,
        TurnRateDegPerSec: 8.5,
        MaxSlopeDegrees: 0,
        MinDraftMetres: 0,
        MinDepthMetres: 0,
        MaxDepthMetres: 0,
        VerticalRateMps: 14.0,
        MinAtmosphereDensityKgPerM3: 0.008,
        ReferenceAtmosphereDensityKgPerM3: 0.020,
        MaxAltitudeKm: 24.0,
        MinAglMetres: 120.0,
        CanHover: false,
        CanCrossRivers: true,
        EligibleLiquids: [],
        ProfileName: "Civilian Cargo Freighter Aircraft (25 t)");

    public static readonly PlanetaryMobilityProfile StationarySubterraneanDefault =
        StationaryLandDefault with { Domain = PlanetaryPlacementDomain.SubterraneanLand, ProfileName = "Subterranean Complex" };

    public static PlanetaryMobilityProfile DefaultFor(PlanetaryEntityKind kind) => kind switch
    {
        PlanetaryEntityKind.TankCompany => TankCompanyDefault,
        PlanetaryEntityKind.CargoRover => CargoRoverDefault,
        PlanetaryEntityKind.CargoShip => CargoShipDefault,
        PlanetaryEntityKind.CargoAircraft => CargoAircraftDefault,
        PlanetaryEntityKind.GroundVehicle => TankCompanyDefault with { MaxSpeedMps = 14.0, CruiseSpeedMps = 10.0, ProfileName = "Light Ground Vehicle" },
        PlanetaryEntityKind.NavalShip => NavalShipDefault,
        PlanetaryEntityKind.Submarine => SubmarineDefault,
        PlanetaryEntityKind.AtmosphericCraft => FixedWingAircraftDefault,
        PlanetaryEntityKind.AtmosphericVehicle => FixedWingAircraftDefault with { ProfileName = "Atmospheric Vehicle" },
        PlanetaryEntityKind.SubterraneanFacility => StationarySubterraneanDefault,
        _ => StationaryLandDefault,
    };

    public bool IsMobile => Propulsion != PlanetaryPropulsionCategory.Stationary && MaxSpeedMps > 0;

    public void Validate()
    {
        if (!double.IsFinite(MaxSpeedMps) || MaxSpeedMps < 0)
            throw new ArgumentException("MaxSpeedMps must be finite and non-negative.");
        if (!double.IsFinite(CruiseSpeedMps) || CruiseSpeedMps < 0 || CruiseSpeedMps > Math.Max(MaxSpeedMps, 1e-9))
            throw new ArgumentException("CruiseSpeedMps must lie in [0, MaxSpeedMps].");
        if (!double.IsFinite(CreepSpeedMps) || CreepSpeedMps < 0 || CreepSpeedMps > Math.Max(MaxSpeedMps, 1e-9))
            throw new ArgumentException("CreepSpeedMps must lie in [0, MaxSpeedMps].");
        if (!double.IsFinite(MinAirspeedMps) || MinAirspeedMps < 0 || MinAirspeedMps > Math.Max(MaxSpeedMps, 1e-9))
            throw new ArgumentException("MinAirspeedMps must lie in [0, MaxSpeedMps].");
        if (!double.IsFinite(AccelerationMps2) || AccelerationMps2 < 0 || !double.IsFinite(DecelerationMps2) || DecelerationMps2 < 0)
            throw new ArgumentException("Acceleration and deceleration rates must be non-negative.");
        if (!double.IsFinite(TurnRateDegPerSec) || TurnRateDegPerSec < 0)
            throw new ArgumentException("TurnRateDegPerSec must be non-negative.");
        if (!double.IsFinite(MaxSlopeDegrees) || MaxSlopeDegrees < 0 || MaxSlopeDegrees > 89)
            throw new ArgumentException("MaxSlopeDegrees must lie in [0, 89].");
        if (!double.IsFinite(MinDraftMetres) || MinDraftMetres < 0)
            throw new ArgumentException("MinDraftMetres must be non-negative.");
        if (!double.IsFinite(MinDepthMetres) || MinDepthMetres < 0 || !double.IsFinite(MaxDepthMetres) || MaxDepthMetres < MinDepthMetres)
            throw new ArgumentException("Depth bounds must be finite with MaxDepthMetres >= MinDepthMetres >= 0.");
        if (!double.IsFinite(VerticalRateMps) || VerticalRateMps < 0)
            throw new ArgumentException("VerticalRateMps must be non-negative.");
        if (!double.IsFinite(MinAtmosphereDensityKgPerM3) || MinAtmosphereDensityKgPerM3 < 0)
            throw new ArgumentException("MinAtmosphereDensityKgPerM3 must be non-negative.");
        if (!double.IsFinite(MaxAltitudeKm) || MaxAltitudeKm < 0 || !double.IsFinite(MinAglMetres) || MinAglMetres < 0)
            throw new ArgumentException("Altitude and AGL limits must be non-negative.");
    }
}

/// <summary>Per-entity notification and time-interrupt preferences for terrestrial movement events.</summary>
public sealed record PlanetaryNotificationPreferences(
    bool InterruptOnArrival = true,
    bool InterruptOnWaypoint = false,
    bool InterruptOnObstruction = true,
    bool InterruptOnVerticalComplete = false,
    bool RecordEvents = true)
{
    public static PlanetaryNotificationPreferences Default { get; } = new();
}

/// <summary>One waypoint on a plotted planetary course, distinguishing player-placed from engine-generated points.</summary>
public sealed record PlanetaryWaypoint(
    string Id,
    double LatitudeDegrees,
    double LongitudeDegrees,
    bool IsUserWaypoint = true,
    double? SpeedMps = null,
    double? DepthMetres = null,
    double? AltitudeKm = null);

/// <summary>Validated summary of one leg between consecutive waypoints.</summary>
public sealed record PlanetaryRouteSegmentSummary(
    int FromIndex,
    int ToIndex,
    double DistanceKm,
    double EffectiveSpeedMps,
    double DurationSeconds,
    bool IsValid,
    string? Reason,
    ImmutableArray<string> Modifiers);

/// <summary>Complete route preview/validation result for Auto or Manual plotting.</summary>
public sealed record PlanetaryRoutePlan(
    bool IsValid,
    string Reason,
    PlanetaryRouteMode Mode,
    ImmutableArray<PlanetaryWaypoint> Waypoints,
    ImmutableArray<PlanetaryRouteSegmentSummary> Segments,
    double TotalDistanceKm,
    double TotalDurationSeconds,
    double? BlockingLatitudeDegrees = null,
    double? BlockingLongitudeDegrees = null,
    int ExpandedNodes = 0,
    bool BudgetExhausted = false);

/// <summary>Authoritative persisted route-following state on a planetary entity.</summary>
public sealed record PlanetaryActiveRoute(
    PlanetaryRouteMode Mode,
    ImmutableArray<PlanetaryWaypoint> Waypoints,
    int NextWaypointIndex,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long SegmentStartTicks,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long SegmentEndTicks,
    GeodeticPosition SegmentStartLocation,
    double SegmentStartSpeedMps,
    double SegmentTargetSpeedMps,
    double SegmentEffectiveSpeedMps,
    double SegmentDistanceKm,
    double SegmentHeadingRadians,
    double TotalRemainingDistanceKm,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long EstimatedArrivalTicks);

/// <summary>Authoritative persisted direct heading + speed order with bounded obstacle lookahead.</summary>
public sealed record PlanetaryDirectOrder(
    double OrderedHeadingRadians,
    double OrderedSpeedMps,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AnchorTicks,
    GeodeticPosition AnchorLocation,
    double StartSpeedMps,
    double EffectiveSpeedMps,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long ValidThroughTicks,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long? ObstacleTicks = null,
    GeodeticPosition? ObstacleLocation = null,
    string? ObstacleReason = null);

/// <summary>Authoritative persisted vertical climb/descent or dive/surface transition.</summary>
public sealed record PlanetaryVerticalTransition(
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long StartTicks,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long EndTicks,
    double StartValue,
    double TargetValue,
    bool IsDepthMetres);

/// <summary>Lightweight terrestrial entity descriptor for scoped object trees (no map coordinates leaked to space views).</summary>
public sealed record TerrestrialTreeEntry(
    string Id,
    string SystemId,
    string BodyId,
    string Kind,
    string Domain,
    string Label,
    int Quantity,
    string OperationalState,
    string OwnerId,
    string? ParentOrganizationId);

/// <summary>Lightweight per-body terrestrial unit count breakdown for planet cards and tree badges.</summary>
public sealed record BodyTerrestrialSummary(
    string BodyId,
    int GroundUnits,
    int SurfaceVessels,
    int Submarines,
    int AtmosphericCraft,
    int Facilities,
    int ActiveOrders,
    int TotalEntities)
{
    public static BodyTerrestrialSummary Empty(string bodyId) => new(bodyId, 0, 0, 0, 0, 0, 0, 0);
}

/// <summary>Lightweight per-system terrestrial presence aggregation for system cards and tree navigation.</summary>
public sealed record SystemTerrestrialSummary(
    string SystemId,
    int GroundUnits,
    int SurfaceVessels,
    int Submarines,
    int AtmosphericCraft,
    int Facilities,
    int ActiveOrders,
    int TotalEntities,
    ImmutableArray<BodyTerrestrialSummary> ByBody,
    ImmutableArray<TerrestrialTreeEntry> Entries);
