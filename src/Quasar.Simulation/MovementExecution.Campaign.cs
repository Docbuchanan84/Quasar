namespace Quasar.Simulation;

public sealed partial class MovementExecution
{
    internal bool HasSpacecraft => spacecraft.Count != 0;

    // Only the spacecraft affected by this boundary need working copies. The queue
    // is derived, and the campaign writer holds exclusive access during the probe.
    internal MovementExecution StageBoundary(PreparedAdvance boundary)
    {
        var staged = new MovementExecution(catalogue) { ElapsedTicks = ElapsedTicks, sequence = sequence };
        foreach (var (id, patch) in boundary.Patches)
            if (patch.AtTicks == boundary.AtTicks)
                staged.spacecraft.TryAdd(id, spacecraft[id].Copy());

        var due = new List<((string Id, long Generation) Element, (long Ticks, long Sequence) Priority)>();
        try
        {
            while (boundaries.TryPeek(out var entry, out var priority) && priority.Ticks == boundary.AtTicks)
            {
                due.Add((entry, priority));
                boundaries.Dequeue();
                var ship = spacecraft[entry.Id];
                if (entry.Generation != ship.Generation || BoundaryTicks(ship) is null) continue;
                staged.spacecraft.TryAdd(entry.Id, ship.Copy());
                staged.boundaries.Enqueue(entry, priority);
            }
        }
        finally
        {
            boundaries.EnqueueRange(due);
        }
        return staged;
    }

    internal void CommitBoundary(MovementExecution staged)
    {
        while (boundaries.TryPeek(out _, out var priority) && priority.Ticks == staged.ElapsedTicks)
            boundaries.Dequeue();
        foreach (var (id, ship) in staged.spacecraft)
            spacecraft[id] = ship;
        boundaries.EnqueueRange(staged.boundaries.UnorderedItems);
        sequence = staged.sequence;
        ElapsedTicks = staged.ElapsedTicks;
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

    /// <summary>
    /// Advances the local materialized clock to a campaign-settled tick where no
    /// movement boundary occurred in (ElapsedTicks, atTicks].
    /// </summary>
    internal void SettleToTick(long atTicks)
    {
        if (atTicks < ElapsedTicks)
            throw new ArgumentOutOfRangeException(nameof(atTicks), "Cannot settle movement clock backward.");
        if (atTicks == ElapsedTicks) return;
        DiscardObsolete();
        if (boundaries.TryPeek(out _, out var next) && next.Ticks <= atTicks)
            throw new InvalidOperationException("Cannot settle past an unresolved movement boundary.");
        ElapsedTicks = atTicks;
    }
}
