#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
using System.Diagnostics;
using Quasar.Simulation;

var seed = new UniverseSeed("0123456789abcdef0123456789abcdef");
var manifest = UniversePresets.CreateManifest(seed, UniversePresets.DevMedium);
var campaign = SeededCampaign.Create(manifest);
var sol = GalacticSectorRegistry.AuthoredSol;

// Locate one generated wet world for parity comparison alongside Sol Luna, Earth, and Titan.
var genSystems = campaign.Sectors.FindInSphere(new(default, campaign.Sectors.GenerationRadiusParsecs), limit: 300).Items
    .Where(s => !s.IsAuthored).ToArray();
SystemSummary? genWetSummary = null;
string? genWetBodyId = null;
foreach (var sys in genSystems)
{
    var cat = campaign.InspectSystem(sys);
    var wet = cat.Descriptors.Values.FirstOrDefault(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial);
    if (wet is not null)
    {
        genWetSummary = sys;
        genWetBodyId = wet.LocalId;
        break;
    }
}

var targets = new List<(string Label, SystemSummary Summary, string BodyId)>
{
    ("sol-luna", sol, "moon-moon"),
    ("sol-earth", sol, "planet-earth"),
    ("sol-titan", sol, "moon-titan"),
};
if (genWetSummary is not null && genWetBodyId is not null)
    targets.Add(($"gen-wet ({genWetBodyId})", genWetSummary, genWetBodyId));

Console.WriteLine("Economy V1 Phase B — Resource Deposit Lookup & Economic Overlay Tile Benchmark");
Console.WriteLine("-------------------------------------------------------------------------------");

using var tileService = new PlanetaryLocalGeographyService();

foreach (var (label, summary, bodyId) in targets)
{
    var index = campaign.GetBodyDepositIndex(summary, bodyId);
    var world = campaign.InspectBodyGeography(summary, bodyId);
    var overlay = campaign.BuildResourceOverlayProjection("developer-omniscient", isOmniscient: true, summary, bodyId);

    // 1. 10,000 spatial deposit lookups.
    var lookupSw = Stopwatch.StartNew();
    var hits = 0;
    for (var i = 0; i < 10_000; i++)
    {
        var lat = -85.0 + (i % 171);
        var lon = -179.0 + ((i * 7) % 359);
        if (index.PrimaryAt(lat, lon) is not null)
            hits++;
    }
    lookupSw.Stop();

    // 2. 16 economic overlay tiles at level 2 (total 64 tiles across 4 worlds).
    var tileMs = new List<double>(16);
    for (var ty = 0; ty < 4; ty++)
    {
        for (var tx = 0; tx < 4; tx++)
        {
            var sw = Stopwatch.StartNew();
            var tile = await tileService.GetTileAsync(world, 2, tx, ty, scopeKey: $"bench:{label}", resourceOverlay: overlay);
            sw.Stop();
            tileMs.Add(sw.Elapsed.TotalMilliseconds);
            if (tile.ResourceAbundance is null || tile.SiteSuitability is null)
                throw new InvalidOperationException("Expected economic overlay arrays on benchmark tile.");
        }
    }
    tileMs.Sort();
    var medianMs = tileMs[tileMs.Count / 2];
    var p95Ms = tileMs[(int)Math.Floor(tileMs.Count * 0.95)];

    Console.WriteLine(
        $"{label,-22} deposits={index.Deposits.Length,2}  10k-lookups={lookupSw.Elapsed.TotalMilliseconds,6:F2} ms (hits={hits,4})  " +
        $"16-tiles median={medianMs,5:F2} ms  p95={p95Ms,5:F2} ms");
}

var stats = tileService.GetStats();
Console.WriteLine(
    $"TileService stats: resident={stats.ResidentTiles} tiles, {stats.ResidentBytes / 1024.0:F1} KiB / {stats.MaxCacheBytes / (1024.0 * 1024.0):F1} MiB budget, evictions={stats.Evictions}");
if (stats.ResidentBytes > stats.MaxCacheBytes)
    throw new InvalidOperationException("Tile cache exceeded 16 MiB budget!");
