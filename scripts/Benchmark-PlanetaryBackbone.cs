#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
using System.Diagnostics;
using Quasar.Simulation;

var seed = new UniverseSeed("0123456789abcdef0123456789abcdef");
var manifest = UniversePresets.CreateManifest(seed, UniversePresets.DevMedium);
var sectors = new GalacticSectorRegistry(manifest);
var builder = new SystemCatalogueBuilder(manifest);

var systems = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 400).Items
    .Where(s => !s.IsAuthored).Select(builder.Build).ToArray();
var wet = systems.SelectMany(s => s.Descriptors.Values).First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial);
var frozen = systems.SelectMany(s => s.Descriptors.Values).First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.FrozenWorld);
var dry = systems.SelectMany(s => s.Descriptors.Values).First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.DryTerrestrial);

Console.WriteLine($"Comparing topologies on wet ({wet.Name}), frozen ({frozen.Name}), dry ({dry.Name}):");
foreach (var (topology, res) in new[]
{
    (BackboneTopologyKind.CubedSphere, 32),
    (BackboneTopologyKind.LatitudeLongitude, 55),
    (BackboneTopologyKind.CubedSphere, 64),
    (BackboneTopologyKind.LatitudeLongitude, 111),
})
{
    foreach (var (label, desc) in new[] { ("wet", wet), ("frozen", frozen), ("dry", dry) })
    {
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        var backbone = PlanetaryBackboneBuilder.Build(manifest, desc, topology, res);
        sw.Stop();
        var alloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        var sampleWatch = Stopwatch.StartNew();
        for (var i = 0; i < 4000; i++)
        {
            var lat = Math.PI * ((i % 97) / 96.0 - 0.5);
            var lon = Math.Tau * ((i % 193) / 192.0 - 0.5);
            _ = backbone.SampleCanonicalSurface(new(lat, lon, 0));
        }
        sampleWatch.Stop();
        var poleA = backbone.SampleCanonicalSurface(new(Math.PI / 2, 0.2, 0)).EllipsoidHeightKm!.Value;
        var poleB = backbone.SampleCanonicalSurface(new(Math.PI / 2, -2.1, 0)).EllipsoidHeightKm!.Value;
        var seamA = backbone.SampleCanonicalSurface(new(0.25, Math.PI, 0)).EllipsoidHeightKm!.Value;
        var seamB = backbone.SampleCanonicalSurface(new(0.25, -Math.PI, 0)).EllipsoidHeightKm!.Value;
        var areaRatio = PlanetaryBackbone.CellAreaRatio(topology, res);

        Console.WriteLine($"{topology,-17} res={res,3} {label,-6} cells={backbone.CellCount,6} build={sw.Elapsed.TotalMilliseconds,6:F2}ms retained={backbone.EstimatedRetainedBytes / 1024.0,6:F1}KiB alloc={alloc / 1024.0,7:F1}KiB 4kSamples={sampleWatch.Elapsed.TotalMilliseconds,5:F2}ms areaRatio={areaRatio,5:F2}x poleErr={Math.Abs(poleA - poleB):E1} seamErr={Math.Abs(seamA - seamB):E1} acyclic={backbone.VerifyAcyclicDrainage()}");
    }
}

Console.WriteLine();
Console.WriteLine("Sol Surface Parity (Phase A) — CubedSphere res=64 benchmark on Luna, Titan, Europa, and Earth-fallback:");
var solCat = builder.Build(GalacticSectorRegistry.AuthoredSol);
foreach (var (label, bodyId) in new[]
{
    ("sol-luna", "moon-moon"),
    ("sol-titan", "moon-titan"),
    ("sol-europa", "moon-europa"),
    ("sol-earth-fb", "planet-earth"),
})
{
    var desc = solCat.Descriptors[bodyId];
    var allocBefore = GC.GetAllocatedBytesForCurrentThread();
    var sw = Stopwatch.StartNew();
    var backbone = PlanetaryBackboneBuilder.Build(manifest, desc, BackboneTopologyKind.CubedSphere, 64);
    sw.Stop();
    var alloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

    var sampleWatch = Stopwatch.StartNew();
    for (var i = 0; i < 4000; i++)
    {
        var lat = Math.PI * ((i % 97) / 96.0 - 0.5);
        var lon = Math.Tau * ((i % 193) / 192.0 - 0.5);
        _ = backbone.SampleCanonicalSurface(new(lat, lon, 0));
    }
    sampleWatch.Stop();
    var poleA = backbone.SampleCanonicalSurface(new(Math.PI / 2, 0.2, 0)).EllipsoidHeightKm!.Value;
    var poleB = backbone.SampleCanonicalSurface(new(Math.PI / 2, -2.1, 0)).EllipsoidHeightKm!.Value;
    var seamA = backbone.SampleCanonicalSurface(new(0.25, Math.PI, 0)).EllipsoidHeightKm!.Value;
    var seamB = backbone.SampleCanonicalSurface(new(0.25, -Math.PI, 0)).EllipsoidHeightKm!.Value;
    Console.WriteLine($"CubedSphere       res= 64 {label,-12} cells={backbone.CellCount,6} build={sw.Elapsed.TotalMilliseconds,6:F2}ms retained={backbone.EstimatedRetainedBytes / 1024.0,6:F1}KiB alloc={alloc / 1024.0,7:F1}KiB 4kSamples={sampleWatch.Elapsed.TotalMilliseconds,5:F2}ms poleErr={Math.Abs(poleA - poleB):E1} seamErr={Math.Abs(seamA - seamB):E1} acyclic={backbone.VerifyAcyclicDrainage()} liquid={backbone.OceanLiquid}");
}
