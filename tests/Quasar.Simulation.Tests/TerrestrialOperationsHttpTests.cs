using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Quasar.Server;

namespace Quasar.Simulation.Tests;

public sealed class TerrestrialOperationsHttpTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("quasar-terrestrial-http-").FullName;

    [Fact]
    public async Task EndToEndTerrestrialApiEnforcesAuthorityVisibilityScopeAndPersistence()
    {
        var seedHex = "0123456789abcdef0123456789abcdef";
        var manifest = UniversePresets.CreateManifest(new UniverseSeed(seedHex), UniversePresets.DevMedium);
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

        GeodeticPosition? land = null;
        GeodeticPosition? ocean = null;
        for (var i = 0; i < backbone.CellCount && (land is null || ocean is null); i++)
        {
            var pt = backbone.CellCenterGeodetic(i) with { HeightKm = 0 };
            var env = PlanetaryEnvironment.At(world, pt);
            if (land is null && env.Water.Coverage == PlanetaryWaterCoverage.Dry && env.Surface.EllipsoidHeightKm is > 0.2 and < 1.5)
                land = pt;
            if (ocean is null && env.Water.Coverage == PlanetaryWaterCoverage.Ocean
                && env.Water.Liquid is PlanetaryLiquid.Water or PlanetaryLiquid.Brine
                && env.Water.LiquidDepthKm is > 0.5)
                ocean = pt;
        }
        Assert.NotNull(land);
        Assert.NotNull(ocean);

        var sysId = wetCat.Definition.Id.Value;
        var sx = wetCat.Summary.Sector.X;
        var sy = wetCat.Summary.Sector.Y;
        var sz = wetCat.Summary.Sector.Z;
        var bodyId = wetDesc.LocalId;
        var scopeQs = $"systemId={Uri.EscapeDataString(sysId)}&sectorX={sx}&sectorY={sy}&sectorZ={sz}";

        string aircraftId;
        string campaignId;

        await using (var host = await StartHost())
        {
            var created = await host.PostJson("/api/universe/campaigns/new", new
            {
                displayName = "Terrestrial HTTP Test",
                seedHex,
                presetId = "dev-medium",
                activateSol = true,
            }, HttpStatusCode.Created);
            var instanceId = created.GetProperty("instanceId").GetString()!;
            var revision = created.GetProperty("revision").GetInt64();
            campaignId = created.GetProperty("campaign").GetProperty("id").GetString()!;

            // Civilization mode cannot read unsurveyed system terrestrial entities or summary
            await host.GetJson($"/api/universe/system/planetary/entities?{scopeQs}&bodyId={Uri.EscapeDataString(bodyId)}&mode=civilization&observerId=civ-sol",
                expected: HttpStatusCode.NotFound);

            // Omniscient mode places Tank Company, Naval Ship, Submarine, Atmospheric Craft, and Facility
            var landLat = double.RadiansToDegrees(land.Value.LatitudeRadians);
            var landLon = double.RadiansToDegrees(land.Value.LongitudeRadians);
            var oceanLat = double.RadiansToDegrees(ocean.Value.LatitudeRadians);
            var oceanLon = double.RadiansToDegrees(ocean.Value.LongitudeRadians);

            var tankResp = await host.PostJson("/api/universe/system/planetary/place", new
            {
                instanceId,
                revision,
                systemId = sysId,
                bodyId,
                sectorX = sx,
                sectorY = sy,
                sectorZ = sz,
                mode = "omniscient",
                observerId = "civ-sol",
                kind = "tankCompany",
                latitudeDegrees = landLat,
                longitudeDegrees = landLon,
                headingDegrees = 45,
                quantity = 14,
                label = "Alpha Company"
            }, HttpStatusCode.Created, developerView: true);
            revision = tankResp.GetProperty("revision").GetInt64();

            // Stale revision must be rejected with 409 Conflict
            await host.PostJson("/api/universe/system/planetary/place", new
            {
                instanceId,
                revision = revision - 1,
                systemId = sysId,
                bodyId,
                sectorX = sx,
                sectorY = sy,
                sectorZ = sz,
                mode = "omniscient",
                observerId = "civ-sol",
                kind = "surfaceFacility",
                latitudeDegrees = landLat,
                longitudeDegrees = landLon
            }, HttpStatusCode.Conflict, developerView: true);

            var shipResp = await host.PostJson("/api/universe/system/planetary/place", new
            {
                instanceId,
                revision,
                systemId = sysId,
                bodyId,
                sectorX = sx,
                sectorY = sy,
                sectorZ = sz,
                mode = "omniscient",
                observerId = "civ-sol",
                kind = "navalShip",
                latitudeDegrees = oceanLat,
                longitudeDegrees = oceanLon,
                headingDegrees = 90,
                label = "DDG-1"
            }, HttpStatusCode.Created, developerView: true);
            revision = shipResp.GetProperty("revision").GetInt64();

            var subResp = await host.PostJson("/api/universe/system/planetary/place", new
            {
                instanceId,
                revision,
                systemId = sysId,
                bodyId,
                sectorX = sx,
                sectorY = sy,
                sectorZ = sz,
                mode = "omniscient",
                observerId = "civ-sol",
                kind = "submarine",
                latitudeDegrees = oceanLat,
                longitudeDegrees = oceanLon,
                depthMetres = 120,
                label = "SSN-1"
            }, HttpStatusCode.Created, developerView: true);
            revision = subResp.GetProperty("revision").GetInt64();

            var airResp = await host.PostJson("/api/universe/system/planetary/place", new
            {
                instanceId,
                revision,
                systemId = sysId,
                bodyId,
                sectorX = sx,
                sectorY = sy,
                sectorZ = sz,
                mode = "omniscient",
                observerId = "civ-sol",
                kind = "atmosphericCraft",
                latitudeDegrees = landLat,
                longitudeDegrees = landLon,
                altitudeKm = 6.5,
                label = "Viper-1"
            }, HttpStatusCode.Created, developerView: true);
            revision = airResp.GetProperty("revision").GetInt64();
            aircraftId = airResp.GetProperty("editedEntityId").GetString()!;

            // Verify system snapshot NEVER leaks terrestrial entities into orbital spacecraft array!
            var snapshot = await host.GetJson($"/api/universe/system/snapshot?{scopeQs}&mode=omniscient", developerView: true);
            Assert.Empty(snapshot.GetProperty("spacecraft").EnumerateArray());

            // Verify terrestrial summary endpoint and system definition include all 4 domain counts
            var summary = await host.GetJson($"/api/universe/system/planetary/summary?{scopeQs}&mode=omniscient", developerView: true);
            var sumObj = summary.GetProperty("summary");
            Assert.Equal(4, sumObj.GetProperty("totalEntities").GetInt32());
            Assert.Equal(1, sumObj.GetProperty("groundUnits").GetInt32());
            Assert.Equal(1, sumObj.GetProperty("surfaceVessels").GetInt32());
            Assert.Equal(1, sumObj.GetProperty("submarines").GetInt32());
            Assert.Equal(1, sumObj.GetProperty("atmosphericCraft").GetInt32());

            // Verify global campaign asset directory (/api/universe/assets) finds all placed units across systems
            // while respecting observer visibility (civilization mode hides unsurveyed generated system!).
            var omniAssets = await host.GetJson("/api/universe/assets?mode=omniscient&observerId=civ-sol", developerView: true);
            Assert.Equal(4, omniAssets.GetProperty("totalTerrestrial").GetInt32());
            var assetSys = omniAssets.GetProperty("systems").EnumerateArray()
                .Single(s => s.GetProperty("systemId").GetString() == sysId);
            Assert.Equal(4, assetSys.GetProperty("terrestrialCount").GetInt32());
            var assetBody = Assert.Single(assetSys.GetProperty("bodies").EnumerateArray());
            Assert.Equal(bodyId, assetBody.GetProperty("bodyId").GetString());
            Assert.False(string.IsNullOrWhiteSpace(assetBody.GetProperty("bodyName").GetString()));
            Assert.Equal(4, assetBody.GetProperty("entries").GetArrayLength());

            var civAssets = await host.GetJson("/api/universe/assets?mode=civilization&observerId=civ-sol");
            Assert.DoesNotContain(civAssets.GetProperty("systems").EnumerateArray(),
                s => s.GetProperty("systemId").GetString() == sysId);

            // Verify galaxy query exposes terrestrialCount on the populated system for galactic map badges
            var galaxyPage = await host.GetJson("/api/universe/galaxy?mode=omniscient&radiusParsecs=50&limit=200&includeSummary=false", developerView: true);
            var galaxySys = galaxyPage.GetProperty("items").EnumerateArray()
                .FirstOrDefault(s => s.GetProperty("systemId").GetString() == sysId);
            if (galaxySys.ValueKind == JsonValueKind.Object)
                Assert.Equal(4, galaxySys.GetProperty("terrestrialCount").GetInt32());

            // Preview and commit a route order for Viper-1
            var airDest = PlanetaryGeodesics.DestinationPoint(land.Value, 0.4, 150.0, world.Shape!.EquatorialRadiusKm);
            var wp = new[] { new { id = "wp-1", latitudeDegrees = double.RadiansToDegrees(airDest.LatitudeRadians), longitudeDegrees = double.RadiansToDegrees(airDest.LongitudeRadians), isUserWaypoint = true, altitudeKm = 6.5 } };
            var preview = await host.PostJson("/api/universe/system/planetary/route/preview", new
            {
                systemId = sysId,
                bodyId,
                sectorX = sx,
                sectorY = sy,
                sectorZ = sz,
                mode = "omniscient",
                observerId = "civ-sol",
                entityId = aircraftId,
                waypoints = wp,
                routeMode = "Manual",
                orderedSpeedMps = 200.0,
                targetAltitudeKm = 6.5
            }, HttpStatusCode.OK, developerView: true);
            Assert.True(preview.GetProperty("isValid").GetBoolean());

            var ordered = await host.PostJson("/api/universe/system/planetary/order", new
            {
                instanceId,
                revision,
                systemId = sysId,
                bodyId,
                sectorX = sx,
                sectorY = sy,
                sectorZ = sz,
                mode = "omniscient",
                observerId = "civ-sol",
                entityId = aircraftId,
                operation = "route",
                waypoints = wp,
                routeMode = "Manual",
                orderedSpeedMps = 200.0,
                targetAltitudeKm = 6.5
            }, HttpStatusCode.OK, developerView: true);
            revision = ordered.GetProperty("revision").GetInt64();

            // Advance 1 hour and verify Viper-1 arrived & entered Loitering + recorded an event
            var adv = await host.PostJson("/api/universe/clock/advance", new { instanceId, revision, deltaSeconds = 3600 });
            revision = adv.GetProperty("status").GetProperty("revision").GetInt64();

            var afterAdv = await host.GetJson($"/api/universe/system/planetary/entities?{scopeQs}&bodyId={Uri.EscapeDataString(bodyId)}&mode=omniscient", developerView: true);
            var viper = afterAdv.GetProperty("entities").EnumerateArray().Single(e => e.GetProperty("id").GetString() == aircraftId);
            Assert.Equal("Loitering", viper.GetProperty("operationalState").GetString());

            var events = await host.GetJson("/api/universe/events?mode=omniscient&limit=20", developerView: true);
            Assert.Contains(events.GetProperty("items").EnumerateArray(), e => e.GetProperty("kind").GetString() == "terrestrial-arrival");

            // Save checkpoint
            await host.PostJson("/api/universe/campaigns/save", new { instanceId, revision, label = "After terrestrial flight" }, HttpStatusCode.Created);
        }

        // Reload in a brand new host process and verify all 4 entities + Viper-1's Loitering state survived!
        await using (var restarted = await StartHost())
        {
            var status = await restarted.GetJson("/api/universe/status");
            await restarted.PostJson("/api/universe/campaigns/load", new
            {
                instanceId = status.GetProperty("instanceId").GetString()!,
                revision = status.GetProperty("revision").GetInt64(),
                campaignId,
            });
            var reloaded = await restarted.GetJson($"/api/universe/system/planetary/entities?{scopeQs}&bodyId={Uri.EscapeDataString(bodyId)}&mode=omniscient", developerView: true);
            Assert.Equal(4, reloaded.GetProperty("entities").GetArrayLength());
            var viper = reloaded.GetProperty("entities").EnumerateArray().Single(e => e.GetProperty("id").GetString() == aircraftId);
            Assert.Equal("Loitering", viper.GetProperty("operationalState").GetString());
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
            try { Directory.Delete(root, recursive: true); } catch { }
    }

    private async Task<TestHost> StartHost()
    {
        var app = QuasarHost.Build([
            "--urls=http://127.0.0.1:0",
            $"--Persistence:DataRoot={root}",
            "--Quasar:Universe:AllowDeveloperOmniscient=true"
        ]);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Add("Origin", address.TrimEnd('/'));
        return new TestHost(app, client);
    }

    private sealed class TestHost(WebApplication app, HttpClient client) : IAsyncDisposable
    {
        public async Task<JsonElement> GetJson(string path, bool developerView = false, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, path);
            if (developerView) req.Headers.Add("X-Quasar-Developer-View", "1");
            using var res = await client.SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();
            Assert.True(res.StatusCode == expected, $"GET {path}: expected {expected}, got {res.StatusCode}: {text}");
            return string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
        }

        public async Task<JsonElement> PostJson(string path, object payload, HttpStatusCode expected = HttpStatusCode.OK, bool developerView = false)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(payload) };
            if (developerView) req.Headers.Add("X-Quasar-Developer-View", "1");
            using var res = await client.SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();
            Assert.True(res.StatusCode == expected, $"POST {path}: expected {expected}, got {res.StatusCode}: {text}");
            return string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
