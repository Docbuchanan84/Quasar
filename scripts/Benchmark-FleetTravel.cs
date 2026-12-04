#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:property AssemblyName=Quasar.Benchmarks
#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Quasar.Simulation;

const int legs = 3;
const string staryard = "station-staryard";
const string habitat = "station-oneill";
var count = args.Length > 0 ? int.Parse(args[0]) : 1_000;
var workers = args.Length > 1 ? int.Parse(args[1]) : 1;
var repetitions = args.Length > 2 ? int.Parse(args[2]) : 3;
var contextCount = args.Length > 3 ? int.Parse(args[3]) : 1;
var countWork = args.Length == 5 && args[4] == "--count-work";
ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workers);
ArgumentOutOfRangeException.ThrowIfNegativeOrZero(repetitions);
ArgumentOutOfRangeException.ThrowIfNegativeOrZero(contextCount);
ArgumentOutOfRangeException.ThrowIfGreaterThan(contextCount, count);
if (args.Length > 4 && !countWork)
    throw new ArgumentException("Usage: Benchmark-FleetTravel.cs [ships] [planner workers] [samples] [context count] [--count-work]");

using var process = Process.GetCurrentProcess();
Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}; "
    + $"{count:N0} ships, {legs} legs each, {workers} planner workers, {repetitions} samples, {contextCount} local contexts");
Console.WriteLine($"Movement work counters {(countWork ? "enabled" : "disabled")}.");
Run(Math.Min(32, count), 12, Math.Min(32, contextCount));
for (var repetition = 1; repetition <= repetitions; repetition++)
{
    var result = Run(count, 1_000, contextCount);
    Console.WriteLine($"Run {repetition}: {result.Arrivals:N0} arrivals, {result.Events:N0} events in {result.Advances:N0} advances, "
        + $"{result.FinalTick / (double)TimeSpan.TicksPerDay:F5} simulated days, "
        + $"{result.Queries:N0} position/velocity queries, checksum {result.Checksum:R}");
    Console.WriteLine($"  Event and final state hash {result.TraceHash}");
    Print("Plan", result.Plan);
    Print("Commit", result.Commit);
    Print("Advance", result.Advance);
    Print("Query", result.Query);
    if (result.Work is { } work)
    {
        Console.WriteLine($"  Advance work: {work.SpacecraftVisited:N0} spacecraft visited, "
            + $"{work.AutomaticCoastsVisited:N0} eligible coasts, {work.CoastSearchWindows:N0} search windows, "
            + $"{work.GravityChildrenConsidered:N0} child bodies screened, {work.GravityBoundariesSearched:N0} boundaries searched, "
            + $"{work.CoastStatesSampled:N0} coast states sampled");
    }
}
Console.WriteLine($"Process peak working set {process.PeakWorkingSet64 / 1_048_576d:F2} MiB (all stages).");

void Print(string label, Measurement measurement) => Console.WriteLine(
    $"  {label,-7} {measurement.Milliseconds,10:F3} ms wall  {measurement.CpuMilliseconds,10:F3} ms CPU  "
    + $"{measurement.Bytes / 1_048_576d,9:F2} MiB allocated");

FleetResult Run(int shipCount, int snapshots, int localContexts)
{
    // Independently authored copies hold identical local physics. Only fleet membership changes.
    var catalogues = Enumerable.Range(0, localContexts).Select(_ => SolarSystem.CreateCatalogue()).ToArray();
    var movements = catalogues.Select(catalogue => new MovementExecution(catalogue)).ToArray();
    var labs = movements.Select(movement => new SystemLab(movement)).ToArray();
    var origins = catalogues.Select(catalogue => catalogue.GetState(staryard, 0)).ToArray();
    var propulsion = SystemLab.ExplorationTorch();
    var ids = Enumerable.Range(0, shipCount).Select(index => $"ship-{index:D6}").ToArray();
    var shipIndices = ids.Select((id, index) => (id, index)).ToDictionary(ship => ship.id, ship => ship.index, StringComparer.Ordinal);
    for (var i = 0; i < ids.Length; i++)
    {
        var context = i % localContexts;
        var origin = origins[context];
        var position = origin.PositionKm with { Z = origin.PositionKm.Z + 10 + i * 0.1 };
        movements[context].AddSpacecraft(ids[i], origin with { PositionKm = position }, SolarSystem.Earth, propulsion, automaticPrimary: true);
    }

    var plan = new Measurement();
    var commit = new Measurement();
    var advance = new Measurement();
    var query = new Measurement();
    var checksum = 0d;
    var events = 0;
    var arrivals = 0;
    var advances = 0;
    var work = countWork ? new MovementAdvanceMetrics() : null;
    var options = new ParallelOptions { MaxDegreeOfParallelism = workers };
    using var trace = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    for (var leg = 0; leg < legs; leg++)
    {
        var target = leg % 2 == 0 ? habitat : staryard;
        var departure = movements[0].ElapsedTicks;
        var plans = new TrajectoryPlan[ids.Length];
        var searches = new Func<CancellationToken, CourseSearchResult>[ids.Length];
        plan += Measure(() =>
        {
            // Capture on the movement writer. Only detached searches run on workers.
            for (var i = 0; i < ids.Length; i++)
                searches[i] = labs[i % localContexts].CaptureCourseSearchForSpacecraft(ids[i], target,
                    preferredFlightSeconds: 12 * 3600 + i % 3600, lockFlightTime: true);
            if (workers == 1)
                for (var i = 0; i < ids.Length; i++) Solve(i);
            else
                Parallel.For(0, ids.Length, options, Solve);
        });

        void Solve(int index)
        {
            var result = searches[index](CancellationToken.None);
            plans[index] = result.Choices?.Tuned ?? throw new InvalidOperationException(
                $"Leg {leg + 1}, {ids[index]} to {target}: {string.Join("; ", result.InfeasibleReasons)}");
        }

        commit += Measure(() =>
        {
            for (var i = 0; i < ids.Length; i++) movements[i % localContexts].Commit(ids[i], plans[i]);
        });

        var firstArrival = plans.Min(route => route.ArrivalTicks);
        var lastArrival = plans.Max(route => route.ArrivalTicks);
        var samples = snapshots / legs + (leg < snapshots % legs ? 1 : 0);
        query += Measure(() =>
        {
            for (var sample = 0; sample < samples; sample++)
            {
                var at = departure + (firstArrival - departure) * sample / samples;
                for (var i = 0; i < ids.Length; i++)
                {
                    var state = movements[i % localContexts].StateAt(ids[i], at);
                    checksum += state.PositionKm.X + state.VelocityKmPerSecond.Y;
                }
            }
        });

        // Record validation inputs in the timed loop, then check the arrival details outside it.
        var arrived = new long[ids.Length];
        var legEvents = new List<MovementEvent>(ids.Length * 3);
        advance += Measure(() =>
        {
            foreach (var movement in movements)
            {
                while (movement.ElapsedTicks < lastArrival)
                {
                    var boundaries = movement.Advance(TimeSpan.FromTicks(lastArrival - movement.ElapsedTicks), work);
                    advances++;
                    legEvents.AddRange(boundaries);
                    foreach (var boundary in boundaries)
                    {
                        if (boundary.Kind != "course-approach-complete") continue;
                        var index = shipIndices[boundary.SpacecraftId];
                        if (arrived[index] != 0) throw new InvalidOperationException("Duplicate arrival.");
                        arrived[index] = boundary.AtTicks;
                        arrivals++;
                    }
                }
            }
        });
        events += legEvents.Count;
        foreach (var boundary in legEvents.OrderBy(boundary => boundary.AtTicks)
                     .ThenBy(boundary => boundary.SpacecraftId, StringComparer.Ordinal))
            AppendTrace($"{leg} {boundary.AtTicks} {boundary.SpacecraftId} {boundary.Kind}\n");

        for (var i = 0; i < ids.Length; i++)
        {
            var movement = movements[i % localContexts];
            var remaining = movement.PropulsionOf(ids[i])?.Tank.QuantityKg;
            if (arrived[i] != plans[i].ArrivalTicks || plans[i].TargetBodyId != target || !plans[i].UsesFiniteBurns
                || movement.CommittedPlan(ids[i]) is not null || remaining is not > 0)
                throw new InvalidOperationException($"Invalid arrival for {ids[i]} on leg {leg + 1}.");
            var (p, v) = movement.StateAt(ids[i], lastArrival);
            AppendTrace($"{ids[i]} {remaining:R} {p.X:R} {p.Y:R} {p.Z:R} {v.X:R} {v.Y:R} {v.Z:R}\n");
        }
    }

    if (!double.IsFinite(checksum)) throw new InvalidOperationException("A fleet query returned an invalid state.");
    return new(plan, commit, advance, query, arrivals, events, advances, movements[0].ElapsedTicks,
        (long)shipCount * snapshots, checksum, Convert.ToHexString(trace.GetHashAndReset()), work);

    void AppendTrace(FormattableString line) => trace.AppendData(Encoding.UTF8.GetBytes(line.ToString(CultureInfo.InvariantCulture)));
}

Measurement Measure(Action action)
{
    var before = GC.GetTotalAllocatedBytes(precise: true);
    var cpuBefore = process.TotalProcessorTime;
    var start = Stopwatch.GetTimestamp();
    action();
    return new(Stopwatch.GetElapsedTime(start).TotalMilliseconds, GC.GetTotalAllocatedBytes(precise: true) - before,
        (process.TotalProcessorTime - cpuBefore).TotalMilliseconds);
}

readonly record struct Measurement(double Milliseconds, long Bytes, double CpuMilliseconds)
{
    public static Measurement operator +(Measurement left, Measurement right) =>
        new(left.Milliseconds + right.Milliseconds, left.Bytes + right.Bytes, left.CpuMilliseconds + right.CpuMilliseconds);
}

readonly record struct FleetResult(Measurement Plan, Measurement Commit, Measurement Advance, Measurement Query,
    int Arrivals, int Events, int Advances, long FinalTick, long Queries, double Checksum, string TraceHash, MovementAdvanceMetrics? Work);
