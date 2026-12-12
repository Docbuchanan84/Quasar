using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Quasar.Server;

namespace Quasar.Simulation.Tests;

public sealed class SolSurfaceParityTests : IDisposable
{
    private static readonly UniverseSeed SeedA = new("0123456789abcdef0123456789abcdef");
    private readonly string tempRoot = Directory.CreateTempSubdirectory("quasar-sol-parity-").FullName;

    [Fact]
    public void AllFortySolBodiesHaveExplicitParityTiersHonestProvenanceAndZeroSeamErrors()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var solSummary = GalacticSectorRegistry.AuthoredSol;
        var solCat = campaign.InspectSystem(solSummary);

        Assert.Equal(40, solCat.Definition.Catalogue.Bodies.Count);
        Assert.Equal(30, solCat.Descriptors.Count); // 4 inner planets + 22 solid moons/dwarfs/asteroids + 4 giant planets

        var solidCount = 0;
        var fallbackCount = 0;
        var giantCount = 0;
        var smallAnchorCount = 0;
        var nonSurfaceCount = 0;

        foreach (var body in solCat.Definition.Catalogue.Bodies.Values)
        {
            var tier = SolBodyDescriptorCatalog.ClassifyTier(body.Id);
            var world = campaign.InspectBodyGeography(solSummary, body.Id, surveyPacks: null);
            var desc = world.Describe();

            switch (tier)
            {
                case SolSurfaceParityTier.SurveyPackWithBackboneFallback:
                    fallbackCount++;
                    Assert.True(desc.HasTerrain, $"Expected fallback terrain on {body.Id}");
                    Assert.NotNull(desc.Status);
                    Assert.Contains("Deterministic fallback terrain", desc.Status, StringComparison.OrdinalIgnoreCase);
                    Assert.True(world.Shape!.SupportsGeodeticCoordinates());
                    Assert.Equal(ReferenceSurfaceKind.SolidSurface, world.Shape.Kind);
                    AssertZeroPoleAndAntimeridianSeamError(world);
                    // Fallback must never claim SurveyDerived evidence when no survey pack is installed.
                    Assert.NotEqual(GeographyEvidence.SurveyDerived, world.SampleSurface(new(0.1, 0.2, 0)).Evidence);
                    break;

                case SolSurfaceParityTier.BackboneSolidSurface:
                    solidCount++;
                    Assert.True(desc.HasTerrain, $"Expected supplemented terrain on {body.Id}");
                    Assert.NotNull(desc.Status);
                    Assert.True(world.Shape!.SupportsGeodeticCoordinates());
                    Assert.Equal(ReferenceSurfaceKind.SolidSurface, world.Shape.Kind);
                    AssertZeroPoleAndAntimeridianSeamError(world);
                    Assert.NotEqual(GeographyEvidence.SurveyDerived, world.SampleSurface(new(0.1, 0.2, 0)).Evidence);
                    break;

                case SolSurfaceParityTier.PressureLevelAtmosphere:
                    giantCount++;
                    Assert.False(desc.HasTerrain);
                    Assert.Equal(ReferenceSurfaceKind.AtmosphericPressureLevel, world.Shape!.Kind);
                    var giantEnv = PlanetaryEnvironment.At(world, new(0, 0, 0));
                    Assert.Equal(GeographyEvidence.NotApplicable, giantEnv.Surface.Evidence);
                    Assert.Equal(100_000, giantEnv.Atmosphere.PressurePa!.Value, 6);
                    break;

                case SolSurfaceParityTier.SmallBodyAnchor:
                    smallAnchorCount++;
                    Assert.False(desc.HasTerrain);
                    Assert.Contains("SmallBodyAnchor", desc.Status ?? string.Empty, StringComparison.Ordinal);
                    break;

                case SolSurfaceParityTier.NonSurface:
                    nonSurfaceCount++;
                    Assert.False(desc.HasTerrain);
                    Assert.False(string.IsNullOrWhiteSpace(desc.Status));
                    break;
            }
        }

        Assert.Equal(5, fallbackCount);
        Assert.Equal(21, solidCount);
        Assert.Equal(4, giantCount);
        Assert.Equal(7, smallAnchorCount);
        Assert.Equal(3, nonSurfaceCount);
    }

    [Fact]
    public void LunaAndGeneratedAirlessRockyWorldShareIdenticalGeographyPlacementRoutingAndPersistence()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var campaign = SeededCampaign.Create(manifest);
        var solSummary = GalacticSectorRegistry.AuthoredSol;

        var lunaWorld = campaign.InspectBodyGeography(solSummary, "moon-moon", surveyPacks: null);
        Assert.True(lunaWorld.Describe().HasTerrain);
        Assert.Equal("sol-luna-iau2015", lunaWorld.Describe().VerticalDatum);

        // Verify tile generation, point sampling, and geology/atmosphere parity on Luna.
        using var localGeo = new PlanetaryLocalGeographyService();
        var lunaTile = localGeo.SampleTile(lunaWorld, level: 0, x: 0, y: 0);
        Assert.Equal(33, lunaTile.Side);
        Assert.Contains(lunaTile.HeightsMetres, h => h.HasValue);

        var origin = FindTraversableLandPoint(lunaWorld, PlanetaryMobilityProfile.TankCompanyDefault, 0.1, 0.2);
        var env = PlanetaryEnvironment.At(lunaWorld, origin);
        Assert.Equal(PlanetaryWaterCoverage.Dry, env.Water.Coverage);
        Assert.Equal(GeographyEvidence.NotApplicable, env.Atmosphere.Evidence); // Exosphere -> no aircraft lift
        Assert.NotNull(env.Geology.SurfaceUnit);

        // Aircraft must be rejected on airless Luna; surface facility, subterranean facility, and rover/tank succeed.
        var airEval = campaign.ValidatePlanetaryPlacement(solSummary.Id, "moon-moon", lunaWorld,
            PlanetaryEntityKind.AtmosphericCraft, origin, 0, null, null, null, 2.0);
        Assert.False(airEval.IsValid);

        var facility = campaign.PlacePlanetaryEntity(solSummary.Id, "moon-moon", lunaWorld,
            PlanetaryEntityKind.SurfaceFacility, origin, 0, null, "Lunar Base Alpha");
        var subFacility = campaign.PlacePlanetaryEntity(solSummary.Id, "moon-moon", lunaWorld,
            PlanetaryEntityKind.SubterraneanFacility, origin, 0, depthMetres: 120, "Lunar Subsurface Vault");
        var rover = campaign.PlacePlanetaryEntity(solSummary.Id, "moon-moon", lunaWorld,
            PlanetaryEntityKind.TankCompany, origin, 0, null, "Lunar Survey Rover");

        // Verify 2D overlap vs 3D separation between surface and subterranean facilities on Luna.
        var (ov2d, ov3d) = campaign.FindPlanetaryOverlaps(solSummary.Id, "moon-moon", lunaWorld.Shape,
            PlanetaryOperationsEngine.SampleEntity(subFacility, lunaWorld, 0).SpatialRegion, subFacility.Id);
        Assert.Contains(facility.Id, ov2d);
        Assert.DoesNotContain(facility.Id, ov3d);

        // Plan Auto A* route on Luna and advance clock causally to arrival.
        var dest = FindTraversableLandPoint(lunaWorld, PlanetaryMobilityProfile.TankCompanyDefault,
            double.RadiansToDegrees(origin.LatitudeRadians) + 0.35,
            double.RadiansToDegrees(origin.LongitudeRadians) + 0.35);
        var (ordered, routePlan) = campaign.IssuePlanetaryRouteOrder(
            solSummary.Id, "moon-moon", rover.Id, lunaWorld,
            [new("wp-luna-1", double.RadiansToDegrees(dest.LatitudeRadians), double.RadiansToDegrees(dest.LongitudeRadians), true)],
            PlanetaryRouteMode.Auto, orderedSpeedMps: 10.0, null, null);
        Assert.True(routePlan.IsValid);
        Assert.Equal(PlanetaryOperationalState.FollowingRoute, ordered.OperationalState);

        var advance = campaign.AdvanceTo(TimeSpan.FromHours(6).Ticks);
        Assert.Contains(advance.Events, e => e.Kind == "terrestrial-arrival" && e.Id.SpacecraftId == rover.Id);

        // Persist and restore through SeededCampaignCheckpoint to confirm stable Luna site identity & coordinates.
        var checkpoint = campaign.ExportCheckpoint();
        var restored = SeededCampaign.RestoreCheckpoint(checkpoint);
        var restoredEntities = restored.GetPlanetaryEntities(solSummary.Id, "moon-moon");
        Assert.Equal(3, restoredEntities.Length);
        var restoredRover = restoredEntities.Single(e => e.Id == rover.Id);
        var lunaWorldReloaded = restored.InspectBodyGeography(solSummary, "moon-moon", surveyPacks: null);
        var origPt = PlanetaryOperationsEngine.SampleEntity(
            campaign.GetPlanetaryEntities(solSummary.Id, "moon-moon").Single(e => e.Id == rover.Id),
            lunaWorld, campaign.AtTicks).Location;
        var reloadPt = PlanetaryOperationsEngine.SampleEntity(restoredRover, lunaWorldReloaded, restored.AtTicks).Location;
        Assert.Equal(origPt.LatitudeRadians, reloadPt.LatitudeRadians, 10);
        Assert.Equal(origPt.LongitudeRadians, reloadPt.LongitudeRadians, 10);
        Assert.Equal(origPt.HeightKm, reloadPt.HeightKm, 10);

        // Confirm parity against a procedurally generated AirlessRocky body using the exact same queries & placement rules.
        var genSummary = campaign.Sectors.FindInSphere(new(default, campaign.Sectors.GenerationRadiusParsecs), limit: 300).Items
            .Where(s => !s.IsAuthored)
            .First(s => campaign.InspectSystem(s).Descriptors.Values.Any(d => d.EnvironmentClass == PlanetaryEnvironmentClass.AirlessRocky));
        var genDesc = campaign.InspectSystem(genSummary).Descriptors.Values
            .First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.AirlessRocky);
        var genWorld = campaign.InspectBodyGeography(genSummary, genDesc.LocalId);
        Assert.True(genWorld.Describe().HasTerrain);
        var genPt = FindTraversableLandPoint(genWorld, PlanetaryMobilityProfile.TankCompanyDefault, 0.1, 0.2);
        var genFacEval = campaign.ValidatePlanetaryPlacement(genSummary.Id, genDesc.LocalId, genWorld,
            PlanetaryEntityKind.SurfaceFacility, genPt, 0, null);
        var genAirEval = campaign.ValidatePlanetaryPlacement(genSummary.Id, genDesc.LocalId, genWorld,
            PlanetaryEntityKind.AtmosphericCraft, genPt, 0, null, null, null, 2.0);
        Assert.True(genFacEval.IsValid);
        Assert.False(genAirEval.IsValid);
    }

    [Fact]
    public void TitanTriaxialAxesPreservedWithMeanDatumEnablingMethaneSeasAndAtmosphericFlight()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var solSummary = GalacticSectorRegistry.AuthoredSol;
        var solCat = campaign.InspectSystem(solSummary);

        // Measured triaxial radii are preserved while mean-ellipsoid MappingEquatorialRadiusKm enables geodetics.
        var titanBody = solCat.Definition.Catalogue.Bodies["moon-titan"];
        var shape = titanBody.Physical!.Shape!.Observation!.Value;
        Assert.Equal(2575.15, shape.EquatorialRadiusKm);
        Assert.Equal(2574.78, shape.IntermediateRadiusKm);
        Assert.Equal(2574.47, shape.PolarRadiusKm);
        Assert.NotNull(shape.MappingEquatorialRadiusKm);
        Assert.True(shape.SupportsGeodeticCoordinates());

        var titanWorld = campaign.InspectBodyGeography(solSummary, "moon-titan");
        Assert.True(titanWorld.Describe().HasTerrain);

        var titanDesc = solCat.Descriptors["moon-titan"];
        var backbone = campaign.Backbones.GetOrBuild(manifest, titanDesc);
        Assert.Equal(PlanetaryLiquid.Methane, backbone.OceanLiquid);

        // Locate both a cryogenic methane sea cell and an ice-crust land cell on Titan.
        GeodeticPosition? methaneSea = null;
        GeodeticPosition? iceLand = null;
        for (var i = 0; i < backbone.CellCount && (methaneSea is null || iceLand is null); i++)
        {
            var pt = backbone.CellCenterGeodetic(i) with { HeightKm = 0 };
            var env = PlanetaryEnvironment.At(titanWorld, pt);
            if (methaneSea is null && env.Water.Coverage == PlanetaryWaterCoverage.Ocean
                && env.Water.Liquid == PlanetaryLiquid.Methane && env.Water.LiquidDepthKm is > 0.1)
                methaneSea = pt;
            if (iceLand is null && env.Water.Coverage is PlanetaryWaterCoverage.GroundedIce or PlanetaryWaterCoverage.Dry)
                iceLand = pt;
        }
        Assert.NotNull(methaneSea);
        Assert.NotNull(iceLand);

        // Titan supports NavalShip in methane seas, dense-atmosphere AtmosphericCraft, and ice-surface facilities.
        var boatEval = campaign.ValidatePlanetaryPlacement(solSummary.Id, "moon-titan", titanWorld,
            PlanetaryEntityKind.NavalShip, methaneSea.Value, 0, null);
        Assert.True(boatEval.IsValid, boatEval.Reason);
        Assert.Equal(PlanetaryLiquid.Methane, boatEval.Liquid);

        var airEval = campaign.ValidatePlanetaryPlacement(solSummary.Id, "moon-titan", titanWorld,
            PlanetaryEntityKind.AtmosphericCraft, iceLand.Value, 0, null, null, null, 4.0);
        Assert.True(airEval.IsValid, airEval.Reason);

        var facEval = campaign.ValidatePlanetaryPlacement(solSummary.Id, "moon-titan", titanWorld,
            PlanetaryEntityKind.SurfaceFacility, iceLand.Value, 0, null);
        Assert.True(facEval.IsValid, facEval.Reason);
    }

    [Fact]
    public void InstalledSurveyPackPreservesSurveyDerivedControlPointsWhileMissingPackActivatesHonestFallback()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var solSummary = GalacticSectorRegistry.AuthoredSol;

        // Without survey packs installed, Mars activates deterministic fallback with authored Sol Mars atmosphere.
        var fallbackMars = campaign.InspectBodyGeography(solSummary, "planet-mars", surveyPacks: null);
        Assert.Equal("sol-fallback/dryterrestrial-backbone-v2", fallbackMars.Recipe.Id);
        Assert.True(fallbackMars.Describe().HasTerrain);
        Assert.Contains("mars-mola16-v1", fallbackMars.Describe().Status ?? string.Empty, StringComparison.Ordinal);
        var fallbackEnv = PlanetaryEnvironment.At(fallbackMars, new(0.1, 0.2, 2.0));
        Assert.NotEqual(GeographyEvidence.SurveyDerived, fallbackEnv.Surface.Evidence);
        Assert.Equal(GeographyEvidence.Modelled, fallbackEnv.Atmosphere.Evidence);

        // With a verified Mars survey pack installed, Sol Mars uses exact authored pack data (SurveyDerived at both coarse and fine sampling).
        using var marsPackDir = new PlanetaryGeographyTests.TestMarsPack();
        var packs = new PlanetarySurveyPacks(marsPackDir.Root);
        var packMars = campaign.InspectBodyGeography(solSummary, "planet-mars", surveyPacks: packs);
        Assert.Equal("authored/sol-mars-v1", packMars.Recipe.Id);
        Assert.True(packMars.Describe().HasTerrain);
        Assert.Equal(GeographyEvidence.SurveyDerived, packMars.SampleSurface(new(0.1, 0.2, 0), displaySpacingKm: 10).Evidence);
        Assert.Equal(GeographyEvidence.SurveyDerived, packMars.SampleSurface(new(0.1, 0.2, 0)).Evidence);
    }

    [Fact]
    public void SurveyedResourcesReplaceSyntheticDiscoveriesButKeepLegacyTargetIdsReadable()
    {
        var campaign = SeededCampaign.Create(UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall));
        var sol = GalacticSectorRegistry.AuthoredSol;
        const string mars = "planet-mars";
        using var directory = new PlanetaryGeographyTests.TestMarsPack(compact: true);
        var packs = new PlanetarySurveyPacks(directory.Root);
        var fallback = campaign.GetBodyDepositIndex(sol, mars);
        var surveyed = campaign.GetBodyDepositIndex(sol, mars, packs);
        var legacy = fallback.Deposits[0];
        Assert.All(surveyed.Deposits, deposit => Assert.Equal(GeographyEvidence.Modelled, deposit.Evidence));
        Assert.False(surveyed.TryGetById(legacy.DepositId, out _));
        Assert.True(surveyed.TryGetExistingById(legacy.DepositId, out var recovered));
        Assert.Equal(legacy, recovered);

        var world = campaign.InspectBodyGeography(sol, mars, packs);
        var meridiani = new GeodeticPosition(double.DegreesToRadians(-2.02), double.DegreesToRadians(-2.5), 0);
        var sample = PlanetaryEnvironment.At(world, meridiani);
        Assert.Contains(sample.Geology.Occurrences, occurrence => occurrence.Id == "planet-mars-dep-100");
        Assert.Equal(EconomyMaterials.IronOxideOre, world.SampleTileResource(meridiani, sample.Surface, sample.Water));
        var hidden = campaign.BuildResourceOverlayProjection("civ-sol", false, sol, mars, packs);
        Assert.Empty(hidden.ProjectPointGeology(sample.Geology, meridiani).Occurrences);
    }

    [Fact]
    public void GasGiantsAllowAtmosphericOnlyAndSmallBodyAnchorsRejectSurfacePlacementWithExplicitStatus()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var solSummary = GalacticSectorRegistry.AuthoredSol;

        var jupiter = campaign.InspectBodyGeography(solSummary, "planet-jupiter");
        Assert.False(jupiter.Describe().HasTerrain);
        // At 1-bar H2/He (0.162 kg/m^3, 24.79 m/s^2), a high-lift atmospheric craft can fly while solid-surface placement is rejected.
        var jupAir = campaign.ValidatePlanetaryPlacement(solSummary.Id, "planet-jupiter", jupiter,
            PlanetaryEntityKind.AtmosphericCraft, new(0, 0, 0), 0, null, null,
            PlanetaryMobilityProfile.LowDensityAtmosphericPreset, 0.0);
        Assert.True(jupAir.IsValid, jupAir.Reason);
        var jupGround = campaign.ValidatePlanetaryPlacement(solSummary.Id, "planet-jupiter", jupiter,
            PlanetaryEntityKind.SurfaceFacility, new(0, 0, 0), 0, null);
        Assert.False(jupGround.IsValid);

        foreach (var smallId in new[] { "moon-phobos", "asteroid-bennu", "comet-halley" })
        {
            var world = campaign.InspectBodyGeography(solSummary, smallId);
            var desc = world.Describe();
            Assert.False(desc.HasTerrain);
            Assert.Contains("SmallBodyAnchor", desc.Status ?? string.Empty, StringComparison.Ordinal);
            var eval = campaign.ValidatePlanetaryPlacement(solSummary.Id, smallId, world,
                PlanetaryEntityKind.SurfaceFacility, new(0, 0, 0), 0, null);
            Assert.False(eval.IsValid);
        }
    }

    [Fact]
    public async Task SolHttpParityCoversLunaTilesPlacementAndMidCourseControlUpdateAliases()
    {
        await using var host = await StartHost();
        var created = await host.PostJson("/api/universe/campaigns/new", new
        {
            displayName = "Sol Parity HTTP Test",
            seedHex = "0123456789abcdef0123456789abcdef",
            presetId = "dev-small",
            activateSol = true,
        }, HttpStatusCode.Created);
        var instanceId = created.GetProperty("instanceId").GetString()!;
        var revision = created.GetProperty("revision").GetInt64();

        var solQs = $"systemId={Uri.EscapeDataString("authored/sol")}&sectorX=0&sectorY=0&sectorZ=0";

        // Verify Sol definition exposes Luna as solid surface with explicit SurfaceParityTier.
        var solDef = await host.GetJson($"/api/universe/system/definition?{solQs}&mode=civilization&observerId=civ-sol");
        var lunaDef = solDef.GetProperty("bodies").EnumerateArray()
            .Single(b => b.GetProperty("localId").GetString() == "moon-moon");
        Assert.True(lunaDef.GetProperty("hasSolidSurface").GetBoolean());
        Assert.Equal("SurveyPackWithBackboneFallback", lunaDef.GetProperty("surfaceParityTier").GetString());
        Assert.Equal("AirlessRocky", lunaDef.GetProperty("environmentClass").GetString());

        var phobosDef = solDef.GetProperty("bodies").EnumerateArray()
            .Single(b => b.GetProperty("localId").GetString() == "moon-phobos");
        Assert.False(phobosDef.GetProperty("hasSolidSurface").GetBoolean());
        Assert.Equal("SmallBodyAnchor", phobosDef.GetProperty("surfaceParityTier").GetString());

        // Verify Luna geography & tile endpoints return valid terrain + provenance.
        var lunaGeo = await host.GetJson($"/api/universe/system/geography?{solQs}&bodyId=moon-moon&mode=civilization&observerId=civ-sol");
        Assert.True(lunaGeo.GetProperty("hasTerrain").GetBoolean());
        var geoVersion = Uri.EscapeDataString(lunaGeo.GetProperty("version").GetString()!);
        var tile = await host.GetJson($"/api/universe/system/geography/tiles/0/0/0?{solQs}&bodyId=moon-moon&version={geoVersion}&mode=civilization&observerId=civ-sol");
        Assert.Equal(33, tile.GetProperty("side").GetInt32());

        // Place a rover on Luna and verify both canonical "update" and backward-compatible "controls" mid-course operations.
        var placed = await host.PostJson("/api/universe/system/planetary/place", new
        {
            instanceId,
            revision,
            systemId = "authored/sol",
            bodyId = "moon-moon",
            sectorX = 0,
            sectorY = 0,
            sectorZ = 0,
            kind = "tankCompany",
            latitudeDegrees = 5.0,
            longitudeDegrees = 10.0,
            headingDegrees = 90.0,
            label = "Luna Hauler Prototype",
        }, HttpStatusCode.Created);
        revision = placed.GetProperty("revision").GetInt64();
        var roverId = placed.GetProperty("editedEntityId").GetString()!;

        var directResp = await host.PostJson("/api/universe/system/planetary/order", new
        {
            instanceId,
            revision,
            systemId = "authored/sol",
            bodyId = "moon-moon",
            sectorX = 0,
            sectorY = 0,
            sectorZ = 0,
            entityId = roverId,
            operation = "direct",
            headingDegrees = 90.0,
            orderedSpeedMps = 8.0,
        });
        revision = directResp.GetProperty("revision").GetInt64();

        var updateResp = await host.PostJson("/api/universe/system/planetary/order", new
        {
            instanceId,
            revision,
            systemId = "authored/sol",
            bodyId = "moon-moon",
            sectorX = 0,
            sectorY = 0,
            sectorZ = 0,
            entityId = roverId,
            operation = "update",
            orderedSpeedMps = 11.0,
        });
        revision = updateResp.GetProperty("revision").GetInt64();
        Assert.Equal(11.0, updateResp.GetProperty("entities").EnumerateArray()
            .Single(e => e.GetProperty("id").GetString() == roverId).GetProperty("orderedSpeedMps").GetDouble(), 4);

        var controlsAliasResp = await host.PostJson("/api/universe/system/planetary/order", new
        {
            instanceId,
            revision,
            systemId = "authored/sol",
            bodyId = "moon-moon",
            sectorX = 0,
            sectorY = 0,
            sectorZ = 0,
            entityId = roverId,
            operation = "controls",
            orderedSpeedMps = 6.5,
        });
        Assert.Equal(6.5, controlsAliasResp.GetProperty("entities").EnumerateArray()
            .Single(e => e.GetProperty("id").GetString() == roverId).GetProperty("orderedSpeedMps").GetDouble(), 4);
    }

    private static void AssertZeroPoleAndAntimeridianSeamError(PlanetaryGeography.PlanetaryWorld world)
    {
        var northA = world.SampleSurface(new(Math.PI / 2, 0.3, 0)).EllipsoidHeightKm!.Value;
        var northB = world.SampleSurface(new(Math.PI / 2, -2.2, 0)).EllipsoidHeightKm!.Value;
        var seamA = world.SampleSurface(new(0.25, Math.PI, 0)).EllipsoidHeightKm!.Value;
        var seamB = world.SampleSurface(new(0.25, -Math.PI, 0)).EllipsoidHeightKm!.Value;
        Assert.Equal(0.0, Math.Abs(northA - northB), 12);
        Assert.Equal(0.0, Math.Abs(seamA - seamB), 12);
    }

    private static GeodeticPosition FindTraversableLandPoint(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        double seedLatDeg,
        double seedLonDeg)
    {
        for (var i = 0; i < 64; i++)
        {
            var lat = Math.Clamp(seedLatDeg + (i % 8) * 1.1, -75, 75);
            var lon = seedLonDeg + (i / 8) * 1.3;
            var pt = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(lat), double.DegreesToRadians(lon), 0));
            var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, new(240, 180, 5), pt, 0, null);
            if (eval.IsTraversable)
                return pt;
        }
        throw new InvalidOperationException($"Could not locate a traversable land point on {world.Body.Id}.");
    }

    private async Task<ParityTestHost> StartHost()
    {
        var app = QuasarHost.Build([
            "--urls=http://127.0.0.1:0",
            $"--Persistence:DataRoot={Path.Combine(tempRoot, "saves")}",
            "--Quasar:Universe:AllowDeveloperOmniscient=true",
        ]);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new ParityTestHost(app, address);
    }

    public void Dispose()
    {
        try { Directory.Delete(tempRoot, recursive: true); } catch { }
    }

    private sealed class ParityTestHost(WebApplication app, string baseAddress) : IAsyncDisposable
    {
        private readonly HttpClient client = new() { BaseAddress = new Uri(baseAddress) };

        public async Task<JsonElement> GetJson(string path, bool developerView = false, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, path);
            if (developerView) req.Headers.Add("X-Quasar-Developer-View", "1");
            using var res = await client.SendAsync(req);
            var body = await res.Content.ReadAsStringAsync();
            Assert.True(res.StatusCode == expected, $"GET {path} expected {(int)expected} but got {(int)res.StatusCode}: {body}");
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.Clone();
        }

        public async Task<JsonElement> PostJson(string path, object payload, HttpStatusCode expected = HttpStatusCode.OK, bool developerView = false)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(payload) };
            req.Headers.Add("Origin", baseAddress);
            if (developerView) req.Headers.Add("X-Quasar-Developer-View", "1");
            using var res = await client.SendAsync(req);
            var body = await res.Content.ReadAsStringAsync();
            Assert.True(res.StatusCode == expected, $"POST {path} expected {(int)expected} but got {(int)res.StatusCode}: {body}");
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.Clone();
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
