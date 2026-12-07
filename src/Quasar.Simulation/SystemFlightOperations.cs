using System.Collections.Immutable;
using System.Globalization;

namespace Quasar.Simulation;

public sealed record VesselClassDescriptor(string Id, string Label, string Summary);

public sealed record SpawnedVesselResult(string SystemId, string ShipId, string Name, string VesselClass, string AnchorBodyId);

public sealed record SpacecraftTelemetry(
    string Id,
    string Name,
    CelestialState State,
    Position3? MapHeading,
    bool MapThrusting,
    NavigationOptions? Navigation,
    ShipStatus? ShipStatus,
    SailStatus? SolarSail,
    CommittedFlightPlan? FlightPlan,
    TrajectoryDisplay? Trajectory,
    string FlightPathVersion);

/// <summary>
/// Generalized spacecraft factory, telemetry projection, and flight-planning operations
/// that work identically across Sol and any procedurally generated star system.
/// </summary>
public static class SystemFlightOperations
{
    public static ImmutableArray<VesselClassDescriptor> VesselClasses { get; } =
    [
        new("pathfinder", "Pathfinder (Fusion Torch)", "300 kN exploration torch · 1,000 km/s exhaust · 20,000 kg reaction mass"),
        new("sundiver", "Sundiver (Solar Sail)", "12,000 m² reflective sail · propellantless sunlight thrust & flybys"),
        new("surveyor", "Surveyor (Fission-Electric)", "10 MW fission-electric drive · 40 km/s exhaust · 6,000 kg argon"),
        new("freighter", "Orbital Freighter (200 t Cargo)", "420 kN industrial torch · 60,000 kg propellant · 200 t cargo hold (payload reduces Δv)"),
        new("shuttle", "Surface-to-Orbit Shuttle (35 t)", "High-thrust chemical shuttle · 45,000 kg refined propellant · 35 t cargo hold"),
    ];

    public static SpacecraftPropulsion CreatePathfinderPropulsion() => SystemLab.ExplorationTorch();

    public static SpacecraftPropulsion CreateSurveyorPropulsion() => new(
        9000,
        null,
        new(1000, 6000, 6000, "argon"),
        new(4000, 7, 2, 10, 0.6, 40_000, "argon"));

    public static SpacecraftPropulsion CreateFreighterPropulsion() => new(
        BaseDryMassKg: 70_000,
        Engine: new(DryMassKg: 14_000, LengthM: 18, DiameterM: 5.5, ThrustN: 420_000, ExhaustVelocityMPerSecond: 650_000, PropellantId: EconomyMaterials.RefinedPropellant),
        Tank: new(DryMassKg: 6_000, CapacityKg: 60_000, QuantityKg: 60_000, PropellantId: EconomyMaterials.RefinedPropellant));

    public static SpacecraftPropulsion CreateShuttlePropulsion() => new(
        BaseDryMassKg: 22_000,
        Engine: new(DryMassKg: 3_500, LengthM: 6, DiameterM: 3.2, ThrustN: 1_200_000, ExhaustVelocityMPerSecond: 6_200, PropellantId: EconomyMaterials.RefinedPropellant),
        Tank: new(DryMassKg: 2_500, CapacityKg: 45_000, QuantityKg: 45_000, PropellantId: EconomyMaterials.RefinedPropellant));

    public static SolarSail CreateSundiverSail() => new(110, 30, 12_000);

    public static string NormalizeVesselClass(string? vesselClass) =>
        (vesselClass?.Trim().ToLowerInvariant()) switch
        {
            "pathfinder" or "torch" => "pathfinder",
            "sundiver" or "sail" or "sailcraft" => "sundiver",
            "surveyor" or "electric" => "surveyor",
            "freighter" or "orbital-freighter" or "cargo-freighter" => "freighter",
            "shuttle" or "surface-to-orbit-shuttle" => "shuttle",
            _ => throw new ArgumentException("Vessel class must be 'pathfinder', 'sundiver', 'surveyor', 'freighter', or 'shuttle'.", nameof(vesselClass))
        };

    public static SpawnedVesselResult SpawnVessel(
        SystemDefinition definition,
        MovementExecution movement,
        string vesselClass,
        string? anchorBodyId = null,
        string? customName = null,
        string? explicitShipId = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(movement);
        if (!ReferenceEquals(definition.Catalogue, movement.Catalogue))
            throw new ArgumentException("Movement owner belongs to a different system catalogue.", nameof(movement));

        var normalizedClass = NormalizeVesselClass(vesselClass);
        var catalogue = definition.Catalogue;
        var primaryStar = MovementExecution.FindPrimaryStar(catalogue)
            ?? (definition.PrimaryBodyId is { } pid && catalogue.Bodies.TryGetValue(pid, out var pbody) ? pbody : null)
            ?? throw new InvalidOperationException("System has no primary gravitating body.");

        var anchor = ResolveAnchor(definition, primaryStar, anchorBodyId);
        var existingIds = movement.ExportSpacecraft().Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var (shipId, displayName) = AllocateIdentity(normalizedClass, existingIds, customName, explicitShipId);
        var (state, primaryId) = ComputeSpawnOrbit(catalogue, primaryStar, anchor, normalizedClass, movement.ElapsedTicks, existingIds.Count);

        switch (normalizedClass)
        {
            case "pathfinder":
                movement.AddSpacecraft(shipId, state, primaryId, CreatePathfinderPropulsion(), automaticPrimary: true, name: displayName);
                break;
            case "surveyor":
                movement.AddSpacecraft(shipId, state, primaryId, CreateSurveyorPropulsion(), automaticPrimary: true, name: displayName);
                break;
            case "sundiver":
                movement.AddSailcraft(shipId, state, primaryId, CreateSundiverSail(), name: displayName);
                break;
            case "freighter":
                movement.AddSpacecraft(shipId, state, primaryId, CreateFreighterPropulsion(), automaticPrimary: true, name: displayName);
                break;
            case "shuttle":
                movement.AddSpacecraft(shipId, state, primaryId, CreateShuttlePropulsion(), automaticPrimary: true, name: displayName);
                break;
        }

        return new(definition.Id.Value, shipId, displayName, normalizedClass, anchor.Id);
    }

    public static SpacecraftState CreateInitialVesselState(
        SystemDefinition definition,
        string vesselClass,
        string? anchorBodyId = null,
        string? customName = null,
        string? explicitShipId = null,
        long atTicks = 0)
    {
        var temp = new MovementExecution(definition.Catalogue);
        if (atTicks > 0)
            temp.Advance(TimeSpan.FromTicks(atTicks));
        var spawned = SpawnVessel(definition, temp, vesselClass, anchorBodyId, customName, explicitShipId);
        return temp.ExportSpacecraft().Single(s => s.Id == spawned.ShipId);
    }

    public static SpacecraftTelemetry CaptureTelemetry(SystemDefinition definition, MovementExecution movement, string shipId, long atTicks)
    {
        var catalogue = definition.Catalogue;
        var state = atTicks == movement.ElapsedTicks
            ? movement.StateAt(shipId, atTicks)
            : movement.StateAtSettledTick(shipId, atTicks);
        var (heading, thrusting) = movement.MapPose(shipId, state.VelocityKmPerSecond);
        var name = movement.DisplayNameOf(shipId);
        var navigation = movement.NavigationOf(shipId);
        var flightPlan = movement.FlightPlanOf(shipId);
        var pathVersion = movement.FlightPathVersion(shipId);

        if (movement.IsSailcraft(shipId))
        {
            var sailStatus = BuildSailStatusAt(catalogue, movement, shipId, state, atTicks);
            var sailCourse = movement.CommittedSailCourse(shipId);
            var trajectory = sailCourse is not null ? PresentSail(catalogue, sailCourse) : null;
            return new(shipId, name, state, heading, thrusting, navigation, null, sailStatus, flightPlan, trajectory, pathVersion);
        }

        var view = movement.View(shipId);
        var plan = movement.CommittedPlan(shipId);
        var trajectoryDisplay = plan is not null ? SystemLab.Present(plan) : null;
        var shipStatus = BuildPoweredShipStatus(catalogue, movement, view, state, plan, atTicks);
        return new(shipId, name, state, heading, thrusting, navigation, shipStatus, null, flightPlan, trajectoryDisplay, pathVersion);
    }

    public static Func<CancellationToken, DestinationRoutes> CaptureDestinationOrder(
        SystemDefinition definition,
        MovementExecution movement,
        DestinationOrder order,
        Action<Action>? commitWrapper = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(order);

        if (!movement.ContainsSpacecraft(order.ShipId))
            throw new ArgumentException("Choose a spacecraft in this system.", nameof(order));

        var wrap = commitWrapper ?? (action => action());
        if (movement.IsSailcraft(order.ShipId))
            return CaptureSailDestination(definition, movement, order, wrap);

        return CaptureRocketDestination(definition, movement, order, wrap);
    }

    public static SailPreview PreviewSail(MovementExecution movement, string shipId, double? angleDegrees, int durationSeconds,
        CancellationToken cancellationToken = default)
    {
        if (!movement.ContainsSpacecraft(shipId) || !movement.IsSailcraft(shipId))
            throw new ArgumentException("Choose a sailcraft in this system.", nameof(shipId));
        return movement.PreviewSail(shipId, angleDegrees, durationSeconds, cancellationToken);
    }

    public static (string Version, Func<CancellationToken, FlightForecast> Forecast) CaptureFlightForecast(
        MovementExecution movement, string shipId) =>
        (movement.FlightPathVersion(shipId), movement.CaptureFlightForecast(shipId));

    public static void CancelCourse(MovementExecution movement, string shipId)
    {
        if (!movement.ContainsSpacecraft(shipId))
            throw new ArgumentException("Choose a spacecraft in this system.", nameof(shipId));
        movement.Cancel(shipId);
    }

    public static void StartBurn(MovementExecution movement, string shipId, string direction, int durationSeconds)
    {
        RequirePoweredShip(movement, shipId);
        movement.StartBurn(shipId, direction, durationSeconds);
    }

    public static void CutThrust(MovementExecution movement, string shipId)
    {
        RequirePoweredShip(movement, shipId);
        movement.CutThrust(shipId);
    }

    public static void StartSailTrim(MovementExecution movement, string shipId, double angleDegrees, int durationSeconds)
    {
        if (!movement.ContainsSpacecraft(shipId) || !movement.IsSailcraft(shipId))
            throw new ArgumentException("Choose a sailcraft for this sail order.", nameof(shipId));
        movement.StartSailTrim(shipId, angleDegrees, durationSeconds);
    }

    public static void FeatherSail(MovementExecution movement, string shipId)
    {
        if (!movement.ContainsSpacecraft(shipId) || !movement.IsSailcraft(shipId))
            throw new ArgumentException("Choose a sailcraft for this sail order.", nameof(shipId));
        movement.FeatherSail(shipId);
    }

    public static bool DebugRefuel(MovementExecution movement, string shipId)
    {
        RequirePoweredShip(movement, shipId);
        return movement.RefillPropellant(shipId);
    }

    public static void FitExplorationTorch(MovementExecution movement, string shipId)
    {
        if (!movement.ContainsSpacecraft(shipId) || movement.IsSailcraft(shipId))
            throw new ArgumentException("Choose a rocket spacecraft for this refit.", nameof(shipId));
        movement.RefitCoastingSpacecraft(shipId, CreatePathfinderPropulsion());
    }

    public static void FitDesignedTorch(MovementExecution movement, string shipId, FusionTorchDesign design)
    {
        ArgumentNullException.ThrowIfNull(design);
        RequirePoweredShip(movement, shipId);
        var view = movement.View(shipId);
        if (view.BurnEndTicks is not null)
            throw new InvalidOperationException("Cut thrust before fitting a drive.");
        if (movement.CommittedPlan(shipId) is not null)
            throw new InvalidOperationException("Finish or cancel the course before fitting a drive.");
        var current = movement.PropulsionOf(shipId);
        if (current?.Tank.PropellantId != FusionTorchDesigner.ReactionMassId)
            throw new InvalidOperationException("This spacecraft needs a reaction-mass tank. Fit the stock exploration torch first.");
        if (view.Status != "Coasting")
            throw new InvalidOperationException("Spacecraft must be freely coasting to fit a drive.");
        var engine = FusionTorchDesigner.BuildEngine(design, out _);
        movement.RefitCoastingSpacecraft(shipId, current with { Engine = engine });
    }

    private static void RequirePoweredShip(MovementExecution movement, string shipId)
    {
        if (!movement.ContainsSpacecraft(shipId) || movement.PropulsionOf(shipId) is null)
            throw new ArgumentException("Choose a spacecraft with a propellant-driven engine.", nameof(shipId));
    }

    private static CelestialBody ResolveAnchor(SystemDefinition definition, CelestialBody primaryStar, string? anchorBodyId)
    {
        var bodies = definition.Catalogue.Bodies;
        if (!string.IsNullOrWhiteSpace(anchorBodyId))
        {
            if (!bodies.TryGetValue(anchorBodyId.Trim(), out var explicitAnchor))
                throw new ArgumentException($"Anchor body '{anchorBodyId}' does not exist in system '{definition.Id.Value}'.", nameof(anchorBodyId));
            return explicitAnchor;
        }
        if (bodies.TryGetValue(SolarSystem.Earth, out var earth))
            return earth;
        var planet = bodies.Values
            .Where(b => b.ParentId == primaryStar.Id && b.Kind == CelestialBodyKind.Planet)
            .OrderBy(b => b.Orbit?.SemiMajorAxisKm ?? double.MaxValue)
            .ThenBy(b => b.Id, StringComparer.Ordinal)
            .FirstOrDefault();
        return planet ?? primaryStar;
    }

    private static (string ShipId, string Name) AllocateIdentity(
        string normalizedClass,
        HashSet<string> existingIds,
        string? customName,
        string? explicitShipId)
    {
        var (baseId, baseName) = normalizedClass switch
        {
            "pathfinder" => (SystemLab.ShipId, "Pathfinder"),
            "sundiver" => (SystemLab.SailcraftId, "Sundiver"),
            "surveyor" => (SystemLab.SurveyorId, "Surveyor"),
            "freighter" => ("ship-freighter", "Orbital Freighter"),
            "shuttle" => ("ship-shuttle", "Orbital Shuttle"),
            _ => ("ship-vessel", "Vessel")
        };

        if (!string.IsNullOrWhiteSpace(explicitShipId))
        {
            var id = explicitShipId.Trim();
            if (existingIds.Contains(id))
                throw new InvalidOperationException($"Spacecraft '{id}' already exists in this system.");
            return (id, string.IsNullOrWhiteSpace(customName) ? baseName : customName.Trim());
        }

        if (!existingIds.Contains(baseId))
            return (baseId, string.IsNullOrWhiteSpace(customName) ? baseName : customName.Trim());

        var suffix = 2;
        while (existingIds.Contains($"{baseId}-{suffix}"))
            suffix++;
        var allocatedId = $"{baseId}-{suffix}";
        var allocatedName = string.IsNullOrWhiteSpace(customName) ? $"{baseName} {suffix}" : customName.Trim();
        return (allocatedId, allocatedName);
    }

    private static (CelestialState State, string PrimaryId) ComputeSpawnOrbit(
        CelestialPositionService catalogue,
        CelestialBody primaryStar,
        CelestialBody anchor,
        string vesselClass,
        long atTicks,
        int existingCount)
    {
        var theta = existingCount * 0.16;

        // Star anchor: place in a clean prograde circular orbit around the star.
        if (anchor.ParentId is null)
        {
            var firstPlanetSma = catalogue.Bodies.Values
                .Where(b => b.ParentId == anchor.Id && b.Orbit is not null)
                .Select(b => b.Orbit!.SemiMajorAxisKm)
                .DefaultIfEmpty(SolarSail.AstronomicalUnitKm)
                .Min();
            var minRadius = Math.Max(anchor.RadiusKm * 25.0, 5_000_000.0);
            var orbitRadius = Math.Clamp(firstPlanetSma * 0.6, minRadius, SolarSail.AstronomicalUnitKm);
            var mu = catalogue.GetEnvironment(anchor.Id).GravitationalParameterKm3PerSecond2;
            var speed = Math.Sqrt(mu / orbitRadius);
            var local = new CelestialState(
                new(orbitRadius * Math.Cos(theta), orbitRadius * Math.Sin(theta), 0),
                new(-speed * Math.Sin(theta), speed * Math.Cos(theta), 0));
            return (OrbitalNavigation.ToSystem(catalogue, anchor.Id, atTicks, local), anchor.Id);
        }

        // Planet or moon anchor: place just outside the anchor's SOI matching its orbital motion around its parent.
        // For Sundiver near a moon, anchor outside the parent planet's SOI in star-centric orbit so sunlight works cleanly.
        var refBody = vesselClass == "sundiver" && anchor.ParentId != primaryStar.Id
            && catalogue.Bodies.TryGetValue(anchor.ParentId, out var parentPlanet) && parentPlanet.ParentId is not null
            ? parentPlanet
            : anchor;
        var refParentId = refBody.ParentId ?? primaryStar.Id;
        var refState = catalogue.GetState(refBody.Id, atTicks);
        var localToParent = OrbitalNavigation.ToLocal(catalogue, refParentId, atTicks, refState);
        var radial = Vector3d.From(localToParent.PositionKm);
        var radialDir = radial.Length > 1e-6 ? radial / radial.Length : new Vector3d(1, 0, 0);
        var dir = existingCount == 0 ? radialDir : RotateXY(radialDir, theta * 0.25);
        dir /= dir.Length;

        var soi = catalogue.GetEnvironment(refBody.Id).SphereOfInfluenceRadiusKm;
        double offsetKm;
        if (vesselClass == "pathfinder" && refBody.Id == SolarSystem.Earth && existingCount == 0)
        {
            offsetKm = 1_000_000.0;
        }
        else if (vesselClass == "surveyor")
        {
            offsetKm = soi is > 0 ? Math.Max(soi.Value * 2.0, refBody.RadiusKm * 25.0) : Math.Max(1_000_000.0, refBody.RadiusKm * 25.0);
        }
        else if (vesselClass == "sundiver")
        {
            offsetKm = soi is > 0 ? Math.Max(soi.Value * 1.5, refBody.RadiusKm * 20.0) : Math.Max(1_000_000.0, refBody.RadiusKm * 20.0);
        }
        else
        {
            offsetKm = soi is > 0 ? Math.Max(soi.Value * 1.15, refBody.RadiusKm * 15.0) : Math.Max(500_000.0, refBody.RadiusKm * 15.0);
        }

        var minClearance = Math.Max(refBody.RadiusKm * 3.0 + 1_000.0, 5_000.0);
        if (radial.Length > minClearance * 3.0)
            offsetKm = Math.Clamp(offsetKm, minClearance, radial.Length * 0.35);
        else
            offsetKm = Math.Max(offsetKm, minClearance);

        var position = (Vector3d.From(refState.PositionKm) + dir * offsetKm).Position;
        return (new CelestialState(position, refState.VelocityKmPerSecond), refParentId);
    }

    private static Vector3d RotateXY(Vector3d v, double radians)
    {
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        return new(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos, v.Z);
    }

    private static SailStatus BuildSailStatusAt(
        CelestialPositionService catalogue,
        MovementExecution movement,
        string shipId,
        CelestialState state,
        long atTicks)
    {
        if (atTicks == movement.ElapsedTicks)
            return movement.SailView(shipId);
        var baseView = movement.SailView(shipId);
        var star = MovementExecution.FindPrimaryStar(catalogue);
        var solarDistanceAu = star is null
            ? baseView.SolarDistanceAu
            : Vector3d.From(OrbitalNavigation.ToLocal(catalogue, star.Id, atTicks, state).PositionKm).Length / SolarSail.AstronomicalUnitKm;
        return baseView with
        {
            SpeedKmPerSecond = Vector3d.From(state.VelocityKmPerSecond).Length,
            SolarDistanceAu = solarDistanceAu
        };
    }

    private static ShipStatus BuildPoweredShipStatus(
        CelestialPositionService catalogue,
        MovementExecution movement,
        MovementView view,
        CelestialState currentState,
        TrajectoryPlan? plan,
        long atTicks)
    {
        var distance = view.DestinationId is { } target
            ? currentState.PositionKm.DistanceTo(ArrivalPosition(catalogue, target, plan, atTicks))
            : 0;
        var electric = movement.PropulsionOf(view.SpacecraftId)?.ElectricDrive;
        return new(
            view.Status,
            Vector3d.From(currentState.VelocityKmPerSecond).Length,
            view.DestinationId,
            view.ArrivalTicks,
            distance,
            view.Propulsion,
            view.BurnEndTicks,
            plan?.Finite?.Arrival.Kind ?? (plan is not null ? "body-center" : null),
            electric is null ? null : new(electric.ElectricalPowerMw, electric.Efficiency, electric.ThrustN, electric.ExhaustVelocityMPerSecond));
    }

    private static Position3 ArrivalPosition(CelestialPositionService catalogue, string target, TrajectoryPlan? plan, long atTicks)
    {
        if (plan?.Finite is { } finite)
            return OrbitalNavigation.ToSystem(catalogue, finite.Arrival.PrimaryBodyId, plan.ArrivalTicks,
                finite.ArrivalCoast.InitialState).PositionKm;
        return catalogue.GetState(target, atTicks).PositionKm;
    }

    private static Func<CancellationToken, DestinationRoutes> CaptureSailDestination(
        SystemDefinition definition,
        MovementExecution movement,
        DestinationOrder order,
        Action<Action> commitWrapper)
    {
        var catalogue = definition.Catalogue;
        if (order.ArrivalKind != "flyby")
            return _ => new(null, null, null, null, ["This planner can chart a flyby. Select Fly past."]);
        if (order is { ManeuverBudget: not null } or { ReservePercent: not null } or { PreferredFlightSeconds: not null } or { LockFlightTime: true })
            throw new ArgumentException("Sail flyby planning uses the route priorities shown in the planner.");
        if (!catalogue.Bodies.TryGetValue(order.DestinationId, out var target))
            throw new ArgumentException("Choose a destination in this system.");
        if (target.Orbit is null || target.GravitationalParameterKm3PerSecond2 <= 0 || target.Id == movement.PrimaryOf(order.ShipId))
            return _ => new(null, null, null, null, ["Choose another body with a modeled gravity sphere for a flyby."]);

        var search = movement.CaptureSailCourseSearch(order.ShipId, order.DestinationId);
        return token => DestinationRoutes.Rank(
            search(token).Select(course => new NavigationCandidate(
                PresentSail(catalogue, course),
                course.DeployedSeconds,
                () => commitWrapper(() => movement.CommitSailCourse(order.ShipId, course)))),
            ["No safe sail flyby was found among the coasts and sail trims tested over the next five years."]);
    }

    private static TrajectoryDisplay PresentSail(CelestialPositionService catalogue, SailCourse course)
    {
        var start = course.State.DepartureTicks;
        var body = catalogue.Bodies[course.State.TargetId];
        return new(
            SailCourse.Ticks(start),
            SailCourse.Ticks(course.ArrivalTicks),
            (course.ArrivalTicks - start) / (double)TimeSpan.TicksPerSecond,
            0,
            new(0, null),
            course.DisplayPoints(),
            new(body.Id, body.Name, SailCourse.Ticks(course.ArrivalTicks), course.Flyby.ClosestApproachKm),
            "flyby")
        {
            SailSchedule = course.State.Maneuvers.Select(maneuver =>
                new CourseSailLeg(
                    SailCourse.Ticks(start + (long)maneuver.OffsetSeconds * TimeSpan.TicksPerSecond),
                    maneuver.DurationSeconds,
                    maneuver.AngleDegrees)).ToArray(),
            FlybyRelativeSpeedKmPerSecond = course.RelativeSpeedKmPerSecond,
            AssistBodies = course.AssistBodies.Select(id => catalogue.Bodies[id].Name).ToArray()
        };
    }

    private static Func<CancellationToken, DestinationRoutes> CaptureRocketDestination(
        SystemDefinition definition,
        MovementExecution movement,
        DestinationOrder order,
        Action<Action> commitWrapper)
    {
        var catalogue = definition.Catalogue;
        var planner = new TrajectoryPlanner(catalogue);
        var primaryStarId = definition.PrimaryBodyId
            ?? MovementExecution.FindPrimaryStar(catalogue)?.Id
            ?? SolarSystem.Sun;

        if (!catalogue.Bodies.TryGetValue(order.DestinationId, out var body))
            throw new ArgumentException("Choose a destination in this system.", nameof(order));
        if (movement.IsBurning(order.ShipId))
            throw new InvalidOperationException("Cut thrust before plotting a course.");

        var departure = movement.ElapsedTicks;
        var state = movement.StateAt(order.ShipId, departure);
        if (state.PositionKm.DistanceTo(catalogue.GetState(order.DestinationId, departure).PositionKm) < 1e-6)
            throw new InvalidOperationException("Already at that destination.");

        TrajectoryPlanner.ValidateManeuverBudget(order.ManeuverBudget);
        if (order.ArrivalKind is not ("approach" or "orbit"))
            throw new ArgumentException("Choose a velocity-matched approach or an orbit preset.");
        if (order.PreferredFlightSeconds is < 1 or > CourseSearch.MaximumSeconds || order.LockFlightTime && order.PreferredFlightSeconds is null)
            throw new ArgumentException("Choose a supported flight duration before locking travel time.");
        if (order.ReservePercent is { } reserve && (!double.IsFinite(reserve) || reserve < 0 || reserve > 99))
            throw new ArgumentException("Choose a reserve between 0% and 99% of departure propellant.");

        var maneuverBudget = order.ManeuverBudget;
        var propulsion = movement.PropulsionOf(order.ShipId);
        if (order.ReservePercent is { } minimum && propulsion is not null)
        {
            var performance = propulsion.CalculatePerformance();
            var finalMass = performance.DryMassKg + performance.AvailablePropellantKg * minimum / 100;
            var reserveBudget = propulsion.Drive.ExhaustVelocityMPerSecond / 1000 * Math.Log(performance.WetMassKg / finalMass);
            maneuverBudget = maneuverBudget is { } existing ? Math.Min(existing, reserveBudget) : reserveBudget;
        }

        var primary = movement.PrimaryOf(order.ShipId);
        var sphere = catalogue.GetEnvironment(order.DestinationId).SphereOfInfluenceRadiusKm;
        var arrivalPrimary = order.ArrivalKind == "orbit" ? order.DestinationId : body.ParentId ?? order.DestinationId;
        string? unsupported = null;
        if (order.ArrivalKind == "orbit")
        {
            if (body.GravitationalParameterKm3PerSecond2 <= 0)
                unsupported = "This destination has no modeled gravity for orbital insertion. Choose a velocity-matched approach.";
            else
            {
                try { ResolvePresetOrbit(catalogue, order.DestinationId, departure); }
                catch (ArgumentException error) { unsupported = error.Message; }
            }
        }

        var needsPatches = arrivalPrimary != primary || order.DestinationId == primary;
        var solarApproach = primary == primaryStarId && arrivalPrimary == primary && body.ParentId == primary;

        return cancellationToken =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (propulsion is null) return new(null, null, null, null, ["This spacecraft has no modeled engine or propellant inventory."]);
            if (propulsion.Tank.QuantityKg <= 0) return new(null, null, null, null, ["No propellant is available for departure or braking."]);
            if (unsupported is not null) return new(null, null, null, null, [unsupported]);

            using var searchDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            searchDeadline.CancelAfter(TimeSpan.FromSeconds(4));
            var searchToken = searchDeadline.Token;
            var failures = new HashSet<string>(StringComparer.Ordinal);
            var approachRadius = Math.Max(body.RadiusKm * 1.1, sphere is > 0 ? sphere.Value * 1.1 : 10);
            if (body.ParentId is null)
            {
                approachRadius = Math.Max(approachRadius, Math.Sqrt(body.GravitationalParameterKm3PerSecond2
                    / (propulsion.CalculatePerformance().InitialAccelerationMPerSecond2 / 1000 / 100)));
            }

            var distance = state.PositionKm.DistanceTo(catalogue.GetState(order.DestinationId, departure).PositionKm);
            var estimate = Math.Clamp((int)Math.Min(CourseSearch.MaximumSeconds, distance / 100), 1, CourseSearch.MaximumSeconds);
            if (maneuverBudget is { } selectedBudget)
            {
                estimate = Math.Clamp((int)Math.Min(CourseSearch.MaximumSeconds,
                    Math.Max(estimate, distance / Math.Max(0.001, selectedBudget / 3))), 1, CourseSearch.MaximumSeconds);
            }
            if (primary == arrivalPrimary)
            {
                var originRadius = Vector3d.From(OrbitalNavigation.ToLocal(catalogue, primary, departure, state).PositionKm).Length;
                var destinationRadius = Vector3d.From(OrbitalNavigation.ToLocal(catalogue, primary, departure,
                    catalogue.GetState(order.DestinationId, departure)).PositionKm).Length;
                var axis = (originRadius + destinationRadius) / 2;
                var orbitalSeconds = Math.PI * Math.Sqrt(axis * axis * axis / catalogue.Bodies[primary].GravitationalParameterKm3PerSecond2);
                estimate = Math.Clamp((int)Math.Min(CourseSearch.MaximumSeconds, Math.Max(estimate, orbitalSeconds)), 1, CourseSearch.MaximumSeconds);
            }

            var probes = new[]
            {
                estimate,
                Math.Min(CourseSearch.MaximumSeconds, estimate * 2),
                Math.Min(CourseSearch.MaximumSeconds, (int)Math.Min(CourseSearch.MaximumSeconds, estimate * 4L))
            };
            var windowProbes = !needsPatches && !order.LockFlightTime && primary == primaryStarId
                ? Enumerable.Range(4, 61)
                    .Select(step => (int)Math.Clamp(estimate * (long)step / 16, 1, CourseSearch.MaximumSeconds))
                    .Distinct().ToArray()
                : null;

            TrajectoryPlan? Evaluate(int seconds, bool patchedMode, bool shortWayOnly = false)
            {
                var arrival = checked(departure + (long)seconds * TimeSpan.TicksPerSecond);
                var target = order.ArrivalKind == "orbit"
                    ? ResolvePresetOrbit(catalogue, order.DestinationId, arrival).State
                    : ApproachState(catalogue, order.DestinationId, arrivalPrimary, approachRadius, arrival, state.PositionKm);
                TrajectoryPlan? best = null;
                foreach (var longWay in shortWayOnly ? new[] { false } : new[] { false, true })
                {
                    string reason;
                    TrajectoryPlan? plan;
                    try
                    {
                        plan = patchedMode
                            ? planner.RefinePatchedCourse(state, departure, arrival, primary, arrivalPrimary, order.DestinationId,
                                order.ArrivalKind, target, propulsion, maneuverBudget, longWay, searchToken, out reason)
                            : planner.RefineFiniteCourse(state, departure, arrival, primary, order.DestinationId,
                                order.ArrivalKind, target, propulsion, maneuverBudget, longWay, searchToken, out reason);
                    }
                    catch (OperationCanceledException) when (best is not null && !cancellationToken.IsCancellationRequested && searchDeadline.IsCancellationRequested)
                    {
                        break;
                    }
                    if (plan is null) failures.Add(reason);
                    else if (best is null || plan.RequiredDeltaVKmPerSecond < best.RequiredDeltaVKmPerSecond) best = plan;
                }
                return best;
            }

            var choices = CourseSearch.Find(seconds => Evaluate(seconds, needsPatches), cancellationToken,
                order.PreferredFlightSeconds, order.LockFlightTime, () => searchDeadline.IsCancellationRequested,
                needsPatches ? probes : null, windowProbes);

            if (choices is null && !order.LockFlightTime && solarApproach && !searchDeadline.IsCancellationRequested)
            {
                choices = FindLaterStarCourse(catalogue, planner, primaryStarId, state, departure, order.DestinationId,
                    approachRadius, propulsion, maneuverBudget, estimate, order.PreferredFlightSeconds, cancellationToken, searchToken);
            }

            if (!needsPatches && !searchDeadline.IsCancellationRequested)
            {
                if (choices is null)
                {
                    choices = CourseSearch.Find(seconds => Evaluate(seconds, true), cancellationToken,
                        order.PreferredFlightSeconds, order.LockFlightTime, () => searchDeadline.IsCancellationRequested, probes);
                }
                else if (order.CompareRoutes && solarApproach && !order.LockFlightTime)
                {
                    var available = propulsion.CalculatePerformance().TheoreticalDeltaVMPerSecond / 1000;
                    var straightLineSeconds = 2 * distance / Math.Min(available, maneuverBudget ?? available);
                    double[] earlyProbes =
                    [
                        order.PreferredFlightSeconds ?? double.PositiveInfinity,
                        straightLineSeconds * 1.5, straightLineSeconds * 2, straightLineSeconds * 1.25, straightLineSeconds * 3
                    ];
                    var candidates = new List<TrajectoryPlan?> { choices.Fastest, choices.LowestManeuverCost, choices.Direct, choices.Tuned };
                    foreach (var duration in earlyProbes.Where(duration => duration <= CourseSearch.MaximumSeconds
                        && (duration < choices.Fastest.TravelSeconds || duration == order.PreferredFlightSeconds))
                        .Select(duration => Math.Max(1, (int)Math.Round(duration))).Distinct())
                    {
                        if (searchDeadline.IsCancellationRequested) break;
                        try { candidates.Add(Evaluate(duration, true, shortWayOnly: true)); }
                        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { break; }
                    }
                    choices = CourseSearch.Rank(candidates.OfType<TrajectoryPlan>(), order.PreferredFlightSeconds);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (searchDeadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested && choices is null)
                failures.Add("No verified route found within the search time limit. Try a longer flight time or unlock a constraint.");
            if (choices is null && order.LockFlightTime)
                failures.Add("No verified course meets the locked travel time. Unlock travel time or reduce the reserve to adjust the route.");
            if (choices is null) return new(null, null, null, null, [.. failures]);

            var adapted = new Dictionary<TrajectoryPlan, NavigationCandidate>();
            NavigationCandidate Adapt(TrajectoryPlan plan)
            {
                if (adapted.TryGetValue(plan, out var candidate)) return candidate;
                var display = SystemLab.Present(plan);
                candidate = new(display, display.Fuel.PropellantMassKg ?? plan.RequiredDeltaVKmPerSecond,
                    () => commitWrapper(() => movement.Commit(order.ShipId, plan)));
                adapted.Add(plan, candidate);
                return candidate;
            }

            var tuned = choices.Tuned is { } selected ? Adapt(selected) : null;
            var alternatives = new[] { Adapt(choices.Fastest), Adapt(choices.LowestManeuverCost), Adapt(choices.Direct ?? choices.Fastest) };
            return DestinationRoutes.Rank(alternatives, [], tuned);
        };
    }

    private sealed record StarWindow(long BurnStart, long Arrival, CelestialState BurnOrigin, CelestialState Target,
        bool LongWay, double SeedDeltaV);

    private static CourseChoices? FindLaterStarCourse(
        CelestialPositionService catalogue,
        TrajectoryPlanner planner,
        string primary,
        CelestialState initial,
        long departure,
        string destinationId,
        double approachRadius,
        SpacecraftPropulsion propulsion,
        double? maneuverBudget,
        int estimateSeconds,
        int? preferredSeconds,
        CancellationToken requestToken,
        CancellationToken searchToken)
    {
        const long waitStep = 15 * TimeSpan.TicksPerDay;
        const long maximumWait = 3 * 365 * TimeSpan.TicksPerDay;
        var primaryBody = catalogue.Bodies[primary];
        var mu = primaryBody.GravitationalParameterKm3PerSecond2;
        var available = propulsion.CalculatePerformance().TheoreticalDeltaVMPerSecond / 1000;
        var budget = Math.Min(available, maneuverBudget ?? available);
        var candidates = new List<StarWindow>();
        var verified = new List<TrajectoryPlan>();
        try
        {
            var coasts = new MovementExecution(catalogue).TraceCourseCoast(initial, primary,
                departure, checked(departure + maximumWait), searchToken, validateSurface: false);
            for (var wait = waitStep; wait <= maximumWait; wait += waitStep)
            {
                searchToken.ThrowIfCancellationRequested();
                var ignition = checked(departure + wait);
                var coast = coasts.Last(segment => segment.StartTicks <= ignition);
                if (coast.PrimaryBodyId != primary) continue;
                var origin = coast.StateAt(ignition);
                var local = OrbitalNavigation.ToLocal(catalogue, primary, ignition, origin);
                foreach (var step in Enumerable.Range(8, 25))
                {
                    var seconds = estimateSeconds * (long)step / 16;
                    if (seconds < 1 || seconds + wait / TimeSpan.TicksPerSecond > CourseSearch.MaximumSeconds) continue;
                    var arrival = checked(ignition + seconds * TimeSpan.TicksPerSecond);
                    var target = ApproachState(catalogue, destinationId, primary, approachRadius, arrival, origin.PositionKm);
                    var end = OrbitalNavigation.ToLocal(catalogue, primary, arrival, target);
                    foreach (var longWay in new[] { false, true })
                    {
                        if (EstimateCost(local, end, ignition, arrival, longWay) is { } cost && cost < budget)
                            candidates.Add(new(ignition, arrival, origin, target, longWay, cost));
                    }
                }
            }

            var selected = candidates.OrderBy(window => window.Arrival).Take(16)
                .Concat(candidates.OrderBy(window => window.SeedDeltaV).Take(16));
            if (preferredSeconds is { } preferred)
            {
                var preferredArrival = checked(departure + preferred * (long)TimeSpan.TicksPerSecond);
                selected = selected.Concat(candidates.OrderBy(window => Math.Abs(window.Arrival - preferredArrival)).Take(8));
            }
            foreach (var window in selected.Distinct())
            {
                searchToken.ThrowIfCancellationRequested();
                try
                {
                    var plan = planner.RefineFiniteCourse(window.BurnOrigin, window.BurnStart, window.Arrival, primary,
                        destinationId, "approach", window.Target, propulsion, maneuverBudget, window.LongWay, searchToken, out _);
                    if (plan?.Finite is not { } course) continue;
                    var scheduled = FiniteCourse.Build(catalogue, course.State with
                    {
                        DepartureTicks = departure,
                        InitialState = KinematicState.From(initial),
                        CoastBeforeBurnTicks = window.BurnStart - departure
                    }, searchToken);
                    verified.Add(scheduled.ToPlan());
                }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or ArithmeticException)
                {
                }
            }
        }
        catch (OperationCanceledException) when (!requestToken.IsCancellationRequested) { }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or ArithmeticException) { }
        requestToken.ThrowIfCancellationRequested();
        return CourseSearch.Rank(verified, preferredSeconds);

        double? EstimateCost(CelestialState local, CelestialState end, long ignition, long arrival, bool longWay)
        {
            try
            {
                var seconds = (arrival - ignition) / (double)TimeSpan.TicksPerSecond;
                var velocity = LambertSolver.DepartureVelocity(local.PositionKm, end.PositionKm, seconds, mu, longWay);
                var transfer = new TwoBodyTrajectory(new(local.PositionKm, velocity), ignition, mu);
                if (transfer.PeriapsisKm <= primaryBody.RadiusKm) return null;
                return (Vector3d.From(velocity) - Vector3d.From(local.VelocityKmPerSecond)).Length
                    + (Vector3d.From(transfer.StateAt(arrival).VelocityKmPerSecond) - Vector3d.From(end.VelocityKmPerSecond)).Length;
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or ArithmeticException)
            {
                return null;
            }
        }
    }

    private static OrbitalTargetState ResolvePresetOrbit(CelestialPositionService catalogue, string bodyId, long atTicks)
    {
        if (!catalogue.Bodies.TryGetValue(bodyId, out var body) || body.GravitationalParameterKm3PerSecond2 <= 0)
            throw new ArgumentException("Choose a destination with modeled gravity for orbital insertion.", nameof(bodyId));
        var altitude = bodyId switch
        {
            SolarSystem.Earth => 400,
            "moon-moon" => 100,
            _ => Math.Max(100, body.RadiusKm * 0.1)
        };
        var radius = body.RadiusKm + altitude;
        if (catalogue.GetEnvironment(bodyId).SphereOfInfluenceRadiusKm is { } sphere)
        {
            var surface = Math.Max(1, body.RadiusKm);
            if (sphere <= surface)
                throw new ArgumentException("No above-surface orbit fits inside this destination's modeled gravity sphere. Choose a velocity-matched approach.");
            radius = Math.Min(radius, (surface + sphere) / 2);
        }
        var speed = Math.Sqrt(body.GravitationalParameterKm3PerSecond2 / radius);
        return OrbitalNavigation.ResolveOrbit(catalogue, bodyId, 0, new(new(radius, 0, 0), new(0, speed, 0)), atTicks);
    }

    private static CelestialState ApproachState(CelestialPositionService catalogue, string targetId, string primaryId,
        double offsetKm, long ticks, Position3 referencePosition)
    {
        var target = catalogue.GetState(targetId, ticks);
        var local = OrbitalNavigation.ToLocal(catalogue, primaryId, ticks, target);
        var position = Vector3d.From(local.PositionKm);
        var velocity = Vector3d.From(local.VelocityKmPerSecond);
        if (position.Length == 0)
        {
            var reference = Vector3d.From(referencePosition) - Vector3d.From(target.PositionKm);
            var side = Vector3d.Cross(reference, new(0, 0, 1));
            if (side.Length < 1e-9) side = Vector3d.Cross(reference, new(0, 1, 0));
            var parkingRadial = side / side.Length;
            var tangent = Vector3d.Cross(Vector3d.Cross(reference, parkingRadial), parkingRadial);
            var speed = Math.Sqrt(catalogue.Bodies[targetId].GravitationalParameterKm3PerSecond2 / offsetKm);
            return TrajectoryPlanner.Add(target, new((parkingRadial * offsetKm).Position, (tangent / tangent.Length * speed).Velocity));
        }
        var radial = position / position.Length;
        var offsetVelocity = (velocity - radial * Vector3d.Dot(radial, velocity)) * (offsetKm / position.Length);
        return TrajectoryPlanner.Add(target, new((radial * offsetKm).Position, offsetVelocity.Velocity));
    }

    public static string FormatEventMessage(string shipName, string kind) => kind switch
    {
        "burn-complete" => $"{shipName} completed its timed burn and resumed an unforced coast.",
        "burn-exhausted" => $"{shipName} exhausted its propellant and resumed an unforced coast.",
        "arrival" => $"Body-center arrival. {shipName} applied the planned velocity-matching impulse.",
        "course-departure-cutoff" => $"{shipName} completed the departure burn and began the transfer coast.",
        "course-braking-start" => $"{shipName} began the planned braking burn.",
        "course-orbit-inserted" => $"{shipName} completed braking and entered the requested orbit.",
        "course-approach-complete" => $"{shipName} completed braking at the velocity-matched approach point and resumed a gravitational coast.",
        "sail-complete" => $"{shipName} completed the sail trim, feathered its sail, and resumed a ballistic coast.",
        "sail-flyby" => $"{shipName} completed its flyby and is continuing on momentum.",
        "sail-course-leg" => $"{shipName} began the next leg of its flyby course.",
        "primary-change" => $"{shipName} changed gravity primary while coasting.",
        PlanetaryOperationsEngine.EventArrival => $"{shipName} arrived at its destination.",
        PlanetaryOperationsEngine.EventWaypoint => $"{shipName} reached a plotted waypoint.",
        PlanetaryOperationsEngine.EventObstruction => $"{shipName} stopped clear of an environmental barrier.",
        PlanetaryOperationsEngine.EventEnvironmentalLimit => $"{shipName} encountered an environmental operating limit.",
        PlanetaryOperationsEngine.EventVerticalComplete => $"{shipName} reached its ordered depth or altitude.",
        _ => $"{shipName}: {kind}"
    };

    public static string? ArrivalLabelOf(string kind) => kind switch
    {
        "course-approach-complete" => "Velocity-matched approach complete",
        "course-orbit-inserted" => "Orbital insertion complete",
        "arrival" => "Legacy body-center arrival",
        "sail-flyby" => "Flyby complete",
        _ => null
    };
}
