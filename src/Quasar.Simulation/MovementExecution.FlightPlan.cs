using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Timing for an active committed course, without sampled geometry.</summary>
public sealed record CommittedFlightPlan(
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long StartTicks,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long ArrivalTicks,
    string ArrivalKind,
    IReadOnlyList<FlightPlanPhase> Phases,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? PropellantAtArrivalKg = null)
{
    public bool Equals(CommittedFlightPlan? other) => other is not null
        && StartTicks == other.StartTicks && ArrivalTicks == other.ArrivalTicks
        && ArrivalKind == other.ArrivalKind && PropellantAtArrivalKg == other.PropellantAtArrivalKg
        && Phases.SequenceEqual(other.Phases);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(StartTicks);
        hash.Add(ArrivalTicks);
        hash.Add(ArrivalKind);
        hash.Add(PropellantAtArrivalKg);
        foreach (var phase in Phases) hash.Add(phase);
        return hash.ToHashCode();
    }
}

public sealed record FlightPlanPhase(string Kind,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long StartTicks,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long EndTicks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? AngleDegrees = null);

public sealed partial class MovementExecution
{
    internal CommittedFlightPlan? FlightPlanOf(string id)
    {
        var ship = spacecraft[id];
        if (ship.Plan is { } plan && ElapsedTicks < plan.ArrivalTicks)
        {
            if (plan.Finite is { } finite) return PoweredFlightPlan(plan, finite);
            // Legacy impulses have no duration to show. The time between them is coast.
            if (plan.TargetBodyId is not null)
                return new(plan.DepartureTicks, plan.ArrivalTicks, "body-center",
                    [new("coast", plan.DepartureTicks, plan.ArrivalTicks)]);
        }
        if (ship.SailCourse is { } sailCourse && ElapsedTicks < sailCourse.ArrivalTicks)
            return SailFlightPlan(sailCourse);
        return null;
    }

    private static CommittedFlightPlan PoweredFlightPlan(TrajectoryPlan plan, FiniteCourse course)
    {
        var phases = new List<FlightPlanPhase>(4);
        AddPhase(phases, "initial-coast", plan.DepartureTicks, course.Departure.StartTicks);
        AddPhase(phases, "departure-burn", course.Departure.StartTicks, course.Departure.EndTicks);
        AddPhase(phases, "coast", course.Departure.EndTicks, course.Braking.StartTicks);
        AddPhase(phases, "braking-burn", course.Braking.StartTicks, course.Braking.EndTicks);
        return new(plan.DepartureTicks, plan.ArrivalTicks, course.Arrival.Kind, phases.AsReadOnly(), course.RemainingPropellantKg);
    }

    private static CommittedFlightPlan SailFlightPlan(SailCourse course)
    {
        var start = course.State.DepartureTicks;
        var cursor = start;
        var phases = new List<FlightPlanPhase>(course.State.Maneuvers.Length * 2 + 1);
        foreach (var trim in course.State.Maneuvers)
        {
            var trimStart = checked(start + trim.OffsetSeconds * TimeSpan.TicksPerSecond);
            var trimEnd = checked(trimStart + trim.DurationSeconds * TimeSpan.TicksPerSecond);
            AddPhase(phases, "coast", cursor, trimStart);
            AddPhase(phases, "sail-trim", trimStart, trimEnd, trim.AngleDegrees);
            cursor = trimEnd;
        }
        AddPhase(phases, "coast", cursor, course.ArrivalTicks);
        return new(start, course.ArrivalTicks, "flyby", phases.AsReadOnly());
    }

    private static void AddPhase(List<FlightPlanPhase> phases, string kind, long start, long end, double? angleDegrees = null)
    {
        if (end > start) phases.Add(new(kind, start, end, angleDegrees));
    }
}
