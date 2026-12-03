namespace Quasar.Simulation.Tests;

internal static class LegacyCheckpoint
{
    public static SimulationState ForLegacyCheckpoint(this SimulationState simulation, int version) =>
        simulation with { FormatVersion = version, Bodies = [.. simulation.Bodies.Select(body => body with { Physical = null })] };
}
