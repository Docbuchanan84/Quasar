using System.Collections.Immutable;
using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class PlanetaryEnvironmentProviderTests
{
    [Fact]
    public void DefaultRegistryPinsAllEightSolPlanetsLunaAndLegacyShowcase()
    {
        var lab = new SystemLab();
        var expectedPacks = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["moon-moon"] = "luna-lola16-v1",
            ["planet-mercury"] = "mercury-messenger-v1",
            ["planet-venus"] = "venus-magellan-v1",
            ["planet-earth"] = "earth-etopo60-v1",
            ["planet-mars"] = "mars-mola16-v1",
            ["planet-jupiter"] = null,
            ["planet-saturn"] = null,
            ["planet-uranus"] = null,
            ["planet-neptune"] = null,
        };

        Assert.Equal(expectedPacks.Count, AuthoredPlanetaryEnvironmentRegistry.AuthoredSolRecipes.Count);
        foreach (var (bodyId, packId) in expectedPacks)
        {
            var world = lab.Geography.Resolve(bodyId);
            Assert.Equal(PlanetaryEnvironmentRecipeKind.Authored, world.Recipe.Kind);
            Assert.Equal(bodyId == "moon-moon" ? "authored/sol-luna-v1" : $"authored/sol-{bodyId[7..]}-v1", world.Recipe.Id);
            Assert.Equal(packId, world.Recipe.ExpectedSurveyPackId);
            Assert.Equal(packId, AuthoredPlanetaryEnvironmentRegistry.Default.ExpectedSurveyPackId(bodyId));
        }

        var showcase = lab.Geography.Resolve(PlanetaryGeography.ShowcaseId);
        Assert.Equal("legacy/showcase-v1", showcase.Recipe.Id);
        Assert.Equal(PlanetaryEnvironmentRecipeKind.LegacyShowcase, showcase.Recipe.Kind);
    }

    [Fact]
    public void InjectedCustomProviderOverridesSolIdDispatchAcrossAllEnvironmentQueries()
    {
        var shape = new BodyReferenceShape(4200, 4200, ReferenceSurfaceKind.SolidSurface, DatumId: "custom-datum-v1");
        var provenance = new PhysicalProvenance("Custom test model", "custom-v1", PhysicalEvidence.Model);
        var collidingEarthId = new CelestialBody("planet-earth", "Not Sol Earth", CelestialBodyKind.Planet, 250_000,
            Physical: new(PhysicalValue<BodyCompositionClass>.Known(BodyCompositionClass.Terrestrial, provenance),
                PhysicalValue<BodyReferenceShape>.Known(shape, provenance)));
        var bodies = new Dictionary<string, CelestialBody>(StringComparer.Ordinal) { [collidingEarthId.Id] = collidingEarthId };
        var registry = new CustomTestRegistry();

        var geography = new PlanetaryGeography(bodies, providers: registry);
        var withPacks = geography.WithPacks(null);
        Assert.Equal("custom-datum-v1", withPacks.InspectionDatumFor("planet-earth", shape));

        var world = withPacks.Resolve("planet-earth");
        Assert.Equal("custom/methane-world-v1", world.Recipe.Id);
        Assert.Equal(PlanetaryEnvironmentRecipeKind.Generated, world.Recipe.Kind);

        var point = Degrees(15, -45, 0.5);
        var env = PlanetaryEnvironment.At(world, point, maximumDepthKm: 2);
        Assert.Equal(0.25, env.Surface.EllipsoidHeightKm);
        Assert.Equal(GeographyEvidence.Synthetic, env.Surface.Evidence);
        Assert.Equal(PlanetaryWaterCoverage.Dry, env.Water.Coverage);
        Assert.Equal("Custom dry basin", env.Water.Qualification);
        Assert.Equal("custom-methane-crust", env.Geology.SurfaceUnit!.Id);
        Assert.Equal("custom-methane-ore", world.SampleTileResource(point, env.Surface, env.Water));
        Assert.Equal(42_000, env.Atmosphere.PressurePa);
        Assert.Equal(110, env.Atmosphere.TemperatureK);
        Assert.Equal("Custom atmosphere", env.Atmosphere.Source);

        var interfaceSample = withPacks.GetSurfaceEnvironment("planet-earth", point, 100);
        Assert.Equal(0.25, interfaceSample.TerrainHeightKm.Observation!.Value);
        Assert.Equal(42_000, interfaceSample.PressurePa.Observation!.Value);
        Assert.Equal(110, interfaceSample.TemperatureK.Observation!.Value);

        var placed = SystemLab.ResolveTerrainPlacement(world, PlanetaryEntityKind.GroundVehicle, Degrees(15, -45));
        Assert.Equal(0.25, placed.HeightKm);
    }

    [Fact]
    public void SolControlPointsRemainConsistentThroughExtractedProviders()
    {
        var lab = new SystemLab();
        var mercury = lab.Geography.Resolve("planet-mercury");
        var mercuryNorth = PlanetaryEnvironment.At(mercury, Degrees(84, 15, 1));
        Assert.Equal(GeographyEvidence.NotApplicable, mercuryNorth.Atmosphere.Evidence);
        Assert.Equal(PlanetaryWaterCoverage.Dry, mercuryNorth.Water.Coverage);
        Assert.Empty(mercuryNorth.Geology.Occurrences);

        var venus = lab.Geography.Resolve("planet-venus");
        var venusPoint = PlanetaryEnvironment.At(venus, Degrees(10, 20, 5));
        Assert.Equal(PlanetaryWaterCoverage.Dry, venusPoint.Water.Coverage);
        Assert.Equal(GeographyEvidence.Modelled, venusPoint.Atmosphere.Evidence);
        Assert.True(venusPoint.Atmosphere.PressurePa > 6_000_000);

        var mars = lab.Geography.Resolve("planet-mars");
        var marsPole = PlanetaryEnvironment.At(mars, Degrees(88, 0, 2));
        Assert.Equal(PlanetaryWaterCoverage.GroundedIce, marsPole.Water.Coverage);
        Assert.Equal("mars-polar", marsPole.Geology.SurfaceUnit!.Id);
        Assert.Equal(GeographyEvidence.Modelled, marsPole.Atmosphere.Evidence);

        var jupiter = lab.Geography.Resolve("planet-jupiter");
        var jupiterRef = PlanetaryEnvironment.At(jupiter, Degrees(0, 0, 0));
        Assert.Equal(GeographyEvidence.NotApplicable, jupiterRef.Surface.Evidence);
        Assert.Equal(PlanetaryWaterCoverage.NotApplicable, jupiterRef.Water.Coverage);
        Assert.Null(jupiterRef.Geology.SurfaceUnit);
        Assert.Equal(100_000, jupiterRef.Atmosphere.PressurePa);
    }

    [Fact]
    public void UnknownBodiesMissingPacksAndBadPinsFailOrReportUnavailableCleanly()
    {
        var lab = new SystemLab();
        Assert.Throws<KeyNotFoundException>(() => lab.Geography.Resolve("planet-does-not-exist"));

        var solidShape = new BodyReferenceShape(2_000, 2_000, ReferenceSurfaceKind.SolidSurface, DatumId: "exo-datum-v1");
        var giantShape = new BodyReferenceShape(50_000, 48_000, ReferenceSurfaceKind.AtmosphericPressureLevel, DatumId: "exo-1bar-v1");
        var prov = new PhysicalProvenance("Synthetic fixture", "v1", PhysicalEvidence.Model);
        var exoRock = new CelestialBody("exo-rock", "Exo Rock", CelestialBodyKind.Planet, 100_000,
            Physical: new(PhysicalValue<BodyCompositionClass>.Known(BodyCompositionClass.Terrestrial, prov),
                PhysicalValue<BodyReferenceShape>.Known(solidShape, prov)));
        var exoGiant = new CelestialBody("exo-giant", "Exo Giant", CelestialBodyKind.Planet, 5_000_000,
            Physical: new(PhysicalValue<BodyCompositionClass>.Known(BodyCompositionClass.GasGiant, prov),
                PhysicalValue<BodyReferenceShape>.Known(giantShape, prov)));
        var bodies = new Dictionary<string, CelestialBody>(StringComparer.Ordinal)
        {
            [exoRock.Id] = exoRock,
            [exoGiant.Id] = exoGiant,
        };

        var geography = new PlanetaryGeography(bodies, definitions: []);
        var rockWorld = geography.Resolve(exoRock.Id);
        Assert.Equal(PlanetaryEnvironmentRecipeKind.Unavailable, rockWorld.Recipe.Kind);
        Assert.False(rockWorld.Describe().HasTerrain);
        Assert.Equal(GeographyEvidence.Unavailable, PlanetaryEnvironment.At(rockWorld, default).Surface.Evidence);
        Assert.Equal(GeographyEvidence.Unavailable, PlanetaryEnvironment.At(rockWorld, default).Atmosphere.Evidence);

        var giantWorld = geography.Resolve(exoGiant.Id);
        Assert.Equal("none/pressure-level-v1", giantWorld.Recipe.Id);
        var giantSample = PlanetaryEnvironment.At(giantWorld, default);
        Assert.Equal(GeographyEvidence.NotApplicable, giantSample.Surface.Evidence);
        Assert.Equal(PlanetaryWaterCoverage.NotApplicable, giantSample.Water.Coverage);
        Assert.Equal(GeographyEvidence.Unavailable, giantSample.Atmosphere.Evidence);

        // An unconfigured body cannot claim an unexpected survey pack ID.
        Assert.Throws<InvalidDataException>(() => new PlanetaryGeography(bodies,
            [new(exoRock.Id, 1, 1, SurveyPackId: "mars-mola16-v1")]));
    }

    [Fact]
    public void ManyDescriptorsResolveLazilyWithZeroEagerSurveyBlockDecodes()
    {
        using var packDir = new PlanetaryGeographyTests.TestMarsPack();
        var packs = new PlanetarySurveyPacks(packDir.Root);
        var rockyTemplate = SolarSystem.CreateCatalogue().Bodies["planet-mars"];
        const int count = 1_000;
        var bodies = new Dictionary<string, CelestialBody>(count, StringComparer.Ordinal);
        var definitions = new GeographyWorldDefinition[count];
        for (var i = 0; i < count; i++)
        {
            var id = FormattableString.Invariant($"provider-bench-{i:D4}");
            bodies.Add(id, rockyTemplate with { Id = id, Name = id, ParentId = null, Orbit = null });
            definitions[i] = new(id, (ulong)(i + 1), 1);
        }

        var geography = new PlanetaryGeography(bodies, [.. definitions], packs);
        var terrainCount = 0;
        foreach (var def in definitions)
        {
            var world = geography.Resolve(def.BodyId);
            Assert.Equal("generated/legacy-synthetic-v1", world.Recipe.Id);
            if (world.Describe().HasTerrain) terrainCount++;
        }

        Assert.Equal(count, terrainCount);
        Assert.Equal(0, packs.ReservedBlockBytes);
    }

    private static GeodeticPosition Degrees(double latitude, double longitude, double heightKm = 0) =>
        new(double.DegreesToRadians(latitude), double.DegreesToRadians(longitude), heightKm);

    private sealed class CustomTestRegistry : IPlanetaryEnvironmentProviderRegistry
    {
        private static readonly PlanetaryEnvironmentRecipe Recipe = new(
            "custom/methane-world-v1", 1, PlanetaryEnvironmentRecipeKind.Generated, null,
            new CustomHydrology(), new CustomGeology(), new CustomAtmosphere(), new CustomSurface());

        public ImmutableArray<GeographyWorldDefinition> DefaultDefinitions(IReadOnlyDictionary<string, CelestialBody> bodies) =>
            [.. bodies.Keys.Select(id => new GeographyWorldDefinition(id, 42, 1))];

        public PlanetaryEnvironmentRecipe ResolveRecipe(CelestialBody body, GeographyWorldDefinition? definition) => Recipe;
        public string? ExpectedSurveyPackId(string bodyId) => null;
        public string? InspectionDatum(string bodyId, BodyReferenceShape shape) => shape.DatumId;
        public CelestialBody? TryGetVirtualBody(string bodyId) => null;
    }

    private sealed class CustomSurface : IPlanetarySurfaceProvider
    {
        public GeographyDescription Describe(CelestialBody body, GeographyWorldDefinition? definition, string version) =>
            new(body.Id, version, true, "Custom terrain model", "Custom datum", 1, null, 8);
        public GeographySurface SampleSurface(CelestialBody body, ulong seed, GeodeticPosition location, double? displaySpacingKm = null) =>
            new(0.25, 0.25, GeographyEvidence.Synthetic, 0.25, 1);
        public double SlopeSpacingKm(CelestialBody body, GeographyWorldDefinition? definition) => 0.5;
    }

    private sealed class CustomHydrology : IPlanetaryHydrologyProvider
    {
        public PlanetaryWaterSample Sample(GeodeticPosition location, GeographySurface surface) =>
            new(PlanetaryWaterCoverage.Dry, null, null, null, null, null, GeographyEvidence.Synthetic, "Custom hydrology", "Custom dry basin");
    }

    private sealed class CustomGeology : IPlanetaryGeologyProvider
    {
        private static readonly PlanetaryGeologicUnit Unit = new("custom-methane-crust", "Custom crust", "silicate-rock",
            GeographyEvidence.Synthetic, "Custom geology", "Synthetic test unit.");

        public PlanetaryGeologicUnit? SurfaceUnit(string bodyId, ulong seed, GeodeticPosition location,
            GeographySurface surface, PlanetaryWaterSample water) => Unit;

        public PlanetaryGeologyProfile Profile(string bodyId, ulong seed, GeodeticPosition location,
            GeographySurface surface, PlanetaryWaterSample water, double maximumDepthKm = 5, double? equatorialRadiusKm = null) =>
            new(Unit, maximumDepthKm, "Local ground", [new("silicate-rock", 0, maximumDepthKm, 2_750, GeographyEvidence.Synthetic)], []);

        public string? TileResource(string bodyId, ulong seed, GeodeticPosition location,
            GeographySurface surface, PlanetaryWaterSample water, double? equatorialRadiusKm = null) => "custom-methane-ore";
    }

    private sealed class CustomAtmosphere : IPlanetaryAtmosphereProvider
    {
        public PlanetaryAtmosphereSample Sample(GeodeticPosition location, GeographySurface surface,
            BodyEnvironment? reference, IPlanetaryHydrologyProvider hydrology) =>
            new("Custom surface", location.HeightKm, 0, 50, 42_000, 110, 1.4, GeographyEvidence.Synthetic,
                "Custom atmosphere", "Synthetic column.", []);
    }
}
