using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Quasar.Simulation;

public enum BackboneTopologyKind { CubedSphere, LatitudeLongitude }

/// <summary>Compact canonical global backbone cell (28 bytes raw).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct BackboneCell(
    float ElevationKm,
    float LiquidSurfaceKm,
    float IceThicknessKm,
    int DownstreamCell,
    int FlowAccumulation,
    byte HydroClass,
    byte ProvinceId,
    byte RegionBand,
    byte Flags);

/// <summary>
/// Immutable, globally shared planetary grid topology (unit-sphere cell directions and 4-neighbor adjacency)
/// keyed by (topology, resolution). Shared across all planets in the galaxy to eliminate duplicate per-planet
/// neighbor tables and geometry reconstruction cost.
/// </summary>
public sealed class PlanetaryGridTopology
{
    private static readonly ConcurrentDictionary<(BackboneTopologyKind Topology, int Resolution), PlanetaryGridTopology> SharedCache = new();

    private readonly Vector3d[] directions;
    private readonly int[] neighbors;

    private PlanetaryGridTopology(BackboneTopologyKind topology, int resolution, int stride, Vector3d[] directions, int[] neighbors)
    {
        Topology = topology;
        Resolution = resolution;
        Stride = stride;
        CellCount = directions.Length;
        this.directions = directions;
        this.neighbors = neighbors;
        AreaRatio = PlanetaryBackbone.CellAreaRatio(topology, resolution);
        EstimatedSharedBytes = checked(
            (long)directions.Length * Marshal.SizeOf<Vector3d>()
            + (long)neighbors.Length * sizeof(int)
            + 256);
    }

    public BackboneTopologyKind Topology { get; }
    public int Resolution { get; }
    public int Stride { get; }
    public int CellCount { get; }
    public double AreaRatio { get; }
    public long EstimatedSharedBytes { get; }

    internal ReadOnlySpan<Vector3d> Directions => directions;
    public ReadOnlySpan<int> NeighborsOf(int index) => neighbors.AsSpan(index * 4, 4);

    /// <summary>Returns the cached immutable topology shared by all planets with this (topology, resolution).</summary>
    public static PlanetaryGridTopology Get(BackboneTopologyKind topology, int resolution)
    {
        if (resolution is < 8 or > 128)
            throw new ArgumentOutOfRangeException(nameof(resolution), "Backbone resolution must lie within [8, 128].");

        return SharedCache.GetOrAdd((topology, resolution), static key => Build(key.Topology, key.Resolution));
    }

    /// <summary>Returns the (face, minU, maxU, minV, maxV) gnomonic cube-face bounds of a cubed-sphere cell.</summary>
    public static (double MinU, double MaxU, double MinV, double MaxV) CubedSphereCellUvBounds(int resolution, int i, int j)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(resolution, 1);
        if ((uint)i >= (uint)resolution)
            throw new ArgumentOutOfRangeException(nameof(i));
        if ((uint)j >= (uint)resolution)
            throw new ArgumentOutOfRangeException(nameof(j));

        var step = 2.0 / resolution;
        var minU = -1.0 + i * step;
        var minV = -1.0 + j * step;
        return (minU, minU + step, minV, minV + step);
    }

    /// <summary>Maps a cubed-sphere face index and (u, v) in [-1, 1] to a linear cell index.</summary>
    public static int CubedSphereCellIndex(int resolution, int face, double u, double v)
    {
        var i = Math.Clamp((int)Math.Floor((u * 0.5 + 0.5) * resolution), 0, resolution - 1);
        var j = Math.Clamp((int)Math.Floor((v * 0.5 + 0.5) * resolution), 0, resolution - 1);
        return (face * resolution + j) * resolution + i;
    }

    private static PlanetaryGridTopology Build(BackboneTopologyKind topology, int resolution)
    {
        int stride;
        int cellCount;
        if (topology == BackboneTopologyKind.CubedSphere)
        {
            stride = resolution;
            cellCount = 6 * resolution * resolution;
            var dirs = new Vector3d[cellCount];
            var nbrs = new int[cellCount * 4];
            BuildCubedSphereGeometry(resolution, dirs, nbrs);
            return new(topology, resolution, stride, dirs, nbrs);
        }
        else
        {
            stride = resolution * 2;
            cellCount = resolution * stride;
            var dirs = new Vector3d[cellCount];
            var nbrs = new int[cellCount * 4];
            BuildLatLonGeometry(resolution, stride, dirs, nbrs);
            return new(topology, resolution, stride, dirs, nbrs);
        }
    }

    private static void BuildCubedSphereGeometry(int n, Vector3d[] directions, int[] neighbors)
    {
        var step = 2.0 / n;
        for (var face = 0; face < 6; face++)
        {
            for (var j = 0; j < n; j++)
            {
                var v = -1.0 + (j + 0.5) * step;
                for (var i = 0; i < n; i++)
                {
                    var u = -1.0 + (i + 0.5) * step;
                    var idx = (face * n + j) * n + i;
                    directions[idx] = PlanetaryBackbone.DirectionFromFaceUv(face, u, v);

                    neighbors[idx * 4 + 0] = ResolveCubeNeighbor(face, i - 1, j, u - step, v, n);
                    neighbors[idx * 4 + 1] = ResolveCubeNeighbor(face, i + 1, j, u + step, v, n);
                    neighbors[idx * 4 + 2] = ResolveCubeNeighbor(face, i, j - 1, u, v - step, n);
                    neighbors[idx * 4 + 3] = ResolveCubeNeighbor(face, i, j + 1, u, v + step, n);
                }
            }
        }
    }

    private static int ResolveCubeNeighbor(int face, int ni, int nj, double nu, double nv, int n)
    {
        if (ni >= 0 && ni < n && nj >= 0 && nj < n)
            return (face * n + nj) * n + ni;

        var dir = PlanetaryBackbone.DirectionFromFaceUv(face, nu, nv);
        var (nf, fu, fv) = PlanetaryBackbone.FaceUvFromDirection(dir);
        return CubedSphereCellIndex(n, nf, fu, fv);
    }

    private static void BuildLatLonGeometry(int rows, int cols, Vector3d[] directions, int[] neighbors)
    {
        for (var r = 0; r < rows; r++)
        {
            var lat = Math.PI * (0.5 - (r + 0.5) / rows);
            for (var c = 0; c < cols; c++)
            {
                var lon = Math.Tau * ((c + 0.5) / cols - 0.5);
                var idx = r * cols + c;
                directions[idx] = PlanetaryBackbone.DirectionFromGeodetic(new(lat, lon, 0));
                neighbors[idx * 4 + 0] = r * cols + (c - 1 + cols) % cols;
                neighbors[idx * 4 + 1] = r * cols + (c + 1) % cols;
                neighbors[idx * 4 + 2] = r > 0 ? (r - 1) * cols + c : r * cols + (c + cols / 2) % cols;
                neighbors[idx * 4 + 3] = r < rows - 1 ? (r + 1) * cols + c : r * cols + (c + cols / 2) % cols;
            }
        }
    }
}

/// <summary>Canonical global relief, drainage, hydrology, and geology backbone for a generated solid body.</summary>
public sealed class PlanetaryBackbone
{
    private const byte FlagHasLiquid = 1;
    private const byte LiquidShift = 2;
    private const byte LiquidMask = 0x3 << LiquidShift;
    private readonly BackboneCell[] cells;
    private readonly PlanetaryGridTopology gridTopology;
    private double[][][]? cachedRiverLines;

    internal static byte EncodeLiquidFlags(bool hasLiquid, PlanetaryLiquid liquid) =>
        hasLiquid ? (byte)(FlagHasLiquid | (((int)liquid & 0x3) << LiquidShift)) : (byte)0;

    public static PlanetaryLiquid LiquidOf(BackboneCell cell) =>
        ((cell.Flags & LiquidMask) >> LiquidShift) switch
        {
            1 => PlanetaryLiquid.Brine,
            2 => PlanetaryLiquid.Methane,
            3 => PlanetaryLiquid.Ethane,
            _ => PlanetaryLiquid.Water,
        };

    internal PlanetaryBackbone(
        PlanetaryGenerationDescriptor descriptor,
        ulong seed,
        PlanetaryGridTopology gridTopology,
        double seaLevelKm,
        double oceanFraction,
        BackboneCell[] cells)
    {
        Descriptor = descriptor;
        Seed = seed;
        this.gridTopology = gridTopology;
        SeaLevelKm = seaLevelKm;
        OceanFraction = oceanFraction;
        this.cells = cells;
        // Grid topology (directions + 4-neighbor adjacency) is immutable and shared across all planets.
        EstimatedRetainedBytes = checked(
            cells.Length * Marshal.SizeOf<BackboneCell>()
            + 256);
    }

    public PlanetaryGenerationDescriptor Descriptor { get; }
    public ulong Seed { get; }
    public PlanetaryGridTopology GridTopology => gridTopology;
    public BackboneTopologyKind Topology => gridTopology.Topology;
    public int Resolution => gridTopology.Resolution;
    public int CellCount => cells.Length;
    public long EstimatedRetainedBytes { get; }
    public double SeaLevelKm { get; }
    public double OceanFraction { get; }

    public BackboneCell GetCell(int index) => cells[index];

    public ReadOnlySpan<int> NeighborsOf(int index) => gridTopology.NeighborsOf(index);

    public int CellIndexAt(GeodeticPosition location)
    {
        location = PlanetaryCoordinates.Normalize(location);
        if (Topology == BackboneTopologyKind.LatitudeLongitude)
        {
            var rows = Resolution;
            var cols = gridTopology.Stride;
            var row = Math.Clamp((int)Math.Floor((0.5 - location.LatitudeRadians / Math.PI) * rows), 0, rows - 1);
            var col = ((int)Math.Floor((location.LongitudeRadians / Math.Tau + 0.5) * cols) % cols + cols) % cols;
            return row * cols + col;
        }

        var dir = DirectionFromGeodetic(location);
        var (face, u, v) = FaceUvFromDirection(dir);
        return PlanetaryGridTopology.CubedSphereCellIndex(Resolution, face, u, v);
    }

    /// <summary>Canonical surface sample independent of display LOD.</summary>
    public GeographySurface SampleCanonicalSurface(GeodeticPosition location, double? displaySpacingKm = null)
    {
        location = PlanetaryCoordinates.Normalize(location);
        var cell = cells[CellIndexAt(location)];
        var dir = DirectionFromGeodetic(location);

        // Evaluate the continuous spherical base relief instead of nearest-cell step values so
        // zooming in never produces square cube-cell plateaus or stair-stepped contours.
        var baseElevation = PlanetaryBackboneBuilder.EvaluateBaseElevationKm(dir, Seed, Descriptor.EnvironmentClass);
        var radiusKm = Descriptor.EquatorialRadiusKm;
        var spanKm = Math.Max(40.0, radiusKm * Math.PI / (Resolution * 2.0));
        double fineAmp;
        if (OceanFraction > 0)
        {
            var t = Math.Clamp((baseElevation - SeaLevelKm) / 0.35, 0.0, 1.0);
            var smooth = t * t * (3.0 - 2.0 * t);
            fineAmp = 0.14 * smooth;
        }
        else
        {
            fineAmp = 0.14;
        }
        var detail = fineAmp > 0 ? fineAmp * BackboneNoise.FractalDetail(dir, radiusKm, spanKm, Seed, displaySpacingKm) : 0.0;
        var elevation = baseElevation + detail;

        // Continuous ocean/coastline consistency: use LOD-independent smooth baseElevation so coastlines
        // match contours cleanly without square cell steps AND never flip hydro class across display LODs.
        var hydroClass = cell.HydroClass;
        double? liquidSurface = (cell.Flags & FlagHasLiquid) != 0 ? cell.LiquidSurfaceKm : null;
        if (OceanFraction > 0 && hydroClass is (byte)PlanetaryWaterCoverage.Ocean or (byte)PlanetaryWaterCoverage.Dry)
        {
            if (baseElevation <= SeaLevelKm)
            {
                hydroClass = (byte)PlanetaryWaterCoverage.Ocean;
                liquidSurface ??= SeaLevelKm;
            }
            else if (hydroClass == (byte)PlanetaryWaterCoverage.Ocean)
            {
                hydroClass = (byte)PlanetaryWaterCoverage.Dry;
                liquidSurface = null;
            }
        }
        var bedrock = cell.IceThicknessKm > 0 ? elevation - cell.IceThicknessKm : elevation;
        return new(elevation, elevation, GeographyEvidence.Synthetic, bedrock, hydroClass, liquidSurface);
    }

    public GeodeticPosition CellCenterGeodetic(int index)
    {
        if (Topology == BackboneTopologyKind.LatitudeLongitude)
        {
            var stride = gridTopology.Stride;
            var r = index / stride;
            var c = index % stride;
            var lat = Math.PI * (0.5 - (r + 0.5) / Resolution);
            var lon = Math.Tau * ((c + 0.5) / stride - 0.5);
            return new(lat, lon, cells[index].ElevationKm);
        }
        var dir = gridTopology.Directions[index];
        return new(Math.Asin(Math.Clamp(dir.Z, -1.0, 1.0)), Math.Atan2(dir.Y, dir.X), cells[index].ElevationKm);
    }

    /// <summary>Traces connected river channels from the canonical Priority-Flood drainage graph, clipped to a tile box.</summary>
    public double[][][]? ExtractMappedRivers(double westDeg, double southDeg, double eastDeg, double northDeg)
    {
        if (OceanFraction <= 0) return null;
        var all = cachedRiverLines ??= BuildRiverPolylines();
        if (all.Length == 0) return null;

        var filtered = new List<double[][]>();
        foreach (var line in all)
        {
            var hits = false;
            foreach (var pt in line)
            {
                if (pt[0] >= westDeg - 2.0 && pt[0] <= eastDeg + 2.0 && pt[1] >= southDeg - 2.0 && pt[1] <= northDeg + 2.0)
                {
                    hits = true;
                    break;
                }
            }
            if (hits) filtered.Add(line);
        }
        return filtered.Count > 0 ? [.. filtered] : null;
    }

    public string? MappedRiverNear(GeodeticPosition location)
    {
        if (OceanFraction <= 0) return null;
        var idx = CellIndexAt(location);
        var cell = cells[idx];
        if (cell.HydroClass == (byte)PlanetaryWaterCoverage.River)
            return $"Drainage Channel #{(idx % 97) + 1} (basin flow {cell.FlowAccumulation})";
        var nbrs = NeighborsOf(idx);
        for (var k = 0; k < nbrs.Length; k++)
        {
            var ni = nbrs[k];
            if (ni >= 0 && cells[ni].HydroClass == (byte)PlanetaryWaterCoverage.River)
                return $"Nearby Drainage Channel #{(ni % 97) + 1} (basin flow {cells[ni].FlowAccumulation})";
        }
        return null;
    }

    private double[][][] BuildRiverPolylines()
    {
        // Identify river headwaters (river cells with no upstream river neighbor flowing into them)
        var hasUpstreamRiver = new bool[cells.Length];
        for (var i = 0; i < cells.Length; i++)
        {
            if (cells[i].HydroClass != (byte)PlanetaryWaterCoverage.River) continue;
            var d = cells[i].DownstreamCell;
            if (d >= 0 && d < cells.Length && cells[d].HydroClass == (byte)PlanetaryWaterCoverage.River)
                hasUpstreamRiver[d] = true;
        }

        var lines = new List<double[][]>();
        var visitedSegment = new HashSet<long>();
        for (var i = 0; i < cells.Length; i++)
        {
            if (cells[i].HydroClass != (byte)PlanetaryWaterCoverage.River || hasUpstreamRiver[i]) continue;
            var pts = new List<double[]>();
            var cur = i;
            var guard = 0;
            while (cur >= 0 && cur < cells.Length && guard++ < 128)
            {
                var geo = CellCenterGeodetic(cur);
                var lonDeg = double.RadiansToDegrees(geo.LongitudeRadians);
                var latDeg = double.RadiansToDegrees(geo.LatitudeRadians);
                if (pts.Count > 0 && Math.Abs(lonDeg - pts[^1][0]) > 90.0)
                {
                    // Split cleanly across the antimeridian so polylines never wrap horizontally across the map.
                    if (pts.Count >= 2) lines.Add([.. pts]);
                    pts = [[lonDeg, latDeg]];
                }
                else
                {
                    pts.Add([lonDeg, latDeg]);
                }

                var next = cells[cur].DownstreamCell;
                if (next < 0 || next >= cells.Length) break;
                var edgeKey = ((long)cur << 20) | (uint)next;
                if (!visitedSegment.Add(edgeKey)) break;
                if (cells[next].HydroClass is (byte)PlanetaryWaterCoverage.Ocean or (byte)PlanetaryWaterCoverage.FloatingIce or (byte)PlanetaryWaterCoverage.InlandLiquid)
                {
                    var mouth = CellCenterGeodetic(next);
                    var mLon = double.RadiansToDegrees(mouth.LongitudeRadians);
                    var mLat = double.RadiansToDegrees(mouth.LatitudeRadians);
                    if (Math.Abs(mLon - pts[^1][0]) <= 90.0)
                        pts.Add([mLon, mLat]);
                    break;
                }
                cur = next;
            }
            if (pts.Count >= 2) lines.Add([.. pts]);
        }
        return [.. lines];
    }

    public bool VerifyAcyclicDrainage()
    {
        var state = new byte[cells.Length]; // 0 = unvisited, 1 = visiting, 2 = done
        for (var i = 0; i < cells.Length; i++)
        {
            if (state[i] != 0) continue;
            var cursor = i;
            var trail = new List<int>();
            while (cursor >= 0 && state[cursor] == 0)
            {
                state[cursor] = 1;
                trail.Add(cursor);
                cursor = cells[cursor].DownstreamCell;
            }
            if (cursor >= 0 && state[cursor] == 1)
                return false;
            foreach (var node in trail) state[node] = 2;
        }
        return true;
    }

    internal static Vector3d DirectionFromGeodetic(GeodeticPosition location)
    {
        var (sinLat, cosLat) = Math.SinCos(location.LatitudeRadians);
        var (sinLon, cosLon) = Math.SinCos(location.LongitudeRadians);
        return new(cosLat * cosLon, cosLat * sinLon, sinLat);
    }

    internal static Vector3d DirectionFromFaceUv(int face, double u, double v)
    {
        var raw = face switch
        {
            0 => new Vector3d(1, u, v),   // +X
            1 => new Vector3d(-1, -u, v), // -X
            2 => new Vector3d(-u, 1, v),  // +Y
            3 => new Vector3d(u, -1, v),  // -Y
            4 => new Vector3d(u, v, 1),   // +Z
            _ => new Vector3d(u, -v, -1), // -Z
        };
        var len = raw.Length;
        return new(raw.X / len, raw.Y / len, raw.Z / len);
    }

    internal static (int Face, double U, double V) FaceUvFromDirection(Vector3d d)
    {
        var ax = Math.Abs(d.X);
        var ay = Math.Abs(d.Y);
        var az = Math.Abs(d.Z);
        if (ax >= ay && ax >= az)
            return d.X >= 0 ? (0, d.Y / ax, d.Z / ax) : (1, -d.Y / ax, d.Z / ax);
        if (ay >= ax && ay >= az)
            return d.Y >= 0 ? (2, -d.X / ay, d.Z / ay) : (3, d.X / ay, d.Z / ay);
        return d.Z >= 0 ? (4, d.X / az, d.Y / az) : (5, d.X / az, -d.Y / az);
    }

    public static double CellAreaRatio(BackboneTopologyKind topology, int resolution)
    {
        if (topology == BackboneTopologyKind.LatitudeLongitude)
        {
            var dLat = Math.PI / resolution;
            var poleCos = Math.Cos(Math.PI / 2.0 - dLat * 0.5);
            var eqCos = Math.Cos(dLat * 0.5);
            return eqCos / Math.Max(1e-9, poleCos);
        }

        // Gnomonic cube-sphere differential area scales as (1 + u^2 + v^2)^(-3/2): center=1, corner=3^(-3/2) => ratio 3*sqrt(3) ≈ 5.2;
        // at cell centers (max u,v = 1 - 1/N) it stays bounded well below lat/lon polar collapse.
        var maxCoord = 1.0 - 1.0 / resolution;
        var minArea = Math.Pow(1.0 + 2.0 * maxCoord * maxCoord, -1.5);
        var maxArea = Math.Pow(1.0 + 2.0 / (resolution * (double)resolution), -1.5);
        return maxArea / minArea;
    }
}

/// <summary>Builds canonical planetary environment backbones for generated solid bodies (stage: planetary-environment v1).</summary>
public static class PlanetaryBackboneBuilder
{
    public const string StageName = "planetary-environment";
    public const uint StageVersion = 1;
    public const int DefaultCubedSphereFaceSize = 32;
    private const byte FlagHasLiquid = 1;

    public static PlanetaryBackbone Build(UniverseManifest manifest, PlanetaryGenerationDescriptor descriptor,
        BackboneTopologyKind topology = BackboneTopologyKind.CubedSphere, int resolution = DefaultCubedSphereFaceSize)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(descriptor);
        manifest.RequireStage(StageName, StageVersion);
        if (resolution is < 8 or > 128)
            throw new ArgumentOutOfRangeException(nameof(resolution), "Backbone resolution must lie within [8, 128].");

        var seed = manifest.RandomFor(descriptor.BodyId, StageName, "backbone-seed").UInt64(0);
        var gridTopology = PlanetaryGridTopology.Get(topology, resolution);
        var cellCount = gridTopology.CellCount;
        var directions = gridTopology.Directions;

        var rawElevation = new float[cellCount];
        var provinces = new byte[cellCount];
        var bands = new byte[cellCount];
        var envClass = descriptor.EnvironmentClass;

        for (var i = 0; i < cellCount; i++)
        {
            var d = directions[i];
            var tectonic = BackboneNoise.ValueNoise(d * 3.4, seed ^ 0x94d049bb133111ebUL);
            rawElevation[i] = (float)EvaluateBaseElevationKm(d, seed, envClass);
            provinces[i] = tectonic > 0.28 ? (byte)2 : tectonic < -0.22 ? (byte)1 : (byte)0; // 0=silicate, 1=sediment/basin, 2=volcanic
            var absLat = Math.Abs(Math.Asin(Math.Clamp(d.Z, -1.0, 1.0)));
            bands[i] = absLat > 1.15 ? (byte)2 : absLat > 0.55 ? (byte)1 : (byte)0;
        }

        var cells = new BackboneCell[cellCount];
        var seaLevelKm = 0.0;
        var oceanFraction = 0.0;

        if (envClass == PlanetaryEnvironmentClass.WetTerrestrial)
        {
            var baseTemp = descriptor.EstimatedSurfaceTemperatureK ?? descriptor.EquilibriumTemperatureK;
            var liquid = baseTemp < 268.0 ? PlanetaryLiquid.Brine : PlanetaryLiquid.Water;
            BuildWetHydrology(descriptor, gridTopology, rawElevation, provinces, bands, cells, liquid,
                freezeTempK: liquid == PlanetaryLiquid.Brine ? 248.0 : 260.0,
                targetOceanFraction: Math.Clamp(0.30 + descriptor.VolatileFraction * 2.5, 0.28, 0.72),
                out seaLevelKm, out oceanFraction);
        }
        else if (envClass == PlanetaryEnvironmentClass.FrozenWorld)
        {
            var baseTemp = descriptor.EstimatedSurfaceTemperatureK ?? descriptor.EquilibriumTemperatureK;
            var hasDenseAtmo = (descriptor.SurfacePressurePa ?? 0) >= 50_000.0;
            // Titan-like cryogenic worlds with dense atmospheres & volatile budgets form Methane/Ethane seas over water-ice bedrock!
            if (hasDenseAtmo && baseTemp is >= 75.0 and <= 130.0 && descriptor.VolatileFraction >= 0.08)
            {
                var liquid = baseTemp < 100.0 ? PlanetaryLiquid.Methane : PlanetaryLiquid.Ethane;
                BuildWetHydrology(descriptor, gridTopology, rawElevation, provinces, bands, cells, liquid,
                    freezeTempK: 72.0,
                    targetOceanFraction: Math.Clamp(0.18 + descriptor.VolatileFraction * 0.85, 0.18, 0.48),
                    out seaLevelKm, out oceanFraction);
                // Preserve water-ice bedrock crust on dry cryo-highlands (like Titan's water-ice shell)
                for (var i = 0; i < cellCount; i++)
                {
                    if (cells[i].HydroClass == (byte)PlanetaryWaterCoverage.Dry)
                    {
                        var ice = (float)(0.8 + 1.4 * Math.Clamp((1.5 - cells[i].ElevationKm) / 4.0, 0.0, 1.0));
                        cells[i] = cells[i] with { IceThicknessKm = ice, HydroClass = (byte)PlanetaryWaterCoverage.GroundedIce };
                    }
                }
            }
            else
            {
                for (var i = 0; i < cellCount; i++)
                {
                    var h = rawElevation[i];
                    var ice = h < 1.2f ? (float)(0.6 + 1.8 * Math.Clamp((1.2 - h) / 4.5, 0.0, 1.0)) : 0f;
                    var hydro = ice > 0 ? (byte)PlanetaryWaterCoverage.GroundedIce : (byte)PlanetaryWaterCoverage.Dry;
                    cells[i] = new(h, 0f, ice, -1, 0, hydro, provinces[i], bands[i], 0);
                }
            }
        }
        else
        {
            for (var i = 0; i < cellCount; i++)
                cells[i] = new(rawElevation[i], 0f, 0f, -1, 0, (byte)PlanetaryWaterCoverage.Dry, provinces[i], bands[i], 0);
        }

        return new(descriptor, seed, gridTopology, seaLevelKm, oceanFraction, cells);
    }

    internal static double EvaluateBaseElevationKm(Vector3d d, ulong seed, PlanetaryEnvironmentClass envClass)
    {
        var reliefScale = envClass switch
        {
            PlanetaryEnvironmentClass.AirlessRocky => 3.2,
            PlanetaryEnvironmentClass.DryTerrestrial => 4.2,
            PlanetaryEnvironmentClass.FrozenWorld => 2.1,
            _ => 3.8,
        };
        var continental = BackboneNoise.ValueNoise(d * 2.1, seed) * 0.60
            + BackboneNoise.ValueNoise(d * 4.7, seed ^ 0x9e3779b97f4a7c15UL) * 0.24
            + BackboneNoise.ValueNoise(d * 10.3, seed ^ 0xbf58476d1ce4e5b9UL) * 0.08;
        // C1-smooth tectonic mountain ridges (smooth-abs avoids sharp derivative cliffs across cell boundaries)
        var ridgeRaw = BackboneNoise.ValueNoise(d * 5.6, seed ^ 0x2545f4914f6cdd1dUL);
        var ridgeMask = Math.Clamp(BackboneNoise.ValueNoise(d * 2.3, seed ^ 0x94d049bb133111ebUL) * 0.75 + 0.35, 0.0, 1.0);
        var ridge = (1.0 - Math.Sqrt(ridgeRaw * ridgeRaw + 0.08)) * 0.22 * ridgeMask;
        return (continental + ridge) * reliefScale;
    }

    private static void BuildWetHydrology(PlanetaryGenerationDescriptor descriptor, PlanetaryGridTopology gridTopology,
        float[] rawElevation, byte[] provinces, byte[] bands, BackboneCell[] cells,
        PlanetaryLiquid oceanLiquid, double freezeTempK, double targetOceanFraction,
        out double seaLevelKm, out double oceanFraction)
    {
        var directions = gridTopology.Directions;
        var count = rawElevation.Length;
        var sorted = (float[])rawElevation.Clone();
        Array.Sort(sorted);
        seaLevelKm = sorted[Math.Clamp((int)(count * targetOceanFraction), 0, count - 1)];

        // Priority-Flood from ocean cells (<= seaLevelKm) yields strictly acyclic downhill drainage.
        var visited = new bool[count];
        var filled = new float[count];
        var downstream = new int[count];
        Array.Fill(downstream, -1);
        var popOrder = new List<int>(count);
        var queue = new PriorityQueue<int, (float Height, int Index)>();

        var oceanCount = 0;
        for (var i = 0; i < count; i++)
        {
            if (rawElevation[i] <= seaLevelKm)
            {
                visited[i] = true;
                filled[i] = rawElevation[i];
                queue.Enqueue(i, (rawElevation[i], i));
                oceanCount++;
            }
        }

        // Fallback if flat relief has zero cells <= seaLevelKm.
        if (oceanCount == 0)
        {
            visited[0] = true;
            filled[0] = rawElevation[0];
            queue.Enqueue(0, (rawElevation[0], 0));
            oceanCount = 1;
        }

        while (queue.TryDequeue(out var current, out _))
        {
            popOrder.Add(current);
            var currentFilled = filled[current];
            var cellNeighbors = gridTopology.NeighborsOf(current);
            for (var k = 0; k < cellNeighbors.Length; k++)
            {
                var next = cellNeighbors[k];
                if (next < 0 || visited[next]) continue;
                visited[next] = true;
                downstream[next] = current;
                filled[next] = Math.Max(rawElevation[next], currentFilled);
                queue.Enqueue(next, (filled[next], next));
            }
        }

        // Accumulate flow upstream -> downstream in reverse Priority-Flood order.
        var accumulation = new int[count];
        for (var idx = popOrder.Count - 1; idx >= 0; idx--)
        {
            var cell = popOrder[idx];
            if (rawElevation[cell] > seaLevelKm)
                accumulation[cell] += 1;
            var target = downstream[cell];
            if (target >= 0 && rawElevation[target] > seaLevelKm)
                accumulation[target] += accumulation[cell];
        }

        var baseTemp = descriptor.EstimatedSurfaceTemperatureK ?? descriptor.EquilibriumTemperatureK;
        var riverThreshold = Math.Max(12, count / 450);
        var liquidFlags = PlanetaryBackbone.EncodeLiquidFlags(hasLiquid: true, oceanLiquid);

        for (var i = 0; i < count; i++)
        {
            var h = rawElevation[i];
            var absLat = Math.Abs(Math.Asin(Math.Clamp(directions[i].Z, -1.0, 1.0)));
            var localTempK = baseTemp + 16.0 - 44.0 * (absLat / (Math.PI / 2.0)) - Math.Max(0.0, h - seaLevelKm) * 5.0;
            var cold = localTempK < freezeTempK;

            if (h <= seaLevelKm)
            {
                var hydro = cold ? (byte)PlanetaryWaterCoverage.FloatingIce : (byte)PlanetaryWaterCoverage.Ocean;
                cells[i] = new(h, (float)seaLevelKm, cold ? 0.004f : 0f, downstream[i], 0, hydro, 1, bands[i], liquidFlags);
            }
            else if (filled[i] > h + 0.06f && !cold)
            {
                cells[i] = new(h, filled[i], 0f, downstream[i], accumulation[i],
                    (byte)PlanetaryWaterCoverage.InlandLiquid, 1, bands[i], liquidFlags);
            }
            else if (cold)
            {
                var ice = (float)Math.Clamp((freezeTempK - localTempK) * 0.04, 0.05, 2.2);
                cells[i] = new(h, 0f, ice, downstream[i], accumulation[i],
                    (byte)PlanetaryWaterCoverage.GroundedIce, provinces[i], bands[i], 0);
            }
            else if (accumulation[i] >= riverThreshold)
            {
                var riverSurface = h + 0.012f;
                cells[i] = new(h, riverSurface, 0f, downstream[i], accumulation[i],
                    (byte)PlanetaryWaterCoverage.River, 1, bands[i], liquidFlags);
            }
            else
            {
                cells[i] = new(h, 0f, 0f, downstream[i], accumulation[i],
                    (byte)PlanetaryWaterCoverage.Dry, provinces[i], bands[i], 0);
            }
        }

        oceanFraction = (double)oceanCount / count;
    }
}

/// <summary>Byte-budgeted LRU backbone cache with single-flight deduplication for concurrent misses.</summary>
public sealed class PlanetaryBackboneCache
{
    public const long DefaultMaxBytes = 32L * 1024 * 1024;
    private readonly Lock gate = new();
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> lru = new(StringComparer.Ordinal);
    private readonly LinkedList<CacheEntry> order = new();
    private readonly ConcurrentDictionary<string, Lazy<PlanetaryBackbone>> inFlight = new(StringComparer.Ordinal);
    private long reservedBytes;
    private long buildCount;
    private long cacheHits;
    private long evictions;

    public PlanetaryBackboneCache(long maxBytes = DefaultMaxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1024);
        MaxBytes = maxBytes;
    }

    public long MaxBytes { get; }
    public long ReservedBytes { get { lock (gate) return reservedBytes; } }
    public int CachedCount { get { lock (gate) return lru.Count; } }
    public long BuildCount => Interlocked.Read(ref buildCount);
    public long CacheHits => Interlocked.Read(ref cacheHits);
    public long Evictions { get { lock (gate) return evictions; } }

    public PlanetaryBackbone GetOrBuild(UniverseManifest manifest, PlanetaryGenerationDescriptor descriptor,
        BackboneTopologyKind topology = BackboneTopologyKind.CubedSphere,
        int resolution = PlanetaryBackboneBuilder.DefaultCubedSphereFaceSize)
    {
        var fingerprint = manifest.StageFingerprint(PlanetaryBackboneBuilder.StageName);
        var key = FormattableString.Invariant($"{descriptor.BodyId.System.Value}/{descriptor.LocalId}/{fingerprint}/{(int)topology}/{resolution}");

        lock (gate)
        {
            if (lru.TryGetValue(key, out var hit))
            {
                order.Remove(hit);
                order.AddFirst(hit);
                Interlocked.Increment(ref cacheHits);
                return hit.Value.Backbone;
            }
        }

        var pending = inFlight.GetOrAdd(key, _ => new(() =>
        {
            Interlocked.Increment(ref buildCount);
            return PlanetaryBackboneBuilder.Build(manifest, descriptor, topology, resolution);
        }, LazyThreadSafetyMode.ExecutionAndPublication));

        try
        {
            var built = pending.Value;
            if (built.EstimatedRetainedBytes <= MaxBytes)
            {
                lock (gate)
                {
                    if (!lru.ContainsKey(key))
                    {
                        while (reservedBytes + built.EstimatedRetainedBytes > MaxBytes && order.Last is { } oldest)
                        {
                            lru.Remove(oldest.Value.Key);
                            order.RemoveLast();
                            reservedBytes -= oldest.Value.Backbone.EstimatedRetainedBytes;
                            evictions++;
                        }
                        var node = order.AddFirst(new CacheEntry(key, built));
                        lru.Add(key, node);
                        reservedBytes += built.EstimatedRetainedBytes;
                    }
                }
            }
            return built;
        }
        finally
        {
            inFlight.TryRemove(key, out _);
        }
    }

    private sealed record CacheEntry(string Key, PlanetaryBackbone Backbone);
}

/// <summary>Connects a GeneratedSystemCatalogue and PlanetaryBackboneCache into Phase E's PlanetaryGeography provider seam.</summary>
public sealed class GeneratedPlanetaryEnvironmentRegistry : IPlanetaryEnvironmentProviderRegistry
{
    private readonly UniverseManifest manifest;
    private readonly GeneratedSystemCatalogue catalogue;
    private readonly PlanetaryBackboneCache cache;
    private readonly BackboneTopologyKind topology;
    private readonly int resolution;
    private readonly Dictionary<string, PlanetaryEnvironmentRecipe> recipes = new(StringComparer.Ordinal);

    public GeneratedPlanetaryEnvironmentRegistry(UniverseManifest manifest, GeneratedSystemCatalogue catalogue,
        PlanetaryBackboneCache cache, BackboneTopologyKind topology = BackboneTopologyKind.CubedSphere,
        int resolution = PlanetaryBackboneBuilder.DefaultCubedSphereFaceSize)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(cache);
        this.manifest = manifest;
        this.catalogue = catalogue;
        this.cache = cache;
        this.topology = topology;
        this.resolution = resolution;

        foreach (var (localId, desc) in catalogue.Descriptors)
            recipes[localId] = BuildRecipe(desc);
    }

    public ImmutableArray<GeographyWorldDefinition> DefaultDefinitions(IReadOnlyDictionary<string, CelestialBody> bodies)
    {
        if (catalogue.Definition.Id == SystemId.Authored("sol"))
            return AuthoredPlanetaryEnvironmentRegistry.Default.DefaultDefinitions(bodies);

        var list = ImmutableArray.CreateBuilder<GeographyWorldDefinition>();
        foreach (var (localId, desc) in catalogue.Descriptors)
        {
            var seed = manifest.RandomFor(desc.BodyId, PlanetaryBackboneBuilder.StageName, "world-def").UInt64(0);
            list.Add(new(localId, seed, PlanetaryGeography.CurrentVersion));
        }
        return list.ToImmutable();
    }

    public PlanetaryEnvironmentRecipe ResolveRecipe(CelestialBody body, GeographyWorldDefinition? definition)
    {
        if (catalogue.Definition.Id == SystemId.Authored("sol"))
            return AuthoredPlanetaryEnvironmentRegistry.Default.ResolveRecipe(body, definition);
        if (recipes.TryGetValue(body.Id, out var found))
            return found;
        return AuthoredPlanetaryEnvironmentRegistry.Default.ResolveRecipe(body, definition);
    }

    public string? ExpectedSurveyPackId(string bodyId) =>
        catalogue.Definition.Id == SystemId.Authored("sol")
            ? AuthoredPlanetaryEnvironmentRegistry.Default.ExpectedSurveyPackId(bodyId)
            : null;

    public string? InspectionDatum(string bodyId, BodyReferenceShape shape) =>
        catalogue.Definition.Id == SystemId.Authored("sol")
            ? AuthoredPlanetaryEnvironmentRegistry.Default.InspectionDatum(bodyId, shape)
            : shape.DatumId;

    public CelestialBody? TryGetVirtualBody(string bodyId) =>
        catalogue.Definition.Id == SystemId.Authored("sol")
            ? AuthoredPlanetaryEnvironmentRegistry.Default.TryGetVirtualBody(bodyId)
            : null;

    private PlanetaryEnvironmentRecipe BuildRecipe(PlanetaryGenerationDescriptor desc)
    {
        var isPressureLevel = desc.Family is PlanetFormationFamily.GasGiant
            or PlanetFormationFamily.IceGiant or PlanetFormationFamily.SubNeptune;

        if (isPressureLevel)
        {
            return new($"generated/pressure-{desc.EnvironmentClass.ToString().ToLowerInvariant()}-v1", 1,
                PlanetaryEnvironmentRecipeKind.Generated, null,
                PlanetaryHydrology.PressureLevel, PlanetaryGeology.Unavailable,
                new GeneratedAtmosphereProvider(desc, isPressureLevel: true));
        }

        Func<PlanetaryBackbone> getBackbone = () => cache.GetOrBuild(manifest, desc, topology, resolution);
        var surface = new BackboneSurfaceProvider(desc, getBackbone);
        var hydrology = new BackboneHydrologyProvider(desc, getBackbone);
        var geology = new BackboneGeologyProvider(desc, getBackbone);
        var atmosphere = new GeneratedAtmosphereProvider(desc, isPressureLevel: false);

        return new($"generated/{desc.EnvironmentClass.ToString().ToLowerInvariant()}-backbone-v1", 1,
            PlanetaryEnvironmentRecipeKind.Generated, null,
            hydrology, geology, atmosphere, surface);
    }

    private sealed class BackboneSurfaceProvider(PlanetaryGenerationDescriptor desc, Func<PlanetaryBackbone> getBackbone)
        : IPlanetarySurfaceProvider
    {
        public GeographyDescription Describe(CelestialBody body, GeographyWorldDefinition? definition, string version) =>
            new(body.Id, version, HasTerrain: true,
                $"Quasar generated {desc.EnvironmentClass} backbone ({PlanetaryBackboneBuilder.StageName} v{PlanetaryBackboneBuilder.StageVersion})",
                desc.Physical.Shape?.Observation?.Value.DatumId ?? "Generated datum",
                EffectiveResolutionKm: desc.EquatorialRadiusKm * Math.PI / (PlanetaryBackboneBuilder.DefaultCubedSphereFaceSize * 2.0),
                VerticalUncertaintyMetres: null, MaxTileLevel: 10);

        public GeographySurface SampleSurface(CelestialBody body, ulong seed, GeodeticPosition location, double? displaySpacingKm = null) =>
            getBackbone().SampleCanonicalSurface(location, displaySpacingKm);

        public double SlopeSpacingKm(CelestialBody body, GeographyWorldDefinition? definition) => 0.5;

        public double[][][]? MappedRiverLines(double west, double south, double east, double north) =>
            getBackbone().ExtractMappedRivers(west, south, east, north);

        public string? MappedRiverNear(GeodeticPosition location) =>
            getBackbone().MappedRiverNear(location);
    }

    private sealed class BackboneHydrologyProvider(PlanetaryGenerationDescriptor desc, Func<PlanetaryBackbone> getBackbone)
        : IPlanetaryHydrologyProvider
    {
        private const string SourceText = "Quasar canonical planetary backbone v1";

        public PlanetaryWaterSample Sample(GeodeticPosition location, GeographySurface surface)
        {
            var backbone = getBackbone();
            var cell = backbone.GetCell(backbone.CellIndexAt(location));
            var coverage = (PlanetaryWaterCoverage)surface.HydroClass;
            var liquid = PlanetaryBackbone.LiquidOf(cell);
            var liquidSurface = surface.LiquidSurfaceHeightKm ?? cell.LiquidSurfaceKm;
            var bedElevation = surface.EllipsoidHeightKm is { } h
                ? Math.Min(h, liquidSurface)
                : cell.ElevationKm;
            return coverage switch
            {
                PlanetaryWaterCoverage.Ocean => new(coverage, liquid, liquidSurface, bedElevation,
                    Math.Max(0, liquidSurface - bedElevation), null, GeographyEvidence.Synthetic, SourceText,
                    $"Canonical global backbone {liquid.ToString().ToLowerInvariant()} ocean."),
                PlanetaryWaterCoverage.InlandLiquid or PlanetaryWaterCoverage.River => new(coverage, liquid,
                    liquidSurface, bedElevation, Math.Max(0, liquidSurface - bedElevation), null,
                    GeographyEvidence.Synthetic, SourceText, $"Canonical Priority-Flood {liquid.ToString().ToLowerInvariant()} basin/channel."),
                PlanetaryWaterCoverage.GroundedIce => new(coverage, null, null, (surface.EllipsoidHeightKm ?? cell.ElevationKm) - cell.IceThicknessKm,
                    null, cell.IceThicknessKm, GeographyEvidence.Synthetic, SourceText,
                    desc.EnvironmentClass == PlanetaryEnvironmentClass.FrozenWorld ? "Global cryogenic ice shell." : "Polar/highland grounded ice."),
                PlanetaryWaterCoverage.FloatingIce => new(coverage, liquid, liquidSurface, bedElevation,
                    Math.Max(0, liquidSurface - bedElevation), cell.IceThicknessKm, GeographyEvidence.Synthetic, SourceText,
                    "Sea ice over canonical ocean basin."),
                _ => new(PlanetaryWaterCoverage.Dry, null, null, null, null, null, GeographyEvidence.Synthetic, SourceText, null),
            };
        }
    }

    private sealed class BackboneGeologyProvider(PlanetaryGenerationDescriptor desc, Func<PlanetaryBackbone> getBackbone)
        : IPlanetaryGeologyProvider
    {
        private const string SourceText = "Quasar canonical planetary backbone v1";

        public PlanetaryGeologicUnit? SurfaceUnit(string bodyId, ulong seed, GeodeticPosition location,
            GeographySurface surface, PlanetaryWaterSample water)
        {
            var backbone = getBackbone();
            var cell = backbone.GetCell(backbone.CellIndexAt(location));
            if (water.Coverage == PlanetaryWaterCoverage.GroundedIce)
                return new("backbone-ice", "Glaciated crust", "water-ice", GeographyEvidence.Synthetic, SourceText, "Canonical backbone ice unit.");
            return cell.ProvinceId switch
            {
                1 => new("backbone-sedimentary", "Basin & sedimentary lowland", "sediment", GeographyEvidence.Synthetic, SourceText, "Canonical basin province."),
                2 => new("backbone-volcanic", "Volcanic upland", "basalt", GeographyEvidence.Synthetic, SourceText, "Canonical volcanic province."),
                _ => new("backbone-crust", "Silicate crust", "silicate-rock", GeographyEvidence.Synthetic, SourceText, "Canonical silicate highland."),
            };
        }

        public PlanetaryGeologyProfile Profile(string bodyId, ulong seed, GeodeticPosition location,
            GeographySurface surface, PlanetaryWaterSample water, double maximumDepthKm = 5, double? equatorialRadiusKm = null)
        {
            if (!double.IsFinite(maximumDepthKm) || maximumDepthKm is < 0 or > PlanetaryGeology.MaximumSupportedDepthKm)
                throw new ArgumentOutOfRangeException(nameof(maximumDepthKm));
            var unit = SurfaceUnit(bodyId, seed, location, surface, water);
            var depthRef = water.Coverage is PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid
                or PlanetaryWaterCoverage.River or PlanetaryWaterCoverage.FloatingIce
                ? "Solid bed"
                : water.Coverage == PlanetaryWaterCoverage.GroundedIce ? "Ice surface" : "Local ground";
            if (unit is null || maximumDepthKm == 0)
                return new(unit, maximumDepthKm, depthRef, [], []);

            var strata = ImmutableArray.CreateBuilder<PlanetaryStratum>();
            if (water.Coverage == PlanetaryWaterCoverage.GroundedIce && water.IceThicknessKm is { } iceKm)
            {
                var iceEnd = Math.Min(iceKm, maximumDepthKm);
                strata.Add(new("water-ice", 0, iceEnd, 917, GeographyEvidence.Synthetic));
                if (iceEnd < maximumDepthKm)
                    strata.Add(new("silicate-rock", iceEnd, maximumDepthKm, 2_750, GeographyEvidence.Synthetic));
            }
            else
            {
                var topId = unit.MaterialId == "sediment" ? "sediment" : "regolith";
                var topEnd = Math.Min(0.08, maximumDepthKm);
                strata.Add(new(topId, 0, topEnd, topId == "sediment" ? 2_400 : 1_650, GeographyEvidence.Synthetic));
                if (topEnd < maximumDepthKm)
                    strata.Add(new(unit.MaterialId, topEnd, maximumDepthKm, unit.MaterialId == "basalt" ? 2_900 : 2_750, GeographyEvidence.Synthetic));
            }
            var occurrences = ImmutableArray.CreateBuilder<PlanetaryOccurrence>();
            var resourceId = TileResource(bodyId, seed, location, surface, water, equatorialRadiusKm);
            if (resourceId is not null)
            {
                var dir = PlanetaryBackbone.DirectionFromGeodetic(location);
                var richness = 0.5 + 0.5 * BackboneNoise.ValueNoise(dir * 7.4, seed ^ 0xa0761d6478bd642fUL);
                var coreBoost = Math.Clamp(desc.CoreMassFraction / 0.32, 0.5, 1.8);
                var (name, topDepth, bottomDepth, grade) = resourceId switch
                {
                    "titanium-ilmenite" => ("Ilmenite volcanic seam", 0.08, Math.Min(2.4, maximumDepthKm), Math.Clamp(0.06 + 0.12 * richness * coreBoost, 0.03, 0.35)),
                    "sulfide-ore" => ("Hydrothermal sulfide vein", 0.15, Math.Min(3.2, maximumDepthKm), Math.Clamp(0.05 + 0.14 * richness * coreBoost, 0.02, 0.38)),
                    "rare-earth-elements" => ("Refractory highland enrichment", 0.04, Math.Min(1.8, maximumDepthKm), Math.Clamp(0.015 + 0.045 * richness, 0.008, 0.12)),
                    "hydrocarbons" => ("Sedimentary hydrocarbon reservoir", 0.25, Math.Min(3.8, maximumDepthKm), Math.Clamp(0.12 + 0.28 * richness, 0.06, 0.65)),
                    "water-ice" => ("Subsurface volatile ice lens", 0.0, Math.Min(Math.Max(0.4, water.IceThicknessKm ?? 0.8), maximumDepthKm), Math.Clamp(0.55 + 0.35 * richness, 0.35, 0.96)),
                    _ => ("Banded iron-oxide province", 0.05, Math.Min(2.8, maximumDepthKm), Math.Clamp(0.18 + 0.32 * richness * coreBoost, 0.10, 0.68)),
                };
                if (topDepth < maximumDepthKm)
                {
                    occurrences.Add(new(
                        $"{bodyId}-{resourceId}",
                        name,
                        resourceId,
                        topDepth,
                        Math.Max(topDepth + 0.05, bottomDepth),
                        Math.Round(grade, 3),
                        null,
                        Math.Round(double.RadiansToDegrees(location.LatitudeRadians), 2),
                        Math.Round(double.RadiansToDegrees(location.LongitudeRadians), 2),
                        null,
                        GeographyEvidence.Synthetic,
                        SourceText,
                        "Province-coupled synthetic geological occurrence."));
                }
            }
            return new(unit, maximumDepthKm, depthRef, strata.ToImmutable(), occurrences.ToImmutable());
        }

        public string? TileResource(string bodyId, ulong seed, GeodeticPosition location,
            GeographySurface surface, PlanetaryWaterSample water, double? equatorialRadiusKm = null)
        {
            var backbone = getBackbone();
            var cell = backbone.GetCell(backbone.CellIndexAt(location));
            if (water.Coverage == PlanetaryWaterCoverage.GroundedIce)
                return "water-ice";
            if (water.Liquid is PlanetaryLiquid.Methane or PlanetaryLiquid.Ethane)
                return "hydrocarbons";

            var dir = PlanetaryBackbone.DirectionFromGeodetic(location);
            var deposit = BackboneNoise.ValueNoise(dir * 6.5, seed ^ 0x6c62272e07bb0142UL);
            return cell.ProvinceId switch
            {
                2 => deposit > 0.22
                    ? (desc.CoreMassFraction >= 0.32 ? "titanium-ilmenite" : "sulfide-ore")
                    : deposit > -0.15 ? "iron-oxide-ore" : null,
                1 => deposit > 0.32 && (desc.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial || desc.VolatileFraction >= 0.08)
                    ? "hydrocarbons"
                    : deposit > 0.05 ? "iron-oxide-ore" : null,
                _ => deposit > 0.42
                    ? "rare-earth-elements"
                    : deposit < -0.45 && desc.CoreMassFraction >= 0.28 ? "sulfide-ore" : null,
            };
        }
    }

    private sealed class GeneratedAtmosphereProvider(PlanetaryGenerationDescriptor desc, bool isPressureLevel)
        : IPlanetaryAtmosphereProvider
    {
        private const double GasConstant = 8.31446261815324;
        private const string SourceText = "Quasar generated hydrostatic column v1";

        public PlanetaryAtmosphereSample Sample(GeodeticPosition location, GeographySurface surface,
            BodyEnvironment? reference, IPlanetaryHydrologyProvider hydrology)
        {
            var atmoKind = desc.Physical.Environment?.Atmosphere?.Observation?.Value ?? AtmosphereKind.NoAtmosphere;
            if (atmoKind != AtmosphereKind.Atmosphere)
                return new(null, null, null, null, null, null, null, GeographyEvidence.NotApplicable, SourceText,
                    "This generated world has no collisional atmosphere.", []);

            location = PlanetaryCoordinates.Normalize(location);
            var h = location.HeightKm;
            if (!isPressureLevel)
            {
                if (surface.EllipsoidHeightKm is { } ground && h < ground)
                    return new("Generated datum", h, -10, 80, null, null, null, GeographyEvidence.NotApplicable, SourceText,
                        "Below solid surface.", []);
                if (hydrology.Sample(location, surface).LiquidSurfaceHeightKm is { } liquid && h < liquid)
                    return new("Generated datum", h, -10, 80, null, null, null, GeographyEvidence.NotApplicable, SourceText,
                        "Below liquid surface.", []);
            }

            var refP = isPressureLevel ? SystemCatalogueBuilder.OneBarPa : desc.SurfacePressurePa ?? SystemCatalogueBuilder.OneBarPa;
            var refT = Math.Max(40.0, desc.EstimatedSurfaceTemperatureK ?? desc.EquilibriumTemperatureK);
            var g = Math.Max(0.2, desc.SurfaceGravityMetresPerSecondSquared);
            var molarMass = isPressureLevel ? 0.0023 : 0.034;
            var scaleHeightKm = GasConstant * refT / (1_000.0 * g * molarMass);
            var minH = isPressureLevel ? -scaleHeightKm * Math.Log(2.0) : -10.0;
            var maxH = Math.Clamp(scaleHeightKm * 5.0, 20.0, 300.0);
            if (h < minH - 1e-9 || h > maxH + 1e-9)
                return new(isPressureLevel ? "1 bar" : "Generated datum", h, minH, maxH, null, null, null,
                    GeographyEvidence.Unavailable, SourceText, "Outside supported altitude range.", []);

            var pressure = refP * Math.Exp(-h / scaleHeightKm);
            var temperature = Math.Max(35.0, refT - 4.0 * Math.Clamp(h, 0, scaleHeightKm * 2.0));
            var density = pressure * molarMass / (GasConstant * temperature);
            var comp = desc.Physical.Environment?.AtmosphereComposition?.Observation?.Value;
            var list = ImmutableArray.CreateBuilder<AtmosphericConstituent>();
            if (comp is not null)
            {
                foreach (var c in comp.Constituents)
                    list.Add(new(c.Species, c.Fraction, comp.Basis, pressure * c.Fraction, density * c.Fraction));
            }
            return new(isPressureLevel ? "1 bar" : "Generated datum", h, minH, maxH, pressure, temperature, density,
                GeographyEvidence.Synthetic, SourceText, "Bounded isothermal/tropospheric column.", list.ToImmutable());
        }
    }
}

internal static class BackboneNoise
{
    internal static double FractalDetail(Vector3d direction, double radiusKm, double spanKm, ulong seed, double? spacingKm)
    {
        var value = 0.0;
        var amp = 0.5;
        var span = spanKm;
        for (var oct = 0; oct < 4; oct++)
        {
            if (spacingKm is { } s && s * 1.2 > span) break;
            value += amp * ValueNoise(direction * (radiusKm / span), seed + (ulong)oct * 5279);
            amp *= 0.48;
            span *= 0.35;
            if (span < 0.25) break;
        }
        return value;
    }

    internal static double ValueNoise(Vector3d p, ulong seed)
    {
        var x = (long)Math.Floor(p.X);
        var y = (long)Math.Floor(p.Y);
        var z = (long)Math.Floor(p.Z);
        var u = Smooth(p.X - x);
        var v = Smooth(p.Y - y);
        var w = Smooth(p.Z - z);
        var lower = Lerp(Lerp(Knot(x, y, z, seed), Knot(x + 1, y, z, seed), u),
            Lerp(Knot(x, y + 1, z, seed), Knot(x + 1, y + 1, z, seed), u), v);
        var upper = Lerp(Lerp(Knot(x, y, z + 1, seed), Knot(x + 1, y, z + 1, seed), u),
            Lerp(Knot(x, y + 1, z + 1, seed), Knot(x + 1, y + 1, z + 1, seed), u), v);
        return Lerp(lower, upper, w);
    }

    private static double Knot(long i, long j, long k, ulong seed)
    {
        unchecked
        {
            var n = seed ^ (ulong)i * 0x9e3779b185ebca87UL ^ (ulong)j * 0xc2b2ae3d27d4eb4fUL ^ (ulong)k * 0x165667b19e3779f9UL;
            n = (n ^ (n >> 30)) * 0xbf58476d1ce4e5b9UL;
            n = (n ^ (n >> 27)) * 0x94d049bb133111ebUL;
            return ((n ^ (n >> 31)) >> 11) * (1d / (1UL << 52)) - 1;
        }
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
    private static double Smooth(double t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
}
