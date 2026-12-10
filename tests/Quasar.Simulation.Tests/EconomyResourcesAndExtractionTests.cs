using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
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
public sealed class EconomyResourcesAndExtractionTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    [Fact]
    public void DepositGenerationIsDeterministicAcrossParallelCallsAndCacheEviction()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("b0010000000000000000000000000001"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;

        string ComputeDigest(string bodyId)
        {
            var idx = campaign.GetBodyDepositIndex(sol, bodyId);
            Assert.NotEmpty(idx.Deposits);
            var sb = new StringBuilder();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dep in idx.Deposits)
            {
                Assert.True(seenIds.Add(dep.DepositId), $"Duplicate deposit ID '{dep.DepositId}' on '{bodyId}'.");
                Assert.True(dep.InitialReserveKg > 0 && double.IsFinite(dep.InitialReserveKg));
                Assert.True(dep.RadiusKm > 0 && double.IsFinite(dep.RadiusKm));
                sb.Append(dep.DepositId).Append('|').Append(dep.CommodityId).Append('|')
                  .Append(dep.CentreLatitudeDegrees).Append('|').Append(dep.CentreLongitudeDegrees).Append('|')
                  .Append(dep.InitialReserveKg).Append('\n');
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        var baselineLuna = ComputeDigest("moon-moon");
        var baselineEarth = ComputeDigest("planet-earth");
        var baselineTitan = ComputeDigest("moon-titan");

        PlanetaryResourceCatalog.ClearCache();

        var parallelDigests = new string[6];
        Parallel.For(0, parallelDigests.Length, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i =>
        {
            parallelDigests[i] = ComputeDigest(i % 2 == 0 ? "moon-moon" : "moon-titan");
        });

        for (var i = 0; i < parallelDigests.Length; i++)
            Assert.Equal(i % 2 == 0 ? baselineLuna : baselineTitan, parallelDigests[i]);
        Assert.Equal(baselineEarth, ComputeDigest("planet-earth"));
    }

    [Fact]
    public void GeologicalRealismGuardsEnforceBiogenicAndVolatileConstraints()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("b0020000000000000000000000000002"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;

        // Non-biogenic worlds must NEVER spawn crude hydrocarbons.
        foreach (var deadWorld in new[] { "moon-moon", "planet-mars", "planet-mercury", "planet-venus", "moon-io", "moon-europa", "moon-titan" })
        {
            var idx = campaign.GetBodyDepositIndex(sol, deadWorld);
            Assert.DoesNotContain(idx.Deposits, d => d.CommodityId == EconomyMaterials.Hydrocarbons);
        }

        // Earth must include biogenic hydrocarbons and banded iron.
        var earthDeposits = campaign.GetBodyDepositIndex(sol, "planet-earth").Deposits;
        Assert.Contains(earthDeposits, d => d.CommodityId == EconomyMaterials.Hydrocarbons);
        Assert.Contains(earthDeposits, d => d.CommodityId == EconomyMaterials.IronOxideOre);

        // Luna must have polar cold-trap water-ice, mare titanium-ilmenite, surface & subterranean deposits, and zero atmosphere gas reservoirs.
        var lunaDeposits = campaign.GetBodyDepositIndex(sol, "moon-moon").Deposits;
        Assert.Contains(lunaDeposits, d => d.CommodityId == EconomyMaterials.WaterIce && Math.Abs(d.CentreLatitudeDegrees) >= 75.0);
        Assert.Contains(lunaDeposits, d => d.CommodityId == EconomyMaterials.TitaniumIlmenite && !d.RequiresSubterranean);
        Assert.Contains(lunaDeposits, d => d.RequiresSubterranean);

        var lunaWorld = campaign.InspectBodyGeography(sol, "moon-moon");
        var lunaPt = new GeodeticPosition(0, 0, 0);
        var lunaSample = PlanetaryEnvironment.At(lunaWorld, lunaPt, 5.0);
        Assert.Empty(PlanetaryResourceCatalog.EvaluateEnvironmentalReservoirs(lunaWorld, lunaPt, lunaSample));

        // Jupiter (1-bar pressure level) has zero solid deposits and positive H2/He gas reservoirs.
        var jupiterDeposits = campaign.GetBodyDepositIndex(sol, "planet-jupiter").Deposits;
        Assert.Empty(jupiterDeposits);
        var jupiterWorld = campaign.InspectBodyGeography(sol, "planet-jupiter");
        var jupiterPt = new GeodeticPosition(0, 0, 0);
        var jupiterSample = PlanetaryEnvironment.At(jupiterWorld, jupiterPt, 0.0);
        var jupiterReservoirs = PlanetaryResourceCatalog.EvaluateEnvironmentalReservoirs(jupiterWorld, jupiterPt, jupiterSample);
        Assert.Contains(jupiterReservoirs, r => r.CommodityId == EconomyMaterials.Hydrogen && r.Phase == PlanetaryMaterialPhase.Gas && r.MaxRateKgPerHourPerUnit > 0);
        Assert.Contains(jupiterReservoirs, r => r.CommodityId == EconomyMaterials.Helium && r.Phase == PlanetaryMaterialPhase.Gas && r.MaxRateKgPerHourPerUnit > 0);

        // Titan has atmospheric N2/CH4 reservoirs and cryogenic liquid-methane on methane seas/lakes.
        var titanWorld = campaign.InspectBodyGeography(sol, "moon-titan");
        var foundMethaneSea = false;
        var foundAtmoMethane = false;
        for (var lat = -75; lat <= 75 && !foundMethaneSea; lat += 15)
        {
            for (var lon = -165; lon <= 165 && !foundMethaneSea; lon += 15)
            {
                var pt = new GeodeticPosition(double.DegreesToRadians(lat), double.DegreesToRadians(lon), 0);
                var sample = PlanetaryEnvironment.At(titanWorld, pt, 5.0);
                var reservoirs = PlanetaryResourceCatalog.EvaluateEnvironmentalReservoirs(titanWorld, pt, sample);
                if (reservoirs.Any(r => r.CommodityId == EconomyMaterials.Methane && r.Phase == PlanetaryMaterialPhase.Gas))
                    foundAtmoMethane = true;
                if (reservoirs.Any(r => r.CommodityId == EconomyMaterials.LiquidMethane && r.Phase == PlanetaryMaterialPhase.Liquid))
                    foundMethaneSea = true;
            }
        }
        Assert.True(foundAtmoMethane, "Expected Titan to expose atmospheric CH4 gas reservoir.");
        Assert.True(foundMethaneSea, "Expected Titan methane sea/lake to expose liquid-methane pumping reservoir.");
    }

    [Fact]
    public async Task ObserverAntiLeakGatesPointTileAndResourceEndpointsAcrossSurveyProgression()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quasar-econ-b-http-{Guid.NewGuid():N}");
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

            // Create new seeded campaign.
            var createRes = await client.PostAsJsonAsync("/api/universe/campaigns/new", new
            {
                displayName = "Economy B Anti-Leak",
                presetId = "dev-small",
                seedHex = "b0030000000000000000000000000003",
                activateSol = true,
            });
            Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
            var status = await createRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            var instanceId = status.GetProperty("instanceId").GetString()!;
            var revision = status.GetProperty("revision").GetInt64();

            // 1. Materials catalog endpoint returns V1 commodities spanning Solid, Liquid, Gas.
            var materials = await client.GetFromJsonAsync<JsonElement[]>("/api/universe/economy/materials", JsonOptions);
            Assert.NotNull(materials);
            Assert.True(materials!.Length >= 20);
            Assert.Contains(materials, m => string.Equals(m.GetProperty("phase").GetString(), "gas", StringComparison.OrdinalIgnoreCase));

            // 2. Fetch Mars omniscient resources + tile FIRST (warming the tile cache with omniscient truth!).
            using var omniReq = new HttpRequestMessage(HttpMethod.Get,
                "/api/universe/economy/resources?systemId=authored/sol&bodyId=planet-mars&mode=omniscient");
            omniReq.Headers.Add(UniverseEndpoints.DeveloperViewHeader, "1");
            var omniRes = await client.SendAsync(omniReq);
            Assert.Equal(HttpStatusCode.OK, omniRes.StatusCode);
            Assert.True(omniRes.Headers.CacheControl!.NoStore);
            var omniBody = await omniRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            Assert.NotEmpty(omniBody.GetProperty("environmentalReservoirs").EnumerateArray());
            var omniDeposits = omniBody.GetProperty("deposits");
            Assert.True(omniDeposits.GetArrayLength() > 0);
            var firstMarsDep = omniDeposits[0];
            var depLat = firstMarsDep.GetProperty("centreLatitudeDegrees").GetDouble();
            var depLon = firstMarsDep.GetProperty("centreLongitudeDegrees").GetDouble();

            var marsGeoMeta = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/system/geography?systemId=authored/sol&bodyId=planet-mars&mode=civilization&observerId=civ-sol", JsonOptions);
            var version = marsGeoMeta.GetProperty("version").GetString()!;

            using var omniTileReq = new HttpRequestMessage(HttpMethod.Get,
                $"/api/universe/system/geography/tiles/0/0/0?systemId=authored/sol&bodyId=planet-mars&version={Uri.EscapeDataString(version)}&mode=omniscient");
            omniTileReq.Headers.Add(UniverseEndpoints.DeveloperViewHeader, "1");
            var omniTileRes = await client.SendAsync(omniTileReq);
            Assert.Equal(HttpStatusCode.OK, omniTileRes.StatusCode);
            Assert.True(omniTileRes.Headers.CacheControl!.NoStore);
            var omniTile = await omniTileRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            Assert.Contains(omniTile.GetProperty("resourceAbundance").EnumerateArray(), v => v.GetInt32() > 0);

            // 3. Civilization observer on unsurveyed Mars must receive ZERO deposits, ZERO point occurrences, and ZERO tile leaks!
            var civRes = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/economy/resources?systemId=authored/sol&bodyId=planet-mars&mode=civilization&observerId=civ-sol", JsonOptions);
            Assert.Equal("None", civRes.GetProperty("bodySurveyLevel").GetString());
            Assert.Equal(0, civRes.GetProperty("deposits").GetArrayLength());
            Assert.Empty(civRes.GetProperty("environmentalReservoirs").EnumerateArray());
            using var otherObserver = await client.GetAsync(
                "/api/universe/economy/resources?systemId=authored/sol&bodyId=planet-mars&observerId=civ-other");
            Assert.Equal(HttpStatusCode.NotFound, otherObserver.StatusCode);

            using var guess = await client.PostAsJsonAsync("/api/universe/economy/survey/start", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "planet-mars",
                kind = "SurfaceProspect",
                targetDepositId = firstMarsDep.GetProperty("depositId").GetString(),
            });
            Assert.Equal(HttpStatusCode.BadRequest, guess.StatusCode);

            var civPoint = await client.GetFromJsonAsync<JsonElement>(
                $"/api/universe/system/geography/point?systemId=authored/sol&bodyId=planet-mars&latitudeDegrees={depLat}&longitudeDegrees={depLon}&version={Uri.EscapeDataString(version)}&mode=civilization&observerId=civ-sol",
                JsonOptions);
            Assert.Equal(0, civPoint.GetProperty("geology").GetProperty("occurrences").GetArrayLength());
            Assert.Empty(civPoint.GetProperty("environmentalReservoirs").EnumerateArray());
            Assert.Empty(civPoint.GetProperty("atmosphere").GetProperty("constituents").EnumerateArray());

            var civTile = await client.GetFromJsonAsync<JsonElement>(
                $"/api/universe/system/geography/tiles/0/0/0?systemId=authored/sol&bodyId=planet-mars&version={Uri.EscapeDataString(version)}&mode=civilization&observerId=civ-sol",
                JsonOptions);
            Assert.All(civTile.GetProperty("resourceMaterials").EnumerateArray(),
                el => Assert.Equal(JsonValueKind.Null, el.ValueKind));
            Assert.All(civTile.GetProperty("resourceAbundance").EnumerateArray(),
                el => Assert.Equal(0, el.GetInt32()));
            Assert.All(civTile.GetProperty("surveyConfidence").EnumerateArray(),
                el => Assert.Equal(0, el.GetInt32()));

            // 4. Start timed OrbitalCoarseScan (6h), verify not complete after 3h, then completes after 6h total!
            var startScanRes = await client.PostAsJsonAsync("/api/universe/economy/survey/start", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "planet-mars",
                kind = "OrbitalCoarseScan",
                mode = "civilization",
                observerId = "civ-sol",
            });
            Assert.Equal(HttpStatusCode.Created, startScanRes.StatusCode);
            var startScanBody = await startScanRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            revision = startScanBody.GetProperty("revision").GetInt64();
            Assert.Equal(1, startScanBody.GetProperty("resources").GetProperty("activeSurveyOrders").GetArrayLength());

            // Advance 3 hours -> still None.
            var adv1 = await client.PostAsJsonAsync("/api/universe/clock/advance", new { instanceId, revision, deltaSeconds = 3 * 3600 });
            Assert.Equal(HttpStatusCode.OK, adv1.StatusCode);
            revision = (await adv1.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("status").GetProperty("revision").GetInt64();
            var midRes = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/economy/resources?systemId=authored/sol&bodyId=planet-mars&mode=civilization&observerId=civ-sol", JsonOptions);
            Assert.Equal("None", midRes.GetProperty("bodySurveyLevel").GetString());

            // Advance 3 more hours -> completes at 6h!
            var adv2 = await client.PostAsJsonAsync("/api/universe/clock/advance", new { instanceId, revision, deltaSeconds = 3 * 3600 });
            Assert.Equal(HttpStatusCode.OK, adv2.StatusCode);
            revision = (await adv2.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("status").GetProperty("revision").GetInt64();
            var afterCoarse = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/economy/resources?systemId=authored/sol&bodyId=planet-mars&mode=civilization&observerId=civ-sol", JsonOptions);
            Assert.Equal("OrbitalCoarse", afterCoarse.GetProperty("bodySurveyLevel").GetString());
            Assert.True(afterCoarse.GetProperty("deposits").GetArrayLength() > 0);
            Assert.Equal(JsonValueKind.Null, afterCoarse.GetProperty("deposits")[0].GetProperty("remainingReserveKg").ValueKind);

            // Tile cache must reflect the new survey revision (no stale empty tile!).
            var postSurveyTile = await client.GetFromJsonAsync<JsonElement>(
                $"/api/universe/system/geography/tiles/0/0/0?systemId=authored/sol&bodyId=planet-mars&version={Uri.EscapeDataString(version)}&mode=civilization&observerId=civ-sol",
                JsonOptions);
            Assert.Contains(postSurveyTile.GetProperty("surveyConfidence").EnumerateArray(), el => el.GetInt32() > 0);
            Assert.All(postSurveyTile.GetProperty("resourceDepthMetres").EnumerateArray(),
                el => Assert.Equal(JsonValueKind.Null, el.ValueKind));
            Assert.Empty(afterCoarse.GetProperty("environmentalReservoirs").EnumerateArray());

            // 5. Prospect a specific deposit (4h) -> reveals exact remaining reserve and depth!
            var targetDepId = afterCoarse.GetProperty("deposits")[0].GetProperty("depositId").GetString()!;
            var startProspect = await client.PostAsJsonAsync("/api/universe/economy/survey/start", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "planet-mars",
                kind = "SurfaceProspect",
                targetDepositId = targetDepId,
                mode = "civilization",
                observerId = "civ-sol",
            });
            Assert.Equal(HttpStatusCode.Created, startProspect.StatusCode);
            revision = (await startProspect.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();

            var adv3 = await client.PostAsJsonAsync("/api/universe/clock/advance", new { instanceId, revision, deltaSeconds = 4 * 3600 });
            Assert.Equal(HttpStatusCode.OK, adv3.StatusCode);
            var afterProspect = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/economy/resources?systemId=authored/sol&bodyId=planet-mars&mode=civilization&observerId=civ-sol", JsonOptions);
            var prospected = afterProspect.GetProperty("deposits").EnumerateArray()
                .Single(d => d.GetProperty("depositId").GetString() == targetDepId);
            Assert.Equal("Prospected", prospected.GetProperty("surveyTier").GetString());
            Assert.True(prospected.GetProperty("remainingReserveKg").GetDouble() > 0);

            // Detailed orbital scans reveal reservoir estimates and projected depth, while exact
            // remaining reserves still require prospecting.
            revision = (await adv3.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("status").GetProperty("revision").GetInt64();
            using var startDetailed = await client.PostAsJsonAsync("/api/universe/economy/survey/start", new
            {
                instanceId,
                revision,
                systemId = "authored/sol",
                bodyId = "planet-mars",
                kind = "OrbitalDetailedScan",
            });
            Assert.Equal(HttpStatusCode.Created, startDetailed.StatusCode);
            revision = (await startDetailed.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("revision").GetInt64();
            using var advanceDetailed = await client.PostAsJsonAsync("/api/universe/clock/advance",
                new { instanceId, revision, deltaSeconds = 24 * 3600 });
            Assert.Equal(HttpStatusCode.OK, advanceDetailed.StatusCode);
            var detailed = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/economy/resources?systemId=authored/sol&bodyId=planet-mars", JsonOptions);
            Assert.Equal("OrbitalDetailed", detailed.GetProperty("bodySurveyLevel").GetString());
            Assert.NotEmpty(detailed.GetProperty("environmentalReservoirs").EnumerateArray());
            Assert.Equal(omniDeposits.GetArrayLength(), detailed.GetProperty("deposits").GetArrayLength());
            Assert.Contains(detailed.GetProperty("deposits").EnumerateArray(), dep =>
                dep.GetProperty("surveyTier").GetString() == "DetailedOrbital"
                && dep.GetProperty("topDepthKm").ValueKind == JsonValueKind.Number
                && dep.GetProperty("initialReserveKg").ValueKind == JsonValueKind.Null);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ThreePhaseExtractionEnforcesSiteRulesConservationAndAnalyticalEquivalence()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("b0040000000000000000000000000004"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;
        var lunaWorld = campaign.InspectBodyGeography(sol, "moon-moon");
        var lunaIdx = campaign.GetBodyDepositIndex(sol, "moon-moon");

        // 1. Solid excavation on pre-prospected Mare Tranquillitatis ilmenite (moon-moon-dep-001).
        var ilmenite = lunaIdx.Deposits.Single(d => d.DepositId == "moon-moon-dep-001");
        var ilmenitePos = new GeodeticPosition(
            double.DegreesToRadians(ilmenite.CentreLatitudeDegrees),
            double.DegreesToRadians(ilmenite.CentreLongitudeDegrees),
            0);
        var surfaceMine = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld,
            PlanetaryEntityKind.SurfaceFacility, ilmenitePos, 0, label: "Mare Ilmenite Mine");

        // Gas collection on vacuum Luna must be rejected!
        Assert.Throws<ArgumentException>(() => campaign.ConfigureExtractor(
            "civ-sol", false, sol, "moon-moon", surfaceMine.Id,
            new ExtractorConfiguration(ExtractionMode.GasCollection, EconomyMaterials.Oxygen, null, 200, 5_000)));

        // Liquid pumping on dry Luna must be rejected!
        Assert.Throws<ArgumentException>(() => campaign.ConfigureExtractor(
            "civ-sol", false, sol, "moon-moon", surfaceMine.Id,
            new ExtractorConfiguration(ExtractionMode.LiquidPumping, EconomyMaterials.Water, null, 200, 5_000)));

        // Valid solid excavation configuration on Mare Tranquillitatis ilmenite.
        var configured = campaign.ConfigureExtractor(
            "civ-sol", false, sol, "moon-moon", surfaceMine.Id,
            new ExtractorConfiguration(ExtractionMode.SolidExcavation, EconomyMaterials.TitaniumIlmenite, ilmenite.DepositId, 1_000, 4_000));
        Assert.Equal(ExtractionBottleneck.None, configured.Bottleneck);
        Assert.True(configured.EffectiveRateKgPerHour > 0);

        // Analytical equivalence: compare two 2-hour hops vs one 4-hour jump on an identical campaign clone.
        var cloneBytes = campaign.Save();
        var clone = SeededCampaign.Restore(cloneBytes);

        campaign.AdvanceTo(2 * TimeSpan.TicksPerHour);
        campaign.AdvanceTo(4 * TimeSpan.TicksPerHour);
        clone.AdvanceTo(4 * TimeSpan.TicksPerHour);

        var steppedSite = campaign.GetBodyExtractionSites(sol, "moon-moon").Single(s => s.Site.EntityId == surfaceMine.Id);
        var jumpedSite = clone.GetBodyExtractionSites(sol, "moon-moon").Single(s => s.Site.EntityId == surfaceMine.Id);
        Assert.InRange(Math.Abs(steppedSite.ProjectedStoredOutputKg - jumpedSite.ProjectedStoredOutputKg), 0, 1e-2);

        // Advance long enough to hit full storage capacity (4,000 kg) -> must stop with OutputStorageFull & emit event.
        var advFull = campaign.AdvanceTo(24 * TimeSpan.TicksPerHour);
        Assert.Contains(advFull.Events, e => e.Kind == ExtractionEngine.EventStorageFull && e.Id.SpacecraftId == surfaceMine.Id);
        var fullSite = campaign.GetBodyExtractionSites(sol, "moon-moon").Single(s => s.Site.EntityId == surfaceMine.Id);
        Assert.Equal(ExtractionBottleneck.OutputStorageFull, fullSite.ProjectedBottleneck);
        Assert.Equal(4_000.0, fullSite.ProjectedStoredOutputKg, 1);

        // Conservation check: initial reserve minus remaining reserve equals exact extracted mass!
        var remAfterFull = campaign.GetDepositRemainingMassKg(sol, "moon-moon", ilmenite.DepositId);
        Assert.InRange(Math.Abs((ilmenite.InitialReserveKg - remAfterFull) - 4_000.0), 0, 1e-1);

        // Drain output -> automatically resumes extraction!
        var drained = campaign.DrainExtractorOutput(surfaceMine.Id, 2_500.0);
        Assert.Equal(2_500.0, drained, 2);
        var resumed = campaign.GetBodyExtractionSites(sol, "moon-moon").Single(s => s.Site.EntityId == surfaceMine.Id);
        Assert.Equal(ExtractionBottleneck.None, resumed.ProjectedBottleneck);

        // 2. Subterranean overburden guard on Luna deep seam (moon-moon-dep-003, TopDepthKm = 0.32 km).
        var deepSeam = lunaIdx.Deposits.Single(d => d.DepositId == "moon-moon-dep-003");
        Assert.True(deepSeam.RequiresSubterranean);
        var deepPos = new GeodeticPosition(
            double.DegreesToRadians(deepSeam.CentreLatitudeDegrees),
            double.DegreesToRadians(deepSeam.CentreLongitudeDegrees),
            0);
        var wrongSurfaceFac = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld,
            PlanetaryEntityKind.SurfaceFacility, deepPos, 0, label: "Wrong Surface Pad");
        Assert.Throws<ArgumentException>(() => campaign.ConfigureExtractor(
            "civ-sol", isOmniscient: true, sol, "moon-moon", wrongSurfaceFac.Id,
            new ExtractorConfiguration(ExtractionMode.SolidExcavation, deepSeam.CommodityId, deepSeam.DepositId, 800, 10_000)));

        var deepMine = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld,
            PlanetaryEntityKind.SubterraneanFacility, deepPos, 0, depthMetres: 420, label: "Imbrium Deep Mine");
        var deepConfigured = campaign.ConfigureExtractor(
            "civ-sol", isOmniscient: true, sol, "moon-moon", deepMine.Id,
            new ExtractorConfiguration(ExtractionMode.SolidExcavation, deepSeam.CommodityId, deepSeam.DepositId, 800, 10_000));
        Assert.Equal(ExtractionBottleneck.None, deepConfigured.Bottleneck);

        // 3. Finite deposit depletion stops cleanly and never exceeds remaining reserve.
        var tinyReserveSite = new ExtractionSiteRecord(
            "test-deplete", sol.Id.Value, "moon-moon", "civ-sol",
            new ExtractorConfiguration(ExtractionMode.SolidExcavation, EconomyMaterials.WaterIce, "dep-tiny", 1_000, 50_000),
            StoredOutputKg: 0, EffectiveRateKgPerHour: 1_000, LastUpdatedTicks: 0, ExtractionBottleneck.None, null);
        var (afterDeplete, deltaDeplete, depEvent) = ExtractionEngine.AdvanceToTick(tinyReserveSite, remainingDepositKg: 250.0, 10 * TimeSpan.TicksPerHour);
        Assert.Equal(250.0, deltaDeplete, 3);
        Assert.Equal(250.0, afterDeplete.StoredOutputKg, 3);
        Assert.Equal(ExtractionBottleneck.DepositDepleted, afterDeplete.Bottleneck);
        Assert.NotNull(depEvent);
        Assert.Equal(ExtractionEngine.EventDepositDepleted, depEvent!.Value.Kind);

        // 4. Atmospheric gas collection on Mars (CO2).
        var marsWorld = campaign.InspectBodyGeography(sol, "planet-mars");
        var marsPos = new GeodeticPosition(0, 0, 0);
        var marsGasPlant = campaign.PlacePlanetaryEntity(sol.Id, "planet-mars", marsWorld,
            PlanetaryEntityKind.SurfaceFacility, marsPos, 0, label: "Mars Sabatier Intake");
        var marsGas = campaign.ConfigureExtractor(
            "civ-sol", false, sol, "planet-mars", marsGasPlant.Id,
            new ExtractorConfiguration(ExtractionMode.GasCollection, EconomyMaterials.CarbonDioxide, null, 500, 5_000));
        Assert.Equal(ExtractionBottleneck.None, marsGas.Bottleneck);
        Assert.True(marsGas.EffectiveRateKgPerHour > 0);

        // 5. Cryogenic liquid pumping on a coastal Titan surface pumping station next to a methane sea.
        var titanWorld = campaign.InspectBodyGeography(sol, "moon-titan");
        GeodeticPosition? coastalMethaneSite = null;
        for (var lat = -75; lat <= 75 && coastalMethaneSite is null; lat += 4)
        {
            for (var lon = -170; lon <= 170 && coastalMethaneSite is null; lon += 4)
            {
                var pt = new GeodeticPosition(double.DegreesToRadians(lat), double.DegreesToRadians(lon), 0);
                var eval = campaign.ValidatePlanetaryPlacement(sol.Id, "moon-titan", titanWorld,
                    PlanetaryEntityKind.SurfaceFacility, pt, 0);
                if (!eval.IsValid) continue;
                var sample = PlanetaryEnvironment.At(titanWorld, pt, 5.0);
                var reservoirs = PlanetaryResourceCatalog.EvaluateEnvironmentalReservoirs(titanWorld, pt, sample);
                if (reservoirs.Any(r => r.CommodityId == EconomyMaterials.LiquidMethane && r.Phase == PlanetaryMaterialPhase.Liquid))
                    coastalMethaneSite = pt;
            }
        }
        Assert.NotNull(coastalMethaneSite);
        var titanPumpPad = campaign.PlacePlanetaryEntity(sol.Id, "moon-titan", titanWorld,
            PlanetaryEntityKind.SurfaceFacility, coastalMethaneSite!.Value, 0, label: "Kraken Coastal Methane Pump");
        var titanPump = campaign.ConfigureExtractor(
            "civ-sol", false, sol, "moon-titan", titanPumpPad.Id,
            new ExtractorConfiguration(ExtractionMode.LiquidPumping, EconomyMaterials.LiquidMethane, null, 2_000, 20_000));
        Assert.Equal(ExtractionBottleneck.None, titanPump.Bottleneck);
        Assert.True(titanPump.EffectiveRateKgPerHour > 0);
    }

    [Fact]
    public void CheckpointV1UpgradesCleanlyAndV2EconomyStateRoundTripsThroughSqlite()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quasar-econ-b-sqlite-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new SqliteCampaignStore(tempDir);
            var manifest = UniversePresets.CreateManifest(new UniverseSeed("b0050000000000000000000000000005"), UniversePresets.DevSmall);

            // 1. Verify backward-compatible v1 checkpoint (FormatVersion = 1, Economy = null) restores with default Sol surveys.
            var fresh = SeededCampaign.Create(manifest);
            var v2Checkpoint = fresh.ExportCheckpoint();
            Assert.Equal(2, v2Checkpoint.FormatVersion);
            var v1Checkpoint = v2Checkpoint with { FormatVersion = 1, Economy = null };
            var v1Restored = SeededCampaign.RestoreCheckpoint(v1Checkpoint);
            Assert.Equal(BodyResourceSurveyLevel.OrbitalDetailed,
                v1Restored.GetBodySurveyLevel("civ-sol", GalacticSectorRegistry.AuthoredSol.Id, "planet-earth"));
            Assert.Equal(BodyResourceSurveyLevel.OrbitalCoarse,
                v1Restored.GetBodySurveyLevel("civ-sol", GalacticSectorRegistry.AuthoredSol.Id, "moon-moon"));

            // 2. Persist a v2 campaign with active survey orders, running extractors, and finite depletion through SQLite!
            var sol = GalacticSectorRegistry.AuthoredSol;
            var lunaWorld = fresh.InspectBodyGeography(sol, "moon-moon");
            var ilmenite = fresh.GetBodyDepositIndex(sol, "moon-moon").Deposits.Single(d => d.DepositId == "moon-moon-dep-001");
            var mine = fresh.PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld,
                PlanetaryEntityKind.SurfaceFacility,
                new(double.DegreesToRadians(ilmenite.CentreLatitudeDegrees), double.DegreesToRadians(ilmenite.CentreLongitudeDegrees), 0),
                0, label: "Persistent Ilmenite Mine");
            fresh.ConfigureExtractor("civ-sol", false, sol, "moon-moon", mine.Id,
                new ExtractorConfiguration(ExtractionMode.SolidExcavation, EconomyMaterials.TitaniumIlmenite, ilmenite.DepositId, 1_200, 1_500));
            fresh.StartResourceSurvey("civ-sol", sol, "planet-mars", ResourceSurveyOrderKind.OrbitalDetailedScan);
            fresh.AdvanceTo(3 * TimeSpan.TicksPerHour);

            var info = store.CreateSeededCampaign("Economy V2 Persistence", "test", fresh);
            var recovery = store.LoadLatestValidSeededCheckpoint(info.Id);
            Assert.NotNull(recovery.Checkpoint);
            Assert.Equal(1002, recovery.Checkpoint!.Info.StateFormatVersion);

            var reloaded = recovery.Checkpoint.Campaign;
            // Zero catalogues materialized on restore before inspecting any body.
            Assert.Equal(0, reloaded.CataloguesMaterialized);

            var reloadedSite = reloaded.GetBodyExtractionSites(sol, "moon-moon").Single(s => s.Site.EntityId == mine.Id);
            Assert.True(reloadedSite.ProjectedStoredOutputKg > 1_000.0);
            Assert.Single(reloaded.GetActiveSurveyOrders("civ-sol", false, sol.Id, "planet-mars"));

            // Sparse delta check: only 1 touched deposit depletion persisted (not all 24+ deposits on Luna or dormant systems).
            var exported = reloaded.ExportCheckpoint();
            Assert.NotNull(exported.Economy);
            Assert.Single(exported.Economy!.DepositDepletions);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
