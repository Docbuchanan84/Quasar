using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Quasar.Server;

namespace Quasar.Simulation.Tests;

public sealed class ShellAndMultiscaleApiTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("quasar-shell-http-").FullName;

    [Fact]
    public async Task ShellStateTracksForegroundAndContinueAcrossLegacyAndSeededFamilies()
    {
        await using var host = await StartHost();

        var initial = await host.GetJson("/api/shell/state");
        Assert.False(initial.GetProperty("continueTarget").GetProperty("available").GetBoolean());
        Assert.Equal("none", initial.GetProperty("continueTarget").GetProperty("mode").GetString());
        Assert.Empty(initial.GetProperty("storedCampaigns").EnumerateArray());

        // Unknown /api/* routes keep 404 rather than falling back to SPA HTML.
        var unknownApi = await host.Client.GetAsync("/api/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, unknownApi.StatusCode);

        // Create a legacy campaign -> foreground switches to legacy and Continue attaches to active instance.
        var legacyStatus = initial.GetProperty("legacy");
        var createdLegacy = await host.PostJson("/api/campaigns/new", new
        {
            instanceId = legacyStatus.GetProperty("instanceId").GetString(),
            revision = legacyStatus.GetProperty("revision").GetInt64(),
            displayName = "Legacy Sol Run"
        }, HttpStatusCode.Created);
        var legacyId = createdLegacy.GetProperty("campaign").GetProperty("id").GetString();

        var afterLegacy = await host.GetJson("/api/shell/state");
        Assert.Equal("legacy", afterLegacy.GetProperty("foreground").GetProperty("family").GetString());
        Assert.Equal("attach-active", afterLegacy.GetProperty("continueTarget").GetProperty("mode").GetString());
        Assert.Equal(legacyId, afterLegacy.GetProperty("continueTarget").GetProperty("campaignId").GetString());

        // Create a seeded campaign -> foreground switches to seeded, both stored campaigns are listed.
        var createdSeeded = await host.PostJson("/api/universe/campaigns/new", new
        {
            displayName = "Seeded Frontier",
            seedHex = "0123456789abcdef0123456789abcdef",
            presetId = "dev-small",
            activateSol = true
        }, HttpStatusCode.Created);
        var seededId = createdSeeded.GetProperty("campaign").GetProperty("id").GetString();

        var afterSeeded = await host.GetJson("/api/shell/state");
        Assert.Equal("seeded", afterSeeded.GetProperty("foreground").GetProperty("family").GetString());
        Assert.Equal("attach-active", afterSeeded.GetProperty("continueTarget").GetProperty("mode").GetString());
        Assert.Equal(seededId, afterSeeded.GetProperty("continueTarget").GetProperty("campaignId").GetString());
        var stored = afterSeeded.GetProperty("storedCampaigns").EnumerateArray().ToArray();
        Assert.Equal(2, stored.Length);
        Assert.Contains(stored, s => s.GetProperty("family").GetString() == "legacy" && s.GetProperty("id").GetString() == legacyId);
        Assert.Contains(stored, s => s.GetProperty("family").GetString() == "seeded" && s.GetProperty("id").GetString() == seededId);

        // Switching foreground explicitly back to legacy updates Continue without touching either active session.
        await host.PostJson("/api/shell/foreground", new { family = "legacy", campaignId = legacyId });
        var switched = await host.GetJson("/api/shell/state");
        Assert.Equal("legacy", switched.GetProperty("continueTarget").GetProperty("family").GetString());
        Assert.Equal("attach-active", switched.GetProperty("continueTarget").GetProperty("mode").GetString());
    }

    [Fact]
    public async Task MultiscaleAdaptersExposeAabbNearestReferenceFramesAndSpacecraftVisibility()
    {
        await using var host = await StartHost();

        var created = await host.PostJson("/api/universe/campaigns/new", new
        {
            displayName = "Multiscale API Check",
            seedHex = "0123456789abcdef0123456789abcdef",
            presetId = "dev-small",
            activateSol = true
        }, HttpStatusCode.Created);
        var initialBuilt = created.GetProperty("cataloguesMaterialized").GetInt64();

        // H2: Partial AABB parameters fail with 400.
        await host.GetJson("/api/universe/galaxy?mode=omniscient&minX=-5&maxX=5",
            developerView: true, expected: HttpStatusCode.BadRequest);

        // H2: AABB query returns systems strictly inside the box without building dormant catalogues.
        var aabb = await host.GetJson(
            "/api/universe/galaxy?mode=omniscient&minX=-8&minY=-8&minZ=-8&maxX=8&maxY=8&maxZ=8&limit=100&includeSummary=false",
            developerView: true);
        var aabbItems = aabb.GetProperty("items").EnumerateArray().ToArray();
        Assert.NotEmpty(aabbItems);
        foreach (var item in aabbItems)
        {
            var x = item.GetProperty("xParsecs").GetDouble();
            var y = item.GetProperty("yParsecs").GetDouble();
            var z = item.GetProperty("zParsecs").GetDouble();
            Assert.InRange(x, -8.0, 8.0);
            Assert.InRange(y, -8.0, 8.0);
            Assert.InRange(z, -8.0, 8.0);
        }

        // H2: Nearest-system query returns distance-ordered results and respects civilization visibility.
        var nearestOmni = await host.GetJson(
            "/api/universe/galaxy/nearest?mode=omniscient&x=0&y=0&z=0&maxRadiusParsecs=10&count=5&includeSummary=false",
            developerView: true);
        var nearestItems = nearestOmni.GetProperty("items").EnumerateArray().ToArray();
        Assert.True(nearestItems.Length >= 2);
        Assert.Equal("authored/sol", nearestItems[0].GetProperty("systemId").GetString());

        var nearestCiv = await host.GetJson(
            "/api/universe/galaxy/nearest?mode=civilization&observerId=civ-sol&x=0&y=0&z=0&maxRadiusParsecs=10&count=5&includeSummary=false");
        Assert.Single(nearestCiv.GetProperty("items").EnumerateArray());

        // Zero extra dormant catalogues built by AABB + nearest queries with includeSummary=false.
        var statusAfterGalaxy = await host.GetJson("/api/universe/status");
        Assert.Equal(initialBuilt, statusAfterGalaxy.GetProperty("cataloguesMaterialized").GetInt64());

        // H3: Sol definition exposes rotated SolFrame; generated system exposes aligned frame.
        var solDef = await host.GetJson("/api/universe/system/definition?systemId=authored%2Fsol&mode=civilization&observerId=civ-sol");
        var solFrame = solDef.GetProperty("frame");
        var solX = solFrame.GetProperty("xAxis");
        Assert.True(Math.Abs(solX.GetProperty("x").GetDouble() - (-0.0548755604162154)) < 1e-12);

        var genItem = nearestItems.First(i => !i.GetProperty("isAuthored").GetBoolean());
        var genId = genItem.GetProperty("systemId").GetString()!;
        var gx = genItem.GetProperty("sectorX").GetInt32();
        var gy = genItem.GetProperty("sectorY").GetInt32();
        var gz = genItem.GetProperty("sectorZ").GetInt32();
        var genDef = await host.GetJson(
            $"/api/universe/system/definition?systemId={Uri.EscapeDataString(genId)}&mode=omniscient&sectorX={gx}&sectorY={gy}&sectorZ={gz}",
            developerView: true);
        var genFrame = genDef.GetProperty("frame");
        Assert.Equal(1.0, genFrame.GetProperty("xAxis").GetProperty("x").GetDouble(), 12);
        Assert.Equal(0.0, genFrame.GetProperty("xAxis").GetProperty("y").GetDouble(), 12);

        // H4 + H5: Activate generated system with scout ship; detected-only civ-sol must NOT see spacecraft, visited DOES.
        var status = await host.GetJson("/api/universe/status");
        var activated = await host.PostJson("/api/universe/system/activate", new
        {
            instanceId = status.GetProperty("instanceId").GetString(),
            revision = status.GetProperty("revision").GetInt64(),
            systemId = genId,
            targetScopeSystemId = genId,
            sectorX = gx,
            sectorY = gy,
            sectorZ = gz,
            includeScoutShip = true
        });
        var detectedStatus = await host.PostJson("/api/universe/knowledge/survey", new
        {
            instanceId = activated.GetProperty("instanceId").GetString(),
            revision = activated.GetProperty("revision").GetInt64(),
            observerId = "civ-sol",
            systemId = genId,
            level = "detected",
            sectorX = gx,
            sectorY = gy,
            sectorZ = gz
        });

        var detectedSnap = await host.GetJson(
            $"/api/universe/system/snapshot?systemId={Uri.EscapeDataString(genId)}&mode=civilization&observerId=civ-sol&sectorX={gx}&sectorY={gy}&sectorZ={gz}");
        Assert.Empty(detectedSnap.GetProperty("spacecraft").EnumerateArray());

        await host.PostJson("/api/universe/knowledge/survey", new
        {
            instanceId = detectedStatus.GetProperty("instanceId").GetString(),
            revision = detectedStatus.GetProperty("revision").GetInt64(),
            observerId = "civ-sol",
            systemId = genId,
            level = "visited",
            sectorX = gx,
            sectorY = gy,
            sectorZ = gz
        });

        var visitedSnap = await host.GetJson(
            $"/api/universe/system/snapshot?systemId={Uri.EscapeDataString(genId)}&mode=civilization&observerId=civ-sol&sectorX={gx}&sectorY={gy}&sectorZ={gz}");
        Assert.Single(visitedSnap.GetProperty("spacecraft").EnumerateArray());

        // H5: Read-only events endpoint succeeds and respects observer scope.
        var events = await host.GetJson("/api/universe/events?mode=civilization&observerId=civ-sol&limit=20");
        Assert.Equal("civilization", events.GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Array, events.GetProperty("items").ValueKind);
    }

    [Fact]
    public async Task SaveAsCreatesSeparateCampaignAndCheckpointsAreDiscoverableAndLoadable()
    {
        await using var host = await StartHost();

        var created = await host.PostJson("/api/universe/campaigns/new", new
        {
            displayName = "Original Frontier",
            presetId = "dev-small",
            seedHex = "00112233445566778899aabbccddeeff",
            activateSol = true
        }, HttpStatusCode.Created);
        var originalId = created.GetProperty("campaign").GetProperty("id").GetString()!;

        var adv1 = await host.PostJson("/api/universe/clock/advance", new
        {
            instanceId = created.GetProperty("instanceId").GetString(),
            revision = created.GetProperty("revision").GetInt64(),
            deltaSeconds = 3600L
        });
        var status1 = adv1.GetProperty("status");
        var ticks1 = long.Parse(status1.GetProperty("atTicks").GetString()!);
        Assert.Equal(3600L * TimeSpan.TicksPerSecond, ticks1);

        var cpBefore = await host.PostJson("/api/universe/campaigns/save", new
        {
            instanceId = status1.GetProperty("instanceId").GetString(),
            revision = status1.GetProperty("revision").GetInt64(),
            label = "Before Jump"
        }, HttpStatusCode.Created);
        var cpBeforeId = cpBefore.GetProperty("id").GetString()!;

        var adv2 = await host.PostJson("/api/universe/clock/advance", new
        {
            instanceId = status1.GetProperty("instanceId").GetString(),
            revision = status1.GetProperty("revision").GetInt64(),
            deltaSeconds = 7200L
        });
        var status2 = adv2.GetProperty("status");

        await host.PostJson("/api/universe/campaigns/save", new
        {
            instanceId = status2.GetProperty("instanceId").GetString(),
            revision = status2.GetProperty("revision").GetInt64(),
            label = "After Jump"
        }, HttpStatusCode.Created);

        // /api/shell/state surfaces latest checkpoint label and count.
        var shell1 = await host.GetJson("/api/shell/state");
        var stored1 = shell1.GetProperty("storedCampaigns").EnumerateArray().ToList();
        var originalEntry = Assert.Single(stored1, s => s.GetProperty("id").GetString() == originalId);
        Assert.Equal("After Jump", originalEntry.GetProperty("latestCheckpointLabel").GetString());
        Assert.Equal(3, originalEntry.GetProperty("checkpointCount").GetInt32());

        // /api/campaigns/{id}/checkpoints lists all three checkpoints newest-first.
        var checkpointList = await host.GetJson($"/api/campaigns/{originalId}/checkpoints");
        var checkpoints = checkpointList.GetProperty("checkpoints").EnumerateArray().ToList();
        Assert.Equal(3, checkpoints.Count);
        Assert.Equal("After Jump", checkpoints[0].GetProperty("label").GetString());
        Assert.Equal("Before Jump", checkpoints[1].GetProperty("label").GetString());

        // Loading the earlier named checkpoint restores its simulation time.
        var reloaded = await host.PostJson("/api/universe/campaigns/load", new
        {
            instanceId = status2.GetProperty("instanceId").GetString(),
            revision = status2.GetProperty("revision").GetInt64(),
            campaignId = originalId,
            checkpointId = cpBeforeId
        });
        Assert.Equal(ticks1, long.Parse(reloaded.GetProperty("atTicks").GetString()!));

        // Seeded Save As New creates a separate stored campaign entry preserving current state.
        var forked = await host.PostJson("/api/universe/campaigns/save-as", new
        {
            instanceId = reloaded.GetProperty("instanceId").GetString(),
            revision = reloaded.GetProperty("revision").GetInt64(),
            displayName = "Forked Frontier"
        }, HttpStatusCode.Created);
        var forkedId = forked.GetProperty("campaign").GetProperty("id").GetString()!;
        Assert.NotEqual(originalId, forkedId);
        Assert.Equal(ticks1, long.Parse(forked.GetProperty("atTicks").GetString()!));

        var shell2 = await host.GetJson("/api/shell/state");
        var stored2 = shell2.GetProperty("storedCampaigns").EnumerateArray().ToList();
        Assert.Equal(2, stored2.Count);
        var forkedEntry = Assert.Single(stored2, s => s.GetProperty("id").GetString() == forkedId);
        Assert.Equal("Forked Frontier", forkedEntry.GetProperty("displayName").GetString());
        Assert.Equal("Forked Frontier", forkedEntry.GetProperty("latestCheckpointLabel").GetString());
        Assert.Equal(1, forkedEntry.GetProperty("checkpointCount").GetInt32());

        // Legacy Save As New also creates a distinct stored legacy campaign.
        var legacyStatus = await host.GetJson("/api/campaigns/status");
        var legacyCreated = await host.PostJson("/api/campaigns/new", new
        {
            instanceId = legacyStatus.GetProperty("instanceId").GetString(),
            revision = legacyStatus.GetProperty("revision").GetInt64(),
            displayName = "Sol Original"
        }, HttpStatusCode.Created);
        var legacyOriginalId = legacyCreated.GetProperty("campaign").GetProperty("id").GetString()!;

        var legacyForked = await host.PostJson("/api/campaigns/save-as", new
        {
            instanceId = legacyCreated.GetProperty("instanceId").GetString(),
            revision = legacyCreated.GetProperty("revision").GetInt64(),
            displayName = "Sol Copy"
        }, HttpStatusCode.Created);
        var legacyForkedId = legacyForked.GetProperty("campaign").GetProperty("id").GetString()!;
        Assert.NotEqual(legacyOriginalId, legacyForkedId);

        var shell3 = await host.GetJson("/api/shell/state");
        var stored3 = shell3.GetProperty("storedCampaigns").EnumerateArray().ToList();
        Assert.Equal(4, stored3.Count);
        Assert.Contains(stored3, s => s.GetProperty("id").GetString() == legacyForkedId
            && s.GetProperty("displayName").GetString() == "Sol Copy"
            && s.GetProperty("family").GetString() == "legacy");
    }

    private async Task<TestHost> StartHost()
    {
        var app = QuasarHost.Build([
            "--urls=http://127.0.0.1:0",
            $"--Persistence:DataRoot={root}",
            "--Quasar:Universe:AllowDeveloperOmniscient=true"
        ]);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new(app, new HttpClient { BaseAddress = new Uri(address) }, address);
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch { }
    }

    private sealed class TestHost(WebApplication app, HttpClient client, string origin) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public async Task<JsonElement> GetJson(string url, bool developerView = false, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (developerView) request.Headers.Add(UniverseEndpoints.DeveloperViewHeader, "1");
            using var response = await client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"GET {url} returned {(int)response.StatusCode}: {body}");
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.Clone();
        }

        public async Task<JsonElement> PostJson(string url, object payload, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(payload)
            };
            request.Headers.Add("Origin", origin);
            using var response = await client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"POST {url} returned {(int)response.StatusCode}: {body}");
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
