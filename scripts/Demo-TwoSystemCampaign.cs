#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
using System.Diagnostics;
using System.Security.Cryptography;
using Quasar.Simulation;

const int pauseSeconds = 2500;
const int finishSeconds = 6000;
switch (args)
{
    case ["save", var path]:
    {
        var campaign = Start(CampaignInterruption.PauseOnArrival);
        var advance = campaign.AdvanceTo(Ticks(finishSeconds));
        if (!advance.Interrupted || advance.AtTicks != Ticks(pauseSeconds))
            throw new InvalidOperationException("The first arrival did not pause the shared clock.");
        var payload = campaign.Save();
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            file.Write(payload);
        Console.WriteLine($"Paused at {advance.AtTicks / TimeSpan.TicksPerSecond:N0} s. Wrote {payload.Length:N0} bytes.");
        Print(advance);
        break;
    }
    case ["resume", var path]:
    {
        var saved = File.ReadAllBytes(path);
        var restored = MultiSystemCampaign.Restore(saved);
        var expected = Start(CampaignInterruption.PauseOnArrival);
        var first = expected.AdvanceTo(Ticks(finishSeconds));
        if (!first.Interrupted || !expected.Save().AsSpan().SequenceEqual(saved))
            throw new InvalidOperationException("This file does not contain the expected demo pause checkpoint.");
        _ = restored.SpacecraftState(SystemId.Authored("beta"), "ship-0000");
        _ = restored.BodyState(new(SystemId.Authored("alpha"), "target"));
        var continuation = restored.AdvanceTo(Ticks(finishSeconds));
        var uninterrupted = expected.AdvanceTo(Ticks(finishSeconds));
        if (!continuation.Events.SequenceEqual(uninterrupted.Events)
            || !restored.Save().AsSpan().SequenceEqual(expected.Save()))
            throw new InvalidOperationException("Restart or inspection changed the resulting campaign.");
        Print(continuation);
        Console.WriteLine("Resumed outcomes and final checkpoint match the uninterrupted campaign.");
        break;
    }
    case [] or ["measure"]:
    {
        const int repetitions = 40;
        Console.WriteLine($"{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}; {Environment.ProcessorCount} logical CPUs");
        Measure(2, 0, 2, repetitions);
        Measure(2, 1000, 2, repetitions);
        Measure(1, 0, 1000, 8);
        Measure(8, 0, 1000, 8);
        break;
    }
    default:
        throw new ArgumentException("Use measure, save <new-file>, or resume <demo-file>.");
}

static void Print(CampaignAdvance advance)
{
    Console.WriteLine($"Campaign tick {advance.AtTicks:N0}, interrupted {advance.Interrupted}, probes {advance.ContextProbes}, context commits {advance.ContextCommits}.");
    foreach (var entry in advance.Events)
        Console.WriteLine($"{entry.Sequence}: {entry.Id.SystemId}/{entry.Id.SpacecraftId} {entry.Kind} at {entry.AtTicks / TimeSpan.TicksPerSecond:N0} s.");
}

static MultiSystemCampaign Start(CampaignInterruption policy) =>
    new([BuildContext("beta", 1, 2), BuildContext("alpha", 0, 2)], policy);

static CampaignContextState BuildContext(string id, int partition, int activeContexts, int fleet = 2)
{
    const double mu = 398600.435;
    var catalogue = new CelestialPositionService([
        new("primary", id, CelestialBodyKind.Planet, mu),
        new("target", "Target", CelestialBodyKind.Moon, 0, "primary", new(12000, .1, .2, .3, .4, 1))
    ]);
    var movement = new MovementExecution(catalogue);
    var frame = new SystemReferenceFrame(new(new(partition * .25, 2, -1)), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1));
    var definition = new SystemDefinition(SystemId.Authored(id), catalogue, "primary", frame);
    if (partition >= activeContexts) return CampaignContextState.Capture(definition, movement);
    var initial = new CelestialState(new(7000, 0, 0), new(0, Math.Sqrt(mu / 7000), 0));
    var planner = new TrajectoryPlanner(catalogue);
    for (var index = partition; index < fleet; index += activeContexts)
    {
        var ship = $"ship-{(fleet == 2 ? 0 : index):D4}";
        movement.AddSpacecraft(ship, initial, "primary");
        var duration = index < 2 ? pauseSeconds + index * 2000 : 2000 + index % 3600;
        movement.Commit(ship, planner.Plan(new(initial, 0, new("primary", Ticks(duration), new("target")))));
    }
    return CampaignContextState.Capture(definition, movement);
}

static void Measure(int count, int dormant, int fleet, int repeats)
{
    // D's active test uses queued analytical arrivals. The separate Issue #41
    // fleet harness is the source for automatic-primary scan profiles.
    var systems = Enumerable.Range(0, count + dormant)
        .Select(index => BuildContext($"system-{index:D5}", index, count, fleet)).ToArray();
    var start = new MultiSystemCampaign(systems, CampaignInterruption.Continue);
    var initial = start.Save();
    var expected = start.AdvanceTo(Ticks(finishSeconds));
    if (expected.Events.Length != fleet || expected.Events.Any(entry => entry.Kind != "arrival"))
        throw new InvalidOperationException("Every planned spacecraft must arrive.");
    var checksum = SHA256.HashData(start.Save());
    using var process = Process.GetCurrentProcess();
    var advanceSamples = new double[repeats];
    var saveSamples = new double[repeats];
    var restoreSamples = new double[repeats];
    long totalAllocation = 0;
    var cpu = TimeSpan.Zero;
    for (var index = 0; index < repeats; index++)
    {
        var clock = Stopwatch.GetTimestamp();
        var context = MultiSystemCampaign.Restore(initial);
        restoreSamples[index] = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        var started = process.TotalProcessorTime;
        var allocation = GC.GetAllocatedBytesForCurrentThread();
        clock = Stopwatch.GetTimestamp();
        var actual = context.AdvanceTo(Ticks(finishSeconds));
        advanceSamples[index] = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        totalAllocation += GC.GetAllocatedBytesForCurrentThread() - allocation;
        cpu += process.TotalProcessorTime - started;
        clock = Stopwatch.GetTimestamp();
        var payload = context.Save();
        saveSamples[index] = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        if (actual.ContextProbes != expected.ContextProbes || actual.ContextCommits != expected.ContextCommits
            || !actual.Events.SequenceEqual(expected.Events) || !SHA256.HashData(payload).AsSpan().SequenceEqual(checksum))
            throw new InvalidOperationException("The workload changed after restore.");
    }

    Console.WriteLine($"{count} active + {dormant:N0} dormant, {fleet:N0} ships, {repeats} warm repeats");
    Console.WriteLine($"  {expected.Events.Length:N0} events, {expected.ContextProbes:N0} probes, {expected.ContextCommits:N0} context commits.");
    Console.WriteLine($"  Advance p50/p95 {Percentile(advanceSamples, .5):F3}/{Percentile(advanceSamples, .95):F3} ms;"
        + $" allocation mean {totalAllocation / (double)repeats:N0} bytes; CPU total {cpu.TotalMilliseconds:F0} ms.");
    Console.WriteLine($"  Save p50 {Percentile(saveSamples, .5):F3} ms; restore p50 {Percentile(restoreSamples, .5):F3} ms;"
        + $" initial save {initial.Length:N0} bytes; final checksum {Convert.ToHexString(checksum)}.");
}

static double Percentile(double[] samples, double quantile)
{
    Array.Sort(samples);
    return samples[(int)Math.Ceiling(quantile * samples.Length) - 1];
}

static long Ticks(int seconds) => seconds * TimeSpan.TicksPerSecond;
