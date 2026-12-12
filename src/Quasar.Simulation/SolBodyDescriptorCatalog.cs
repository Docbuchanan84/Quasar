using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Explicit surface parity classification for every modeled body in authored Sol.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SolSurfaceParityTier>))]
public enum SolSurfaceParityTier
{
    /// <summary>Inner solid planet supporting installed scientific survey packs with deterministic backbone v2 fallback.</summary>
    SurveyPackWithBackboneFallback,

    /// <summary>Solid moon, dwarf planet, or major asteroid using real physical data supplemented by deterministic backbone v2 terrain.</summary>
    BackboneSolidSurface,

    /// <summary>Gas or ice giant using a 1-bar atmospheric pressure reference for orbital and atmospheric operations (no solid surface).</summary>
    PressureLevelAtmosphere,

    /// <summary>Extreme irregular, micro-gravity, or unmapped small body suited for orbital or micro-gravity anchor operations.</summary>
    SmallBodyAnchor,

    /// <summary>Stellar photosphere or orbital station — not a planetary surface.</summary>
    NonSurface,
}

/// <summary>
/// Curated real-world astronomical descriptors and parity contracts for authored Sol bodies.
/// Preserves exact NASA/JPL orbital elements, GM, radii, and survey-pack provenance while bringing
/// Luna and all applicable Sol planets, moons, dwarf planets, and major asteroids onto the same
/// PlanetaryGenerationDescriptor and PlanetaryBackbone v2 contracts used by procedurally generated worlds.
/// </summary>
public static class SolBodyDescriptorCatalog
{
    private const string JplPhysParUrl = "https://ssd.jpl.nasa.gov/planets/phys_par.html";
    private const string JplSatPhysUrl = "https://ssd.jpl.nasa.gov/sats/phys_par/";
    private const string NasaScienceUrl = "https://science.nasa.gov/solar-system/";

    private sealed record SolDescriptorSpec(
        SolSurfaceParityTier Tier,
        PlanetFormationFamily Family,
        PlanetaryEnvironmentClass EnvironmentClass,
        BodyCompositionClass CompositionClass,
        string DatumId,
        double HeliocentricSemiMajorAxisAu,
        double BondAlbedo,
        double? SurfaceTemperatureK,
        double VolatileFraction,
        double CoreMassFraction,
        double? SurfacePressurePa,
        double RotationPeriodHours,
        double ObliquityDegrees,
        bool TidallyLocked,
        AtmosphereKind AtmosphereKind,
        SurfaceCondition SurfaceCondition,
        ImmutableArray<CompositionFraction> AtmosphereConstituents = default,
        string? ProvenanceNotes = null);

    private static readonly IReadOnlyDictionary<string, SolDescriptorSpec> Specs =
        new Dictionary<string, SolDescriptorSpec>(StringComparer.Ordinal)
        {
            // --- Tier 1A: 4 Inner Solid Planets (Survey pack when installed; deterministic backbone v2 fallback otherwise) ---
            ["planet-mercury"] = new(
                SolSurfaceParityTier.SurveyPackWithBackboneFallback,
                PlanetFormationFamily.Terrestrial, PlanetaryEnvironmentClass.AirlessRocky, BodyCompositionClass.Terrestrial,
                "mercury-iau2015", 0.3871, 0.088, 440.0, 0.0005, 0.42, null, 1407.6, 0.034, false,
                AtmosphereKind.Exosphere, SurfaceCondition.Rock,
                ProvenanceNotes: "Mercury physical baseline (NASA/JPL fact sheet); 3:2 spin-orbit resonance."),

            ["planet-venus"] = new(
                SolSurfaceParityTier.SurveyPackWithBackboneFallback,
                PlanetFormationFamily.Terrestrial, PlanetaryEnvironmentClass.DryTerrestrial, BodyCompositionClass.Terrestrial,
                "venus-iau2015", 0.7233, 0.76, 737.0, 0.0002, 0.32, 9_200_000.0, 5832.5, 177.36, false,
                AtmosphereKind.Atmosphere, SurfaceCondition.Rock,
                [new("CO2", 0.965), new("N2", 0.035)],
                "Venus physical baseline (NASA/JPL fact sheet); dense supercritical CO2 lower atmosphere."),

            ["planet-earth"] = new(
                SolSurfaceParityTier.SurveyPackWithBackboneFallback,
                PlanetFormationFamily.Terrestrial, PlanetaryEnvironmentClass.WetTerrestrial, BodyCompositionClass.Terrestrial,
                "earth-wgs84", 1.0000, 0.306, 288.15, 0.16, 0.325, 101_325.0, 23.9345, 23.439, false,
                AtmosphereKind.Atmosphere, SurfaceCondition.Mixed,
                [new("N2", 0.7808), new("O2", 0.2095), new("Ar", 0.00934)],
                "Earth physical baseline (WGS 84 / NASA fact sheet)."),

            ["planet-mars"] = new(
                SolSurfaceParityTier.SurveyPackWithBackboneFallback,
                PlanetFormationFamily.Terrestrial, PlanetaryEnvironmentClass.DryTerrestrial, BodyCompositionClass.Terrestrial,
                "mars-iau2015", 1.5237, 0.250, 214.0, 0.004, 0.24, 636.0, 24.6229, 25.19, false,
                AtmosphereKind.Atmosphere, SurfaceCondition.Rock,
                [new("CO2", 0.951), new("N2", 0.0259), new("Ar", 0.0194), new("O2", 0.0016), new("CO", 0.0006)],
                "Mars physical baseline (IAU 2015 / NASA fact sheet)."),

            // --- Tier 1B & 1C: 22 Solid Moons, Dwarf Planets & Major Asteroids ---
            ["moon-moon"] = new(
                SolSurfaceParityTier.SurveyPackWithBackboneFallback,
                PlanetFormationFamily.Terrestrial, PlanetaryEnvironmentClass.AirlessRocky, BodyCompositionClass.Rocky,
                "sol-luna-iau2015", 1.0000, 0.11, 250.0, 0.002, 0.04, null, 655.72, 6.68, true,
                AtmosphereKind.Exosphere, SurfaceCondition.Rock,
                ProvenanceNotes: "Luna (Earth's Moon) physical baseline; airless silicate crust with polar cold-trap volatile potential."),

            ["moon-io"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.Terrestrial, PlanetaryEnvironmentClass.DryTerrestrial, BodyCompositionClass.Rocky,
                "sol-io-iaumean-v1", 5.204, 0.52, 130.0, 0.001, 0.20, null, 42.459, 0.05, true,
                AtmosphereKind.Exosphere, SurfaceCondition.Rock,
                ProvenanceNotes: "Io physical baseline; tidally heated volcanic silicate world mapped on IAU mean equatorial datum."),

            ["moon-europa"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.MixedRockAndIce,
                "sol-europa-iaumean-v1", 5.204, 0.62, 102.0, 0.08, 0.14, null, 85.228, 0.1, true,
                AtmosphereKind.Exosphere, SurfaceCondition.Ice,
                ProvenanceNotes: "Europa physical baseline; water-ice shell over subsurface ocean, mapped on IAU mean equatorial datum."),

            ["moon-ganymede"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.MixedRockAndIce,
                "sol-ganymede-iau2015", 5.204, 0.43, 110.0, 0.42, 0.18, null, 171.709, 0.2, true,
                AtmosphereKind.Exosphere, SurfaceCondition.RockAndIce,
                ProvenanceNotes: "Ganymede physical baseline; differentiated rock-ice moon."),

            ["moon-callisto"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.MixedRockAndIce,
                "sol-callisto-iau2015", 5.204, 0.22, 134.0, 0.45, 0.10, null, 400.536, 0.2, true,
                AtmosphereKind.Exosphere, SurfaceCondition.RockAndIce,
                ProvenanceNotes: "Callisto physical baseline; heavily cratered rock-ice crust."),

            ["moon-titan"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.MixedRockAndIce,
                "sol-titan-iaumean-v1", 9.582, 0.22, 93.7, 0.45, 0.12, 147_000.0, 382.68, 0.3, true,
                AtmosphereKind.Atmosphere, SurfaceCondition.RockAndIce,
                [new("N2", 0.942), new("CH4", 0.056), new("H2", 0.002)],
                "Titan physical baseline; dense N2/CH4 atmosphere and cryogenic hydrocarbon seas over water-ice bedrock, mapped on IAU mean equatorial datum."),

            ["moon-enceladus"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.Icy,
                "sol-enceladus-iaumean-v1", 9.582, 0.81, 75.0, 0.55, 0.08, null, 32.885, 0.02, true,
                AtmosphereKind.Exosphere, SurfaceCondition.Ice,
                ProvenanceNotes: "Enceladus physical baseline; high-albedo cryo-volcanic ice shell mapped on IAU mean equatorial datum."),

            ["moon-rhea"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.Icy,
                "sol-rhea-iaumean-v1", 9.582, 0.65, 76.0, 0.65, 0.06, null, 108.42, 0.35, true,
                AtmosphereKind.Exosphere, SurfaceCondition.Ice,
                ProvenanceNotes: "Rhea physical baseline; icy Saturnian moon mapped on IAU mean equatorial datum."),

            ["moon-iapetus"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.Icy,
                "sol-iapetus-iau2015", 9.582, 0.30, 110.0, 0.72, 0.05, null, 1903.7, 15.47, true,
                AtmosphereKind.NoAtmosphere, SurfaceCondition.RockAndIce,
                ProvenanceNotes: "Iapetus physical baseline; low-density icy moon with equatorial ridge."),

            ["moon-miranda"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.Icy,
                "sol-miranda-iaumean-v1", 19.201, 0.20, 60.0, 0.60, 0.06, null, 33.924, 4.2, true,
                AtmosphereKind.NoAtmosphere, SurfaceCondition.RockAndIce,
                ProvenanceNotes: "Miranda physical baseline; fractured Uranian ice moon mapped on IAU mean equatorial datum."),

            ["moon-ariel"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.MixedRockAndIce,
                "sol-ariel-iaumean-v1", 19.201, 0.23, 60.0, 0.50, 0.08, null, 60.489, 0.26, true,
                AtmosphereKind.NoAtmosphere, SurfaceCondition.RockAndIce,
                ProvenanceNotes: "Ariel physical baseline; canyon-incised Uranian ice-rock moon mapped on IAU mean equatorial datum."),

            ["moon-umbriel"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.MixedRockAndIce,
                "sol-umbriel-iau2015", 19.201, 0.10, 61.0, 0.52, 0.08, null, 99.46, 0.13, true,
                AtmosphereKind.NoAtmosphere, SurfaceCondition.RockAndIce,
                ProvenanceNotes: "Umbriel physical baseline; dark cratered Uranian ice-rock moon."),

            ["moon-titania"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.MixedRockAndIce,
                "sol-titania-iau2015", 19.201, 0.17, 70.0, 0.48, 0.10, null, 208.94, 0.34, true,
                AtmosphereKind.Exosphere, SurfaceCondition.RockAndIce,
                ProvenanceNotes: "Titania physical baseline; largest Uranian moon."),

            ["moon-oberon"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.MixedRockAndIce,
                "sol-oberon-iau2015", 19.201, 0.14, 70.0, 0.50, 0.09, null, 323.12, 0.06, true,
                AtmosphereKind.NoAtmosphere, SurfaceCondition.RockAndIce,
                ProvenanceNotes: "Oberon physical baseline; outer Uranian ice-rock moon."),

            ["moon-triton"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.MixedRockAndIce,
                "sol-triton-iau2015", 30.047, 0.72, 38.0, 0.35, 0.14, 1.4, 141.044, 156.8, true,
                AtmosphereKind.Atmosphere, SurfaceCondition.Ice,
                [new("N2", 0.999), new("CH4", 0.001)],
                "Triton physical baseline; retrograde captured Kuiper-belt moon with tenuous nitrogen atmosphere."),

            ["moon-charon"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.MixedRockAndIce,
                "sol-charon-iau2015", 39.48, 0.25, 53.0, 0.42, 0.10, null, 153.29, 0.0, true,
                AtmosphereKind.NoAtmosphere, SurfaceCondition.RockAndIce,
                ProvenanceNotes: "Charon physical baseline; mutually tidally locked Plutonian companion."),

            ["dwarfplanet-ceres"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.AirlessRocky, BodyCompositionClass.MixedRockAndIce,
                "sol-ceres-iau2015", 2.767, 0.034, 168.0, 0.25, 0.12, null, 9.074, 4.0, false,
                AtmosphereKind.Exosphere, SurfaceCondition.RockAndIce,
                ProvenanceNotes: "Ceres physical baseline; volatile-rich main-belt dwarf planet."),

            ["dwarfplanet-pluto"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.MixedRockAndIce,
                "sol-pluto-iau2015", 39.48, 0.52, 44.0, 0.35, 0.12, 1.3, 153.29, 122.53, true,
                AtmosphereKind.Atmosphere, SurfaceCondition.Ice,
                [new("N2", 0.99), new("CH4", 0.005), new("CO", 0.0005)],
                "Pluto physical baseline (NASA New Horizons); volatile nitrogen/methane/water-ice surface and tenuous N2 atmosphere."),

            ["dwarfplanet-eris"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.IceWorld, PlanetaryEnvironmentClass.FrozenWorld, BodyCompositionClass.MixedRockAndIce,
                "sol-eris-reference-v1", 67.86, 0.96, 30.0, 0.30, 0.14, null, 25.9, 45.0, false,
                AtmosphereKind.NoAtmosphere, SurfaceCondition.Ice,
                ProvenanceNotes: "Eris physical baseline; high-albedo scattered-disk dwarf planet."),

            ["asteroid-vesta"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.Terrestrial, PlanetaryEnvironmentClass.AirlessRocky, BodyCompositionClass.SmallBody,
                "sol-vesta-iaumean-v1", 2.362, 0.34, 175.0, 0.005, 0.24, null, 5.342, 29.0, false,
                AtmosphereKind.NoAtmosphere, SurfaceCondition.Rock,
                ProvenanceNotes: "Vesta physical baseline; differentiated protoplanet with metallic core mapped on IAU mean equatorial datum."),

            ["asteroid-pallas"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.Terrestrial, PlanetaryEnvironmentClass.AirlessRocky, BodyCompositionClass.SmallBody,
                "sol-pallas-iaumean-v1", 2.773, 0.10, 165.0, 0.08, 0.16, null, 7.813, 84.0, false,
                AtmosphereKind.NoAtmosphere, SurfaceCondition.Rock,
                ProvenanceNotes: "Pallas physical baseline; large silicate/hydrated main-belt body mapped on IAU mean equatorial datum."),

            ["asteroid-hygiea"] = new(
                SolSurfaceParityTier.BackboneSolidSurface,
                PlanetFormationFamily.Terrestrial, PlanetaryEnvironmentClass.AirlessRocky, BodyCompositionClass.SmallBody,
                "sol-hygiea-reference-v1", 3.142, 0.06, 160.0, 0.14, 0.12, null, 13.825, 60.0, false,
                AtmosphereKind.NoAtmosphere, SurfaceCondition.Rock,
                ProvenanceNotes: "Hygiea physical baseline; carbonaceous nearly-spherical main-belt body."),

            // --- Tier 2: 4 Gas & Ice Giants (1-bar pressure level; orbital & atmospheric operations only) ---
            ["planet-jupiter"] = new(
                SolSurfaceParityTier.PressureLevelAtmosphere,
                PlanetFormationFamily.GasGiant, PlanetaryEnvironmentClass.GasGiantAtmosphere, BodyCompositionClass.GasGiant,
                "jupiter-1bar-v1", 5.204, 0.503, null, 0.10, 0.07, 100_000.0, 9.925, 3.13, false,
                AtmosphereKind.Atmosphere, SurfaceCondition.Gas,
                [new("H2", 0.898), new("He", 0.102)],
                "Jupiter 1-bar atmospheric reference (NASA/Voyager)."),

            ["planet-saturn"] = new(
                SolSurfaceParityTier.PressureLevelAtmosphere,
                PlanetFormationFamily.GasGiant, PlanetaryEnvironmentClass.GasGiantAtmosphere, BodyCompositionClass.GasGiant,
                "saturn-1bar-v1", 9.582, 0.342, null, 0.12, 0.09, 100_000.0, 10.656, 26.73, false,
                AtmosphereKind.Atmosphere, SurfaceCondition.Gas,
                [new("H2", 0.963), new("He", 0.0325), new("CH4", 0.0045)],
                "Saturn 1-bar atmospheric reference (NASA/Voyager)."),

            ["planet-uranus"] = new(
                SolSurfaceParityTier.PressureLevelAtmosphere,
                PlanetFormationFamily.IceGiant, PlanetaryEnvironmentClass.IceGiantAtmosphere, BodyCompositionClass.IceGiant,
                "uranus-1bar-v1", 19.201, 0.300, null, 0.55, 0.18, 100_000.0, 17.24, 97.77, false,
                AtmosphereKind.Atmosphere, SurfaceCondition.Gas,
                [new("H2", 0.825), new("He", 0.152), new("CH4", 0.023)],
                "Uranus 1-bar atmospheric reference (NASA/Voyager)."),

            ["planet-neptune"] = new(
                SolSurfaceParityTier.PressureLevelAtmosphere,
                PlanetFormationFamily.IceGiant, PlanetaryEnvironmentClass.IceGiantAtmosphere, BodyCompositionClass.IceGiant,
                "neptune-1bar-v1", 30.047, 0.290, null, 0.55, 0.18, 100_000.0, 16.11, 28.32, false,
                AtmosphereKind.Atmosphere, SurfaceCondition.Gas,
                [new("H2", 0.80), new("He", 0.19), new("CH4", 0.01)],
                "Neptune 1-bar atmospheric reference (NASA/Voyager)."),
        };

    private static readonly HashSet<string> SmallBodyAnchors = new(StringComparer.Ordinal)
    {
        "moon-phobos",
        "moon-deimos",
        "asteroid-eros",
        "asteroid-bennu",
        "dwarfplanet-haumea",
        "dwarfplanet-makemake",
        "comet-halley",
    };

    /// <summary>Returns the explicit Sol surface parity tier for a Sol local body ID.</summary>
    public static SolSurfaceParityTier ClassifyTier(string localBodyId)
    {
        if (string.IsNullOrWhiteSpace(localBodyId))
            return SolSurfaceParityTier.NonSurface;
        if (Specs.TryGetValue(localBodyId, out var spec))
            return spec.Tier;
        if (SmallBodyAnchors.Contains(localBodyId))
            return SolSurfaceParityTier.SmallBodyAnchor;
        return SolSurfaceParityTier.NonSurface;
    }

    /// <summary>Returns all curated Sol body IDs that receive a PlanetaryGenerationDescriptor.</summary>
    public static IReadOnlyCollection<string> DescribedBodyIds => Specs.Keys.ToArray();

    /// <summary>
    /// Enriches authored Sol for SeededCampaign / SystemCatalogueBuilder parity without mutating
    /// orbital ephemerides or Legacy SystemLab's SolarSystem.CreateCatalogue() baseline.
    /// </summary>
    public static (SystemDefinition Definition, ImmutableDictionary<string, PlanetaryGenerationDescriptor> Descriptors)
        BuildSeededSol(SystemDefinition authoredSol)
    {
        ArgumentNullException.ThrowIfNull(authoredSol);

        var solSystemId = authoredSol.Id;
        var enrichedBodies = new List<CelestialBody>(authoredSol.Catalogue.Bodies.Count);
        var descriptors = ImmutableDictionary.CreateBuilder<string, PlanetaryGenerationDescriptor>(StringComparer.Ordinal);

        foreach (var body in authoredSol.Catalogue.Bodies.Values)
        {
            if (!Specs.TryGetValue(body.Id, out var spec))
            {
                enrichedBodies.Add(body);
                continue;
            }

            var enrichedPhysical = EnrichPhysicalDefinition(body, spec);
            var enrichedBody = body with { Physical = enrichedPhysical };
            enrichedBodies.Add(enrichedBody);

            var desc = BuildDescriptor(solSystemId, enrichedBody, spec);
            descriptors.Add(body.Id, desc);
        }

        var catalogue = new CelestialPositionService(enrichedBodies);
        var definition = new SystemDefinition(
            authoredSol.Id,
            catalogue,
            authoredSol.PrimaryBodyId,
            authoredSol.Frame,
            authoredSol.ReferenceEpoch);
        return (definition, descriptors.ToImmutable());
    }

    private static BodyPhysicalDefinition EnrichPhysicalDefinition(CelestialBody body, SolDescriptorSpec spec)
    {
        var existing = body.Physical ?? new BodyPhysicalDefinition();
        var refUrl = body.Kind == CelestialBodyKind.Moon ? JplSatPhysUrl : JplPhysParUrl;
        var provenance = new PhysicalProvenance("NASA/JPL Sol physical reference", refUrl, PhysicalEvidence.Estimated, spec.ProvenanceNotes);

        var classification = existing.Classification
            ?? PhysicalValue<BodyCompositionClass>.Known(spec.CompositionClass, provenance);

        var shapeValue = existing.Shape;
        if (shapeValue?.Observation is { } obs)
        {
            var s = obs.Value;
            if (spec.Tier is SolSurfaceParityTier.SurveyPackWithBackboneFallback or SolSurfaceParityTier.BackboneSolidSurface)
            {
                double? mappingEqKm = s.MappingEquatorialRadiusKm;
                if (s.IntermediateRadiusKm is { } inter && inter != s.EquatorialRadiusKm && mappingEqKm is null)
                    mappingEqKm = Math.Sqrt(s.EquatorialRadiusKm * inter);

                var upgradedShape = s with
                {
                    Kind = ReferenceSurfaceKind.SolidSurface,
                    DatumId = s.DatumId ?? spec.DatumId,
                    MappingEquatorialRadiusKm = mappingEqKm,
                };
                shapeValue = PhysicalValue<BodyReferenceShape>.Known(upgradedShape, obs.Provenance);
            }
            else if (spec.Tier == SolSurfaceParityTier.PressureLevelAtmosphere && s.DatumId is null)
            {
                shapeValue = PhysicalValue<BodyReferenceShape>.Known(s with { DatumId = spec.DatumId }, obs.Provenance);
            }
        }

        var env = EnrichEnvironment(existing.Environment, spec, provenance);

        var placement = existing.Placement;
        if (spec.Tier is SolSurfaceParityTier.SurveyPackWithBackboneFallback or SolSurfaceParityTier.BackboneSolidSurface
            && existing.Rotation?.Observation is not null
            && shapeValue?.Observation?.Value is { Kind: ReferenceSurfaceKind.SolidSurface, DatumId: not null } resolvedShape
            && resolvedShape.SupportsGeodeticCoordinates())
        {
            placement |= BodyPlacementCapabilities.Ground;
            if (env.Atmosphere?.Observation?.Value == AtmosphereKind.Atmosphere)
                placement |= BodyPlacementCapabilities.Atmospheric;
        }

        return existing with
        {
            Classification = classification,
            Shape = shapeValue,
            Environment = env,
            Placement = placement,
        };
    }

    private static BodyEnvironment EnrichEnvironment(BodyEnvironment? existing, SolDescriptorSpec spec, PhysicalProvenance provenance)
    {
        var atmoKind = existing?.Atmosphere
            ?? PhysicalValue<AtmosphereKind>.Known(spec.AtmosphereKind, provenance);

        var atmoComp = existing?.AtmosphereComposition;
        if (spec.AtmosphereKind == AtmosphereKind.Atmosphere
            && !spec.AtmosphereConstituents.IsDefaultOrEmpty
            && (atmoComp?.Observation is null || atmoComp.Observation.Value.Constituents.Length < spec.AtmosphereConstituents.Length))
        {
            // Keep existing provenance when expanding partial composition (e.g. Titan N2 + CH4 + H2).
            var compProv = atmoComp?.Observation?.Provenance ?? new PhysicalProvenance(
                "NASA/JPL Sol atmosphere reference", NasaScienceUrl, PhysicalEvidence.Estimated, spec.ProvenanceNotes);
            atmoComp = PhysicalValue<BodyComposition>.Known(
                new(CompositionBasis.MoleFraction, spec.AtmosphereConstituents), compProv);
        }
        else if (atmoComp is null && spec.AtmosphereKind != AtmosphereKind.Atmosphere)
        {
            atmoComp = PhysicalValue<BodyComposition>.NotApplicable;
        }

        var refPressure = existing?.ReferencePressurePa;
        if (refPressure is null)
        {
            refPressure = spec.SurfacePressurePa is { } p
                ? PhysicalValue<double>.Known(p, provenance)
                : PhysicalValue<double>.NotApplicable;
        }

        var refTemp = existing?.ReferenceTemperatureK;
        if (refTemp is null && spec.SurfaceTemperatureK is { } t)
            refTemp = PhysicalValue<double>.Known(t, provenance);

        var surface = existing?.Surface
            ?? (spec.Tier == SolSurfaceParityTier.PressureLevelAtmosphere
                ? PhysicalValue<SurfaceCondition>.NotApplicable
                : PhysicalValue<SurfaceCondition>.Known(spec.SurfaceCondition, provenance));

        return new(
            Atmosphere: atmoKind,
            AtmosphereComposition: atmoComp,
            ReferencePressurePa: refPressure,
            ReferenceTemperatureK: refTemp,
            BulkComposition: existing?.BulkComposition,
            Surface: surface);
    }

    private static PlanetaryGenerationDescriptor BuildDescriptor(SystemId systemId, CelestialBody body, SolDescriptorSpec spec)
    {
        var shape = body.Physical!.Shape!.Observation!.Value;
        var eqKm = shape.GeodeticEquatorialRadiusKm;
        var polKm = shape.PolarRadiusKm;
        var gm = body.GravitationalParameterKm3PerSecond2;
        var massKg = gm / SystemCatalogueBuilder.GravitationalConstantKm3PerKgS2;
        var massEarth = massKg / SystemCatalogueBuilder.EarthMassKg;

        var cAxis = shape.IntermediateRadiusKm ?? shape.EquatorialRadiusKm;
        var volumeCubicMetres = (4.0 / 3.0) * Math.PI * shape.EquatorialRadiusKm * cAxis * polKm * 1e9;
        var density = volumeCubicMetres > 0 ? massKg / volumeCubicMetres : 2_000.0;
        var gravity = eqKm > 0 ? gm * 1_000.0 / (eqKm * eqKm) : 0.0;
        var escape = eqKm > 0 ? Math.Sqrt(2.0 * gm / eqKm) : 0.0;

        var fluxSolar = SystemCatalogueBuilder.MeanOrbitFluxSolar(1.0, spec.HeliocentricSemiMajorAxisAu, 0.0);
        var eqTempK = SystemCatalogueBuilder.EquilibriumTemperatureK(fluxSolar, spec.BondAlbedo);

        return new PlanetaryGenerationDescriptor(
            BodyId: new ScopedBodyId(systemId, body.Id),
            LocalId: body.Id,
            Name: body.Name,
            Family: spec.Family,
            EnvironmentClass: spec.EnvironmentClass,
            MassEarth: massEarth,
            MassKg: massKg,
            GravitationalParameterKm3PerSecond2: gm,
            EquatorialRadiusKm: eqKm,
            PolarRadiusKm: polKm,
            MeanDensityKgPerCubicMetre: density,
            SurfaceGravityMetresPerSecondSquared: gravity,
            EscapeSpeedKmPerSecond: escape,
            OrbitMeanFluxSolar: fluxSolar,
            BondAlbedo: spec.BondAlbedo,
            EquilibriumTemperatureK: eqTempK,
            EstimatedSurfaceTemperatureK: spec.SurfaceTemperatureK,
            VolatileFraction: spec.VolatileFraction,
            CoreMassFraction: spec.CoreMassFraction,
            SurfacePressurePa: spec.SurfacePressurePa,
            RotationPeriodHours: spec.RotationPeriodHours,
            ObliquityDegrees: spec.ObliquityDegrees,
            TidallyLocked: spec.TidallyLocked,
            Physical: body.Physical!);
    }
}
