using System.Collections.Immutable;

namespace Quasar.Simulation;

/// <summary>
/// Deterministic, bounded, finite geological resource deposit on a solid-surface body.
/// Immutable potential is generated deterministically from body parameters and seed; mutable extraction
/// is tracked separately via sparse depletion deltas (0 bytes for untouched deposits).
/// </summary>
public sealed record ResourceDeposit(
    string DepositId,
    string Name,
    string CommodityId,
    PlanetaryMaterialPhase Phase,
    double CentreLatitudeDegrees,
    double CentreLongitudeDegrees,
    double RadiusKm,
    double TopDepthKm,
    double BottomDepthKm,
    double GradeMassFraction,
    double InitialReserveKg,
    bool RequiresSubterranean,
    GeographyEvidence Evidence,
    string Source,
    string Qualification)
{
    public const double SubterraneanOverburdenThresholdKm = 0.08;

    /// <summary>Converts this deposit into a canonical <see cref="PlanetaryOccurrence"/> for point geology profiles.</summary>
    public PlanetaryOccurrence ToOccurrence(double? remainingMassKg = null) => new(
        DepositId,
        Name,
        CommodityId,
        Math.Round(TopDepthKm, 3),
        Math.Round(BottomDepthKm, 3),
        Math.Round(GradeMassFraction, 3),
        Math.Round(remainingMassKg ?? InitialReserveKg, 1),
        Math.Round(CentreLatitudeDegrees, 3),
        Math.Round(CentreLongitudeDegrees, 3),
        Math.Round(RadiusKm, 2),
        Evidence,
        Source,
        Qualification);
}

/// <summary>
/// Dispersed environmental reservoir evaluated from local collisional atmosphere or surface liquid coverage.
/// Extraction is physically bounded by local density/partial pressure or fluid access rather than infinite taps.
/// </summary>
public sealed record EnvironmentalReservoir(
    string ReservoirId,
    string Name,
    string CommodityId,
    PlanetaryMaterialPhase Phase,
    double MaxRateKgPerHourPerUnit,
    double? LocalDensityKgPerCubicMetre,
    double? PartialPressurePa,
    double? LocalDepthKm,
    GeographyEvidence Evidence,
    string Source,
    string Qualification);

/// <summary>
/// Compact per-body spatial index (10° × 10° buckets) over deterministic finite <see cref="ResourceDeposit"/> footprints
/// enabling sub-microsecond point queries and fast economic overlay tile sampling.
/// </summary>
public sealed class PlanetaryBodyDepositIndex
{
    private const int LatBuckets = 18;
    private const int LonBuckets = 36;
    private readonly ImmutableArray<ResourceDeposit> deposits;
    private readonly Dictionary<string, ResourceDeposit> byId;
    private readonly ImmutableArray<ResourceDeposit>[] grid;
    private readonly double equatorialRadiusKm;

    internal PlanetaryBodyDepositIndex(double equatorialRadiusKm, ImmutableArray<ResourceDeposit> deposits)
    {
        this.equatorialRadiusKm = Math.Max(1.0, equatorialRadiusKm);
        this.deposits = deposits;
        byId = new Dictionary<string, ResourceDeposit>(deposits.Length, StringComparer.Ordinal);
        var builders = new List<ResourceDeposit>?[LatBuckets * LonBuckets];

        foreach (var deposit in deposits)
        {
            byId[deposit.DepositId] = deposit;
            var angularRadiusDeg = Math.Min(89.0, double.RadiansToDegrees(deposit.RadiusKm / this.equatorialRadiusKm));
            var minLat = Math.Clamp(deposit.CentreLatitudeDegrees - angularRadiusDeg, -90.0, 90.0);
            var maxLat = Math.Clamp(deposit.CentreLatitudeDegrees + angularRadiusDeg, -90.0, 90.0);
            var latMinBin = LatToBin(minLat);
            var latMaxBin = LatToBin(maxLat);

            var cosLat = Math.Cos(double.DegreesToRadians(Math.Min(89.0, Math.Max(Math.Abs(minLat), Math.Abs(maxLat)))));
            var spansAllLon = cosLat < 0.08 || angularRadiusDeg / cosLat >= 175.0;
            if (spansAllLon)
            {
                for (var lb = latMinBin; lb <= latMaxBin; lb++)
                {
                    for (var ob = 0; ob < LonBuckets; ob++)
                        AddToBucket(builders, lb, ob, deposit);
                }
            }
            else
            {
                var lonSpanDeg = angularRadiusDeg / cosLat;
                var startLon = deposit.CentreLongitudeDegrees - lonSpanDeg;
                var endLon = deposit.CentreLongitudeDegrees + lonSpanDeg;
                var startStep = (int)Math.Floor((startLon + 180.0) / 10.0);
                var endStep = (int)Math.Floor((endLon + 180.0) / 10.0);
                for (var lb = latMinBin; lb <= latMaxBin; lb++)
                {
                    for (var step = startStep; step <= endStep; step++)
                    {
                        var ob = ((step % LonBuckets) + LonBuckets) % LonBuckets;
                        AddToBucket(builders, lb, ob, deposit);
                    }
                }
            }
        }

        grid = new ImmutableArray<ResourceDeposit>[LatBuckets * LonBuckets];
        for (var i = 0; i < grid.Length; i++)
            grid[i] = builders[i] is { } list ? [.. list] : [];
    }

    private PlanetaryBodyDepositIndex(PlanetaryBodyDepositIndex source, Func<PlanetaryBodyDepositIndex> legacy)
    {
        equatorialRadiusKm = source.equatorialRadiusKm;
        deposits = source.deposits;
        byId = source.byId;
        grid = source.grid;
        Legacy = new(legacy);
    }

    public ImmutableArray<ResourceDeposit> Deposits => deposits;

    public bool TryGetById(string? depositId, out ResourceDeposit deposit)
    {
        if (!string.IsNullOrWhiteSpace(depositId) && byId.TryGetValue(depositId, out var found))
        {
            deposit = found;
            return true;
        }
        deposit = null!;
        return false;
    }

    internal bool TryGetExistingById(string? depositId, out ResourceDeposit deposit) =>
        TryGetById(depositId, out deposit) || Legacy?.Value.TryGetById(depositId, out deposit) == true;

    private Lazy<PlanetaryBodyDepositIndex>? Legacy { get; }

    internal PlanetaryBodyDepositIndex WithLegacyLookup(Func<PlanetaryBodyDepositIndex> legacy) =>
        new(this, legacy);

    /// <summary>Returns all finite deposits whose horizontal footprint covers the given geodetic point within <paramref name="maxDepthKm"/>.</summary>
    public ImmutableArray<ResourceDeposit> QueryAt(double latitudeDegrees, double longitudeDegrees, double maxDepthKm = PlanetaryGeology.MaximumSupportedDepthKm)
    {
        var bucket = grid[LatToBin(latitudeDegrees) * LonBuckets + LonToBin(longitudeDegrees)];
        if (bucket.IsEmpty)
            return [];

        ImmutableArray<ResourceDeposit>.Builder? hits = null;
        foreach (var dep in bucket)
        {
            if (dep.TopDepthKm > maxDepthKm)
                continue;
            var distKm = GreatCircleKm(latitudeDegrees, longitudeDegrees, dep.CentreLatitudeDegrees, dep.CentreLongitudeDegrees, equatorialRadiusKm);
            if (distKm <= dep.RadiusKm)
            {
                hits ??= ImmutableArray.CreateBuilder<ResourceDeposit>();
                hits.Add(dep);
            }
        }
        return hits is null ? [] : hits.ToImmutable();
    }

    /// <summary>Returns the highest-priority (shallowest, then richest) deposit covering the point, or null.</summary>
    public ResourceDeposit? PrimaryAt(double latitudeDegrees, double longitudeDegrees,
        double maxDepthKm = PlanetaryGeology.MaximumSupportedDepthKm, Func<ResourceDeposit, double?>? surveyPriority = null)
    {
        var bucket = grid[LatToBin(latitudeDegrees) * LonBuckets + LonToBin(longitudeDegrees)];
        if (bucket.IsEmpty)
            return null;

        ResourceDeposit? best = null;
        var bestScore = double.NegativeInfinity;
        foreach (var dep in bucket)
        {
            if (dep.TopDepthKm > maxDepthKm)
                continue;
            var distKm = GreatCircleKm(latitudeDegrees, longitudeDegrees, dep.CentreLatitudeDegrees, dep.CentreLongitudeDegrees, equatorialRadiusKm);
            if (distKm > dep.RadiusKm)
                continue;
            // Favor shallow accessible deposits first, then grade and proximity to centre.
            var centrality = 1.0 - distKm / Math.Max(1.0, dep.RadiusKm);
            var priority = surveyPriority is null
                ? (dep.RequiresSubterranean ? 0.0 : 1.0) + dep.GradeMassFraction * 2.0
                : surveyPriority(dep);
            if (priority is null)
                continue;
            var score = priority.Value + centrality * 0.5;
            if (score > bestScore)
            {
                bestScore = score;
                best = dep;
            }
        }
        return best;
    }

    public bool ContainsPoint(ResourceDeposit deposit, double latitudeDegrees, double longitudeDegrees) =>
        GreatCircleKm(latitudeDegrees, longitudeDegrees, deposit.CentreLatitudeDegrees, deposit.CentreLongitudeDegrees, equatorialRadiusKm) <= deposit.RadiusKm;

    public static double GreatCircleKm(double latA, double lonA, double latB, double lonB, double radiusKm)
    {
        var sinLat = Math.Sin(double.DegreesToRadians(latA - latB) * 0.5);
        var sinLon = Math.Sin(double.DegreesToRadians(lonA - lonB) * 0.5);
        var a = sinLat * sinLat + Math.Cos(double.DegreesToRadians(latA)) * Math.Cos(double.DegreesToRadians(latB)) * sinLon * sinLon;
        return radiusKm * 2.0 * Math.Asin(Math.Sqrt(Math.Clamp(a, 0.0, 1.0)));
    }

    private static int LatToBin(double latDeg) => Math.Clamp((int)Math.Floor((latDeg + 90.0) / 10.0), 0, LatBuckets - 1);

    private static int LonToBin(double lonDeg)
    {
        var wrapped = ((lonDeg + 180.0) % 360.0 + 360.0) % 360.0;
        return Math.Clamp((int)Math.Floor(wrapped / 10.0), 0, LonBuckets - 1);
    }

    private static void AddToBucket(List<ResourceDeposit>?[] builders, int latBin, int lonBin, ResourceDeposit deposit)
    {
        var idx = latBin * LonBuckets + lonBin;
        var list = builders[idx] ??= [];
        if (!list.Contains(deposit))
            list.Add(deposit);
    }
}

/// <summary>
/// Deterministic catalog of bounded finite planetary deposits and local dispersed environmental reservoirs
/// shared across Sol and procedurally generated worlds, backed by a bounded 64-body LRU cache.
/// </summary>
public static partial class PlanetaryResourceCatalog
{
    public const string StageName = "planetary-resources";
    public const uint StageVersion = 1u;
    private const int MaxCachedBodies = 64;
    private const string SourceText = "Quasar deterministic planetary resource catalog v1";

    private static readonly Lock CacheGate = new();
    private static readonly Dictionary<string, LinkedListNode<(string Key, PlanetaryBodyDepositIndex Index)>> CacheMap = new(StringComparer.Ordinal);
    private static readonly LinkedList<(string Key, PlanetaryBodyDepositIndex Index)> CacheLru = new();

    public static PlanetaryBodyDepositIndex ForBody(
        string bodyId,
        ulong seed,
        PlanetaryGenerationDescriptor? descriptor,
        double equatorialRadiusKm)
    {
        var effectiveRadius = Math.Max(1.0, descriptor?.EquatorialRadiusKm ?? equatorialRadiusKm);
        var envClass = descriptor?.EnvironmentClass ?? InferFallbackClass(bodyId);
        var coreMassFraction = descriptor?.CoreMassFraction ?? 0.30;
        var volatileFraction = descriptor?.VolatileFraction ?? 0.01;
        var tempK = descriptor?.EstimatedSurfaceTemperatureK ?? descriptor?.EquilibriumTemperatureK ?? 250.0;
        var cacheKey = $"{bodyId}|{seed:x16}|{effectiveRadius:F2}|{(int)envClass}|{coreMassFraction:F3}|{volatileFraction:F4}|{tempK:F1}";

        lock (CacheGate)
        {
            if (CacheMap.TryGetValue(cacheKey, out var node))
            {
                CacheLru.Remove(node);
                CacheLru.AddFirst(node);
                return node.Value.Index;
            }
        }

        var built = BuildIndex(bodyId, seed, effectiveRadius, envClass, coreMassFraction, volatileFraction, tempK);

        lock (CacheGate)
        {
            if (CacheMap.TryGetValue(cacheKey, out var existing))
            {
                CacheLru.Remove(existing);
                CacheLru.AddFirst(existing);
                return existing.Value.Index;
            }
            while (CacheMap.Count >= MaxCachedBodies && CacheLru.Last is { } victim)
            {
                CacheLru.RemoveLast();
                CacheMap.Remove(victim.Value.Key);
            }
            var added = CacheLru.AddFirst((cacheKey, built));
            CacheMap[cacheKey] = added;
            return built;
        }
    }

    /// <summary>Clears the static deposit index cache (primarily for determinism & cache-eviction tests).</summary>
    public static void ClearCache()
    {
        lock (CacheGate)
        {
            CacheMap.Clear();
            CacheLru.Clear();
        }
    }

    /// <summary>Evaluates local dispersed atmospheric gas and surface liquid reservoirs at a sampled planetary point.</summary>
    public static ImmutableArray<EnvironmentalReservoir> EvaluateEnvironmentalReservoirs(
        PlanetaryGeography.PlanetaryWorld world,
        GeodeticPosition location,
        PlanetaryPointEnvironment sample)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(sample);
        location = PlanetaryCoordinates.Normalize(location);

        var list = ImmutableArray.CreateBuilder<EnvironmentalReservoir>();

        // 1. Collisional atmospheric gas intake reservoirs.
        // If the query coordinate was at datum height 0 below local ground/liquid, sample immediately above local surface.
        var atmo = sample.Atmosphere;
        if (atmo.Evidence == GeographyEvidence.NotApplicable)
        {
            var surfaceH = Math.Max(
                sample.Surface.EllipsoidHeightKm ?? 0.0,
                sample.Water.LiquidSurfaceHeightKm ?? double.NegativeInfinity);
            if (double.IsFinite(surfaceH) && location.HeightKm <= surfaceH)
            {
                var aboveSurface = location with { HeightKm = surfaceH + 0.002 };
                atmo = world.SampleAtmosphere(aboveSurface, sample.Surface);
            }
        }

        if (atmo.Evidence is not (GeographyEvidence.Unavailable or GeographyEvidence.NotApplicable)
            && atmo.DensityKgPerCubicMetre is > 1e-5
            && !atmo.Constituents.IsDefaultOrEmpty)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in atmo.Constituents)
            {
                var commodityId = EconomyMaterials.FromAtmosphericSpecies(c.Species);
                if (commodityId is null || !seen.Add(commodityId))
                    continue;
                var speciesDensity = c.DensityKgPerCubicMetre ?? (atmo.DensityKgPerCubicMetre.Value * Math.Max(0.0, c.Fraction));
                if (speciesDensity <= 1e-6)
                    continue;

                // Reference 10,000 m³/hr industrial gas intake with 65% separation efficiency, clamped to physically sane bounds.
                var maxRateKgPerHr = Math.Clamp(speciesDensity * 10_000.0 * 0.65, 0.5, 25_000.0);
                var commodity = EconomyMaterials.GetRequired(commodityId);
                list.Add(new(
                    $"atmo-{commodityId}",
                    $"Atmospheric {commodity.Name}",
                    commodityId,
                    PlanetaryMaterialPhase.Gas,
                    Math.Round(maxRateKgPerHr, 2),
                    Math.Round(speciesDensity, 6),
                    c.PartialPressurePa is { } pp ? Math.Round(pp, 2) : null,
                    null,
                    atmo.Evidence,
                    atmo.Source ?? SourceText,
                    $"Dispersed atmospheric intake bounded by local {c.Species} density ({speciesDensity:G3} kg/m³)."));
            }
        }

        // 2. Surface liquid body pumping reservoirs (direct ocean/lake/river/sea-ice OR coastal shoreline intake within local cell).
        var water = sample.Water;
        var isCoastal = false;
        if (water.Coverage is not (PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid
            or PlanetaryWaterCoverage.River or PlanetaryWaterCoverage.FloatingIce)
            && world.Shape is { } shape && shape.Kind == ReferenceSurfaceKind.SolidSurface)
        {
            // Check an intake ring (~35 km / max 1.5° for small moons) so coastal surface pumping stations can tap adjacent seas/lakes.
            var radiusKm = shape.GeodeticEquatorialRadiusKm;
            var stepRad = Math.Clamp(35.0 / Math.Max(100.0, radiusKm), 0.005, 0.03);
            var lat = location.LatitudeRadians;
            var lon = location.LongitudeRadians;
            var cosLat = Math.Max(0.2, Math.Cos(lat));
            ReadOnlySpan<(double dLat, double dLon)> offsets =
            [
                (stepRad, 0), (-stepRad, 0), (0, stepRad / cosLat), (0, -stepRad / cosLat),
                (stepRad * 0.7, stepRad * 0.7 / cosLat), (stepRad * 0.7, -stepRad * 0.7 / cosLat),
                (-stepRad * 0.7, stepRad * 0.7 / cosLat), (-stepRad * 0.7, -stepRad * 0.7 / cosLat),
            ];
            foreach (var (dLat, dLon) in offsets)
            {
                var neighbor = PlanetaryCoordinates.Normalize(new(Math.Clamp(lat + dLat, -Math.PI * 0.499, Math.PI * 0.499), lon + dLon, 0));
                var nSurf = world.SampleSurface(neighbor);
                var nWater = world.SampleWater(neighbor, nSurf);
                if (nWater.Coverage is PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid or PlanetaryWaterCoverage.River
                    && EconomyMaterials.FromPlanetaryLiquid(nWater.Liquid) is not null)
                {
                    water = nWater;
                    isCoastal = true;
                    break;
                }
            }
        }

        if (water.Coverage is PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid
            or PlanetaryWaterCoverage.River or PlanetaryWaterCoverage.FloatingIce
            && EconomyMaterials.FromPlanetaryLiquid(water.Liquid) is { } liquidCommodityId)
        {
            var commodity = EconomyMaterials.GetRequired(liquidCommodityId);
            var maxRate = water.Coverage switch
            {
                PlanetaryWaterCoverage.Ocean => isCoastal ? 10_000.0 : 15_000.0,
                PlanetaryWaterCoverage.InlandLiquid => isCoastal ? 8_500.0 : 12_000.0,
                PlanetaryWaterCoverage.River => 6_000.0,
                PlanetaryWaterCoverage.FloatingIce => 4_000.0,
                _ => 4_000.0,
            };
            list.Add(new(
                $"surface-{liquidCommodityId}",
                isCoastal ? $"Coastal {commodity.Name} Intake ({water.Coverage})" : $"Surface {commodity.Name} ({water.Coverage})",
                liquidCommodityId,
                PlanetaryMaterialPhase.Liquid,
                maxRate,
                commodity.DensityKgPerCubicMetre,
                null,
                water.LiquidDepthKm,
                water.Evidence,
                water.Source ?? SourceText,
                isCoastal
                    ? $"Coastal intake pumping from adjacent {water.Coverage.ToString().ToLowerInvariant()}."
                    : $"Surface {water.Coverage.ToString().ToLowerInvariant()} pumping reservoir bounded by local intake capacity."));
        }

        return list.ToImmutable();
    }

    private static PlanetaryBodyDepositIndex BuildIndex(
        string bodyId,
        ulong seed,
        double radiusKm,
        PlanetaryEnvironmentClass envClass,
        double coreMassFraction,
        double volatileFraction,
        double surfaceTempK)
    {
        // Pressure-level giants have atmospheric reservoirs only (no solid crust deposits).
        if (envClass is PlanetaryEnvironmentClass.GasGiantAtmosphere
            or PlanetaryEnvironmentClass.IceGiantAtmosphere
            or PlanetaryEnvironmentClass.SubNeptuneEnvelope)
        {
            return new PlanetaryBodyDepositIndex(radiusKm, []);
        }

        var builder = ImmutableArray.CreateBuilder<ResourceDeposit>();
        var nextIndex = 0;

        var isLuna = string.Equals(bodyId, "moon-moon", StringComparison.Ordinal);
        var isEarth = string.Equals(bodyId, "planet-earth", StringComparison.Ordinal);
        var isMars = string.Equals(bodyId, "planet-mars", StringComparison.Ordinal);
        var isMercury = string.Equals(bodyId, "planet-mercury", StringComparison.Ordinal);
        var isVenus = string.Equals(bodyId, "planet-venus", StringComparison.Ordinal);
        var isTitan = string.Equals(bodyId, "moon-titan", StringComparison.Ordinal);
        var isIo = string.Equals(bodyId, "moon-io", StringComparison.Ordinal);

        // Strict biogenic guard: crude hydrocarbons ONLY on Earth or temperate wet terrestrial worlds with liquid water.
        var allowBiogenicHydrocarbons = isEarth
            || (envClass == PlanetaryEnvironmentClass.WetTerrestrial && surfaceTempK is >= 255.0 and <= 335.0 && !isTitan);
        var allowLiquidAquifers = isEarth || (envClass == PlanetaryEnvironmentClass.WetTerrestrial && surfaceTempK >= 265.0 && !isTitan);
        var isIcyBody = envClass == PlanetaryEnvironmentClass.FrozenWorld || isTitan || volatileFraction >= 0.08;
        var allowPolarIce = !isVenus && !isIo && (isLuna || isMercury || isMars || isEarth || isIcyBody || volatileFraction >= 0.005);

        // Curated real-world-anchored starter sites for Luna so Sol industrialization has honest polar ice & mare ilmenite.
        if (isLuna)
        {
            builder.Add(MakeDeposit(
                bodyId, nextIndex++, "Shackleton Cold-Trap Ice", EconomyMaterials.WaterIce,
                latDeg: -85.5, lonDeg: 15.0, radiusKm: 110.0, topDepthKm: 0.0, thicknessKm: 0.14,
                grade: 0.42, radiusOfBodyKm: radiusKm,
                evidence: GeographyEvidence.Modelled,
                qualification: "Lunar south-polar permanently shadowed cold-trap volatile ice deposit."));
            builder.Add(MakeDeposit(
                bodyId, nextIndex++, "Mare Tranquillitatis Ilmenite Basin", EconomyMaterials.TitaniumIlmenite,
                latDeg: 8.5, lonDeg: 31.4, radiusKm: 165.0, topDepthKm: 0.0, thicknessKm: 0.18,
                grade: 0.18, radiusOfBodyKm: radiusKm,
                evidence: GeographyEvidence.Modelled,
                qualification: "High-titanium lunar mare basalt regolith enrichment."));
            builder.Add(MakeDeposit(
                bodyId, nextIndex++, "Oceanus Procellarum Oxide Ridge", EconomyMaterials.IronOxideOre,
                latDeg: 14.0, lonDeg: -38.0, radiusKm: 155.0, topDepthKm: 0.0, thicknessKm: 0.22,
                grade: 0.34, radiusOfBodyKm: radiusKm,
                evidence: GeographyEvidence.Modelled,
                qualification: "Iron-rich basaltic mare province suitable for open-pit regolith excavation."));
            builder.Add(MakeDeposit(
                bodyId, nextIndex++, "Imbrium Deep Ilmenite Seam", EconomyMaterials.TitaniumIlmenite,
                latDeg: 31.0, lonDeg: -18.0, radiusKm: 120.0, topDepthKm: 0.32, thicknessKm: 0.45,
                grade: 0.28, radiusOfBodyKm: radiusKm,
                evidence: GeographyEvidence.Modelled,
                qualification: "Subterranean ilmenite-rich lava tube/intrusion requiring deep mining access."));
        }
        else if (isEarth)
        {
            builder.Add(MakeDeposit(
                bodyId, nextIndex++, "Pilbara-Class Banded Iron Province", EconomyMaterials.IronOxideOre,
                latDeg: -22.5, lonDeg: 118.5, radiusKm: 340.0, topDepthKm: 0.0, thicknessKm: 0.35,
                grade: 0.56, radiusOfBodyKm: radiusKm,
                evidence: GeographyEvidence.Modelled,
                qualification: "Major banded iron formation accessible via surface excavation."));
            builder.Add(MakeDeposit(
                bodyId, nextIndex++, "Permian Sedimentary Hydrocarbon Basin", EconomyMaterials.Hydrocarbons,
                latDeg: 31.8, lonDeg: -102.5, radiusKm: 280.0, topDepthKm: 0.45, thicknessKm: 0.55,
                grade: 0.36, radiusOfBodyKm: radiusKm,
                evidence: GeographyEvidence.Modelled,
                qualification: "Biogenic sedimentary petroleum reservoir requiring deep extraction wells."));
        }

        // Deterministic Fibonacci-sphere + jittered placement for full global coverage on every solid body.
        var totalGenerated = radiusKm >= 4_500 ? 30 : radiusKm >= 1_500 ? 24 : 18;
        const double goldenAngle = 2.39996322972865332;
        var baseRadiusKm = Math.Clamp(radiusKm * 0.068, 22.0, 420.0);

        for (var i = 0; i < totalGenerated; i++)
        {
            var t = (i + 0.5) / totalGenerated;
            var sinLat = Math.Clamp(1.0 - 2.0 * t + (Hash01(seed, i, 1) - 0.5) * 0.14, -0.996, 0.996);
            var latDeg = double.RadiansToDegrees(Math.Asin(sinLat));
            var lonDeg = NormalizeLon(double.RadiansToDegrees((i * goldenAngle) + Hash01(seed, i, 2) * Math.PI * 2.0));
            var depositRadiusKm = baseRadiusKm * (0.65 + 0.70 * Hash01(seed, i, 3));

            var absLat = Math.Abs(latDeg);
            var pick = Hash01(seed, i, 4);
            var isSubterranean = (i % 3 == 2) || Hash01(seed, i, 5) > 0.62;

            string commodityId;
            string name;
            double grade;
            string qualification;

            if (allowPolarIce && (isIcyBody ? pick < 0.38 : absLat >= (isMars ? 45.0 : 76.0) && pick < 0.75))
            {
                commodityId = EconomyMaterials.WaterIce;
                name = absLat >= 70.0 ? "Polar Cold-Trap Ice Lens" : "Subsurface Volatile Ice Sheet";
                grade = Math.Clamp(0.32 + 0.52 * Hash01(seed, i, 6), 0.20, 0.92);
                qualification = "Bounded volatile water-ice deposit.";
                if (absLat >= 75.0 && !isIcyBody)
                    isSubterranean = Hash01(seed, i, 5) > 0.75; // Polar traps often near-surface.
            }
            else if (allowBiogenicHydrocarbons && absLat < 62.0 && pick < 0.22)
            {
                commodityId = EconomyMaterials.Hydrocarbons;
                name = "Sedimentary Hydrocarbon Reservoir";
                grade = Math.Clamp(0.18 + 0.38 * Hash01(seed, i, 6), 0.12, 0.62);
                isSubterranean = true;
                qualification = "Biogenic sedimentary hydrocarbon reservoir restricted to temperate wet worlds.";
            }
            else if (allowLiquidAquifers && absLat < 68.0 && pick is >= 0.22 and < 0.32)
            {
                commodityId = EconomyMaterials.Water;
                name = "Confined Sedimentary Aquifer";
                grade = Math.Clamp(0.28 + 0.42 * Hash01(seed, i, 6), 0.20, 0.75);
                isSubterranean = false; // Pumpable from surface borehole pad.
                qualification = "Finite groundwater-bearing sedimentary horizon.";
            }
            else if (isIo && pick < 0.55)
            {
                commodityId = EconomyMaterials.SulfideOre;
                name = "Volcanic Sulfide Deposit";
                grade = Math.Clamp(0.14 + 0.28 * Hash01(seed, i, 6), 0.08, 0.46);
                qualification = "Tidal-volcanic metal sulfide concentration.";
            }
            else if (pick < 0.36)
            {
                commodityId = EconomyMaterials.IronOxideOre;
                name = isSubterranean ? "Deep Iron-Oxide Seam" : "Surface Iron-Oxide Province";
                var coreBoost = Math.Clamp(coreMassFraction / 0.30, 0.55, 1.65);
                grade = Math.Clamp((0.18 + 0.30 * Hash01(seed, i, 6)) * coreBoost, 0.10, 0.68);
                qualification = "Iron-bearing oxide ore body.";
            }
            else if (pick < 0.62)
            {
                commodityId = EconomyMaterials.TitaniumIlmenite;
                name = isSubterranean ? "Deep Mafic Ilmenite Intrusion" : "Basaltic Ilmenite Deposit";
                var coreBoost = Math.Clamp(coreMassFraction / 0.30, 0.60, 1.50);
                grade = Math.Clamp((0.08 + 0.18 * Hash01(seed, i, 6)) * coreBoost, 0.05, 0.36);
                qualification = "Titanium-iron oxide enrichment in volcanic/mafic host rock.";
            }
            else if (pick < 0.84)
            {
                commodityId = EconomyMaterials.SulfideOre;
                name = isSubterranean ? "Hydrothermal Sulfide Vein" : "Weathered Sulfide Outcrop";
                grade = Math.Clamp(0.06 + 0.18 * Hash01(seed, i, 6), 0.04, 0.34);
                qualification = "Metal sulfide mineral concentration.";
            }
            else
            {
                commodityId = EconomyMaterials.RareEarthElements;
                name = isSubterranean ? "Deep Refractory Rare-Earth Lens" : "Highland Rare-Earth Enrichment";
                grade = Math.Clamp(0.015 + 0.055 * Hash01(seed, i, 6), 0.01, 0.11);
                qualification = "Refractory trace-element enrichment suitable for electronics feedstocks.";
            }

            var topDepthKm = isSubterranean
                ? Math.Round(0.18 + 1.10 * Hash01(seed, i, 7), 3)
                : 0.0;
            var thicknessKm = Math.Round(0.12 + 0.45 * Hash01(seed, i, 8), 3);

            builder.Add(MakeDeposit(
                bodyId, nextIndex++, name, commodityId,
                latDeg, lonDeg, depositRadiusKm, topDepthKm, thicknessKm,
                grade, radiusKm,
                evidence: GeographyEvidence.Synthetic,
                qualification: qualification));
        }

        return new PlanetaryBodyDepositIndex(radiusKm, builder.ToImmutable());
    }

    private static ResourceDeposit MakeDeposit(
        string bodyId,
        int index,
        string name,
        string commodityId,
        double latDeg,
        double lonDeg,
        double radiusKm,
        double topDepthKm,
        double thicknessKm,
        double grade,
        double radiusOfBodyKm,
        GeographyEvidence evidence,
        string qualification,
        string source = SourceText,
        double minimumRadiusKm = 15.0)
    {
        var commodity = EconomyMaterials.GetRequired(commodityId);
        var clampedRadiusKm = Math.Clamp(radiusKm, minimumRadiusKm, Math.Max(20.0, radiusOfBodyKm * 0.24));
        var bottomDepthKm = Math.Min(PlanetaryGeology.MaximumSupportedDepthKm, topDepthKm + Math.Max(0.06, thicknessKm));
        // Realistic recoverable ore reserve (bounded fraction of cylindrical lens volume × density × grade).
        var lensAreaM2 = Math.PI * clampedRadiusKm * clampedRadiusKm * 1e6;
        var recoverableFactor = 0.0025; // Economically mineable fraction of regional province footprint
        var rawMassKg = lensAreaM2 * (bottomDepthKm - topDepthKm) * 1_000.0 * commodity.DensityKgPerCubicMetre * grade * recoverableFactor;
        var initialReserveKg = Math.Clamp(Math.Round(rawMassKg, 0), 25_000_000.0, 2.5e13);
        var requiresSubterranean = topDepthKm > ResourceDeposit.SubterraneanOverburdenThresholdKm;

        return new(
            DepositId: FormattableString.Invariant($"{bodyId}-dep-{index:000}"),
            Name: name,
            CommodityId: commodityId,
            Phase: commodity.Phase,
            CentreLatitudeDegrees: Math.Round(latDeg, 3),
            CentreLongitudeDegrees: Math.Round(lonDeg, 3),
            RadiusKm: Math.Round(clampedRadiusKm, 2),
            TopDepthKm: Math.Round(topDepthKm, 3),
            BottomDepthKm: Math.Round(bottomDepthKm, 3),
            GradeMassFraction: Math.Round(grade, 4),
            InitialReserveKg: initialReserveKg,
            RequiresSubterranean: requiresSubterranean,
            Evidence: evidence,
            Source: source,
            Qualification: qualification);
    }

    private static PlanetaryEnvironmentClass InferFallbackClass(string bodyId) => bodyId switch
    {
        "planet-earth" => PlanetaryEnvironmentClass.WetTerrestrial,
        "planet-mars" or "planet-venus" => PlanetaryEnvironmentClass.DryTerrestrial,
        "planet-jupiter" or "planet-saturn" => PlanetaryEnvironmentClass.GasGiantAtmosphere,
        "planet-uranus" or "planet-neptune" => PlanetaryEnvironmentClass.IceGiantAtmosphere,
        "moon-europa" or "moon-ganymede" or "moon-callisto" or "moon-enceladus"
            or "moon-titan" or "moon-triton" or "dwarf-pluto" or "dwarf-ceres" => PlanetaryEnvironmentClass.FrozenWorld,
        _ => PlanetaryEnvironmentClass.AirlessRocky,
    };

    private static double NormalizeLon(double lonDeg)
    {
        var wrapped = ((lonDeg + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;
        return wrapped == -180.0 ? 180.0 : wrapped;
    }

    private static double Hash01(ulong seed, int index, ulong stream)
    {
        var value = unchecked(seed ^ (ulong)(long)(index + 1) * 0x9E3779B97F4A7C15UL ^ stream * 0x94D049BB133111EBUL);
        value = unchecked((value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94D049BB133111EBUL);
        value ^= value >> 31;
        return (value >> 11) * (1.0 / (1UL << 53));
    }
}
