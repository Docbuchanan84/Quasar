using System.Collections.Immutable;

namespace Quasar.Simulation;

/// <summary>Exact spherical geodesic helpers invariant across poles, ±180° antimeridian, and arbitrary body radii.</summary>
public static class PlanetaryGeodesics
{
    public static double MeanRadiusKm(BodyReferenceShape? shape, double fallbackRadiusKm = 6_371.0) =>
        shape is not null
            ? Math.Max(1.0, Math.Sqrt(shape.EquatorialRadiusKm * shape.PolarRadiusKm))
            : Math.Max(1.0, fallbackRadiusKm);

    internal static Vector3d UnitDirection(GeodeticPosition position)
    {
        var n = PlanetaryCoordinates.Normalize(position);
        var (sinLat, cosLat) = Math.SinCos(n.LatitudeRadians);
        var (sinLon, cosLon) = Math.SinCos(n.LongitudeRadians);
        return new(cosLat * cosLon, cosLat * sinLon, sinLat);
    }

    internal static GeodeticPosition FromUnitDirection(Vector3d dir, double heightKm = 0)
    {
        var len = dir.Length;
        if (len < 1e-12) return new(0, 0, heightKm);
        var ux = dir.X / len;
        var uy = dir.Y / len;
        var uz = Math.Clamp(dir.Z / len, -1.0, 1.0);
        return PlanetaryCoordinates.Normalize(new(Math.Asin(uz), Math.Atan2(uy, ux), heightKm));
    }

    public static double AngularDistanceRadians(GeodeticPosition a, GeodeticPosition b)
    {
        var va = UnitDirection(a);
        var vb = UnitDirection(b);
        var dot = Math.Clamp(va.X * vb.X + va.Y * vb.Y + va.Z * vb.Z, -1.0, 1.0);
        var cx = va.Y * vb.Z - va.Z * vb.Y;
        var cy = va.Z * vb.X - va.X * vb.Z;
        var cz = va.X * vb.Y - va.Y * vb.X;
        return Math.Atan2(Math.Sqrt(cx * cx + cy * cy + cz * cz), dot);
    }

    public static double GreatCircleDistanceKm(GeodeticPosition a, GeodeticPosition b, double radiusKm) =>
        AngularDistanceRadians(a, b) * Math.Max(1.0, radiusKm);

    /// <summary>Initial true bearing in radians clockwise from North [0, 2π).</summary>
    public static double InitialBearingRadians(GeodeticPosition from, GeodeticPosition to)
    {
        var a = PlanetaryCoordinates.Normalize(from);
        var b = PlanetaryCoordinates.Normalize(to);
        var dLon = b.LongitudeRadians - a.LongitudeRadians;
        var (sinDLon, cosDLon) = Math.SinCos(dLon);
        var (sinLat1, cosLat1) = Math.SinCos(a.LatitudeRadians);
        var (sinLat2, cosLat2) = Math.SinCos(b.LatitudeRadians);
        var y = sinDLon * cosLat2;
        var x = cosLat1 * sinLat2 - sinLat1 * cosLat2 * cosDLon;
        if (Math.Abs(x) < 1e-15 && Math.Abs(y) < 1e-15)
            return 0.0;
        var bearing = Math.Atan2(y, x);
        if (bearing < 0) bearing += Math.Tau;
        return bearing == Math.Tau ? 0 : bearing;
    }

    /// <summary>Exact forward spherical geodesic along true bearing clockwise from North.</summary>
    public static GeodeticPosition DestinationPoint(GeodeticPosition start, double bearingRadians, double distanceKm, double radiusKm)
    {
        var n = PlanetaryCoordinates.Normalize(start);
        var angular = distanceKm / Math.Max(1.0, radiusKm);
        if (Math.Abs(angular) < 1e-15) return n;

        var (sinLat1, cosLat1) = Math.SinCos(n.LatitudeRadians);
        var (sinAng, cosAng) = Math.SinCos(angular);
        var (sinBrg, cosBrg) = Math.SinCos(bearingRadians);

        var sinLat2 = Math.Clamp(sinLat1 * cosAng + cosLat1 * sinAng * cosBrg, -1.0, 1.0);
        var lat2 = Math.Asin(sinLat2);
        var lon2 = n.LongitudeRadians + Math.Atan2(sinBrg * sinAng * cosLat1, cosAng - sinLat1 * sinLat2);
        return PlanetaryCoordinates.Normalize(new(lat2, lon2, n.HeightKm));
    }

    /// <summary>Exact spherical linear interpolation between two geodetic coordinates.</summary>
    public static GeodeticPosition Interpolate(GeodeticPosition a, GeodeticPosition b, double t, double? heightKm = null)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        var h = heightKm ?? (a.HeightKm + (b.HeightKm - a.HeightKm) * t);
        if (t <= 0) return PlanetaryCoordinates.Normalize(a with { HeightKm = h });
        if (t >= 1) return PlanetaryCoordinates.Normalize(b with { HeightKm = h });

        var va = UnitDirection(a);
        var vb = UnitDirection(b);
        var dot = Math.Clamp(va.X * vb.X + va.Y * vb.Y + va.Z * vb.Z, -1.0, 1.0);
        var omega = Math.Acos(dot);
        if (omega < 1e-9)
            return FromUnitDirection(new(va.X + (vb.X - va.X) * t, va.Y + (vb.Y - va.Y) * t, va.Z + (vb.Z - va.Z) * t), h);

        var sinOmega = Math.Sin(omega);
        var wA = Math.Sin((1.0 - t) * omega) / sinOmega;
        var wB = Math.Sin(t * omega) / sinOmega;
        return FromUnitDirection(new(va.X * wA + vb.X * wB, va.Y * wA + vb.Y * wB, va.Z * wA + vb.Z * wB), h);
    }

    public static double NormalizeHeading(double radians)
    {
        if (!double.IsFinite(radians)) return 0.0;
        var value = radians % Math.Tau;
        if (value < 0) value += Math.Tau;
        return value == Math.Tau ? 0.0 : value;
    }

    public static double ShortestHeadingDelta(double fromRad, double toRad)
    {
        var diff = (NormalizeHeading(toRad) - NormalizeHeading(fromRad) + Math.PI) % Math.Tau;
        if (diff < 0) diff += Math.Tau;
        return diff - Math.PI;
    }
}

/// <summary>
/// Bounded coarse-to-fine spherical A* auto-router, strict manual leg validator, and direct-heading obstacle lookahead.
/// Operates directly on authoritative C# geography and environmental mobility providers with zero Earth-only assumptions.
/// </summary>
public static class PlanetaryRouting
{
    public const int DefaultMaxExpandedNodes = 3_500;
    public const int MaxUserWaypoints = 32;
    public const double DirectLookaheadMaxHours = 6.0;
    public const double DirectLookaheadMaxKm = 1_800.0;

    public readonly record struct LegValidation(
        bool IsValid,
        double DistanceKm,
        double EffectiveSpeedMps,
        double DurationSeconds,
        string Reason,
        ImmutableArray<string> Modifiers,
        GeodeticPosition? BlockingLocation = null);

    public readonly record struct DirectLookaheadResult(
        double EffectiveSpeedMps,
        double ValidDistanceKm,
        double ValidDurationSeconds,
        bool HasObstacle,
        GeodeticPosition? ObstacleLocation,
        string? ObstacleReason,
        ImmutableArray<string> Modifiers);

    /// <summary>Strictly validates a great-circle leg against environmental mobility constraints at adaptive sample spacing.</summary>
    public static LegValidation ValidateLeg(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        PlanetaryDimensions dimensions,
        GeodeticPosition start,
        GeodeticPosition end,
        double? orderedSpeedMps,
        double depthMetres,
        double? altitudeKm,
        int maxSamples = 40)
    {
        var radiusKm = PlanetaryGeodesics.MeanRadiusKm(world.Shape, world.Body.RadiusKm);
        var distanceKm = PlanetaryGeodesics.GreatCircleDistanceKm(start, end, radiusKm);
        var commandedSpeed = ResolveCommandedSpeed(profile, orderedSpeedMps);

        if (distanceKm < 1e-4)
        {
            var ptEval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, dimensions, end, depthMetres, altitudeKm);
            return new(ptEval.IsTraversable, 0, Math.Min(commandedSpeed, ptEval.EffectiveMaxSpeedMps), 0, ptEval.Reason,
                [.. ptEval.Modifiers.Select(m => m.Detail)], ptEval.IsTraversable ? null : end);
        }

        // Adaptive step ensures barriers (coasts, rivers, steep slopes, shoals, mountains) cannot be tunneled over.
        var maxStepKm = profile.Domain == PlanetaryPlacementDomain.Atmospheric ? 35.0 : 18.0;
        var sampleCount = Math.Clamp((int)Math.Ceiling(distanceKm / Math.Min(maxStepKm, Math.Max(0.75, distanceKm / 14.0))), 2, maxSamples);

        var inverseSpeedSum = 0.0;
        var modifierDetails = new List<string>(4);
        var seenFactors = new HashSet<string>(StringComparer.Ordinal);
        double? prevAlt = altitudeKm;

        for (var i = 0; i <= sampleCount; i++)
        {
            var t = (double)i / sampleCount;
            var pt = PlanetaryGeodesics.Interpolate(start, end, t, prevAlt);
            var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, dimensions, pt, depthMetres, altitudeKm, includeSlope: i > 0);
            if (!eval.IsTraversable)
            {
                return new(false, distanceKm, 0, 0,
                    $"Leg blocked at {double.RadiansToDegrees(pt.LatitudeRadians):0.00}°, {double.RadiansToDegrees(pt.LongitudeRadians):0.00}°: {eval.Reason}",
                    [.. modifierDetails], pt);
            }

            var localMax = eval.EffectiveMaxSpeedMps;
            var localMin = eval.EffectiveMinAirspeedMps ?? 0.0;
            var effectiveLocal = Math.Clamp(commandedSpeed, localMin, Math.Max(localMin, localMax));
            if (effectiveLocal <= 0.05)
            {
                return new(false, distanceKm, 0, 0, $"Achievable speed dropped to zero: {eval.Reason}", [.. modifierDetails], pt);
            }

            inverseSpeedSum += 1.0 / effectiveLocal;
            foreach (var mod in eval.Modifiers)
            {
                if (modifierDetails.Count < 5 && seenFactors.Add(mod.Factor))
                    modifierDetails.Add(mod.Detail);
            }
        }

        // Harmonic mean of local speeds yields exact constant-distance travel time across varying terrain costs.
        var avgSpeedMps = (sampleCount + 1) / inverseSpeedSum;
        var durationSeconds = (distanceKm * 1000.0) / Math.Max(0.1, avgSpeedMps);
        return new(true, distanceKm, avgSpeedMps, durationSeconds,
            $"Valid leg ({distanceKm:0.1} km at {avgSpeedMps:0.1} m/s).",
            [.. modifierDetails]);
    }

    /// <summary>Plans and validates a multi-waypoint Auto or Manual route within strict bounded search budgets.</summary>
    public static PlanetaryRoutePlan PlanRoute(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        PlanetaryDimensions dimensions,
        GeodeticPosition startLocation,
        IReadOnlyList<PlanetaryWaypoint> userWaypoints,
        PlanetaryRouteMode mode,
        double defaultDepthMetres,
        double? defaultAltitudeKm,
        int maxExpandedNodes = DefaultMaxExpandedNodes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(userWaypoints);

        if (!profile.IsMobile)
            return InvalidPlan(mode, userWaypoints, "Stationary entities cannot execute movement routes.");
        if (userWaypoints.Count == 0)
            return InvalidPlan(mode, userWaypoints, "Add at least one waypoint to plot a course.");
        if (userWaypoints.Count > MaxUserWaypoints)
            return InvalidPlan(mode, userWaypoints, $"A route may contain at most {MaxUserWaypoints} user waypoints.");

        var assembledWaypoints = new List<PlanetaryWaypoint>(userWaypoints.Count * 2);
        var segments = new List<PlanetaryRouteSegmentSummary>(userWaypoints.Count * 2);
        var totalDistKm = 0.0;
        var totalDurationSec = 0.0;
        var totalExpanded = 0;
        var currentPos = PlanetaryCoordinates.Normalize(startLocation);
        var currentDepth = defaultDepthMetres;
        var currentAlt = defaultAltitudeKm;
        var generatedCounter = 1;

        for (var wpIdx = 0; wpIdx < userWaypoints.Count; wpIdx++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var targetWp = userWaypoints[wpIdx];
            if (!double.IsFinite(targetWp.LatitudeDegrees) || targetWp.LatitudeDegrees is < -90 or > 90
                || !double.IsFinite(targetWp.LongitudeDegrees))
            {
                return InvalidPlan(mode, userWaypoints, $"Waypoint {wpIdx + 1} has invalid coordinates.");
            }

            var targetDepth = targetWp.DepthMetres ?? currentDepth;
            var targetAlt = targetWp.AltitudeKm ?? currentAlt;
            var targetGeo = PlanetaryCoordinates.Normalize(new(
                double.DegreesToRadians(targetWp.LatitudeDegrees),
                double.DegreesToRadians(targetWp.LongitudeDegrees % 360.0),
                targetAlt ?? currentPos.HeightKm));

            // Check destination traversability up front so impossible goals fail fast with clear reasons.
            var destEval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, dimensions, targetGeo, targetDepth, targetAlt);
            if (!destEval.IsTraversable)
            {
                return new(false, $"Waypoint {wpIdx + 1} is unreachable: {destEval.Reason}", mode,
                    [.. assembledWaypoints, targetWp], [.. segments], totalDistKm, totalDurationSec,
                    targetWp.LatitudeDegrees, targetWp.LongitudeDegrees, totalExpanded, false);
            }

            var direct = ValidateLeg(world, profile, dimensions, currentPos, targetGeo, targetWp.SpeedMps, targetDepth, targetAlt);

            if (mode == PlanetaryRouteMode.Manual)
            {
                // Manual mode strictly validates and NEVER silently auto-routes around barriers.
                var fromIdx = assembledWaypoints.Count;
                assembledWaypoints.Add(targetWp with { IsUserWaypoint = true });
                segments.Add(new(fromIdx, assembledWaypoints.Count - 1, direct.DistanceKm, direct.EffectiveSpeedMps,
                    direct.DurationSeconds, direct.IsValid, direct.Reason, direct.Modifiers));
                if (!direct.IsValid)
                {
                    var blkLat = direct.BlockingLocation is { } b ? double.RadiansToDegrees(b.LatitudeRadians) : targetWp.LatitudeDegrees;
                    var blkLon = direct.BlockingLocation is { } b2 ? double.RadiansToDegrees(b2.LongitudeRadians) : targetWp.LongitudeDegrees;
                    return new(false, direct.Reason, mode, [.. assembledWaypoints], [.. segments],
                        totalDistKm, totalDurationSec, blkLat, blkLon, totalExpanded, false);
                }
                totalDistKm += direct.DistanceKm;
                totalDurationSec += direct.DurationSeconds;
            }
            else
            {
                // Auto mode: use direct leg when obstacle-free and near-optimal, otherwise run bounded spherical A*.
                var needsSearch = !direct.IsValid
                    || (profile.Domain == PlanetaryPlacementDomain.LandSurface && direct.DistanceKm > 8.0
                        && direct.EffectiveSpeedMps < ResolveCommandedSpeed(profile, targetWp.SpeedMps) * 0.78);

                if (!needsSearch)
                {
                    var fromIdx = assembledWaypoints.Count;
                    assembledWaypoints.Add(targetWp with { IsUserWaypoint = true });
                    segments.Add(new(fromIdx, assembledWaypoints.Count - 1, direct.DistanceKm, direct.EffectiveSpeedMps,
                        direct.DurationSeconds, true, direct.Reason, direct.Modifiers));
                    totalDistKm += direct.DistanceKm;
                    totalDurationSec += direct.DurationSeconds;
                }
                else
                {
                    var remainingBudget = Math.Max(200, maxExpandedNodes - totalExpanded);
                    var search = FindAutoPath(world, profile, dimensions, currentPos, targetGeo, targetWp.SpeedMps,
                        targetDepth, targetAlt, remainingBudget, cancellationToken);
                    totalExpanded += search.ExpandedNodes;

                    if (!search.Found)
                    {
                        if (direct.IsValid)
                        {
                            // Direct path was valid (just slow forest/hills); keep it instead of failing.
                            var fromIdx = assembledWaypoints.Count;
                            assembledWaypoints.Add(targetWp with { IsUserWaypoint = true });
                            segments.Add(new(fromIdx, assembledWaypoints.Count - 1, direct.DistanceKm, direct.EffectiveSpeedMps,
                                direct.DurationSeconds, true, direct.Reason, direct.Modifiers));
                            totalDistKm += direct.DistanceKm;
                            totalDurationSec += direct.DurationSeconds;
                        }
                        else
                        {
                            var blkLat = direct.BlockingLocation is { } b ? double.RadiansToDegrees(b.LatitudeRadians) : targetWp.LatitudeDegrees;
                            var blkLon = direct.BlockingLocation is { } b2 ? double.RadiansToDegrees(b2.LongitudeRadians) : targetWp.LongitudeDegrees;
                            return new(false, search.Reason, mode, [.. assembledWaypoints, targetWp], [.. segments],
                                totalDistKm, totalDurationSec, blkLat, blkLon, totalExpanded, search.BudgetExhausted);
                        }
                    }
                    else
                    {
                        var segStart = currentPos;
                        for (var p = 0; p < search.Points.Count; p++)
                        {
                            var isFinal = p == search.Points.Count - 1;
                            var pt = search.Points[p];
                            var wp = isFinal
                                ? targetWp with { IsUserWaypoint = true }
                                : new PlanetaryWaypoint(
                                    $"auto-{generatedCounter++}",
                                    Math.Round(double.RadiansToDegrees(pt.LatitudeRadians), 5),
                                    Math.Round(double.RadiansToDegrees(pt.LongitudeRadians), 5),
                                    IsUserWaypoint: false,
                                    SpeedMps: targetWp.SpeedMps,
                                    DepthMetres: targetWp.DepthMetres,
                                    AltitudeKm: targetWp.AltitudeKm);
                            var leg = ValidateLeg(world, profile, dimensions, segStart, pt, targetWp.SpeedMps, targetDepth, targetAlt, maxSamples: 24);
                            var fromIdx = assembledWaypoints.Count;
                            assembledWaypoints.Add(wp);
                            segments.Add(new(fromIdx, assembledWaypoints.Count - 1, leg.DistanceKm, leg.EffectiveSpeedMps,
                                leg.DurationSeconds, leg.IsValid, leg.Reason, leg.Modifiers));
                            totalDistKm += leg.DistanceKm;
                            totalDurationSec += leg.DurationSeconds;
                            segStart = pt;
                        }
                    }
                }
            }

            currentPos = targetGeo;
            currentDepth = targetDepth;
            currentAlt = targetAlt;
        }

        return new(
            IsValid: true,
            Reason: mode == PlanetaryRouteMode.Auto
                ? $"Auto route ready ({assembledWaypoints.Count} waypoints, {totalDistKm:0.1} km)."
                : $"Manual route validated ({assembledWaypoints.Count} waypoints, {totalDistKm:0.1} km).",
            Mode: mode,
            Waypoints: [.. assembledWaypoints],
            Segments: [.. segments],
            TotalDistanceKm: totalDistKm,
            TotalDurationSeconds: totalDurationSec,
            ExpandedNodes: totalExpanded,
            BudgetExhausted: false);
    }

    /// <summary>
    /// Projects a bounded great-circle ray along a direct heading order to find the exact next environmental barrier
    /// (preventing tunneling across coasts, rivers, cliffs, shoals, or terrain during long clock advances).
    /// </summary>
    public static DirectLookaheadResult ProjectDirectHeadingLookahead(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        PlanetaryDimensions dimensions,
        GeodeticPosition start,
        double headingRadians,
        double orderedSpeedMps,
        double depthMetres,
        double? altitudeKm)
    {
        var radiusKm = PlanetaryGeodesics.MeanRadiusKm(world.Shape, world.Body.RadiusKm);
        var startEval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, dimensions, start, depthMetres, altitudeKm);
        if (!startEval.IsTraversable)
        {
            return new(0, 0, 0, true, start, startEval.Reason, [.. startEval.Modifiers.Select(m => m.Detail)]);
        }

        var clampedSpeed = Math.Clamp(orderedSpeedMps, startEval.EffectiveMinAirspeedMps ?? 0.0, startEval.EffectiveMaxSpeedMps);
        if (clampedSpeed <= 0.05)
        {
            return new(0, 0, 0, false, null, null, [.. startEval.Modifiers.Select(m => m.Detail)]);
        }

        var maxHorizonKm = Math.Min(DirectLookaheadMaxKm, (clampedSpeed * DirectLookaheadMaxHours * 3600.0) / 1000.0);
        maxHorizonKm = Math.Max(2.0, maxHorizonKm);
        const int steps = 48;
        var stepKm = maxHorizonKm / steps;

        var invSpeedSum = 1.0 / clampedSpeed;
        var validSamples = 1;
        var lastValidDistKm = 0.0;
        var lastValidPt = start;
        var modifierDetails = new List<string>(4);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in startEval.Modifiers)
            if (seen.Add(m.Factor)) modifierDetails.Add(m.Detail);

        for (var i = 1; i <= steps; i++)
        {
            var distKm = i * stepKm;
            var pt = PlanetaryGeodesics.DestinationPoint(start, headingRadians, distKm, radiusKm);
            var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, dimensions, pt, depthMetres, altitudeKm);
            if (!eval.IsTraversable)
            {
                // Binary search between lastValidDistKm and distKm to stop cleanly right before the barrier.
                var lo = lastValidDistKm;
                var hi = distKm;
                for (var iter = 0; iter < 6; iter++)
                {
                    var mid = 0.5 * (lo + hi);
                    var probe = PlanetaryGeodesics.DestinationPoint(start, headingRadians, mid, radiusKm);
                    if (PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, dimensions, probe, depthMetres, altitudeKm).IsTraversable)
                        lo = mid;
                    else
                        hi = mid;
                }
                var stopDistKm = Math.Max(0, lo - Math.Min(0.15, stepKm * 0.05));
                var stopPt = PlanetaryGeodesics.DestinationPoint(start, headingRadians, stopDistKm, radiusKm);
                var avgSpeed = validSamples / invSpeedSum;
                var durationSec = (stopDistKm * 1000.0) / Math.Max(0.1, avgSpeed);
                return new(avgSpeed, stopDistKm, durationSec, true, stopPt, eval.Reason, [.. modifierDetails]);
            }

            var localSpeed = Math.Clamp(orderedSpeedMps, eval.EffectiveMinAirspeedMps ?? 0.0, eval.EffectiveMaxSpeedMps);
            invSpeedSum += 1.0 / Math.Max(0.1, localSpeed);
            validSamples++;
            lastValidDistKm = distKm;
            lastValidPt = pt;
            foreach (var m in eval.Modifiers)
                if (modifierDetails.Count < 5 && seen.Add(m.Factor)) modifierDetails.Add(m.Detail);
        }

        var fullAvgSpeed = validSamples / invSpeedSum;
        var fullDuration = (lastValidDistKm * 1000.0) / Math.Max(0.1, fullAvgSpeed);
        return new(fullAvgSpeed, lastValidDistKm, fullDuration, false, null, null, [.. modifierDetails]);
    }

    private readonly record struct AutoSearchResult(bool Found, List<GeodeticPosition> Points, int ExpandedNodes, bool BudgetExhausted, string Reason);

    private static AutoSearchResult FindAutoPath(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        PlanetaryDimensions dimensions,
        GeodeticPosition start,
        GeodeticPosition goal,
        double? orderedSpeedMps,
        double depthMetres,
        double? altitudeKm,
        int maxExpandedNodes,
        CancellationToken cancellationToken)
    {
        var radiusKm = PlanetaryGeodesics.MeanRadiusKm(world.Shape, world.Body.RadiusKm);
        var directDistKm = PlanetaryGeodesics.GreatCircleDistanceKm(start, goal, radiusKm);
        var commandedSpeed = ResolveCommandedSpeed(profile, orderedSpeedMps);
        var maxPossibleSpeed = Math.Max(0.5, Math.Min(profile.MaxSpeedMps * 1.15, commandedSpeed));

        // Build an orthonormal 3D spherical tangent basis centered on the midpoint (pole- and antimeridian-safe).
        var startDir = PlanetaryGeodesics.UnitDirection(start);
        var goalDir = PlanetaryGeodesics.UnitDirection(goal);
        var midSum = startDir + goalDir;
        var midLen = midSum.Length;
        Vector3d origin;
        if (midLen < 1e-6)
        {
            // Near-antipodal: bias midpoint slightly along an orthogonal axis.
            var ortho = Math.Abs(startDir.Z) < 0.9 ? new Vector3d(0, 0, 1) : new Vector3d(1, 0, 0);
            origin = Normalize(Cross(startDir, ortho));
        }
        else
        {
            origin = new(midSum.X / midLen, midSum.Y / midLen, midSum.Z / midLen);
        }

        // X axis points from start toward goal along tangent plane; Y axis is perpendicular on sphere.
        var chord = goalDir - startDir;
        var xRaw = chord - origin * Dot(chord, origin);
        if (xRaw.Length < 1e-9)
            xRaw = Math.Abs(origin.Z) < 0.9 ? Cross(origin, new(0, 0, 1)) : Cross(origin, new(1, 0, 0));
        var axisX = Normalize(xRaw);
        var axisY = Normalize(Cross(origin, axisX));

        // Adaptive step size keeps the search bounded and responsive on any planet size.
        var stepKm = Math.Clamp(directDistKm / 24.0, 1.5, Math.Max(12.0, radiusKm * 0.045));
        var stepRad = stepKm / radiusKm;

        var startCoord = ProjectToGrid(startDir);
        var goalCoord = ProjectToGrid(goalDir);
        var maxGridRadius = Math.Max(36, (int)Math.Ceiling(directDistKm / stepKm) + 22);

        var open = new PriorityQueue<(int X, int Y), double>();
        var gScore = new Dictionary<(int X, int Y), double>(512) { [startCoord] = 0.0 };
        var cameFrom = new Dictionary<(int X, int Y), (int X, int Y)>(512);
        var evalCache = new Dictionary<(int X, int Y), (bool Valid, double Speed, GeodeticPosition Geo)>(512);

        open.Enqueue(startCoord, directDistKm * 1000.0 / maxPossibleSpeed);
        var expanded = 0;
        var found = false;
        (int X, int Y) bestReachNode = startCoord;
        var bestReachDist = directDistKm;

        ReadOnlySpan<(int Dx, int Dy, double DistFactor)> dirs =
        [
            (1, 0, 1.0), (-1, 0, 1.0), (0, 1, 1.0), (0, -1, 1.0),
            (1, 1, 1.41421356), (1, -1, 1.41421356), (-1, 1, 1.41421356), (-1, -1, 1.41421356),
        ];

        while (open.TryDequeue(out var current, out _))
        {
            if ((expanded & 63) == 0)
                cancellationToken.ThrowIfCancellationRequested();

            if (current == goalCoord)
            {
                found = true;
                break;
            }
            if (++expanded > maxExpandedNodes)
                break;

            var curG = gScore[current];
            var curGeo = current == startCoord ? start : GridToGeodetic(current);

            // Early direct connect when within 1.6 grid steps of the exact goal.
            var distToGoal = PlanetaryGeodesics.GreatCircleDistanceKm(curGeo, goal, radiusKm);
            if (distToGoal < bestReachDist)
            {
                bestReachDist = distToGoal;
                bestReachNode = current;
            }
            if (distToGoal <= stepKm * 1.65)
            {
                var finalCheck = ValidateLeg(world, profile, dimensions, curGeo, goal, orderedSpeedMps, depthMetres, altitudeKm, maxSamples: 8);
                if (finalCheck.IsValid)
                {
                    cameFrom[goalCoord] = current;
                    found = true;
                    break;
                }
            }

            for (var k = 0; k < dirs.Length; k++)
            {
                var next = (X: current.X + dirs[k].Dx, Y: current.Y + dirs[k].Dy);
                if (Math.Abs(next.X) > maxGridRadius || Math.Abs(next.Y) > maxGridRadius)
                    continue;

                if (!evalCache.TryGetValue(next, out var cellEval))
                {
                    var geo = next == goalCoord ? goal : GridToGeodetic(next);
                    var ev = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, dimensions, geo, depthMetres, altitudeKm);
                    var spd = ev.IsTraversable
                        ? Math.Clamp(commandedSpeed, ev.EffectiveMinAirspeedMps ?? 0.0, ev.EffectiveMaxSpeedMps)
                        : 0.0;
                    cellEval = (ev.IsTraversable && spd > 0.1, spd, geo);
                    evalCache[next] = cellEval;
                }
                if (!cellEval.Valid) continue;

                // Midpoint barrier check prevents diagonal corner-cutting across thin rivers or narrow peninsulas.
                var midGeo = PlanetaryGeodesics.Interpolate(curGeo, cellEval.Geo, 0.5, altitudeKm);
                var midEval = PlanetaryEnvironmentalMobility.EvaluateAt(world, profile, dimensions, midGeo, depthMetres, altitudeKm, includeSlope: false);
                if (!midEval.IsTraversable) continue;

                var stepDistM = stepKm * dirs[k].DistFactor * 1000.0;
                var segSpeed = Math.Min(cellEval.Speed, Math.Clamp(commandedSpeed, midEval.EffectiveMinAirspeedMps ?? 0.0, midEval.EffectiveMaxSpeedMps));
                var tentativeG = curG + stepDistM / Math.Max(0.2, segSpeed);

                if (!gScore.TryGetValue(next, out var existingG) || tentativeG < existingG)
                {
                    gScore[next] = tentativeG;
                    cameFrom[next] = current;
                    var h = PlanetaryGeodesics.GreatCircleDistanceKm(cellEval.Geo, goal, radiusKm) * 1000.0 / maxPossibleSpeed;
                    open.Enqueue(next, tentativeG + h * 1.05);
                }
            }
        }

        if (!found)
        {
            var exhausted = expanded > maxExpandedNodes;
            var msg = exhausted
                ? $"No traversable route found within bounded search budget ({maxExpandedNodes} nodes; closest approach {bestReachDist:0.1} km from goal)."
                : $"No traversable path exists around the intervening terrain/medium barrier (closest reachable point {bestReachDist:0.1} km from goal).";
            return new(false, [], expanded, exhausted, msg);
        }

        // Reconstruct raw path from start to goal.
        var raw = new List<GeodeticPosition>();
        var cursor = goalCoord;
        while (cursor != startCoord)
        {
            raw.Add(cursor == goalCoord ? goal : GridToGeodetic(cursor));
            if (!cameFrom.TryGetValue(cursor, out cursor)) break;
        }
        raw.Reverse();

        // Line-of-sight string-pulling: eliminate redundant grid stair-steps while strictly verifying every shortcut leg.
        var smoothed = new List<GeodeticPosition>(raw.Count);
        var anchor = start;
        var idx = 0;
        while (idx < raw.Count)
        {
            var farthest = idx;
            for (var probe = Math.Min(raw.Count - 1, idx + 8); probe > idx; probe--)
            {
                var check = ValidateLeg(world, profile, dimensions, anchor, raw[probe], orderedSpeedMps, depthMetres, altitudeKm, maxSamples: 20);
                if (check.IsValid)
                {
                    farthest = probe;
                    break;
                }
            }
            smoothed.Add(raw[farthest]);
            anchor = raw[farthest];
            idx = farthest + 1;
        }

        return new(true, smoothed, expanded, false, "Auto route found.");

        (int X, int Y) ProjectToGrid(Vector3d dir)
        {
            // Gnomonic/tangent projection near midpoint; falls back cleanly to angular scaling on huge arcs.
            var denom = Math.Max(0.25, Dot(dir, origin));
            var tx = Dot(dir, axisX) / denom;
            var ty = Dot(dir, axisY) / denom;
            return ((int)Math.Round(tx / stepRad), (int)Math.Round(ty / stepRad));
        }

        GeodeticPosition GridToGeodetic((int X, int Y) cell)
        {
            var tx = cell.X * stepRad;
            var ty = cell.Y * stepRad;
            var vec = origin + axisX * tx + axisY * ty;
            return PlanetaryGeodesics.FromUnitDirection(vec, altitudeKm ?? 0.0);
        }
    }

    private static double ResolveCommandedSpeed(PlanetaryMobilityProfile profile, double? orderedSpeedMps) =>
        orderedSpeedMps is { } s && double.IsFinite(s) && s > 0
            ? Math.Clamp(s, profile.MinAirspeedMps, profile.MaxSpeedMps)
            : (profile.CruiseSpeedMps > 0 ? profile.CruiseSpeedMps : profile.MaxSpeedMps);

    private static PlanetaryRoutePlan InvalidPlan(PlanetaryRouteMode mode, IReadOnlyList<PlanetaryWaypoint> waypoints, string reason) =>
        new(false, reason, mode, [.. waypoints], [], 0, 0);

    private static double Dot(Vector3d a, Vector3d b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    private static Vector3d Cross(Vector3d a, Vector3d b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    private static Vector3d Normalize(Vector3d v)
    {
        var len = v.Length;
        return len > 1e-12 ? new(v.X / len, v.Y / len, v.Z / len) : new(1, 0, 0);
    }
}
