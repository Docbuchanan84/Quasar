namespace Quasar.Simulation;

public sealed record MovementEvent(long AtTicks, string SpacecraftId, string Kind);
public sealed record MovementView(string SpacecraftId, long AtTicks, CelestialState State, string Status,
    string? DestinationId, long? ArrivalTicks, double? RequiredDeltaVKmPerSecond, TransferFuelEstimate? Fuel,
    PropulsionPerformance? Propulsion = null, long? BurnEndTicks = null);

/// <summary>
/// Single-writer, headless movement owner. Advance considers queued boundaries and eligible analytical coasts.
/// Positions are pure timestamp queries. Cancellation retains momentum and resumes an unforced coast.
/// </summary>
public sealed partial class MovementExecution(CelestialPositionService catalogue)
{
    private sealed class Spacecraft(string primary, TwoBodyTrajectory? coast, IPropulsionComponent? propulsion)
    {
        public IPropulsionComponent? Propulsion = propulsion;
        public string? Name;
        public ActiveBurn? Burn;
        public SailTrajectory? Sailing;
        public SailCourse? SailCourse;
        public string Primary = primary;
        public TwoBodyTrajectory? Coast = coast;
        public bool AutomaticPrimary;
        public TrajectoryPlan? Plan;
        public (TrajectoryDestination Destination, long ArrivalTicks)? Rendezvous;
        public long Generation;
        public int NextBoundary;

        public Spacecraft Copy() => (Spacecraft)MemberwiseClone();
    }
    private readonly Dictionary<string, Spacecraft> spacecraft = new(StringComparer.Ordinal);
    private readonly PriorityQueue<(string Id, long Generation), (long Ticks, long Sequence)> boundaries = new();
    private long sequence;
    public long ElapsedTicks { get; private set; }

    public void AddSpacecraft(string id, CelestialState state, string primaryBodyId, SpacecraftPropulsion? propulsion = null,
        bool automaticPrimary = false, string? name = null) => AddShip(id, state, primaryBodyId, propulsion, automaticPrimary, name);

    private void AddShip(string id, CelestialState state, string primaryBodyId, IPropulsionComponent? propulsion,
        bool automaticPrimary, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(id) || spacecraft.ContainsKey(id)) throw new ArgumentException("Spacecraft identity must be unique and nonempty.");
        state.RequireFinite();
        var coast = NewCoast(state, primaryBodyId);
        propulsion?.Validate();
        spacecraft.Add(id, new(primaryBodyId, coast, propulsion)
        {
            AutomaticPrimary = automaticPrimary,
            Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim()
        });
    }

    internal string DisplayNameOf(string id)
    {
        if (spacecraft.TryGetValue(id, out var ship) && !string.IsNullOrWhiteSpace(ship.Name))
            return ship.Name;
        return id switch
        {
            SystemLab.ShipId => "Pathfinder",
            SystemLab.SailcraftId => "Sundiver",
            SystemLab.SurveyorId => "Surveyor",
            _ => id
        };
    }

    internal static CelestialBody? FindPrimaryStar(CelestialPositionService catalogue)
    {
        if (catalogue.Bodies.TryGetValue(SolarSystem.Sun, out var sun) && sun.Kind == CelestialBodyKind.Star)
            return sun;
        return catalogue.Bodies.Values
            .Where(body => body.Kind == CelestialBodyKind.Star && body.ParentId is null)
            .OrderBy(body => body.Id, StringComparer.Ordinal)
            .FirstOrDefault()
            ?? catalogue.Bodies.Values
                .Where(body => body.Kind == CelestialBodyKind.Star)
                .OrderBy(body => body.Id, StringComparer.Ordinal)
                .FirstOrDefault();
    }

    public CelestialState StateAt(string id, long atTicks)
    {
        RequireFuture(atTicks);
        var ship = spacecraft[id];
        if (ship.SailCourse is { } sailCourse)
            return atTicks <= sailCourse.ArrivalTicks ? sailCourse.StateAt(atTicks)
                : PredictCoast(sailCourse.ArrivalCoast, sailCourse.State.TargetId, atTicks, sailCourse.ArrivalTicks).State;
        if (ship.Sailing is { } sailing)
        {
            if (atTicks > sailing.EndTicks)
                return PredictCoast(sailing.EndCoast, ship.Primary, atTicks, sailing.EndTicks).State;
            return OrbitalNavigation.ToSystem(catalogue, ship.Primary, atTicks, sailing.StateAt(atTicks));
        }
        if (ship.Burn is { } burn)
        {
            if (atTicks > burn.Path.EndTicks)
                return PredictCoast(burn.EndCoast, ship.Primary, atTicks, burn.Path.EndTicks).State;
            return OrbitalNavigation.ToSystem(catalogue, ship.Primary, atTicks, burn.Path.StateAt(atTicks));
        }
        if (ship.Plan is { } plan)
        {
            if (plan.Finite is { } finite && atTicks > plan.ArrivalTicks)
                return PredictCoast(finite.ArrivalCoast, finite.Arrival.PrimaryBodyId, atTicks, plan.ArrivalTicks).State;
            return atTicks <= plan.ArrivalTicks ? plan.StateAt(atTicks) : plan.Destination.StateAt(catalogue, atTicks);
        }
        if (ship.Rendezvous is { } target) return target.Destination.StateAt(catalogue, atTicks);
        return ship.AutomaticPrimary ? PredictCoast(ship.Coast!, ship.Primary, atTicks).State
            : OrbitalNavigation.ToSystem(catalogue, ship.Primary, atTicks, ship.Coast!.StateAt(atTicks));
    }

    private void RequireFuture(long atTicks)
    {
        if (atTicks < ElapsedTicks) throw new ArgumentOutOfRangeException(nameof(atTicks), "Execution queries describe current/future state, not discarded order history.");
    }

    public MovementView View(string id)
    {
        var ship = spacecraft[id]; var plan = ship.Plan;
        var status = ship switch
        {
            { Sailing: not null } => "Sailing",
            { Burn: not null } => "Burning",
            { Plan: not null } => "Underway",
            { SailCourse: not null } => "Underway",
            { Rendezvous: not null } => "Arrived",
            _ => "Coasting"
        };
        return new(id, ElapsedTicks, StateAt(id, ElapsedTicks),
            status,
            plan?.TargetBodyId ?? ship.SailCourse?.State.TargetId, plan?.ArrivalTicks ?? ship.SailCourse?.ArrivalTicks,
            plan?.RequiredDeltaVKmPerSecond, plan?.Fuel, PropulsionAt(ship, ElapsedTicks)?.CalculatePerformance(),
            ship.Burn?.Path.EndTicks);
    }

    internal (Position3? Heading, bool Thrusting) MapPose(string id, Velocity3 velocity)
    {
        var ship = spacecraft[id];
        var direction = ActiveThrustDirection(ship);
        // The lab has no separate coasting attitude or modeled sailcraft nose.
        var forward = Vector3d.From(direction?.ToVelocity() ?? velocity);
        var speed = forward.Length;
        return (double.IsFinite(speed) && speed > 0 ? (forward / speed).Position : null, direction is not null);
    }

    private CartesianState? ActiveThrustDirection(Spacecraft ship)
    {
        if (ship.Burn is { } burn && InBurnWindow(burn.Path.StartTicks, burn.Path.EndTicks))
            return burn.State.UnitDirection;
        if (ship.Plan?.Finite is { } finite)
        {
            if (InBurnWindow(finite.Departure.StartTicks, finite.Departure.EndTicks))
                return finite.State.DepartureDirection;
            if (InBurnWindow(finite.Braking.StartTicks, finite.Braking.EndTicks))
                return finite.State.BrakingDirection;
        }
        return null;
    }

    private bool InBurnWindow(long startTicks, long endTicks) => startTicks <= ElapsedTicks && ElapsedTicks < endTicks;

    public TrajectoryPlan? CommittedPlan(string id) => spacecraft[id].Plan;

    internal IEnumerable<(string ShipId, string TargetId)> PoweredCourseDestinations()
    {
        foreach (var (shipId, ship) in spacecraft)
            if (ship.Plan?.TargetBodyId is { } targetId) yield return (shipId, targetId);
    }

    internal NavigationOptions? NavigationOf(string id)
    {
        var ship = spacecraft[id];
        return ship.Propulsion?.Navigation is { } navigation ? navigation with
        {
            CanPlot = ship is { Burn: null, Sailing: null, SailCourse: null },
            HasCourse = ship.Plan is not null || ship.SailCourse is not null
        } : null;
    }

    public void Commit(string id, TrajectoryPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var ship = spacecraft[id];
        if (ship.Propulsion is SolarSail) throw new InvalidOperationException("Use sail orders for this spacecraft.");
        if (ship.Burn is not null) throw new InvalidOperationException("Cut thrust before committing a course.");
        if (!ReferenceEquals(plan.Catalogue, catalogue))
            throw new InvalidOperationException("The celestial catalogue changed. Preview again before committing.");
        if (plan.DepartureTicks != ElapsedTicks || plan.InitialState != StateAt(id, ElapsedTicks))
            throw new InvalidOperationException("The departure state or time changed. Preview again before committing.");
        var propulsion = PropulsionAt(ship, ElapsedTicks);
        if (plan.Finite is { } finite && (finite.State.Propulsion != propulsion || finite.State.PrimaryBodyId != ship.Primary))
            throw new InvalidOperationException("The spacecraft propulsion or gravity primary changed. Preview again before committing.");
        ship.Propulsion = propulsion;
        ship.Plan = plan; ship.Rendezvous = null; ship.Generation++; ship.NextBoundary = 0;
        ship.Primary = plan.Finite?.PrimaryAt(plan.DepartureTicks) ?? plan.Segments[0].PrimaryBodyId;
        ship.Coast = null;
        ship.AutomaticPrimary = false;
        Schedule(id, ship);
        CompactQueue();
    }

    public void Cancel(string id)
    {
        var ship = spacecraft[id];
        if (ship.SailCourse is not null)
        {
            ship.Coast = NewCoast(StateAt(id, ElapsedTicks), ship.Primary);
            ship.SailCourse = null;
            ship.AutomaticPrimary = true;
            ship.Generation++;
            CompactQueue();
            return;
        }
        if (ship.Plan is null) throw new InvalidOperationException("No committed course to cancel.");

        ship.Coast = NewCoast(StateAt(id, ElapsedTicks), ship.Primary);
        ship.Propulsion = PropulsionAt(ship, ElapsedTicks);
        ship.AutomaticPrimary = true;
        ship.Plan = null; ship.Generation++;
        CompactQueue();
    }

    /// <summary>Stop at the earliest boundary and handle every simultaneous event; caller decides whether to resume.</summary>
    public MovementEvent[] Advance(TimeSpan duration) => Advance(duration, null);

    internal MovementEvent[] Advance(TimeSpan duration, MovementAdvanceMetrics? metrics)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(duration.Ticks);
        var deadline = checked(ElapsedTicks + duration.Ticks);
        return ApplyAdvance(PrepareAdvance(ElapsedTicks, deadline, duration.Ticks > 0, metrics: metrics));
    }

    internal sealed record PreparedAdvance(long AtTicks, bool HasBoundary, List<(string Id, CoastPatch Patch)> Patches);

    internal PreparedAdvance PrepareAdvance(long from, long deadline, bool checkCoasts = true,
        IEnumerable<string>? coastsToCheck = null, MovementAdvanceMetrics? metrics = null)
    {
        DiscardObsolete();
        var scheduled = boundaries.TryPeek(out _, out var next);
        var at = scheduled ? Math.Min(deadline, next.Ticks) : deadline;
        var patches = new List<(string Id, CoastPatch Patch)>();
        if (metrics is not null)
        {
            metrics.Advances++;
            metrics.SpacecraftVisited += coastsToCheck?.Count() ?? spacecraft.Count;
        }
        if (checkCoasts || metrics is not null)
        {
            var candidates = coastsToCheck is null
                ? spacecraft
                : coastsToCheck.Select(id => KeyValuePair.Create(id, spacecraft[id]));
            foreach (var (id, ship) in candidates)
            {
                if (!ship.AutomaticPrimary || ship.Coast is not { } coast) continue;
                if (metrics is not null) metrics.AutomaticCoastsVisited++;
                var cursor = from;
                while (checkCoasts && cursor <= at)
                {
                    var through = cursor > long.MaxValue - SearchWindow ? at : Math.Min(at, cursor + SearchWindow);
                    if (metrics is not null) metrics.CoastSearchWindows++;
                    if (FindCoastPatch(coast, ship.Primary, cursor, through, advanceMetrics: metrics) is { } patch)
                    {
                        at = patch.AtTicks;
                        patches.Add((id, patch));
                        break;
                    }
                    if (through == at) break;
                    cursor = through;
                }
            }
        }
        return new(at, scheduled && next.Ticks == at || patches.Count > 0, patches);
    }

    internal MovementEvent[] ApplyAdvance(PreparedAdvance prepared)
    {
        var at = prepared.AtTicks;
        var events = new List<MovementEvent>();
        foreach (var (id, patch) in prepared.Patches)
        {
            if (patch.AtTicks != at) continue;
            var ship = spacecraft[id];
            ship.Primary = patch.Primary;
            ship.Coast = patch.Coast;
            events.Add(new(at, id, "primary-change"));
        }
        while (boundaries.TryPeek(out var entry, out var priority) && priority.Ticks == at)
        {
            boundaries.Dequeue();
            var ship = spacecraft[entry.Id];
            if (entry.Generation != ship.Generation) continue;
            if (ship.SailCourse is { } sailCourse)
            {
                var boundary = sailCourse.Boundaries[ship.NextBoundary++];
                ship.Primary = sailCourse.PrimaryAt(at);
                if (at == sailCourse.ArrivalTicks)
                {
                    ship.SailCourse = null;
                    ship.Coast = sailCourse.ArrivalCoast;
                    ship.AutomaticPrimary = true;
                    ship.Generation++;
                }
                Schedule(entry.Id, ship);
                events.Add(new(at, entry.Id, boundary.Kind));
                continue;
            }
            if (ship.Sailing is { } sailing)
            {
                EndSailing(ship, sailing.EndCoast);
                events.Add(new(at, entry.Id, "sail-complete"));
                continue;
            }
            if (ship.Burn is { } burn)
            {
                EndBurn(ship, at, burn.EndCoast);
                events.Add(new(at, entry.Id, burn.Path.ExhaustsPropellant ? "burn-exhausted" : "burn-complete"));
                continue;
            }
            if (ship.Plan is not { } plan) continue;
            if (plan.Finite is { } finite)
            {
                ship.Primary = finite.PrimaryAt(at);
                var boundary = finite.Boundaries[ship.NextBoundary];
                if (at == finite.Braking.EndTicks)
                {
                    ship.Propulsion = PropulsionAt(ship, at);
                    ship.Coast = finite.ArrivalCoast;
                    ship.Plan = null;
                    ship.AutomaticPrimary = true;
                    events.Add(new(at, entry.Id, boundary.Kind));
                }
                else
                {
                    ship.NextBoundary++;
                    events.Add(new(at, entry.Id, boundary.Kind));
                    Schedule(entry.Id, ship);
                }
                continue;
            }
            ship.NextBoundary++;
            if (ship.NextBoundary == plan.Segments.Count)
            {
                ship.Rendezvous = (plan.Destination, at); ship.Plan = null;
                events.Add(new(at, entry.Id, "arrival"));
            }
            else
            {
                ship.Primary = plan.Segments[ship.NextBoundary].PrimaryBodyId;
                events.Add(new(at, entry.Id, "patch"));
                Schedule(entry.Id, ship);
            }
        }
        ElapsedTicks = at;
        return [.. events.OrderBy(e => e.SpacecraftId, StringComparer.Ordinal)];
    }

    private TwoBodyTrajectory NewCoast(CelestialState state, string primary) => new(
        TrajectoryPlanner.Subtract(state, catalogue.GetState(primary, ElapsedTicks)), ElapsedTicks,
        catalogue.GetEnvironment(primary).GravitationalParameterKm3PerSecond2);

    private static long? BoundaryTicks(Spacecraft ship) => ship.Plan?.Finite is { } finite
        ? finite.Boundaries[ship.NextBoundary].Ticks
        : ship.SailCourse?.Boundaries[ship.NextBoundary].At ?? ship.Sailing?.EndTicks
            ?? ship.Burn?.Path.EndTicks ?? ship.Plan?.Segments[ship.NextBoundary].EndTicks;

    private void Schedule(string id, Spacecraft ship)
    {
        if (BoundaryTicks(ship) is { } ticks)
            boundaries.Enqueue((id, ship.Generation), (ticks, sequence++));
    }

    private void DiscardObsolete()
    {
        while (boundaries.TryPeek(out var entry, out _)
            && (spacecraft[entry.Id].Generation != entry.Generation || BoundaryTicks(spacecraft[entry.Id]) is null))
            boundaries.Dequeue();
    }

    private void CompactQueue()
    {
        if (boundaries.Count <= spacecraft.Count * 2 + 1024) return;
        boundaries.Clear();
        foreach (var (id, ship) in spacecraft.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            Schedule(id, ship);
    }
}

/// <summary>Optional work counters for a single writer running movement advances.</summary>
internal sealed class MovementAdvanceMetrics
{
    public long Advances;
    public long SpacecraftVisited;
    public long AutomaticCoastsVisited;
    public long CoastSearchWindows;
    public long GravityChildrenConsidered;
    public long GravityBoundariesSearched;
    public long CoastStatesSampled;
}
