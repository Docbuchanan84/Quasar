#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
#:property PublishAot=false

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Quasar.Simulation;

var seed = new UniverseSeed("0123456789abcdef0123456789abcdef");
var thirtyDaysTicks = 30L * 86_400L * TimeSpan.TicksPerSecond;

Console.WriteLine($"Universe Generation 0.1 Phase K Scale Benchmark");
Console.WriteLine($"Runtime: .NET {Environment.Version}, OS: {Environment.OSVersion}, Cores: {Environment.ProcessorCount}");
Console.WriteLine();

// Configure regions targeting ~10, ~100, ~1,000, and ~10,000 potential systems.
// Expected count ≈ (4/3)*pi*R_pc^3 * density; R_pc = R_ly / 3.261563777.
var tiers = new (string Label, int Target, UniverseGenerationRegion Region, int ActiveSystems, int ShipsPerSystem)[]
{
    ("10",     10,    new("scale-10",     10.5, 0.085,  5.0),   2, 10),
    ("100",    100,   new("scale-100",    21.5, 0.085, 10.0),  10, 10),
    ("1000",   1000,  new("scale-1000",   46.0, 0.085, 15.0),  50, 20),
    ("10000",  10000, new("scale-10000",  99.0, 0.085, 25.0), 100, 20),
};

// Warm up JIT once.
{
    var warmManifest = UniversePresets.CreateManifest(seed, UniversePresets.DevSmall);
    var warm = SeededCampaign.Create(warmManifest);
    warm.AdvanceTo(TimeSpan.TicksPerSecond * 60);
    _ = SeededCampaign.Restore(warm.Save());
}

Console.WriteLine("=== 1. Manifest-only save & 30-day dormant advance (dormant growth control) ===");
foreach (var tier in tiers)
{
    var manifest = UniversePresets.CreateManifest(seed, tier.Region);
    var campaign = SeededCampaign.Create(manifest);

    var swSave = Stopwatch.StartNew();
    var bytes = campaign.Save();
    swSave.Stop();

    var swRestore = Stopwatch.StartNew();
    var restored = SeededCampaign.Restore(bytes);
    swRestore.Stop();

    var swAdv = Stopwatch.StartNew();
    var adv = restored.AdvanceTo(thirtyDaysTicks);
    swAdv.Stop();

    Console.WriteLine(
        $"tier={tier.Label,5} saveBytes={bytes.Length,5} saveMs={swSave.Elapsed.TotalMilliseconds,6:F3} " +
        $"restoreMs={swRestore.Elapsed.TotalMilliseconds,6:F3} adv30dMs={swAdv.Elapsed.TotalMilliseconds,6:F3} " +
        $"probes={adv.ContextProbes} commits={adv.ContextCommits} materialized={restored.CataloguesMaterialized}");
}

Console.WriteLine();
Console.WriteLine("=== 2. Fixed 2-active-system control (Sol + 1 generated, 10 ships each = 20 ships) ===");
foreach (var tier in tiers)
{
    var manifest = UniversePresets.CreateManifest(seed, tier.Region);
    var campaign = SeededCampaign.Create(manifest);
    var firstGen = FindGeneratedSystems(campaign, 1)[0];

    ActivateWithFleet(campaign, GalacticSectorRegistry.AuthoredSol, 10);
    ActivateWithFleet(campaign, firstGen, 10);

    var allocBefore = GC.GetTotalAllocatedBytes(precise: false);
    var swAdv = Stopwatch.StartNew();
    var adv = campaign.AdvanceTo(thirtyDaysTicks);
    swAdv.Stop();
    var allocAfter = GC.GetTotalAllocatedBytes(precise: false);

    var swSave = Stopwatch.StartNew();
    var bytes = campaign.Save();
    swSave.Stop();

    var swRestore = Stopwatch.StartNew();
    var restored = SeededCampaign.Restore(bytes);
    swRestore.Stop();

    Console.WriteLine(
        $"tier={tier.Label,5} active=2 ships=20 adv30dMs={swAdv.Elapsed.TotalMilliseconds,7:F3} " +
        $"allocKiB={(allocAfter - allocBefore) / 1024.0,7:F1} probes={adv.ContextProbes} commits={adv.ContextCommits} " +
        $"saveBytes={bytes.Length,6} saveMs={swSave.Elapsed.TotalMilliseconds,6:F3} " +
        $"restoreMs={swRestore.Elapsed.TotalMilliseconds,6:F3} restoreMat={restored.CataloguesMaterialized}");
}

Console.WriteLine();
Console.WriteLine("=== 3. Active-growth workload (2/10/50/100 active systems × 10–20 ships) ===");
foreach (var tier in tiers)
{
    var manifest = UniversePresets.CreateManifest(seed, tier.Region);
    var campaign = SeededCampaign.Create(manifest);
    var systems = FindGeneratedSystems(campaign, tier.ActiveSystems - 1);

    ActivateWithFleet(campaign, GalacticSectorRegistry.AuthoredSol, tier.ShipsPerSystem);
    foreach (var sys in systems)
        ActivateWithFleet(campaign, sys, tier.ShipsPerSystem);

    var totalShips = (1 + systems.Count) * tier.ShipsPerSystem;
    var allocBefore = GC.GetTotalAllocatedBytes(precise: false);
    var swAdv = Stopwatch.StartNew();
    var adv = campaign.AdvanceTo(thirtyDaysTicks);
    swAdv.Stop();
    var allocAfter = GC.GetTotalAllocatedBytes(precise: false);

    var swSave = Stopwatch.StartNew();
    var bytes = campaign.Save();
    swSave.Stop();

    var swRestore = Stopwatch.StartNew();
    var restored = SeededCampaign.Restore(bytes);
    swRestore.Stop();

    Console.WriteLine(
        $"tier={tier.Label,5} active={1 + systems.Count,3} ships={totalShips,4} " +
        $"adv30dMs={swAdv.Elapsed.TotalMilliseconds,8:F3} allocKiB={(allocAfter - allocBefore) / 1024.0,9:F1} " +
        $"probes={adv.ContextProbes,3} commits={adv.ContextCommits} saveKiB={bytes.Length / 1024.0,7:F1} " +
        $"saveMs={swSave.Elapsed.TotalMilliseconds,7:F3} restoreMs={swRestore.Elapsed.TotalMilliseconds,7:F3}");
}

Console.WriteLine();
Console.WriteLine("=== 4. Cache-pressure switching & planetary backbone/tile check (64-catalogue LRU exceeded) ===");
{
    var manifest = UniversePresets.CreateManifest(seed, UniversePresets.Local100LightYears);
    var campaign = SeededCampaign.Create(manifest, maxCachedCatalogues: 32);
    var sample = FindGeneratedSystems(campaign, 80);

    var swSweep = Stopwatch.StartNew();
    var hashes1 = new List<string>(sample.Count);
    foreach (var sys in sample)
    {
        var cat = campaign.InspectSystem(sys);
        hashes1.Add($"{sys.Id.Value}:{cat.Definition.Catalogue.Bodies.Count}:{cat.Star.SpectralClass}");
    }
    swSweep.Stop();

    // Reverse sweep forces full LRU misses after eviction and must reproduce identical hashes.
    var hashes2 = new string[sample.Count];
    for (var i = sample.Count - 1; i >= 0; i--)
    {
        var cat = campaign.InspectSystem(sample[i]);
        hashes2[i] = $"{sample[i].Id.Value}:{cat.Definition.Catalogue.Bodies.Count}:{cat.Star.SpectralClass}";
    }
    var match = hashes1.SequenceEqual(hashes2);

    // Measure cold vs warm planetary tile on first wet/solid generated planet.
    using var geoService = new PlanetaryLocalGeographyService(new(MaxTileCacheBytes: 4 * 1024 * 1024));
    PlanetaryGeography.PlanetaryWorld? world = null;
    foreach (var sys in sample)
    {
        var cat = campaign.InspectSystem(sys);
        var wet = cat.Descriptors.Values.FirstOrDefault(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial);
        if (wet is not null)
        {
            world = campaign.InspectBodyGeography(sys, wet.LocalId);
            break;
        }
    }
    var swColdTile = Stopwatch.StartNew();
    var coldTile = await geoService.GetTileAsync(world!, 0, 0, 0);
    swColdTile.Stop();
    var swWarmTile = Stopwatch.StartNew();
    var warmTile = await geoService.GetTileAsync(world!, 0, 0, 0);
    swWarmTile.Stop();

    Console.WriteLine(
        $"lruCap=32 inspected=80 sweepMs={swSweep.Elapsed.TotalMilliseconds:F2} cached={campaign.CachedCatalogueCount} " +
        $"evictionParity={match} coldTileMs={swColdTile.Elapsed.TotalMilliseconds:F2} " +
        $"warmTileMs={swWarmTile.Elapsed.TotalMilliseconds:F4} tileBytes={coldTile.EstimatedBytes}");
}

Console.WriteLine();
Console.WriteLine("=== 5. Forced 10,000-system catalogue sweep vs demand-only materialization ===");
{
    var manifest = UniversePresets.CreateManifest(seed, new("scale-10000", 99.0, 0.085, 25.0));
    var demandOnly = SeededCampaign.Create(manifest);
    var exact10k = GalacticExactCountFixture.Create(manifest, 10_000);
    var builder = new SystemCatalogueBuilder(manifest);

    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    var memBefore = GC.GetTotalMemory(forceFullCollection: true);
    var swForced = Stopwatch.StartNew();
    long totalBodies = 0;
    long totalBelts = 0;
    foreach (var sys in exact10k)
    {
        var cat = builder.Build(sys);
        totalBodies += cat.Definition.Catalogue.Bodies.Count;
        totalBelts += cat.SmallBodyFields.Length;
    }
    swForced.Stop();
    var memAfter = GC.GetTotalMemory(forceFullCollection: false);

    Console.WriteLine(
        $"exactSystems={exact10k.Length} totalBodies={totalBodies} totalBelts={totalBelts} " +
        $"forcedSweepMs={swForced.Elapsed.TotalMilliseconds:F1} avgPerSystemMs={swForced.Elapsed.TotalMilliseconds / exact10k.Length:F4} " +
        $"heapDeltaMiB={(memAfter - memBefore) / (1024.0 * 1024.0):F2} demandOnlyMaterialized={demandOnly.CataloguesMaterialized}");
}

static List<SystemSummary> FindGeneratedSystems(SeededCampaign campaign, int count)
{
    var result = new List<SystemSummary>(count);
    string? cursor = null;
    while (result.Count < count)
    {
        var page = campaign.Sectors.FindInSphere(
            new(default, campaign.Sectors.GenerationRadiusParsecs),
            limit: Math.Min(200, Math.Max(32, count * 2)),
            cursor: cursor);
        foreach (var item in page.Items)
        {
            if (item.IsAuthored) continue;
            result.Add(item);
            if (result.Count == count) break;
        }
        cursor = page.NextCursor;
        if (cursor is null) break;
    }
    return result;
}

static void ActivateWithFleet(SeededCampaign campaign, SystemSummary summary, int shipCount)
{
    var cat = campaign.InspectSystem(summary);
    var primary = cat.Definition.Catalogue.Bodies[cat.Definition.PrimaryBodyId!];
    var anchor = cat.Definition.Catalogue.Bodies.Values
        .OrderBy(b => b.Id, StringComparer.Ordinal)
        .FirstOrDefault(b => b.ParentId == primary.Id && b.Kind == CelestialBodyKind.Planet)
        ?? primary;

    var baseRadius = Math.Max(anchor.RadiusKm * 3.0, anchor.Kind == CelestialBodyKind.Star ? 1.5e8 : 10_000.0);
    var mu = anchor.GravitationalParameterKm3PerSecond2;
    var ships = new List<SpacecraftState>(shipCount);
    for (var i = 0; i < shipCount; i++)
    {
        var r = baseRadius + i * 750.0;
        var speed = Math.Sqrt(mu / r);
        var state = new KinematicState(new(r, 0, 0), new(0, speed, 0));
        ships.Add(new($"ship-{summary.Id.Value.GetHashCode():x}-{i:D3}", anchor.Id,
            new CoastState(campaign.AtTicks, state, AutomaticPrimary: false), null, null));
    }
    campaign.ActivateSystem(summary, ships);
}
