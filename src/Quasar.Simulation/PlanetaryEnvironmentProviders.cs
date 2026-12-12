using System.Collections.Immutable;

namespace Quasar.Simulation;

public enum PlanetaryEnvironmentRecipeKind { Authored, LegacyShowcase, Generated, Unavailable }

/// <summary>Custom surface provider seam for generated or bespoke planetary models.</summary>
public interface IPlanetarySurfaceProvider
{
    GeographyDescription Describe(CelestialBody body, GeographyWorldDefinition? definition, string version);
    GeographySurface SampleSurface(CelestialBody body, ulong seed, GeodeticPosition location, double? displaySpacingKm = null);
    double SlopeSpacingKm(CelestialBody body, GeographyWorldDefinition? definition);
    double? VerticalUncertaintyMetres(GeographyEvidence evidence) => null;
    double[][][]? MappedRiverLines(double west, double south, double east, double north) => null;
    (double[][][]? Lines, int[]? Orders, double[]? WidthsKm) MappedRiverFeatures(double west, double south, double east, double north) =>
        (MappedRiverLines(west, south, east, north), null, null);
    string? MappedRiverNear(GeodeticPosition location) => null;
}

public interface IPlanetaryHydrologyProvider
{
    PlanetaryWaterSample Sample(GeodeticPosition location, GeographySurface surface);
}

public interface IPlanetaryGeologyProvider
{
    PlanetaryGeologicUnit? SurfaceUnit(string bodyId, ulong seed, GeodeticPosition location,
        GeographySurface surface, PlanetaryWaterSample water);
    PlanetaryGeologyProfile Profile(string bodyId, ulong seed, GeodeticPosition location,
        GeographySurface surface, PlanetaryWaterSample water, double maximumDepthKm = 5, double? equatorialRadiusKm = null);
    string? TileResource(string bodyId, ulong seed, GeodeticPosition location,
        GeographySurface surface, PlanetaryWaterSample water, double? equatorialRadiusKm = null);
}

public interface IPlanetaryAtmosphereProvider
{
    PlanetaryAtmosphereSample Sample(GeodeticPosition location, GeographySurface surface,
        BodyEnvironment? reference, IPlanetaryHydrologyProvider hydrology);
}

/// <summary>Pinned environment recipe binding surface, hydrology, geology, and atmosphere providers for a body.</summary>
public sealed record PlanetaryEnvironmentRecipe(
    string Id,
    int Version,
    PlanetaryEnvironmentRecipeKind Kind,
    string? ExpectedSurveyPackId,
    IPlanetaryHydrologyProvider Hydrology,
    IPlanetaryGeologyProvider Geology,
    IPlanetaryAtmosphereProvider Atmosphere,
    IPlanetarySurfaceProvider? CustomSurface = null);

/// <summary>Injectable registry resolving environment recipes and legacy fixtures without Sol-ID dispatch at query boundaries.</summary>
public interface IPlanetaryEnvironmentProviderRegistry
{
    ImmutableArray<GeographyWorldDefinition> DefaultDefinitions(IReadOnlyDictionary<string, CelestialBody> bodies);
    PlanetaryEnvironmentRecipe ResolveRecipe(CelestialBody body, GeographyWorldDefinition? definition);
    string? ExpectedSurveyPackId(string bodyId);
    string? InspectionDatum(string bodyId, BodyReferenceShape shape);
    CelestialBody? TryGetVirtualBody(string bodyId);
}

/// <summary>Default registry preserving Sol authored models, the legacy showcase world, and fallback generated/unavailable recipes.</summary>
public sealed class AuthoredPlanetaryEnvironmentRegistry : IPlanetaryEnvironmentProviderRegistry
{
    public const int CurrentRecipeVersion = 1;
    private const string GeneratedSource = "Quasar fictional geography";

    private static readonly BodyReferenceShape ShowcaseShape = new(3000, 3000, ReferenceSurfaceKind.SolidSurface,
        DatumId: "quasar-showcase-sphere-v1");
    private static readonly PhysicalProvenance ShowcaseProvenance = new(GeneratedSource, "geography-v1", PhysicalEvidence.Model);

    internal static readonly CelestialBody ShowcaseBody = new(PlanetaryGeography.ShowcaseId, "Geography test world",
        CelestialBodyKind.Planet, 0,
        Physical: new(PhysicalValue<BodyCompositionClass>.Known(BodyCompositionClass.Terrestrial, ShowcaseProvenance),
            PhysicalValue<BodyReferenceShape>.Known(ShowcaseShape, ShowcaseProvenance)));

    private static readonly string[] SolIds =
    [
        "planet-mercury", "planet-venus", "planet-earth", "planet-mars",
        "planet-jupiter", "planet-saturn", "planet-uranus", "planet-neptune", "moon-moon"
    ];

    public static AuthoredPlanetaryEnvironmentRegistry Default { get; } = new();

    private static readonly PlanetaryEnvironmentRecipe LegacyShowcaseRecipe = new(
        "legacy/showcase-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.LegacyShowcase, null,
        PlanetaryHydrology.GenericSurface, PlanetaryGeology.Showcase, PlanetaryAtmosphere.Unavailable);

    private static readonly PlanetaryEnvironmentRecipe LegacyGeneratedRecipe = new(
        "generated/legacy-synthetic-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.Generated, null,
        PlanetaryHydrology.GenericSurface, PlanetaryGeology.GenericSynthetic, PlanetaryAtmosphere.Unavailable);

    private static readonly PlanetaryEnvironmentRecipe PressureLevelUnavailableRecipe = new(
        "none/pressure-level-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.Unavailable, null,
        PlanetaryHydrology.PressureLevel, PlanetaryGeology.Unavailable, PlanetaryAtmosphere.Unavailable);

    private static readonly PlanetaryEnvironmentRecipe GenericUnavailableRecipe = new(
        "none/reference-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.Unavailable, null,
        PlanetaryHydrology.GenericSurface, PlanetaryGeology.GenericSynthetic, PlanetaryAtmosphere.Unavailable);

    private static readonly IReadOnlyDictionary<string, PlanetaryEnvironmentRecipe> SolRecipes =
        new Dictionary<string, PlanetaryEnvironmentRecipe>(StringComparer.Ordinal)
        {
            ["planet-mercury"] = new("authored/sol-mercury-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.Authored,
                "mercury-messenger-v1", PlanetaryHydrology.SolMercury, PlanetaryGeology.SolMercury, PlanetaryAtmosphere.SolMercury),
            ["planet-venus"] = new("authored/sol-venus-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.Authored,
                "venus-magellan-v1", PlanetaryHydrology.SolVenus, PlanetaryGeology.SolVenus, PlanetaryAtmosphere.SolVenus),
            ["planet-earth"] = new("authored/sol-earth-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.Authored,
                "earth-etopo60-v1", PlanetaryHydrology.SolEarth, PlanetaryGeology.SolEarth, PlanetaryAtmosphere.SolEarth),
            ["planet-mars"] = new("authored/sol-mars-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.Authored,
                "mars-mola16-v1", PlanetaryHydrology.SolMars, PlanetaryGeology.SolMars, PlanetaryAtmosphere.SolMars),
            ["moon-moon"] = new("authored/sol-luna-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.Authored,
                "luna-lola16-v1", PlanetaryHydrology.SolLuna, PlanetaryGeology.SolLuna, PlanetaryAtmosphere.SolLuna),
            ["planet-jupiter"] = new("authored/sol-jupiter-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.Authored,
                null, PlanetaryHydrology.PressureLevel, PlanetaryGeology.Unavailable, PlanetaryAtmosphere.SolJupiter),
            ["planet-saturn"] = new("authored/sol-saturn-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.Authored,
                null, PlanetaryHydrology.PressureLevel, PlanetaryGeology.Unavailable, PlanetaryAtmosphere.SolSaturn),
            ["planet-uranus"] = new("authored/sol-uranus-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.Authored,
                null, PlanetaryHydrology.PressureLevel, PlanetaryGeology.Unavailable, PlanetaryAtmosphere.SolUranus),
            ["planet-neptune"] = new("authored/sol-neptune-v1", CurrentRecipeVersion, PlanetaryEnvironmentRecipeKind.Authored,
                null, PlanetaryHydrology.PressureLevel, PlanetaryGeology.Unavailable, PlanetaryAtmosphere.SolNeptune),
        };

    /// <summary>Pinned authored Sol recipes keyed by legacy Sol body ID.</summary>
    public static IReadOnlyDictionary<string, PlanetaryEnvironmentRecipe> AuthoredSolRecipes => SolRecipes;

    public ImmutableArray<GeographyWorldDefinition> DefaultDefinitions(IReadOnlyDictionary<string, CelestialBody> bodies)
    {
        var result = ImmutableArray.CreateBuilder<GeographyWorldDefinition>();
        foreach (var id in SolIds)
            if (bodies.TryGetValue(id, out var body) && body.Physical?.Shape?.Observation?.Value is { } shape
                && shape.SupportsGeodeticCoordinates())
                result.Add(new(id, PlanetaryGeography.StableSeed(id), PlanetaryGeography.CurrentVersion,
                    SolRecipes[id].ExpectedSurveyPackId));
        result.Add(new(PlanetaryGeography.ShowcaseId, PlanetaryGeography.StableSeed(PlanetaryGeography.ShowcaseId),
            PlanetaryGeography.CurrentVersion));
        return result.ToImmutable();
    }

    public PlanetaryEnvironmentRecipe ResolveRecipe(CelestialBody body, GeographyWorldDefinition? definition)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (SolRecipes.TryGetValue(body.Id, out var authored))
            return authored;
        if (body.Id == PlanetaryGeography.ShowcaseId)
            return LegacyShowcaseRecipe;
        var shapeKind = body.Physical?.Shape?.Observation?.Value?.Kind;
        if (definition is { SurveyPackId: null } && shapeKind == ReferenceSurfaceKind.SolidSurface)
            return LegacyGeneratedRecipe;
        if (shapeKind == ReferenceSurfaceKind.AtmosphericPressureLevel)
            return PressureLevelUnavailableRecipe;
        return GenericUnavailableRecipe;
    }

    public PlanetaryEnvironmentRecipe ResolveLegacy(string bodyId)
    {
        if (SolRecipes.TryGetValue(bodyId, out var authored))
            return authored;
        if (bodyId == PlanetaryGeography.ShowcaseId)
            return LegacyShowcaseRecipe;
        return GenericUnavailableRecipe;
    }

    public string? ExpectedSurveyPackId(string bodyId) =>
        SolRecipes.TryGetValue(bodyId, out var recipe) ? recipe.ExpectedSurveyPackId : null;

    public string? InspectionDatum(string bodyId, BodyReferenceShape shape) =>
        shape.SupportsGeodeticCoordinates() && (SolRecipes.ContainsKey(bodyId) || bodyId == PlanetaryGeography.ShowcaseId)
            ? shape.DatumId ?? bodyId + "-reference-v1"
            : shape.DatumId;

    public CelestialBody? TryGetVirtualBody(string bodyId) =>
        bodyId == PlanetaryGeography.ShowcaseId ? ShowcaseBody : null;
}
