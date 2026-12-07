using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

[JsonConverter(typeof(JsonStringEnumConverter<PlanetaryMaterialPhase>))]
public enum PlanetaryMaterialPhase { Solid, Liquid, Gas }

public sealed record PlanetaryMaterial(string Id, string Name, PlanetaryMaterialPhase Phase, double DensityKgPerCubicMetre);

public sealed record PlanetaryGeologicUnit(string Id, string Name, string MaterialId, GeographyEvidence Evidence,
    string? Source, string Qualification);

public sealed record PlanetaryStratum(string MaterialId, double TopDepthKm, double BottomDepthKm,
    double BulkDensityKgPerCubicMetre, GeographyEvidence Evidence);

public sealed record PlanetaryOccurrence(string Id, string Name, string MaterialId, double? TopDepthKm, double? BottomDepthKm,
    double? GradeMassFraction, double? InPlaceMassKg, double? CentreLatitudeDegrees, double? CentreLongitudeDegrees,
    double? RadiusKm, GeographyEvidence Evidence, string Source, string Qualification);

public sealed record PlanetaryGeologyProfile(PlanetaryGeologicUnit? SurfaceUnit, double MaximumDepthKm, string DepthReference,
    ImmutableArray<PlanetaryStratum> Strata, ImmutableArray<PlanetaryOccurrence> Occurrences);

/// <summary>A planning-scale, versioned profile of solids and occurrences below local solid ground, ice or bed.</summary>
public static class PlanetaryGeology
{
    public const double MaximumSupportedDepthKm = 20;
    private const string MarsGeology = "https://pubs.usgs.gov/publication/sim3292";
    private const string MercuryGeology = "https://doi.org/10.1002/2016GL068120";
    private const string VenusGeology = "https://doi.org/10.1016/j.pss.2011.07.006";
    private const string EarthGeology = "https://doi.org/10.1029/2012GC004370";
    private const string QuasarModel = "Quasar procedural geography";
    private const string IronOre = "iron-oxide-ore";
    private const string Basalt = "basalt";
    private const string Sediment = "sediment";
    private const string Silicate = "silicate-rock";
    private const string Regolith = "regolith";
    private const string WaterIce = "water-ice";
    private const string Water = "water";
    private const string Sulfide = "sulfide-ore";
    private const string TitaniumIlmenite = "titanium-ilmenite";
    private const string RareEarths = "rare-earth-elements";
    private const string Hydrocarbons = "hydrocarbons";

    private static readonly PlanetaryMaterial RegolithMaterial = new(Regolith, "Rock debris and regolith", PlanetaryMaterialPhase.Solid, 1_650);
    private static readonly PlanetaryMaterial BasaltMaterial = new(Basalt, "Basaltic rock", PlanetaryMaterialPhase.Solid, 2_900);
    private static readonly PlanetaryMaterial SedimentMaterial = new(Sediment, "Sedimentary rock and sediment", PlanetaryMaterialPhase.Solid, 2_400);
    private static readonly PlanetaryMaterial SilicateMaterial = new(Silicate, "Undifferentiated silicate rock", PlanetaryMaterialPhase.Solid, 2_750);
    private static readonly PlanetaryMaterial IceMaterial = new(WaterIce, "Water ice", PlanetaryMaterialPhase.Solid, 917);
    private static readonly PlanetaryMaterial WaterMaterial = new(Water, "Liquid water", PlanetaryMaterialPhase.Liquid, 1_000);
    private static readonly PlanetaryMaterial IronMaterial = new(IronOre, "Iron-bearing oxide minerals", PlanetaryMaterialPhase.Solid, 5_100);
    private static readonly PlanetaryMaterial SulfideMaterial = new(Sulfide, "Metal-bearing sulfide minerals", PlanetaryMaterialPhase.Solid, 4_500);
    private static readonly PlanetaryMaterial TitaniumMaterial = new(TitaniumIlmenite, "Titanium-bearing ilmenite", PlanetaryMaterialPhase.Solid, 4_720);
    private static readonly PlanetaryMaterial RareEarthMaterial = new(RareEarths, "Rare-earth & refractory minerals", PlanetaryMaterialPhase.Solid, 4_900);
    private static readonly PlanetaryMaterial HydrocarbonMaterial = new(Hydrocarbons, "Hydrocarbon & organic deposits", PlanetaryMaterialPhase.Liquid, 850);

    public static ImmutableArray<PlanetaryMaterial> Materials { get; } =
        [RegolithMaterial, BasaltMaterial, SedimentMaterial, SilicateMaterial, IceMaterial, WaterMaterial, IronMaterial, SulfideMaterial, TitaniumMaterial, RareEarthMaterial, HydrocarbonMaterial];

    internal static IPlanetaryGeologyProvider Unavailable { get; } = new GeologyModelProvider(
        (_, _, _, _, _, _) => null, (_, _, _, _, _, _) => null, 0, IronOre, isSyntheticModel: false);

    internal static IPlanetaryGeologyProvider SolEarth { get; } = new GeologyModelProvider(
        EarthUnit, EarthVolatiles, 6_371, IronOre, isSyntheticModel: false);

    internal static IPlanetaryGeologyProvider SolMars { get; } = new GeologyModelProvider(
        MarsUnit, MarsVolatiles, 3_390, IronOre, isSyntheticModel: false);

    internal static IPlanetaryGeologyProvider SolMercury { get; } = new GeologyModelProvider(
        MercuryUnit, MercuryVolatiles, 2_440, Sulfide, isSyntheticModel: false);

    internal static IPlanetaryGeologyProvider SolVenus { get; } = new GeologyModelProvider(
        VenusUnit, (_, _, _, _, _, _) => null, 6_052, IronOre, isSyntheticModel: false);

    internal static IPlanetaryGeologyProvider Showcase { get; } = new GeologyModelProvider(
        SyntheticUnit, SyntheticVolatiles, 3_000, IronOre, isSyntheticModel: true);

    internal static IPlanetaryGeologyProvider GenericSynthetic { get; } = new GeologyModelProvider(
        SyntheticUnit, SyntheticVolatiles, 0, IronOre, isSyntheticModel: true);

    public static PlanetaryGeologicUnit? SurfaceUnit(string bodyId, ulong seed, GeodeticPosition location,
        GeographySurface surface, PlanetaryWaterSample water) =>
        AuthoredPlanetaryEnvironmentRegistry.Default.ResolveLegacy(bodyId).Geology
            .SurfaceUnit(bodyId, seed, location, surface, water);

    public static PlanetaryGeologyProfile Profile(string bodyId, ulong seed, GeodeticPosition location,
        GeographySurface surface, PlanetaryWaterSample water, double maximumDepthKm = 5, double? equatorialRadiusKm = null) =>
        AuthoredPlanetaryEnvironmentRegistry.Default.ResolveLegacy(bodyId).Geology
            .Profile(bodyId, seed, location, surface, water, maximumDepthKm, equatorialRadiusKm);

    public static string? TileResource(string bodyId, ulong seed, GeodeticPosition location, GeographySurface surface,
        PlanetaryWaterSample water, double? equatorialRadiusKm = null) =>
        AuthoredPlanetaryEnvironmentRegistry.Default.ResolveLegacy(bodyId).Geology
            .TileResource(bodyId, seed, location, surface, water, equatorialRadiusKm);

    private static PlanetaryGeologicUnit? EarthUnit(ulong seed, double latitude, double longitude,
        double? namedElevationKm, PlanetaryWaterCoverage water, bool generatedWorld) => water switch
        {
            PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.FloatingIce =>
                Unit("earth-ocean-basin", "Ocean basin and sediment cover", Sediment, EarthGeology),
            PlanetaryWaterCoverage.GroundedIce =>
                Unit("earth-glaciated", "Glaciated terrain", WaterIce, EarthGeology),
            _ when AngularDistanceKm(latitude, longitude, 39, -80, 6_371) < 350 =>
                Unit("earth-appalachian-sedimentary", "Appalachian sedimentary region", Sediment, EarthGeology),
            PlanetaryWaterCoverage.Dry =>
                Unit("earth-continental", "Undifferentiated continental crust", Silicate, EarthGeology),
            _ => null,
        };

    private static PlanetaryGeologicUnit MarsUnit(ulong seed, double latitude, double longitude,
        double? namedElevationKm, PlanetaryWaterCoverage water, bool generatedWorld)
    {
        if (water == PlanetaryWaterCoverage.GroundedIce)
            return Unit("mars-polar", "Polar layered terrain", WaterIce, MarsGeology);
        if (AngularDistanceKm(latitude, longitude, 4, -110, 3_390) < 1_950
            || AngularDistanceKm(latitude, longitude, 24, 146, 3_390) < 920
            || AngularDistanceKm(latitude, longitude, 9, 69, 3_390) < 530)
            return Unit("mars-volcanic-plateau", "Volcanic province", Basalt, MarsGeology);
        if (latitude > 0 && namedElevationKm < -1.5)
            return Unit("mars-northern-lowlands", "Northern lowland deposits", Sediment, MarsGeology);
        return Unit("mars-cratered-crust", "Cratered silicate crust", Silicate, MarsGeology);
    }

    private static PlanetaryGeologicUnit MercuryUnit(ulong seed, double latitude, double longitude,
        double? namedElevationKm, PlanetaryWaterCoverage water, bool generatedWorld) =>
        latitude > 50 && namedElevationKm < 0 || AngularDistanceKm(latitude, longitude, 31, 163, 2_440) < 650
            ? Unit("mercury-volcanic-plains", "Volcanic smooth plains", Basalt, MercuryGeology)
            : Unit("mercury-cratered-crust", "Cratered and intercrater terrain", Silicate, MercuryGeology);

    private static PlanetaryGeologicUnit VenusUnit(ulong seed, double latitude, double longitude,
        double? namedElevationKm, PlanetaryWaterCoverage water, bool generatedWorld) =>
        namedElevationKm > 0.6 && (AngularDistanceKm(latitude, longitude, 64, 2, 6_052) < 1_650
            || AngularDistanceKm(latitude, longitude, -10, 105, 6_052) < 2_100)
            ? Unit("venus-deformed-highlands", "Deformed tessera highlands", Silicate, VenusGeology)
            : Unit("venus-volcanic-plains", "Predominantly volcanic plains", Basalt, VenusGeology);

    private static PlanetaryGeologicUnit? SyntheticUnit(ulong seed, double latitude, double longitude,
        double? namedElevationKm, PlanetaryWaterCoverage water, bool generatedWorld) =>
        generatedWorld ? FictionalUnit(seed, latitude, longitude, namedElevationKm, water) : null;

    private static PlanetaryGeologicUnit FictionalUnit(ulong seed, double latitude, double longitude,
        double? namedElevationKm, PlanetaryWaterCoverage water)
    {
        if (water == PlanetaryWaterCoverage.GroundedIce)
            return new("generated-ice", "Glaciated terrain", WaterIce, GeographyEvidence.Synthetic, QuasarModel, "Generated glaciation.");
        var rotation = Fraction(seed, 0, 0, 11) * 360;
        var direction = PlanetaryCoordinates.LocalTangentFrame(new(latitude * Math.PI / 180,
            (longitude + rotation) * Math.PI / 180, 0)).Up;
        var province = direction.X * direction.Y * 3 - direction.Z + 0.4 * Math.Cos(3 * direction.Z);
        if (water is PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid or PlanetaryWaterCoverage.River
            || namedElevationKm < 0.2 || province < -0.2)
            return new("generated-basin", "Sedimentary basin", Sediment, GeographyEvidence.Synthetic, QuasarModel,
                "Generated lowland and waterside sediments, with deeper sedimentary host rock where applicable.");
        return province > 0.2
            ? new("generated-volcanic", "Volcanic upland", Basalt, GeographyEvidence.Synthetic, QuasarModel, "Generated basaltic province.")
            : new("generated-crust", "Silicate highland", Silicate, GeographyEvidence.Synthetic, QuasarModel, "Generated crystalline crust.");
    }

    private static PlanetaryGeologicUnit Unit(string id, string name, string material, string source) =>
        new(id, name, material, GeographyEvidence.Modelled, source,
            "Broad game interpretation informed by surface geology. Local contacts and vertical properties are unresolved by the source.");

    private static PlanetaryOccurrence? MercuryVolatiles(double latitude, double longitude, GeographySurface surface,
        PlanetaryGeologicUnit unit, bool generatedWorld, ulong seed) =>
        latitude >= 80
            ? new("mercury-polar-ice-potential", "Northern cold-trap ice potential",
                WaterIce, null, null, null, null, null, null, null, GeographyEvidence.Modelled,
                "https://science.nasa.gov/photojournal/water-ice-on-mercury/",
                "MESSENGER found ice inside specific permanently shadowed craters. Local ice and depth need a cold-trap survey.")
            : null;

    private static PlanetaryOccurrence? MarsVolatiles(double latitude, double longitude, GeographySurface surface,
        PlanetaryGeologicUnit unit, bool generatedWorld, ulong seed) =>
        Math.Abs(latitude) >= 45
            ? new("mars-shallow-ice-potential", "Shallow ice potential",
                WaterIce, null, null, null, null, null, null, null, GeographyEvidence.Modelled,
                "https://swim.psi.edu/", "Latitude is a broad ice potential proxy. Local presence, depth and mass need source coverage.")
            : null;

    private static PlanetaryOccurrence? EarthVolatiles(double latitude, double longitude, GeographySurface surface,
        PlanetaryGeologicUnit unit, bool generatedWorld, ulong seed) =>
        unit.Id == "earth-appalachian-sedimentary"
            ? new("earth-appalachian-groundwater-potential",
                "Sedimentary bedrock groundwater potential", Water, null, null, null, null, null, null, null,
                GeographyEvidence.Modelled, "https://www.usgs.gov/mission-areas/water-resources/science/principal-aquifers-united-states",
                "Groundwater may occur in fractures and permeable strata. No local hydraulic head or volume is assigned.")
            : null;

    private static PlanetaryOccurrence? SyntheticVolatiles(double latitude, double longitude, GeographySurface surface,
        PlanetaryGeologicUnit unit, bool generatedWorld, ulong seed) =>
        generatedWorld && unit.MaterialId == Sediment && surface.NamedElevationKm is > 0 and < 0.4
            ? new(FormattableString.Invariant($"generated-aquifer-{Math.Floor(latitude / 4):0}-{Math.Floor(longitude / 4):0}"),
                "Groundwater-bearing sediments",
                Water, 0.04, 0.12, null, null, null, null, null, GeographyEvidence.Synthetic, QuasarModel,
                "Static inferred saturation and depth for this generated unit. A bounded reservoir volume is unresolved.")
            : null;

    private static void AddStratum(ImmutableArray<PlanetaryStratum>.Builder strata, PlanetaryMaterial material,
        double top, double bottom, double maximumDepthKm, GeographyEvidence evidence)
    {
        if (top < Math.Min(bottom, maximumDepthKm))
            strata.Add(new(material.Id, top, Math.Min(bottom, maximumDepthKm), material.DensityKgPerCubicMetre, evidence));
    }

    private static PlanetaryMaterial MaterialForUnit(string material) => material switch
    {
        Basalt => BasaltMaterial,
        Sediment => SedimentMaterial,
        _ => SilicateMaterial,
    };

    private static (double Latitude, double Longitude) AnglesInDegrees(GeodeticPosition location) =>
        (location.LatitudeRadians * 180 / Math.PI, location.LongitudeRadians * 180 / Math.PI);

    private static double AngularDistanceKm(double latitude, double longitude, double centreLatitude, double centreLongitude,
        double radiusOfBodyKm)
    {
        const double toRadians = Math.PI / 180;
        var sinHalfLatitude = Math.Sin((latitude - centreLatitude) * toRadians / 2);
        var sinHalfLongitude = Math.Sin((longitude - centreLongitude) * toRadians / 2);
        var a = sinHalfLatitude * sinHalfLatitude + Math.Cos(latitude * toRadians) * Math.Cos(centreLatitude * toRadians)
            * sinHalfLongitude * sinHalfLongitude;
        return radiusOfBodyKm * 2 * Math.Asin(Math.Sqrt(Math.Clamp(a, 0, 1)));
    }

    private static double Fraction(ulong seed, int row, int column, ulong stream)
    {
        // Domain-separated fixed-width integer mixing. Use 53 high bits for exact conversion to double.
        var value = unchecked(seed ^ (ulong)(long)row * 0x9E3779B97F4A7C15UL
            ^ (ulong)(long)column * 0xBF58476D1CE4E5B9UL ^ stream * 0x94D049BB133111EBUL);
        value = unchecked((value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94D049BB133111EBUL);
        value ^= value >> 31;
        return (value >> 11) * (1d / (1UL << 53));
    }

    private delegate PlanetaryGeologicUnit? UnitSelector(ulong seed, double latitude, double longitude,
        double? namedElevationKm, PlanetaryWaterCoverage water, bool generatedWorld);

    private delegate PlanetaryOccurrence? VolatileSelector(double latitude, double longitude, GeographySurface surface,
        PlanetaryGeologicUnit unit, bool generatedWorld, ulong seed);

    private sealed class GeologyModelProvider(UnitSelector selectUnit, VolatileSelector selectVolatiles,
        double fallbackRadiusKm, string depositMaterial, bool isSyntheticModel) : IPlanetaryGeologyProvider
    {
        public PlanetaryGeologicUnit? SurfaceUnit(string bodyId, ulong seed, GeodeticPosition location,
            GeographySurface surface, PlanetaryWaterSample water)
        {
            location = PlanetaryCoordinates.Normalize(location);
            var (latitude, longitude) = AnglesInDegrees(location);
            var generatedWorld = isSyntheticModel && surface.Evidence == GeographyEvidence.Synthetic;
            return selectUnit(seed, latitude, longitude, surface.NamedElevationKm, water.Coverage, generatedWorld);
        }

        public PlanetaryGeologyProfile Profile(string bodyId, ulong seed, GeodeticPosition location,
            GeographySurface surface, PlanetaryWaterSample water, double maximumDepthKm = 5, double? equatorialRadiusKm = null)
        {
            if (!double.IsFinite(maximumDepthKm) || maximumDepthKm is < 0 or > MaximumSupportedDepthKm)
                throw new ArgumentOutOfRangeException(nameof(maximumDepthKm), $"Depth must be within 0–{MaximumSupportedDepthKm} km.");
            location = PlanetaryCoordinates.Normalize(location);
            var (latitude, longitude) = AnglesInDegrees(location);
            var generatedWorld = isSyntheticModel && surface.Evidence == GeographyEvidence.Synthetic;
            var unit = selectUnit(seed, latitude, longitude, surface.NamedElevationKm, water.Coverage, generatedWorld);
            var depthReference = water.Coverage switch
            {
                PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid or PlanetaryWaterCoverage.River
                    or PlanetaryWaterCoverage.FloatingIce => "Solid bed",
                PlanetaryWaterCoverage.GroundedIce => "Ice surface",
                _ => "Local ground",
            };
            if (unit is null || maximumDepthKm == 0)
                return new(unit, maximumDepthKm, depthReference, [], []);

            var host = generatedWorld ? GeographyEvidence.Synthetic : GeographyEvidence.Modelled;
            var strata = ImmutableArray.CreateBuilder<PlanetaryStratum>();
            if (water.Coverage == PlanetaryWaterCoverage.GroundedIce)
            {
                if (water.IceThicknessKm is { } thickness)
                {
                    AddStratum(strata, IceMaterial, 0, thickness, maximumDepthKm, water.Evidence);
                    AddStratum(strata, SilicateMaterial, thickness, maximumDepthKm, maximumDepthKm, host);
                }
            }
            else
            {
                var topMaterial = water.Coverage is PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid
                    or PlanetaryWaterCoverage.River or PlanetaryWaterCoverage.FloatingIce ? SedimentMaterial : RegolithMaterial;
                var upperCrust = MaterialForUnit(unit.MaterialId);
                var coverDepth = topMaterial == SedimentMaterial ? 0.12 : 0.035;
                AddStratum(strata, topMaterial, 0, coverDepth, maximumDepthKm, host);
                AddStratum(strata, upperCrust, coverDepth, 4, maximumDepthKm, host);
                AddStratum(strata, SilicateMaterial, 4, maximumDepthKm, maximumDepthKm, host);
            }

            var resources = ImmutableArray.CreateBuilder<PlanetaryOccurrence>();
            var volatileOccurrence = selectVolatiles(latitude, longitude, surface, unit, generatedWorld, seed);
            if (volatileOccurrence is not null && (volatileOccurrence.TopDepthKm ?? 0) < maximumDepthKm)
                resources.Add(volatileOccurrence);
            var generated = GeneratedDeposit(bodyId, seed, latitude, longitude, generatedWorld, equatorialRadiusKm);
            if (generated is not null && generated.TopDepthKm < maximumDepthKm)
                resources.Add(generated);
            return new(unit, maximumDepthKm, depthReference, strata.ToImmutable(), resources.ToImmutable());
        }

        public string? TileResource(string bodyId, ulong seed, GeodeticPosition location,
            GeographySurface surface, PlanetaryWaterSample water, double? equatorialRadiusKm = null)
        {
            location = PlanetaryCoordinates.Normalize(location);
            var (latitude, longitude) = AnglesInDegrees(location);
            var generatedWorld = isSyntheticModel && surface.Evidence == GeographyEvidence.Synthetic;
            var unit = selectUnit(seed, latitude, longitude, surface.NamedElevationKm, water.Coverage, generatedWorld);
            if (unit is null) return null;
            return GeneratedDeposit(bodyId, seed, latitude, longitude, generatedWorld, equatorialRadiusKm)?.MaterialId
                ?? selectVolatiles(latitude, longitude, surface, unit, generatedWorld, seed)?.MaterialId;
        }

        private PlanetaryOccurrence? GeneratedDeposit(string bodyId, ulong seed, double latitude, double longitude,
            bool generatedWorld, double? equatorialRadiusKm)
        {
            if (Math.Abs(latitude) >= 65) return null;

            var radiusOfBodyKm = equatorialRadiusKm ?? fallbackRadiusKm;
            if (!(radiusOfBodyKm > 0) || !double.IsFinite(radiusOfBodyKm)) return null;
            var row = (int)Math.Floor(latitude);
            var column = (int)Math.Floor(longitude);
            if (Fraction(seed, row, column, 1) < 0.84) return null;
            var centreLatitude = row + 0.25 + 0.5 * Fraction(seed, row, column, 2);
            var centreLongitude = column + 0.25 + 0.5 * Fraction(seed, row, column, 3);
            // The centre belongs to a coarse host chosen independently of point relief or viewport refinement.
            var centreUnit = selectUnit(seed, centreLatitude, centreLongitude, null, PlanetaryWaterCoverage.Unknown, generatedWorld);
            if (centreUnit?.MaterialId is not (Basalt or Sediment)) return null;

            // These bounds keep an occurrence inside its own one-degree cell, so neighboring candidates cannot overlap it.
            var radiusKm = Math.PI / 180 * radiusOfBodyKm * Math.Cos(centreLatitude * Math.PI / 180)
                * (0.07 + 0.13 * Fraction(seed, row, column, 4));
            var distanceKm = AngularDistanceKm(latitude, longitude, centreLatitude, centreLongitude, radiusOfBodyKm);
            if (distanceKm >= radiusKm) return null;

            var centreDepthKm = 0.22 + 0.3 * Fraction(seed, row, column, 5);
            var halfThicknessKm = 0.02 + 0.04 * Fraction(seed, row, column, 6);
            var verticalHalfSpanKm = halfThicknessKm * Math.Sqrt(1 - Math.Pow(distanceKm / radiusKm, 2));
            var grade = 0.025 + 0.075 * Fraction(seed, row, column, 7);
            var volumeCubicMetres = 4d / 3 * Math.PI * radiusKm * radiusKm * halfThicknessKm * 1e9;
            var massKg = volumeCubicMetres * MaterialForUnit(centreUnit.MaterialId).DensityKgPerCubicMetre * grade;
            return new(FormattableString.Invariant($"{bodyId}-occurrence-{seed:x16}-{row}-{column}"),
                depositMaterial == Sulfide ? "Sulfide lens" : "Iron oxide lens",
                depositMaterial, centreDepthKm - verticalHalfSpanKm, centreDepthKm + verticalHalfSpanKm, grade, massKg,
                centreLatitude, centreLongitude, radiusKm, GeographyEvidence.Synthetic, QuasarModel,
                "Generated in-place material in a permissive host. Mass is for the whole lens; depth refers to this point.");
        }
    }
}
