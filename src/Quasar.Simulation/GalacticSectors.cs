using System.Collections.Immutable;

namespace Quasar.Simulation;

/// <summary>Lightweight immutable summary of a star system in Sol-centered Galactic XYZ parsecs.</summary>
public sealed record SystemSummary(
    SystemId Id,
    string DisplayName,
    bool IsAuthored,
    SectorAddress Sector,
    uint? Slot,
    GalacticPosition Anchor,
    double RegionalAgeGyr,
    double RegionalMetallicityFeH);

/// <summary>Axis-aligned 3D bounding box in Sol-centered Galactic parsecs.</summary>
public readonly record struct GalacticBounds(Position3 MinParsecs, Position3 MaxParsecs)
{
    internal void Validate()
    {
        new CelestialState(MinParsecs, default).RequireFinite();
        new CelestialState(MaxParsecs, default).RequireFinite();
        if (MinParsecs.X > MaxParsecs.X || MinParsecs.Y > MaxParsecs.Y || MinParsecs.Z > MaxParsecs.Z)
            throw new ArgumentException("Galactic bounds min must be less than or equal to max on every axis.");
    }

    public bool Contains(Position3 pointParsecs) =>
        pointParsecs.X >= MinParsecs.X && pointParsecs.X <= MaxParsecs.X
        && pointParsecs.Y >= MinParsecs.Y && pointParsecs.Y <= MaxParsecs.Y
        && pointParsecs.Z >= MinParsecs.Z && pointParsecs.Z <= MaxParsecs.Z;
}

/// <summary>Spherical query volume in Sol-centered Galactic parsecs.</summary>
public readonly record struct GalacticSphere(Position3 CenterParsecs, double RadiusParsecs)
{
    internal void Validate()
    {
        new CelestialState(CenterParsecs, default).RequireFinite();
        if (!double.IsFinite(RadiusParsecs) || RadiusParsecs < 0)
            throw new ArgumentOutOfRangeException(nameof(RadiusParsecs), "Sphere radius must be finite and nonnegative.");
    }

    public bool Contains(Position3 pointParsecs) =>
        (Vector3d.From(pointParsecs) - Vector3d.From(CenterParsecs)).Length <= RadiusParsecs;
}

/// <summary>Paginated result of a bounded galactic query.</summary>
public sealed record SystemQueryPage(
    ImmutableArray<SystemSummary> Items,
    string? NextCursor,
    int SectorsScanned,
    bool Truncated);

/// <summary>Named playable and development region presets, kept distinct from exact-count benchmark fixtures.</summary>
public static class UniversePresets
{
    public const double LightYearsPerParsec = 3.261563777167433;
    public const double ParsecsPerLightYear = 1.0 / LightYearsPerParsec;
    public const double SolExclusionRadiusParsecs = 1.0;

    /// <summary>Owner-approved playable preset: 100 light-year Sol-centered sphere for single main-sequence systems.</summary>
    public static UniverseGenerationRegion Local100LightYears { get; } =
        new("sol-100ly-v1", radiusLightYears: 100, sampledSystemsPerCubicParsec: 0.04, sectorWidthLightYears: 10);

    /// <summary>Compact development preset (~35–45 systems around Sol) for fast local inspection.</summary>
    public static UniverseGenerationRegion DevSmall { get; } =
        new("dev-20ly-v1", radiusLightYears: 20, sampledSystemsPerCubicParsec: 0.04, sectorWidthLightYears: 10);

    /// <summary>Medium development preset (~300 systems around Sol).</summary>
    public static UniverseGenerationRegion DevMedium { get; } =
        new("dev-40ly-v1", radiusLightYears: 40, sampledSystemsPerCubicParsec: 0.04, sectorWidthLightYears: 10);

    public static UniverseManifest CreateManifest(UniverseSeed seed, UniverseGenerationRegion? region = null,
        long generationEpochTicks = 0, ImmutableArray<GenerationStagePin> additionalStages = default)
    {
        var stages = ImmutableArray.CreateBuilder<GenerationStagePin>();
        var extraNames = additionalStages.IsDefaultOrEmpty
            ? []
            : additionalStages.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        if (!extraNames.Contains(GalacticSectorRegistry.StageName))
            stages.Add(new(GalacticSectorRegistry.StageName, GalacticSectorRegistry.StageVersion, []));
        if (!extraNames.Contains(StellarGenerator.StageName))
            stages.Add(new(StellarGenerator.StageName, StellarGenerator.StageVersion, []));
        if (!extraNames.Contains(SystemFormationGenerator.StageName))
            stages.Add(new(SystemFormationGenerator.StageName, SystemFormationGenerator.StageVersion, []));
        if (!extraNames.Contains(SystemCatalogueBuilder.StageName))
            stages.Add(new(SystemCatalogueBuilder.StageName, SystemCatalogueBuilder.StageVersion, []));
        if (!extraNames.Contains(PlanetaryBackboneBuilder.StageName))
            stages.Add(new(PlanetaryBackboneBuilder.StageName, PlanetaryBackboneBuilder.StageVersion, []));
        if (!additionalStages.IsDefaultOrEmpty)
            stages.AddRange(additionalStages);
        return new(seed, region ?? Local100LightYears, generationEpochTicks, UniverseManifest.CurrentIdentityVersion, stages.ToImmutable());
    }
}

/// <summary>Lazy, bounded-cache 3D sector sampler and spatial query registry over a pinned UniverseManifest.</summary>
public sealed class GalacticSectorRegistry
{
    public const string StageName = "galactic-sectors";
    public const uint StageVersion = 1;
    public const int MaxSlotsPerSector = 24;
    public const int DefaultMaxCachedSectors = 512;
    public const int DefaultMaxSectorsPerQuery = 4096;
    public const int MaxPageLimit = 1000;

    public static SystemSummary AuthoredSol { get; } = new(
        SystemId.Authored("sol"),
        "Sol",
        IsAuthored: true,
        new(0, 0, 0),
        Slot: null,
        new(default),
        RegionalAgeGyr: 4.6,
        RegionalMetallicityFeH: 0.0);

    private readonly Lock gate = new();
    private readonly Dictionary<SectorAddress, LinkedListNode<CachedSector>> cache = [];
    private readonly LinkedList<CachedSector> recent = new();
    private readonly int maxCachedSectors;
    private readonly double radiusParsecs;
    private readonly double sectorWidthParsecs;
    private readonly double expectedPerSector;
    private readonly int minSectorIndex;
    private readonly int maxSectorIndex;
    private long evictions;

    public GalacticSectorRegistry(UniverseManifest manifest, int maxCachedSectors = DefaultMaxCachedSectors)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCachedSectors, 1);
        manifest.RequireStage(StageName, StageVersion);

        Manifest = manifest;
        this.maxCachedSectors = maxCachedSectors;
        radiusParsecs = manifest.Region.RadiusLightYears * UniversePresets.ParsecsPerLightYear;
        sectorWidthParsecs = manifest.Region.SectorWidthLightYears * UniversePresets.ParsecsPerLightYear;
        var cellVolumePc3 = sectorWidthParsecs * sectorWidthParsecs * sectorWidthParsecs;
        expectedPerSector = manifest.Region.SampledSystemsPerCubicParsec * cellVolumePc3;
        minSectorIndex = FloorIndex(-radiusParsecs);
        maxSectorIndex = FloorIndex(radiusParsecs);
    }

    public UniverseManifest Manifest { get; }
    public double GenerationRadiusParsecs => radiusParsecs;
    public double SectorWidthParsecs => sectorWidthParsecs;

    public int CachedSectorCount
    {
        get { lock (gate) return cache.Count; }
    }

    public long CacheEvictions
    {
        get { lock (gate) return evictions; }
    }

    /// <summary>Map any finite 3D Galactic coordinate (including outside the generation volume) to its half-open lattice sector.</summary>
    public SectorAddress SectorOf(Position3 pointParsecs)
    {
        new CelestialState(pointParsecs, default).RequireFinite();
        return new(FloorIndex(pointParsecs.X), FloorIndex(pointParsecs.Y), FloorIndex(pointParsecs.Z));
    }

    public GalacticBounds SectorBounds(SectorAddress sector) => new(
        new(sector.X * sectorWidthParsecs, sector.Y * sectorWidthParsecs, sector.Z * sectorWidthParsecs),
        new((sector.X + 1) * sectorWidthParsecs, (sector.Y + 1) * sectorWidthParsecs, (sector.Z + 1) * sectorWidthParsecs));

    public bool IsWithinGenerationLattice(SectorAddress sector) =>
        sector.X >= minSectorIndex && sector.X <= maxSectorIndex
        && sector.Y >= minSectorIndex && sector.Y <= maxSectorIndex
        && sector.Z >= minSectorIndex && sector.Z <= maxSectorIndex;

    /// <summary>Return all systems anchored in the specified sector, sorted by SystemId. Out-of-region sectors return empty.</summary>
    public ImmutableArray<SystemSummary> GetSector(SectorAddress sector)
    {
        if (!IsWithinGenerationLattice(sector))
            return [];

        lock (gate)
        {
            if (cache.TryGetValue(sector, out var existing))
            {
                recent.Remove(existing);
                recent.AddFirst(existing);
                return existing.Value.Systems;
            }
        }

        var generated = GenerateSector(sector);

        lock (gate)
        {
            if (cache.TryGetValue(sector, out var existing))
            {
                recent.Remove(existing);
                recent.AddFirst(existing);
                return existing.Value.Systems;
            }

            while (cache.Count >= maxCachedSectors && recent.Last is { } oldest)
            {
                cache.Remove(oldest.Value.Address);
                recent.RemoveLast();
                evictions++;
            }

            var node = recent.AddFirst(new CachedSector(sector, generated));
            cache.Add(sector, node);
            return generated;
        }
    }

    public SystemSummary? TryGetSystem(SystemId id, SectorAddress sector)
    {
        ArgumentException.ThrowIfNullOrEmpty(id.Value, nameof(id));
        foreach (var summary in GetSector(sector))
            if (summary.Id == id)
                return summary;
        return null;
    }

    public SystemQueryPage FindInBounds(GalacticBounds bounds, int limit = 200, string? cursor = null,
        int maxSectors = DefaultMaxSectorsPerQuery)
    {
        bounds.Validate();
        ValidateQueryLimits(limit, maxSectors);
        return QueryVolume(bounds, point => bounds.Contains(point), limit, cursor, maxSectors);
    }

    public SystemQueryPage FindInSphere(GalacticSphere sphere, int limit = 200, string? cursor = null,
        int maxSectors = DefaultMaxSectorsPerQuery)
    {
        sphere.Validate();
        ValidateQueryLimits(limit, maxSectors);
        var box = new GalacticBounds(
            new(sphere.CenterParsecs.X - sphere.RadiusParsecs, sphere.CenterParsecs.Y - sphere.RadiusParsecs, sphere.CenterParsecs.Z - sphere.RadiusParsecs),
            new(sphere.CenterParsecs.X + sphere.RadiusParsecs, sphere.CenterParsecs.Y + sphere.RadiusParsecs, sphere.CenterParsecs.Z + sphere.RadiusParsecs));
        return QueryVolume(box, point => sphere.Contains(point), limit, cursor, maxSectors);
    }

    public ImmutableArray<SystemSummary> FindNearest(Position3 centerParsecs, double maxRadiusParsecs,
        int count = 10, int maxSectors = DefaultMaxSectorsPerQuery)
    {
        var sphere = new GalacticSphere(centerParsecs, maxRadiusParsecs);
        sphere.Validate();
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MaxPageLimit);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSectors, 1);

        var matches = new List<(double Distance, SystemSummary Summary)>();
        var box = new GalacticBounds(
            new(centerParsecs.X - maxRadiusParsecs, centerParsecs.Y - maxRadiusParsecs, centerParsecs.Z - maxRadiusParsecs),
            new(centerParsecs.X + maxRadiusParsecs, centerParsecs.Y + maxRadiusParsecs, centerParsecs.Z + maxRadiusParsecs));

        var (_, _) = ScanBox(box, maxSectors, summary =>
        {
            var distance = (Vector3d.From(summary.Anchor.AnchorParsecs) - Vector3d.From(centerParsecs)).Length;
            if (distance <= maxRadiusParsecs)
                matches.Add((distance, summary));
        });

        return
        [
            .. matches
                .OrderBy(entry => entry.Distance)
                .ThenBy(entry => entry.Summary.Id.Value, StringComparer.Ordinal)
                .Take(count)
                .Select(entry => entry.Summary)
        ];
    }

    private SystemQueryPage QueryVolume(GalacticBounds box, Func<Position3, bool> predicate,
        int limit, string? cursor, int maxSectors)
    {
        var matches = new List<SystemSummary>();
        var (scanned, truncatedBySectors) = ScanBox(box, maxSectors, summary =>
        {
            if (predicate(summary.Anchor.AnchorParsecs))
                matches.Add(summary);
        });

        matches.Sort((a, b) => StringComparer.Ordinal.Compare(a.Id.Value, b.Id.Value));

        var startIndex = 0;
        if (!string.IsNullOrEmpty(cursor))
        {
            while (startIndex < matches.Count && StringComparer.Ordinal.Compare(matches[startIndex].Id.Value, cursor) <= 0)
                startIndex++;
        }

        var remaining = matches.Count - startIndex;
        var take = Math.Min(limit, remaining);
        var items = take <= 0
            ? ImmutableArray<SystemSummary>.Empty
            : [.. matches.GetRange(startIndex, take)];
        var hasMore = remaining > take;
        var nextCursor = hasMore ? items[^1].Id.Value : null;
        return new(items, nextCursor, scanned, truncatedBySectors);
    }

    private (int SectorsScanned, bool Truncated) ScanBox(GalacticBounds box, int maxSectors, Action<SystemSummary> onSystem)
    {
        var minX = Math.Max(minSectorIndex, FloorIndex(box.MinParsecs.X));
        var maxX = Math.Min(maxSectorIndex, FloorIndex(box.MaxParsecs.X));
        var minY = Math.Max(minSectorIndex, FloorIndex(box.MinParsecs.Y));
        var maxY = Math.Min(maxSectorIndex, FloorIndex(box.MaxParsecs.Y));
        var minZ = Math.Max(minSectorIndex, FloorIndex(box.MinParsecs.Z));
        var maxZ = Math.Min(maxSectorIndex, FloorIndex(box.MaxParsecs.Z));

        if (minX > maxX || minY > maxY || minZ > maxZ)
            return (0, false);

        var scanned = 0;
        for (var x = minX; x <= maxX; x++)
        {
            for (var y = minY; y <= maxY; y++)
            {
                for (var z = minZ; z <= maxZ; z++)
                {
                    if (scanned >= maxSectors)
                        return (scanned, true);
                    scanned++;
                    foreach (var summary in GetSector(new(x, y, z)))
                        onSystem(summary);
                }
            }
        }

        return (scanned, false);
    }

    private ImmutableArray<SystemSummary> GenerateSector(SectorAddress sector)
    {
        var results = ImmutableArray.CreateBuilder<SystemSummary>();
        if (sector == AuthoredSol.Sector)
            results.Add(AuthoredSol);

        if (expectedPerSector > 0)
        {
            var countRandom = Manifest.RandomFor(sector, StageName, "sector-count");
            var candidateCount = SampleBoundedPoisson(expectedPerSector, countRandom.UnitInterval(0), MaxSlotsPerSector);
            if (candidateCount > 0)
            {
                var positionRandom = Manifest.RandomFor(sector, StageName, "sector-positions");
                var envRandom = Manifest.RandomFor(sector, StageName, "sector-environment");
                var originX = sector.X * sectorWidthParsecs;
                var originY = sector.Y * sectorWidthParsecs;
                var originZ = sector.Z * sectorWidthParsecs;

                for (uint slot = 0; slot < (uint)candidateCount; slot++)
                {
                    // Assign stable identity before geometric filtering or sorting.
                    var address = new SystemAddress(sector, slot);
                    var id = Manifest.SystemIdAt(address);

                    var px = originX + positionRandom.UnitInterval((ulong)slot * 3 + 0) * sectorWidthParsecs;
                    var py = originY + positionRandom.UnitInterval((ulong)slot * 3 + 1) * sectorWidthParsecs;
                    var pz = originZ + positionRandom.UnitInterval((ulong)slot * 3 + 2) * sectorWidthParsecs;
                    var distanceFromSol = Math.Sqrt(px * px + py * py + pz * pz);

                    if (distanceFromSol > radiusParsecs || distanceFromSol < UniversePresets.SolExclusionRadiusParsecs)
                        continue;

                    // Gentle vertical |Z| disk gradient plus regional scatter for downstream stellar sampling (F2).
                    var zFactor = Math.Min(1.0, Math.Abs(pz) / 300.0);
                    var ageDraw = envRandom.UnitInterval((ulong)slot * 2 + 0);
                    var metalDraw = envRandom.UnitInterval((ulong)slot * 2 + 1);
                    var ageGyr = Math.Clamp(1.0 + ageDraw * 9.0 + zFactor * 2.0, 0.5, 12.0);
                    var feH = Math.Clamp(-0.55 + metalDraw * 0.90 - zFactor * 0.20, -1.0, 0.5);

                    var label = "QS-" + id.Value["generated/".Length..("generated/".Length + 8)].ToUpperInvariant();
                    results.Add(new(id, label, IsAuthored: false, sector, slot, new(new(px, py, pz)), ageGyr, feH));
                }
            }
        }

        results.Sort((a, b) => StringComparer.Ordinal.Compare(a.Id.Value, b.Id.Value));
        return results.ToImmutable();
    }

    private int FloorIndex(double coordinateParsecs) =>
        checked((int)Math.Floor(coordinateParsecs / sectorWidthParsecs));

    private static int SampleBoundedPoisson(double lambda, double u, int cap)
    {
        if (lambda <= 0) return 0;
        var threshold = Math.Clamp(u, 0.0, 1.0 - 1e-15);
        var p = Math.Exp(-lambda);
        var cumulative = p;
        for (var k = 0; k < cap; k++)
        {
            if (threshold < cumulative)
                return k;
            p *= lambda / (k + 1);
            cumulative += p;
        }
        return cap;
    }

    private static void ValidateQueryLimits(int limit, int maxSectors)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MaxPageLimit);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSectors, 1);
    }

    private sealed record CachedSector(SectorAddress Address, ImmutableArray<SystemSummary> Systems);
}

/// <summary>
/// Separate exact-count anchor fixture for controlled 10 / 100 / 1,000 / 10,000 system benchmarks.
/// Intentionally decoupled from playable spatial density presets.
/// </summary>
public static class GalacticExactCountFixture
{
    public static ImmutableArray<SystemSummary> Create(UniverseManifest manifest, int systemCount)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentOutOfRangeException.ThrowIfLessThan(systemCount, 1);
        manifest.RequireStage(GalacticSectorRegistry.StageName, GalacticSectorRegistry.StageVersion);

        var result = ImmutableArray.CreateBuilder<SystemSummary>(systemCount);
        result.Add(GalacticSectorRegistry.AuthoredSol);
        if (systemCount == 1)
            return result.MoveToImmutable();

        var sectorWidthPc = manifest.Region.SectorWidthLightYears * UniversePresets.ParsecsPerLightYear;
        var radiusPc = manifest.Region.RadiusLightYears * UniversePresets.ParsecsPerLightYear;
        var rng = manifest.RandomFor(new SectorAddress(0, 0, 0), GalacticSectorRegistry.StageName, "exact-count-fixture");

        for (var index = 1; index < systemCount; index++)
        {
            var u = rng.UnitInterval((ulong)index * 5 + 0);
            var v = rng.UnitInterval((ulong)index * 5 + 1);
            var w = rng.UnitInterval((ulong)index * 5 + 2);
            var ageDraw = rng.UnitInterval((ulong)index * 5 + 3);
            var metalDraw = rng.UnitInterval((ulong)index * 5 + 4);

            var rMin3 = Math.Pow(UniversePresets.SolExclusionRadiusParsecs, 3);
            var rMax3 = Math.Max(rMin3 + 1.0, Math.Pow(radiusPc, 3));
            var r = Math.Cbrt(rMin3 + u * (rMax3 - rMin3));
            var cosTheta = 2.0 * v - 1.0;
            var sinTheta = Math.Sqrt(Math.Max(0.0, 1.0 - cosTheta * cosTheta));
            var phi = Math.Tau * w;
            var position = new Position3(r * sinTheta * Math.Cos(phi), r * sinTheta * Math.Sin(phi), r * cosTheta);
            var sector = new SectorAddress(
                checked((int)Math.Floor(position.X / sectorWidthPc)),
                checked((int)Math.Floor(position.Y / sectorWidthPc)),
                checked((int)Math.Floor(position.Z / sectorWidthPc)));

            var slot = (uint)index;
            var id = manifest.SystemIdAt(new(sector, slot));
            var label = "QF-" + id.Value["generated/".Length..("generated/".Length + 8)].ToUpperInvariant();
            result.Add(new(id, label, IsAuthored: false, sector, slot, new(position),
                1.0 + ageDraw * 9.0, -0.55 + metalDraw * 0.90));
        }

        result.Sort((a, b) => StringComparer.Ordinal.Compare(a.Id.Value, b.Id.Value));
        return result.ToImmutable();
    }
}
