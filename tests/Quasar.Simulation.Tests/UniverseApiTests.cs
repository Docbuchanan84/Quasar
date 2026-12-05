using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Quasar.Server;

namespace Quasar.Simulation.Tests;

public sealed class UniverseApiTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("quasar-universe-http-").FullName;

    [Fact]
    public async Task ScopedReadsDoNotActivateContextsAndObserverVisibilityNeverLeaks()
    {
        await using var host = await StartHost(allowDeveloperOmniscient: true);

        // Create seeded campaign with Sol active.
        var created = await host.PostJson("/api/universe/campaigns/new", new
        {
            displayName = "Galaxy Test",
            seedHex = "0123456789abcdef0123456789abcdef",
            presetId = "dev-small",
            activateSol = true
        }, HttpStatusCode.Created);
        Assert.Equal(1, created.GetProperty("activeContextCount").GetInt32());

        // Privileged omniscient query requires X-Quasar-Developer-View: 1.
        await host.GetJson("/api/universe/galaxy?mode=omniscient&radiusParsecs=25&limit=50",
            expected: HttpStatusCode.Forbidden);

        // Bounds validation on radius and limit.
        await host.GetJson("/api/universe/galaxy?mode=civilization&radiusParsecs=999&limit=10",
            expected: HttpStatusCode.BadRequest);
        await host.GetJson("/api/universe/galaxy?mode=civilization&radiusParsecs=25&limit=500",
            expected: HttpStatusCode.BadRequest);

        // Omniscient query sees generated systems.
        var omniGalaxy = await host.GetJson("/api/universe/galaxy?mode=omniscient&radiusParsecs=25&limit=50",
            developerView: true);
        var omniItems = omniGalaxy.GetProperty("items").EnumerateArray().ToArray();
        Assert.True(omniItems.Length >= 5);

        // Pick a dormant generated system with a solid-surface planet.
        JsonElement targetSystem = default;
        string? solidBodyId = null;
        foreach (var item in omniItems)
        {
            if (item.GetProperty("isAuthored").GetBoolean()) continue;
            var sysId = item.GetProperty("systemId").GetString()!;
            var sx = item.GetProperty("sectorX").GetInt32();
            var sy = item.GetProperty("sectorY").GetInt32();
            var sz = item.GetProperty("sectorZ").GetInt32();
            var def = await host.GetJson($"/api/universe/system/definition?systemId={Uri.EscapeDataString(sysId)}&mode=omniscient&sectorX={sx}&sectorY={sy}&sectorZ={sz}",
                developerView: true);
            var body = def.GetProperty("bodies").EnumerateArray()
                .FirstOrDefault(b => b.GetProperty("hasSolidSurface").GetBoolean());
            if (body.ValueKind == JsonValueKind.Object)
            {
                targetSystem = item;
                solidBodyId = body.GetProperty("localId").GetString()!;
                break;
            }
        }
        Assert.NotNull(solidBodyId);
        var targetId = targetSystem.GetProperty("systemId").GetString()!;
        var targetEsc = Uri.EscapeDataString(targetId);
        var bodyEsc = Uri.EscapeDataString(solidBodyId!);
        var tx = targetSystem.GetProperty("sectorX").GetInt32();
        var ty = targetSystem.GetProperty("sectorY").GetInt32();
        var tz = targetSystem.GetProperty("sectorZ").GetInt32();
        var scopeQs = $"systemId={targetEsc}&sectorX={tx}&sectorY={ty}&sectorZ={tz}";
        var bodyQs = $"{scopeQs}&bodyId={bodyEsc}";

        // Read snapshot, geography metadata, point, and tile in omniscient mode.
        var omniSnap = await host.GetJson($"/api/universe/system/snapshot?mode=omniscient&{scopeQs}", developerView: true);
        Assert.False(omniSnap.GetProperty("isActive").GetBoolean());
        var omniGeo = await host.GetJson($"/api/universe/system/geography?mode=omniscient&{bodyQs}", developerView: true);
        Assert.True(omniGeo.GetProperty("hasTerrain").GetBoolean());
        var geoVersion = Uri.EscapeDataString(omniGeo.GetProperty("version").GetString()!);
        var omniTile = await host.GetJson($"/api/universe/system/geography/tiles/0/0/0?mode=omniscient&version={geoVersion}&{bodyQs}", developerView: true);
        Assert.Equal(33, omniTile.GetProperty("side").GetInt32());
        var omniPoint = await host.GetJson($"/api/universe/system/geography/point?mode=omniscient&latitudeDegrees=15&longitudeDegrees=40&version={geoVersion}&{bodyQs}", developerView: true);
        Assert.Equal(solidBodyId, omniPoint.GetProperty("bodyId").GetString());

        // Reading dormant systems & terrain MUST NOT activate simulation contexts!
        var statusAfterReads = await host.GetJson("/api/universe/status");
        Assert.Equal(1, statusAfterReads.GetProperty("activeContextCount").GetInt32());
        Assert.Equal(1, statusAfterReads.GetProperty("loadedContextCount").GetInt32());

        // Minimal civilization view initially sees ONLY Sol, never the unknown generated system (even though omniscient cached its tile!).
        var civGalaxy = await host.GetJson("/api/universe/galaxy?mode=civilization&observerId=civ-sol&radiusParsecs=25&limit=50");
        var civItems = civGalaxy.GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(civItems);
        Assert.Equal("authored/sol", civItems[0].GetProperty("systemId").GetString());

        await host.GetJson($"/api/universe/system/definition?mode=civilization&observerId=civ-sol&{scopeQs}",
            expected: HttpStatusCode.NotFound);
        await host.GetJson($"/api/universe/system/geography/tiles/0/0/0?mode=civilization&observerId=civ-sol&{bodyQs}",
            expected: HttpStatusCode.NotFound);

        // Record "detected" for civ-sol -> sees primary star only (planets/belts redacted), still 404 on surface geography.
        var afterDetect = await host.PostJson("/api/universe/knowledge/survey", new
        {
            instanceId = statusAfterReads.GetProperty("instanceId").GetString(),
            revision = statusAfterReads.GetProperty("revision").GetInt64(),
            observerId = "civ-sol",
            systemId = targetId,
            level = "detected",
            sectorX = tx,
            sectorY = ty,
            sectorZ = tz
        });
        var detectedDef = await host.GetJson($"/api/universe/system/definition?mode=civilization&observerId=civ-sol&{scopeQs}");
        Assert.Single(detectedDef.GetProperty("bodies").EnumerateArray());
        Assert.Empty(detectedDef.GetProperty("belts").EnumerateArray());
        await host.GetJson($"/api/universe/system/geography/tiles/0/0/0?mode=civilization&observerId=civ-sol&{bodyQs}",
            expected: HttpStatusCode.NotFound);

        // Two observers: civ-beta surveys the specific planet -> civ-beta succeeds while civ-sol still gets 404.
        var afterBetaSurvey = await host.PostJson("/api/universe/knowledge/survey", new
        {
            instanceId = afterDetect.GetProperty("instanceId").GetString(),
            revision = afterDetect.GetProperty("revision").GetInt64(),
            observerId = "civ-beta",
            systemId = targetId,
            level = "visited",
            localBodyId = solidBodyId,
            sectorX = tx,
            sectorY = ty,
            sectorZ = tz
        });
        var betaTile = await host.GetJson($"/api/universe/system/geography/tiles/0/0/0?mode=civilization&observerId=civ-beta&{bodyQs}");
        Assert.Equal(omniTile.GetProperty("heightsMetres").GetRawText(), betaTile.GetProperty("heightsMetres").GetRawText());
        await host.GetJson($"/api/universe/system/geography/tiles/0/0/0?mode=civilization&observerId=civ-sol&{bodyQs}",
            expected: HttpStatusCode.NotFound);

        // Stale revision and cross-scope commands are rejected.
        await host.PostJson("/api/universe/clock/advance", new
        {
            instanceId = afterDetect.GetProperty("instanceId").GetString(),
            revision = afterDetect.GetProperty("revision").GetInt64(), // stale!
            deltaSeconds = 60
        }, HttpStatusCode.Conflict);

        // Cross-scope body ID ("planet-earth" does not belong to generated system targetId).
        await host.PostJson("/api/universe/knowledge/survey", new
        {
            instanceId = afterBetaSurvey.GetProperty("instanceId").GetString(),
            revision = afterBetaSurvey.GetProperty("revision").GetInt64(),
            observerId = "civ-sol",
            systemId = targetId,
            level = "surveyed",
            localBodyId = "planet-earth",
            sectorX = tx,
            sectorY = ty,
            sectorZ = tz
        }, HttpStatusCode.BadRequest);

        // Cross-scope targetScopeSystemId mismatch rejected.
        await host.PostJson("/api/universe/system/activate", new
        {
            instanceId = afterBetaSurvey.GetProperty("instanceId").GetString(),
            revision = afterBetaSurvey.GetProperty("revision").GetInt64(),
            systemId = targetId,
            targetScopeSystemId = "authored/sol",
            sectorX = tx,
            sectorY = ty,
            sectorZ = tz
        }, HttpStatusCode.BadRequest);

        // Cross-origin POST rejected.
        using (var crossOrigin = await host.SendPost("/api/universe/clock/advance", new
        {
            instanceId = afterBetaSurvey.GetProperty("instanceId").GetString(),
            revision = afterBetaSurvey.GetProperty("revision").GetInt64(),
            deltaSeconds = 60
        }, "https://evil.example"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, crossOrigin.StatusCode);
        }

        // Activate target system, advance shared clock, save, restart host, and load seeded campaign.
        var activated = await host.PostJson("/api/universe/system/activate", new
        {
            instanceId = afterBetaSurvey.GetProperty("instanceId").GetString(),
            revision = afterBetaSurvey.GetProperty("revision").GetInt64(),
            systemId = targetId,
            targetScopeSystemId = targetId,
            sectorX = tx,
            sectorY = ty,
            sectorZ = tz,
            includeScoutShip = true
        });
        Assert.Equal(2, activated.GetProperty("activeContextCount").GetInt32());

        var advanced = await host.PostJson("/api/universe/clock/advance", new
        {
            instanceId = activated.GetProperty("instanceId").GetString(),
            revision = activated.GetProperty("revision").GetInt64(),
            deltaSeconds = 3600
        });
        var advancedStatus = advanced.GetProperty("status");
        var savedTicks = advancedStatus.GetProperty("atTicks").GetString();
        var campaignId = advancedStatus.GetProperty("campaign").GetProperty("id").GetString()!;

        await host.PostJson("/api/universe/campaigns/save", new
        {
            instanceId = advancedStatus.GetProperty("instanceId").GetString(),
            revision = advancedStatus.GetProperty("revision").GetInt64(),
            label = "Two active systems"
        }, HttpStatusCode.Created);

        // Verify host with AllowDeveloperOmniscient=false denies omniscient view even with header,
        // and that seeded campaigns never interfere with legacy Sol startup recovery or /api/campaigns.
        await using var lockedHost = await StartHost(allowDeveloperOmniscient: false);
        var legacyStatus = await lockedHost.GetJson("/api/campaigns/status");
        Assert.Equal(JsonValueKind.Null, legacyStatus.GetProperty("recoveryError").ValueKind);
        var legacyList = await lockedHost.GetJson("/api/campaigns");
        Assert.Empty(legacyList.EnumerateArray());

        var lockedStatus = await lockedHost.GetJson("/api/universe/status");
        Assert.False(lockedStatus.GetProperty("allowDeveloperOmniscient").GetBoolean());

        var loaded = await lockedHost.PostJson("/api/universe/campaigns/load", new
        {
            instanceId = lockedStatus.GetProperty("instanceId").GetString(),
            revision = lockedStatus.GetProperty("revision").GetInt64(),
            campaignId = Guid.Parse(campaignId)
        });
        Assert.Equal(savedTicks, loaded.GetProperty("atTicks").GetString());
        Assert.Equal(2, loaded.GetProperty("activeContextCount").GetInt32());

        await lockedHost.GetJson("/api/universe/galaxy?mode=omniscient&radiusParsecs=25&limit=10",
            developerView: true, expected: HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GalaxyGlanceSummaryRespectsVisibilityAndNeverActivatesContexts()
    {
        await using var host = await StartHost(allowDeveloperOmniscient: true);

        var created = await host.PostJson("/api/universe/campaigns/new", new
        {
            displayName = "Glance Test",
            seedHex = "0123456789abcdef0123456789abcdef",
            presetId = "dev-small",
            activateSol = true
        }, HttpStatusCode.Created);
        Assert.Equal(1, created.GetProperty("activeContextCount").GetInt32());

        // Default query (includeSummary omitted) keeps summary fields null.
        var rawGalaxy = await host.GetJson("/api/universe/galaxy?mode=omniscient&radiusParsecs=25&limit=50",
            developerView: true);
        var rawFirst = rawGalaxy.GetProperty("items").EnumerateArray().First();
        Assert.Equal(JsonValueKind.Null, rawFirst.GetProperty("spectralClass").ValueKind);
        Assert.Equal(JsonValueKind.Null, rawFirst.GetProperty("planetCount").ValueKind);
        Assert.Equal(JsonValueKind.Null, rawFirst.GetProperty("wetWorldCount").ValueKind);

        // includeSummary=true returns spectral + planet breakdown for Sol and generated systems without activating contexts.
        var omniGalaxy = await host.GetJson("/api/universe/galaxy?mode=omniscient&radiusParsecs=25&limit=50&includeSummary=true",
            developerView: true);
        var omniItems = omniGalaxy.GetProperty("items").EnumerateArray().ToArray();

        var sol = omniItems.Single(i => i.GetProperty("systemId").GetString() == "authored/sol");
        Assert.Equal("G2V", sol.GetProperty("spectralClass").GetString());
        Assert.Equal(8, sol.GetProperty("planetCount").GetInt32());
        Assert.Equal(1, sol.GetProperty("wetWorldCount").GetInt32());
        Assert.Equal(3, sol.GetProperty("rockyWorldCount").GetInt32());
        Assert.Equal(4, sol.GetProperty("giantWorldCount").GetInt32());

        var target = omniItems.First(i =>
            !i.GetProperty("isAuthored").GetBoolean() && i.GetProperty("planetCount").GetInt32() > 0);
        var targetId = target.GetProperty("systemId").GetString()!;
        var tx = target.GetProperty("sectorX").GetInt32();
        var ty = target.GetProperty("sectorY").GetInt32();
        var tz = target.GetProperty("sectorZ").GetInt32();
        Assert.False(string.IsNullOrWhiteSpace(target.GetProperty("spectralClass").GetString()));
        Assert.True(target.GetProperty("distanceLightYears").GetDouble() > 0);

        var statusAfterOmni = await host.GetJson("/api/universe/status");
        Assert.Equal(1, statusAfterOmni.GetProperty("activeContextCount").GetInt32());
        Assert.Equal(1, statusAfterOmni.GetProperty("loadedContextCount").GetInt32());

        // Detected-only civilization sees spectral class only; planets & environment breakdown are redacted.
        var afterDetect = await host.PostJson("/api/universe/knowledge/survey", new
        {
            instanceId = statusAfterOmni.GetProperty("instanceId").GetString(),
            revision = statusAfterOmni.GetProperty("revision").GetInt64(),
            observerId = "civ-sol",
            systemId = targetId,
            level = "detected",
            sectorX = tx,
            sectorY = ty,
            sectorZ = tz
        });
        var detectedGalaxy = await host.GetJson("/api/universe/galaxy?mode=civilization&observerId=civ-sol&radiusParsecs=25&limit=50&includeSummary=true");
        var detectedTarget = detectedGalaxy.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("systemId").GetString() == targetId);
        Assert.Equal(target.GetProperty("spectralClass").GetString(), detectedTarget.GetProperty("spectralClass").GetString());
        Assert.Equal(JsonValueKind.Null, detectedTarget.GetProperty("planetCount").ValueKind);
        Assert.Equal(JsonValueKind.Null, detectedTarget.GetProperty("moonCount").ValueKind);
        Assert.Equal(JsonValueKind.Null, detectedTarget.GetProperty("beltCount").ValueKind);
        Assert.Equal(JsonValueKind.Null, detectedTarget.GetProperty("wetWorldCount").ValueKind);
        Assert.Equal(JsonValueKind.Null, detectedTarget.GetProperty("rockyWorldCount").ValueKind);

        // Visited reveals body counts (planets/moons/belts) while still redacting environment breakdown.
        var afterVisit = await host.PostJson("/api/universe/knowledge/survey", new
        {
            instanceId = afterDetect.GetProperty("instanceId").GetString(),
            revision = afterDetect.GetProperty("revision").GetInt64(),
            observerId = "civ-sol",
            systemId = targetId,
            level = "visited",
            sectorX = tx,
            sectorY = ty,
            sectorZ = tz
        });
        var visitedGalaxy = await host.GetJson("/api/universe/galaxy?mode=civilization&observerId=civ-sol&radiusParsecs=25&limit=50&includeSummary=true");
        var visitedTarget = visitedGalaxy.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("systemId").GetString() == targetId);
        Assert.Equal(target.GetProperty("planetCount").GetInt32(), visitedTarget.GetProperty("planetCount").GetInt32());
        Assert.Equal(target.GetProperty("moonCount").GetInt32(), visitedTarget.GetProperty("moonCount").GetInt32());
        Assert.Equal(target.GetProperty("beltCount").GetInt32(), visitedTarget.GetProperty("beltCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, visitedTarget.GetProperty("wetWorldCount").ValueKind);
        Assert.Equal(JsonValueKind.Null, visitedTarget.GetProperty("frozenWorldCount").ValueKind);
        Assert.Equal(JsonValueKind.Null, visitedTarget.GetProperty("rockyWorldCount").ValueKind);
        Assert.Equal(JsonValueKind.Null, visitedTarget.GetProperty("giantWorldCount").ValueKind);

        // Surveyed reveals the full environment breakdown matching omniscient, still without activating contexts.
        await host.PostJson("/api/universe/knowledge/survey", new
        {
            instanceId = afterVisit.GetProperty("instanceId").GetString(),
            revision = afterVisit.GetProperty("revision").GetInt64(),
            observerId = "civ-sol",
            systemId = targetId,
            level = "surveyed",
            sectorX = tx,
            sectorY = ty,
            sectorZ = tz
        });
        var surveyedGalaxy = await host.GetJson("/api/universe/galaxy?mode=civilization&observerId=civ-sol&radiusParsecs=25&limit=50&includeSummary=true");
        var surveyedTarget = surveyedGalaxy.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("systemId").GetString() == targetId);
        Assert.Equal(target.GetProperty("wetWorldCount").GetInt32(), surveyedTarget.GetProperty("wetWorldCount").GetInt32());
        Assert.Equal(target.GetProperty("frozenWorldCount").GetInt32(), surveyedTarget.GetProperty("frozenWorldCount").GetInt32());
        Assert.Equal(target.GetProperty("rockyWorldCount").GetInt32(), surveyedTarget.GetProperty("rockyWorldCount").GetInt32());
        Assert.Equal(target.GetProperty("giantWorldCount").GetInt32(), surveyedTarget.GetProperty("giantWorldCount").GetInt32());

        var finalStatus = await host.GetJson("/api/universe/status");
        Assert.Equal(1, finalStatus.GetProperty("activeContextCount").GetInt32());
    }

    private async Task<TestHost> StartHost(bool allowDeveloperOmniscient)
    {
        var app = QuasarHost.Build([
            "--urls=http://127.0.0.1:0",
            $"--Persistence:DataRoot={root}",
            $"--Quasar:Universe:AllowDeveloperOmniscient={allowDeveloperOmniscient}"
        ]);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new TestHost(app, new Uri(address));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    private sealed class TestHost(WebApplication app, Uri baseUri) : IAsyncDisposable
    {
        private readonly HttpClient client = new() { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(15) };

        public async Task<JsonElement> GetJson(string path, bool developerView = false, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, path);
            if (developerView)
                req.Headers.Add(UniverseEndpoints.DeveloperViewHeader, "1");
            using var res = await client.SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();
            Assert.True(res.StatusCode == expected, $"GET {path} returned {(int)res.StatusCode}: {text}");
            return JsonDocument.Parse(text).RootElement.Clone();
        }

        public async Task<JsonElement> PostJson(string path, object body, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var res = await SendPost(path, body, baseUri.GetLeftPart(UriPartial.Authority));
            var text = await res.Content.ReadAsStringAsync();
            Assert.True(res.StatusCode == expected, $"POST {path} returned {(int)res.StatusCode}: {text}");
            return JsonDocument.Parse(text).RootElement.Clone();
        }

        public Task<HttpResponseMessage> SendPost(string path, object body, string origin)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = JsonContent.Create(body)
            };
            req.Headers.Add("Origin", origin);
            return client.SendAsync(req);
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
