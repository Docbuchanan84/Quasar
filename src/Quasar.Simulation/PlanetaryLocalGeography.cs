using System.Collections.Concurrent;

namespace Quasar.Simulation;

/// <summary>Bounded configuration for canonical local geography queries and view-tile caching.</summary>
public sealed record PlanetaryLocalGeographyOptions(
    long MaxTileCacheBytes = 16L * 1024 * 1024,
    int MaxConcurrentWorkers = 4,
    int MaxQueuedRequests = 24,
    int TileSide = 33)
{
    public void Validate()
    {
        if (MaxTileCacheBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxTileCacheBytes), "Tile cache budget must be positive.");
        if (MaxConcurrentWorkers <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxConcurrentWorkers), "Worker concurrency must be positive.");
        if (MaxQueuedRequests <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxQueuedRequests), "Queue limit must be positive.");
        if (TileSide < 5 || TileSide > 129)
            throw new ArgumentOutOfRangeException(nameof(TileSide), "Tile side must be between 5 and 129.");
    }
}

/// <summary>Live telemetry for bounded local geography work and cache residency.</summary>
public readonly record struct PlanetaryLocalGeographyStats(
    int ResidentTiles,
    long ResidentBytes,
    long MaxCacheBytes,
    long CacheHits,
    long CacheMisses,
    long Evictions,
    long InFlightCoalesced,
    int ActiveWorkers,
    int QueuedRequests,
    long RejectedOverload);

/// <summary>Raised when bounded local geography work queues reach capacity.</summary>
public sealed class PlanetaryLocalGeographyBusyException : Exception
{
    public PlanetaryLocalGeographyBusyException()
        : base("Planetary geography is busy. Retry in a moment.") { }
}

/// <summary>Authoritative point query result with full world provenance.</summary>
public sealed record CanonicalPointGeography(
    string BodyId,
    string WorldVersion,
    string Source,
    string? VerticalDatum,
    double? EffectiveResolutionKm,
    double? VerticalUncertaintyMetres,
    GeodeticPosition Location,
    PlanetaryPointEnvironment Sample,
    string? NearbyRiverName);

/// <summary>Bounded display tile sampled from canonical planetary geography with provenance.</summary>
public sealed record CanonicalGeographyTile(
    int Level,
    int X,
    int Y,
    int Side,
    double?[] HeightsMetres,
    double?[] BedMetres,
    double?[] LiquidSurfacesMetres,
    string?[] HydrologyClasses,
    string?[] GeologyUnits,
    string?[] ResourceMaterials,
    double[][][]? RiverLines,
    string WorldVersion,
    string Source,
    string? VerticalDatum,
    double TileSpacingKm,
    long EstimatedBytes,
    string?[]? BiomeIds = null,
    int[]? RiverOrders = null,
    double[]? RiverWidthsKm = null,
    short[]? ResourceAbundance = null,
    double?[]? ResourceDepthMetres = null,
    short[]? SurveyConfidence = null,
    short[]? SiteSuitability = null)
{
    /// <summary>Canonical geodetic coordinate for a vertex on the equirectangular display tile grid.</summary>
    public static GeodeticPosition PointAtVertex(int level, int x, int y, int side, int row, int column)
    {
        var rows = 1 << level;
        var totalIntervals = (side - 1) * rows;
        var globalY = y * (side - 1) + row;
        var globalX = ((x * (side - 1) + column) % (2 * totalIntervals) + 2 * totalIntervals) % (2 * totalIntervals);
        return PlanetaryCoordinates.Normalize(new GeodeticPosition(
            Math.PI * (0.5 - (double)globalY / totalIntervals),
            Math.PI * ((double)globalX / totalIntervals - 1.0),
            0));
    }

    public static void ValidateAddress(int level, int x, int y, int maxTileLevel)
    {
        if (level < 0 || level > maxTileLevel || x < 0 || x >= (2 << level) || y < 0 || y >= (1 << level))
            throw new ArgumentException("Invalid visible tile address.");
    }
}

/// <summary>
/// Headless canonical local geography query and bounded view-tile service.
/// Keeps point queries and view tiles derived from the same canonical PlanetaryWorld,
/// bounds queued/resident work by explicit byte and concurrency budgets, coalesces
/// concurrent identical misses, and preserves provenance across cache pressure and reload.
/// </summary>
public sealed class PlanetaryLocalGeographyService : IDisposable
{
    private readonly PlanetaryLocalGeographyOptions options;
    private readonly SemaphoreSlim workers;
    private readonly object cacheGate = new();
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> entries = new(StringComparer.Ordinal);
    private readonly LinkedList<CacheEntry> lru = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<CanonicalGeographyTile>>> inFlight = new(StringComparer.Ordinal);

    private long residentBytes;
    private long cacheHits;
    private long cacheMisses;
    private long evictions;
    private long coalesced;
    private long rejectedOverload;
    private int activeWorkers;
    private int queuedRequests;

    public PlanetaryLocalGeographyService(PlanetaryLocalGeographyOptions? options = null)
    {
        this.options = options ?? new PlanetaryLocalGeographyOptions();
        this.options.Validate();
        workers = new SemaphoreSlim(this.options.MaxConcurrentWorkers, this.options.MaxConcurrentWorkers);
    }

    public PlanetaryLocalGeographyOptions Options => options;

    /// <summary>Synchronously evaluates canonical local geography at a single body-fixed location.</summary>
    public static CanonicalPointGeography QueryPoint(PlanetaryGeography.PlanetaryWorld world,
        GeodeticPosition location, double maxDepthKm = 5.0)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!double.IsFinite(maxDepthKm) || maxDepthKm <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxDepthKm), "Depth must be positive and finite.");
        var normalized = PlanetaryCoordinates.Normalize(location);
        var description = world.Describe();
        var sample = PlanetaryEnvironment.At(world, normalized, maxDepthKm);
        var nearbyRiver = world.MappedRiverNear(normalized);
        return new(
            world.Body.Id,
            description.Version,
            description.Source,
            description.VerticalDatum,
            description.EffectiveResolutionKm,
            world.VerticalUncertaintyMetres(sample.Surface.Evidence),
            normalized,
            sample,
            nearbyRiver);
    }

    /// <summary>Runs a bounded operation within the service's worker concurrency and queue depth caps.</summary>
    public async Task<T> RunBoundedAsync<T>(Func<T> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (Interlocked.Increment(ref queuedRequests) > options.MaxQueuedRequests)
        {
            Interlocked.Decrement(ref queuedRequests);
            Interlocked.Increment(ref rejectedOverload);
            throw new PlanetaryLocalGeographyBusyException();
        }

        try
        {
            await workers.WaitAsync(cancellationToken).ConfigureAwait(false);
            Interlocked.Increment(ref activeWorkers);
            try
            {
                return await Task.Run(work, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Decrement(ref activeWorkers);
                workers.Release();
            }
        }
        finally
        {
            Interlocked.Decrement(ref queuedRequests);
        }
    }

    /// <summary>Runs a canonical point query through the bounded worker/queue gate.</summary>
    public Task<CanonicalPointGeography> QueryPointAsync(PlanetaryGeography.PlanetaryWorld world,
        GeodeticPosition location, double maxDepthKm = 5.0, CancellationToken cancellationToken = default) =>
        RunBoundedAsync(() => QueryPoint(world, location, maxDepthKm), cancellationToken);

    /// <summary>Synchronously builds a canonical view tile without mutating cache state.</summary>
    public CanonicalGeographyTile SampleTile(PlanetaryGeography.PlanetaryWorld world, int level, int x, int y,
        int? sideOverride = null, ResourceOverlayProjection? resourceOverlay = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        var description = world.Describe();
        if (!description.HasTerrain || world.Shape is not { } shape)
            throw new InvalidOperationException(description.Status ?? "Terrain is unavailable for this body.");
        CanonicalGeographyTile.ValidateAddress(level, x, y, description.MaxTileLevel);

        var side = sideOverride ?? options.TileSide;
        var rows = 1 << level;
        var totalIntervals = (side - 1) * rows;
        var spacingKm = shape.EquatorialRadiusKm * Math.PI / totalIntervals;
        var length = side * side;
        var relief = new double?[length];
        var bed = new double?[length];
        var liquid = new double?[length];
        var hydro = new string?[length];
        var geology = new string?[length];
        var resources = new string?[length];
        var biomes = new string?[length];
        Func<ResourceDeposit, double?>? surveyPriority = resourceOverlay is { IsOmniscient: false } ? resourceOverlay.MapPriority : null;
        var resourceAbundance = resourceOverlay is not null ? new short[length] : null;
        var resourceDepthMetres = resourceOverlay is not null ? new double?[length] : null;
        var surveyConfidence = resourceOverlay is not null ? new short[length] : null;
        var siteSuitability = resourceOverlay is not null ? new short[length] : null;

        for (var row = 0; row < side; row++)
        {
            for (var column = 0; column < side; column++)
            {
                var point = CanonicalGeographyTile.PointAtVertex(level, x, y, side, row, column);
                var surface = world.SampleSurface(point, spacingKm);
                var water = world.SampleWater(point, surface);
                var unit = world.SampleGeologyUnit(point, surface, water);
                var atmo = world.SampleAtmosphere(point, surface);
                var biome = PlanetaryBiomeClassifier.Default.Classify(world.Body, point, surface, water, atmo, world.Seed);
                var index = row * side + column;
                relief[index] = Metres(surface.NamedElevationKm);
                var datumOffset = surface.NamedElevationKm - surface.EllipsoidHeightKm;
                bed[index] = Metres(water.BedHeightKm + datumOffset);
                liquid[index] = Metres(water.LiquidSurfaceHeightKm + datumOffset);
                hydro[index] = HydroName(water.Coverage);
                geology[index] = unit?.Name;
                biomes[index] = biome.BiomeId;

                if (resourceOverlay is null)
                {
                    resources[index] = unit is null ? null : world.SampleTileResource(point, surface, water);
                }
                else
                {
                    EvaluateOverlayVertex(
                        point, water, unit, atmo, resourceOverlay, surveyPriority,
                        out var matId, out var abund, out var depthM, out var conf, out var suit);
                    resources[index] = matId;
                    resourceAbundance![index] = abund;
                    resourceDepthMetres![index] = depthM;
                    surveyConfidence![index] = conf;
                    siteSuitability![index] = suit;
                }
            }
        }

        var tileDegrees = 180.0 / rows;
        var west = x * tileDegrees - 180.0;
        var north = 90.0 - y * tileDegrees;
        var (rivers, riverOrders, riverWidthsKm) = world.MappedRiverFeatures(west, north - tileDegrees, west + tileDegrees, north);
        var estimatedBytes = EstimateTileBytes(length, rivers, riverOrders, riverWidthsKm, hasEconomicOverlays: resourceOverlay is not null);
        return new(
            level, x, y, side,
            relief, bed, liquid, hydro, geology, resources, rivers,
            description.Version,
            description.Source,
            description.VerticalDatum,
            spacingKm,
            estimatedBytes,
            biomes,
            riverOrders,
            riverWidthsKm,
            resourceAbundance,
            resourceDepthMetres,
            surveyConfidence,
            siteSuitability);

        static double? Metres(double? heightKm) => heightKm is { } value ? Math.Round(value * 1000.0, 1) : null;
    }

    private static void EvaluateOverlayVertex(
        GeodeticPosition point,
        PlanetaryWaterSample water,
        PlanetaryGeologicUnit? unit,
        PlanetaryAtmosphereSample atmo,
        ResourceOverlayProjection overlay,
        Func<ResourceDeposit, double?>? surveyPriority,
        out string? materialId,
        out short abundance,
        out double? depthMetres,
        out short confidence,
        out short suitability)
    {
        materialId = null;
        abundance = 0;
        depthMetres = null;
        confidence = 0;
        suitability = 0;

        var latDeg = double.RadiansToDegrees(point.LatitudeRadians);
        var lonDeg = double.RadiansToDegrees(point.LongitudeRadians);
        var isOpenLiquid = water.Coverage is PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid or PlanetaryWaterCoverage.River;
        var bodyConfidence = overlay.IsOmniscient
            ? 1.0
            : overlay.BodyLevel switch
            {
                BodyResourceSurveyLevel.OrbitalDetailed => 0.75,
                BodyResourceSurveyLevel.OrbitalCoarse => 0.45,
                _ => 0.0,
            };

        if (overlay.DepositIndex is not null && overlay.DepositIndex.PrimaryAt(latDeg, lonDeg, surveyPriority: surveyPriority) is { } dep)
        {
            var (tier, depConf) = overlay.VisibilityFor(dep);
            if (tier != DepositSurveyTier.None)
            {
                var remainingRatio = tier == DepositSurveyTier.Prospected && dep.InitialReserveKg > 0
                    ? Math.Clamp(overlay.RemainingReserveKg(dep) / dep.InitialReserveKg, 0.0, 1.0)
                    : 1.0;
                materialId = dep.CommodityId;
                var effectiveGrade = ResourceOverlayProjection.SurveyGrade(dep, tier);
                abundance = ToByteScore(Math.Clamp(effectiveGrade * 1.45, 0.08, 1.0) * Math.Max(0.15, remainingRatio));
                depthMetres = tier >= DepositSurveyTier.DetailedOrbital ? Math.Round(dep.TopDepthKm * 1_000.0, 1) : null;
                confidence = ToByteScore(depConf);

                // Site suitability rewards rich, shallow, dry/ice-accessible deposits and penalizes deep or ocean-covered sites.
                var depthFactor = tier >= DepositSurveyTier.DetailedOrbital && dep.RequiresSubterranean ? 0.58 : 1.0;
                var terrainFactor = isOpenLiquid ? (dep.Phase == PlanetaryMaterialPhase.Liquid ? 0.85 : 0.35) : 1.0;
                suitability = ToByteScore(Math.Clamp((0.35 + effectiveGrade * 0.85) * depthFactor * terrainFactor * Math.Max(0.2, remainingRatio), 0.05, 1.0));
                return;
            }
        }

        // No visible finite deposit at this vertex; check surveyed surface liquid or grounded ice reservoirs.
        confidence = ToByteScore(bodyConfidence);
        if (bodyConfidence > 0.0)
        {
            if (isOpenLiquid && EconomyMaterials.FromPlanetaryLiquid(water.Liquid) is { } liqId)
            {
                materialId = liqId;
                abundance = ToByteScore(0.72);
                depthMetres = overlay.CanInspectReservoirs ? 0.0 : null;
                suitability = ToByteScore(0.78);
                return;
            }
            if (water.Coverage == PlanetaryWaterCoverage.GroundedIce)
            {
                materialId = EconomyMaterials.WaterIce;
                abundance = ToByteScore(0.55);
                depthMetres = overlay.CanInspectReservoirs ? 0.0 : null;
                suitability = ToByteScore(0.68);
                return;
            }
            if (unit is not null && !isOpenLiquid)
            {
                // Baseline suitability for dry buildable ground (regolith / atmospheric intake if collisional).
                var hasAtmo = atmo.DensityKgPerCubicMetre is > 1e-4;
                suitability = ToByteScore(hasAtmo ? 0.40 : 0.28);
            }
        }
    }

    private static short ToByteScore(double normalized) =>
        (short)Math.Clamp((int)Math.Round(normalized * 255.0), 0, 255);

    /// <summary>
    /// Retrieves or builds a view tile with byte-budgeted LRU caching, single-flight coalescing
    /// across concurrent misses, and bounded worker/queue admission.
    /// </summary>
    public Task<CanonicalGeographyTile> GetTileAsync(PlanetaryGeography.PlanetaryWorld world, int level, int x, int y,
        string? scopeKey = null, CancellationToken cancellationToken = default, ResourceOverlayProjection? resourceOverlay = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        var description = world.Describe();
        if (!description.HasTerrain || world.Shape is null)
            throw new InvalidOperationException(description.Status ?? "Terrain is unavailable for this body.");
        CanonicalGeographyTile.ValidateAddress(level, x, y, description.MaxTileLevel);

        var key = BuildCacheKey(description.Version, level, x, y, scopeKey);
        if (TryGetCached(key, out var hit))
            return Task.FromResult(hit);

        cancellationToken.ThrowIfCancellationRequested();
        var created = false;
        var entry = inFlight.GetOrAdd(key, _ =>
        {
            created = true;
            return new Lazy<Task<CanonicalGeographyTile>>(() => BuildAndStoreAsync(key, world, level, x, y, resourceOverlay),
                LazyThreadSafetyMode.ExecutionAndPublication);
        });
        if (!created)
            Interlocked.Increment(ref coalesced);

        return entry.Value.WaitAsync(cancellationToken);
    }

    public void ClearCache()
    {
        lock (cacheGate)
        {
            entries.Clear();
            lru.Clear();
            residentBytes = 0;
        }
    }

    public PlanetaryLocalGeographyStats GetStats()
    {
        lock (cacheGate)
        {
            return new(
                entries.Count,
                residentBytes,
                options.MaxTileCacheBytes,
                Interlocked.Read(ref cacheHits),
                Interlocked.Read(ref cacheMisses),
                Interlocked.Read(ref evictions),
                Interlocked.Read(ref coalesced),
                Volatile.Read(ref activeWorkers),
                Volatile.Read(ref queuedRequests),
                Interlocked.Read(ref rejectedOverload));
        }
    }

    public static string? HydroName(PlanetaryWaterCoverage coverage) => coverage switch
    {
        PlanetaryWaterCoverage.Ocean => "ocean",
        PlanetaryWaterCoverage.InlandLiquid => "inlandLiquid",
        PlanetaryWaterCoverage.River => "river",
        PlanetaryWaterCoverage.GroundedIce => "groundedIce",
        PlanetaryWaterCoverage.FloatingIce => "floatingIce",
        PlanetaryWaterCoverage.Dry => "dry",
        _ => null,
    };

    private async Task<CanonicalGeographyTile> BuildAndStoreAsync(string key, PlanetaryGeography.PlanetaryWorld world,
        int level, int x, int y, ResourceOverlayProjection? resourceOverlay)
    {
        try
        {
            Interlocked.Increment(ref cacheMisses);
            var tile = await RunBoundedAsync(() => SampleTile(world, level, x, y, resourceOverlay: resourceOverlay), CancellationToken.None).ConfigureAwait(false);
            StoreCached(key, tile);
            return tile;
        }
        finally
        {
            inFlight.TryRemove(key, out _);
        }
    }

    private bool TryGetCached(string key, out CanonicalGeographyTile tile)
    {
        lock (cacheGate)
        {
            if (entries.TryGetValue(key, out var node))
            {
                lru.Remove(node);
                lru.AddFirst(node);
                Interlocked.Increment(ref cacheHits);
                tile = node.Value.Tile;
                return true;
            }
        }
        tile = null!;
        return false;
    }

    private void StoreCached(string key, CanonicalGeographyTile tile)
    {
        if (tile.EstimatedBytes > options.MaxTileCacheBytes)
            return;

        lock (cacheGate)
        {
            if (entries.TryGetValue(key, out var existing))
            {
                residentBytes -= existing.Value.Tile.EstimatedBytes;
                lru.Remove(existing);
                entries.Remove(key);
            }

            while (residentBytes + tile.EstimatedBytes > options.MaxTileCacheBytes && lru.Last is { } victim)
            {
                lru.RemoveLast();
                entries.Remove(victim.Value.Key);
                residentBytes -= victim.Value.Tile.EstimatedBytes;
                Interlocked.Increment(ref evictions);
            }

            var node = lru.AddFirst(new CacheEntry(key, tile));
            entries[key] = node;
            residentBytes += tile.EstimatedBytes;
        }
    }

    private static string BuildCacheKey(string worldVersion, int level, int x, int y, string? scopeKey) =>
        scopeKey is null
            ? FormattableString.Invariant($"{worldVersion}/{level}/{x}/{y}")
            : FormattableString.Invariant($"{scopeKey}|{worldVersion}/{level}/{x}/{y}");

    private static long EstimateTileBytes(int length, double[][][]? rivers, int[]? riverOrders = null,
        double[]? riverWidthsKm = null, bool hasEconomicOverlays = false)
    {
        // 3 double?[] arrays (16 B/elem) + 4 string?[] ref arrays (8 B/elem) + object/string overhead
        long bytes = length * (3L * 16 + 4L * 8) + 2_048;
        if (hasEconomicOverlays)
            bytes += length * (3L * sizeof(short) + 16L) + 128;
        if (rivers is not null)
        {
            foreach (var line in rivers)
                bytes += 32 + line.LongLength * 32;
        }
        if (riverOrders is not null)
            bytes += 24 + riverOrders.LongLength * sizeof(int);
        if (riverWidthsKm is not null)
            bytes += 24 + riverWidthsKm.LongLength * sizeof(double);
        return bytes;
    }

    public void Dispose() => workers.Dispose();

    private readonly record struct CacheEntry(string Key, CanonicalGeographyTile Tile);
}
