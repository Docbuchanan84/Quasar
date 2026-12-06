using System.Collections.Immutable;

namespace Quasar.Simulation;

/// <summary>Physical fluid medium properties used for surface ship and submarine mobility calculations.</summary>
public readonly record struct PlanetaryFluidProperties(
    PlanetaryLiquid Liquid,
    double DensityKgPerM3,
    double ViscosityProxy,
    double SpeedDragFactor,
    string Summary);

/// <summary>One inspectable environmental modifier affecting speed, traversal cost, or operating envelope.</summary>
public sealed record PlanetaryMobilityModifier(
    string Factor,
    double Multiplier,
    string Detail);

/// <summary>Deterministic, world-agnostic environmental mobility evaluation at a point on a celestial body.</summary>
public sealed record PlanetaryMobilityEvaluation(
    bool IsTraversable,
    double EffectiveMaxSpeedMps,
    double SpeedMultiplier,
    double TraversalCostFactor,
    double? SurfaceElevationMetres,
    double? LiquidSurfaceMetres,
    double? LiquidDepthMetres,
    double? GroundClearanceMetres,
    double? LocalGravityMps2,
    double? LocalAtmosphereDensityKgPerM3,
    double? EffectiveMinAirspeedMps,
    double? DynamicCeilingKm,
    double? SlopeDegrees,
    PlanetaryWaterCoverage WaterCoverage,
    PlanetaryLiquid? Liquid,
    string? BiomeId,
    string? BiomeName,
    string Reason,
    ImmutableArray<PlanetaryMobilityModifier> Modifiers);

/// <summary>
/// Evaluates world-agnostic ground, naval, submarine, and atmospheric mobility directly from
/// authoritative planetary geography, hydrology, biome, atmosphere, and physical gravity providers.
/// </summary>
public static class PlanetaryEnvironmentalMobility
{
    private const double StandardGravityMps2 = 9.80665;

    public static PlanetaryFluidProperties GetFluidProperties(PlanetaryLiquid liquid) => liquid switch
    {
        PlanetaryLiquid.Brine => new(liquid, 1180.0, 1.35, 0.94, "Dense hypersaline brine (+18% density, higher hull drag)."),
        PlanetaryLiquid.Methane => new(liquid, 423.0, 0.30, 1.06, "Low-density cryogenic liquid methane (423 kg/m³, lower drag, deeper draft margin)."),
        PlanetaryLiquid.Ethane => new(liquid, 545.0, 0.45, 1.03, "Cryogenic liquid ethane (545 kg/m³, moderate drag)."),
        _ => new(PlanetaryLiquid.Water, 1000.0, 1.00, 1.00, "Standard liquid water (1000 kg/m³)."),
    };

    public static double EstimateSurfaceGravityMps2(PlanetaryGeography.PlanetaryWorld world, out bool isFallback)
    {
        var gm = world.Body.GravitationalParameterKm3PerSecond2;
        var rKm = world.Shape?.EquatorialRadiusKm ?? world.Body.RadiusKm;
        if (gm > 0 && rKm > 0 && double.IsFinite(gm) && double.IsFinite(rKm))
        {
            isFallback = false;
            return (gm / (rKm * rKm)) * 1000.0;
        }
        isFallback = true;
        return StandardGravityMps2;
    }

    /// <summary>Fast local slope estimate in degrees using orthogonal surface samples (~2 microseconds).</summary>
    public static double? EstimateSlopeDegrees(PlanetaryGeography.PlanetaryWorld world, GeodeticPosition normalizedLocation, double? centerHeightKm)
    {
        if (centerHeightKm is not { } h0 || world.Shape is not { } shape)
            return null;
        var radiusKm = Math.Max(1.0, shape.EquatorialRadiusKm);
        var spacingKm = Math.Clamp(world.SlopeSpacingKm, 0.25, 2.0);
        var dLat = spacingKm / radiusKm;
        var cosLat = Math.Max(0.05, Math.Cos(normalizedLocation.LatitudeRadians));
        var dLon = dLat / cosLat;

        var north = PlanetaryCoordinates.Normalize(new(normalizedLocation.LatitudeRadians + dLat, normalizedLocation.LongitudeRadians, 0));
        var east = PlanetaryCoordinates.Normalize(new(normalizedLocation.LatitudeRadians, normalizedLocation.LongitudeRadians + dLon, 0));
        var hN = world.SampleSurface(north).EllipsoidHeightKm;
        var hE = world.SampleSurface(east).EllipsoidHeightKm;
        if (hN is null || hE is null)
            return null;

        var gradN = (hN.Value - h0) / spacingKm;
        var gradE = (hE.Value - h0) / spacingKm;
        return double.RadiansToDegrees(Math.Atan(double.Hypot(gradN, gradE)));
    }

    public static PlanetaryMobilityEvaluation EvaluateAt(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        PlanetaryDimensions dimensions,
        GeodeticPosition location,
        double depthMetres = 0,
        double? altitudeKm = null,
        bool includeSlope = true)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(dimensions);

        var normalized = PlanetaryCoordinates.Normalize(location);
        var gravity = EstimateSurfaceGravityMps2(world, out var gravityFallback);
        var modifiers = ImmutableArray.CreateBuilder<PlanetaryMobilityModifier>();

        if (gravityFallback)
            modifiers.Add(new("Gravity", 1.0, "Body GM unavailable; using nominal 9.81 m/s² fallback."));

        var shapeKind = world.Shape?.Kind;
        var hasSolid = shapeKind == ReferenceSurfaceKind.SolidSurface && world.Describe().HasTerrain;
        var surface = hasSolid
            ? world.SampleSurface(normalized with { HeightKm = 0 })
            : new GeographySurface(null, null, GeographyEvidence.NotApplicable, null);
        var water = world.SampleWater(normalized with { HeightKm = 0 }, surface);
        var atmoSampleLocation = profile.Domain == PlanetaryPlacementDomain.Atmospheric
            ? normalized with { HeightKm = altitudeKm ?? normalized.HeightKm }
            : normalized with { HeightKm = Math.Max(0, surface.EllipsoidHeightKm ?? 0) };
        var atmo = world.SampleAtmosphere(atmoSampleLocation, surface);
        var biome = PlanetaryBiomeClassifier.Default.Classify(world.Body, normalized with { HeightKm = 0 }, surface, water, atmo, world.Seed);

        var surfaceElevM = surface.NamedElevationKm is { } ne ? ne * 1000.0
            : surface.EllipsoidHeightKm is { } eh ? eh * 1000.0 : (double?)null;
        var liquidSurfM = water.LiquidSurfaceHeightKm is { } ls ? ls * 1000.0 : (double?)null;
        var liquidDepthM = water.LiquidDepthKm is { } ld ? ld * 1000.0 : (double?)null;

        return profile.Domain switch
        {
            PlanetaryPlacementDomain.LandSurface => EvaluateGround(world, profile, normalized, surface, water, biome, gravity, surfaceElevM, liquidSurfM, liquidDepthM, includeSlope, modifiers),
            PlanetaryPlacementDomain.SubterraneanLand => EvaluateSubterranean(profile, surface, water, biome, gravity, surfaceElevM, liquidSurfM, liquidDepthM, modifiers),
            PlanetaryPlacementDomain.OceanSurface => EvaluateNavalSurface(profile, water, biome, gravity, surfaceElevM, liquidSurfM, liquidDepthM, modifiers),
            PlanetaryPlacementDomain.SubmergedLiquid => EvaluateSubmarine(profile, dimensions, water, biome, gravity, depthMetres, surfaceElevM, liquidSurfM, liquidDepthM, modifiers),
            PlanetaryPlacementDomain.Atmospheric => EvaluateAtmospheric(world, profile, normalized, surface, water, atmo, biome, gravity, altitudeKm ?? normalized.HeightKm, surfaceElevM, liquidSurfM, liquidDepthM, modifiers),
            _ => Blocked("Unsupported operational domain.", gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers),
        };
    }

    private static PlanetaryMobilityEvaluation EvaluateGround(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        GeodeticPosition normalized,
        GeographySurface surface,
        PlanetaryWaterSample water,
        PlanetaryBiomeSample? biome,
        double gravity,
        double? surfaceElevM,
        double? liquidSurfM,
        double? liquidDepthM,
        bool includeSlope,
        ImmutableArray<PlanetaryMobilityModifier>.Builder modifiers)
    {
        if (surface.EllipsoidHeightKm is not { } groundKm)
            return Blocked("Solid terrain elevation is unavailable here.", gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);

        if (water.Coverage == PlanetaryWaterCoverage.River && !profile.CanCrossRivers)
        {
            return Blocked("Impassable unbridged river channel (crossing/bridging equipment required).",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }
        if (water.Coverage is not (PlanetaryWaterCoverage.Dry or PlanetaryWaterCoverage.GroundedIce)
            && !(water.Coverage == PlanetaryWaterCoverage.River && profile.CanCrossRivers))
        {
            var found = water.Liquid is { } liq ? $"{water.Coverage} ({liq})" : water.Coverage.ToString();
            return Blocked($"Ground mobility requires solid land (terrain is {found}).",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }

        var speedMult = 1.0;

        // 1. Biome & surface footing cost
        var (biomeFactor, biomeNote) = BiomeGroundFactor(biome?.BiomeId, water.Coverage);
        speedMult *= biomeFactor;
        modifiers.Add(new("Terrain/Biome", biomeFactor, biomeNote));

        // 2. Slope limit & grade degradation
        double? slopeDeg = includeSlope ? EstimateSlopeDegrees(world, normalized, groundKm) : null;
        if (slopeDeg is { } slope)
        {
            if (slope > profile.MaxSlopeDegrees)
            {
                return Blocked($"Terrain slope ({slope:0.0}°) exceeds {profile.ProfileName} limit ({profile.MaxSlopeDegrees:0.0}°).",
                    gravity, null, null, null, slope, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
            }
            var slopeRatio = slope / Math.Max(1.0, profile.MaxSlopeDegrees);
            var slopeFactor = Math.Clamp(1.0 - 0.58 * slopeRatio * slopeRatio, 0.35, 1.0);
            speedMult *= slopeFactor;
            if (slope >= 2.0)
                modifiers.Add(new("Slope", slopeFactor, $"{slope:0.1}° grade ({slopeFactor * 100:0}% speed)."));
        }

        // 3. Planetary gravity traction / rolling-resistance modifier
        var gRatio = gravity / StandardGravityMps2;
        double gravFactor;
        string gravDetail;
        if (gRatio < 0.65)
        {
            // Low gravity reduces normal force and traction/braking stability.
            gravFactor = Math.Clamp(0.58 + 0.64 * gRatio, 0.55, 1.0);
            gravDetail = $"Low surface gravity ({gravity:0.2} m/s², {gRatio:0.2}g) reduces traction/braking authority.";
        }
        else if (gRatio > 1.35)
        {
            // High gravity increases drivetrain load and rolling resistance.
            gravFactor = Math.Clamp(1.0 / Math.Pow(gRatio / 1.2, 0.35), 0.60, 1.0);
            gravDetail = $"High surface gravity ({gravity:0.2} m/s², {gRatio:0.2}g) increases drivetrain load.";
        }
        else
        {
            gravFactor = 1.0;
            gravDetail = $"Nominal surface gravity ({gravity:0.2} m/s², {gRatio:0.2}g).";
        }
        speedMult *= gravFactor;
        if (Math.Abs(gravFactor - 1.0) >= 0.02)
            modifiers.Add(new("Gravity", gravFactor, gravDetail));

        if (water.Coverage == PlanetaryWaterCoverage.River && profile.CanCrossRivers)
        {
            speedMult *= 0.45;
            modifiers.Add(new("River Fording", 0.45, "Amphibious/fording river crossing penalty."));
        }

        speedMult = Math.Clamp(speedMult, 0.18, 1.05);
        var effectiveMax = profile.MaxSpeedMps * speedMult;
        var cost = 1.0 / Math.Max(0.15, speedMult);
        var reason = biome is not null
            ? $"Traversable {biome.Name} ({speedMult * 100:0}% mobility, max {effectiveMax:0.1} m/s)."
            : $"Traversable land ({speedMult * 100:0}% mobility, max {effectiveMax:0.1} m/s).";

        return new(
            IsTraversable: true,
            EffectiveMaxSpeedMps: effectiveMax,
            SpeedMultiplier: speedMult,
            TraversalCostFactor: cost,
            SurfaceElevationMetres: surfaceElevM,
            LiquidSurfaceMetres: liquidSurfM,
            LiquidDepthMetres: liquidDepthM,
            GroundClearanceMetres: 0,
            LocalGravityMps2: gravity,
            LocalAtmosphereDensityKgPerM3: null,
            EffectiveMinAirspeedMps: null,
            DynamicCeilingKm: null,
            SlopeDegrees: slopeDeg,
            WaterCoverage: water.Coverage,
            Liquid: water.Liquid,
            BiomeId: biome?.BiomeId,
            BiomeName: biome?.Name,
            Reason: reason,
            Modifiers: modifiers.ToImmutable());
    }

    private static PlanetaryMobilityEvaluation EvaluateSubterranean(
        PlanetaryMobilityProfile profile,
        GeographySurface surface,
        PlanetaryWaterSample water,
        PlanetaryBiomeSample? biome,
        double gravity,
        double? surfaceElevM,
        double? liquidSurfM,
        double? liquidDepthM,
        ImmutableArray<PlanetaryMobilityModifier>.Builder modifiers)
    {
        if (surface.EllipsoidHeightKm is null || water.Coverage is not (PlanetaryWaterCoverage.Dry or PlanetaryWaterCoverage.GroundedIce))
            return Blocked($"Subterranean facility requires solid land (selected point is {water.Coverage}).",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);

        return new(true, 0, 1.0, 1.0, surfaceElevM, liquidSurfM, liquidDepthM, 0, gravity, null, null, null, null,
            water.Coverage, water.Liquid, biome?.BiomeId, biome?.Name, "Stationary subterranean installation.", modifiers.ToImmutable());
    }

    private static PlanetaryMobilityEvaluation EvaluateNavalSurface(
        PlanetaryMobilityProfile profile,
        PlanetaryWaterSample water,
        PlanetaryBiomeSample? biome,
        double gravity,
        double? surfaceElevM,
        double? liquidSurfM,
        double? liquidDepthM,
        ImmutableArray<PlanetaryMobilityModifier>.Builder modifiers)
    {
        if (water.Coverage is not (PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid))
        {
            return Blocked($"Surface vessels require open liquid (encountered {water.Coverage}).",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }
        if (water.Liquid is not { } liquid || (!profile.EligibleLiquids.IsDefaultOrEmpty && !profile.EligibleLiquids.Contains(liquid)))
        {
            var allowed = profile.EligibleLiquids.IsDefaultOrEmpty ? "none" : string.Join(", ", profile.EligibleLiquids);
            return Blocked($"Vessel propulsion/hull is incompatible with {water.Liquid?.ToString() ?? "unknown fluid"} (eligible: {allowed}).",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }

        var fluid = GetFluidProperties(liquid);
        // Buoyancy draft scales inversely with fluid density relative to water (lighter hydrocarbons increase hull draft).
        var effectiveDraftM = profile.MinDraftMetres * Math.Clamp(1000.0 / fluid.DensityKgPerM3, 0.85, 2.4);
        var safeClearanceM = effectiveDraftM + 2.0;

        if (liquidDepthM is not { } depthM)
        {
            return Blocked("Bathymetry depth is unresolved here; surface vessels cannot confirm safe under-keel clearance.",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }
        if (depthM < safeClearanceM)
        {
            return Blocked($"Too shallow ({depthM:0.0} m) for {effectiveDraftM:0.1} m draft in {liquid} (needs ≥ {safeClearanceM:0.1} m).",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }

        var speedMult = fluid.SpeedDragFactor;
        modifiers.Add(new("Fluid Medium", fluid.SpeedDragFactor, fluid.Summary));

        // Shallow-water squat penalty when depth < 3x effective draft.
        if (depthM < effectiveDraftM * 3.0)
        {
            var shallowFactor = Math.Clamp(0.65 + 0.35 * ((depthM - effectiveDraftM) / (2.0 * effectiveDraftM)), 0.65, 1.0);
            speedMult *= shallowFactor;
            modifiers.Add(new("Shoaling Clearance", shallowFactor, $"Restricted under-keel depth ({depthM:0} m vs {effectiveDraftM:0.1} m draft)."));
        }

        var effectiveMax = profile.MaxSpeedMps * speedMult;
        return new(
            IsTraversable: true,
            EffectiveMaxSpeedMps: effectiveMax,
            SpeedMultiplier: speedMult,
            TraversalCostFactor: 1.0 / Math.Max(0.2, speedMult),
            SurfaceElevationMetres: surfaceElevM,
            LiquidSurfaceMetres: liquidSurfM,
            LiquidDepthMetres: depthM,
            GroundClearanceMetres: depthM - effectiveDraftM,
            LocalGravityMps2: gravity,
            LocalAtmosphereDensityKgPerM3: null,
            EffectiveMinAirspeedMps: null,
            DynamicCeilingKm: null,
            SlopeDegrees: null,
            WaterCoverage: water.Coverage,
            Liquid: liquid,
            BiomeId: biome?.BiomeId,
            BiomeName: biome?.Name,
            Reason: $"Navigable {liquid} surface ({depthM:0} m depth, max {effectiveMax:0.1} m/s).",
            Modifiers: modifiers.ToImmutable());
    }

    private static PlanetaryMobilityEvaluation EvaluateSubmarine(
        PlanetaryMobilityProfile profile,
        PlanetaryDimensions dimensions,
        PlanetaryWaterSample water,
        PlanetaryBiomeSample? biome,
        double gravity,
        double depthMetres,
        double? surfaceElevM,
        double? liquidSurfM,
        double? liquidDepthM,
        ImmutableArray<PlanetaryMobilityModifier>.Builder modifiers)
    {
        if (water.Coverage is not (PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid))
        {
            return Blocked($"Submarines require liquid ocean or basin (encountered {water.Coverage}).",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }
        if (water.Liquid is not { } liquid || (!profile.EligibleLiquids.IsDefaultOrEmpty && !profile.EligibleLiquids.Contains(liquid)))
        {
            var allowed = profile.EligibleLiquids.IsDefaultOrEmpty ? "none" : string.Join(", ", profile.EligibleLiquids);
            return Blocked($"Submarine is incompatible with {water.Liquid?.ToString() ?? "unknown fluid"} (eligible: {allowed}).",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }
        if (depthMetres < profile.MinDepthMetres || depthMetres > profile.MaxDepthMetres)
        {
            return Blocked($"Commanded depth ({depthMetres:0} m) is outside operating envelope [{profile.MinDepthMetres:0}–{profile.MaxDepthMetres:0} m].",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }
        if (liquidDepthM is not { } colDepthM)
        {
            return Blocked("Unresolved bathymetry: submarine cannot verify seabed clearance.",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }

        var fluid = GetFluidProperties(liquid);
        // Hydrostatic pressure scales with rho * g * depth; adjust effective crush depth on high-g or high-density worlds!
        var pressureRatio = (fluid.DensityKgPerM3 / 1000.0) * (gravity / StandardGravityMps2);
        var effectiveMaxDepthM = profile.MaxDepthMetres / Math.Max(0.25, pressureRatio);
        if (depthMetres > effectiveMaxDepthM)
        {
            return Blocked($"Hydrostatic pressure at {depthMetres:0} m in {liquid} ({gravity:0.2} m/s²) exceeds hull limit ({effectiveMaxDepthM:0} m).",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, colDepthM, water, biome, modifiers);
        }

        var requiredWaterDepthM = depthMetres + dimensions.HeightMetres * 0.5 + 4.0;
        if (colDepthM < requiredWaterDepthM)
        {
            return Blocked($"Seabed at {colDepthM:0} m leaves insufficient clearance for {depthMetres:0} m operating depth (needs ≥ {requiredWaterDepthM:0} m).",
                gravity, null, null, null, null, surfaceElevM, liquidSurfM, colDepthM, water, biome, modifiers);
        }

        var speedMult = fluid.SpeedDragFactor;
        modifiers.Add(new("Fluid Medium", fluid.SpeedDragFactor, fluid.Summary));
        if (Math.Abs(pressureRatio - 1.0) >= 0.08)
            modifiers.Add(new("Hydrostatic Envelope", 1.0, $"Effective crush depth {effectiveMaxDepthM:0} m at {pressureRatio:0.2}× Earth pressure gradient."));

        var effectiveMax = profile.MaxSpeedMps * speedMult;
        var clearanceM = colDepthM - (depthMetres + dimensions.HeightMetres * 0.5);
        return new(
            IsTraversable: true,
            EffectiveMaxSpeedMps: effectiveMax,
            SpeedMultiplier: speedMult,
            TraversalCostFactor: 1.0 / Math.Max(0.2, speedMult),
            SurfaceElevationMetres: surfaceElevM,
            LiquidSurfaceMetres: liquidSurfM,
            LiquidDepthMetres: colDepthM,
            GroundClearanceMetres: clearanceM,
            LocalGravityMps2: gravity,
            LocalAtmosphereDensityKgPerM3: null,
            EffectiveMinAirspeedMps: null,
            DynamicCeilingKm: null,
            SlopeDegrees: null,
            WaterCoverage: water.Coverage,
            Liquid: liquid,
            BiomeId: biome?.BiomeId,
            BiomeName: biome?.Name,
            Reason: $"Navigable submerged {liquid} at {depthMetres:0} m ({clearanceM:0} m seabed clearance, max {effectiveMax:0.1} m/s).",
            Modifiers: modifiers.ToImmutable());
    }

    private static PlanetaryMobilityEvaluation EvaluateAtmospheric(
        PlanetaryGeography.PlanetaryWorld world,
        PlanetaryMobilityProfile profile,
        GeodeticPosition normalized,
        GeographySurface surface,
        PlanetaryWaterSample water,
        PlanetaryAtmosphereSample atmo,
        PlanetaryBiomeSample? biome,
        double gravity,
        double altitudeKm,
        double? surfaceElevM,
        double? liquidSurfM,
        double? liquidDepthM,
        ImmutableArray<PlanetaryMobilityModifier>.Builder modifiers)
    {
        if (atmo.Evidence is GeographyEvidence.NotApplicable or GeographyEvidence.Unavailable || atmo.DensityKgPerCubicMetre is not { } density || density <= 0)
        {
            return Blocked($"Atmospheric flight unavailable: {atmo.Qualification ?? "no collisional atmosphere at this altitude."}",
                gravity, 0, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }

        // Ground or liquid surface reference for AGL clearance on solid bodies (gas giants use pressure-level range).
        double? aglMetres = null;
        if (surface.EllipsoidHeightKm is { } groundKm)
        {
            var obstacleTopKm = water.LiquidSurfaceHeightKm is { } liqKm ? Math.Max(groundKm, liqKm) : groundKm;
            aglMetres = (altitudeKm - obstacleTopKm) * 1000.0;
            if (aglMetres < profile.MinAglMetres)
            {
                return Blocked($"Terrain/surface clearance ({aglMetres:0} m AGL) is below minimum safe altitude ({profile.MinAglMetres:0} m AGL).",
                    gravity, density, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
            }
        }
        else if (atmo.MinimumHeightKm is { } minH && atmo.MaximumHeightKm is { } maxH)
        {
            if (altitudeKm < minH || altitudeKm > maxH)
            {
                return Blocked($"Altitude ({altitudeKm:0.2} km) is outside supported atmospheric column [{minH:0.1}–{maxH:0.1} km].",
                    gravity, density, null, maxH, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
            }
        }

        if (altitudeKm > profile.MaxAltitudeKm)
        {
            return Blocked($"Altitude ({altitudeKm:0.2} km) exceeds airframe ceiling ({profile.MaxAltitudeKm:0.1} km).",
                gravity, density, null, profile.MaxAltitudeKm, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }

        // Lift scales with rho * v^2 against weight m * g.
        // Effective minimum airspeed scales as sqrt((g/g0) / (rho/rho_ref)).
        var gRatio = Math.Max(0.05, gravity / StandardGravityMps2);
        var refDensity = Math.Max(0.005, profile.ReferenceAtmosphereDensityKgPerM3);
        var densityRatio = density / refDensity;

        // Effective minimum density needed to sustain lift scales proportionally with local gravity.
        var effectiveMinDensity = profile.MinAtmosphereDensityKgPerM3 * Math.Sqrt(gRatio);
        if (density < effectiveMinDensity)
        {
            return Blocked(
                $"Atmosphere too thin ({density:0.000} kg/m³ at {altitudeKm:0.1} km, {gravity:0.2} m/s²) for {profile.ProfileName} (needs ≥ {effectiveMinDensity:0.000} kg/m³).",
                gravity, density, null, null, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }

        // Estimate dynamic service ceiling using local scale height from two atmosphere samples.
        var dynamicCeilingKm = EstimateDynamicCeilingKm(world, normalized, surface, profile, effectiveMinDensity, altitudeKm, density);

        // Speed performance: thinner air reduces parasitic drag slightly (up to +12% TAS) while very dense air increases drag;
        // fixed-wing stall speed rises sharply as density drops or gravity rises.
        var dragFactor = Math.Clamp(Math.Pow(1.0 / Math.Max(0.08, densityRatio), 0.14), 0.58, 1.15);
        var effectiveMax = profile.MaxSpeedMps * dragFactor;
        var effectiveMinAirspeed = profile.CanHover
            ? 0.0
            : profile.MinAirspeedMps * Math.Sqrt(gRatio / Math.Max(0.02, densityRatio));

        if (!profile.CanHover && effectiveMinAirspeed >= effectiveMax * 0.96)
        {
            return Blocked(
                $"Flight envelope collapsed: stall speed ({effectiveMinAirspeed:0} m/s) meets max airspeed ({effectiveMax:0} m/s) in {density:0.000} kg/m³ atmosphere at {gravity:0.2} m/s².",
                gravity, density, effectiveMinAirspeed, dynamicCeilingKm, null, surfaceElevM, liquidSurfM, liquidDepthM, water, biome, modifiers);
        }

        modifiers.Add(new("Atmospheric Density", dragFactor,
            $"ρ = {density:0.000} kg/m³ ({densityRatio:0.2}× ref); max {effectiveMax:0} m/s"
            + (profile.CanHover ? ", hover feasible." : $", min airspeed {effectiveMinAirspeed:0} m/s.")));
        if (Math.Abs(gRatio - 1.0) >= 0.08)
            modifiers.Add(new("Gravity Lift Load", 1.0, $"Gravity {gravity:0.2} m/s² ({gRatio:0.2}g) shifts lift/stall requirement."));
        if (aglMetres is { } agl)
            modifiers.Add(new("Terrain Clearance", 1.0, $"{agl:0} m AGL (min {profile.MinAglMetres:0} m)."));

        var reason = aglMetres is { } aglOk
            ? $"Valid flight envelope ({altitudeKm:0.2} km datum, {aglOk:0} m AGL, ρ={density:0.000} kg/m³, ceiling ~{dynamicCeilingKm:0.1} km)."
            : $"Valid atmospheric envelope ({altitudeKm:0.2} km, ρ={density:0.000} kg/m³, ceiling ~{dynamicCeilingKm:0.1} km).";

        return new(
            IsTraversable: true,
            EffectiveMaxSpeedMps: effectiveMax,
            SpeedMultiplier: dragFactor,
            TraversalCostFactor: 1.0 / Math.Max(0.3, dragFactor),
            SurfaceElevationMetres: surfaceElevM,
            LiquidSurfaceMetres: liquidSurfM,
            LiquidDepthMetres: liquidDepthM,
            GroundClearanceMetres: aglMetres,
            LocalGravityMps2: gravity,
            LocalAtmosphereDensityKgPerM3: density,
            EffectiveMinAirspeedMps: effectiveMinAirspeed,
            DynamicCeilingKm: dynamicCeilingKm,
            SlopeDegrees: null,
            WaterCoverage: water.Coverage,
            Liquid: water.Liquid,
            BiomeId: biome?.BiomeId,
            BiomeName: biome?.Name,
            Reason: reason,
            Modifiers: modifiers.ToImmutable());
    }

    private static double EstimateDynamicCeilingKm(
        PlanetaryGeography.PlanetaryWorld world,
        GeodeticPosition normalized,
        GeographySurface surface,
        PlanetaryMobilityProfile profile,
        double minDensity,
        double currentAltKm,
        double currentDensity)
    {
        var probeAlt = currentAltKm + 2.0;
        var upper = world.SampleAtmosphere(normalized with { HeightKm = probeAlt }, surface);
        if (upper.DensityKgPerCubicMetre is { } upperDensity && upperDensity > 0 && upperDensity < currentDensity)
        {
            var scaleHeightKm = 2.0 / Math.Log(currentDensity / upperDensity);
            var ceiling = currentAltKm + scaleHeightKm * Math.Log(currentDensity / Math.Max(1e-6, minDensity));
            return Math.Clamp(ceiling, currentAltKm, profile.MaxAltitudeKm);
        }
        return profile.MaxAltitudeKm;
    }

    private static (double Factor, string Note) BiomeGroundFactor(string? biomeId, PlanetaryWaterCoverage coverage)
    {
        if (coverage == PlanetaryWaterCoverage.GroundedIce)
            return (0.62, "Glaciated ice surface reduces tracked/wheeled speed (62%).");

        return biomeId switch
        {
            "temperate-grassland" => (1.00, "Open grassland (100% nominal speed)."),
            "savanna" => (0.95, "Savanna plains (95% speed)."),
            "hot-desert" or "cold-desert" or "dusty-lowlands" => (0.82, "Loose sand/dusty desert reduces traction (82%)."),
            "regolith-barrens" or "arid-barrens" => (0.78, "Unconsolidated rocky regolith (78%)."),
            "temperate-forest" or "boreal-forest" => (0.64, "Dense forest restricts armored maneuver (64%)."),
            "tropical-rainforest" => (0.48, "Dense jungle canopy & soft ground (48%)."),
            "wetland-basin" => (0.45, "Soft wetland marshland slows heavy vehicles (45%)."),
            "tundra" => (0.72, "Permafrost tundra (72%)."),
            "polar-ice-sheet" or "cryo-ice-plains" => (0.62, "Ice plains reduce traction (62%)."),
            "tectonic-ice-ridges" or "alpine-mountain" => (0.46, "Rugged alpine/ridge terrain (46%)."),
            "volcanic-highlands" or "volcanic-basalt" or "cratered-highlands" => (0.58, "Rough volcanic/cratered bedrock (58%)."),
            "lava-plains" => (0.38, "Fractured volcanic flow crust (38%)."),
            _ => (0.88, "General solid terrain (88%)."),
        };
    }

    private static PlanetaryMobilityEvaluation Blocked(
        string reason,
        double gravity,
        double? density,
        double? minAirspeed,
        double? ceilingKm,
        double? slopeDeg,
        double? surfaceElevM,
        double? liquidSurfM,
        double? liquidDepthM,
        PlanetaryWaterSample water,
        PlanetaryBiomeSample? biome,
        ImmutableArray<PlanetaryMobilityModifier>.Builder modifiers) =>
        new(
            IsTraversable: false,
            EffectiveMaxSpeedMps: 0,
            SpeedMultiplier: 0,
            TraversalCostFactor: double.PositiveInfinity,
            SurfaceElevationMetres: surfaceElevM,
            LiquidSurfaceMetres: liquidSurfM,
            LiquidDepthMetres: liquidDepthM,
            GroundClearanceMetres: null,
            LocalGravityMps2: gravity,
            LocalAtmosphereDensityKgPerM3: density,
            EffectiveMinAirspeedMps: minAirspeed,
            DynamicCeilingKm: ceilingKm,
            SlopeDegrees: slopeDeg,
            WaterCoverage: water.Coverage,
            Liquid: water.Liquid,
            BiomeId: biome?.BiomeId,
            BiomeName: biome?.Name,
            Reason: reason,
            Modifiers: modifiers.ToImmutable());
}
