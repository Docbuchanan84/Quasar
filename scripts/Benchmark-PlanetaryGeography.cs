#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:property AssemblyName=Quasar.Benchmarks
#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Quasar.Simulation;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length is < 1 or > 3 || !Directory.Exists(args[0]))
    throw new ArgumentException("Supply the installed survey pack directory, optionally followed by the descriptor count and warm query count.");
var packDirectory = Path.GetFullPath(args[0]);
var descriptorCount = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 10_000;
var warmCount = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 8_000;
ArgumentOutOfRangeException.ThrowIfNegativeOrZero(descriptorCount);
ArgumentOutOfRangeException.ThrowIfNegativeOrZero(warmCount);

const int workerCount = 4;
const int clockSamples = 80;
const int clockPeriodMs = 25;
const int coldRepetitions = 8;
const double mib = 1_048_576;
var packStore = new PlanetarySurveyPacks(packDirectory, Console.WriteLine);
var system = new SystemLab();
system.ConfigureGeography(packStore);
var catalogue = (CelestialPositionService)system.CelestialPositions;
var targets = new (string Id, double Latitude, double Longitude, double HeightKm)[]
{
    ("planet-mars", 18.65, -133.8, 25),
    ("planet-earth", 46.8, 9.9, 3),
    ("moon-moon", 0.674, 23.473, 0),
    ("planet-mercury", 30.7, 162.7, 3),
    ("planet-venus", 65.2, 3.3, 13),
    (PlanetaryGeography.ShowcaseId, 24.0642274, 28, 2),
};
var active = targets.Select(target => new Target(system.Geography.Resolve(target.Id),
    Degrees(target.Latitude, target.Longitude, target.HeightKm))).Where(target => target.World.Describe().HasTerrain).ToArray();
if (!active.Any(target => target.World.Body.Id != PlanetaryGeography.ShowcaseId))
    throw new InvalidDataException("At least one installed survey pack is required for the cold/warm comparison.");

Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}; {Environment.ProcessorCount} logical processors");
Console.WriteLine($"{descriptorCount:N0} generated geography definitions; active worlds: {string.Join(", ", active.Select(target => target.World.Body.Id))}");
Console.WriteLine("Headless sampling and simulation only. Cold measurements clear Quasar's decoded cache; OS files can remain cached.");

var tileBytesBefore = packStore.ReservedBlockBytes;
var descriptors = new GeographyWorldDefinition[descriptorCount];
var bodies = new Dictionary<string, CelestialBody>(descriptorCount, StringComparer.Ordinal);
var rockyTemplate = catalogue.Bodies["planet-mars"];
for (var index = 0; index < descriptorCount; index++)
{
    var id = FormattableString.Invariant($"benchmark-body-{index:D5}");
    descriptors[index] = new(id, (ulong)index + 1, 1);
    bodies.Add(id, rockyTemplate with { Id = id, Name = id, ParentId = null, Orbit = null });
}

var descriptorsAllocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
var start = Stopwatch.GetTimestamp();
var geography = new PlanetaryGeography(bodies, [.. descriptors], packStore);
var functionalCount = 0;
foreach (var spec in descriptors)
    if (geography.Resolve(spec.BodyId).Describe().HasTerrain) functionalCount++;
var definitionElapsed = Stopwatch.GetElapsedTime(start);
var definitionBytes = GC.GetTotalAllocatedBytes(precise: true) - descriptorsAllocatedBefore;
var eagerBytes = packStore.ReservedBlockBytes - tileBytesBefore;
if (functionalCount != descriptorCount || eagerBytes != 0)
    throw new InvalidOperationException("The catalogue failed to expose all descriptors lazily.");
Console.WriteLine($"Catalogue construction + all descriptions: {definitionElapsed.TotalMilliseconds:F2} ms; "
    + $"{definitionBytes / mib:F2} MiB allocated; {eagerBytes} eager decoded bytes.");

foreach (var target in active) CheckControl(target);
var lake = system.Geography.Resolve("planet-earth");
if (lake.Describe().HasTerrain)
{
    var sample = PlanetaryEnvironment.At(lake, Degrees(42.1, -81.5, 0.14));
    Console.WriteLine($"  Lake Erie sample: {sample.Water.Coverage}; "
        + $"surface {sample.Water.LiquidSurfaceHeightKm * 1_000:F1} m, bed {sample.Water.BedHeightKm * 1_000:F1} m, "
        + $"depth {sample.Water.LiquidDepthKm * 1_000:F1} m");
}

var expected = active.Select(target => target.World.SampleSurface(target.Point)).ToArray();
var coldMeasurements = new List<double>();
foreach (var target in active.Where(target => target.World.Body.Id != PlanetaryGeography.ShowcaseId))
{
    var samples = new double[coldRepetitions];
    for (var index = 0; index < samples.Length; index++)
    {
        var emptyBlocks = new PlanetarySurveyPacks(packDirectory);
        var coldWorld = system.Geography.WithPacks(emptyBlocks).Resolve(target.World.Body.Id);
        if (emptyBlocks.ReservedBlockBytes != 0)
            throw new InvalidOperationException("Cold query unexpectedly has decoded blocks.");
        var timedAt = Stopwatch.GetTimestamp();
        var sample = PlanetaryEnvironment.At(coldWorld, target.Point);
        samples[index] = Stopwatch.GetElapsedTime(timedAt).TotalMilliseconds;
        if (sample.Surface.EllipsoidHeightKm is null || emptyBlocks.ReservedBlockBytes == 0)
            throw new InvalidDataException($"Cold query for {target.World.Body.Id} did not validate the installed survey.");
    }
    coldMeasurements.AddRange(samples);
    Print($"{target.World.Body.Id} decoded-cache cold points", samples);
}
Print("Installed survey decoded-cache cold points combined", [.. coldMeasurements]);

var warmTargets = Enumerable.Range(0, 16)
    .SelectMany(index => active.Select(target => target with
    {
        Point = target.Point with
        {
            LatitudeRadians = target.Point.LatitudeRadians + (index % 4 - 1.5) * Math.PI / 720,
            LongitudeRadians = target.Point.LongitudeRadians + (index / 4 - 1.5) * Math.PI / 720,
        },
    })).ToArray();
foreach (var target in warmTargets) _ = PlanetaryEnvironment.At(target.World, target.Point);
for (var index = 0; index < 250; index++) ClockStep(system);
var warmSamples = new double[warmCount];
var checksum = 0d;
var warmAllocated = GC.GetTotalAllocatedBytes(precise: true);
for (var index = 0; index < warmSamples.Length; index++)
{
    var target = warmTargets[index % warmTargets.Length];
    var timedAt = Stopwatch.GetTimestamp();
    var sample = PlanetaryEnvironment.At(target.World, target.Point);
    warmSamples[index] = Stopwatch.GetElapsedTime(timedAt).TotalMilliseconds;
    checksum += sample.Surface.NamedElevationKm.GetValueOrDefault();
}
Print("Active set warm points", warmSamples);
Console.WriteLine($"  Warm allocation {(GC.GetTotalAllocatedBytes(precise: true) - warmAllocated) / (double)warmCount:F0} bytes/point; "
    + $"{packStore.ReservedBlockBytes / mib:F2} MiB cached; checksum {checksum:F6}.");

var baseline = MeasureClock(system);
using (var beginReading = new Barrier(workerCount + 1))
using (var doneReading = new CancellationTokenSource())
{
    var reading = new Task<TimingResult>[workerCount];
    for (var worker = 0; worker < workerCount; worker++)
    {
        var workerNumber = worker;
        reading[worker] = Task.Factory.StartNew(() =>
        {
            var samples = new List<double>();
            var completed = 0;
            beginReading.SignalAndWait();
            while (!doneReading.IsCancellationRequested)
            {
                var target = warmTargets[(completed + workerNumber * 13) % warmTargets.Length];
                var timedAt = Stopwatch.GetTimestamp();
                _ = PlanetaryEnvironment.At(target.World, target.Point);
                if (completed % 16 == 0) samples.Add(Stopwatch.GetElapsedTime(timedAt).TotalMilliseconds);
                completed++;
            }
            return new TimingResult(completed, [.. samples]);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }
    beginReading.SignalAndWait();
    double[] concurrentClock;
    try { concurrentClock = MeasureClock(system); }
    finally { doneReading.Cancel(); }
    var readingResults = await Task.WhenAll(reading);
    Print($"Stock clock + snapshot, baseline at {clockPeriodMs} ms pacing", baseline);
    Print($"Stock clock + snapshot, {workerCount} busy point readers", concurrentClock);
    Print($"Concurrent warm points ({readingResults.Sum(run => run.Count):N0} total, sampled evenly)",
        [.. readingResults.SelectMany(run => run.Samples)]);
}

foreach (var target in active.Where(target => target.World.Body.Id != PlanetaryGeography.ShowcaseId))
{
    for (var latitude = -80; latitude <= 80; latitude += 10)
        for (var longitude = -165; longitude < 180; longitude += 15)
            _ = target.World.SampleSurface(Degrees(latitude, longitude, 0));
}
if (packStore.ReservedBlockBytes > 64 * mib)
    throw new InvalidOperationException("The decoded survey cache exceeded its 64 MiB budget.");
for (var index = 0; index < active.Length; index++)
    if (active[index].World.SampleSurface(active[index].Point) != expected[index])
        throw new InvalidOperationException("A control point changed after a wide cache-pressure sweep.");

var largeBodies = catalogue.Bodies.Values.Concat(bodies.Values);
var largeMovement = new MovementExecution(new CelestialPositionService(largeBodies));
var ship = catalogue.GetState("planet-earth", 0);
largeMovement.AddSpacecraft(SystemLab.ShipId, ship, "star-sun", automaticPrimary: false);
var largeSystem = new SystemLab(largeMovement);
ClockStep(largeSystem);
var largeSnapshots = new double[24];
for (var index = 0; index < largeSnapshots.Length; index++)
{
    var timedAt = Stopwatch.GetTimestamp();
    ClockStep(largeSystem);
    largeSnapshots[index] = Stopwatch.GetElapsedTime(timedAt).TotalMilliseconds;
}
Print($"Clock + full snapshot with {descriptorCount:N0} extra fixed bodies (no browser or JSON)", largeSnapshots);
using var process = Process.GetCurrentProcess();
Console.WriteLine($"After wide sweep: {packStore.ReservedBlockBytes / mib:F2} MiB decoded cache; "
    + $"process peak working set {process.PeakWorkingSet64 / mib:F2} MiB; geography control points unchanged.");

void CheckControl(Target target)
{
    var sample = PlanetaryEnvironment.At(target.World, target.Point);
    if (sample.Surface.NamedElevationKm is not { } named || sample.Surface.EllipsoidHeightKm is not { } h
        || !double.IsFinite(named) || !double.IsFinite(h))
        throw new InvalidDataException($"Missing terrain at the {target.World.Body.Id} control point.");
    Console.WriteLine($"  {target.World.Body.Id}: named relief {named:F3} km, ellipsoid {h:F3} km, "
        + $"{sample.Surface.Evidence}, unit {sample.Geology.SurfaceUnit?.Name ?? "unresolved"}.");
}

double[] MeasureClock(SystemLab lab)
{
    var samples = new double[clockSamples];
    for (var index = 0; index < samples.Length; index++)
    {
        var timedAt = Stopwatch.GetTimestamp();
        ClockStep(lab);
        samples[index] = Stopwatch.GetElapsedTime(timedAt).TotalMilliseconds;
        Thread.Sleep(clockPeriodMs);
    }
    return samples;
}

static GeodeticPosition Degrees(double latitude, double longitude, double height) =>
    new(double.DegreesToRadians(latitude), double.DegreesToRadians(longitude), height);

static void ClockStep(SystemLab lab)
{
    var before = lab.ElapsedTicks;
    lab.Advance(TimeSpan.FromSeconds(1));
    var snapshot = lab.Snapshot();
    if (before + TimeSpan.TicksPerSecond != snapshot.ElapsedTicks || snapshot.Objects.Length == 0)
        throw new InvalidOperationException("The System Lab clock failed to advance and produce a full snapshot.");
}

static void Print(string label, double[] samples)
{
    Array.Sort(samples);
    var p50 = samples[(int)Math.Ceiling(samples.Length * 0.50) - 1];
    var p95 = samples[(int)Math.Ceiling(samples.Length * 0.95) - 1];
    Console.WriteLine($"{label}: n={samples.Length:N0}, p50 {p50:F3} ms, p95 {p95:F3} ms, max {samples[^1]:F3} ms.");
}

readonly record struct Target(PlanetaryGeography.PlanetaryWorld World, GeodeticPosition Point);
readonly record struct TimingResult(int Count, double[] Samples);
