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
public sealed class EconomyLunaPlayableLoopTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    [Fact]
    public async Task FirstPlayableLunaIndustrialLoopRunsEndToEndWithZeroDebugSpawns()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quasar-econ-d1-luna-{Guid.NewGuid():N}");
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

            // 1. Start new campaign using the Sol Industrialization (Luna Bootstrap) preset — ZERO debug commands!
            var createRes = await client.PostAsJsonAsync("/api/universe/campaigns/new", new
            {
                displayName = "Luna First Playable Loop",
                presetId = "sol-industrialization",
                seedHex = "d1010000000000000000000000000001",
                activateSol = true,
            });
            Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
            var status = await createRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            var instanceId = status.GetProperty("instanceId").GetString()!;
            var revision = status.GetProperty("revision").GetInt64();

            // Verify bootstrap assets on Luna: Lunar Base Alpha, Tranquillitatis Mine, PowerConduit, GradedRoad, Rover-1 Hauler.
            var facilitiesResp = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/economy/facilities?systemId=authored/sol&bodyId=moon-moon&mode=civilization&observerId=civ-sol", JsonOptions);
            var facs = facilitiesResp.GetProperty("facilities").EnumerateArray().ToArray();
            Assert.Equal(2, facs.Length);
            var hubId = facs.Single(f => f.GetProperty("name").GetString() == "Lunar Base Alpha").GetProperty("facilityId").GetString()!;
            var mineId = facs.Single(f => f.GetProperty("name").GetString() == "Tranquillitatis Mine").GetProperty("facilityId").GetString()!;

            var logResp = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/economy/logistics?systemId=authored/sol&bodyId=moon-moon&mode=civilization&observerId=civ-sol", JsonOptions);
            Assert.Equal(2, logResp.GetProperty("infrastructureLinks").GetArrayLength());
            var roverId = logResp.GetProperty("carriers")[0].GetProperty("entityId").GetString()!;

            // 2. Advance 8 hours so Tranquillitatis Mine extracts real lunar titanium-ilmenite ore.
            var adv1 = await client.PostAsJsonAsync("/api/universe/clock/advance", new { instanceId, revision, deltaSeconds = 8 * 3600 });
            Assert.Equal(HttpStatusCode.OK, adv1.StatusCode);
            revision = (await adv1.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("status").GetProperty("revision").GetInt64();

            async Task<string> DispatchRover(string originFacilityId, string destinationFacilityId)
            {
                var response = await client.PostAsJsonAsync("/api/universe/economy/logistics/haul", new
                {
                    instanceId,
                    revision,
                    systemId = "authored/sol",
                    bodyId = "moon-moon",
                    carrierEntityId = roverId,
                    originFacilityId,
                    destinationFacilityId,
                    commodityId = "titanium-ilmenite",
                    targetMassKg = 4_000.0,
                    repeat = true,
                    mode = "civilization",
                    observerId = "civ-sol",
                });
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                var result = await response.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
                revision = result.GetProperty("revision").GetInt64();
                return result.GetProperty("order").GetProperty("orderId").GetString()!;
            }

            // 3. Cancel a backwards haul using Unit Movement's Cancel Orders, then dispatch the corrected route.
            var wrongHaulId = await DispatchRover(hubId, mineId);
            var cancellation = await client.PostAsJsonAsync("/api/universe/system/planetary/order", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "moon-moon",
                entityId = roverId,
                operation = "cancel",
            });
            Assert.Equal(HttpStatusCode.OK, cancellation.StatusCode);
            var cancelledUnit = await cancellation.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            revision = cancelledUnit.GetProperty("revision").GetInt64();
            var logisticsAfterCancel = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/economy/logistics?systemId=authored/sol&bodyId=moon-moon", JsonOptions);
            var cancelledHaul = Assert.Single(logisticsAfterCancel.GetProperty("transportOrders").EnumerateArray());
            Assert.Equal(wrongHaulId, cancelledHaul.GetProperty("orderId").GetString());
            Assert.Equal("Cancelled", cancelledHaul.GetProperty("state").GetString());
            var correctedHaulId = await DispatchRover(mineId, hubId);

            // 4. Queue refining (ilmenite -> titanium + steel + oxygen) & fabrication (structural-frames) + expand storage on Lunar Base Alpha!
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

            var ord2 = await client.PostAsJsonAsync("/api/universe/economy/facilities/order/set", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "moon-moon",
                facilityId = hubId,
                recipeId = "fabricate-structural-frames",
                priority = 2,
                orderMode = "Continuous",
                mode = "civilization",
                observerId = "civ-sol",
            });
            Assert.Equal(HttpStatusCode.OK, ord2.StatusCode);
            revision = (await ord2.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();

            var expandRes = await client.PostAsJsonAsync("/api/universe/economy/facilities/module/queue", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "moon-moon",
                facilityId = hubId,
                blueprintId = "solar-power-array",
                scale = 1.0,
                mode = "civilization",
                observerId = "civ-sol",
            });
            Assert.Equal(HttpStatusCode.OK, expandRes.StatusCode);
            revision = (await expandRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();

            // 5. Advance 36 simulated hours -> rover executes multiple repeat haul trips, smelter refines ore,
            //    fabricator builds fresh structural-frames, and solar-power-array expansion completes construction!
            var adv2 = await client.PostAsJsonAsync("/api/universe/clock/advance", new { instanceId, revision, deltaSeconds = 36 * 3600 });
            Assert.Equal(HttpStatusCode.OK, adv2.StatusCode);

            var postLog = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/economy/logistics?systemId=authored/sol&bodyId=moon-moon&mode=civilization&observerId=civ-sol", JsonOptions);
            var orderState = postLog.GetProperty("transportOrders").EnumerateArray()
                .Single(order => order.GetProperty("orderId").GetString() == correctedHaulId);
            Assert.True(orderState.GetProperty("tripsCompleted").GetInt32() >= 2,
                $"Expected >=2 completed haul trips; got {orderState.GetProperty("tripsCompleted").GetInt32()} ({orderState.GetProperty("state").GetString()}: {orderState.GetProperty("statusMessage").GetString()}).");
            Assert.True(orderState.GetProperty("totalDeliveredKg").GetDouble() >= 6_000.0);

            var postFacs = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/economy/facilities?systemId=authored/sol&bodyId=moon-moon&mode=civilization&observerId=civ-sol", JsonOptions);
            var hub = postFacs.GetProperty("facilities").EnumerateArray()
                .Single(f => f.GetProperty("facilityId").GetString() == hubId);
            // Expansion solar-power-array completed -> power generated grew from 600 kW to 780 kW!
            Assert.Equal(0, hub.GetProperty("constructionQueue").GetArrayLength());
            Assert.True(hub.GetProperty("powerGeneratedKw").GetDouble() >= 779.0);
            // Fresh titanium-alloy, oxygen, and structural-frames produced from hauled lunar ore!
            var stocks = hub.GetProperty("stocks").EnumerateArray().ToArray();
            Assert.Contains(stocks, s => s.GetProperty("commodityId").GetString() == "titanium-alloy" && s.GetProperty("storedKg").GetDouble() > 500.0);
            Assert.Contains(stocks, s => s.GetProperty("commodityId").GetString() == "oxygen" && s.GetProperty("storedKg").GetDouble() > 500.0);
            Assert.Contains(stocks, s => s.GetProperty("commodityId").GetString() == "structural-frames" && s.GetProperty("storedKg").GetDouble() > 2_500.0);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void LogisticsConservesMassUnderContentionBlockedStorageCancelAndMidTransitRestart()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quasar-econ-d1-edge-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var manifest = UniversePresets.CreateManifest(new UniverseSeed("d1020000000000000000000000000002"), UniversePresets.DevSmall);
            var campaign = SeededCampaign.Create(manifest);
            campaign.SeedSolIndustrializationLunaBootstrap();
            var sol = GalacticSectorRegistry.AuthoredSol;

            var facs = campaign.GetBodyFacilities(sol.Id, "moon-moon");
            var hubId = facs.Single(f => f.ProjectedFacility.Name == "Lunar Base Alpha").ProjectedFacility.FacilityId;
            var mineId = facs.Single(f => f.ProjectedFacility.Name == "Tranquillitatis Mine").ProjectedFacility.FacilityId;
            var rover1 = campaign.GetPlanetaryEntities(sol.Id, "moon-moon").Single(e => e.Kind == PlanetaryEntityKind.CargoRover);

            // Seed exact 6,000 kg iron-oxide-ore at Mine and deploy a second rover at Mine to test anti-double-allocation.
            campaign.DepositFacilityStock(mineId, EconomyMaterials.IronOxideOre, 6_000.0);
            var lunaWorld = campaign.InspectBodyGeography(sol, "moon-moon");
            var rover2 = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld,
                PlanetaryEntityKind.CargoRover, rover1.Location, 0, label: "Rover-2");

            // Both rovers request 4,000 kg from 6,000 kg total -> Rover-1 reserves 4,000 kg, Rover-2 can only reserve remaining 2,000 kg!
            var order1 = campaign.AssignTerrestrialHaulOrder("civ-sol", sol, "moon-moon", rover1.Id, mineId, hubId, EconomyMaterials.IronOxideOre, 4_000, repeat: false);
            var order2 = campaign.AssignTerrestrialHaulOrder("civ-sol", sol, "moon-moon", rover2.Id, mineId, hubId, EconomyMaterials.IronOxideOre, 4_000, repeat: false);
            Assert.Equal(TransportOrderState.Loading, order1.State);
            Assert.Equal(4_000.0, order1.ReservedMassKg, 2);
            Assert.Equal(TransportOrderState.Loading, order2.State);
            Assert.Equal(2_000.0, order2.ReservedMassKg, 2);

            campaign.StopPlanetaryEntity(sol.Id, "moon-moon", rover2.Id, lunaWorld, "cancel");
            var mineAfterCancel = campaign.TryGetFacilityState(mineId)!.ProjectedFacility;
            Assert.Equal(4_000.0, mineAfterCancel.Inventory.ReservedKg(EconomyMaterials.IronOxideOre), 2);
            order2 = campaign.AssignTerrestrialHaulOrder("civ-sol", sol, "moon-moon", rover2.Id, mineId, hubId, EconomyMaterials.IronOxideOre, 4_000, repeat: false);
            Assert.Equal(2_000.0, order2.ReservedMassKg, 2);

            // Advance 15 minutes so both finish loading and are InTransit, then cancel Rover-2 mid-transit -> 2,000 kg retained in hold!
            campaign.AdvanceTo(15 * TimeSpan.TicksPerMinute);
            var rover2AfterCancel = campaign.StopPlanetaryEntity(sol.Id, "moon-moon", rover2.Id, lunaWorld, "cancel");
            var cancelled2 = campaign.GetBodyTransportOrders(sol.Id, "moon-moon").Single(order => order.OrderId == order2.OrderId);
            Assert.Equal(TransportOrderState.Cancelled, cancelled2.State);
            Assert.Null(rover2AfterCancel.ActiveRoute);
            Assert.Equal(2_000.0, rover2AfterCancel.CargoHold!.StoredKg(EconomyMaterials.IronOxideOre), 2);

            // Persist mid-transit Rover-1 to SQLite, reload, finish trip -> exact 4,000 kg delivered to Hub!
            var store = new SqliteCampaignStore(tempDir);
            var info = store.CreateSeededCampaign("Mid-Transit Logistics", "test", campaign);
            var reloaded = store.LoadLatestValidSeededCheckpoint(info.Id).Checkpoint!.Campaign;
            reloaded.AdvanceTo(6 * TimeSpan.TicksPerHour);

            var hubAfter = reloaded.TryGetFacilityState(hubId)!;
            var mineAfter = reloaded.TryGetFacilityState(mineId)!;
            var r2Reloaded = reloaded.GetPlanetaryEntities(sol.Id, "moon-moon").Single(e => e.Id == rover2.Id);
            var totalConserved = hubAfter.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.IronOxideOre)
                + mineAfter.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.IronOxideOre)
                + r2Reloaded.CargoHold!.StoredKg(EconomyMaterials.IronOxideOre);
            Assert.Equal(6_000.0, totalConserved, 2);
            Assert.Equal(4_000.0, hubAfter.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.IronOxideOre), 2);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void PowerConduitSharesSurplusPowerAndRepeatHaulReusesCachedRouteGeometry()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("d1030000000000000000000000000003"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        campaign.SeedSolIndustrializationLunaBootstrap();
        var sol = GalacticSectorRegistry.AuthoredSol;

        var facs = campaign.GetBodyFacilities(sol.Id, "moon-moon");
        var hubId = facs.Single(f => f.ProjectedFacility.Name == "Lunar Base Alpha").ProjectedFacility.FacilityId;
        var mineId = facs.Single(f => f.ProjectedFacility.Name == "Tranquillitatis Mine").ProjectedFacility.FacilityId;

        // Tranquillitatis Mine has NO reactor of its own, yet receives surplus power over the PowerConduit from Lunar Base Alpha!
        var mineState = campaign.TryGetFacilityState(mineId)!;
        Assert.True(mineState.Flow.PowerGeneratedKw > 200.0, $"Expected PowerConduit to deliver surplus kW; got {mineState.Flow.PowerGeneratedKw}.");

        // Verify repeat hauling executes ONLY 1 Auto A* search across multiple round trips!
        campaign.DepositFacilityStock(mineId, EconomyMaterials.TitaniumIlmenite, 30_000.0);
        var rover = campaign.GetPlanetaryEntities(sol.Id, "moon-moon").Single(e => e.Kind == PlanetaryEntityKind.CargoRover);
        var autoBefore = campaign.LogisticsAutoRouteComputations;
        var order = campaign.AssignTerrestrialHaulOrder("civ-sol", sol, "moon-moon", rover.Id, mineId, hubId,
            EconomyMaterials.TitaniumIlmenite, 5_000, repeat: true);

        campaign.AdvanceTo(36 * TimeSpan.TicksPerHour);
        var afterOrder = campaign.GetBodyTransportOrders(sol.Id, "moon-moon").Single(o => o.OrderId == order.OrderId);
        Assert.True(afterOrder.TripsCompleted >= 4, $"Expected >= 4 repeat trips; got {afterOrder.TripsCompleted}.");
        Assert.Equal(autoBefore + 1, campaign.LogisticsAutoRouteComputations);
    }
}
