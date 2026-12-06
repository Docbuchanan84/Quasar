#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:property AssemblyName=Quasar.Benchmarks
#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Quasar.Simulation;

// Reproducible benchmark comparing Quasar's baseline linear PlanetarySpatialIndex against
// the hierarchical PlanetarySpatialTree across 100..1,000,000 entities and 4 spatial distributions.
// Run:
//   . .\scripts\Use-DevEnvironment.ps1
//   dotnet run -c Release --file scripts/Benchmark-PlanetarySpatialIndex.cs

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var shape = new BodyReferenceShape(6_378.137, 6_356.752, ReferenceSurfaceKind.SolidSurface, DatumId: "bench-earth");
var radiusKm = Math.Sqrt(shape.EquatorialRadiusKm * shape.PolarRadiusKm);

Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}; {Environment.ProcessorCount} logical processors");
Console.WriteLine($"Reference planet: R={radiusKm:F2} km | Default linear threshold={PlanetarySpatialTree.DefaultLinearThreshold}");
Console.WriteLine();

// 1. Small-N crossover sweep
Console.WriteLine("=== SMALL-N CROSSOVER (Point + 25 km Radius + Overlap average, Uniform) ===");
Console.WriteLine($"{"N",6} | {"Linear(us)",11} | {"Hybrid(us)",11} | {"TreeOnly(us)",12} | {"Hybrid Speedup",14}");
foreach (var n in new[] { 8, 16, 32, 48, 64, 96, 128, 256 })
{
    var entries = GenerateWorkload(shape, n, Distribution.Uniform, seed: 100 + n);
    var queries = GenerateQueries(shape, 400, entries, seed: 200 + n);
    var hybrid = PlanetarySpatialTree.Create(shape, entries);
    var treeOnly = PlanetarySpatialTree.Create(shape, entries, linearThreshold: 0);

    var linUs = BenchMixedLinearUs(entries, radiusKm, queries);
    var hybUs = BenchMixedTreeUs(hybrid, queries);
    var treeUs = BenchMixedTreeUs(treeOnly, queries);
    Console.WriteLine($"{n,6} | {linUs,11:F3} | {hybUs,11:F3} | {treeUs,12:F3} | {linUs / hybUs,13:F1}x");
}

// 2. Full scalability matrix
Console.WriteLine();
Console.WriteLine("=== FULL SCALABILITY MATRIX (Linear Baseline vs PlanetarySpatialTree) ===");
Console.WriteLine($"{"Dist",-11} | {"N",9} | {"Build(ms)",9} | {"Mem(MB)",8} | {"LinPt(us)",10} | {"TreePt(us)",10} | {"LinR50(us)",10} | {"TreeR50(us)",11} | {"LinOv(us)",10} | {"TreeOv(us)",10} | {"Move(us)",8} | {"InsRem(us)",10} | {"Alloc/Q",7} | {"ParQps",10}");

foreach (var dist in new[] { Distribution.Uniform, Distribution.Clustered, Distribution.Overlapping, Distribution.MultiScale })
{
    var counts = dist == Distribution.Uniform
        ? new[] { 100, 1_000, 10_000, 100_000, 1_000_000 }
        : new[] { 100, 1_000, 10_000, 100_000 };

    foreach (var n in counts)
    {
        var entries = GenerateWorkload(shape, n, dist, seed: 3000 + (int)dist * 100 + n);
        var qCount = n >= 1_000_000 ? 400 : (n >= 100_000 ? 600 : 800);
        var queries = GenerateQueries(shape, qCount, entries, seed: 4000 + (int)dist * 100 + n);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var memBefore = GC.GetTotalMemory(true);
        var swBuild = Stopwatch.StartNew();
        var tree = PlanetarySpatialTree.Create(shape, entries);
        swBuild.Stop();
        var memAfter = GC.GetTotalMemory(true);
        GC.KeepAlive(tree);
        var memMb = Math.Max(0, memAfter - memBefore) / (1024.0 * 1024.0);

        // Accuracy spot-check against brute force
        var verifyCount = n >= 1_000_000 ? 15 : (n >= 100_000 ? 40 : 80);
        VerifyAgainstLinear(entries, radiusKm, tree, queries.Take(verifyCount).ToArray(), $"{dist}/{n}");

        // Baseline linear timing (sampled to keep 1M runtime concise)
        var linQueries = n >= 1_000_000 ? queries.Take(15).ToArray() : (n >= 100_000 ? queries.Take(60).ToArray() : queries);
        var linPtUs = BenchLinearPointUs(entries, radiusKm, linQueries);
        var linR50Us = BenchLinearRadiusUs(entries, radiusKm, linQueries, 50.0);
        var linOvUs = BenchLinearOverlapUs(entries, radiusKm, linQueries);

        // Tree timing + zero-alloc check
        var buf = new List<PlanetarySpatialEntry>(256);
        var o2 = new List<string>(64);
        var o3 = new List<string>(64);
        for (var i = 0; i < Math.Min(20, queries.Length); i++)
        {
            buf.Clear(); tree.QueryPoint(queries[i].Point, true, buf);
            buf.Clear(); tree.QueryRadiusKm(queries[i].Point, 50.0, queries[i].MinH, queries[i].MaxH, buf);
            o2.Clear(); o3.Clear(); tree.FindOverlaps(queries[i].Region, null, o2, o3);
        }

        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var swPt = Stopwatch.StartNew();
        for (var i = 0; i < queries.Length; i++) { buf.Clear(); tree.QueryPoint(queries[i].Point, true, buf); }
        swPt.Stop();
        var allocPerQuery = (GC.GetAllocatedBytesForCurrentThread() - allocBefore) / (double)queries.Length;

        var swR50 = Stopwatch.StartNew();
        for (var i = 0; i < queries.Length; i++) { buf.Clear(); tree.QueryRadiusKm(queries[i].Point, 50.0, queries[i].MinH, queries[i].MaxH, buf); }
        swR50.Stop();

        var swOv = Stopwatch.StartNew();
        for (var i = 0; i < queries.Length; i++) { o2.Clear(); o3.Clear(); tree.FindOverlaps(queries[i].Region, null, o2, o3); }
        swOv.Stop();

        // Parallel read throughput across all logical cores (50 km radius)
        var parTotal = n >= 100_000 ? 4_000 : 10_000;
        var swPar = Stopwatch.StartNew();
        Parallel.For(0, parTotal, () => new List<PlanetarySpatialEntry>(128), (i, _, localBuf) =>
        {
            var q = queries[i % queries.Length];
            localBuf.Clear();
            tree.QueryRadiusKm(q.Point, 50.0, q.MinH, q.MaxH, localBuf);
            return localBuf;
        }, _ => { });
        swPar.Stop();
        var parQps = parTotal / swPar.Elapsed.TotalSeconds;

        // Moving relocation & insert/remove costs
        var moveCount = Math.Min(n, 3_000);
        var rng = new Random(777);
        var swMove = Stopwatch.StartNew();
        for (var i = 0; i < moveCount; i++)
        {
            var e = entries[i];
            var r = e.Region;
            var nLat = Math.Clamp(r.CenterLatitudeDegrees + (rng.NextDouble() - 0.5) * 0.005, -89.9, 89.9);
            var nLon = r.CenterLongitudeDegrees + (rng.NextDouble() - 0.5) * 0.005;
            if (nLon > 180) nLon -= 360;
            if (nLon < -180) nLon += 360;
            tree.Upsert(e with { Region = r with { CenterLatitudeDegrees = nLat, CenterLongitudeDegrees = nLon } });
        }
        swMove.Stop();

        var irCount = Math.Min(n, 1_000);
        var swIr = Stopwatch.StartNew();
        for (var i = 0; i < irCount; i++)
        {
            tree.Remove(entries[i].EntityId);
            tree.Upsert(entries[i]);
        }
        swIr.Stop();

        Console.WriteLine(
            $"{dist,-11} | {n,9:N0} | {swBuild.Elapsed.TotalMilliseconds,9:F2} | {memMb,8:F2} | {linPtUs,10:F2} | {swPt.Elapsed.TotalMicroseconds / queries.Length,10:F2} | {linR50Us,10:F2} | {swR50.Elapsed.TotalMicroseconds / queries.Length,11:F2} | {linOvUs,10:F2} | {swOv.Elapsed.TotalMicroseconds / queries.Length,10:F2} | {swMove.Elapsed.TotalMicroseconds / moveCount,8:F3} | {swIr.Elapsed.TotalMicroseconds / irCount,10:F3} | {allocPerQuery,7:F1} | {parQps,10:N0}");
    }
}

static void VerifyAgainstLinear(PlanetarySpatialEntry[] entries, double radiusKm, PlanetarySpatialTree tree, QueryCase[] queries, string label)
{
    foreach (var q in queries)
    {
        CheckSet(PlanetarySpatialIndex.QueryPoint(entries, radiusKm, q.Point, true).Select(x => x.EntityId),
            tree.QueryPoint(q.Point, true).Select(x => x.EntityId), $"{label} Point");
        CheckSet(PlanetarySpatialIndex.QueryRadiusKm(entries, radiusKm, q.Point, 50.0, q.MinH, q.MaxH).Select(x => x.EntityId),
            tree.QueryRadiusKm(q.Point, 50.0, q.MinH, q.MaxH).Select(x => x.EntityId), $"{label} Rad50");
        var (r2, r3) = PlanetarySpatialIndex.FindOverlaps(entries, radiusKm, q.Region);
        var (a2, a3) = tree.FindOverlaps(q.Region);
        CheckSet(r2, a2, $"{label} Ovlp2d");
        CheckSet(r3, a3, $"{label} Ovlp3d");
    }
}

static void CheckSet(IEnumerable<string> exp, IEnumerable<string> act, string context)
{
    var e = new HashSet<string>(exp, StringComparer.Ordinal);
    var a = new HashSet<string>(act, StringComparer.Ordinal);
    if (!e.SetEquals(a))
        throw new InvalidOperationException($"Accuracy mismatch in {context}: expected {e.Count}, got {a.Count}.");
}

static double BenchMixedLinearUs(PlanetarySpatialEntry[] entries, double radiusKm, QueryCase[] queries)
{
    for (var i = 0; i < Math.Min(20, queries.Length); i++)
    {
        _ = PlanetarySpatialIndex.QueryPoint(entries, radiusKm, queries[i].Point, true);
        _ = PlanetarySpatialIndex.QueryRadiusKm(entries, radiusKm, queries[i].Point, 25.0, queries[i].MinH, queries[i].MaxH);
        _ = PlanetarySpatialIndex.FindOverlaps(entries, radiusKm, queries[i].Region);
    }
    var sw = Stopwatch.StartNew();
    for (var i = 0; i < queries.Length; i++)
    {
        _ = PlanetarySpatialIndex.QueryPoint(entries, radiusKm, queries[i].Point, true);
        _ = PlanetarySpatialIndex.QueryRadiusKm(entries, radiusKm, queries[i].Point, 25.0, queries[i].MinH, queries[i].MaxH);
        _ = PlanetarySpatialIndex.FindOverlaps(entries, radiusKm, queries[i].Region);
    }
    sw.Stop();
    return sw.Elapsed.TotalMicroseconds / (queries.Length * 3.0);
}

static double BenchMixedTreeUs(PlanetarySpatialTree tree, QueryCase[] queries)
{
    var buf = new List<PlanetarySpatialEntry>(32);
    var o2 = new List<string>(16);
    var o3 = new List<string>(16);
    for (var i = 0; i < Math.Min(20, queries.Length); i++)
    {
        buf.Clear(); tree.QueryPoint(queries[i].Point, true, buf);
        buf.Clear(); tree.QueryRadiusKm(queries[i].Point, 25.0, queries[i].MinH, queries[i].MaxH, buf);
        o2.Clear(); o3.Clear(); tree.FindOverlaps(queries[i].Region, null, o2, o3);
    }
    var sw = Stopwatch.StartNew();
    for (var i = 0; i < queries.Length; i++)
    {
        buf.Clear(); tree.QueryPoint(queries[i].Point, true, buf);
        buf.Clear(); tree.QueryRadiusKm(queries[i].Point, 25.0, queries[i].MinH, queries[i].MaxH, buf);
        o2.Clear(); o3.Clear(); tree.FindOverlaps(queries[i].Region, null, o2, o3);
    }
    sw.Stop();
    return sw.Elapsed.TotalMicroseconds / (queries.Length * 3.0);
}

static double BenchLinearPointUs(PlanetarySpatialEntry[] entries, double radiusKm, QueryCase[] queries)
{
    var sw = Stopwatch.StartNew();
    for (var i = 0; i < queries.Length; i++)
        _ = PlanetarySpatialIndex.QueryPoint(entries, radiusKm, queries[i].Point, true);
    sw.Stop();
    return sw.Elapsed.TotalMicroseconds / queries.Length;
}

static double BenchLinearRadiusUs(PlanetarySpatialEntry[] entries, double radiusKm, QueryCase[] queries, double radKm)
{
    var sw = Stopwatch.StartNew();
    for (var i = 0; i < queries.Length; i++)
        _ = PlanetarySpatialIndex.QueryRadiusKm(entries, radiusKm, queries[i].Point, radKm, queries[i].MinH, queries[i].MaxH);
    sw.Stop();
    return sw.Elapsed.TotalMicroseconds / queries.Length;
}

static double BenchLinearOverlapUs(PlanetarySpatialEntry[] entries, double radiusKm, QueryCase[] queries)
{
    var sw = Stopwatch.StartNew();
    for (var i = 0; i < queries.Length; i++)
        _ = PlanetarySpatialIndex.FindOverlaps(entries, radiusKm, queries[i].Region);
    sw.Stop();
    return sw.Elapsed.TotalMicroseconds / queries.Length;
}

static PlanetarySpatialEntry[] GenerateWorkload(BodyReferenceShape shape, int count, Distribution dist, int seed)
{
    var rng = new Random(seed);
    var entries = new PlanetarySpatialEntry[count];
    var kinds = new[]
    {
        PlanetaryEntityKind.TankCompany, PlanetaryEntityKind.NavalShip, PlanetaryEntityKind.Submarine,
        PlanetaryEntityKind.SurfaceFacility, PlanetaryEntityKind.SubterraneanFacility, PlanetaryEntityKind.AtmosphericVehicle,
    };
    var clusters = new (double Lat, double Lon)[]
    {
        (0.55, -1.9), (0.85, 0.2), (-0.4, 2.5),
        (1.568, 0.0), (0.05, Math.PI - 0.002), (-1.568, -1.0),
    };
    for (var i = 0; i < count; i++)
    {
        var kind = kinds[i % kinds.Length];
        var dims = PlanetaryEntityArchetypes.Get(kind).DefaultDimensions;
        double lat, lon;
        switch (dist)
        {
            case Distribution.Uniform:
                lat = Math.Asin(2.0 * rng.NextDouble() - 1.0);
                lon = (rng.NextDouble() * 2.0 - 1.0) * Math.PI;
                break;
            case Distribution.Clustered:
                var c = clusters[i % clusters.Length];
                lat = Math.Clamp(c.Lat + (rng.NextDouble() - 0.5) * 0.04, -Math.PI * 0.4999, Math.PI * 0.4999);
                lon = c.Lon + (rng.NextDouble() - 0.5) * 0.04;
                break;
            case Distribution.Overlapping:
                var oc = clusters[i % 2];
                lat = Math.Clamp(oc.Lat + (rng.NextDouble() - 0.5) * 0.0005, -Math.PI * 0.4999, Math.PI * 0.4999);
                lon = oc.Lon + (rng.NextDouble() - 0.5) * 0.0005;
                break;
            default:
                lat = Math.Asin(2.0 * rng.NextDouble() - 1.0);
                lon = (rng.NextDouble() * 2.0 - 1.0) * Math.PI;
                if (i % 50 == 0) dims = new(200_000 + rng.NextDouble() * 600_000, 150_000 + rng.NextDouble() * 400_000, 12_000);
                else if (i % 10 == 0) dims = new(10_000 + rng.NextDouble() * 40_000, 10_000 + rng.NextDouble() * 40_000, 500);
                break;
        }
        var hKm = kind switch
        {
            PlanetaryEntityKind.SubterraneanFacility => -(0.05 + rng.NextDouble() * 4.0),
            PlanetaryEntityKind.Submarine => -(0.03 + rng.NextDouble() * 2.5),
            PlanetaryEntityKind.AtmosphericVehicle => 1.0 + rng.NextDouble() * 25.0,
            _ => rng.NextDouble() * 1.5,
        };
        var loc = PlanetaryCoordinates.Normalize(new(lat, lon, hKm));
        entries[i] = new($"e-{i}", kind, PlanetarySpatialIndex.RegionForEntity(shape, kind, loc, rng.NextDouble() * Math.Tau, dims));
    }
    return entries;
}

static QueryCase[] GenerateQueries(BodyReferenceShape shape, int count, PlanetarySpatialEntry[] entries, int seed)
{
    var rng = new Random(seed);
    var list = new QueryCase[count];
    for (var i = 0; i < count; i++)
    {
        GeodeticPosition pt;
        double? minH = null, maxH = null;
        if (i % 2 == 0)
        {
            var e = entries[rng.Next(entries.Length)];
            pt = new(double.DegreesToRadians(e.Region.CenterLatitudeDegrees), double.DegreesToRadians(e.Region.CenterLongitudeDegrees), e.Region.CenterHeightKm);
            if (i % 4 == 0) { minH = e.Region.BottomHeightKm - 0.5; maxH = e.Region.TopHeightKm + 0.5; }
        }
        else if (i % 10 == 1) pt = new(Math.PI / 2 * (i % 20 == 1 ? 1 : -1), rng.NextDouble() * Math.Tau - Math.PI, 0);
        else if (i % 10 == 3) pt = new((rng.NextDouble() - 0.5) * Math.PI * 0.9, Math.PI - 1e-4, 0);
        else pt = new(Math.Asin(2.0 * rng.NextDouble() - 1.0), (rng.NextDouble() * 2.0 - 1.0) * Math.PI, rng.NextDouble() * 10 - 2);
        list[i] = new(pt, minH, maxH, PlanetarySpatialIndex.RegionForEntity(shape, PlanetaryEntityKind.SurfaceFacility, pt, rng.NextDouble() * Math.Tau, new(420, 320, 36)));
    }
    return list;
}

enum Distribution { Uniform, Clustered, Overlapping, MultiScale }
readonly record struct QueryCase(GeodeticPosition Point, double? MinH, double? MaxH, PlanetarySpatialRegion Region);
