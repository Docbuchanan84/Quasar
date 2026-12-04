using System.Collections.Immutable;
using System.Text.Json;

namespace Quasar.Simulation;

public enum CampaignInterruption { PauseOnArrival, Continue }

public sealed record CampaignContextState(string SystemId, SimulationState Movement,
    string? PrimaryBodyId = null, SystemReferenceFrame? Frame = null, string? ReferenceEpoch = null)
{
    public static CampaignContextState Capture(SystemDefinition definition, MovementExecution movement)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(movement);
        if (!ReferenceEquals(definition.Catalogue, movement.Catalogue))
            throw new ArgumentException("The movement owner belongs to a different catalogue.", nameof(movement));
        return new(definition.Id.Value, movement.ExportState(), definition.PrimaryBodyId,
            definition.Frame, definition.ReferenceEpoch);
    }
}
public sealed record CampaignCheckpoint(int FormatVersion, long AtTicks, long LastEventSequence,
    CampaignInterruption Interruption, ImmutableArray<CampaignContextState> Contexts, ImmutableArray<CampaignEvent> Events)
{
    public const int CurrentFormatVersion = 1;
}

public sealed record CampaignAdvance(long AtTicks, bool Interrupted, ImmutableArray<CampaignEvent> Events,
    int ContextProbes, int ContextCommits);

/// <summary>Headless campaign clock and movement contexts for the two-system milestone.</summary>
public sealed class MultiSystemCampaign
{
    private sealed class Context(SystemDefinition definition, MovementExecution movement, long searchedThrough)
    {
        public SystemDefinition Definition { get; } = definition;
        public MovementExecution Movement { get; } = movement;
        public long SearchedThrough = searchedThrough;
        public MovementExecution.PreparedAdvance? Next;
    }

    private readonly Lock gate = new();
    private readonly SortedDictionary<string, Context> contexts = new(StringComparer.Ordinal);
    private readonly KeyValuePair<string, Context>[] active;
    private readonly CampaignInterruption interruption;
    private readonly List<CampaignEvent> events;
    private long elapsedTicks;
    private long lastEventSequence;

    public MultiSystemCampaign(IEnumerable<CampaignContextState> systems,
        CampaignInterruption interruption = CampaignInterruption.PauseOnArrival)
        : this(new(CampaignCheckpoint.CurrentFormatVersion, 0, 0, interruption, [.. systems], []))
    {
    }

    private MultiSystemCampaign(CampaignCheckpoint state)
    {
        if (state.FormatVersion != CampaignCheckpoint.CurrentFormatVersion || state.Contexts.IsDefaultOrEmpty
            || state.AtTicks < 0 || state.Events.IsDefault || state.LastEventSequence != state.Events.Length
            || !Enum.IsDefined(state.Interruption))
            throw new InvalidDataException("Invalid or unsupported multi-system checkpoint.");

        elapsedTicks = state.AtTicks;
        lastEventSequence = state.LastEventSequence;
        interruption = state.Interruption;
        events = [.. state.Events];
        foreach (var system in state.Contexts)
        {
            if (system is null || string.IsNullOrWhiteSpace(system.SystemId)
                || system.Movement is null || system.Movement.ElapsedTicks < 0 || system.Movement.ElapsedTicks > elapsedTicks)
                throw new InvalidDataException("Invalid campaign context or materialized tick.");
            var movement = MovementExecution.RestoreState(system.Movement);
            if (elapsedTicks > 0 && movement.HasSpacecraft &&
                movement.PrepareAdvance(movement.ElapsedTicks, elapsedTicks).HasBoundary)
                throw new InvalidDataException("A context has an unresolved boundary at or before the campaign clock.");
            var definition = RestoreDefinition(system, movement);
            if (!contexts.TryAdd(system.SystemId, new(definition, movement, elapsedTicks)))
                throw new InvalidDataException("Duplicate system identity in the campaign.");
        }
        active = [.. contexts.Where(entry => entry.Value.Movement.HasSpacecraft)];
        ValidateHistory();
    }

    private static SystemDefinition RestoreDefinition(CampaignContextState state, MovementExecution movement)
    {
        try
        {
            return new(SystemId.Parse(state.SystemId), movement.Catalogue, state.PrimaryBodyId, state.Frame, state.ReferenceEpoch);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            throw new InvalidDataException("Invalid scoped system definition in campaign checkpoint.", exception);
        }
    }

    private void ValidateHistory()
    {
        long previousTick = 0;
        var sameTick = new List<PendingCampaignEvent>();
        for (var index = 0; index < events.Count; index++)
        {
            var entry = events[index];
            if (entry is null || entry.Id is null || entry.Sequence != index + 1 || entry.AtTicks < previousTick
                || entry.AtTicks > elapsedTicks || entry.Id.Ordinal < 0 || string.IsNullOrWhiteSpace(entry.Id.SystemId)
                || !contexts.TryGetValue(entry.Id.SystemId, out var context) || string.IsNullOrWhiteSpace(entry.Id.SpacecraftId)
                || !context.Movement.ContainsSpacecraft(entry.Id.SpacecraftId) || string.IsNullOrWhiteSpace(entry.Kind))
                throw new InvalidDataException("Invalid multi-system event history.");
            if (entry.AtTicks != previousTick)
            {
                RequireCanonicalOrder();
                sameTick.Clear();
            }
            sameTick.Add(new(entry.Id, entry.Cause, entry.Kind));
            previousTick = entry.AtTicks;
        }
        RequireCanonicalOrder();

        void RequireCanonicalOrder()
        {
            if (sameTick.Count == 0) return;
            try
            {
                if (!sameTick.SequenceEqual(CampaignEventChain.Resolve(sameTick)))
                    throw new InvalidDataException("Multi-system events are out of canonical same-tick order.");
            }
            catch (InvalidOperationException exception)
            {
                throw new InvalidDataException("Invalid same-tick history dependency.", exception);
            }
        }
    }

    /// <summary>Read a bounded page of committed outcomes for presentation or notification.</summary>
    public ImmutableArray<CampaignEvent> EventsAfter(long sequence, int limit)
    {
        lock (gate)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(sequence);
            ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 1000);
            return sequence >= events.Count
                ? []
                : [.. events.GetRange((int)sequence, Math.Min(events.Count - (int)sequence, limit))];
        }
    }

    public long AtTicks
    {
        get { lock (gate) return elapsedTicks; }
    }

    public long MaterializedTick(SystemId systemId)
    {
        lock (gate) return contexts[systemId.Value].Movement.ElapsedTicks;
    }

    public CelestialState SpacecraftState(SystemId systemId, string spacecraftId)
    {
        lock (gate) return contexts[systemId.Value].Movement.StateAtSettledTick(spacecraftId, elapsedTicks);
    }

    public CelestialState BodyState(ScopedBodyId body)
    {
        lock (gate) return contexts[body.System.Value].Definition.BodyStateAt(body, elapsedTicks);
    }

    public SystemReferenceFrame? SystemFrame(SystemId systemId)
    {
        lock (gate) return contexts[systemId.Value].Definition.Frame;
    }

    /// <summary>Advance through due boundaries, publishing only completed same-tick chains.</summary>
    public CampaignAdvance AdvanceTo(long deadline)
    {
        lock (gate)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(deadline, elapsedTicks);
            var emitted = new List<CampaignEvent>();
            var probes = 0;
            var commits = 0;
            while (deadline > elapsedTicks)
            {
                var earliest = deadline;
                foreach (var (_, context) in active)
                {
                    if (context.Next is null && context.SearchedThrough < deadline)
                    {
                        var prepared = context.Movement.PrepareAdvance(context.SearchedThrough, deadline);
                        probes++;
                        if (prepared.HasBoundary)
                            context.Next = prepared;
                        else
                            context.SearchedThrough = deadline;
                    }
                    earliest = Math.Min(earliest, context.Next?.AtTicks ?? deadline);
                }

                var staged = new List<(Context Context, MovementExecution Movement)>();
                var effects = new List<PendingCampaignEvent>();
                foreach (var (id, context) in active)
                {
                    if (context.Next is not { } next || next.AtTicks != earliest) continue;
                    var movement = context.Movement.StageBoundary(next);
                    PrepareChain(id, movement, next, effects);
                    staged.Add((context, movement));
                }

                if (staged.Count == 0)
                {
                    elapsedTicks = deadline;
                    break;
                }

                var resolved = CampaignEventChain.Resolve(effects);
                var finalSequence = checked(lastEventSequence + resolved.LongLength);
                var published = new CampaignEvent[resolved.Length];
                for (var index = 0; index < resolved.Length; index++)
                {
                    var effect = resolved[index];
                    published[index] = new(lastEventSequence + index + 1, earliest, effect.Id, effect.Cause, effect.Kind);
                }

                events.AddRange(published);
                emitted.AddRange(published);
                foreach (var (context, movement) in staged)
                {
                    context.Movement.CommitBoundary(movement);
                    context.Next = null;
                    context.SearchedThrough = earliest;
                }
                lastEventSequence = finalSequence;
                elapsedTicks = earliest;
                commits += staged.Count;
                if (interruption == CampaignInterruption.PauseOnArrival && resolved.Any(EndsFlight))
                    return new(elapsedTicks, true, [.. emitted], probes, commits);
            }
            return new(elapsedTicks, false, [.. emitted], probes, commits);
        }
    }

    private static bool EndsFlight(PendingCampaignEvent effect) =>
        effect.Kind is "arrival" or "course-approach-complete" or "course-orbit-inserted" or "sail-flyby";

    private static void PrepareChain(string systemId, MovementExecution movement,
        MovementExecution.PreparedAdvance next, List<PendingCampaignEvent> effects)
    {
        var lastByShip = new Dictionary<string, CampaignEventId>(StringComparer.Ordinal);
        var enteredPrimaries = new HashSet<(string ShipId, string PrimaryId)>();
        do
        {
            var events = movement.ApplyAdvance(next);
            if (events.Length == 0)
                throw new InvalidOperationException("A due movement boundary produced no event.");
            foreach (var movementEvent in events)
            {
                if (effects.Count == CampaignEventChain.MaximumEventsPerTick)
                    throw new InvalidOperationException("Same-tick event limit exceeded.");
                lastByShip.TryGetValue(movementEvent.SpacecraftId, out var cause);
                var id = new CampaignEventId(systemId, movementEvent.SpacecraftId, cause is null ? 0 : cause.Ordinal + 1);
                if (movementEvent.Kind == "primary-change"
                    && !enteredPrimaries.Add((id.SpacecraftId, movement.PrimaryOf(id.SpacecraftId))))
                    throw new InvalidOperationException("Repeated automatic-primary transition at the same tick.");
                effects.Add(new(id, cause, movementEvent.Kind));
                lastByShip[id.SpacecraftId] = id;
            }
            var changedShips = events.Select(effect => effect.SpacecraftId).Distinct(StringComparer.Ordinal);
            next = movement.PrepareAdvance(next.AtTicks, next.AtTicks, coastsToCheck: changedShips);
        } while (next.HasBoundary);
    }

    public byte[] Save()
    {
        CampaignCheckpoint checkpoint;
        lock (gate)
            checkpoint = new(CampaignCheckpoint.CurrentFormatVersion, elapsedTicks, lastEventSequence,
                interruption, [.. contexts.Select(entry => CampaignContextState.Capture(entry.Value.Definition, entry.Value.Movement))], [.. events]);
        return JsonSerializer.SerializeToUtf8Bytes(checkpoint, SimulationStateJson.Options);
    }

    public static MultiSystemCampaign Restore(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var state = JsonSerializer.Deserialize<CampaignCheckpoint>(bytes, SimulationStateJson.Options)
                ?? throw new InvalidDataException("Missing multi-system checkpoint.");
            return new(state);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or FormatException or ArithmeticException)
        {
            throw new InvalidDataException("Malformed multi-system checkpoint JSON.", exception);
        }
    }
}
