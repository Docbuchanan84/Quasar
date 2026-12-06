using System.Collections.Immutable;

namespace Quasar.Simulation;

/// <summary>Event emitted when a terrestrial entity hits a causal movement boundary during clock advance.</summary>
public readonly record struct TerrestrialEventSpec(
    string SystemId,
    string BodyId,
    string EntityId,
    long AtTicks,
    string Kind,
    string Message,
    bool ShouldInterrupt);

/// <summary>Live sampled kinematic and operational state of a planetary entity at an authoritative tick.</summary>
public sealed record SampledPlanetaryEntityState(
    GeodeticPosition Location,
    double HeadingRadians,
    double CurrentSpeedMps,
    double OrderedSpeedMps,
    double DepthMetres,
    double? AltitudeKm,
    double? AglMetres,
    PlanetaryOperationalState OperationalState,
    string? StatusReason,
    PlanetarySpatialRegion SpatialRegion,
    PlanetaryMobilityEvaluation? MobilitySnapshot = null);

/// <summary>
/// Analytical / piecewise planetary kinematics and command engine.
/// Evaluates entity positions, speed ramps, yaw turns, vertical transitions, and fixed-wing loiters
/// continuously at any authoritative tick without per-second fixed-step updates.
/// </summary>
public static class PlanetaryOperationsEngine
{
    public const string EventArrival = "terrestrial-arrival";
    public const string EventWaypoint = "terrestrial-waypoint";
    public const string EventObstruction = "terrestrial-obstruction";
    public const string EventEnvironmentalLimit = "terrestrial-env-limit";
    public const string EventVerticalComplete = "terrestrial-vertical-complete";

    /// <summary>Returns whether an entity requires causal tracking during campaign clock advances.</summary>
    public static bool IsActiveMoving(ScopedPlanetaryEntityRecord entity) =>
        entity.ActiveRoute is not null
        || entity.DirectOrder is not null
        || entity.VerticalTransition is not null;

    /// <summary>Returns the earliest exact tick where this entity reaches a causal event boundary, or null if idle/loitering.</summary>
    public static long? NextEventTick(ScopedPlanetaryEntityRecord entity)
    {
        long? earliest = null;
        if (entity.ActiveRoute is { } route)
            earliest = MinTick(earliest, route.SegmentEndTicks);
        if (entity.DirectOrder is { } direct)
            earliest = MinTick(earliest, direct.ObstacleTicks ?? direct.ValidThroughTicks);
        if (entity.VerticalTransition is { } vertical)
            earliest = MinTick(earliest, vertical.EndTicks);
        return earliest;

        static long? MinTick(long? current, long candidate) =>
            current is { } existing ? Math.Min(existing, candidate) : candidate;
    }

    /// <summary>Analytically samples a planetary entity's exact geodetic position, speed, heading, vertical state, and 3D spatial region at <paramref name="atTicks"/>.</summary>
    public static SampledPlanetaryEntityState SampleEntity(
        ScopedPlanetaryEntityRecord entity,
        PlanetaryGeography.PlanetaryWorld world,
        long atTicks,
        bool includeMobilitySnapshot = false)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(world);

        var profile = entity.EffectiveMobility;
        var shape = world.Shape ?? new(Math.Max(1.0, world.Body.RadiusKm), Math.Max(1.0, world.Body.RadiusKm), ReferenceSurfaceKind.SolidSurface);
        var radiusKm = PlanetaryGeodesics.MeanRadiusKm(shape, world.Body.RadiusKm);
        var clampedTicks = Math.Max(entity.EffectiveUpdatedTicks, atTicks);

        // 1. Resolve live vertical value (depth for submarines, datum altitude for aircraft).
        var depthM = entity.DepthMetres;
        double? altitudeKm = profile.Domain == PlanetaryPlacementDomain.Atmospheric ? entity.Location.HeightKm : null;
        if (entity.VerticalTransition is { } vt)
        {
            var span = Math.Max(1L, vt.EndTicks - vt.StartTicks);
            var frac = Math.Clamp((double)(clampedTicks - vt.StartTicks) / span, 0.0, 1.0);
            var val = vt.StartValue + (vt.TargetValue - vt.StartValue) * frac;
            if (vt.IsDepthMetres) depthM = val;
            else altitudeKm = val;
        }

        // 2. Resolve horizontal kinematics analytically.
        var loc = entity.Location;
        var heading = entity.HeadingRadians;
        var speedMps = entity.CurrentSpeedMps;
        var orderedSpeed = entity.OrderedSpeedMps;
        var state = entity.OperationalState;
        var statusReason = entity.StatusReason;

        if (entity.ActiveRoute is { } route && route.NextWaypointIndex < route.Waypoints.Length)
        {
            var targetWp = route.Waypoints[route.NextWaypointIndex];
            var targetGeo = PlanetaryCoordinates.Normalize(new(
                double.DegreesToRadians(targetWp.LatitudeDegrees),
                double.DegreesToRadians(targetWp.LongitudeDegrees),
                altitudeKm ?? loc.HeightKm));
            var segSpanTicks = Math.Max(1L, route.SegmentEndTicks - route.SegmentStartTicks);
            var elapsedSec = Math.Max(0.0, (double)(Math.Min(clampedTicks, route.SegmentEndTicks) - route.SegmentStartTicks) / TimeSpan.TicksPerSecond);
            var totalSec = (double)segSpanTicks / TimeSpan.TicksPerSecond;

            var isFinalLeg = route.NextWaypointIndex == route.Waypoints.Length - 1 && !ShouldKeepMovingAtEnd(profile);
            var (frac, liveSpeed) = EvaluateTrapezoidalLeg(
                elapsedSec, totalSec, route.SegmentDistanceKm * 1000.0,
                route.SegmentStartSpeedMps, route.SegmentEffectiveSpeedMps,
                isFinalLeg ? 0.0 : route.SegmentEffectiveSpeedMps,
                profile.AccelerationMps2, profile.DecelerationMps2);

            loc = PlanetaryGeodesics.Interpolate(route.SegmentStartLocation, targetGeo, frac, altitudeKm ?? loc.HeightKm);
            heading = InterpolateHeading(entity.HeadingRadians, route.SegmentHeadingRadians, elapsedSec, profile.TurnRateDegPerSec);
            speedMps = liveSpeed;
            state = PlanetaryOperationalState.FollowingRoute;
        }
        else if (entity.DirectOrder is { } direct)
        {
            var limitTick = direct.ObstacleTicks ?? direct.ValidThroughTicks;
            var elapsedSec = Math.Max(0.0, (double)(Math.Min(clampedTicks, limitTick) - direct.AnchorTicks) / TimeSpan.TicksPerSecond);
            var (distM, liveSpeed) = EvaluateAccelerationTravel(
                elapsedSec, direct.StartSpeedMps, direct.EffectiveSpeedMps,
                profile.AccelerationMps2, profile.DecelerationMps2);
            loc = PlanetaryGeodesics.DestinationPoint(direct.AnchorLocation, direct.OrderedHeadingRadians, distM / 1000.0, radiusKm);
            heading = InterpolateHeading(entity.HeadingRadians, direct.OrderedHeadingRadians, elapsedSec, profile.TurnRateDegPerSec);
            speedMps = liveSpeed;
            state = PlanetaryOperationalState.MovingDirect;
        }
        else if (state == PlanetaryOperationalState.Loitering && profile.Domain == PlanetaryPlacementDomain.Atmospheric && !profile.CanHover)
        {
            // Fixed-wing continuous racetrack/circular loiter orbit around anchor so aircraft never stop mid-air.
            var loiterSpeed = Math.Max(profile.MinAirspeedMps, speedMps > 1 ? speedMps : profile.CruiseSpeedMps);
            var turnRateRad = double.DegreesToRadians(Math.Max(2.0, profile.TurnRateDegPerSec * 0.5));
            var orbitRadiusKm = Math.Clamp((loiterSpeed / turnRateRad) / 1000.0, 0.4, 8.0);
            var elapsedSec = Math.Max(0.0, (double)(clampedTicks - entity.EffectiveUpdatedTicks) / TimeSpan.TicksPerSecond);
            var angle = (entity.HeadingRadians + turnRateRad * elapsedSec) % Math.Tau;
            var radialBearing = PlanetaryGeodesics.NormalizeHeading(angle - Math.PI * 0.5);
            loc = PlanetaryGeodesics.DestinationPoint(entity.Location, radialBearing, orbitRadiusKm, radiusKm);
            heading = PlanetaryGeodesics.NormalizeHeading(angle);
            speedMps = loiterSpeed;
        }

        // 3. Snap height cleanly to local terrain/liquid/depth/altitude surface.
        double? aglM = null;
        if (profile.Domain == PlanetaryPlacementDomain.LandSurface)
        {
            var groundKm = world.SampleSurface(loc with { HeightKm = 0 }).EllipsoidHeightKm ?? loc.HeightKm;
            loc = loc with { HeightKm = groundKm };
            aglM = 0;
        }
        else if (profile.Domain == PlanetaryPlacementDomain.OceanSurface)
        {
            var surface = world.SampleSurface(loc with { HeightKm = 0 });
            var water = world.SampleWater(loc with { HeightKm = 0 }, surface);
            loc = loc with { HeightKm = water.LiquidSurfaceHeightKm ?? 0.0 };
            aglM = 0;
        }
        else if (profile.Domain == PlanetaryPlacementDomain.SubmergedLiquid)
        {
            var surface = world.SampleSurface(loc with { HeightKm = 0 });
            var water = world.SampleWater(loc with { HeightKm = 0 }, surface);
            var seaKm = water.LiquidSurfaceHeightKm ?? 0.0;
            loc = loc with { HeightKm = seaKm - depthM / 1000.0 };
            aglM = water.LiquidDepthKm is { } ld ? Math.Max(0, ld * 1000.0 - depthM) : null;
        }
        else if (profile.Domain == PlanetaryPlacementDomain.Atmospheric)
        {
            var altKm = altitudeKm ?? loc.HeightKm;
            loc = loc with { HeightKm = altKm };
            if (world.Shape?.Kind == ReferenceSurfaceKind.SolidSurface)
            {
                var surface = world.SampleSurface(loc with { HeightKm = 0 });
                var water = world.SampleWater(loc with { HeightKm = 0 }, surface);
                var topKm = surface.EllipsoidHeightKm is { } g
                    ? (water.LiquidSurfaceHeightKm is { } l ? Math.Max(g, l) : g)
                    : 0.0;
                aglM = (altKm - topKm) * 1000.0;
            }
        }

        var region = PlanetarySpatialIndex.RegionForEntity(shape, entity.Kind, loc, heading, entity.Dimensions, depthM);
        PlanetaryMobilityEvaluation? mobEval = includeMobilitySnapshot
            ? PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, entity.Dimensions, loc, depthM, altitudeKm)
            : null;

        return new(loc, heading, speedMps, orderedSpeed, depthM, altitudeKm, aglM, state, statusReason, region, mobEval);
    }

    /// <summary>Advances one entity cleanly up to <paramref name="targetTicks"/>, firing exact causal events along the way.</summary>
    public static ScopedPlanetaryEntityRecord AdvanceEntityToTick(
        ScopedPlanetaryEntityRecord entity,
        PlanetaryGeography.PlanetaryWorld world,
        long targetTicks,
        List<TerrestrialEventSpec> events)
    {
        if (!IsActiveMoving(entity) || targetTicks <= entity.EffectiveUpdatedTicks)
            return entity;

        var current = entity;
        var prefs = current.EffectiveNotifications;
        var guard = 0;

        while (guard++ < 256)
        {
            var nextTick = NextEventTick(current);
            if (nextTick is null || nextTick.Value > targetTicks)
                break;

            var eventTick = Math.Max(current.EffectiveUpdatedTicks, nextTick.Value);
            var sampled = SampleEntity(current, world, eventTick);

            // A. Vertical transition completion
            if (current.VerticalTransition is { } vt && vt.EndTicks <= eventTick)
            {
                var isPureLoiter = current.OperationalState == PlanetaryOperationalState.Loitering
                    && current.ActiveRoute is null && current.DirectOrder is null;
                var nextLoc = isPureLoiter
                    ? current.Location with { HeightKm = vt.IsDepthMetres ? sampled.Location.HeightKm : vt.TargetValue }
                    : sampled.Location;
                current = current with
                {
                    Location = nextLoc,
                    HeadingRadians = isPureLoiter ? current.HeadingRadians : sampled.HeadingRadians,
                    CurrentSpeedMps = sampled.CurrentSpeedMps,
                    DepthMetres = vt.IsDepthMetres ? vt.TargetValue : sampled.DepthMetres,
                    VerticalTransition = null,
                    LastUpdatedTicks = isPureLoiter ? current.EffectiveUpdatedTicks : eventTick,
                };
                if (prefs.RecordEvents)
                {
                    var label = vt.IsDepthMetres
                        ? $"{current.Label} reached ordered depth {vt.TargetValue:0} m."
                        : $"{current.Label} reached ordered altitude {vt.TargetValue:0.2} km.";
                    events.Add(new(current.SystemId, current.BodyId, current.Id, eventTick, EventVerticalComplete, label, prefs.InterruptOnVerticalComplete));
                }
                continue;
            }

            // B. Route waypoint / final arrival
            if (current.ActiveRoute is { } route && route.SegmentEndTicks <= eventTick)
            {
                var reachedWp = route.Waypoints[route.NextWaypointIndex];
                var nextIndex = route.NextWaypointIndex + 1;
                var profile = current.EffectiveMobility;

                // Apply waypoint vertical directive if specified on the reached waypoint.
                var nextVt = current.VerticalTransition;
                var targetDepth = current.TargetDepthMetres;
                var targetAlt = current.TargetAltitudeKm;
                if (reachedWp.DepthMetres is { } wpDepth && profile.Domain == PlanetaryPlacementDomain.SubmergedLiquid)
                {
                    targetDepth = wpDepth;
                    nextVt = BuildVerticalTransition(eventTick, sampled.DepthMetres, wpDepth, profile.VerticalRateMps, isDepth: true);
                }
                else if (reachedWp.AltitudeKm is { } wpAlt && profile.Domain == PlanetaryPlacementDomain.Atmospheric)
                {
                    targetAlt = wpAlt;
                    nextVt = BuildVerticalTransition(eventTick, sampled.Location.HeightKm, wpAlt, profile.VerticalRateMps, isDepth: false);
                }

                if (nextIndex >= route.Waypoints.Length)
                {
                    // Route complete: domain-specific completion semantics.
                    var (endState, endSpeed, endReason) = ResolveCompletionState(world, profile, current.Dimensions, sampled.Location, sampled.DepthMetres, sampled.AltitudeKm);
                    current = current with
                    {
                        Location = sampled.Location,
                        HeadingRadians = sampled.HeadingRadians,
                        CurrentSpeedMps = endSpeed,
                        OrderedSpeedMps = endSpeed,
                        DepthMetres = sampled.DepthMetres,
                        TargetDepthMetres = targetDepth,
                        TargetAltitudeKm = targetAlt,
                        OperationalState = endState,
                        StatusReason = endReason,
                        ActiveRoute = null,
                        VerticalTransition = nextVt,
                        LastUpdatedTicks = eventTick,
                    };
                    if (prefs.RecordEvents)
                    {
                        events.Add(new(current.SystemId, current.BodyId, current.Id, eventTick, EventArrival,
                            $"{current.Label} completed route and is now {endState.ToString().ToLowerInvariant()}.", prefs.InterruptOnArrival));
                    }
                    break;
                }

                // Transition to next waypoint leg, re-validating live constraints.
                var nextWp = route.Waypoints[nextIndex];
                var nextLeg = BuildNextRouteSegment(world, profile, current.Dimensions, sampled.Location, route.Waypoints, nextIndex,
                    eventTick, sampled.CurrentSpeedMps, nextWp.SpeedMps ?? current.OrderedSpeedMps,
                    targetDepth ?? sampled.DepthMetres, targetAlt ?? sampled.AltitudeKm);

                if (nextLeg is null)
                {
                    var (blockedState, blockedSpeed, _) = ResolveObstructionState(world, profile, current.Dimensions, sampled.Location, sampled.DepthMetres, sampled.AltitudeKm);
                    current = current with
                    {
                        Location = sampled.Location,
                        HeadingRadians = sampled.HeadingRadians,
                        CurrentSpeedMps = blockedSpeed,
                        OrderedSpeedMps = blockedSpeed,
                        DepthMetres = sampled.DepthMetres,
                        OperationalState = blockedState,
                        StatusReason = $"Next leg toward waypoint {nextIndex + 1} is blocked by environmental constraints.",
                        ActiveRoute = null,
                        VerticalTransition = nextVt,
                        LastUpdatedTicks = eventTick,
                    };
                    if (prefs.RecordEvents)
                    {
                        events.Add(new(current.SystemId, current.BodyId, current.Id, eventTick, EventObstruction,
                            $"{current.Label} halted at waypoint {route.NextWaypointIndex + 1}: next leg blocked.", prefs.InterruptOnObstruction));
                    }
                    break;
                }

                current = current with
                {
                    Location = sampled.Location,
                    HeadingRadians = sampled.HeadingRadians,
                    CurrentSpeedMps = sampled.CurrentSpeedMps,
                    OrderedSpeedMps = nextWp.SpeedMps ?? current.OrderedSpeedMps,
                    OrderedHeadingRadians = nextLeg.SegmentHeadingRadians,
                    DepthMetres = sampled.DepthMetres,
                    TargetDepthMetres = targetDepth,
                    TargetAltitudeKm = targetAlt,
                    OperationalState = PlanetaryOperationalState.FollowingRoute,
                    StatusReason = $"Proceeding to waypoint {nextIndex + 1}/{route.Waypoints.Length}.",
                    ActiveRoute = nextLeg,
                    VerticalTransition = nextVt,
                    LastUpdatedTicks = eventTick,
                };

                if (prefs.RecordEvents && reachedWp.IsUserWaypoint)
                {
                    events.Add(new(current.SystemId, current.BodyId, current.Id, eventTick, EventWaypoint,
                        $"{current.Label} passed waypoint {route.NextWaypointIndex + 1}.", prefs.InterruptOnWaypoint));
                }
                continue;
            }

            // C. Direct heading obstacle or lookahead horizon refresh
            if (current.DirectOrder is { } direct)
            {
                var limitTick = direct.ObstacleTicks ?? direct.ValidThroughTicks;
                if (limitTick <= eventTick)
                {
                    var profile = current.EffectiveMobility;
                    if (direct.ObstacleTicks is not null)
                    {
                        var (stopState, stopSpeed, _) = ResolveObstructionState(world, profile, current.Dimensions, sampled.Location, sampled.DepthMetres, sampled.AltitudeKm);
                        var reason = direct.ObstacleReason ?? "Stopped before impassable obstacle.";
                        current = current with
                        {
                            Location = sampled.Location,
                            HeadingRadians = sampled.HeadingRadians,
                            CurrentSpeedMps = stopSpeed,
                            OrderedSpeedMps = stopSpeed,
                            DepthMetres = sampled.DepthMetres,
                            OperationalState = stopState,
                            StatusReason = reason,
                            DirectOrder = null,
                            LastUpdatedTicks = eventTick,
                        };
                        if (prefs.RecordEvents)
                        {
                            events.Add(new(current.SystemId, current.BodyId, current.Id, eventTick, EventObstruction,
                                $"{current.Label} stopped before barrier: {reason}", prefs.InterruptOnObstruction));
                        }
                        break;
                    }

                    // Horizon reached cleanly — project next lookahead window seamlessly (supports multi-day ocean transits!).
                    var nextDirect = CreateDirectOrderAt(world, profile, current.Dimensions, sampled.Location,
                        direct.OrderedHeadingRadians, direct.OrderedSpeedMps, sampled.CurrentSpeedMps,
                        sampled.DepthMetres, sampled.AltitudeKm, eventTick);
                    current = current with
                    {
                        Location = sampled.Location,
                        HeadingRadians = sampled.HeadingRadians,
                        CurrentSpeedMps = sampled.CurrentSpeedMps,
                        DepthMetres = sampled.DepthMetres,
                        DirectOrder = nextDirect,
                        LastUpdatedTicks = eventTick,
                    };
                    if (nextDirect.ObstacleTicks == eventTick)
                        break;
                    continue;
                }
            }

            break;
        }

        // Re-anchor smoothly to targetTicks for active transits so saved checkpoints reflect live progress.
        // Pure Loitering and standalone vertical transitions are exact closed-form functions of time and
        // keep their immutable anchor/orbit center so SampleEntity(atTicks) stays strictly invariant to step size!
        if (targetTicks > current.EffectiveUpdatedTicks
            && (current.ActiveRoute is not null || current.DirectOrder is not null))
        {
            var finalSample = SampleEntity(current, world, targetTicks);
            current = current with
            {
                Location = finalSample.Location,
                HeadingRadians = finalSample.HeadingRadians,
                CurrentSpeedMps = finalSample.CurrentSpeedMps,
                DepthMetres = finalSample.DepthMetres,
                LastUpdatedTicks = targetTicks,
            };
        }

        return current;
    }

    public static ScopedPlanetaryEntityRecord IssueDirectOrder(
        ScopedPlanetaryEntityRecord entity,
        PlanetaryGeography.PlanetaryWorld world,
        long atTicks,
        double headingDegrees,
        double orderedSpeedMps,
        double? targetDepthMetres = null,
        double? targetAltitudeKm = null)
    {
        var profile = entity.EffectiveMobility;
        if (!profile.IsMobile)
            throw new ArgumentException($"{entity.Label} is stationary and cannot accept movement orders.");
        if (!double.IsFinite(headingDegrees) || !double.IsFinite(orderedSpeedMps) || orderedSpeedMps < 0)
            throw new ArgumentException("Heading and speed must be finite (speed >= 0).");

        var live = SampleEntity(entity, world, atTicks);
        var headingRad = PlanetaryGeodesics.NormalizeHeading(double.DegreesToRadians(headingDegrees));
        var (nextDepth, nextAlt, verticalTx) = PrepareVerticalDirective(world, profile, entity.Dimensions, live, atTicks, targetDepthMetres, targetAltitudeKm);

        if (orderedSpeedMps <= 0.05)
        {
            return IssueStopHoldLoiterCancel(entity, world, atTicks, profile.CanHover || profile.Domain != PlanetaryPlacementDomain.Atmospheric ? "hold" : "loiter");
        }

        var clampedSpeed = Math.Clamp(orderedSpeedMps, profile.MinAirspeedMps, profile.MaxSpeedMps);
        var direct = CreateDirectOrderAt(world, profile, entity.Dimensions, live.Location, headingRad, clampedSpeed,
            live.CurrentSpeedMps, nextDepth, nextAlt, atTicks);

        if (direct.ObstacleTicks == atTicks)
            throw new ArgumentException($"Cannot move on heading {headingDegrees:0}°: {direct.ObstacleReason}");

        return entity with
        {
            Location = live.Location,
            HeadingRadians = live.HeadingRadians,
            CurrentSpeedMps = live.CurrentSpeedMps,
            OrderedSpeedMps = clampedSpeed,
            OrderedHeadingRadians = headingRad,
            DepthMetres = live.DepthMetres,
            TargetDepthMetres = targetDepthMetres ?? entity.TargetDepthMetres,
            TargetAltitudeKm = targetAltitudeKm ?? entity.TargetAltitudeKm,
            OperationalState = PlanetaryOperationalState.MovingDirect,
            StatusReason = direct.ObstacleTicks is not null
                ? $"Direct course {headingDegrees:0}° at {direct.EffectiveSpeedMps:0.1} m/s (barrier ahead in {(direct.ObstacleTicks.Value - atTicks) / (double)TimeSpan.TicksPerSecond:0} s)."
                : $"Direct course {headingDegrees:0}° at {direct.EffectiveSpeedMps:0.1} m/s.",
            ActiveRoute = null,
            DirectOrder = direct,
            VerticalTransition = verticalTx ?? entity.VerticalTransition,
            LastUpdatedTicks = atTicks,
        };
    }

    public static (ScopedPlanetaryEntityRecord Updated, PlanetaryRoutePlan Plan) IssueRouteOrder(
        ScopedPlanetaryEntityRecord entity,
        PlanetaryGeography.PlanetaryWorld world,
        long atTicks,
        IReadOnlyList<PlanetaryWaypoint> waypoints,
        PlanetaryRouteMode mode,
        double? orderedSpeedMps = null,
        double? targetDepthMetres = null,
        double? targetAltitudeKm = null,
        CancellationToken cancellationToken = default)
    {
        var profile = entity.EffectiveMobility;
        if (!profile.IsMobile)
            throw new ArgumentException($"{entity.Label} is stationary and cannot follow routes.");

        var live = SampleEntity(entity, world, atTicks);
        var (nextDepth, nextAlt, verticalTx) = PrepareVerticalDirective(world, profile, entity.Dimensions, live, atTicks, targetDepthMetres, targetAltitudeKm);

        var normalizedWaypoints = orderedSpeedMps is { } s && s > 0
            ? waypoints.Select(w => w.SpeedMps is null ? w with { SpeedMps = s } : w).ToArray()
            : waypoints;

        var plan = PlanetaryRouting.PlanRoute(world, profile, entity.Dimensions, live.Location, normalizedWaypoints,
            mode, nextDepth, nextAlt, cancellationToken: cancellationToken);
        if (!plan.IsValid || plan.Waypoints.IsDefaultOrEmpty)
            throw new ArgumentException(plan.Reason);

        var firstSpeed = plan.Waypoints[0].SpeedMps ?? orderedSpeedMps ?? (profile.CruiseSpeedMps > 0 ? profile.CruiseSpeedMps : profile.MaxSpeedMps);
        var activeRoute = BuildNextRouteSegment(world, profile, entity.Dimensions, live.Location, plan.Waypoints, 0,
            atTicks, live.CurrentSpeedMps, firstSpeed, nextDepth, nextAlt)
            ?? throw new ArgumentException("Unable to initialize route leg from current position.");

        var updated = entity with
        {
            Location = live.Location,
            HeadingRadians = live.HeadingRadians,
            CurrentSpeedMps = live.CurrentSpeedMps,
            OrderedSpeedMps = Math.Clamp(firstSpeed, profile.MinAirspeedMps, profile.MaxSpeedMps),
            OrderedHeadingRadians = activeRoute.SegmentHeadingRadians,
            DepthMetres = live.DepthMetres,
            TargetDepthMetres = targetDepthMetres ?? entity.TargetDepthMetres,
            TargetAltitudeKm = targetAltitudeKm ?? entity.TargetAltitudeKm,
            OperationalState = PlanetaryOperationalState.FollowingRoute,
            StatusReason = $"Following {mode.ToString().ToLowerInvariant()} route ({plan.Waypoints.Length} waypoints, {plan.TotalDistanceKm:0.1} km).",
            ActiveRoute = activeRoute,
            DirectOrder = null,
            VerticalTransition = verticalTx ?? entity.VerticalTransition,
            LastUpdatedTicks = atTicks,
        };
        return (updated, plan);
    }

    /// <summary>Updates speed, heading, depth, or altitude mid-order cleanly without teleporting or discarding route progress.</summary>
    public static ScopedPlanetaryEntityRecord UpdateActiveControls(
        ScopedPlanetaryEntityRecord entity,
        PlanetaryGeography.PlanetaryWorld world,
        long atTicks,
        double? orderedSpeedMps,
        double? headingDegrees,
        double? targetDepthMetres,
        double? targetAltitudeKm)
    {
        var profile = entity.EffectiveMobility;
        if (!profile.IsMobile)
            throw new ArgumentException($"{entity.Label} is stationary.");

        var live = SampleEntity(entity, world, atTicks);
        var (nextDepth, nextAlt, verticalTx) = PrepareVerticalDirective(world, profile, entity.Dimensions, live, atTicks, targetDepthMetres, targetAltitudeKm);

        // Changing heading explicitly switches to Direct control (CMO priority: explicit heading overrides active route).
        if (headingDegrees is { } newHeading)
        {
            var spd = orderedSpeedMps ?? (live.OrderedSpeedMps > 0.1 ? live.OrderedSpeedMps : profile.CruiseSpeedMps);
            return IssueDirectOrder(entity, world, atTicks, newHeading, spd, targetDepthMetres, targetAltitudeKm);
        }

        // Mid-route speed or vertical update preserves remaining waypoints seamlessly!
        if (entity.ActiveRoute is { } route && route.NextWaypointIndex < route.Waypoints.Length)
        {
            var newSpeed = orderedSpeedMps is { } s && s > 0
                ? Math.Clamp(s, profile.MinAirspeedMps, profile.MaxSpeedMps)
                : Math.Max(profile.MinAirspeedMps, entity.OrderedSpeedMps);

            var rebuilt = BuildNextRouteSegment(world, profile, entity.Dimensions, live.Location, route.Waypoints,
                route.NextWaypointIndex, atTicks, live.CurrentSpeedMps, newSpeed, nextDepth, nextAlt);
            if (rebuilt is null)
                throw new ArgumentException("Updated vertical/speed parameters make the current route leg unsafe.");

            return entity with
            {
                Location = live.Location,
                HeadingRadians = live.HeadingRadians,
                CurrentSpeedMps = live.CurrentSpeedMps,
                OrderedSpeedMps = newSpeed,
                DepthMetres = live.DepthMetres,
                TargetDepthMetres = targetDepthMetres ?? entity.TargetDepthMetres,
                TargetAltitudeKm = targetAltitudeKm ?? entity.TargetAltitudeKm,
                ActiveRoute = rebuilt,
                VerticalTransition = verticalTx ?? entity.VerticalTransition,
                LastUpdatedTicks = atTicks,
            };
        }

        if (entity.DirectOrder is { } direct)
        {
            var newSpeed = orderedSpeedMps is { } s && s >= 0 ? s : direct.OrderedSpeedMps;
            return IssueDirectOrder(entity, world, atTicks, double.RadiansToDegrees(direct.OrderedHeadingRadians),
                newSpeed, targetDepthMetres, targetAltitudeKm);
        }

        // Holding/Loitering vertical-only or speed adjustment.
        return entity with
        {
            Location = live.Location,
            HeadingRadians = live.HeadingRadians,
            CurrentSpeedMps = live.CurrentSpeedMps,
            OrderedSpeedMps = orderedSpeedMps is { } os ? Math.Clamp(os, profile.MinAirspeedMps, profile.MaxSpeedMps) : entity.OrderedSpeedMps,
            DepthMetres = live.DepthMetres,
            TargetDepthMetres = targetDepthMetres ?? entity.TargetDepthMetres,
            TargetAltitudeKm = targetAltitudeKm ?? entity.TargetAltitudeKm,
            VerticalTransition = verticalTx ?? entity.VerticalTransition,
            StatusReason = verticalTx is not null
                ? (verticalTx.IsDepthMetres ? $"Changing depth to {verticalTx.TargetValue:0} m." : $"Changing altitude to {verticalTx.TargetValue:0.2} km.")
                : entity.StatusReason,
            LastUpdatedTicks = atTicks,
        };
    }

    public static ScopedPlanetaryEntityRecord IssueStopHoldLoiterCancel(
        ScopedPlanetaryEntityRecord entity,
        PlanetaryGeography.PlanetaryWorld world,
        long atTicks,
        string action)
    {
        var profile = entity.EffectiveMobility;
        var live = SampleEntity(entity, world, atTicks);
        var normalizedAction = (action ?? "stop").Trim().ToLowerInvariant();

        if (!profile.IsMobile)
            return entity with { OperationalState = PlanetaryOperationalState.Stationary, ActiveRoute = null, DirectOrder = null, LastUpdatedTicks = atTicks };

        if (profile.Domain == PlanetaryPlacementDomain.Atmospheric && !profile.CanHover)
        {
            // Fixed-wing cannot stop mid-air: Stop / Hold / Loiter / Cancel transitions to valid racetrack loiter!
            var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, entity.Dimensions, live.Location, 0, live.AltitudeKm);
            var loiterSpeed = Math.Clamp(profile.CruiseSpeedMps * 0.85,
                Math.Max(profile.MinAirspeedMps, (eval.EffectiveMinAirspeedMps ?? profile.MinAirspeedMps) * 1.12),
                Math.Max(profile.MinAirspeedMps, eval.EffectiveMaxSpeedMps));
            return entity with
            {
                Location = live.Location,
                HeadingRadians = live.HeadingRadians,
                CurrentSpeedMps = loiterSpeed,
                OrderedSpeedMps = loiterSpeed,
                OperationalState = PlanetaryOperationalState.Loitering,
                StatusReason = $"Fixed-wing loiter orbit at {loiterSpeed:0} m/s ({live.AltitudeKm ?? live.Location.HeightKm:0.2} km).",
                ActiveRoute = null,
                DirectOrder = null,
                LastUpdatedTicks = atTicks,
            };
        }

        if (normalizedAction == "loiter" && profile.Domain == PlanetaryPlacementDomain.Atmospheric && profile.CanHover)
        {
            return entity with
            {
                Location = live.Location,
                HeadingRadians = live.HeadingRadians,
                CurrentSpeedMps = 0,
                OrderedSpeedMps = 0,
                OperationalState = PlanetaryOperationalState.Holding,
                StatusReason = $"Hovering in position at {live.AltitudeKm ?? live.Location.HeightKm:0.2} km.",
                ActiveRoute = null,
                DirectOrder = null,
                LastUpdatedTicks = atTicks,
            };
        }

        return entity with
        {
            Location = live.Location,
            HeadingRadians = live.HeadingRadians,
            CurrentSpeedMps = 0,
            OrderedSpeedMps = 0,
            DepthMetres = live.DepthMetres,
            OperationalState = PlanetaryOperationalState.Holding,
            StatusReason = normalizedAction == "cancel" ? "Orders cancelled; holding position." : "Holding position.",
            ActiveRoute = null,
            DirectOrder = null,
            LastUpdatedTicks = atTicks,
        };
    }

    private static PlanetaryDirectOrder CreateDirectOrderAt(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        PlanetaryDimensions dimensions,
        GeodeticPosition anchor,
        double headingRad,
        double orderedSpeedMps,
        double startSpeedMps,
        double depthMetres,
        double? altitudeKm,
        long atTicks)
    {
        var lookahead = PlanetaryRouting.ProjectDirectHeadingLookahead(
            world, profile, dimensions, anchor, headingRad, orderedSpeedMps, depthMetres, altitudeKm);
        var durationTicks = Math.Max(TimeSpan.TicksPerSecond, (long)Math.Round(lookahead.ValidDurationSeconds * TimeSpan.TicksPerSecond));
        var endTick = atTicks + durationTicks;
        return new(
            OrderedHeadingRadians: headingRad,
            OrderedSpeedMps: orderedSpeedMps,
            AnchorTicks: atTicks,
            AnchorLocation: anchor,
            StartSpeedMps: startSpeedMps,
            EffectiveSpeedMps: lookahead.EffectiveSpeedMps,
            ValidThroughTicks: endTick,
            ObstacleTicks: lookahead.HasObstacle ? (lookahead.ValidDistanceKm <= 0.01 ? atTicks : endTick) : null,
            ObstacleLocation: lookahead.ObstacleLocation,
            ObstacleReason: lookahead.ObstacleReason);
    }

    private static PlanetaryActiveRoute? BuildNextRouteSegment(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        PlanetaryDimensions dimensions,
        GeodeticPosition startLoc,
        ImmutableArray<PlanetaryWaypoint> waypoints,
        int nextIndex,
        long startTicks,
        double startSpeedMps,
        double orderedSpeedMps,
        double depthMetres,
        double? altitudeKm)
    {
        var targetWp = waypoints[nextIndex];
        var targetGeo = PlanetaryCoordinates.Normalize(new(
            double.DegreesToRadians(targetWp.LatitudeDegrees),
            double.DegreesToRadians(targetWp.LongitudeDegrees),
            altitudeKm ?? startLoc.HeightKm));
        var leg = PlanetaryRouting.ValidateLeg(world, profile, dimensions, startLoc, targetGeo, orderedSpeedMps, depthMetres, altitudeKm);
        if (!leg.IsValid) return null;

        var segTicks = Math.Max(TimeSpan.TicksPerSecond, (long)Math.Round(leg.DurationSeconds * TimeSpan.TicksPerSecond));
        var heading = PlanetaryGeodesics.InitialBearingRadians(startLoc, targetGeo);

        // Estimate remaining distance & ETA across subsequent waypoints.
        var radiusKm = PlanetaryGeodesics.MeanRadiusKm(world.Shape, world.Body.RadiusKm);
        var remainingKm = leg.DistanceKm;
        var prev = targetGeo;
        for (var i = nextIndex + 1; i < waypoints.Length; i++)
        {
            var nextGeo = PlanetaryCoordinates.Normalize(new(
                double.DegreesToRadians(waypoints[i].LatitudeDegrees),
                double.DegreesToRadians(waypoints[i].LongitudeDegrees),
                altitudeKm ?? startLoc.HeightKm));
            remainingKm += PlanetaryGeodesics.GreatCircleDistanceKm(prev, nextGeo, radiusKm);
            prev = nextGeo;
        }
        var totalEtaTicks = startTicks + Math.Max(segTicks, (long)Math.Round((remainingKm * 1000.0 / Math.Max(0.2, leg.EffectiveSpeedMps)) * TimeSpan.TicksPerSecond));

        return new(
            Mode: PlanetaryRouteMode.Auto,
            Waypoints: waypoints,
            NextWaypointIndex: nextIndex,
            SegmentStartTicks: startTicks,
            SegmentEndTicks: startTicks + segTicks,
            SegmentStartLocation: startLoc,
            SegmentStartSpeedMps: startSpeedMps,
            SegmentTargetSpeedMps: orderedSpeedMps,
            SegmentEffectiveSpeedMps: leg.EffectiveSpeedMps,
            SegmentDistanceKm: leg.DistanceKm,
            SegmentHeadingRadians: heading,
            TotalRemainingDistanceKm: remainingKm,
            EstimatedArrivalTicks: totalEtaTicks);
    }

    private static (double DepthM, double? AltKm, PlanetaryVerticalTransition? Transition) PrepareVerticalDirective(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        PlanetaryDimensions dimensions,
        SampledPlanetaryEntityState live,
        long atTicks,
        double? targetDepthMetres,
        double? targetAltitudeKm)
    {
        if (profile.Domain == PlanetaryPlacementDomain.SubmergedLiquid && targetDepthMetres is { } reqDepth)
        {
            if (!double.IsFinite(reqDepth))
                throw new ArgumentException("Target depth must be finite.");
            var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, dimensions, live.Location, reqDepth, null);
            if (!eval.IsTraversable)
                throw new ArgumentException(eval.Reason);
            var vt = BuildVerticalTransition(atTicks, live.DepthMetres, reqDepth, profile.VerticalRateMps, isDepth: true);
            return (reqDepth, null, vt);
        }

        if (profile.Domain == PlanetaryPlacementDomain.Atmospheric && targetAltitudeKm is { } reqAlt)
        {
            if (!double.IsFinite(reqAlt))
                throw new ArgumentException("Target altitude must be finite.");
            var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, dimensions, live.Location, 0, reqAlt);
            if (!eval.IsTraversable)
                throw new ArgumentException(eval.Reason);
            var vt = BuildVerticalTransition(atTicks, live.AltitudeKm ?? live.Location.HeightKm, reqAlt, profile.VerticalRateMps, isDepth: false);
            return (0, reqAlt, vt);
        }

        return (live.DepthMetres, live.AltitudeKm, null);
    }

    private static PlanetaryVerticalTransition? BuildVerticalTransition(
        long startTicks, double startValue, double targetValue, double verticalRateMps, bool isDepth)
    {
        var deltaMetres = isDepth ? Math.Abs(targetValue - startValue) : Math.Abs(targetValue - startValue) * 1000.0;
        if (deltaMetres < 0.5) return null;
        var rate = Math.Max(0.25, verticalRateMps);
        var durationTicks = Math.Max(TimeSpan.TicksPerSecond, (long)Math.Round((deltaMetres / rate) * TimeSpan.TicksPerSecond));
        return new(startTicks, startTicks + durationTicks, startValue, targetValue, isDepth);
    }

    private static bool ShouldKeepMovingAtEnd(PlanetaryMobilityProfile profile) =>
        profile.Domain == PlanetaryPlacementDomain.Atmospheric && !profile.CanHover;

    private static (PlanetaryOperationalState State, double SpeedMps, string Reason) ResolveCompletionState(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        PlanetaryDimensions dimensions,
        GeodeticPosition location,
        double depthMetres,
        double? altitudeKm)
    {
        if (profile.Domain == PlanetaryPlacementDomain.Atmospheric && !profile.CanHover)
        {
            var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, dimensions, location, 0, altitudeKm);
            var loiterSpeed = Math.Clamp(profile.CruiseSpeedMps * 0.85,
                Math.Max(profile.MinAirspeedMps, (eval.EffectiveMinAirspeedMps ?? profile.MinAirspeedMps) * 1.12),
                Math.Max(profile.MinAirspeedMps, eval.EffectiveMaxSpeedMps));
            return (PlanetaryOperationalState.Loitering, loiterSpeed, $"Arrived; loitering in flight orbit at {loiterSpeed:0} m/s.");
        }
        return (PlanetaryOperationalState.Holding, 0, "Arrived at destination; holding position.");
    }

    private static (PlanetaryOperationalState State, double SpeedMps, string Reason) ResolveObstructionState(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        PlanetaryDimensions dimensions,
        GeodeticPosition location,
        double depthMetres,
        double? altitudeKm)
    {
        if (profile.Domain == PlanetaryPlacementDomain.Atmospheric && !profile.CanHover)
        {
            var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, dimensions, location, 0, altitudeKm);
            var loiterSpeed = Math.Clamp(profile.CruiseSpeedMps * 0.85,
                Math.Max(profile.MinAirspeedMps, (eval.EffectiveMinAirspeedMps ?? profile.MinAirspeedMps) * 1.12),
                Math.Max(profile.MinAirspeedMps, eval.EffectiveMaxSpeedMps));
            return (PlanetaryOperationalState.Loitering, loiterSpeed, "Diverted to loiter orbit clear of obstacle.");
        }
        return (PlanetaryOperationalState.Blocked, 0, "Stopped before obstacle.");
    }

    private static double InterpolateHeading(double fromRad, double toRad, double elapsedSec, double turnRateDegPerSec)
    {
        if (turnRateDegPerSec <= 0 || elapsedSec <= 0) return PlanetaryGeodesics.NormalizeHeading(toRad);
        var delta = PlanetaryGeodesics.ShortestHeadingDelta(fromRad, toRad);
        var maxStep = double.DegreesToRadians(turnRateDegPerSec) * elapsedSec;
        if (Math.Abs(delta) <= maxStep) return PlanetaryGeodesics.NormalizeHeading(toRad);
        return PlanetaryGeodesics.NormalizeHeading(fromRad + Math.Sign(delta) * maxStep);
    }

    private static (double Fraction, double LiveSpeedMps) EvaluateTrapezoidalLeg(
        double elapsedSec, double totalSec, double distanceM,
        double startSpeed, double cruiseSpeed, double endSpeed,
        double accel, double decel)
    {
        if (totalSec <= 1e-6 || distanceM <= 1e-6) return (1.0, endSpeed);
        if (elapsedSec <= 0) return (0.0, startSpeed);
        if (elapsedSec >= totalSec) return (1.0, endSpeed);

        var tFrac = elapsedSec / totalSec;
        // Analytical ramp speed estimate while keeping arrival tick exact with totalSec.
        var a = Math.Max(0.1, accel);
        var d = Math.Max(0.1, decel);
        var tAccel = Math.Abs(cruiseSpeed - startSpeed) / a;
        var tDecel = Math.Abs(cruiseSpeed - endSpeed) / d;
        double liveSpeed;
        if (elapsedSec < tAccel && tAccel < totalSec * 0.45)
        {
            liveSpeed = startSpeed + (cruiseSpeed - startSpeed) * (elapsedSec / tAccel);
        }
        else if (totalSec - elapsedSec < tDecel && tDecel < totalSec * 0.45)
        {
            var rem = totalSec - elapsedSec;
            liveSpeed = endSpeed + (cruiseSpeed - endSpeed) * (rem / tDecel);
        }
        else
        {
            liveSpeed = cruiseSpeed;
        }
        return (Math.Clamp(tFrac, 0.0, 1.0), Math.Max(0.0, liveSpeed));
    }

    private static (double DistanceM, double LiveSpeedMps) EvaluateAccelerationTravel(
        double elapsedSec, double startSpeed, double targetSpeed, double accel, double decel)
    {
        if (elapsedSec <= 0) return (0, startSpeed);
        var rate = targetSpeed >= startSpeed ? Math.Max(0.1, accel) : Math.Max(0.1, decel);
        var rampSec = Math.Abs(targetSpeed - startSpeed) / rate;
        if (elapsedSec <= rampSec)
        {
            var liveSpeed = startSpeed + Math.Sign(targetSpeed - startSpeed) * rate * elapsedSec;
            return (0.5 * (startSpeed + liveSpeed) * elapsedSec, Math.Max(0, liveSpeed));
        }
        var rampDist = 0.5 * (startSpeed + targetSpeed) * rampSec;
        var cruiseDist = targetSpeed * (elapsedSec - rampSec);
        return (rampDist + cruiseDist, Math.Max(0, targetSpeed));
    }
}
