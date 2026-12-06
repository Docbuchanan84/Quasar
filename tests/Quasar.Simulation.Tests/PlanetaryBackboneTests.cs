using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class PlanetaryBackboneTests
{
    private static readonly UniverseSeed SeedA = new("0123456789abcdef0123456789abcdef");

    [Fact]
    public void WetFrozenDryAndGiantBackbonesProduceCoherentCanonicalEnvironments()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);

        var catalogues = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 400).Items
            .Where(s => !s.IsAuthored).Select(builder.Build).ToArray();

        var wetCat = catalogues.First(c => c.Descriptors.Values.Any(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial));
        var wetDesc = wetCat.Descriptors.Values.First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial);
        var frozenDesc = catalogues.SelectMany(c => c.Descriptors.Values).First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.FrozenWorld);
        var dryDesc = catalogues.SelectMany(c => c.Descriptors.Values).First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.DryTerrestrial);
        var giantCat = catalogues.First(c => c.Descriptors.Values.Any(d => d.EnvironmentClass == PlanetaryEnvironmentClass.GasGiantAtmosphere));
        var giantDesc = giantCat.Descriptors.Values.First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.GasGiantAtmosphere);

        var wetBackbone = PlanetaryBackboneBuilder.Build(manifest, wetDesc, BackboneTopologyKind.CubedSphere, 32);
        Assert.Equal(6 * 32 * 32, wetBackbone.CellCount);
        Assert.True(wetBackbone.VerifyAcyclicDrainage());
        Assert.InRange(wetBackbone.OceanFraction, 0.20, 0.80);

        // Pole and antimeridian seam closure on cubed-sphere.
        Assert.Equal(
            wetBackbone.SampleCanonicalSurface(new(Math.PI / 2, 0.3, 0)),
            wetBackbone.SampleCanonicalSurface(new(Math.PI / 2, -2.4, 0)));
        Assert.Equal(
            wetBackbone.SampleCanonicalSurface(new(0.15, Math.PI, 0)),
            wetBackbone.SampleCanonicalSurface(new(0.15, -Math.PI, 0)));

        // Display LOD spacing must never flip canonical hydro class.
        for (var i = 0; i < 40; i++)
        {
            var pt = new GeodeticPosition((i - 20) * 0.06, (i * 0.37) % Math.PI, 0);
            var fine = wetBackbone.SampleCanonicalSurface(pt, displaySpacingKm: 0.5);
            var coarse = wetBackbone.SampleCanonicalSurface(pt, displaySpacingKm: 200);
            Assert.Equal(fine.HydroClass, coarse.HydroClass);
        }

        // Frozen world has grounded ice thickness; dry world has dry cells only.
        var frozenBackbone = PlanetaryBackboneBuilder.Build(manifest, frozenDesc, BackboneTopologyKind.CubedSphere, 32);
        Assert.Contains(Enumerable.Range(0, frozenBackbone.CellCount), i => frozenBackbone.GetCell(i).IceThicknessKm > 0);
        var dryBackbone = PlanetaryBackboneBuilder.Build(manifest, dryDesc, BackboneTopologyKind.CubedSphere, 32);
        Assert.All(Enumerable.Range(0, dryBackbone.CellCount), i => Assert.Equal((byte)PlanetaryWaterCoverage.Dry, dryBackbone.GetCell(i).HydroClass));

        // Both topologies build cleanly and produce acyclic drainage for comparator measurements.
        var latLonWet = PlanetaryBackboneBuilder.Build(manifest, wetDesc, BackboneTopologyKind.LatitudeLongitude, 55);
        Assert.True(latLonWet.VerifyAcyclicDrainage());
        Assert.True(PlanetaryBackbone.CellAreaRatio(BackboneTopologyKind.CubedSphere, 32)
            < PlanetaryBackbone.CellAreaRatio(BackboneTopologyKind.LatitudeLongitude, 55));

        // Wire generated registry into Phase E's PlanetaryGeography & PlanetaryEnvironment.
        var cache = new PlanetaryBackboneCache();
        var wetRegistry = new GeneratedPlanetaryEnvironmentRegistry(manifest, wetCat, cache);
        var wetGeo = new PlanetaryGeography(wetCat.Definition.Catalogue.Bodies, providers: wetRegistry);
        var wetWorld = wetGeo.Resolve(wetDesc.LocalId);
        Assert.True(wetWorld.Describe().HasTerrain);
        var wetEnv = PlanetaryEnvironment.At(wetWorld, new(0.1, 0.2, 5.0));
        Assert.NotNull(wetEnv.Surface.EllipsoidHeightKm);
        Assert.NotNull(wetEnv.Geology.SurfaceUnit);
        Assert.Equal(GeographyEvidence.Synthetic, wetEnv.Atmosphere.Evidence);

        var giantRegistry = new GeneratedPlanetaryEnvironmentRegistry(manifest, giantCat, cache);
        var giantGeo = new PlanetaryGeography(giantCat.Definition.Catalogue.Bodies, providers: giantRegistry);
        var giantWorld = giantGeo.Resolve(giantDesc.LocalId);
        Assert.False(giantWorld.Describe().HasTerrain);
        var giantEnv = PlanetaryEnvironment.At(giantWorld, new(0, 0, 0));
        Assert.Equal(GeographyEvidence.NotApplicable, giantEnv.Surface.Evidence);
        Assert.Equal(PlanetaryWaterCoverage.NotApplicable, giantEnv.Water.Coverage);
        Assert.Equal(SystemCatalogueBuilder.OneBarPa, giantEnv.Atmosphere.PressurePa!.Value, 6);
    }

    [Fact]
    public void BackboneCacheDeduplicatesConcurrentMissesAndEnforcesByteBudget()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);

        var descriptors = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 300).Items
            .Where(s => !s.IsAuthored)
            .SelectMany(s => builder.Build(s).Descriptors.Values)
            .Where(d => d.Family is PlanetFormationFamily.Terrestrial or PlanetFormationFamily.SuperEarth or PlanetFormationFamily.IceWorld)
            .Take(6)
            .ToArray();

        // Single-flight concurrent miss publishes only one build.
        var cache = new PlanetaryBackboneCache(maxBytes: 16L * 1024 * 1024);
        var results = Enumerable.Range(0, 8).AsParallel()
            .Select(_ => cache.GetOrBuild(manifest, descriptors[0], BackboneTopologyKind.CubedSphere, 32))
            .ToArray();
        Assert.Equal(1, cache.BuildCount);
        Assert.All(results, r => Assert.Same(results[0], r));

        // Tiny budget forces evictions while keeping canonical output bit-identical after rebuild.
        var oneBackboneBytes = results[0].EstimatedRetainedBytes;
        var bounded = new PlanetaryBackboneCache(maxBytes: oneBackboneBytes * 2);
        var firstSample = bounded.GetOrBuild(manifest, descriptors[0], BackboneTopologyKind.CubedSphere, 32).SampleCanonicalSurface(new(0.2, -0.5, 0));
        foreach (var d in descriptors)
            _ = bounded.GetOrBuild(manifest, d, BackboneTopologyKind.CubedSphere, 32);
        Assert.True(bounded.Evictions > 0);
        Assert.True(bounded.ReservedBytes <= bounded.MaxBytes);
        var rebuiltSample = bounded.GetOrBuild(manifest, descriptors[0], BackboneTopologyKind.CubedSphere, 32).SampleCanonicalSurface(new(0.2, -0.5, 0));
        Assert.Equal(firstSample, rebuiltSample);
    }

    [Fact]
    public void V2RiversEmitTileNormalizedClippedPolylinesWithStrahlerOrderAndThinChannels()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);
        var wetCat = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 400).Items
            .Where(s => !s.IsAuthored)
            .Select(builder.Build)
            .First(c => c.Descriptors.Values.Any(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial));
        var wetDesc = wetCat.Descriptors.Values.First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial);

        var backbone = PlanetaryBackboneBuilder.Build(manifest, wetDesc);
        Assert.Equal(6 * PlanetaryBackboneBuilder.DefaultCubedSphereFaceSize * PlanetaryBackboneBuilder.DefaultCubedSphereFaceSize, backbone.CellCount);
        Assert.True(backbone.VerifyAcyclicDrainage());

        // Check tile-normalized [0..1] clipped river polylines across level-0 tiles.
        var totalLines = 0;
        for (var tx = 0; tx < 2; tx++)
        {
            var west = -180.0 + tx * 180.0;
            var (lines, orders, widthsKm) = backbone.ExtractMappedRiverFeatures(west, -90.0, west + 180.0, 90.0);
            if (lines is null) continue;
            Assert.NotNull(orders);
            Assert.NotNull(widthsKm);
            Assert.Equal(lines.Length, orders!.Length);
            Assert.Equal(lines.Length, widthsKm!.Length);
            for (var i = 0; i < lines.Length; i++)
            {
                Assert.True(lines[i].Length >= 2);
                Assert.InRange(orders[i], 1, 5);
                Assert.InRange(widthsKm[i], 0.3, 4.5);
                foreach (var pt in lines[i])
                {
                    Assert.InRange(pt[0], -1e-4, 1.0 + 1e-4);
                    Assert.InRange(pt[1], -1e-4, 1.0 + 1e-4);
                }
            }
            totalLines += lines.Length;
        }
        Assert.True(totalLines > 0, "Expected generated wet terrestrial world to produce clipped vector river polylines.");

        // River backbone cells must NOT flood the entire ~110-220 km cell with HydroClass = River.
        var riverCells = Enumerable.Range(0, backbone.CellCount)
            .Where(i => backbone.GetCell(i).HydroClass == (byte)PlanetaryWaterCoverage.River)
            .Take(20)
            .ToArray();
        Assert.NotEmpty(riverCells);
        var dryNearRiverCount = 0;
        foreach (var cellIdx in riverCells)
        {
            var center = backbone.CellCenterGeodetic(cellIdx);
            // Offset ~30 km east/north (still well inside the same backbone cell on a terrestrial world).
            var offset = new GeodeticPosition(center.LatitudeRadians + 0.006, center.LongitudeRadians + 0.006, 0);
            var sample = backbone.SampleCanonicalSurface(offset);
            if (sample.HydroClass == (byte)PlanetaryWaterCoverage.Dry)
                dryNearRiverCount++;
        }
        Assert.True(dryNearRiverCount > 0, "Expected surrounding terrain inside river backbone cells to remain dry land rather than a solid water blob.");
    }

    [Fact]
    public void LegacyV1ManifestPinBuildsCleanlyWithV2Engine()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall);
        var v1Manifest = new UniverseManifest(
            manifest.Seed,
            manifest.Region,
            manifest.GenerationEpochTicks,
            manifest.IdentityVersion,
            [.. manifest.Stages.Select(s => s.Name == PlanetaryBackboneBuilder.StageName ? new GenerationStagePin(s.Name, 1u, s.Inputs) : s)]);

        var campaign = SeededCampaign.Create(v1Manifest);
        Assert.NotNull(campaign);
    }

    [Fact]
    public void HighZoomSurfaceSamplesRemainSmoothAcrossCubedSphereCellBoundaries()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);
        var wetDesc = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 400).Items
            .Where(s => !s.IsAuthored)
            .SelectMany(s => builder.Build(s).Descriptors.Values)
            .First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial);

        var backbone = PlanetaryBackboneBuilder.Build(manifest, wetDesc, BackboneTopologyKind.CubedSphere, 32);

        // Traverse across multiple cubed-sphere cell boundaries at fine 0.05-degree steps (~5 km spacing).
        // Continuous base elevation must never produce sudden multi-hundred-meter cliff jumps at cell edges.
        double? previousKm = null;
        var maxStepKm = 0.0;
        for (var i = 0; i <= 200; i++)
        {
            var lonRad = (i * 0.05) * Math.PI / 180.0;
            var sample = backbone.SampleCanonicalSurface(new(0.25, lonRad, 0), displaySpacingKm: 5.0);
            var h = sample.NamedElevationKm!.Value;
            if (previousKm is { } prev)
                maxStepKm = Math.Max(maxStepKm, Math.Abs(h - prev));
            previousKm = h;
        }

        Assert.True(maxStepKm < 0.08, $"Expected smooth elevation transitions (<80 m per 0.05° step), got {maxStepKm * 1000:0.#} m.");
    }
}
