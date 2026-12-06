using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class PlanetarySurfacePlacementTests
{
    private static readonly UniverseSeed SeedA = new("0123456789abcdef0123456789abcdef");

    [Fact]
    public void PlacementValidatorEnforcesAllFiveMvpArchetypesAndDepthRules()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);

        var wetCat = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 400).Items
            .Where(s => !s.IsAuthored)
            .Select(builder.Build)
            .First(c => c.Descriptors.Values.Any(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial));
        var wetDesc = wetCat.Descriptors.Values.First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial);

        var cache = new PlanetaryBackboneCache();
        var backbone = cache.GetOrBuild(manifest, wetDesc);
        var geo = new PlanetaryGeography(wetCat.Definition.Catalogue.Bodies,
            providers: new GeneratedPlanetaryEnvironmentRegistry(manifest, wetCat, cache));
        var world = geo.Resolve(wetDesc.LocalId);

        // Locate a dry land point and a deep ocean point on the generated wet terrestrial world.
        GeodeticPosition? landPoint = null;
        GeodeticPosition? deepOceanPoint = null;
        double deepOceanDepthM = 0;
        for (var i = 0; i < backbone.CellCount && (landPoint is null || deepOceanPoint is null); i++)
        {
            var pt = backbone.CellCenterGeodetic(i);
            var env = PlanetaryEnvironment.At(world, pt with { HeightKm = 0 });
            if (landPoint is null && env.Water.Coverage == PlanetaryWaterCoverage.Dry && env.Surface.EllipsoidHeightKm is > 0.2)
                landPoint = pt with { HeightKm = 0 };
            if (deepOceanPoint is null && env.Water.Coverage == PlanetaryWaterCoverage.Ocean
                && env.Water.Liquid is PlanetaryLiquid.Water or PlanetaryLiquid.Brine
                && env.Water.LiquidDepthKm is > 0.5)
            {
                deepOceanPoint = pt with { HeightKm = 0 };
                deepOceanDepthM = env.Water.LiquidDepthKm.Value * 1000.0;
            }
        }

        Assert.NotNull(landPoint);
        Assert.NotNull(deepOceanPoint);

        // 1. Tank Company: requires land
        var tankOnLand = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.TankCompany, landPoint.Value, 0.2, null);
        Assert.True(tankOnLand.IsValid, tankOnLand.Reason);
        Assert.NotNull(tankOnLand.SpatialRegion);
        Assert.NotNull(tankOnLand.BiomeId);
        var tankOnOcean = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.TankCompany, deepOceanPoint.Value, 0, null);
        Assert.False(tankOnOcean.IsValid);

        // 2. Naval Ship: requires ocean of eligible fluid
        var shipOnOcean = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.NavalShip, deepOceanPoint.Value, 0.5, null);
        Assert.True(shipOnOcean.IsValid, shipOnOcean.Reason);
        var shipOnLand = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.NavalShip, landPoint.Value, 0, null);
        Assert.False(shipOnLand.IsValid);

        // 3. Submarine: must be submerged in water/brine above seabed
        var subValid = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.Submarine, deepOceanPoint.Value, 0, 150);
        Assert.True(subValid.IsValid, subValid.Reason);
        Assert.Equal(150, subValid.DepthMetres);
        var subOnLand = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.Submarine, landPoint.Value, 0, 100);
        Assert.False(subOnLand.IsValid);
        var subTooDeep = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.Submarine, deepOceanPoint.Value, 0,
            Math.Min(5_900, deepOceanDepthM + 400));
        Assert.False(subTooDeep.IsValid);

        // 4. Surface Facility: requires land
        var facOnLand = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.SurfaceFacility, landPoint.Value, 0, null);
        Assert.True(facOnLand.IsValid, facOnLand.Reason);
        var facOnOcean = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.SurfaceFacility, deepOceanPoint.Value, 0, null);
        Assert.False(facOnOcean.IsValid);

        // 5. Subterranean Facility: requires land & supports custom depth
        var subFacOnLand = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.SubterraneanFacility, landPoint.Value, 0, 250);
        Assert.True(subFacOnLand.IsValid, subFacOnLand.Reason);
        Assert.Equal(250, subFacOnLand.DepthMetres);
        Assert.True(subFacOnLand.SpatialRegion!.TopHeightKm < facOnLand.SpatialRegion!.BottomHeightKm);
        var subFacOnOcean = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.SubterraneanFacility, deepOceanPoint.Value, 0, 250);
        Assert.False(subFacOnOcean.IsValid);
        var subFacBadDepth = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.SubterraneanFacility, landPoint.Value, 0, 2);
        Assert.False(subFacBadDepth.IsValid);
    }

    [Fact]
    public void SpatialIndexDistinguishes2dPlotOverlapFrom3dVolumeOverlapAndSupportsDetectionQueries()
    {
        var shape = new BodyReferenceShape(6_378.137, 6_356.752, ReferenceSurfaceKind.SolidSurface, DatumId: "test-wgs84");
        var radiusKm = Math.Sqrt(shape.EquatorialRadiusKm * shape.PolarRadiusKm);
        var site = new GeodeticPosition(double.DegreesToRadians(34.5), double.DegreesToRadians(-118.2), 0.4);

        var surfaceFacilityRegion = PlanetarySpatialIndex.RegionForEntity(
            shape, PlanetaryEntityKind.SurfaceFacility, site, 0,
            PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.SurfaceFacility).DefaultDimensions);

        // Tank company placed 50 m east of facility center -> overlaps BOTH 2D and 3D!
        var dLonRad = (50.0 / 1000.0) / (radiusKm * Math.Cos(site.LatitudeRadians));
        var tankSite = site with { LongitudeRadians = site.LongitudeRadians + dLonRad };
        var tankRegion = PlanetarySpatialIndex.RegionForEntity(
            shape, PlanetaryEntityKind.TankCompany, tankSite, Math.PI / 4,
            PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.TankCompany).DefaultDimensions);

        // Subterranean facility 150 m directly beneath the surface facility -> 2D overlap ONLY (no 3D collision!)
        var subSite = site with { HeightKm = site.HeightKm - 0.150 - 0.014 };
        var subFacilityRegion = PlanetarySpatialIndex.RegionForEntity(
            shape, PlanetaryEntityKind.SubterraneanFacility, subSite, 0,
            PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.SubterraneanFacility).DefaultDimensions, 150);

        Assert.True(PlanetarySpatialIndex.Intersects2d(surfaceFacilityRegion, tankRegion, radiusKm));
        Assert.True(PlanetarySpatialIndex.Intersects3d(surfaceFacilityRegion, tankRegion, radiusKm));

        Assert.True(PlanetarySpatialIndex.Intersects2d(surfaceFacilityRegion, subFacilityRegion, radiusKm));
        Assert.False(PlanetarySpatialIndex.Intersects3d(surfaceFacilityRegion, subFacilityRegion, radiusKm));

        var entries = new PlanetarySpatialEntry[]
        {
            new("fac-1", PlanetaryEntityKind.SurfaceFacility, surfaceFacilityRegion),
            new("tank-1", PlanetaryEntityKind.TankCompany, tankRegion),
            new("subfac-1", PlanetaryEntityKind.SubterraneanFacility, subFacilityRegion),
        };

        var (o2d, o3d) = PlanetarySpatialIndex.FindOverlaps(entries, radiusKm, surfaceFacilityRegion, excludeEntityId: "fac-1");
        Assert.Contains("tank-1", o2d);
        Assert.Contains("subfac-1", o2d);
        Assert.Contains("tank-1", o3d);
        Assert.DoesNotContain("subfac-1", o3d);

        // Point query with vertical filter distinguishes surface vs subterranean entity at the exact same lat/lon
        var hits2d = PlanetarySpatialIndex.QueryPoint(entries, radiusKm, site, checkVertical: false);
        Assert.Equal(3, hits2d.Length);
        var hitsSurface3d = PlanetarySpatialIndex.QueryPoint(entries, radiusKm, site with { HeightKm = site.HeightKm + 0.002 }, checkVertical: true);
        Assert.Contains(hitsSurface3d, e => e.EntityId == "fac-1");
        Assert.DoesNotContain(hitsSurface3d, e => e.EntityId == "subfac-1");

        var radiusHits = PlanetarySpatialIndex.QueryRadiusKm(entries, radiusKm, site, radiusKm: 1.0, minHeightKm: site.HeightKm - 0.25, maxHeightKm: site.HeightKm - 0.05);
        Assert.Single(radiusHits);
        Assert.Equal("subfac-1", radiusHits[0].EntityId);
    }

    [Fact]
    public void CryoHydrocarbonOceanAllowsNavalShipAndRejectsSubmarineWhileExposingRiversAndResources()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);
        var frozenCat = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 400).Items
            .Where(s => !s.IsAuthored)
            .Select(builder.Build)
            .First(c => c.Descriptors.Values.Any(d => d.EnvironmentClass == PlanetaryEnvironmentClass.FrozenWorld));
        var baseFrozen = frozenCat.Descriptors.Values.First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.FrozenWorld);

        // Configure a Titan-like dense-atmosphere cryogenic frozen world (94 K, 1.45 bar, high volatiles)
        var desc = baseFrozen with
        {
            EquilibriumTemperatureK = 92,
            EstimatedSurfaceTemperatureK = 94,
            SurfacePressurePa = 146_700,
            VolatileFraction = 0.45,
        };
        var cat = frozenCat with
        {
            Descriptors = frozenCat.Descriptors.SetItem(desc.LocalId, desc),
        };

        var backbone = PlanetaryBackboneBuilder.Build(manifest, desc, BackboneTopologyKind.CubedSphere, 32);
        Assert.True(backbone.OceanFraction > 0.1);
        Assert.True(backbone.VerifyAcyclicDrainage());

        var cache = new PlanetaryBackboneCache();
        var geo = new PlanetaryGeography(cat.Definition.Catalogue.Bodies,
            providers: new GeneratedPlanetaryEnvironmentRegistry(manifest, cat, cache));
        var world = geo.Resolve(desc.LocalId);

        GeodeticPosition? methaneOcean = null;
        for (var i = 0; i < backbone.CellCount; i++)
        {
            var pt = backbone.CellCenterGeodetic(i) with { HeightKm = 0 };
            var env = PlanetaryEnvironment.At(world, pt);
            if (env.Water.Coverage == PlanetaryWaterCoverage.Ocean
                && env.Water.Liquid == PlanetaryLiquid.Methane
                && env.Water.LiquidDepthKm is > 0.1)
            {
                methaneOcean = pt;
                Assert.Equal("hydrocarbon-sea", env.Biome?.BiomeId);
                Assert.NotEmpty(env.Geology.Occurrences);
                break;
            }
        }
        Assert.NotNull(methaneOcean);

        var shipEval = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.NavalShip, methaneOcean.Value, 0, null);
        Assert.True(shipEval.IsValid, shipEval.Reason);
        var subEval = PlanetaryPlacementValidator.Evaluate(world, PlanetaryEntityKind.Submarine, methaneOcean.Value, 0, 80);
        Assert.False(subEval.IsValid);
        Assert.Contains("Water", subEval.Reason);
    }

    [Fact]
    public void SeededCampaignPersistsAndRestoresPlacedPlanetaryEntitiesBackwardCompatibly()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var campaign = SeededCampaign.Create(manifest);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);

        var targetSummary = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 300).Items
            .Where(s => !s.IsAuthored)
            .First(s => builder.Build(s).Descriptors.Values.Any(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial));
        var cat = campaign.InspectSystem(targetSummary);
        var wetDesc = cat.Descriptors.Values.First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial);
        var world = campaign.InspectBodyGeography(targetSummary, wetDesc.LocalId);
        var backbone = campaign.Backbones.GetOrBuild(manifest, wetDesc);

        GeodeticPosition? landPt = null;
        for (var i = 0; i < backbone.CellCount; i++)
        {
            var pt = backbone.CellCenterGeodetic(i) with { HeightKm = 0 };
            if (PlanetaryEnvironment.At(world, pt).Water.Coverage == PlanetaryWaterCoverage.Dry)
            {
                landPt = pt;
                break;
            }
        }
        Assert.NotNull(landPt);

        var tank = campaign.PlacePlanetaryEntity(targetSummary.Id, wetDesc.LocalId, world,
            PlanetaryEntityKind.TankCompany, landPt.Value, 0.4, null, "1st Armored");
        var bunker = campaign.PlacePlanetaryEntity(targetSummary.Id, wetDesc.LocalId, world,
            PlanetaryEntityKind.SubterraneanFacility, landPt.Value, 0.0, 140, "Deep Bunker Alpha");

        var savedBytes = campaign.Save();
        var restored = SeededCampaign.Restore(savedBytes);
        var restoredList = restored.GetPlanetaryEntities(targetSummary.Id, wetDesc.LocalId);
        Assert.Equal(2, restoredList.Length);
        Assert.Contains(restoredList, e => e.Id == tank.Id && e.Kind == PlanetaryEntityKind.TankCompany && e.Label == "1st Armored");
        Assert.Contains(restoredList, e => e.Id == bunker.Id && e.Kind == PlanetaryEntityKind.SubterraneanFacility && e.DepthMetres == 140);

        // Removing one persists cleanly as well
        Assert.True(restored.RemovePlanetaryEntity(targetSummary.Id, wetDesc.LocalId, tank.Id));
        var restored2 = SeededCampaign.Restore(restored.Save());
        Assert.Single(restored2.GetPlanetaryEntities(targetSummary.Id, wetDesc.LocalId));
    }
}
