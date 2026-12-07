using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Quasar.Server;
using Quasar.Server.Persistence;
using Quasar.Simulation;
using Xunit;

namespace Quasar.Simulation.Tests;

[Collection("EconomyV1")]
public sealed class EconomyMilestoneGateTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long timestampTicks = TimeSpan.TicksPerHour;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref timestampTicks);

        public void Advance(TimeSpan delta) => Interlocked.Add(ref timestampTicks, delta.Ticks);
    }

    [Fact]
    public async Task IntegratedSolIndustrializationPlaythrough_ZeroDebugCommands_RecoversCleanlyAcrossRestart()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quasar-econ-g-e2e-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            Guid campaignId;
            string hubId;
            string mineId;
            double upgradedExtractorRate;

            // Phase 1: Full integrated industrialization playthrough across resources, industry, logistics,
            // population, research, parametric engineering, orbital transfer, and clean shutdown autosave.
            await using (var app = QuasarHost.Build([
                "--urls=http://127.0.0.1:0",
                $"--Persistence:DataRoot={tempDir}",
                "--Quasar:Universe:AllowDeveloperOmniscient=true",
            ]))
            {
                await app.StartAsync();
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                client.DefaultRequestHeaders.Add("Origin", address);

                // 1. Start Sol Industrialization campaign with ZERO debug commands.
                var createRes = await client.PostAsJsonAsync("/api/universe/campaigns/new", new
                {
                    displayName = "Sol Industrialization Gate V1",
                    presetId = "sol-industrialization",
                    seedHex = "e0070000000000000000000000000007",
                    activateSol = true,
                });
                Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
                var created = await createRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
                campaignId = created.GetProperty("campaign").GetProperty("id").GetGuid();
                var instanceId = created.GetProperty("instanceId").GetString()!;
                var revision = created.GetProperty("revision").GetInt64();

                // 2. Verify initial multi-scale sparse economy summary.
                var initialSummary = await client.GetFromJsonAsync<JsonElement>(
                    "/api/universe/economy/summary?mode=civilization&observerId=civ-sol", JsonOptions);
                var initEmpire = initialSummary.GetProperty("summary").GetProperty("empire");
                Assert.Equal(1, initEmpire.GetProperty("totalSystems").GetInt32());
                Assert.Equal(2, initEmpire.GetProperty("totalBodies").GetInt32()); // moon-moon + station-staryard
                Assert.Equal(3, initEmpire.GetProperty("totalFacilities").GetInt32());
                Assert.Equal(1, initEmpire.GetProperty("totalExtractionSites").GetInt32());
                Assert.Equal(68, initEmpire.GetProperty("totalPopulation").GetInt32()); // 36 Luna + 32 Staryard
                Assert.Equal(3, initEmpire.GetProperty("unlockedTechCount").GetInt32());
                Assert.Equal(14, initEmpire.GetProperty("totalTechCount").GetInt32());

                // Resolve Luna facilities & rover IDs from live API.
                var lunaFacs = await client.GetFromJsonAsync<JsonElement>(
                    "/api/universe/economy/facilities?systemId=authored/sol&bodyId=moon-moon&mode=civilization&observerId=civ-sol", JsonOptions);
                var facArr = lunaFacs.GetProperty("facilities").EnumerateArray().ToArray();
                hubId = facArr.Single(f => f.GetProperty("name").GetString() == "Lunar Base Alpha").GetProperty("facilityId").GetString()!;
                mineId = facArr.Single(f => f.GetProperty("name").GetString() == "Tranquillitatis Mine").GetProperty("facilityId").GetString()!;

                var lunaLog = await client.GetFromJsonAsync<JsonElement>(
                    "/api/universe/economy/logistics?systemId=authored/sol&bodyId=moon-moon&mode=civilization&observerId=civ-sol", JsonOptions);
                var roverId = lunaLog.GetProperty("carriers")[0].GetProperty("entityId").GetString()!;

                var lunaRes0 = await client.GetFromJsonAsync<JsonElement>(
                    "/api/universe/economy/resources?systemId=authored/sol&bodyId=moon-moon&mode=civilization&observerId=civ-sol", JsonOptions);
                var initialMineRate = lunaRes0.GetProperty("extractionSites")[0].GetProperty("effectiveRateKgPerHour").GetDouble();
                Assert.True(initialMineRate > 0);

                // 3. Queue lunar refining, fabrication, repeating rover haul, and Tier-2 Deep Drilling research.
                var advMine = await client.PostAsJsonAsync("/api/universe/clock/advance", new { instanceId, revision, deltaSeconds = 6 * 3600 });
                Assert.Equal(HttpStatusCode.OK, advMine.StatusCode);
                revision = (await advMine.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("status").GetProperty("revision").GetInt64();

                var haulRes = await client.PostAsJsonAsync("/api/universe/economy/logistics/haul", new
                {
                    instanceId,
                    revision,
                    systemId = "authored/sol",
                    bodyId = "moon-moon",
                    carrierEntityId = roverId,
                    originFacilityId = mineId,
                    destinationFacilityId = hubId,
                    commodityId = "titanium-ilmenite",
                    targetMassKg = 4_000.0,
                    repeat = true,
                    mode = "civilization",
                    observerId = "civ-sol",
                });
                Assert.Equal(HttpStatusCode.Created, haulRes.StatusCode);
                revision = (await haulRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();

                var ord1 = await client.PostAsJsonAsync("/api/universe/economy/facilities/order/set", new
                {
                    instanceId,
                    revision,
                    systemId = "authored/sol",
                    bodyId = "moon-moon",
                    facilityId = hubId,
                    recipeId = "reduce-ilmenite-titanium",
                    priority = 1,
                    orderMode = "Continuous",
                    mode = "civilization",
                    observerId = "civ-sol",
                });
                Assert.Equal(HttpStatusCode.OK, ord1.StatusCode);
                revision = (await ord1.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();

                var researchRes = await client.PostAsJsonAsync("/api/universe/engineering/research/start", new
                {
                    instanceId,
                    revision,
                    labFacilityId = hubId,
                    techId = TechnologyCatalog.DeepDrilling,
                    mode = "civilization",
                    observerId = "civ-sol",
                });
                Assert.Equal(HttpStatusCode.Created, researchRes.StatusCode);
                revision = (await researchRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();

                // 4. Advance 2 days so research completes and rover hauls + smelting produce fresh titanium/steel/oxygen.
                var adv2d = await client.PostAsJsonAsync("/api/universe/clock/advance", new { instanceId, revision, deltaSeconds = 48 * 3600 });
                Assert.Equal(HttpStatusCode.OK, adv2d.StatusCode);
                revision = (await adv2d.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("status").GetProperty("revision").GetInt64();

                // Verify Deep Drilling unlocked via economy summary.
                var midSummary = await client.GetFromJsonAsync<JsonElement>(
                    "/api/universe/economy/summary?mode=civilization&observerId=civ-sol", JsonOptions);
                Assert.Equal(4, midSummary.GetProperty("summary").GetProperty("empire").GetProperty("unlockedTechCount").GetInt32());

                // 5. Design, manufacture (consuming real BOM materials), and install an upgraded Deep Drilling excavator!
                var designRes = await client.PostAsJsonAsync("/api/universe/engineering/design/save", new
                {
                    instanceId,
                    revision,
                    family = "ExcavationDrill",
                    name = "Tycho Mk-II Deep Auger",
                    parameters = new Dictionary<string, double>
                    {
                        ["boreDiameterM"] = 1.85,
                        ["drivePowerKw"] = 180.0,
                        ["alloyTier"] = 2.0,
                        ["automated"] = 0.0,
                    },
                    requireValidated = true,
                    mode = "civilization",
                    observerId = "civ-sol",
                });
                Assert.Equal(HttpStatusCode.Created, designRes.StatusCode);
                var designBody = await designRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
                revision = designBody.GetProperty("revision").GetInt64();
                var designId = designBody.GetProperty("design").GetProperty("designId").GetString()!;
                var designRev = designBody.GetProperty("design").GetProperty("revision").GetInt32();

                var mfgRes = await client.PostAsJsonAsync("/api/universe/engineering/manufacture", new
                {
                    instanceId,
                    revision,
                    facilityId = hubId,
                    designId,
                    designRevision = designRev,
                    mode = "civilization",
                    observerId = "civ-sol",
                });
                Assert.Equal(HttpStatusCode.Created, mfgRes.StatusCode);
                var mfgBody = await mfgRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
                revision = mfgBody.GetProperty("revision").GetInt64();
                var hardwareId = mfgBody.GetProperty("hardware").GetProperty("itemId").GetString()!;

                var installRes = await client.PostAsJsonAsync("/api/universe/engineering/install", new
                {
                    instanceId,
                    revision,
                    hardwareItemId = hardwareId,
                    targetId = mineId,
                    mode = "civilization",
                    observerId = "civ-sol",
                });
                Assert.Equal(HttpStatusCode.OK, installRes.StatusCode);
                revision = (await installRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();

                var lunaRes1 = await client.GetFromJsonAsync<JsonElement>(
                    "/api/universe/economy/resources?systemId=authored/sol&bodyId=moon-moon&mode=civilization&observerId=civ-sol", JsonOptions);
                upgradedExtractorRate = lunaRes1.GetProperty("extractionSites")[0].GetProperty("effectiveRateKgPerHour").GetDouble();
                Assert.True(upgradedExtractorRate > initialMineRate,
                    $"Expected upgraded drill rate ({upgradedExtractorRate}) > starter rate ({initialMineRate}).");

                // 6. Launch Luna-to-Earth-Staryard surface-to-orbit shuttle transfer using real refined propellant.
                var staryardFacId = SeededCampaign.OrbitalFacilityId(GalacticSectorRegistry.AuthoredSol.Id, "station-staryard");
                var launchRes = await client.PostAsJsonAsync("/api/universe/economy/spaceport/transfer", new
                {
                    instanceId,
                    revision,
                    systemId = "authored/sol",
                    surfaceBodyId = "moon-moon",
                    surfaceFacilityId = hubId,
                    orbitalBodyId = "station-staryard",
                    orbitalFacilityId = staryardFacId,
                    isAscent = true,
                    commodityId = EconomyMaterials.StructuralFrames,
                    massKg = 500.0,
                    mode = "civilization",
                    observerId = "civ-sol",
                });
                Assert.Equal(HttpStatusCode.Created, launchRes.StatusCode);
                revision = (await launchRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();

                var adv12h = await client.PostAsJsonAsync("/api/universe/clock/advance", new { instanceId, revision, deltaSeconds = 12 * 3600 });
                Assert.Equal(HttpStatusCode.OK, adv12h.StatusCode);

                // Clean shutdown triggers UniverseRunner.StopAsync dirty-only recovery checkpoint!
                await app.StopAsync();
            }

            // Phase 2: Cold restart of QuasarHost — verify automatic recovery checkpoint persisted all changes!
            await using (var restarted = QuasarHost.Build([
                "--urls=http://127.0.0.1:0",
                $"--Persistence:DataRoot={tempDir}",
                "--Quasar:Universe:AllowDeveloperOmniscient=true",
            ]))
            {
                await restarted.StartAsync();
                var address = restarted.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                client.DefaultRequestHeaders.Add("Origin", address);

                var status0 = await client.GetFromJsonAsync<JsonElement>("/api/universe/status", JsonOptions);
                var loadRes = await client.PostAsJsonAsync("/api/universe/campaigns/load", new
                {
                    instanceId = status0.GetProperty("instanceId").GetString()!,
                    revision = status0.GetProperty("revision").GetInt64(),
                    campaignId,
                });
                Assert.Equal(HttpStatusCode.OK, loadRes.StatusCode);
                var loaded = await loadRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
                var instanceId = loaded.GetProperty("instanceId").GetString()!;
                var revision = loaded.GetProperty("revision").GetInt64();
                Assert.True(long.Parse(loaded.GetProperty("atTicks").GetString()!) >= 66L * TimeSpan.TicksPerHour);

                var recoveredSummary = await client.GetFromJsonAsync<JsonElement>(
                    "/api/universe/economy/summary?mode=civilization&observerId=civ-sol", JsonOptions);
                var recEmpire = recoveredSummary.GetProperty("summary").GetProperty("empire");
                Assert.Equal(4, recEmpire.GetProperty("unlockedTechCount").GetInt32());
                Assert.Equal(68, recEmpire.GetProperty("totalPopulation").GetInt32());
                Assert.Equal(3, recEmpire.GetProperty("totalFacilities").GetInt32());

                // Verify upgraded extractor survived shutdown recovery.
                var recRes = await client.GetFromJsonAsync<JsonElement>(
                    "/api/universe/economy/resources?systemId=authored/sol&bodyId=moon-moon&mode=civilization&observerId=civ-sol", JsonOptions);
                var recRate = recRes.GetProperty("extractionSites")[0].GetProperty("effectiveRateKgPerHour").GetDouble();
                Assert.Equal(upgradedExtractorRate, recRate, precision: 2);

                // Verify 7-day jump runs smoothly after recovery with zero exceptions.
                var adv7d = await client.PostAsJsonAsync("/api/universe/clock/advance", new
                {
                    instanceId,
                    revision,
                    deltaSeconds = 7 * 86_400,
                });
                var adv7dText = await adv7d.Content.ReadAsStringAsync();
                Assert.True(adv7d.StatusCode == HttpStatusCode.OK, $"Expected 200 OK on 7d advance, got {adv7d.StatusCode}: {adv7dText}");

                await restarted.StopAsync();
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void GeneratedSystemParity_RunsIdenticalEconomyLoopOnNonSolWorld()
    {
        var manifest = UniversePresets.CreateManifest(
            new UniverseSeed("e0070000000000000000000000000042"),
            UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);

        // Locate a procedurally generated non-Sol system with a solid rocky world that has finite deposits.
        var nearby = campaign.Sectors.FindInSphere(new GalacticSphere(new(0, 0, 0), 15.0), limit: 50, cursor: null).Items;
        SystemSummary? targetSystem = null;
        string? targetBodyId = null;
        PlanetaryGeography.PlanetaryWorld? targetWorld = null;
        ResourceDeposit? targetDeposit = null;

        foreach (var sys in nearby.Where(s => !s.IsAuthored))
        {
            var cat = campaign.InspectSystem(sys);
            foreach (var body in cat.Definition.Catalogue.Bodies.Values.Where(b => b.Kind is CelestialBodyKind.Planet or CelestialBodyKind.Moon))
            {
                if (!cat.Descriptors.TryGetValue(body.Id, out _))
                    continue;
                var idx = campaign.GetBodyDepositIndex(sys, body.Id);
                var solidDep = idx.Deposits.FirstOrDefault(d =>
                    !d.RequiresSubterranean
                    && EconomyMaterials.TryGet(d.CommodityId, out var m)
                    && m.Phase == PlanetaryMaterialPhase.Solid
                    && d.InitialReserveKg >= 100_000.0);
                if (solidDep is null)
                    continue;

                // Ensure deposit location is dry land so surface excavation & rover haul work cleanly.
                var world = campaign.InspectBodyGeography(sys, body.Id);
                var depPt = PlanetaryCoordinates.Normalize(new GeodeticPosition(
                    double.DegreesToRadians(solidDep.CentreLatitudeDegrees),
                    double.DegreesToRadians(solidDep.CentreLongitudeDegrees),
                    0));
                var sample = PlanetaryEnvironment.At(world, depPt, 5.0);
                if (sample.Water.Coverage is PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid or PlanetaryWaterCoverage.River)
                    continue;

                targetSystem = sys;
                targetBodyId = body.Id;
                targetWorld = world;
                targetDeposit = solidDep;
                break;
            }
            if (targetSystem is not null)
                break;
        }

        Assert.NotNull(targetSystem);
        Assert.NotNull(targetBodyId);
        Assert.NotNull(targetWorld);
        Assert.NotNull(targetDeposit);

        var observer = "civ-sol";
        campaign.RecordKnowledge(observer, targetSystem!.Id, SystemKnowledgeLevel.Surveyed, new ScopedBodyId(targetSystem.Id, targetBodyId!));

        // Place mine + hub + CargoRover on the procedurally generated world using the exact same APIs as Sol.
        var mineLat = targetDeposit!.CentreLatitudeDegrees;
        var mineLon = targetDeposit.CentreLongitudeDegrees;
        var hubLat = Math.Clamp(mineLat + 0.05, -85.0, 85.0);
        var hubLon = mineLon;
        var minePos = PlanetaryCoordinates.Normalize(new GeodeticPosition(double.DegreesToRadians(mineLat), double.DegreesToRadians(mineLon), 0));
        var hubPos = PlanetaryCoordinates.Normalize(new GeodeticPosition(double.DegreesToRadians(hubLat), double.DegreesToRadians(hubLon), 0));

        var mineEntity = campaign.PlacePlanetaryEntity(
            targetSystem.Id, targetBodyId!, targetWorld!, PlanetaryEntityKind.SurfaceFacility,
            minePos, 0, label: "Frontier Outpost Mine", ownerId: observer);
        var hubEntity = campaign.PlacePlanetaryEntity(
            targetSystem.Id, targetBodyId!, targetWorld!, PlanetaryEntityKind.SurfaceFacility,
            hubPos, 0, label: "Frontier Processing Hub", ownerId: observer);
        var rover = campaign.PlacePlanetaryEntity(
            targetSystem.Id, targetBodyId!, targetWorld!, PlanetaryEntityKind.CargoRover,
            minePos, 0, label: "Frontier Hauler-1", ownerId: observer);

        // Survey & prospect the generated world deposit.
        campaign.StartResourceSurvey(observer, targetSystem, targetBodyId!, ResourceSurveyOrderKind.OrbitalDetailedScan);
        campaign.AdvanceTo(campaign.AtTicks + 25 * TimeSpan.TicksPerHour);
        campaign.StartResourceSurvey(observer, targetSystem, targetBodyId!, ResourceSurveyOrderKind.SurfaceProspect,
            mineLat, mineLon, targetDeposit.DepositId);
        campaign.AdvanceTo(campaign.AtTicks + 5 * TimeSpan.TicksPerHour);

        // Initialize industrial facilities, staff population, configure extractor, link power, and research tech!
        campaign.InitializeEconomicFacility(observer, targetSystem, targetBodyId!, mineEntity.Id, "Frontier Outpost Mine",
            ["solar-power-array", "bulk-storage-yard"]);
        campaign.InitializeEconomicFacility(observer, targetSystem, targetBodyId!, hubEntity.Id, "Frontier Processing Hub",
            ["fission-reactor-small", "habitation-module", "life-support-plant", "civic-services-module", "research-lab", "bulk-storage-yard"],
            [
                new(EconomyMaterials.Water, 8_000),
                new(EconomyMaterials.Oxygen, 4_000),
                new(EconomyMaterials.LifeSupportConsumables, 4_000),
            ]);

        campaign.AddPopulationCohort(observer, targetSystem, targetBodyId!, hubEntity.Id, WorkforceSkillTier.Engineer, 12);
        campaign.AddPopulationCohort(observer, targetSystem, targetBodyId!, hubEntity.Id, WorkforceSkillTier.General, 12);

        campaign.ConfigureExtractor(observer, isOmniscient: false, targetSystem, targetBodyId!, mineEntity.Id,
            new ExtractorConfiguration(ExtractionMode.SolidExcavation, targetDeposit.CommodityId, targetDeposit.DepositId, 400.0, 40_000.0, true));

        campaign.BuildInfrastructureLink(observer, targetSystem, targetBodyId!, InfrastructureLinkKind.PowerConduit,
            hubEntity.Id, mineEntity.Id, skipMaterialCost: true);
        campaign.StartTechnologyResearch(observer, hubEntity.Id, TechnologyCatalog.DeepDrilling);

        // Advance 24h to mine, then assign rover haul and advance 48h to complete research + delivery!
        campaign.AdvanceTo(campaign.AtTicks + 24 * TimeSpan.TicksPerHour);
        campaign.AssignTerrestrialHaulOrder(observer, targetSystem, targetBodyId!, rover.Id, mineEntity.Id, hubEntity.Id,
            targetDeposit.CommodityId, 2_000.0, repeat: true);
        campaign.AdvanceTo(campaign.AtTicks + 48 * TimeSpan.TicksPerHour);

        var overview = campaign.GetEconomyOverview(observer, isOmniscient: false);
        Assert.Equal(1, overview.Empire.TotalSystems);
        Assert.Equal(1, overview.Empire.TotalBodies);
        Assert.Equal(2, overview.Empire.TotalFacilities);
        Assert.Equal(1, overview.Empire.TotalExtractionSites);
        Assert.Equal(24, overview.Empire.TotalPopulation);
        Assert.Equal(4, overview.Empire.UnlockedTechCount); // Starter 3 + Deep Drilling unlocked on generated world!
        Assert.Contains(overview.Commodities, c => c.CommodityId == targetDeposit.CommodityId && c.TotalStoredKg > 0);
        Assert.Equal(targetSystem.Id.Value, overview.Bodies[0].SystemId);
    }

    [Fact]
    public void DormantGalaxyIsolation_EconomySummaryAnd30DayAdvance_ActivateZeroDormantSystems()
    {
        var manifest = UniversePresets.CreateManifest(
            new UniverseSeed("e0070000000000000000000000000100"),
            UniversePresets.Local100LightYears);
        var campaign = SeededCampaign.Create(manifest);

        // Confirm galaxy truly has 1,000+ star systems across paginated sector queries!
        var totalStars = 0;
        string? cursor = null;
        do
        {
            var page = campaign.Sectors.FindInSphere(new GalacticSphere(new(0, 0, 0), 35.0), limit: 200, cursor: cursor);
            totalStars += page.Items.Length;
            cursor = page.NextCursor;
        }
        while (cursor is not null);
        Assert.True(totalStars >= 1_000, $"Expected >= 1,000 stars in Local100LightYears, got {totalStars}.");

        campaign.SpawnVessel(
            GalacticSectorRegistry.AuthoredSol,
            vesselClass: "pathfinder",
            anchorBodyId: "planet-earth",
            customName: "Pathfinder",
            explicitShipId: SystemLab.ShipId);
        campaign.SeedSolIndustrializationLunaBootstrap();

        // Warm once so Sol's habitat/catalogue baseline is recorded.
        _ = campaign.GetEconomyOverview("civ-sol", isOmniscient: false);
        var baselineActive = campaign.ActiveContextCount;
        var baselineCatalogues = campaign.CataloguesMaterialized;
        Assert.Equal(1, baselineActive);

        // Repeated sparse summaries + full 30-day advance must activate ZERO dormant systems or catalogues!
        for (var i = 0; i < 10; i++)
        {
            var summary = campaign.GetEconomyOverview("civ-sol", isOmniscient: false);
            Assert.Equal(1, summary.Empire.TotalSystems);
        }

        campaign.AdvanceTo(campaign.AtTicks + 30 * TimeSpan.TicksPerDay);

        var afterSummary = campaign.GetEconomyOverview("civ-sol", isOmniscient: false);
        Assert.Equal(baselineActive, campaign.ActiveContextCount);
        Assert.Equal(baselineCatalogues, campaign.CataloguesMaterialized);
        Assert.Equal(68, afterSummary.Empire.TotalPopulation);
    }

    [Fact]
    public void SeededAutosaveLifecycle_SavesOnlyWhenDirty_AndRecoversOnRestart()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quasar-econ-g-autosave-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var clock = new ManualTimeProvider();
            var store = new SqliteCampaignStore(tempDir, recoveryRetention: 4);
            var session = new UniverseSession(store, surveyPacks: null, allowDeveloperOmniscient: true, clock: clock);
            var autosave = new AutosaveSettings { Enabled = true, IntervalSeconds = 300, RecoveryCheckpoints = 4 };

            var status = session.CreateCampaign("Autosave Test", "e0070000000000000000000000000099", "sol-industrialization", activateSol: true);
            var campaignId = status.Campaign!.Id;
            var initialCheckpoints = store.ListCheckpoints(campaignId).Count;

            // 1. Clean campaign: TryAutosaveIfDirty writes NOTHING.
            clock.Advance(TimeSpan.FromSeconds(100));
            Assert.Null(session.TryAutosaveIfDirty(autosave, force: false));
            Assert.Equal(initialCheckpoints, store.ListCheckpoints(campaignId).Count);

            // 2. Mutate campaign -> dirty = true. Before 300s interval (220s elapsed) -> skipped.
            var (advanced, _) = session.AdvanceClock(new SessionVersion(status.InstanceId, status.Revision), 3600);
            Assert.True(advanced.Dirty);
            clock.Advance(TimeSpan.FromSeconds(120));
            Assert.Null(session.TryAutosaveIfDirty(autosave, force: false));

            // 3. Once 300s elapses (320s elapsed) -> writes exactly one Recovery checkpoint and clears dirty flag.
            clock.Advance(TimeSpan.FromSeconds(100));
            var saved = session.TryAutosaveIfDirty(autosave, force: false);
            Assert.NotNull(saved);
            Assert.Equal(CheckpointKind.Recovery, saved!.Kind);
            Assert.False(session.Status().Dirty);
            Assert.Equal(initialCheckpoints + 1, store.ListCheckpoints(campaignId).Count);

            // 4. Subsequent call while clean (even after 10 minutes) writes nothing.
            clock.Advance(TimeSpan.FromMinutes(10));
            Assert.Null(session.TryAutosaveIfDirty(autosave, force: false));

            // 5. Recovery load restores the exact advanced clock & economy state.
            var recovery = store.LoadLatestValidSeededCheckpoint(campaignId);
            Assert.NotNull(recovery.Checkpoint);
            Assert.Equal(TimeSpan.TicksPerHour, recovery.Checkpoint!.Campaign.AtTicks);
            Assert.Equal(68, recovery.Checkpoint.Campaign.GetEconomyOverview("civ-sol", isOmniscient: false).Empire.TotalPopulation);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MultiBodySameTickEvents_PreserveCanonicalOrderAcrossSaveAndRestore()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("e0070000000000000000000000000777"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;

        // Create two identical settlements on different bodies (planet-earth & moon-ganymede) whose
        // EntityIds sort opposite to BodyId alphabetical order and whose consumables expire on the exact same tick!
        var earth = campaign.InspectBodyGeography(sol, "planet-earth");
        var ganymede = campaign.InspectBodyGeography(sol, "moon-ganymede");

        GeodeticPosition FindLand(string bodyId, PlanetaryGeography.PlanetaryWorld world)
        {
            for (var lon = -160.0; lon <= 160.0; lon += 10.0)
            {
                for (var lat = -40.0; lat <= 40.0; lat += 10.0)
                {
                    var cand = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(lat), double.DegreesToRadians(lon), 0));
                    if (campaign.ValidatePlanetaryPlacement(sol.Id, bodyId, world, PlanetaryEntityKind.SurfaceFacility, cand, 0).IsValid)
                        return cand;
                }
            }
            throw new InvalidOperationException($"No dry land found on {bodyId}.");
        }

        // Earth entity gets lower EntityId ("ent-000001"), Ganymede gets higher ("ent-000002"),
        // whereas alphabetically "moon-ganymede" < "planet-earth".
        var earthEnt = campaign.PlacePlanetaryEntity(sol.Id, "planet-earth", earth, PlanetaryEntityKind.SurfaceFacility,
            FindLand("planet-earth", earth), 0, label: "Earth Base");
        var ganyEnt = campaign.PlacePlanetaryEntity(sol.Id, "moon-ganymede", ganymede, PlanetaryEntityKind.SurfaceFacility,
            FindLand("moon-ganymede", ganymede), 0, label: "Ganymede Base");

        foreach (var (bodyId, ent) in new[] { ("planet-earth", earthEnt), ("moon-ganymede", ganyEnt) })
        {
            campaign.InitializeEconomicFacility("civ-sol", sol, bodyId, ent.Id,
                starterModuleBlueprints: ["fission-reactor-small", "habitation-module", "bulk-storage-yard"],
                initialStock:
                [
                    new(EconomyMaterials.Water, 500),
                    new(EconomyMaterials.Oxygen, 500),
                    new(EconomyMaterials.LifeSupportConsumables, 20), // depletes simultaneously on both bodies!
                ]);
            campaign.AddPopulationCohort("civ-sol", sol, bodyId, ent.Id, WorkforceSkillTier.General, 20);
        }

        // Advance past simultaneous depletion and verify Save/Restore passes MultiSystemCampaign canonical event validation!
        campaign.AdvanceTo(10 * TimeSpan.TicksPerDay);
        var bytes = campaign.Save();
        var restored = SeededCampaign.Restore(bytes);
        Assert.Equal(campaign.AtTicks, restored.AtTicks);
        Assert.Equal(2, restored.GetEconomyOverview("civ-sol", isOmniscient: false).Empire.TotalBodies);
    }
}
