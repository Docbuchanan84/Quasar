#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
#:property PublishAot=false
// Phase G Full Economy V1 Scale Benchmark Suite:
//   Workload 1: Dormant Galaxy Isolation (Local100LightYears ~2,000+ stars, active Sol bootstrap)
//   Workload 2: Industrialized Sol (5 bodies, 250 facilities, 100 cohorts / 100k pop, 60 corridor services)
//   Workload 3: Heavy Stress Ceiling (10 bodies, 1,500 facilities, 500 cohorts / 500k pop, 200 corridor services)
// Run via: . .\scripts\Use-DevEnvironment.ps1; dotnet run -c Release .\scripts\Benchmark-EconomyScale.cs

using System.Diagnostics;
using Quasar.Simulation;

Console.WriteLine("Quasar Economy Gameplay V1 — Integrated Scale & Isolation Benchmark Suite");
Console.WriteLine("=========================================================================");

static (double Ms, long AllocBytes, int Events) MeasureAdvance(SeededCampaign campaign, TimeSpan delta)
{
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    var beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
    var sw = Stopwatch.StartNew();
    var res = campaign.AdvanceTo(campaign.AtTicks + delta.Ticks);
    sw.Stop();
    var alloc = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
    return (sw.Elapsed.TotalMilliseconds, alloc, res.Events.Length);
}

static double MeasureSummaryMs(SeededCampaign campaign, int iterations)
{
    _ = campaign.GetEconomyOverview("civ-sol", isOmniscient: false); // warm
    var sw = Stopwatch.StartNew();
    for (var i = 0; i < iterations; i++)
        _ = campaign.GetEconomyOverview("civ-sol", isOmniscient: false);
    sw.Stop();
    return sw.Elapsed.TotalMilliseconds / iterations;
}

static SeededCampaign BuildMultiBodyWorkload(
    string seedHex,
    string[] bodyIds,
    int facilitiesPerBody,
    int cohortsPerBody,
    int popPerCohort,
    int corridorsPerBody)
{
    var manifest = UniversePresets.CreateManifest(new UniverseSeed(seedHex), UniversePresets.DevSmall);
    var campaign = SeededCampaign.Create(manifest);
    var sol = GalacticSectorRegistry.AuthoredSol;

    foreach (var bodyId in bodyIds)
    {
        var world = campaign.InspectBodyGeography(sol, bodyId);
        var createdFacs = new List<string>(facilitiesPerBody);
        var cursorIdx = 0;
        for (var i = 0; i < facilitiesPerBody; i++)
        {
            GeodeticPosition loc = default;
            var found = false;
            while (cursorIdx < 10_000)
            {
                var idx = cursorIdx++;
                var row = (idx / 36) % 25;
                var col = idx % 36;
                var lat = -58.0 + row * 4.8 + ((idx / 900) * 0.7);
                var lon = -175.0 + col * 9.8 + ((idx / 900) * 1.1);
                var cand = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(lat), double.DegreesToRadians(lon), 0));
                if (campaign.ValidatePlanetaryPlacement(sol.Id, bodyId, world, PlanetaryEntityKind.SurfaceFacility, cand, 0).IsValid)
                {
                    loc = cand;
                    found = true;
                    break;
                }
            }
            if (!found)
                throw new InvalidOperationException($"Could not locate enough valid land sites on {bodyId}.");
            var ent = campaign.PlacePlanetaryEntity(sol.Id, bodyId, world, PlanetaryEntityKind.SurfaceFacility, loc, 0, label: $"{bodyId}-fac-{i:000}");

            string[] modules = (i % 3) switch
            {
                0 => ["fission-reactor-small", "ore-smelter-line", "bulk-storage-yard"],
                1 => ["fission-reactor-small", "parts-fabricator-line", "bulk-storage-yard"],
                _ => ["fission-reactor-small", "habitation-module", "civic-services-module", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard"],
            };

            List<CommodityQuantity> stock = (i % 3) switch
            {
                0 => [new(EconomyMaterials.IronOxideOre, 50_000), new(EconomyMaterials.SteelAlloy, 15_000)],
                1 => [new(EconomyMaterials.SteelAlloy, 20_000), new(EconomyMaterials.TitaniumAlloy, 10_000)],
                _ =>
                [
                    new(EconomyMaterials.Water, 100_000),
                    new(EconomyMaterials.Oxygen, 60_000),
                    new(EconomyMaterials.LifeSupportConsumables, 100_000),
                ],
            };

            var fac = campaign.InitializeEconomicFacility("civ-sol", sol, bodyId, ent.Id,
                starterModuleBlueprints: modules, initialStock: stock, seedWorkforceCapacity: 24.0, startOperational: true);
            createdFacs.Add(fac.FacilityId);

            if (i % 3 == 0)
                campaign.UpsertProductionOrder(fac.FacilityId, "smelt-iron-steel", priority: 1, ProductionOrderMode.Continuous);
            else if (i % 3 == 1)
                campaign.UpsertProductionOrder(fac.FacilityId, "fabricate-structural-frames", priority: 1, ProductionOrderMode.Continuous);
        }

        for (var c = 0; c < cohortsPerBody; c++)
        {
            var facId = createdFacs[(c * 3 + 2) % createdFacs.Count];
            var tier = (WorkforceSkillTier)(c % 3);
            campaign.AddPopulationCohort("civ-sol", sol, bodyId, facId, tier, popPerCohort, enforceBedCapacity: false);
        }

        for (var k = 0; k < corridorsPerBody; k++)
        {
            var src = createdFacs[(k * 2) % createdFacs.Count];
            var dst = createdFacs[(k * 2 + 1) % createdFacs.Count];
            campaign.CreateScheduledCorridorService(
                "civ-sol", sol, bodyId, TransportDomain.LandSurface, src, dst, EconomyMaterials.SteelAlloy, vehicleCount: 4);
        }
    }

    return campaign;
}

// =========================================================================
// Workload 1: Dormant Galaxy Isolation (Local100LightYears ~2,000+ stars)
// =========================================================================
Console.WriteLine("\n[Workload 1] Dormant Galaxy Isolation (Local100LightYears + Sol Industrialization)");
{
    var manifest = UniversePresets.CreateManifest(new UniverseSeed("e7010000000000000000000000000001"), UniversePresets.Local100LightYears);
    var campaign = SeededCampaign.Create(manifest);
    var totalStars = 0;
    string? cursor = null;
    do
    {
        var page = campaign.Sectors.FindInSphere(new GalacticSphere(new(0, 0, 0), 35.0), limit: 200, cursor: cursor);
        totalStars += page.Items.Length;
        cursor = page.NextCursor;
    }
    while (cursor is not null);

    campaign.SpawnVessel(GalacticSectorRegistry.AuthoredSol, "pathfinder", "planet-earth", "Pathfinder", SystemLab.ShipId);
    campaign.SeedSolIndustrializationLunaBootstrap();

    var summaryMs = MeasureSummaryMs(campaign, iterations: 100);
    var activeBefore = campaign.ActiveContextCount;
    var catBefore = campaign.CataloguesMaterialized;

    var step1s = MeasureAdvance(campaign, TimeSpan.FromSeconds(1));
    var step1h = MeasureAdvance(campaign, TimeSpan.FromHours(1));
    var step1d = MeasureAdvance(campaign, TimeSpan.FromDays(1));
    var step30d = MeasureAdvance(campaign, TimeSpan.FromDays(30));

    var swSave = Stopwatch.StartNew();
    var bytes = campaign.Save();
    swSave.Stop();
    var swLoad = Stopwatch.StartNew();
    _ = SeededCampaign.Restore(bytes);
    swLoad.Stop();

    Console.WriteLine($"  Stars in 100-ly region : {totalStars:N0}");
    Console.WriteLine($"  Active contexts        : {activeBefore} -> {campaign.ActiveContextCount} (dormant activated: {campaign.ActiveContextCount - activeBefore})");
    Console.WriteLine($"  Catalogues materialized: {catBefore} -> {campaign.CataloguesMaterialized} (dormant built: {campaign.CataloguesMaterialized - catBefore})");
    Console.WriteLine($"  Summary query (avg)    : {summaryMs:F3} ms");
    Console.WriteLine($"  Advance 1 s            : {step1s.Ms:F2} ms ({step1s.AllocBytes / 1024.0:F1} KiB, {step1s.Events} events)");
    Console.WriteLine($"  Advance 1 h            : {step1h.Ms:F2} ms ({step1h.AllocBytes / 1024.0:F1} KiB, {step1h.Events} events)");
    Console.WriteLine($"  Advance 1 d            : {step1d.Ms:F2} ms ({step1d.AllocBytes / 1024.0:F1} KiB, {step1d.Events} events)");
    Console.WriteLine($"  Advance 30 d           : {step30d.Ms:F2} ms ({step30d.AllocBytes / 1024.0:F1} KiB, {step30d.Events} events)");
    Console.WriteLine($"  Checkpoint save / load : {bytes.Length / 1024.0:F1} KiB | save {swSave.Elapsed.TotalMilliseconds:F2} ms | restore {swLoad.Elapsed.TotalMilliseconds:F2} ms");
}

// =========================================================================
// Workload 2: Industrialized Sol (5 bodies, 250 facilities, 100 cohorts, 60 corridors)
// =========================================================================
Console.WriteLine("\n[Workload 2] Industrialized Sol (5 bodies, 250 facilities, 100 cohorts / 100k pop, 60 corridors)");
{
    var campaign = BuildMultiBodyWorkload(
        "e7020000000000000000000000000002",
        ["planet-earth", "moon-moon", "planet-mars", "moon-ganymede", "moon-titan"],
        facilitiesPerBody: 50,
        cohortsPerBody: 20,
        popPerCohort: 1_000,
        corridorsPerBody: 12);

    var overview = campaign.GetEconomyOverview("civ-sol", isOmniscient: false);
    var summaryMs = MeasureSummaryMs(campaign, iterations: 25);

    var step1s = MeasureAdvance(campaign, TimeSpan.FromSeconds(1));
    var step1h = MeasureAdvance(campaign, TimeSpan.FromHours(1));
    var step1d = MeasureAdvance(campaign, TimeSpan.FromDays(1));
    var step30d = MeasureAdvance(campaign, TimeSpan.FromDays(30));

    var swSave = Stopwatch.StartNew();
    var bytes = campaign.Save();
    swSave.Stop();
    var swLoad = Stopwatch.StartNew();
    _ = SeededCampaign.Restore(bytes);
    swLoad.Stop();

    Console.WriteLine($"  Scope                  : {overview.Empire.TotalBodies} bodies | {overview.Empire.TotalFacilities} facilities | {overview.Empire.TotalPopulation:N0} pop | {overview.Empire.ActiveCorridors} corridors");
    Console.WriteLine($"  Summary query (avg)    : {summaryMs:F3} ms");
    Console.WriteLine($"  Advance 1 s            : {step1s.Ms:F2} ms ({step1s.AllocBytes / 1024.0:F1} KiB, {step1s.Events} events)");
    Console.WriteLine($"  Advance 1 h            : {step1h.Ms:F2} ms ({step1h.AllocBytes / 1024.0:F1} KiB, {step1h.Events} events)");
    Console.WriteLine($"  Advance 1 d            : {step1d.Ms:F2} ms ({step1d.AllocBytes / 1024.0:F1} KiB, {step1d.Events} events)");
    Console.WriteLine($"  Advance 30 d           : {step30d.Ms:F2} ms ({step30d.AllocBytes / (1024.0 * 1024.0):F2} MiB, {step30d.Events} events)");
    Console.WriteLine($"  Checkpoint save / load : {bytes.Length / 1024.0:F1} KiB | save {swSave.Elapsed.TotalMilliseconds:F2} ms | restore {swLoad.Elapsed.TotalMilliseconds:F2} ms");
}

// =========================================================================
// Workload 3: Heavy Stress Ceiling (10 bodies, 1,500 facilities, 500 cohorts / 500k pop, 200 corridors)
// =========================================================================
Console.WriteLine("\n[Workload 3] Heavy Stress Ceiling (10 bodies, 1,500 facilities, 500 cohorts / 500k pop, 200 corridors)");
{
    var campaign = BuildMultiBodyWorkload(
        "e7030000000000000000000000000003",
        ["planet-mercury", "planet-venus", "planet-earth", "moon-moon", "planet-mars",
         "moon-callisto", "moon-io", "moon-europa", "moon-ganymede", "moon-titan"],
        facilitiesPerBody: 150,
        cohortsPerBody: 50,
        popPerCohort: 1_000,
        corridorsPerBody: 20);

    var overview = campaign.GetEconomyOverview("civ-sol", isOmniscient: false);
    var summaryMs = MeasureSummaryMs(campaign, iterations: 10);

    var step1s = MeasureAdvance(campaign, TimeSpan.FromSeconds(1));
    var step1h = MeasureAdvance(campaign, TimeSpan.FromHours(1));
    var step1d = MeasureAdvance(campaign, TimeSpan.FromDays(1));
    var step30d = MeasureAdvance(campaign, TimeSpan.FromDays(30));

    var swSave = Stopwatch.StartNew();
    var bytes = campaign.Save();
    swSave.Stop();
    var swLoad = Stopwatch.StartNew();
    _ = SeededCampaign.Restore(bytes);
    swLoad.Stop();

    Console.WriteLine($"  Scope                  : {overview.Empire.TotalBodies} bodies | {overview.Empire.TotalFacilities} facilities | {overview.Empire.TotalPopulation:N0} pop | {overview.Empire.ActiveCorridors} corridors");
    Console.WriteLine($"  Summary query (avg)    : {summaryMs:F3} ms");
    Console.WriteLine($"  Advance 1 s            : {step1s.Ms:F2} ms ({step1s.AllocBytes / 1024.0:F1} KiB, {step1s.Events} events)");
    Console.WriteLine($"  Advance 1 h            : {step1h.Ms:F2} ms ({step1h.AllocBytes / 1024.0:F1} KiB, {step1h.Events} events)");
    Console.WriteLine($"  Advance 1 d            : {step1d.Ms:F2} ms ({step1d.AllocBytes / (1024.0 * 1024.0):F2} MiB, {step1d.Events} events)");
    Console.WriteLine($"  Advance 30 d           : {step30d.Ms:F2} ms ({step30d.AllocBytes / (1024.0 * 1024.0):F2} MiB, {step30d.Events} events)");
    Console.WriteLine($"  Checkpoint save / load : {bytes.Length / (1024.0 * 1024.0):F2} MiB | save {swSave.Elapsed.TotalMilliseconds:F2} ms | restore {swLoad.Elapsed.TotalMilliseconds:F2} ms");
}
