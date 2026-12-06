using System.Collections.Immutable;
using System.Text.Json;
using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class TerrestrialOperationsTests
{
    private const long TicksPerSecond = 10_000_000L;
    private static readonly UniverseSeed SeedA = new("0123456789abcdef0123456789abcdef");

    private static (
        UniverseManifest Manifest,
        GeneratedSystemCatalogue Catalogue,
        PlanetaryGenerationDescriptor WetDescriptor,
        PlanetaryBackbone Backbone,
        PlanetaryGeography.PlanetaryWorld World,
        GeneratedPlanetaryEnvironmentRegistry Providers) CreateWetWorldFixture()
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
        var providers = new GeneratedPlanetaryEnvironmentRegistry(manifest, wetCat, cache);
        var geo = new PlanetaryGeography(wetCat.Definition.Catalogue.Bodies, providers: providers);
        var world = geo.Resolve(wetDesc.LocalId);
        return (manifest, wetCat, wetDesc, backbone, world, providers);
    }

    private static (GeodeticPosition Land, GeodeticPosition DeepOcean, double OceanDepthM) FindSampleSites(
        PlanetaryBackbone backbone,
        PlanetaryGeography.PlanetaryWorld world)
    {
        GeodeticPosition? land = null;
        GeodeticPosition? ocean = null;
        double oceanDepthM = 0;
        for (var i = 0; i < backbone.CellCount && (land is null || ocean is null); i++)
        {
            var pt = backbone.CellCenterGeodetic(i) with { HeightKm = 0 };
            var env = PlanetaryEnvironment.At(world, pt);
            if (land is null && env.Water.Coverage == PlanetaryWaterCoverage.Dry && env.Surface.EllipsoidHeightKm is > 0.15 and < 2.0)
            {
                var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, PlanetaryMobilityProfile.TankCompanyDefault,
                    PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.TankCompany).DefaultDimensions, pt);
                if (eval.IsTraversable && (eval.SlopeDegrees ?? 0) < 15)
                    land = pt;
            }
            if (ocean is null && env.Water.Coverage == PlanetaryWaterCoverage.Ocean
                && env.Water.Liquid is PlanetaryLiquid.Water or PlanetaryLiquid.Brine
                && env.Water.LiquidDepthKm is > 0.6)
            {
                ocean = pt;
                oceanDepthM = env.Water.LiquidDepthKm.Value * 1000.0;
            }
        }
        Assert.NotNull(land);
        Assert.NotNull(ocean);
        return (land.Value, ocean.Value, oceanDepthM);
    }

    [Fact]
    public void EnvironmentalMobilityEnforcesWorldAgnosticConstraintsAcrossAllDomains()
    {
        var (manifest, _, _, backbone, world, _) = CreateWetWorldFixture();
        var (land, ocean, oceanDepthM) = FindSampleSites(backbone, world);

        // 1. Ground mobility on wet world: valid on dry land, blocked on ocean
        var tankProfile = PlanetaryMobilityProfile.TankCompanyDefault;
        var tankDims = PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.TankCompany).DefaultDimensions;
        var tankLand = PlanetaryEnvironmentalMobility.EvaluateAt(world, tankProfile, tankDims, land);
        Assert.True(tankLand.IsTraversable, tankLand.Reason);
        Assert.True(tankLand.EffectiveMaxSpeedMps > 0);
        Assert.NotNull(tankLand.LocalGravityMps2);
        var tankOcean = PlanetaryEnvironmentalMobility.EvaluateAt(world, tankProfile, tankDims, ocean);
        Assert.False(tankOcean.IsTraversable);

        // 2. Naval ship: valid on ocean, blocked on land
        var shipProfile = PlanetaryMobilityProfile.NavalShipDefault;
        var shipDims = PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.NavalShip).DefaultDimensions;
        var shipOcean = PlanetaryEnvironmentalMobility.EvaluateAt(world, shipProfile, shipDims, ocean);
        Assert.True(shipOcean.IsTraversable, shipOcean.Reason);
        Assert.True(shipOcean.EffectiveMaxSpeedMps > 0);
        var shipLand = PlanetaryEnvironmentalMobility.EvaluateAt(world, shipProfile, shipDims, land);
        Assert.False(shipLand.IsTraversable);

        // 3. Submarine: valid mid-water, blocked below seabed or crush depth
        var subProfile = PlanetaryMobilityProfile.SubmarineDefault;
        var subDims = PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.Submarine).DefaultDimensions;
        var subOk = PlanetaryEnvironmentalMobility.EvaluateAt(world, subProfile, subDims, ocean, depthMetres: 150);
        Assert.True(subOk.IsTraversable, subOk.Reason);
        var subCrush = PlanetaryEnvironmentalMobility.EvaluateAt(world, subProfile, subDims, ocean, depthMetres: subProfile.MaxDepthMetres + 50);
        Assert.False(subCrush.IsTraversable);
        var subSeabed = PlanetaryEnvironmentalMobility.EvaluateAt(world, subProfile, subDims, ocean, depthMetres: Math.Min(subProfile.MaxDepthMetres - 5, oceanDepthM + 200));
        Assert.False(subSeabed.IsTraversable);

        // 4. Atmospheric craft on wet terrestrial world: valid at cruise altitude, blocked below terrain AGL
        var airProfile = PlanetaryMobilityProfile.FixedWingAircraftDefault;
        var airDims = PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.AtmosphericCraft).DefaultDimensions;
        var surfaceKm = (tankLand.SurfaceElevationMetres ?? 0) / 1000.0;
        var airOk = PlanetaryEnvironmentalMobility.EvaluateAt(world, airProfile, airDims, land, altitudeKm: surfaceKm + 5.0);
        Assert.True(airOk.IsTraversable, airOk.Reason);
        Assert.NotNull(airOk.LocalAtmosphereDensityKgPerM3);
        Assert.NotNull(airOk.EffectiveMinAirspeedMps);
        Assert.NotNull(airOk.DynamicCeilingKm);
        var airBelowGround = PlanetaryEnvironmentalMobility.EvaluateAt(world, airProfile, airDims, land, altitudeKm: surfaceKm - 0.5);
        Assert.False(airBelowGround.IsTraversable);

        // 5. Thin atmosphere (authored Sol Mars ~610 Pa) vs Airless (Sol Mercury exosphere):
        // standard fixed-wing rejected on Mars, thin-atmosphere high-lift accepted on Mars, ALL aircraft rejected on Mercury!
        var solGeo = new PlanetaryGeography(SolarSystem.CreateCatalogue().Bodies,
            providers: AuthoredPlanetaryEnvironmentRegistry.Default);
        var marsWorld = solGeo.Resolve("planet-mars");
        var mercuryWorld = solGeo.Resolve("planet-mercury");

        var testPt = new GeodeticPosition(0.1, 0.2, 0);
        var marsSurfaceKm = marsWorld.SampleSurface(testPt).EllipsoidHeightKm ?? 0;
        var stdOnMars = PlanetaryEnvironmentalMobility.EvaluateAt(marsWorld, PlanetaryMobilityProfile.FixedWingAircraftDefault, airDims, testPt, altitudeKm: marsSurfaceKm + 1.5);
        Assert.False(stdOnMars.IsTraversable);
        var thinAtmoOnMars = PlanetaryEnvironmentalMobility.EvaluateAt(marsWorld, PlanetaryMobilityProfile.LowDensityAtmosphericPreset, airDims, testPt, altitudeKm: marsSurfaceKm + 1.5);
        Assert.True(thinAtmoOnMars.IsTraversable, thinAtmoOnMars.Reason);

        var mercurySurfaceKm = mercuryWorld.SampleSurface(testPt).EllipsoidHeightKm ?? 0;
        var thinAtmoOnAirless = PlanetaryEnvironmentalMobility.EvaluateAt(mercuryWorld, PlanetaryMobilityProfile.LowDensityAtmosphericPreset, airDims, testPt, altitudeKm: mercurySurfaceKm + 1.5);
        Assert.False(thinAtmoOnAirless.IsTraversable);

        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);

        // 6. Cryo-hydrocarbon Titan-like sea: Methane-eligible naval ship valid with cryogenic drag modifier, Water-only sub rejected
        var frozenCat = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 400).Items
            .Where(s => !s.IsAuthored)
            .Select(builder.Build)
            .First(c => c.Descriptors.Values.Any(d => d.EnvironmentClass == PlanetaryEnvironmentClass.FrozenWorld));
        var baseFrozen = frozenCat.Descriptors.Values.First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.FrozenWorld);
        var titanDesc = baseFrozen with
        {
            EstimatedSurfaceTemperatureK = 94.0,
            EquilibriumTemperatureK = 92.0,
            SurfacePressurePa = 146_700.0,
            VolatileFraction = 0.45,
        };
        var titanCat = frozenCat with { Descriptors = frozenCat.Descriptors.SetItem(baseFrozen.LocalId, titanDesc) };
        var titanCache = new PlanetaryBackboneCache();
        var titanBackbone = titanCache.GetOrBuild(manifest, titanDesc);
        var titanWorld = new PlanetaryGeography(titanCat.Definition.Catalogue.Bodies,
            providers: new GeneratedPlanetaryEnvironmentRegistry(manifest, titanCat, titanCache)).Resolve(baseFrozen.LocalId);

        GeodeticPosition? cryoSea = null;
        for (var i = 0; i < titanBackbone.CellCount && cryoSea is null; i++)
        {
            var pt = titanBackbone.CellCenterGeodetic(i) with { HeightKm = 0 };
            var env = PlanetaryEnvironment.At(titanWorld, pt);
            if (env.Water.Coverage == PlanetaryWaterCoverage.Ocean
                && env.Water.Liquid is PlanetaryLiquid.Methane or PlanetaryLiquid.Ethane
                && env.Water.LiquidDepthKm is > 0.2)
            {
                cryoSea = pt;
            }
        }
        Assert.NotNull(cryoSea);
        var cryoShip = PlanetaryEnvironmentalMobility.EvaluateAt(titanWorld, shipProfile, shipDims, cryoSea.Value);
        Assert.True(cryoShip.IsTraversable, cryoShip.Reason);
        Assert.Contains(cryoShip.Modifiers, m => m.Factor.Contains("Fluid", StringComparison.OrdinalIgnoreCase));
        var waterOnlySub = PlanetaryEnvironmentalMobility.EvaluateAt(titanWorld, subProfile, subDims, cryoSea.Value, depthMetres: 80);
        Assert.False(waterOnlySub.IsTraversable);
    }

    [Fact]
    public void ManualRoutingStrictlyRejectsBarriersWhileAutoRoutingDetoursAndRespectsAntimeridian()
    {
        var (_, _, _, backbone, world, _) = CreateWetWorldFixture();
        var (land, ocean, _) = FindSampleSites(backbone, world);

        var tankProfile = PlanetaryMobilityProfile.TankCompanyDefault;
        var tankDims = PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.TankCompany).DefaultDimensions;

        var manualAcrossWater = PlanetaryRouting.PlanRoute(
            world, tankProfile, tankDims, land,
            [new PlanetaryWaypoint("wp-1", double.RadiansToDegrees(ocean.LatitudeRadians), double.RadiansToDegrees(ocean.LongitudeRadians), true, SpeedMps: 12)],
            PlanetaryRouteMode.Manual,
            defaultDepthMetres: 0,
            defaultAltitudeKm: null);
        Assert.False(manualAcrossWater.IsValid);
        Assert.NotNull(manualAcrossWater.BlockingLatitudeDegrees);
        Assert.NotNull(manualAcrossWater.BlockingLongitudeDegrees);
        // Manual route must NEVER silently inject generated bypass waypoints
        Assert.All(manualAcrossWater.Waypoints, w => Assert.True(w.IsUserWaypoint));

        // Test Auto routing between two dry land points on the same landmass (~80-260 km apart)
        GeodeticPosition? landDest = null;
        var radiusKm = world.Shape!.EquatorialRadiusKm;
        for (var i = 0; i < backbone.CellCount; i++)
        {
            var candidate = backbone.CellCenterGeodetic(i) with { HeightKm = 0 };
            var dist = PlanetaryGeodesics.GreatCircleDistanceKm(land, candidate, radiusKm);
            if (dist is < 80 or > 260) continue;
            var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, tankProfile, tankDims, candidate);
            if (eval.IsTraversable && (eval.SlopeDegrees ?? 0) < 18)
            {
                var plan = PlanetaryRouting.PlanRoute(
                    world, tankProfile, tankDims, land,
                    [new PlanetaryWaypoint("wp-dest", double.RadiansToDegrees(candidate.LatitudeRadians), double.RadiansToDegrees(candidate.LongitudeRadians), true, SpeedMps: 12)],
                    PlanetaryRouteMode.Auto,
                    defaultDepthMetres: 0,
                    defaultAltitudeKm: null);
                if (plan.IsValid)
                {
                    landDest = candidate;
                    Assert.True(plan.TotalDistanceKm >= dist * 0.99);
                    Assert.True(plan.TotalDurationSeconds > 0);
                    Assert.Contains(plan.Waypoints, w => w.IsUserWaypoint);
                    break;
                }
            }
        }
        Assert.NotNull(landDest);

        // Antimeridian & near-pole geodesic invariance test (using atmospheric craft flying over ±180° and 87°N)
        var airProfile = PlanetaryMobilityProfile.FixedWingAircraftDefault;
        var airDims = PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.AtmosphericCraft).DefaultDimensions;
        var eastOfSeam = new GeodeticPosition(double.DegreesToRadians(20), double.DegreesToRadians(178.5), 8.0);
        var westOfSeamWp = new PlanetaryWaypoint("wp-seam", 20.0, -178.5, true, SpeedMps: 210, AltitudeKm: 8.0);
        var seamPlan = PlanetaryRouting.PlanRoute(world, airProfile, airDims, eastOfSeam, [westOfSeamWp],
            PlanetaryRouteMode.Manual, defaultDepthMetres: 0, defaultAltitudeKm: 8.0);
        Assert.True(seamPlan.IsValid, seamPlan.Reason);
        var expectedSeamDistKm = PlanetaryGeodesics.GreatCircleDistanceKm(eastOfSeam,
            new GeodeticPosition(double.DegreesToRadians(20), double.DegreesToRadians(-178.5), 8.0), radiusKm);
        Assert.InRange(seamPlan.TotalDistanceKm, expectedSeamDistKm * 0.98, expectedSeamDistKm * 1.02);
        Assert.True(seamPlan.TotalDistanceKm < 600);

        var nearNorthPole = new GeodeticPosition(double.DegreesToRadians(87.0), double.DegreesToRadians(10.0), 8.0);
        var acrossPoleWp = new PlanetaryWaypoint("wp-pole", 87.0, -170.0, true, SpeedMps: 210, AltitudeKm: 8.0);
        var polePlan = PlanetaryRouting.PlanRoute(world, airProfile, airDims, nearNorthPole, [acrossPoleWp],
            PlanetaryRouteMode.Manual, defaultDepthMetres: 0, defaultAltitudeKm: 8.0);
        Assert.True(polePlan.IsValid, polePlan.Reason);
        Assert.True(polePlan.TotalDistanceKm < 1000);
    }

    [Fact]
    public void DirectHeadingStopsSafelyAtCoastlineAndMidCourseControlsWorkAcrossLargeAndSmallSteps()
    {
        var (manifest, wetCat, wetDesc, backbone, world, _) = CreateWetWorldFixture();
        var (_, ocean, _) = FindSampleSites(backbone, world);
        var radiusKm = world.Shape!.EquatorialRadiusKm;

        GeodeticPosition? coastalLand = null;
        double headingToWaterRad = 0;
        for (var i = 0; i < backbone.CellCount && coastalLand is null; i++)
        {
            var pt = backbone.CellCenterGeodetic(i) with { HeightKm = 0 };
            var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, PlanetaryMobilityProfile.TankCompanyDefault,
                PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.TankCompany).DefaultDimensions, pt);
            if (!eval.IsTraversable) continue;
            // Probe 8 compass directions at 35 km for an ocean coastline
            for (var d = 0; d < 8; d++)
            {
                var brg = d * (Math.PI / 4.0);
                var probe = PlanetaryGeodesics.DestinationPoint(pt, brg, 35.0, radiusKm);
                var envProbe = PlanetaryEnvironment.At(world, probe);
                if (envProbe.Water.Coverage == PlanetaryWaterCoverage.Ocean)
                {
                    coastalLand = pt;
                    headingToWaterRad = brg;
                    break;
                }
            }
        }
        Assert.NotNull(coastalLand);

        var campaign = SeededCampaign.Create(manifest);
        var placed = campaign.PlacePlanetaryEntity(wetCat.Definition.Id, wetDesc.LocalId, world,
            PlanetaryEntityKind.TankCompany, coastalLand.Value, headingToWaterRad, label: "1st Armored");

        // Order direct heading straight toward the ocean
        var ordered = campaign.IssuePlanetaryDirectOrder(wetCat.Definition.Id, wetDesc.LocalId, placed.Id, world,
            double.RadiansToDegrees(headingToWaterRad), orderedSpeedMps: 15.0);
        Assert.Equal(PlanetaryOperationalState.MovingDirect, ordered.OperationalState);
        Assert.NotNull(ordered.DirectOrder);
        Assert.NotNull(ordered.DirectOrder!.ObstacleTicks);

        // Advance past obstacle in ONE large jump (8 hours) — tank MUST halt on valid land, NEVER tunnel into ocean!
        var bigJumpTicks = campaign.AtTicks + 8L * 3600L * TicksPerSecond;
        campaign.AdvanceTo(bigJumpTicks);

        var afterJump = Assert.Single(campaign.GetPlanetaryEntities(wetCat.Definition.Id, wetDesc.LocalId));
        Assert.Equal(PlanetaryOperationalState.Blocked, afterJump.OperationalState);
        Assert.Equal(0, afterJump.CurrentSpeedMps);
        var finalEval = PlanetaryEnvironmentalMobility.EvaluateAt(world, afterJump.EffectiveMobility, afterJump.Dimensions, afterJump.Location);
        Assert.True(finalEval.IsTraversable, $"Tank tunneled onto invalid terrain: {finalEval.Reason}");
        Assert.Contains(campaign.ExportCheckpoint().Events, e => e.Kind == "terrestrial-obstruction" && e.Id.SpacecraftId == placed.Id);

        // Test aircraft mid-course altitude/speed edit + fixed-wing loiter orbit
        var fixedWing = campaign.PlacePlanetaryEntity(wetCat.Definition.Id, wetDesc.LocalId, world,
            PlanetaryEntityKind.AtmosphericCraft, coastalLand.Value with { HeightKm = 5.0 }, 0,
            altitudeKm: 5.0, label: "Eagle-1", mobilityProfile: PlanetaryMobilityProfile.FixedWingAircraftDefault);
        var airDest = PlanetaryGeodesics.DestinationPoint(coastalLand.Value, 1.0, 220.0, radiusKm);
        campaign.IssuePlanetaryRouteOrder(wetCat.Definition.Id, wetDesc.LocalId, fixedWing.Id, world,
            [new PlanetaryWaypoint("wp-air", double.RadiansToDegrees(airDest.LatitudeRadians), double.RadiansToDegrees(airDest.LongitudeRadians), true, AltitudeKm: 5.0)],
            PlanetaryRouteMode.Manual, orderedSpeedMps: 200.0, targetAltitudeKm: 5.0);

        campaign.AdvanceTo(campaign.AtTicks + 200L * TicksPerSecond);
        var midBefore = campaign.GetPlanetaryEntities(wetCat.Definition.Id, wetDesc.LocalId).Single(e => e.Id == fixedWing.Id);
        var midPosBefore = midBefore.Location;
        var updated = campaign.UpdatePlanetaryEntityControls(wetCat.Definition.Id, wetDesc.LocalId, fixedWing.Id, world,
            orderedSpeedMps: 260.0, targetAltitudeKm: 8.0);
        Assert.True(PlanetaryGeodesics.GreatCircleDistanceKm(midPosBefore, updated.Location, radiusKm) < 0.01);
        Assert.Equal(PlanetaryOperationalState.FollowingRoute, updated.OperationalState);
        Assert.NotNull(updated.VerticalTransition);

        campaign.AdvanceTo(campaign.AtTicks + 7200L * TicksPerSecond);
        var arrivedAir = campaign.GetPlanetaryEntities(wetCat.Definition.Id, wetDesc.LocalId).Single(e => e.Id == fixedWing.Id);
        Assert.Equal(PlanetaryOperationalState.Loitering, arrivedAir.OperationalState);
        Assert.True(arrivedAir.CurrentSpeedMps >= arrivedAir.EffectiveMobility.MinAirspeedMps * 0.99);
        Assert.InRange(arrivedAir.Location.HeightKm, 7.9, 8.1);
        Assert.Contains(campaign.ExportCheckpoint().Events, e => e.Kind == "terrestrial-arrival" && e.Id.SpacecraftId == fixedWing.Id);
    }

    [Fact]
    public void LargeJumpMatchesSmallStepsCausallyAndCheckpointRestoresOrdersAndSpatialTree()
    {
        var (manifest, wetCat, wetDesc, backbone, world, _) = CreateWetWorldFixture();
        var (land, ocean, _) = FindSampleSites(backbone, world);
        var radiusKm = world.Shape!.EquatorialRadiusKm;

        var campBig = SeededCampaign.Create(manifest, CampaignInterruption.Continue);
        var campSmall = SeededCampaign.Create(manifest, CampaignInterruption.Continue);
        var campInterrupt = SeededCampaign.Create(manifest, CampaignInterruption.PauseOnArrival);

        var airDest1 = PlanetaryGeodesics.DestinationPoint(land, 0.7, 180.0, radiusKm);
        var airDest2 = PlanetaryGeodesics.DestinationPoint(airDest1, 1.4, 150.0, radiusKm);
        ImmutableArray<PlanetaryWaypoint> waypoints =
        [
            new("wp-1", double.RadiansToDegrees(airDest1.LatitudeRadians), double.RadiansToDegrees(airDest1.LongitudeRadians), true, SpeedMps: 190, AltitudeKm: 6.0),
            new("wp-2", double.RadiansToDegrees(airDest2.LatitudeRadians), double.RadiansToDegrees(airDest2.LongitudeRadians), true, SpeedMps: 230, AltitudeKm: 8.5),
        ];

        var airBig = campBig.PlacePlanetaryEntity(wetCat.Definition.Id, wetDesc.LocalId, world,
            PlanetaryEntityKind.AtmosphericCraft, land with { HeightKm = 6.0 }, 0, altitudeKm: 6.0, label: "Scout-1",
            notifications: new PlanetaryNotificationPreferences(InterruptOnArrival: true, InterruptOnWaypoint: true, InterruptOnObstruction: true, InterruptOnVerticalComplete: true));
        var airSmall = campSmall.PlacePlanetaryEntity(wetCat.Definition.Id, wetDesc.LocalId, world,
            PlanetaryEntityKind.AtmosphericCraft, land with { HeightKm = 6.0 }, 0, altitudeKm: 6.0, label: "Scout-1",
            notifications: new PlanetaryNotificationPreferences(InterruptOnArrival: true, InterruptOnWaypoint: true, InterruptOnObstruction: true, InterruptOnVerticalComplete: true));
        var airInterrupt = campInterrupt.PlacePlanetaryEntity(wetCat.Definition.Id, wetDesc.LocalId, world,
            PlanetaryEntityKind.AtmosphericCraft, land with { HeightKm = 6.0 }, 0, altitudeKm: 6.0, label: "Scout-Int",
            notifications: new PlanetaryNotificationPreferences(InterruptOnArrival: true, InterruptOnWaypoint: true, InterruptOnObstruction: true, InterruptOnVerticalComplete: false));

        campBig.IssuePlanetaryRouteOrder(wetCat.Definition.Id, wetDesc.LocalId, airBig.Id, world, waypoints, PlanetaryRouteMode.Manual, 190, targetAltitudeKm: 6.0);
        campSmall.IssuePlanetaryRouteOrder(wetCat.Definition.Id, wetDesc.LocalId, airSmall.Id, world, waypoints, PlanetaryRouteMode.Manual, 190, targetAltitudeKm: 6.0);
        campInterrupt.IssuePlanetaryRouteOrder(wetCat.Definition.Id, wetDesc.LocalId, airInterrupt.Id, world, waypoints, PlanetaryRouteMode.Manual, 190, targetAltitudeKm: 6.0);

        // With PauseOnArrival + InterruptOnWaypoint=true, a 1-hour advance MUST pause early at Waypoint 1!
        var interruptAdvance = campInterrupt.AdvanceTo(campInterrupt.AtTicks + 3600L * TicksPerSecond);
        Assert.True(interruptAdvance.AtTicks < 3600L * TicksPerSecond);
        Assert.Contains(interruptAdvance.Events, e => e.Kind == "terrestrial-waypoint");

        var subBig = campBig.PlacePlanetaryEntity(wetCat.Definition.Id, wetDesc.LocalId, world,
            PlanetaryEntityKind.Submarine, ocean, 0.5, depthMetres: 80, label: "SSN-1");
        var subSmall = campSmall.PlacePlanetaryEntity(wetCat.Definition.Id, wetDesc.LocalId, world,
            PlanetaryEntityKind.Submarine, ocean, 0.5, depthMetres: 80, label: "SSN-1");
        campBig.UpdatePlanetaryEntityControls(wetCat.Definition.Id, wetDesc.LocalId, subBig.Id, world, targetDepthMetres: 240);
        campSmall.UpdatePlanetaryEntityControls(wetCat.Definition.Id, wetDesc.LocalId, subSmall.Id, world, targetDepthMetres: 240);

        var startTicks = campBig.AtTicks;
        const long totalSeconds = 3600;
        campBig.AdvanceTo(startTicks + totalSeconds * TicksPerSecond);

        const int steps = 24;
        var stepTicks = (totalSeconds / steps) * TicksPerSecond;
        for (var i = 0; i < steps / 2; i++)
            campSmall.AdvanceTo(campSmall.AtTicks + stepTicks);

        var savedBytes = campSmall.Save();
        var restored = SeededCampaign.Restore(savedBytes);

        for (var i = steps / 2; i < steps; i++)
            restored.AdvanceTo(restored.AtTicks + stepTicks);

        var finalAirBig = campBig.GetPlanetaryEntities(wetCat.Definition.Id, wetDesc.LocalId).Single(e => e.Kind == PlanetaryEntityKind.AtmosphericCraft);
        var finalAirRestored = restored.GetPlanetaryEntities(wetCat.Definition.Id, wetDesc.LocalId).Single(e => e.Kind == PlanetaryEntityKind.AtmosphericCraft);
        Assert.Equal(finalAirBig.OperationalState, finalAirRestored.OperationalState);
        Assert.True(PlanetaryGeodesics.GreatCircleDistanceKm(finalAirBig.Location, finalAirRestored.Location, radiusKm) < 0.05);
        Assert.InRange(Math.Abs(finalAirBig.Location.HeightKm - finalAirRestored.Location.HeightKm), 0, 0.02);

        var finalSubBig = campBig.GetPlanetaryEntities(wetCat.Definition.Id, wetDesc.LocalId).Single(e => e.Kind == PlanetaryEntityKind.Submarine);
        var finalSubRestored = restored.GetPlanetaryEntities(wetCat.Definition.Id, wetDesc.LocalId).Single(e => e.Kind == PlanetaryEntityKind.Submarine);
        Assert.InRange(Math.Abs(finalSubBig.DepthMetres - finalSubRestored.DepthMetres), 0, 0.1);
        Assert.InRange(finalSubRestored.DepthMetres, 239.9, 240.1);

        // Verify PlanetarySpatialTree was incrementally updated & restored at the final aircraft position!
        var hits = restored.QueryPlanetaryRadiusKm(wetCat.Definition.Id, wetDesc.LocalId, world.Shape, finalAirRestored.Location, radiusKm: 5.0);
        Assert.Contains(hits, h => h.EntityId == finalAirRestored.Id);

        // Verify legacy v1 ScopedPlanetaryEntityRecord JSON without new operational properties deserializes cleanly
        var legacyJson = """
        {
          "Id": "legacy-tank-1",
          "SystemId": "generated/0_0_0/s0",
          "BodyId": "body-1",
          "Kind": 3,
          "Label": "Legacy Armor",
          "Location": { "LatitudeRadians": 0.1, "LongitudeRadians": 0.2, "HeightKm": 0.5 },
          "HeadingRadians": 0.0,
          "DepthMetres": 0.0,
          "Dimensions": { "LengthMetres": 260, "WidthMetres": 180, "HeightMetres": 4 },
          "PlacedAtTicks": 0
        }
        """;
        var legacyRecord = JsonSerializer.Deserialize<ScopedPlanetaryEntityRecord>(legacyJson)!;
        Assert.Equal("legacy-tank-1", legacyRecord.Id);
        Assert.Equal(14, legacyRecord.EffectiveQuantity);
        Assert.Equal(PlanetaryOperationalState.Stationary, legacyRecord.OperationalState);
        Assert.NotNull(legacyRecord.EffectiveMobility);
        Assert.NotNull(legacyRecord.EffectiveNotifications);
    }
}
