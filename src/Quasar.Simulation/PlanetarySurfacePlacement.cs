using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Physical domain required for placing a planetary entity.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PlanetaryPlacementDomain>))]
public enum PlanetaryPlacementDomain
{
    LandSurface,
    OceanSurface,
    SubmergedLiquid,
    SubterraneanLand,
    Atmospheric,
}

/// <summary>Data-driven placement rules, default footprint dimensions, and fluid eligibility for one entity archetype.</summary>
public sealed record PlanetaryEntityArchetype(
    PlanetaryEntityKind Kind,
    string Key,
    string Label,
    PlanetaryPlacementDomain Domain,
    PlanetaryDimensions DefaultDimensions,
    ImmutableArray<PlanetaryLiquid> EligibleLiquids,
    bool AllowDepthControl,
    double DefaultDepthMetres,
    double MinDepthMetres,
    double MaxDepthMetres,
    double MinDraftMetres,
    bool CanMove,
    double DefaultSpeedMetresPerSecond,
    string Description,
    int DefaultQuantity = 1,
    double DefaultAltitudeKm = 0,
    PlanetaryMobilityProfile? DefaultMobility = null)
{
    public PlanetaryMobilityProfile Mobility => DefaultMobility ?? PlanetaryMobilityProfile.DefaultFor(Kind);
}

/// <summary>
/// Authoritative 2D footprint and 3D bounding volume of a placed planetary entity.
/// Designed so downstream military, sensor, logistics, bombardment, and hazard systems can
/// query 2D surface plots OR 3D vertical/subterranean/undersea volumes uniformly.
/// </summary>
public sealed record PlanetarySpatialRegion(
    double CenterLatitudeDegrees,
    double CenterLongitudeDegrees,
    double CenterHeightKm,
    double HeadingDegrees,
    double LengthMetres,
    double WidthMetres,
    double HeightMetres,
    double BottomHeightKm,
    double TopHeightKm,
    double FootprintRadiusMetres,
    double MinLatitudeDegrees,
    double MaxLatitudeDegrees,
    double MinLongitudeDegrees,
    double MaxLongitudeDegrees,
    Position3 BodyFixedCenterKm,
    double BoundingRadiusKm);

/// <summary>Result of validating a candidate placement against authoritative surface, hydrography, biome, and spatial overlap rules.</summary>
public sealed record PlanetaryPlacementEvaluation(
    bool IsValid,
    string Reason,
    PlanetaryEntityKind Kind,
    PlanetaryPlacementDomain Domain,
    GeodeticPosition ResolvedLocation,
    double DepthMetres,
    double? SurfaceElevationMetres,
    double? LiquidSurfaceMetres,
    double? LiquidDepthMetres,
    PlanetaryWaterCoverage WaterCoverage,
    PlanetaryLiquid? Liquid,
    string? BiomeId,
    string? BiomeName,
    PlanetarySpatialRegion? SpatialRegion,
    ImmutableArray<string> Overlapping2dEntityIds,
    ImmutableArray<string> Overlapping3dEntityIds);

/// <summary>Minimal spatial descriptor for any entity registered on a celestial body.</summary>
public readonly record struct PlanetarySpatialEntry(string EntityId, PlanetaryEntityKind Kind, PlanetarySpatialRegion Region);

/// <summary>
/// Sparse durable planetary entity record for seeded multi-system campaigns (persisted only for bodies with placed entities).
/// All operational movement, mobility profile, and organizational hook properties carry safe defaults for backward-compatible restore.
/// </summary>
public sealed record ScopedPlanetaryEntityRecord(
    string Id,
    string SystemId,
    string BodyId,
    string DatumId,
    PlanetaryEntityKind Kind,
    string Label,
    PlanetaryDimensions Dimensions,
    GeodeticPosition Location,
    double HeadingRadians,
    double DepthMetres,
    long PlacedAtTicks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OwnerId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ParentOrganizationId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Quantity = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanetaryMobilityProfile? MobilityProfile = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double CurrentSpeedMps = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double OrderedSpeedMps = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? OrderedHeadingRadians = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? TargetDepthMetres = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? TargetAltitudeKm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] PlanetaryOperationalState OperationalState = PlanetaryOperationalState.Stationary,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StatusReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanetaryActiveRoute? ActiveRoute = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanetaryDirectOrder? DirectOrder = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanetaryVerticalTransition? VerticalTransition = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlanetaryNotificationPreferences? Notifications = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long LastUpdatedTicks = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LocationInventory? CargoHold = null)
{
    [JsonIgnore]
    public PlanetaryMobilityProfile EffectiveMobility => MobilityProfile ?? PlanetaryMobilityProfile.DefaultFor(Kind);

    [JsonIgnore]
    public int EffectiveQuantity => Quantity > 0 ? Quantity : PlanetaryEntityArchetypes.Get(Kind).DefaultQuantity;

    [JsonIgnore]
    public string EffectiveOwnerId => string.IsNullOrWhiteSpace(OwnerId) ? "civ-sol" : OwnerId;

    [JsonIgnore]
    public long EffectiveUpdatedTicks => LastUpdatedTicks > 0 ? LastUpdatedTicks : PlacedAtTicks;

    [JsonIgnore]
    public PlanetaryNotificationPreferences EffectiveNotifications => Notifications ?? PlanetaryNotificationPreferences.Default;
}

/// <summary>
/// Authoritative archetype catalog for planetary placement MVP and legacy fixtures.
/// Extend this catalog with new military, industrial, naval, or orbital-pad classes without changing placement plumbing.
/// </summary>
public static class PlanetaryEntityArchetypes
{
    public static readonly ImmutableArray<PlanetaryLiquid> AllOceanLiquids =
        [PlanetaryLiquid.Water, PlanetaryLiquid.Brine, PlanetaryLiquid.Methane, PlanetaryLiquid.Ethane];

    public static readonly ImmutableArray<PlanetaryLiquid> SubmarineWaterLiquids =
        [PlanetaryLiquid.Water, PlanetaryLiquid.Brine];

    public static readonly ImmutableArray<PlanetaryEntityArchetype> MvpArchetypes =
    [
        new(
            PlanetaryEntityKind.TankCompany,
            "tankCompany",
            "Tank Company",
            PlanetaryPlacementDomain.LandSurface,
            new(240, 180, 5),
            [],
            AllowDepthControl: false,
            DefaultDepthMetres: 0,
            MinDepthMetres: 0,
            MaxDepthMetres: 0,
            MinDraftMetres: 0,
            CanMove: true,
            DefaultSpeedMetresPerSecond: 14,
            "Armored ground unit occupying a surface tactical sector. Requires solid land.",
            DefaultQuantity: 14,
            DefaultAltitudeKm: 0,
            DefaultMobility: PlanetaryMobilityProfile.TankCompanyDefault),
        new(
            PlanetaryEntityKind.NavalShip,
            "navalShip",
            "Naval Ship",
            PlanetaryPlacementDomain.OceanSurface,
            new(180, 26, 32),
            AllOceanLiquids,
            AllowDepthControl: false,
            DefaultDepthMetres: 0,
            MinDepthMetres: 0,
            MaxDepthMetres: 0,
            MinDraftMetres: 8,
            CanMove: true,
            DefaultSpeedMetresPerSecond: 16,
            "Surface warship or marine vessel. Requires an ocean of eligible fluid (Water, Brine, Methane, or Ethane).",
            DefaultQuantity: 1,
            DefaultAltitudeKm: 0,
            DefaultMobility: PlanetaryMobilityProfile.NavalShipDefault),
        new(
            PlanetaryEntityKind.Submarine,
            "submarine",
            "Submarine",
            PlanetaryPlacementDomain.SubmergedLiquid,
            new(110, 12, 18),
            SubmarineWaterLiquids,
            AllowDepthControl: true,
            DefaultDepthMetres: 120,
            MinDepthMetres: 20,
            MaxDepthMetres: 6_000,
            MinDraftMetres: 20,
            CanMove: true,
            DefaultSpeedMetresPerSecond: 12,
            "Submersible naval vessel. Must be submerged in liquid Water or Brine above the seabed.",
            DefaultQuantity: 1,
            DefaultAltitudeKm: 0,
            DefaultMobility: PlanetaryMobilityProfile.SubmarineDefault),
        new(
            PlanetaryEntityKind.AtmosphericCraft,
            "atmosphericCraft",
            "Atmospheric Craft",
            PlanetaryPlacementDomain.Atmospheric,
            new(18, 14, 5),
            [],
            AllowDepthControl: false,
            DefaultDepthMetres: 0,
            MinDepthMetres: 0,
            MaxDepthMetres: 0,
            MinDraftMetres: 0,
            CanMove: true,
            DefaultSpeedMetresPerSecond: 195,
            "Generic atmospheric aircraft (Fixed-Wing, VTOL/Rotary, or Thin-Atmosphere profile). Requires sufficient atmospheric density and terrain clearance.",
            DefaultQuantity: 1,
            DefaultAltitudeKm: 3.0,
            DefaultMobility: PlanetaryMobilityProfile.FixedWingAircraftDefault),
        new(
            PlanetaryEntityKind.SurfaceFacility,
            "surfaceFacility",
            "Surface Facility",
            PlanetaryPlacementDomain.LandSurface,
            new(420, 320, 36),
            [],
            AllowDepthControl: false,
            DefaultDepthMetres: 0,
            MinDepthMetres: 0,
            MaxDepthMetres: 0,
            MinDraftMetres: 0,
            CanMove: false,
            DefaultSpeedMetresPerSecond: 0,
            "Fixed industrial, logistics, or command complex on solid land.",
            DefaultQuantity: 1,
            DefaultAltitudeKm: 0,
            DefaultMobility: PlanetaryMobilityProfile.StationaryLandDefault),
        new(
            PlanetaryEntityKind.SubterraneanFacility,
            "subterraneanFacility",
            "Subterranean Facility",
            PlanetaryPlacementDomain.SubterraneanLand,
            new(360, 280, 28),
            [],
            AllowDepthControl: true,
            DefaultDepthMetres: 80,
            MinDepthMetres: 10,
            MaxDepthMetres: 10_000,
            MinDraftMetres: 0,
            CanMove: false,
            DefaultSpeedMetresPerSecond: 0,
            "Hardened underground complex built beneath solid land at a player-specified overburden depth.",
            DefaultQuantity: 1,
            DefaultAltitudeKm: 0,
            DefaultMobility: PlanetaryMobilityProfile.StationarySubterraneanDefault),
        new(
            PlanetaryEntityKind.CargoRover,
            "cargoRover",
            "Cargo Rover",
            PlanetaryPlacementDomain.LandSurface,
            new(14, 6, 4.5),
            [],
            AllowDepthControl: false,
            DefaultDepthMetres: 0,
            MinDepthMetres: 0,
            MaxDepthMetres: 0,
            MinDraftMetres: 0,
            CanMove: true,
            DefaultSpeedMetresPerSecond: 11.0,
            "Heavy civilian surface hauler with a 15 t / 24 m³ multi-form cargo hold for terrestrial logistics.",
            DefaultQuantity: 1,
            DefaultAltitudeKm: 0,
            DefaultMobility: PlanetaryMobilityProfile.CargoRoverDefault),
        new(
            PlanetaryEntityKind.CargoShip,
            "cargoShip",
            "Cargo Ship / Tanker",
            PlanetaryPlacementDomain.OceanSurface,
            new(210, 32, 24),
            AllOceanLiquids,
            AllowDepthControl: false,
            DefaultDepthMetres: 0,
            MinDepthMetres: 0,
            MaxDepthMetres: 0,
            MinDraftMetres: 6,
            CanMove: true,
            DefaultSpeedMetresPerSecond: 11.5,
            "Civilian maritime bulk carrier and cryogenic tanker (500 t / 600 m³) operating across Water, Brine, Methane, or Ethane oceans. Requires Seaport Terminals.",
            DefaultQuantity: 1,
            DefaultAltitudeKm: 0,
            DefaultMobility: PlanetaryMobilityProfile.CargoShipDefault),
        new(
            PlanetaryEntityKind.CargoAircraft,
            "cargoAircraft",
            "Cargo Aircraft",
            PlanetaryPlacementDomain.Atmospheric,
            new(34, 38, 10),
            [],
            AllowDepthControl: false,
            DefaultDepthMetres: 0,
            MinDepthMetres: 0,
            MaxDepthMetres: 0,
            MinDraftMetres: 0,
            CanMove: true,
            DefaultSpeedMetresPerSecond: 170.0,
            "High-lift civilian atmospheric freighter (25 t / 55 m³) certified for Earth, Titan, and thin-atmosphere Martian flights. Requires Airfield Terminals.",
            DefaultQuantity: 1,
            DefaultAltitudeKm: 2.5,
            DefaultMobility: PlanetaryMobilityProfile.CargoAircraftDefault),
    ];

    public static readonly ImmutableArray<PlanetaryEntityArchetype> LegacyArchetypes =
    [
        new(
            PlanetaryEntityKind.Installation,
            "installation",
            "Installation",
            PlanetaryPlacementDomain.LandSurface,
            new(20, 20, 8),
            [],
            false, 0, 0, 0, 0, false, 0,
            "Legacy reference surface installation."),
        new(
            PlanetaryEntityKind.GroundVehicle,
            "groundVehicle",
            "Ground Vehicle",
            PlanetaryPlacementDomain.LandSurface,
            new(6, 3, 2.5),
            [],
            false, 0, 0, 0, 0, true, 10,
            "Legacy reference ground vehicle."),
        new(
            PlanetaryEntityKind.AtmosphericVehicle,
            "atmosphericVehicle",
            "Atmospheric Vehicle",
            PlanetaryPlacementDomain.Atmospheric,
            new(12, 10, 4),
            [],
            false, 0, 0, 0, 0, true, 100,
            "Legacy reference atmospheric vehicle."),
    ];

    public static readonly ImmutableArray<PlanetaryEntityArchetype> All =
        [.. MvpArchetypes, .. LegacyArchetypes];

    public static PlanetaryEntityArchetype Get(PlanetaryEntityKind kind)
    {
        foreach (var item in All)
            if (item.Kind == kind) return item;
        throw new ArgumentException($"Unknown planetary entity kind '{kind}'.", nameof(kind));
    }

    public static bool TryParseKey(string? key, out PlanetaryEntityKind kind)
    {
        if (!string.IsNullOrWhiteSpace(key))
        {
            foreach (var item in All)
            {
                if (string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.Kind.ToString(), key, StringComparison.OrdinalIgnoreCase))
                {
                    kind = item.Kind;
                    return true;
                }
            }
        }
        kind = default;
        return false;
    }

    public static string KeyOf(PlanetaryEntityKind kind) => Get(kind).Key;
}

/// <summary>
/// Authoritative 2D footprint & 3D volume geometry and spatial query seam for planetary entities.
/// Intended to be consumed directly by future sensors, combat, logistics, construction, and hazard systems.
/// </summary>
public static class PlanetarySpatialIndex
{
    public static PlanetarySpatialRegion BuildRegion(
        BodyReferenceShape shape,
        GeodeticPosition centerLocation,
        double headingRadians,
        PlanetaryDimensions dimensions,
        double bottomHeightKm,
        double topHeightKm)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(dimensions);
        var normalized = PlanetaryCoordinates.Normalize(centerLocation);
        var radiusKm = Math.Sqrt(shape.EquatorialRadiusKm * shape.PolarRadiusKm);
        var halfL = dimensions.LengthMetres * 0.5;
        var halfW = dimensions.WidthMetres * 0.5;
        var footprintRadiusM = double.Hypot(halfL, halfW);
        var halfH = (topHeightKm - bottomHeightKm) * 0.5;
        var centerHeightKm = (bottomHeightKm + topHeightKm) * 0.5;

        var dLatDeg = double.RadiansToDegrees((footprintRadiusM / 1000.0) / Math.Max(1.0, radiusKm));
        var cosLat = Math.Max(0.05, Math.Cos(normalized.LatitudeRadians));
        var dLonDeg = Math.Min(180.0, dLatDeg / cosLat);
        var latDeg = double.RadiansToDegrees(normalized.LatitudeRadians);
        var lonDeg = double.RadiansToDegrees(normalized.LongitudeRadians);
        var bodyFixed = PlanetaryCoordinates.ToBodyFixed(shape, normalized with { HeightKm = centerHeightKm });
        var boundingRadiusKm = double.Hypot(footprintRadiusM / 1000.0, Math.Abs(halfH));

        return new(
            latDeg,
            lonDeg,
            centerHeightKm,
            double.RadiansToDegrees(NormalizeAngle(headingRadians)),
            dimensions.LengthMetres,
            dimensions.WidthMetres,
            dimensions.HeightMetres,
            bottomHeightKm,
            topHeightKm,
            footprintRadiusM,
            Math.Max(-90.0, latDeg - dLatDeg),
            Math.Min(90.0, latDeg + dLatDeg),
            lonDeg - dLonDeg,
            lonDeg + dLonDeg,
            bodyFixed,
            boundingRadiusKm);
    }

    public static PlanetarySpatialRegion RegionForEntity(
        BodyReferenceShape shape,
        PlanetaryEntityKind kind,
        GeodeticPosition location,
        double headingRadians,
        PlanetaryDimensions dimensions,
        double depthMetres = 0)
    {
        var archetype = PlanetaryEntityArchetypes.Get(kind);
        var heightKm = dimensions.HeightMetres / 1000.0;
        double bottomKm, topKm;
        switch (archetype.Domain)
        {
            case PlanetaryPlacementDomain.OceanSurface:
                var draftKm = Math.Min(heightKm * 0.5, archetype.MinDraftMetres / 1000.0);
                bottomKm = location.HeightKm - draftKm;
                topKm = bottomKm + heightKm;
                break;
            case PlanetaryPlacementDomain.SubmergedLiquid:
                bottomKm = location.HeightKm - heightKm * 0.5;
                topKm = location.HeightKm + heightKm * 0.5;
                break;
            case PlanetaryPlacementDomain.SubterraneanLand:
                // location.HeightKm is the center of the subterranean complex (surface - depth - h/2)
                bottomKm = location.HeightKm - heightKm * 0.5;
                topKm = location.HeightKm + heightKm * 0.5;
                break;
            case PlanetaryPlacementDomain.Atmospheric:
                bottomKm = location.HeightKm - heightKm * 0.5;
                topKm = location.HeightKm + heightKm * 0.5;
                break;
            default:
                // Surface entities rest on location.HeightKm and extend upward by HeightMetres
                bottomKm = location.HeightKm;
                topKm = location.HeightKm + heightKm;
                break;
        }
        _ = depthMetres;
        return BuildRegion(shape, location, headingRadians, dimensions, bottomKm, topKm);
    }

    /// <summary>Exact 2D oriented bounding box (OBB) Separating Axis Theorem test in local tangent metres.</summary>
    public static bool Intersects2d(PlanetarySpatialRegion a, PlanetarySpatialRegion b, double bodyRadiusKm)
    {
        var (eastM, northM) = LocalOffsetMetres(a, b, bodyRadiusKm);
        var maxDist = a.FootprintRadiusMetres + b.FootprintRadiusMetres;
        if (eastM * eastM + northM * northM > maxDist * maxDist + 1e-6)
            return false;

        // Heading 0 = North (+Y), +90° = East (+X): forward = (sin h, cos h), right = (cos h, -sin h)
        var (sinA, cosA) = Math.SinCos(double.DegreesToRadians(a.HeadingDegrees));
        var (sinB, cosB) = Math.SinCos(double.DegreesToRadians(b.HeadingDegrees));
        var aFx = sinA; var aFy = cosA; var aRx = cosA; var aRy = -sinA;
        var bFx = sinB; var bFy = cosB; var bRx = cosB; var bRy = -sinB;

        var aHalfL = a.LengthMetres * 0.5;
        var aHalfW = a.WidthMetres * 0.5;
        var bHalfL = b.LengthMetres * 0.5;
        var bHalfW = b.WidthMetres * 0.5;

        return !SeparatingAxis(aFx, aFy) && !SeparatingAxis(aRx, aRy)
            && !SeparatingAxis(bFx, bFy) && !SeparatingAxis(bRx, bRy);

        bool SeparatingAxis(double ax, double ay)
        {
            var projDist = Math.Abs(eastM * ax + northM * ay);
            var projA = aHalfL * Math.Abs(aFx * ax + aFy * ay) + aHalfW * Math.Abs(aRx * ax + aRy * ay);
            var projB = bHalfL * Math.Abs(bFx * ax + bFy * ay) + bHalfW * Math.Abs(bRx * ax + bRy * ay);
            return projDist > projA + projB + 1e-6;
        }
    }

    /// <summary>True 3D region intersection combining 2D oriented footprint overlap and vertical altitude/depth band overlap.</summary>
    public static bool Intersects3d(PlanetarySpatialRegion a, PlanetarySpatialRegion b, double bodyRadiusKm) =>
        a.BottomHeightKm <= b.TopHeightKm + 1e-9
        && b.BottomHeightKm <= a.TopHeightKm + 1e-9
        && Intersects2d(a, b, bodyRadiusKm);

    /// <summary>True 3D Euclidean bounding-sphere intersection against a body-fixed point and radius in kilometres.</summary>
    public static bool IntersectsSphericalVolumeKm(PlanetarySpatialRegion region, Position3 centerBodyFixedKm, double radiusKm)
    {
        var dx = region.BodyFixedCenterKm.X - centerBodyFixedKm.X;
        var dy = region.BodyFixedCenterKm.Y - centerBodyFixedKm.Y;
        var dz = region.BodyFixedCenterKm.Z - centerBodyFixedKm.Z;
        var limit = Math.Max(0.0, radiusKm) + region.BoundingRadiusKm;
        return dx * dx + dy * dy + dz * dz <= limit * limit + 1e-6;
    }

    public static bool ContainsPoint(PlanetarySpatialRegion region, GeodeticPosition point, double bodyRadiusKm, bool checkVertical = false)
    {
        point = PlanetaryCoordinates.Normalize(point);
        if (checkVertical && (point.HeightKm < region.BottomHeightKm - 1e-9 || point.HeightKm > region.TopHeightKm + 1e-9))
            return false;

        var latDeg = double.RadiansToDegrees(point.LatitudeRadians);
        var lonDeg = double.RadiansToDegrees(point.LongitudeRadians);
        var (eastM, northM) = LocalOffsetMetres(region.CenterLatitudeDegrees, region.CenterLongitudeDegrees, latDeg, lonDeg, bodyRadiusKm);
        var (sinH, cosH) = Math.SinCos(double.DegreesToRadians(region.HeadingDegrees));
        var forward = eastM * sinH + northM * cosH;
        var right = eastM * cosH - northM * sinH;
        return Math.Abs(forward) <= region.LengthMetres * 0.5 + 1e-6
            && Math.Abs(right) <= region.WidthMetres * 0.5 + 1e-6;
    }

    public static (ImmutableArray<string> Overlaps2d, ImmutableArray<string> Overlaps3d) FindOverlaps(
        IEnumerable<PlanetarySpatialEntry> existing,
        double bodyRadiusKm,
        PlanetarySpatialRegion candidate,
        string? excludeEntityId = null)
    {
        var overlaps2d = ImmutableArray.CreateBuilder<string>();
        var overlaps3d = ImmutableArray.CreateBuilder<string>();
        foreach (var item in existing)
        {
            if (excludeEntityId is not null && string.Equals(item.EntityId, excludeEntityId, StringComparison.Ordinal))
                continue;
            if (!Intersects2d(candidate, item.Region, bodyRadiusKm))
                continue;
            overlaps2d.Add(item.EntityId);
            if (candidate.BottomHeightKm <= item.Region.TopHeightKm + 1e-9
                && item.Region.BottomHeightKm <= candidate.TopHeightKm + 1e-9)
            {
                overlaps3d.Add(item.EntityId);
            }
        }
        return (overlaps2d.ToImmutable(), overlaps3d.ToImmutable());
    }

    /// <summary>Detects all entities whose 2D footprint (and optional 3D vertical band) covers a given point.</summary>
    public static ImmutableArray<PlanetarySpatialEntry> QueryPoint(
        IEnumerable<PlanetarySpatialEntry> entities,
        double bodyRadiusKm,
        GeodeticPosition point,
        bool checkVertical = false)
    {
        var matches = ImmutableArray.CreateBuilder<PlanetarySpatialEntry>();
        foreach (var item in entities)
            if (ContainsPoint(item.Region, point, bodyRadiusKm, checkVertical))
                matches.Add(item);
        return matches.ToImmutable();
    }

    /// <summary>Detects all entities whose footprint intersects a circular search radius (and optional vertical slab).</summary>
    public static ImmutableArray<PlanetarySpatialEntry> QueryRadiusKm(
        IEnumerable<PlanetarySpatialEntry> entities,
        double bodyRadiusKm,
        GeodeticPosition center,
        double radiusKm,
        double? minHeightKm = null,
        double? maxHeightKm = null)
    {
        center = PlanetaryCoordinates.Normalize(center);
        var centerLatDeg = double.RadiansToDegrees(center.LatitudeRadians);
        var centerLonDeg = double.RadiansToDegrees(center.LongitudeRadians);
        var radiusM = Math.Max(0, radiusKm) * 1000.0;
        var matches = ImmutableArray.CreateBuilder<PlanetarySpatialEntry>();
        foreach (var item in entities)
        {
            if (minHeightKm is { } minH && item.Region.TopHeightKm < minH) continue;
            if (maxHeightKm is { } maxH && item.Region.BottomHeightKm > maxH) continue;
            var (eastM, northM) = LocalOffsetMetres(centerLatDeg, centerLonDeg, item.Region.CenterLatitudeDegrees,
                item.Region.CenterLongitudeDegrees, bodyRadiusKm);
            var limit = radiusM + item.Region.FootprintRadiusMetres;
            if (eastM * eastM + northM * northM <= limit * limit + 1e-6)
                matches.Add(item);
        }
        return matches.ToImmutable();
    }

    /// <summary>Detects all entities whose 2D oriented footprint intersects <paramref name="footprint"/>.</summary>
    public static ImmutableArray<PlanetarySpatialEntry> QueryFootprint(
        IEnumerable<PlanetarySpatialEntry> entities,
        double bodyRadiusKm,
        PlanetarySpatialRegion footprint,
        string? excludeEntityId = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(footprint);
        var matches = ImmutableArray.CreateBuilder<PlanetarySpatialEntry>();
        foreach (var item in entities)
        {
            if (excludeEntityId is not null && string.Equals(item.EntityId, excludeEntityId, StringComparison.Ordinal))
                continue;
            if (Intersects2d(footprint, item.Region, bodyRadiusKm))
                matches.Add(item);
        }
        return matches.ToImmutable();
    }

    /// <summary>Detects all entities whose 3D region (2D OBB + vertical band) intersects <paramref name="volume"/>.</summary>
    public static ImmutableArray<PlanetarySpatialEntry> QueryVolume(
        IEnumerable<PlanetarySpatialEntry> entities,
        double bodyRadiusKm,
        PlanetarySpatialRegion volume,
        string? excludeEntityId = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(volume);
        var matches = ImmutableArray.CreateBuilder<PlanetarySpatialEntry>();
        foreach (var item in entities)
        {
            if (excludeEntityId is not null && string.Equals(item.EntityId, excludeEntityId, StringComparison.Ordinal))
                continue;
            if (Intersects3d(volume, item.Region, bodyRadiusKm))
                matches.Add(item);
        }
        return matches.ToImmutable();
    }

    /// <summary>Detects all entities whose 3D body-fixed bounding sphere intersects a 3D Euclidean sphere.</summary>
    public static ImmutableArray<PlanetarySpatialEntry> QuerySphericalVolumeKm(
        IEnumerable<PlanetarySpatialEntry> entities,
        BodyReferenceShape shape,
        GeodeticPosition center,
        double radiusKm)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(shape);
        var centerEcef = PlanetaryCoordinates.ToBodyFixed(shape, PlanetaryCoordinates.Normalize(center));
        var clampedRadiusKm = Math.Max(0.0, radiusKm);
        var matches = ImmutableArray.CreateBuilder<PlanetarySpatialEntry>();
        foreach (var item in entities)
        {
            if (IntersectsSphericalVolumeKm(item.Region, centerEcef, clampedRadiusKm))
                matches.Add(item);
        }
        return matches.ToImmutable();
    }

    private static (double EastMetres, double NorthMetres) LocalOffsetMetres(
        PlanetarySpatialRegion origin, PlanetarySpatialRegion target, double bodyRadiusKm) =>
        LocalOffsetMetres(origin.CenterLatitudeDegrees, origin.CenterLongitudeDegrees,
            target.CenterLatitudeDegrees, target.CenterLongitudeDegrees, bodyRadiusKm);

    private static (double EastMetres, double NorthMetres) LocalOffsetMetres(
        double originLatDeg, double originLonDeg, double targetLatDeg, double targetLonDeg, double bodyRadiusKm)
    {
        var dLatRad = double.DegreesToRadians(targetLatDeg - originLatDeg);
        var dLonDeg = targetLonDeg - originLonDeg;
        if (dLonDeg > 180.0) dLonDeg -= 360.0;
        if (dLonDeg < -180.0) dLonDeg += 360.0;
        var dLonRad = double.DegreesToRadians(dLonDeg);
        var meanLatRad = double.DegreesToRadians((originLatDeg + targetLatDeg) * 0.5);
        var metresPerRad = Math.Max(1.0, bodyRadiusKm) * 1000.0;
        return (dLonRad * Math.Cos(meanLatRad) * metresPerRad, dLatRad * metresPerRad);
    }

    private static double NormalizeAngle(double radians)
    {
        if (!double.IsFinite(radians)) return 0;
        var normalized = radians % Math.Tau;
        if (normalized < 0) normalized += Math.Tau;
        return normalized == Math.Tau ? 0 : normalized;
    }
}

/// <summary>Authoritative placement domain validator tying archetypes, surface/hydrography/biome models, and 2D/3D spatial overlap detection together.</summary>
public static class PlanetaryPlacementValidator
{
    public static PlanetaryPlacementEvaluation Evaluate(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryEntityKind kind,
        GeodeticPosition location,
        double headingRadians,
        double? requestedDepthMetres,
        IEnumerable<PlanetarySpatialEntry>? existingEntities = null,
        string? excludeEntityId = null,
        PlanetaryMobilityProfile? profileOverride = null,
        double? requestedAltitudeKm = null) =>
        EvaluateCore(world, kind, location, headingRadians, requestedDepthMetres, existingEntities, spatialIndex: null, excludeEntityId, profileOverride, requestedAltitudeKm);

    public static PlanetaryPlacementEvaluation Evaluate(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryEntityKind kind,
        GeodeticPosition location,
        double headingRadians,
        double? requestedDepthMetres,
        PlanetarySpatialTree? spatialIndex,
        string? excludeEntityId = null,
        PlanetaryMobilityProfile? profileOverride = null,
        double? requestedAltitudeKm = null) =>
        EvaluateCore(world, kind, location, headingRadians, requestedDepthMetres, existingEntities: null, spatialIndex, excludeEntityId, profileOverride, requestedAltitudeKm);

    private static PlanetaryPlacementEvaluation EvaluateCore(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryEntityKind kind,
        GeodeticPosition location,
        double headingRadians,
        double? requestedDepthMetres,
        IEnumerable<PlanetarySpatialEntry>? existingEntities,
        PlanetarySpatialTree? spatialIndex,
        string? excludeEntityId,
        PlanetaryMobilityProfile? profileOverride,
        double? requestedAltitudeKm)
    {
        ArgumentNullException.ThrowIfNull(world);
        var archetype = PlanetaryEntityArchetypes.Get(kind);
        var profile = profileOverride ?? archetype.Mobility;
        var normalized = PlanetaryCoordinates.Normalize(location);
        if (!double.IsFinite(headingRadians))
            return Invalid("Heading must be finite.");

        if (world.Shape is not { } shape || !shape.SupportsGeodeticCoordinates())
            return Invalid("This world has no mapped geodetic reference datum.");

        var description = world.Describe();
        var isPressureLevelAtmo = shape.Kind == ReferenceSurfaceKind.AtmosphericPressureLevel
            && archetype.Domain == PlanetaryPlacementDomain.Atmospheric;
        if (!isPressureLevelAtmo && (shape.Kind != ReferenceSurfaceKind.SolidSurface || !description.HasTerrain))
            return Invalid(description.Status ?? "This world has no mapped solid surface or terrain for surface placement.");

        var env = PlanetaryEnvironment.At(world, normalized with { HeightKm = 0 });
        var surface = env.Surface;
        var water = env.Water;
        var biome = env.Biome;
        var surfaceElevM = surface.NamedElevationKm is { } ne ? ne * 1000.0 : surface.EllipsoidHeightKm is { } eh ? eh * 1000.0 : (double?)null;
        var liquidSurfM = water.LiquidSurfaceHeightKm is { } ls ? ls * 1000.0 : (double?)null;
        var liquidDepthM = water.LiquidDepthKm is { } ld ? ld * 1000.0 : (double?)null;

        var isSolidLand = water.Coverage is PlanetaryWaterCoverage.Dry or PlanetaryWaterCoverage.GroundedIce;
        var minDepth = archetype.Kind == PlanetaryEntityKind.Submarine ? profile.MinDepthMetres : archetype.MinDepthMetres;
        var maxDepth = archetype.Kind == PlanetaryEntityKind.Submarine ? Math.Max(archetype.MaxDepthMetres, profile.MaxDepthMetres) : archetype.MaxDepthMetres;
        var depthMetres = archetype.AllowDepthControl
            ? (requestedDepthMetres ?? archetype.DefaultDepthMetres)
            : 0.0;

        if (archetype.AllowDepthControl)
        {
            if (!double.IsFinite(depthMetres) || depthMetres < minDepth || depthMetres > maxDepth)
            {
                return InvalidWithContext(
                    $"{archetype.Label} depth must be between {minDepth:0} m and {maxDepth:0} m.");
            }
        }

        GeodeticPosition resolvedLocation;
        string okReason;

        switch (archetype.Domain)
        {
            case PlanetaryPlacementDomain.LandSurface:
                if (!isSolidLand || surface.EllipsoidHeightKm is not { } groundKm)
                {
                    var found = water.Liquid is { } liq ? $"{water.Coverage} ({liq})" : water.Coverage.ToString();
                    return InvalidWithContext($"{archetype.Label} requires solid land (selected point is {found}).");
                }
                if (archetype.CanMove)
                {
                    var groundEval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, archetype.DefaultDimensions, normalized, 0, null);
                    if (!groundEval.IsTraversable)
                        return InvalidWithContext(groundEval.Reason);
                    okReason = groundEval.Reason;
                }
                else
                {
                    okReason = biome is not null
                        ? $"Valid land site · {biome.Name} ({(surfaceElevM ?? 0):0} m)."
                        : $"Valid land site ({(surfaceElevM ?? 0):0} m).";
                }
                resolvedLocation = normalized with { HeightKm = groundKm };
                break;

            case PlanetaryPlacementDomain.SubterraneanLand:
                if (!isSolidLand || surface.EllipsoidHeightKm is not { } subGroundKm)
                {
                    var found = water.Liquid is { } liq ? $"{water.Coverage} ({liq})" : water.Coverage.ToString();
                    return InvalidWithContext($"{archetype.Label} must be constructed on solid land (selected point is {found}).");
                }
                var subCenterHeightKm = subGroundKm - (depthMetres / 1000.0) - (archetype.DefaultDimensions.HeightMetres / 2000.0);
                resolvedLocation = normalized with { HeightKm = subCenterHeightKm };
                okReason = biome is not null
                    ? $"Valid subterranean site · {depthMetres:0} m below {biome.Name} surface."
                    : $"Valid subterranean site · {depthMetres:0} m below local ground.";
                break;

            case PlanetaryPlacementDomain.OceanSurface:
                {
                    var eligible = profile.EligibleLiquids.IsDefaultOrEmpty ? archetype.EligibleLiquids : profile.EligibleLiquids;
                    if (water.Coverage is not (PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid))
                    {
                        return InvalidWithContext(
                            $"{archetype.Label} requires an open ocean or navigable basin of eligible fluid (selected point is {water.Coverage}).");
                    }
                    if (water.Liquid is not { } oceanLiquid || !eligible.Contains(oceanLiquid))
                    {
                        var allowed = string.Join(", ", eligible);
                        return InvalidWithContext(
                            $"{archetype.Label} cannot operate in {water.Liquid?.ToString() ?? "unknown fluid"} (eligible: {allowed}).");
                    }
                    var fluidProps = PlanetaryEnvironmentalMobility.GetFluidProperties(oceanLiquid);
                    var effectiveDraftM = profile.MinDraftMetres * Math.Clamp(1000.0 / fluidProps.DensityKgPerM3, 0.85, 2.4);
                    if (liquidDepthM is { } oDepthM && oDepthM < effectiveDraftM)
                    {
                        return InvalidWithContext(
                            $"Liquid depth ({oDepthM:0} m) is shallower than {archetype.Label}'s {effectiveDraftM:0.1} m draft in {oceanLiquid}.");
                    }
                    var seaHeightKm = water.LiquidSurfaceHeightKm ?? 0.0;
                    resolvedLocation = normalized with { HeightKm = seaHeightKm };
                    okReason = liquidDepthM is { } dM
                        ? $"Valid {oceanLiquid} surface site · seabed depth {dM:0} m ({fluidProps.SpeedDragFactor * 100:0}% drag speed)."
                        : $"Valid {oceanLiquid} surface site.";
                    break;
                }

            case PlanetaryPlacementDomain.SubmergedLiquid:
                {
                    var eligible = profile.EligibleLiquids.IsDefaultOrEmpty ? archetype.EligibleLiquids : profile.EligibleLiquids;
                    if (water.Coverage is not (PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid))
                    {
                        return InvalidWithContext(
                            $"{archetype.Label} must be submerged in liquid water (selected point is {water.Coverage}).");
                    }
                    if (water.Liquid is not { } subLiquid || !eligible.Contains(subLiquid))
                    {
                        var allowed = string.Join(", ", eligible);
                        return InvalidWithContext(
                            $"{archetype.Label} requires submerged {allowed} (found {water.Liquid?.ToString() ?? "unknown fluid"}).");
                    }
                    var subEval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, archetype.DefaultDimensions, normalized, depthMetres, null);
                    if (!subEval.IsTraversable)
                        return InvalidWithContext(subEval.Reason);
                    var subSurfaceKm = water.LiquidSurfaceHeightKm ?? 0.0;
                    resolvedLocation = normalized with { HeightKm = subSurfaceKm - depthMetres / 1000.0 };
                    okReason = subEval.Reason;
                    break;
                }

            case PlanetaryPlacementDomain.Atmospheric:
                {
                    var surfaceTopKm = surface.EllipsoidHeightKm is { } gKm
                        ? (water.LiquidSurfaceHeightKm is { } lKm ? Math.Max(gKm, lKm) : gKm)
                        : 0.0;
                    var desiredAltKm = requestedAltitudeKm
                        ?? (location.HeightKm > 0 ? location.HeightKm : surfaceTopKm + Math.Max(archetype.DefaultAltitudeKm, (profile.MinAglMetres + 300.0) / 1000.0));
                    if (!double.IsFinite(desiredAltKm))
                        return InvalidWithContext("Requested altitude must be finite.");
                    var atmoEval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, archetype.DefaultDimensions, normalized, 0, desiredAltKm);
                    if (!atmoEval.IsTraversable)
                        return InvalidWithContext(atmoEval.Reason);
                    resolvedLocation = normalized with { HeightKm = desiredAltKm };
                    okReason = atmoEval.Reason;
                    break;
                }

            default:
                return InvalidWithContext("Unsupported placement domain.");
        }

        var region = PlanetarySpatialIndex.RegionForEntity(shape, kind, resolvedLocation, headingRadians, archetype.DefaultDimensions, depthMetres);
        var bodyRadiusKm = Math.Sqrt(shape.EquatorialRadiusKm * shape.PolarRadiusKm);
        var (overlaps2d, overlaps3d) = spatialIndex is not null
            ? spatialIndex.FindOverlaps(region, excludeEntityId)
            : existingEntities is null
                ? (ImmutableArray<string>.Empty, ImmutableArray<string>.Empty)
                : PlanetarySpatialIndex.FindOverlaps(existingEntities, bodyRadiusKm, region, excludeEntityId);

        if (!overlaps3d.IsEmpty)
            okReason += $" Overlaps {overlaps3d.Length} entity 3D volume(s).";
        else if (!overlaps2d.IsEmpty)
            okReason += $" Shares 2D surface plot with {overlaps2d.Length} entity(s) at a different vertical level.";

        return new(
            IsValid: true,
            Reason: okReason,
            Kind: kind,
            Domain: archetype.Domain,
            ResolvedLocation: resolvedLocation,
            DepthMetres: depthMetres,
            SurfaceElevationMetres: surfaceElevM,
            LiquidSurfaceMetres: liquidSurfM,
            LiquidDepthMetres: liquidDepthM,
            WaterCoverage: water.Coverage,
            Liquid: water.Liquid,
            BiomeId: biome?.BiomeId,
            BiomeName: biome?.Name,
            SpatialRegion: region,
            Overlapping2dEntityIds: overlaps2d,
            Overlapping3dEntityIds: overlaps3d);

        PlanetaryPlacementEvaluation Invalid(string reason) => new(
            false, reason, kind, archetype.Domain, normalized, 0, null, null, null,
            PlanetaryWaterCoverage.Unknown, null, null, null, null, [], []);

        PlanetaryPlacementEvaluation InvalidWithContext(string reason) => new(
            false, reason, kind, archetype.Domain, normalized, depthMetres, surfaceElevM, liquidSurfM, liquidDepthM,
            water.Coverage, water.Liquid, biome?.BiomeId, biome?.Name, null, [], []);
    }
}
