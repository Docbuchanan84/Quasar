#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
using System.Diagnostics;
using Quasar.Simulation;

var seed = new UniverseSeed("0123456789abcdef0123456789abcdef");
var manifest = UniversePresets.CreateManifest(seed, UniversePresets.Local100LightYears);
var registry = new GalacticSectorRegistry(manifest, maxCachedSectors: 512);

var watch = Stopwatch.StartNew();
var totalSystems = 0;
string? cursor = null;
var sectorsScanned = 0;
do
{
    var page = registry.FindInSphere(new(default, registry.GenerationRadiusParsecs), limit: 1000, cursor: cursor, maxSectors: 50_000);
    totalSystems += page.Items.Length;
    sectorsScanned = page.SectorsScanned;
    cursor = page.NextCursor;
} while (cursor is not null);
watch.Stop();
Console.WriteLine($"Playable 100 ly sweep: {totalSystems:N0} systems across {sectorsScanned:N0} sectors in {watch.Elapsed.TotalMilliseconds:F2} ms (cached {registry.CachedSectorCount}, evictions {registry.CacheEvictions}).");

var rangeWatch = Stopwatch.StartNew();
var localPage = registry.FindInSphere(new(default, 10), limit: 200);
rangeWatch.Stop();
Console.WriteLine($"Bounded 10 pc sphere query: {localPage.Items.Length:N0} systems ({localPage.SectorsScanned} sectors) in {rangeWatch.Elapsed.TotalMilliseconds:F3} ms.");

foreach (var count in new[] { 10, 100, 1_000, 10_000 })
{
    var sw = Stopwatch.StartNew();
    var fixture = GalacticExactCountFixture.Create(manifest, count);
    sw.Stop();
    Console.WriteLine($"Exact-count fixture {count,6:N0}: generated {fixture.Length:N0} unique anchors in {sw.Elapsed.TotalMilliseconds:F2} ms.");
}
