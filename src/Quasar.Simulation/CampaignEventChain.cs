namespace Quasar.Simulation;

/// <summary>A tick-local effect identity, scoped by the event timestamp.</summary>
public sealed record CampaignEventId(string SystemId, string SpacecraftId, int Ordinal)
    : IComparable<CampaignEventId>
{
    public int CompareTo(CampaignEventId? other)
    {
        if (other is null) return 1;
        var bySystem = StringComparer.Ordinal.Compare(SystemId, other.SystemId);
        if (bySystem != 0) return bySystem;
        var byShip = StringComparer.Ordinal.Compare(SpacecraftId, other.SpacecraftId);
        return byShip != 0 ? byShip : Ordinal.CompareTo(other.Ordinal);
    }
}

public sealed record CampaignEvent(long Sequence, long AtTicks, CampaignEventId Id, CampaignEventId? Cause, string Kind);

internal sealed record PendingCampaignEvent(CampaignEventId Id, CampaignEventId? Cause, string Kind);

internal static class CampaignEventChain
{
    internal const int MaximumEventsPerTick = 100_000;

    // Each movement effect can name the same-tick effect that made it possible.
    internal static PendingCampaignEvent[] Resolve(IEnumerable<PendingCampaignEvent> effects)
    {
        var events = new Dictionary<CampaignEventId, PendingCampaignEvent>();
        foreach (var effect in effects)
        {
            if (events.TryGetValue(effect.Id, out var previous))
            {
                if (previous != effect) throw new InvalidOperationException("Conflicting same-tick event identity.");
                continue;
            }
            if (events.Count == MaximumEventsPerTick)
                throw new InvalidOperationException("Same-tick event limit exceeded.");
            events.Add(effect.Id, effect);
        }

        var ready = new PriorityQueue<PendingCampaignEvent, CampaignEventId>();
        var dependent = new Dictionary<CampaignEventId, List<PendingCampaignEvent>>();
        foreach (var effect in events.Values)
        {
            if (effect.Cause is null)
            {
                ready.Enqueue(effect, effect.Id);
                continue;
            }
            if (!events.ContainsKey(effect.Cause))
                throw new InvalidOperationException("Missing same-tick event dependency.");
            if (!dependent.TryGetValue(effect.Cause, out var children))
                dependent.Add(effect.Cause, children = []);
            children.Add(effect);
        }

        var result = new List<PendingCampaignEvent>(events.Count);
        while (ready.TryDequeue(out var effect, out _))
        {
            result.Add(effect);
            if (dependent.TryGetValue(effect.Id, out var children))
                foreach (var child in children)
                    ready.Enqueue(child, child.Id);
        }
        if (result.Count != events.Count)
            throw new InvalidOperationException("Cyclic same-tick event dependencies.");
        return [.. result];
    }
}
