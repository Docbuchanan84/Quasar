#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Quasar.Simulation;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var count = args.Length == 0 ? 10_000 : int.Parse(args.Single(), CultureInfo.InvariantCulture);
ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);

var manifest = new UniverseManifest(new("9abcdeffedcba9870011223344556677"), new("bench", 100, 0.065, 8),
    0, UniverseManifest.CurrentIdentityVersion, [new("formation", 1, [])]);
var addresses = Enumerable.Range(0, count).Select(index => new SystemAddress(new(-3, 7, -2), (uint)index)).ToArray();
var ids = new SystemId[count];
var random = manifest.RandomFor(manifest.SystemIdAt(addresses[0]), "formation", "orbit");

Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}; {count:N0} operations per repetition");
Measure("Generate and retain scoped system IDs", () =>
{
    for (var index = 0; index < ids.Length; index++)
        ids[index] = manifest.SystemIdAt(addresses[index]);
    return ids[^1].Value;
});
if (ids.Distinct().Count() != count)
    throw new InvalidOperationException("Duplicate address identity in benchmark fixture.");

Measure("Derive per-system streams and draw once", () =>
{
    ulong checksum = 0;
    foreach (var id in ids)
        checksum ^= manifest.RandomFor(id, "formation", "orbit").UInt64(0);
    return checksum.ToString("x16");
});

Measure("Draw repeatedly from one keyed stream", () =>
{
    ulong checksum = 0;
    for (var index = 0; index < count; index++)
        checksum ^= random.UInt64((ulong)index);
    return checksum.ToString("x16");
});

static void Measure(string workload, Func<string> run)
{
    const int repetitions = 5;
    var expected = run();
    var time = new double[repetitions];
    var allocations = new long[repetitions];
    for (var index = 0; index < repetitions; index++)
    {
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var started = Stopwatch.GetTimestamp();
        var checksum = run();
        time[index] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        allocations[index] = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        if (checksum != expected)
            throw new InvalidOperationException("Benchmark output changed between repetitions.");
    }
    Array.Sort(time);
    Array.Sort(allocations);
    Console.WriteLine($"{workload}: {time[repetitions / 2]:F3} ms median ({time[0]:F3}–{time[^1]:F3} ms), "
        + $"{allocations[repetitions / 2]:N0} bytes allocated; check {expected}.");
}
