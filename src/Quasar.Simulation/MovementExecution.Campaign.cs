namespace Quasar.Simulation;

public sealed partial class MovementExecution
{
    internal bool HasSpacecraft => spacecraft.Count != 0;

    // Copy only a due context. Trajectories and the catalogue are shared immutable inputs.
    internal MovementExecution CopyForBoundary()
    {
        var copy = new MovementExecution(catalogue) { ElapsedTicks = ElapsedTicks, sequence = sequence };
        foreach (var (id, ship) in spacecraft)
            copy.spacecraft.Add(id, ship.Copy());
        copy.boundaries.EnqueueRange(boundaries.UnorderedItems);
        return copy;
    }

    internal CelestialState StateAtSettledTick(string id, long atTicks)
    {
        RequireFuture(atTicks);
        var ship = spacecraft[id];
        // The campaign has resolved all crossings through this tick. The coast anchor may
        // be much older than the normal speculative automatic-primary prediction window.
        return ship.Coast is { } coast
            ? OrbitalNavigation.ToSystem(catalogue, ship.Primary, atTicks, coast.StateAt(atTicks))
            : StateAt(id, atTicks);
    }
}
