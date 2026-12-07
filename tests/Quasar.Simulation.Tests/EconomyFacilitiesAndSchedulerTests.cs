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
public sealed class EconomyFacilitiesAndSchedulerTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    [Fact]
    public void AllProductionRecipesConserveMassAndInventoryEnforcesAtomicPoolsAndReservations()
    {
        // 1. Every declared V1 recipe strictly balances total inputs == outputs + tailings.
        foreach (var recipe in ProductionCatalog.Recipes)
        {
            Assert.NotEmpty(recipe.Inputs);
            Assert.NotEmpty(recipe.Outputs);
            Assert.True(recipe.BaseDurationHours > 0);
            Assert.Equal(recipe.TotalInputMassKg, recipe.TotalOutputMassKg + recipe.TailingsKg, 9);
            foreach (var q in recipe.Inputs.Concat(recipe.Outputs))
                Assert.True(EconomyMaterials.TryGet(q.CommodityId, out _), $"Unknown commodity '{q.CommodityId}' in '{recipe.RecipeId}'.");
        }

        // 2. InventoryLedger enforces mass/volume limits, reservations, and atomic transfers.
        var a = LocationInventory.CreateEmpty("fac-a", "civ-sol", [
            new(StorageForm.BulkSolid, 1_000, 1.0),
            new(StorageForm.CryoTank, 500, 0.5),
        ]);
        var b = LocationInventory.CreateEmpty("fac-b", "civ-sol", [
            new(StorageForm.BulkSolid, 400, 1.0),
        ]);

        // Bulk iron-oxide (5100 kg/m³): 1000 kg = 0.196 m³ -> fits mass limit 1000 kg, overflows above 1000 kg.
        (a, var depA) = a.Deposit(EconomyMaterials.IronOxideOre, 800);
        Assert.Equal(800, depA, 6);
        Assert.Throws<InvalidOperationException>(() => a.Deposit(EconomyMaterials.IronOxideOre, 300));

        // Cryo liquid hydrogen (70.8 kg/m³): 0.5 m³ fits only ~35.4 kg even though mass limit is 500 kg -> volume limit wins!
        var maxH2 = a.MaxDepositableKg(EconomyMaterials.Hydrogen);
        Assert.InRange(maxH2, 35.0, 36.0);
        Assert.Throws<InvalidOperationException>(() => a.Deposit(EconomyMaterials.Hydrogen, 50));

        // Reservations prevent double-allocation.
        a = a.Reserve(EconomyMaterials.IronOxideOre, 600);
        Assert.Equal(200, a.AvailableKg(EconomyMaterials.IronOxideOre), 6);
        Assert.Throws<InvalidOperationException>(() => a.Withdraw(EconomyMaterials.IronOxideOre, 300));

        // Transfer respects destination headroom and conserves exact kg.
        var (a2, b2, moved) = LocationInventory.Transfer(a, b, EconomyMaterials.IronOxideOre, 200);
        Assert.Equal(200, moved, 6);
        Assert.Equal(600, a2.StoredKg(EconomyMaterials.IronOxideOre), 6);
        Assert.Equal(200, b2.StoredKg(EconomyMaterials.IronOxideOre), 6);
        Assert.Equal(800, a2.StoredKg(EconomyMaterials.IronOxideOre) + b2.StoredKg(EconomyMaterials.IronOxideOre), 6);
    }

    [Fact]
    public void FacilityCapabilitiesPriorityContentionAndMaterialLimitedConstructionWorkDeterministically()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("c0010000000000000000000000000001"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;
        var lunaWorld = campaign.InspectBodyGeography(sol, "moon-moon");
        var site = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld,
            PlanetaryEntityKind.SurfaceFacility, new(0.15, 0.55, 0), 0, label: "Luna Works");

        // Initialize with 1 solar array (180 kW) + warehouse, NO smelter yet.
        var fac = campaign.InitializeEconomicFacility(
            "civ-sol", sol, "moon-moon", site.Id,
            starterModuleBlueprints: ["solar-power-array", "bulk-storage-yard"],
            initialStock:
            [
                new(EconomyMaterials.IronOxideOre, 5_000),
                new(EconomyMaterials.WaterIce, 5_000),
            ],
            seedWorkforceCapacity: 24);

        // Order requiring ore-smelting must report MissingCapability until smelter is constructed!
        campaign.UpsertProductionOrder(fac.FacilityId, "smelt-iron-steel", priority: 1);
        var beforeSmelter = campaign.TryGetFacilityState(fac.FacilityId)!;
        Assert.Equal(ProductionBottleneck.MissingCapability, beforeSmelter.Flow.Orders.Single().Bottleneck);
        Assert.Equal(0.0, beforeSmelter.Flow.Orders.Single().Utilization);

        // Queue ore-smelter-line construction without materials -> pauses with AwaitingMaterials!
        campaign.QueueFacilityModuleConstruction(fac.FacilityId, "ore-smelter-line");
        campaign.AdvanceTo(10 * TimeSpan.TicksPerHour);
        var waitingBuild = campaign.TryGetFacilityState(fac.FacilityId)!;
        Assert.NotNull(waitingBuild.Flow.ActiveConstruction);
        Assert.Equal(ProductionBottleneck.AwaitingMaterials, waitingBuild.Flow.ActiveConstruction!.Bottleneck);
        Assert.Equal(0.0, waitingBuild.Flow.ActiveConstruction.WorkFraction, 6);

        // Deliver exact BOM materials (900 frames, 600 machinery, 200 ceramics) -> pulls automatically and builds!
        campaign.DepositFacilityStock(fac.FacilityId, EconomyMaterials.StructuralFrames, 900);
        campaign.DepositFacilityStock(fac.FacilityId, EconomyMaterials.MachineryParts, 600);
        campaign.DepositFacilityStock(fac.FacilityId, EconomyMaterials.SilicateCeramics, 200);

        // Bootstrap work rate is 10 wh/hr -> 96 wh takes 9.6 hours! Advance 12h past construction completion.
        var advBuild = campaign.AdvanceTo(22 * TimeSpan.TicksPerHour);
        Assert.Contains(advBuild.Events, e => e.Kind == EconomicSimulationEngine.EventConstructionComplete);

        // Smelter is now operational and has begun smelting iron-oxide-ore into steel-alloy + oxygen!
        var afterBuild = campaign.TryGetFacilityState(fac.FacilityId)!;
        Assert.Empty(afterBuild.ProjectedFacility.ConstructionQueue);
        Assert.True(afterBuild.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.SteelAlloy) > 1_000);
        Assert.True(afterBuild.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.Oxygen) > 200);

        // Priority contention test: add operational volatile-refinery-line on a second facility with 180 kW power budget.
        var site2 = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld,
            PlanetaryEntityKind.SurfaceFacility, new(0.18, 0.58, 0), 0, label: "Power Contention Lab");
        var fac2 = campaign.InitializeEconomicFacility(
            "civ-sol", sol, "moon-moon", site2.Id,
            starterModuleBlueprints: ["solar-power-array", "ore-smelter-line", "volatile-refinery-line"],
            initialStock:
            [
                new(EconomyMaterials.IronOxideOre, 10_000),
                new(EconomyMaterials.WaterIce, 10_000),
            ],
            seedWorkforceCapacity: 24);
        campaign.UpsertProductionOrder(fac2.FacilityId, "smelt-iron-steel", priority: 1); // 150 kW
        campaign.UpsertProductionOrder(fac2.FacilityId, "electrolyze-water-ice", priority: 5); // 140 kW -> gets remaining 30 kW (30/140 ≈ 21.4%)!

        var contention = campaign.TryGetFacilityState(fac2.FacilityId)!;
        var highPrio = contention.Flow.Orders.Single(o => o.RecipeId == "smelt-iron-steel");
        var lowPrio = contention.Flow.Orders.Single(o => o.RecipeId == "electrolyze-water-ice");
        Assert.Equal(1.0, highPrio.Utilization, 3);
        Assert.Equal(ProductionBottleneck.None, highPrio.Bottleneck);
        Assert.InRange(lowPrio.Utilization, 0.20, 0.23);
        Assert.Equal(ProductionBottleneck.PowerInsufficient, lowPrio.Bottleneck);
    }

    [Fact]
    public void AnalyticalSchedulerMatchesAcrossStepSizesAndMidBatchSqliteRestart()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quasar-econ-c-eq-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            SeededCampaign BuildScenario()
            {
                var manifest = UniversePresets.CreateManifest(new UniverseSeed("c0020000000000000000000000000002"), UniversePresets.DevSmall);
                var c = SeededCampaign.Create(manifest);
                var sol = GalacticSectorRegistry.AuthoredSol;
                var lunaWorld = c.InspectBodyGeography(sol, "moon-moon");
                var site = c.PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld,
                    PlanetaryEntityKind.SurfaceFacility, new(0.14, 0.54, 0), 0, label: "Equivalence Complex");
                var fac = c.InitializeEconomicFacility(
                    "civ-sol", sol, "moon-moon", site.Id,
                    starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "ore-smelter-line", "parts-fabricator-line"],
                    initialStock:
                    [
                        new(EconomyMaterials.TitaniumIlmenite, 15_000),
                        new(EconomyMaterials.IronOxideOre, 8_000),
                        new(EconomyMaterials.StructuralFrames, 500),
                        new(EconomyMaterials.MachineryParts, 350),
                    ],
                    seedWorkforceCapacity: 32);
                // Chained producer-consumer on the same facility (ilmenite -> steel+titanium -> structural-frames) + fixed batch + construction!
                c.UpsertProductionOrder(fac.FacilityId, "reduce-ilmenite-titanium", priority: 1, ProductionOrderMode.Continuous);
                c.UpsertProductionOrder(fac.FacilityId, "fabricate-structural-frames", priority: 2, ProductionOrderMode.FixedBatches, targetBatches: 10);
                c.QueueFacilityModuleConstruction(fac.FacilityId, "construction-bay");
                return c;
            }

            var baseBytes = BuildScenario().Save();
            var stepped = SeededCampaign.Restore(baseBytes);
            var jumped = SeededCampaign.Restore(baseBytes);
            var restarted = SeededCampaign.Restore(baseBytes);
            var solId = GalacticSectorRegistry.AuthoredSol.Id;
            var facId = stepped.GetBodyFacilities(solId, "moon-moon").Single().ProjectedFacility.FacilityId;

            // A: 1-hour increments over 5 days (120 steps).
            for (var h = 1; h <= 120; h++)
                stepped.AdvanceTo(h * TimeSpan.TicksPerHour);

            // B: single 5-day jump (1 step).
            jumped.AdvanceTo(120 * TimeSpan.TicksPerHour);

            // C: advance 31 hours (mid-construction & mid-batch), persist to SQLite, reload, finish remaining 89 hours!
            restarted.AdvanceTo(31 * TimeSpan.TicksPerHour);
            var store = new SqliteCampaignStore(tempDir);
            var info = store.CreateSeededCampaign("Mid-Batch Restart", "test", restarted);
            var loaded = store.LoadLatestValidSeededCheckpoint(info.Id).Checkpoint!.Campaign;
            loaded.AdvanceTo(120 * TimeSpan.TicksPerHour);

            var stateA = stepped.TryGetFacilityState(facId)!;
            var stateB = jumped.TryGetFacilityState(facId)!;
            var stateC = loaded.TryGetFacilityState(facId)!;

            // Verify all three arrived at identical inventories, completed batches, and operational construction state!
            Assert.Empty(stateA.ProjectedFacility.ConstructionQueue);
            Assert.Empty(stateB.ProjectedFacility.ConstructionQueue);
            Assert.Empty(stateC.ProjectedFacility.ConstructionQueue);

            foreach (var commodity in new[]
            {
                EconomyMaterials.TitaniumIlmenite,
                EconomyMaterials.TitaniumAlloy,
                EconomyMaterials.SteelAlloy,
                EconomyMaterials.Oxygen,
                EconomyMaterials.StructuralFrames,
            })
            {
                var aKg = stateA.ProjectedFacility.Inventory.StoredKg(commodity);
                var bKg = stateB.ProjectedFacility.Inventory.StoredKg(commodity);
                var cKg = stateC.ProjectedFacility.Inventory.StoredKg(commodity);
                Assert.InRange(Math.Abs(aKg - bKg), 0, 1e-3);
                Assert.InRange(Math.Abs(aKg - cKg), 0, 1e-3);
            }

            // Confirm fixed-batch structural-frames completed all 10 batches (4,800 kg frames produced).
            Assert.True(stateB.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.StructuralFrames) >= 4_799.0);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task OrbitalStationBindingExtractorBridgeAndFacilityHttpEndpointsWorkEndToEnd()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quasar-econ-c-http-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            await using var app = QuasarHost.Build([
                "--urls=http://127.0.0.1:0",
                $"--Persistence:DataRoot={tempDir}",
                "--Quasar:Universe:AllowDeveloperOmniscient=true",
            ]);
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            client.DefaultRequestHeaders.Add("Origin", address);

            var createRes = await client.PostAsJsonAsync("/api/universe/campaigns/new", new
            {
                displayName = "Economy C HTTP",
                presetId = "dev-small",
                seedHex = "c0030000000000000000000000000003",
                activateSol = true,
            });
            Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
            var status = await createRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            var instanceId = status.GetProperty("instanceId").GetString()!;
            var revision = status.GetProperty("revision").GetInt64();

            // 1. Catalog endpoint exposes materials, blueprints, and recipes.
            var catalog = await client.GetFromJsonAsync<JsonElement>("/api/universe/economy/catalog", JsonOptions);
            Assert.True(catalog.GetProperty("moduleBlueprints").GetArrayLength() >= 8);
            Assert.True(catalog.GetProperty("recipes").GetArrayLength() >= 14);

            // 2. Commission orbital station-oneill using the shared EconomicFacility contract!
            var initOrbital = await client.PostAsJsonAsync("/api/universe/economy/facilities/initialize", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "station-oneill",
                starterModuleBlueprints = new[] { "solar-power-array", "bulk-storage-yard", "parts-fabricator-line" },
                mode = "civilization",
                observerId = "civ-sol",
            });
            Assert.Equal(HttpStatusCode.Created, initOrbital.StatusCode);
            var orbitalBody = await initOrbital.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            revision = orbitalBody.GetProperty("revision").GetInt64();
            var orbitalFac = orbitalBody.GetProperty("facility");
            Assert.Equal("Orbital", orbitalFac.GetProperty("environmentKind").GetString());
            var orbitalFacId = orbitalFac.GetProperty("facilityId").GetString()!;

            // Add & remove production order on station-oneill.
            var setOrder = await client.PostAsJsonAsync("/api/universe/economy/facilities/order/set", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "station-oneill",
                facilityId = orbitalFacId,
                recipeId = "fabricate-structural-frames",
                priority = 2,
                orderMode = "Continuous",
                mode = "civilization",
                observerId = "civ-sol",
            });
            Assert.Equal(HttpStatusCode.OK, setOrder.StatusCode);
            var setOrderBody = await setOrder.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            revision = setOrderBody.GetProperty("revision").GetInt64();
            var orderId = setOrderBody.GetProperty("facility").GetProperty("orders")[0].GetProperty("orderId").GetString()!;

            var removeOrder = await client.PostAsJsonAsync("/api/universe/economy/facilities/order/remove", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "station-oneill",
                facilityId = orbitalFacId,
                orderId,
                mode = "civilization",
                observerId = "civ-sol",
            });
            Assert.Equal(HttpStatusCode.OK, removeOrder.StatusCode);
            revision = (await removeOrder.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();

            // 3. Place Lunar SurfaceFacility at Mare Tranquillitatis ilmenite (8.5°, 31.4°), wire extractor + smelter, advance clock!
            var placeLuna = await client.PostAsJsonAsync("/api/universe/system/planetary/place", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "moon-moon",
                kind = "SurfaceFacility",
                latitudeDegrees = 8.5,
                longitudeDegrees = 31.4,
                label = "Tranquillitatis Complex",
                mode = "civilization",
                observerId = "civ-sol",
            });
            Assert.Equal(HttpStatusCode.Created, placeLuna.StatusCode);
            var placedBody = await placeLuna.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            revision = placedBody.GetProperty("revision").GetInt64();
            var lunaEntId = placedBody.GetProperty("entities")[0].GetProperty("id").GetString()!;

            var initLuna = await client.PostAsJsonAsync("/api/universe/economy/facilities/initialize", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "moon-moon",
                entityId = lunaEntId,
                starterModuleBlueprints = new[] { "fission-reactor-small", "bulk-storage-yard", "ore-smelter-line" },
                mode = "civilization",
                observerId = "civ-sol",
            });
            Assert.Equal(HttpStatusCode.Created, initLuna.StatusCode);
            revision = (await initLuna.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();

            var cfgExt = await client.PostAsJsonAsync("/api/universe/economy/extractor/configure", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "moon-moon",
                entityId = lunaEntId,
                modeKind = "SolidExcavation",
                commodityId = "titanium-ilmenite",
                targetDepositId = "moon-moon-dep-001",
                nominalRateKgPerHour = 1_500.0,
                storageCapacityKg = 2_000.0,
                enabled = true,
                mode = "civilization",
                observerId = "civ-sol",
            });
            Assert.Equal(HttpStatusCode.OK, cfgExt.StatusCode);
            revision = (await cfgExt.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();

            var smeltOrder = await client.PostAsJsonAsync("/api/universe/economy/facilities/order/set", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "moon-moon",
                facilityId = lunaEntId,
                recipeId = "reduce-ilmenite-titanium",
                priority = 1,
                orderMode = "Continuous",
                mode = "civilization",
                observerId = "civ-sol",
            });
            Assert.Equal(HttpStatusCode.OK, smeltOrder.StatusCode);
            revision = (await smeltOrder.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();

            // Advance 12 hours -> extractor fills buffer, bridges into facility inventory, smelter refines titanium-alloy + steel-alloy!
            var adv = await client.PostAsJsonAsync("/api/universe/clock/advance", new { instanceId, revision, deltaSeconds = 12 * 3600 });
            Assert.Equal(HttpStatusCode.OK, adv.StatusCode);

            var lunaFacs = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/economy/facilities?systemId=authored/sol&bodyId=moon-moon&mode=civilization&observerId=civ-sol", JsonOptions);
            var stocks = lunaFacs.GetProperty("facilities")[0].GetProperty("stocks").EnumerateArray().ToArray();
            Assert.Contains(stocks, s => s.GetProperty("commodityId").GetString() == "titanium-alloy" && s.GetProperty("storedKg").GetDouble() > 500.0);
            Assert.Contains(stocks, s => s.GetProperty("commodityId").GetString() == "steel-alloy" && s.GetProperty("storedKg").GetDouble() > 400.0);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
