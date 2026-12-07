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
    internal const byte FlagNearLake = 16;
    private const byte LiquidShift = 2;
    private const byte LiquidMask = 0x3 << LiquidShift;
    private readonly BackboneCell[] cells;
    private readonly PlanetaryGridTopology gridTopology;
    private RiverNetwork? cachedRiverNetwork;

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
        BackboneCell[] cells,
        PlanetaryLiquid oceanLiquid = PlanetaryLiquid.Water,
        double freezeTempK = 260.0,
        bool hasCryoShell = false)
    {
        Descriptor = descriptor;
        Seed = seed;
        this.gridTopology = gridTopology;
        SeaLevelKm = seaLevelKm;
        OceanFraction = oceanFraction;
        OceanLiquid = oceanLiquid;
        FreezeTempK = freezeTempK;
        HasCryoShell = hasCryoShell;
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
    public PlanetaryLiquid OceanLiquid { get; }
    public double FreezeTempK { get; }
    public bool HasCryoShell { get; }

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
        var dir = DirectionFromGeodetic(location);
        var cellIdx = CellIndexFromDirection(location, dir);
        var cell = cells[cellIdx];
        var envClass = Descriptor.EnvironmentClass;

        // Evaluate continuous warped spherical relief so coastlines, peninsulas, archipelagos,
        // mountain belts, and craters are smooth and LOD-invariant with zero cell-edge plateaus.
        var baseElevation = PlanetaryBackboneBuilder.EvaluateBaseElevationKm(dir, Seed, envClass);

        // O(1) CSR lookup for continuous river valley incision and thin physical channel width.
        // >85% of cells have zero nearby river segments and skip immediately without looping.
        var inRiverChannel = false;
        if (OceanFraction > 0)
        {
            var riverNet = GetRiverNetwork();
            if (riverNet.HasSegments)
            {
                var start = riverNet.CellSegStart[cellIdx];
                var end = riverNet.CellSegStart[cellIdx + 1];
                if (end > start)
                {
                    var minDistSq = double.PositiveInfinity;
                    var bestHalfWidth = 0.0;
                    var bestValleyWidth = 0.0;
                    var bestValleyDepth = 0.0;
                    for (var k = start; k < end; k++)
                    {
                        ref readonly var seg = ref riverNet.Segments[riverNet.CellSegIds[k]];
                        var distSq = PointSegmentDistanceSq(dir, seg.A, seg.B);
                        if (distSq < minDistSq)
                        {
                            minDistSq = distSq;
                            bestHalfWidth = seg.HalfWidthRad;
                            bestValleyWidth = seg.ValleyHalfWidthRad;
                            bestValleyDepth = seg.ValleyDepthKm;
                        }
                    }

                    if (minDistSq < bestValleyWidth * bestValleyWidth)
                    {
                        var dist = Math.Sqrt(minDistSq);
                        if (dist <= bestHalfWidth && baseElevation > SeaLevelKm)
                            inRiverChannel = true;

                        // Smooth cosine-shaped valley incision tapered cleanly above sea level so contours V-bend upstream.
                        var aboveSea = Math.Clamp((baseElevation - SeaLevelKm) / 0.18, 0.0, 1.0);
                        if (aboveSea > 0)
                        {
                            var u = 1.0 - dist / bestValleyWidth;
                            var valleyProfile = u * u * (3.0 - 2.0 * u);
                            baseElevation -= bestValleyDepth * valleyProfile * aboveSea;
                        }
                    }
                }
            }
        }

        // Continuous, LOD-invariant hydrology (no ~220 km cubed-sphere river/lake/ice blocks).
        byte hydroClass;
        double? liquidSurface = null;
        var iceThicknessKm = 0.0;
        var nearestWaterMarginKm = double.PositiveInfinity;

        if (OceanFraction > 0)
        {
            var localTempK = PlanetaryBackboneBuilder.EvaluateLocalTemperatureK(
                Descriptor, dir, baseElevation, SeaLevelKm, Seed);
            var cold = localTempK < FreezeTempK;
            nearestWaterMarginKm = Math.Abs(baseElevation - SeaLevelKm);

            if (baseElevation <= SeaLevelKm)
            {
                hydroClass = cold ? (byte)PlanetaryWaterCoverage.FloatingIce : (byte)PlanetaryWaterCoverage.Ocean;
                liquidSurface = SeaLevelKm;
                iceThicknessKm = cold ? 0.004 : 0.0;
            }
            else
            {
                // Smooth elevation-fitted inland lake check across the current cell and its 4 neighbors.
                var lakeSurface = FindLocalLakeSpillKm(cellIdx);
                if (lakeSurface > SeaLevelKm)
                    nearestWaterMarginKm = Math.Min(nearestWaterMarginKm, Math.Abs(baseElevation - lakeSurface));

                if (lakeSurface > SeaLevelKm && baseElevation < lakeSurface - 0.002 && !cold)
                {
                    hydroClass = (byte)PlanetaryWaterCoverage.InlandLiquid;
                    liquidSurface = lakeSurface;
                }
                else if (cold)
                {
                    hydroClass = (byte)PlanetaryWaterCoverage.GroundedIce;
                    iceThicknessKm = Math.Clamp((FreezeTempK - localTempK) * 0.04, 0.05, 2.2);
                }
                else if (HasCryoShell)
                {
                    hydroClass = (byte)PlanetaryWaterCoverage.GroundedIce;
                    iceThicknessKm = 0.8 + 1.4 * Math.Clamp((1.5 - baseElevation) / 4.0, 0.0, 1.0);
                }
                else if (inRiverChannel)
                {
                    hydroClass = (byte)PlanetaryWaterCoverage.River;
                    liquidSurface = baseElevation + 0.008;
                }
                else
                {
                    hydroClass = (byte)PlanetaryWaterCoverage.Dry;
                }
            }
        }
        else if (envClass == PlanetaryEnvironmentClass.FrozenWorld)
        {
            if (baseElevation < 1.2)
            {
                hydroClass = (byte)PlanetaryWaterCoverage.GroundedIce;
                iceThicknessKm = 0.6 + 1.8 * Math.Clamp((1.2 - baseElevation) / 4.5, 0.0, 1.0);
            }
            else
            {
                hydroClass = (byte)PlanetaryWaterCoverage.Dry;
            }
        }
        else
        {
            hydroClass = (byte)PlanetaryWaterCoverage.Dry;
        }

        // Band-limited local micro-detail (strictly <= 135 m residual vs full canonical query).
        // Taper tightly over +-35 m around sea/lake shorelines so HydroClass never flips across display LODs.
        var radiusKm = Descriptor.EquatorialRadiusKm;
        var spanKm = Math.Max(18.0, radiusKm * Math.PI / (Resolution * 3.0));
        double fineAmp;
        if (OceanFraction > 0)
        {
            var t = Math.Clamp(nearestWaterMarginKm / 0.045, 0.0, 1.0);
            var smooth = t * t * (3.0 - 2.0 * t);
            fineAmp = 0.132 * smooth;
        }
        else
        {
            fineAmp = 0.132;
        }

        var detail = fineAmp > 0 ? fineAmp * BackboneNoise.FractalDetail(dir, radiusKm, spanKm, Seed, displaySpacingKm) : 0.0;
        var elevation = baseElevation + detail;
        var bedrock = iceThicknessKm > 0 ? elevation - iceThicknessKm : elevation;
        return new(elevation, elevation, GeographyEvidence.Synthetic, bedrock, hydroClass, liquidSurface);
    }

    private int CellIndexFromDirection(GeodeticPosition normalizedLocation, Vector3d dir)
    {
        if (Topology == BackboneTopologyKind.LatitudeLongitude)
        {
            var rows = Resolution;
            var cols = gridTopology.Stride;
            var row = Math.Clamp((int)Math.Floor((0.5 - normalizedLocation.LatitudeRadians / Math.PI) * rows), 0, rows - 1);
            var col = ((int)Math.Floor((normalizedLocation.LongitudeRadians / Math.Tau + 0.5) * cols) % cols + cols) % cols;
            return row * cols + col;
        }

        var (face, u, v) = FaceUvFromDirection(dir);
        return PlanetaryGridTopology.CubedSphereCellIndex(Resolution, face, u, v);
    }

    private double FindLocalLakeSpillKm(int cellIdx)
    {
        var c = cells[cellIdx];
        if ((c.Flags & FlagNearLake) == 0)
            return double.NegativeInfinity;
        var best = c.HydroClass == (byte)PlanetaryWaterCoverage.InlandLiquid
            ? (double)c.LiquidSurfaceKm
            : double.NegativeInfinity;
        var nbrs = gridTopology.NeighborsOf(cellIdx);
        for (var k = 0; k < nbrs.Length; k++)
        {
            var ni = nbrs[k];
            if (ni < 0) continue;
            if (cells[ni].HydroClass == (byte)PlanetaryWaterCoverage.InlandLiquid)
            {
                var level = (double)cells[ni].LiquidSurfaceKm;
                if (level > best) best = level;
            }
            // Also check diagonal neighbors (1-hop from orthogonal neighbors) so lake shorelines never square off at cell corners.
            var diagNbrs = gridTopology.NeighborsOf(ni);
            for (var d = 0; d < diagNbrs.Length; d++)
            {
                var di = diagNbrs[d];
                if (di >= 0 && cells[di].HydroClass == (byte)PlanetaryWaterCoverage.InlandLiquid)
                {
                    var level = (double)cells[di].LiquidSurfaceKm;
                    if (level > best) best = level;
                }
            }
        }
        return best;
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

    /// <summary>Traces connected river channels clipped and normalized to [0..1] tile coordinates.</summary>
    public double[][][]? ExtractMappedRivers(double westDeg, double southDeg, double eastDeg, double northDeg) =>
        ExtractMappedRiverFeatures(westDeg, southDeg, eastDeg, northDeg).Lines;

    /// <summary>
    /// Traces connected multi-order smoothly curved river channels from the canonical Priority-Flood graph,
    /// clipped via Liang-Barsky and normalized into [0..1] tile coordinates with Strahler stream order and physical width (km).
    /// </summary>
    public (double[][][]? Lines, int[]? Orders, double[]? WidthsKm) ExtractMappedRiverFeatures(double westDeg, double southDeg, double eastDeg, double northDeg)
    {
        if (OceanFraction <= 0) return (null, null, null);
        var width = eastDeg - westDeg;
        var height = northDeg - southDeg;
        if (width <= 0 || height <= 0) return (null, null, null);

        var network = GetRiverNetwork();
        if (network.Polylines.Length == 0) return (null, null, null);

        var lines = new List<double[][]>();
        var orders = new List<int>();
        var widths = new List<double>();
        var current = new List<double[]>();

        for (var p = 0; p < network.Polylines.Length; p++)
        {
            ref readonly var poly = ref network.Polylines[p];
            // Fast AABB rejection skips >95% of rivers per tile.
            if (poly.MaxLon < westDeg || poly.MinLon > eastDeg || poly.MaxLat < southDeg || poly.MinLat > northDeg)
                continue;

            var lons = poly.Lons;
            var lats = poly.Lats;
            current.Clear();

            for (var s = 0; s < lons.Length - 1; s++)
            {
                var x0 = lons[s];
                var y0 = lats[s];
                var x1 = lons[s + 1];
                var y1 = lats[s + 1];
                var dx = x1 - x0;
                var dy = y1 - y0;

                var t0 = 0.0;
                var t1 = 1.0;
                if (!ClipSegment(-dx, x0 - westDeg, ref t0, ref t1)
                    || !ClipSegment(dx, eastDeg - x0, ref t0, ref t1)
                    || !ClipSegment(-dy, y0 - southDeg, ref t0, ref t1)
                    || !ClipSegment(dy, northDeg - y0, ref t0, ref t1))
                {
                    if (current.Count >= 2)
                    {
                        lines.Add([.. current]);
                        orders.Add(poly.StreamOrder);
                        widths.Add(poly.WidthKm);
                    }
                    current.Clear();
                    continue;
                }

                var sx = (x0 + t0 * dx - westDeg) / width;
                var sy = (northDeg - (y0 + t0 * dy)) / height;
                var ex = (x0 + t1 * dx - westDeg) / width;
                var ey = (northDeg - (y0 + t1 * dy)) / height;

                if (current.Count == 0 || t0 > 1e-9)
                {
                    if (current.Count >= 2)
                    {
                        lines.Add([.. current]);
                        orders.Add(poly.StreamOrder);
                        widths.Add(poly.WidthKm);
                    }
                    current.Clear();
                    current.Add([Math.Round(sx, 5), Math.Round(sy, 5)]);
                }
                current.Add([Math.Round(ex, 5), Math.Round(ey, 5)]);

                if (t1 < 1.0 - 1e-9)
                {
                    if (current.Count >= 2)
                    {
                        lines.Add([.. current]);
                        orders.Add(poly.StreamOrder);
                        widths.Add(poly.WidthKm);
                    }
                    current.Clear();
                }

                if (lines.Count >= 900) break;
            }

            if (current.Count >= 2)
            {
                lines.Add([.. current]);
                orders.Add(poly.StreamOrder);
                widths.Add(poly.WidthKm);
            }
            if (lines.Count >= 900) break;
        }

        return lines.Count > 0 ? ([.. lines], [.. orders], [.. widths]) : (null, null, null);
    }

    public string? MappedRiverNear(GeodeticPosition location)
    {
        if (OceanFraction <= 0) return null;
        location = PlanetaryCoordinates.Normalize(location);
        var dir = DirectionFromGeodetic(location);
        var idx = CellIndexFromDirection(location, dir);
        var riverNet = GetRiverNetwork();
        if (riverNet.HasSegments)
        {
            var start = riverNet.CellSegStart[idx];
            var end = riverNet.CellSegStart[idx + 1];
            if (end > start)
            {
                var bestDistSq = double.PositiveInfinity;
                var bestSeg = -1;
                for (var k = start; k < end; k++)
                {
                    var segIdx = riverNet.CellSegIds[k];
                    ref readonly var seg = ref riverNet.Segments[segIdx];
                    var dSq = PointSegmentDistanceSq(dir, seg.A, seg.B);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestSeg = segIdx;
                    }
                }
                if (bestSeg >= 0)
                {
                    ref readonly var seg = ref riverNet.Segments[bestSeg];
                    var searchRad = Math.Max(seg.ValleyHalfWidthRad * 2.0, 25.0 / Math.Max(100.0, Descriptor.EquatorialRadiusKm));
                    if (bestDistSq <= searchRad * searchRad)
                    {
                        var prefix = bestDistSq <= seg.HalfWidthRad * seg.HalfWidthRad ? "Drainage Channel" : "Nearby Drainage Channel";
                        return $"{prefix} #{seg.ChannelId} (order {seg.StreamOrder}, basin flow {seg.FlowAccumulation})";
                    }
                }
            }
        }
        return null;
    }

    private RiverNetwork GetRiverNetwork()
    {
        var existing = Volatile.Read(ref cachedRiverNetwork);
        if (existing is not null) return existing;
        var built = BuildRiverNetwork();
        return Interlocked.CompareExchange(ref cachedRiverNetwork, built, null) ?? built;
    }

    private RiverNetwork BuildRiverNetwork()
    {
        var count = cells.Length;
        var envClass = Descriptor.EnvironmentClass;
        var radiusKm = Math.Max(100.0, Descriptor.EquatorialRadiusKm);

        // 1. Compute Strahler stream orders in upstream -> downstream order (topological Kahn pass on river cells).
        var inDegree = new int[count];
        var maxUpOrder = new byte[count];
        var maxUpCount = new byte[count];
        var order = new byte[count];
        var queue = new Queue<int>();

        for (var i = 0; i < count; i++)
        {
            if (cells[i].HydroClass != (byte)PlanetaryWaterCoverage.River) continue;
            var d = cells[i].DownstreamCell;
            if (d >= 0 && d < count && cells[d].HydroClass == (byte)PlanetaryWaterCoverage.River)
                inDegree[d]++;
        }

        for (var i = 0; i < count; i++)
        {
            if (cells[i].HydroClass == (byte)PlanetaryWaterCoverage.River && inDegree[i] == 0)
                queue.Enqueue(i);
        }

        while (queue.TryDequeue(out var cur))
        {
            var myOrder = maxUpOrder[cur] == 0
                ? (byte)1
                : (byte)Math.Min(5, maxUpCount[cur] >= 2 ? maxUpOrder[cur] + 1 : maxUpOrder[cur]);
            order[cur] = myOrder;

            var next = cells[cur].DownstreamCell;
            if (next >= 0 && next < count && cells[next].HydroClass == (byte)PlanetaryWaterCoverage.River)
            {
                if (myOrder > maxUpOrder[next])
                {
                    maxUpOrder[next] = myOrder;
                    maxUpCount[next] = 1;
                }
                else if (myOrder == maxUpOrder[next])
                {
                    maxUpCount[next]++;
                }
                if (--inDegree[next] == 0)
                    queue.Enqueue(next);
            }
        }

        // 2. Trace connected reaches grouped by consistent Strahler stream order, then apply Chaikin spline smoothing
        //    + continuous low-frequency organic meandering (pinned at headwaters, confluences, and snapped mouths).
        var polylines = new List<RiverPolylineData>();
        var segments = new List<RiverSegment3d>();
        var visitedEdge = new HashSet<long>();
        var rawDirs = new List<Vector3d>(32);

        for (var i = 0; i < count; i++)
        {
            if (cells[i].HydroClass != (byte)PlanetaryWaterCoverage.River) continue;
            // Start a reach at headwaters or whenever stream order steps up at a confluence.
            var startReach = maxUpOrder[i] == 0 || order[i] > maxUpOrder[i];
            if (!startReach) continue;

            var reachOrder = Math.Max((int)order[i], 1);
            var reachFlow = cells[i].FlowAccumulation;
            var channelId = (i % 97) + 1;
            rawDirs.Clear();
            rawDirs.Add(CellCenterDirection(i));

            var cur = i;
            var guard = 0;
            while (cur >= 0 && cur < count && guard++ < 256)
            {
                var next = cells[cur].DownstreamCell;
                if (next < 0 || next >= count) break;
                var edgeKey = ((long)cur << 24) | (uint)next;
                if (!visitedEdge.Add(edgeKey)) break;

                var a = CellCenterDirection(cur);
                var b = CellCenterDirection(next);
                var nextHydro = cells[next].HydroClass;
                var isMouth = nextHydro is (byte)PlanetaryWaterCoverage.Ocean
                    or (byte)PlanetaryWaterCoverage.FloatingIce
                    or (byte)PlanetaryWaterCoverage.InlandLiquid;

                if (isMouth)
                {
                    var targetSurface = nextHydro == (byte)PlanetaryWaterCoverage.InlandLiquid
                        ? cells[next].LiquidSurfaceKm
                        : SeaLevelKm;
                    b = SnapMouthToShoreline(a, b, targetSurface, envClass);
                }

                rawDirs.Add(b);
                reachFlow = Math.Max(reachFlow, cells[cur].FlowAccumulation);

                if (isMouth || nextHydro != (byte)PlanetaryWaterCoverage.River || order[next] > reachOrder)
                    break;
                cur = next;
            }

            if (rawDirs.Count < 2) continue;

            // Smooth 90-degree cubed-sphere bends into organic curves, then add continuous noise meanders.
            var smoothDirs = BuildOrganicRiverCurve(rawDirs, Seed ^ (ulong)i * 0x9e3779b97f4a7c15UL);

            // Physical channel width (0.35 km order-1 streams up to ~3.6 km major continental trunks) & gentle valley width.
            var fullWidthKm = Math.Round(Math.Clamp(0.28 + 0.38 * reachOrder + Math.Sqrt(Math.Max(1, reachFlow)) * 0.085, 0.35, 3.8), 2);
            var halfWidthKm = fullWidthKm * 0.5;
            var halfWidthRad = (float)(halfWidthKm / radiusKm);
            var valleyHalfWidthRad = (float)(Math.Min(24.0, halfWidthKm * 4.8 + 4.0) / radiusKm);
            var valleyDepthKm = (float)Math.Min(0.085, 0.015 + 0.014 * reachOrder);

            for (var s = 0; s < smoothDirs.Count - 1; s++)
            {
                segments.Add(new RiverSegment3d(
                    smoothDirs[s],
                    smoothDirs[s + 1],
                    halfWidthRad,
                    valleyHalfWidthRad,
                    valleyDepthKm,
                    reachFlow,
                    channelId,
                    (byte)reachOrder));
            }

            EmitAntimeridianSafePolylines(polylines, smoothDirs, reachOrder, reachFlow, fullWidthKm);
        }

        // 3. Build compact CSR cell -> segment index covering each segment's endpoints and immediate 4-neighbors.
        var cellLists = new List<int>[count];
        for (var s = 0; s < segments.Count; s++)
        {
            var seg = segments[s];
            var mid = NormalizeDir(seg.A + seg.B);
            RegisterSegmentInCellRing(cellLists, CellIndexFromDirection(GeodeticFromDirection(seg.A), seg.A), s);
            RegisterSegmentInCellRing(cellLists, CellIndexFromDirection(GeodeticFromDirection(mid), mid), s);
            RegisterSegmentInCellRing(cellLists, CellIndexFromDirection(GeodeticFromDirection(seg.B), seg.B), s);
        }

        var cellSegStart = new int[count + 1];
        var totalLinks = 0;
        for (var i = 0; i < count; i++)
        {
            cellSegStart[i] = totalLinks;
            if (cellLists[i] is { } list)
                totalLinks += list.Count;
        }
        cellSegStart[count] = totalLinks;

        var cellSegIds = new int[totalLinks];
        for (var i = 0; i < count; i++)
        {
            if (cellLists[i] is { } list)
                list.CopyTo(cellSegIds, cellSegStart[i]);
        }

        return new RiverNetwork([.. polylines], [.. segments], cellSegStart, cellSegIds);
    }

    private Vector3d CellCenterDirection(int index) =>
        gridTopology.Directions[index];

    private Vector3d SnapMouthToShoreline(Vector3d landDir, Vector3d waterDir, double targetSurfaceKm, PlanetaryEnvironmentClass envClass)
    {
        var lo = 0.0;
        var hi = 1.0;
        var hLo = PlanetaryBackboneBuilder.EvaluateBaseElevationKm(landDir, Seed, envClass);
        if (hLo <= targetSurfaceKm) return landDir;
        for (var iter = 0; iter < 6; iter++)
        {
            var mid = 0.5 * (lo + hi);
            var p = NormalizeDir(landDir * (1.0 - mid) + waterDir * mid);
            var h = PlanetaryBackboneBuilder.EvaluateBaseElevationKm(p, Seed, envClass);
            if (h > targetSurfaceKm) lo = mid;
            else hi = mid;
        }
        return NormalizeDir(landDir * (1.0 - hi) + waterDir * hi);
    }

    /// <summary>
    /// Converts a coarse cubed-sphere reach into a smooth, organically meandering river curve:
    /// subdivides long spans, runs 2 Chaikin corner-cutting passes (eliminating 90-degree grid kinks),
    /// applies continuous 3D gradient-noise meandering perpendicular to the local tangent, and finishes
    /// with a final Chaikin pass while keeping both endpoints strictly pinned for seamless junctions and mouths.
    /// </summary>
    private static List<Vector3d> BuildOrganicRiverCurve(List<Vector3d> coarse, ulong reachSeed)
    {
        // Insert midpoints if a reach has only 2 points so it can still curve naturally.
        var pts = new List<Vector3d>(coarse.Count * 2);
        pts.Add(coarse[0]);
        for (var i = 0; i < coarse.Count - 1; i++)
        {
            var a = coarse[i];
            var b = coarse[i + 1];
            pts.Add(NormalizeDir(a + b));
            pts.Add(b);
        }

        // 2 passes of Chaikin smoothing convert 90-degree grid corners into sweeping C1 curves.
        pts = ChaikinSmoothPinned(pts);
        pts = ChaikinSmoothPinned(pts);

        // Apply gentle continuous spherical-noise meandering perpendicular to local tangent, tapered to 0 at endpoints.
        var n = pts.Count;
        if (n >= 4)
        {
            var totalLen = 0.0;
            for (var i = 0; i < n - 1; i++)
                totalLen += (pts[i + 1] - pts[i]).Length;
            var avgStep = totalLen / Math.Max(1, n - 1);
            var meanderAmp = Math.Min(0.012, avgStep * 2.1);

            var displaced = new List<Vector3d>(n) { pts[0] };
            for (var i = 1; i < n - 1; i++)
            {
                var p = pts[i];
                var tangent = pts[i + 1] - pts[i - 1];
                var perp = Cross(p, tangent);
                var perpLen = perp.Length;
                if (perpLen < 1e-9)
                {
                    displaced.Add(p);
                    continue;
                }
                perp = perp * (1.0 / perpLen);

                var u = (double)i / (n - 1);
                var endTaper = Math.Sin(Math.PI * Math.Clamp(u * 3.0, 0.0, 0.5))
                    * Math.Sin(Math.PI * Math.Clamp((1.0 - u) * 3.0, 0.0, 0.5));
                var wave = BackboneNoise.GradNoise(p.X * 42.0, p.Y * 42.0, p.Z * 42.0, reachSeed) * 0.72
                    + BackboneNoise.GradNoise(p.X * 92.0, p.Y * 92.0, p.Z * 92.0, reachSeed ^ 0xbf58476d1ce4e5b9UL) * 0.28;
                displaced.Add(NormalizeDir(p + perp * (wave * meanderAmp * endTaper)));
            }
            displaced.Add(pts[^1]);
            pts = ChaikinSmoothPinned(displaced);
        }

        return pts;
    }

    private static List<Vector3d> ChaikinSmoothPinned(List<Vector3d> input)
    {
        if (input.Count <= 2) return [.. input];
        var output = new List<Vector3d>(input.Count * 2) { input[0] };
        for (var i = 0; i < input.Count - 1; i++)
        {
            var a = input[i];
            var b = input[i + 1];
            if (i > 0)
                output.Add(NormalizeDir(a * 0.75 + b * 0.25));
            if (i < input.Count - 2)
                output.Add(NormalizeDir(a * 0.25 + b * 0.75));
        }
        output.Add(input[^1]);
        return output;
    }

    private static void EmitAntimeridianSafePolylines(List<RiverPolylineData> polylines, List<Vector3d> dirs, int streamOrder, int flow, double widthKm)
    {
        var lons = new List<double>(dirs.Count);
        var lats = new List<double>(dirs.Count);
        double minLon = double.PositiveInfinity, maxLon = double.NegativeInfinity;
        double minLat = double.PositiveInfinity, maxLat = double.NegativeInfinity;

        for (var i = 0; i < dirs.Count; i++)
        {
            var d = dirs[i];
            var lon = double.RadiansToDegrees(Math.Atan2(d.Y, d.X));
            var lat = double.RadiansToDegrees(Math.Asin(Math.Clamp(d.Z, -1.0, 1.0)));

            if (lons.Count > 0 && Math.Abs(lon - lons[^1]) > 90.0)
            {
                if (lons.Count >= 2)
                    polylines.Add(new([.. lons], [.. lats], streamOrder, flow, widthKm, minLon, maxLon, minLat, maxLat));
                lons.Clear();
                lats.Clear();
                minLon = double.PositiveInfinity;
                maxLon = double.NegativeInfinity;
                minLat = double.PositiveInfinity;
                maxLat = double.NegativeInfinity;
            }

            lons.Add(lon);
            lats.Add(lat);
            if (lon < minLon) minLon = lon;
            if (lon > maxLon) maxLon = lon;
            if (lat < minLat) minLat = lat;
            if (lat > maxLat) maxLat = lat;
        }

        if (lons.Count >= 2)
            polylines.Add(new([.. lons], [.. lats], streamOrder, flow, widthKm, minLon, maxLon, minLat, maxLat));
    }

    private void RegisterSegmentInCellRing(List<int>[] cellLists, int centerCell, int segIdx)
    {
        AddUnique(cellLists, centerCell, segIdx);
        var nbrs = gridTopology.NeighborsOf(centerCell);
        for (var k = 0; k < nbrs.Length; k++)
        {
            var ni = nbrs[k];
            if (ni >= 0) AddUnique(cellLists, ni, segIdx);
        }

        static void AddUnique(List<int>[] lists, int cell, int seg)
        {
            var list = lists[cell] ??= new List<int>(4);
            if (!list.Contains(seg)) list.Add(seg);
        }
    }

    private static GeodeticPosition GeodeticFromDirection(Vector3d d) =>
        new(Math.Asin(Math.Clamp(d.Z, -1.0, 1.0)), Math.Atan2(d.Y, d.X), 0);

    private static Vector3d NormalizeDir(Vector3d v)
    {
        var len = v.Length;
        return len > 1e-12 ? new(v.X / len, v.Y / len, v.Z / len) : new(1, 0, 0);
    }

    private static Vector3d Cross(Vector3d a, Vector3d b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    private static double PointSegmentDistanceSq(Vector3d p, Vector3d a, Vector3d b)
    {
        var abx = b.X - a.X;
        var aby = b.Y - a.Y;
        var abz = b.Z - a.Z;
        var apx = p.X - a.X;
        var apy = p.Y - a.Y;
        var apz = p.Z - a.Z;
        var abLenSq = abx * abx + aby * aby + abz * abz;
        var t = abLenSq > 1e-15 ? Math.Clamp((apx * abx + apy * aby + apz * abz) / abLenSq, 0.0, 1.0) : 0.0;
        var dx = apx - abx * t;
        var dy = apy - aby * t;
        var dz = apz - abz * t;
        return dx * dx + dy * dy + dz * dz;
    }

    private static bool ClipSegment(double p, double q, ref double first, ref double last)
    {
        if (p == 0) return q >= 0;
        var ratio = q / p;
        if (p < 0)
        {
            if (ratio > last) return false;
            if (ratio > first) first = ratio;
        }
        else
        {
            if (ratio < first) return false;
            if (ratio < last) last = ratio;
        }
        return true;
    }

    private readonly record struct RiverPolylineData(
        double[] Lons,
        double[] Lats,
        int StreamOrder,
        int FlowAccumulation,
        double WidthKm,
        double MinLon,
        double MaxLon,
        double MinLat,
        double MaxLat);

    private readonly record struct RiverSegment3d(
        Vector3d A,
        Vector3d B,
        float HalfWidthRad,
        float ValleyHalfWidthRad,
        float ValleyDepthKm,
        int FlowAccumulation,
        int ChannelId,
        byte StreamOrder);

    private sealed class RiverNetwork(
        RiverPolylineData[] polylines,
        RiverSegment3d[] segments,
        int[] cellSegStart,
        int[] cellSegIds)
    {
        public RiverPolylineData[] Polylines { get; } = polylines;
        public RiverSegment3d[] Segments { get; } = segments;
        public int[] CellSegStart { get; } = cellSegStart;
        public int[] CellSegIds { get; } = cellSegIds;
        public bool HasSegments => Segments.Length > 0;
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

/// <summary>Builds canonical planetary environment backbones for generated solid bodies (stage: planetary-environment v2).</summary>
public static class PlanetaryBackboneBuilder
{
    public const string StageName = "planetary-environment";
    public const uint StageVersion = 2;
    public const int DefaultCubedSphereFaceSize = 64;
    private const byte FlagHasLiquid = 1;

    public static PlanetaryBackbone Build(UniverseManifest manifest, PlanetaryGenerationDescriptor descriptor,
        BackboneTopologyKind topology = BackboneTopologyKind.CubedSphere, int resolution = DefaultCubedSphereFaceSize)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(descriptor);
        RequireSupportedStage(manifest);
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
            rawElevation[i] = (float)EvaluateBaseElevationKm(d, seed, envClass);
            provinces[i] = EvaluateProvinceId(d, seed);
            var absLat = Math.Abs(Math.Asin(Math.Clamp(d.Z, -1.0, 1.0)));
            bands[i] = absLat > 1.15 ? (byte)2 : absLat > 0.55 ? (byte)1 : (byte)0;
        }

        var cells = new BackboneCell[cellCount];
        var seaLevelKm = 0.0;
        var oceanFraction = 0.0;
        var oceanLiquid = PlanetaryLiquid.Water;
        var freezeTempK = 260.0;
        var hasCryoShell = false;

        if (envClass == PlanetaryEnvironmentClass.WetTerrestrial)
        {
            var baseTemp = descriptor.EstimatedSurfaceTemperatureK ?? descriptor.EquilibriumTemperatureK;
            oceanLiquid = baseTemp < 268.0 ? PlanetaryLiquid.Brine : PlanetaryLiquid.Water;
            freezeTempK = oceanLiquid == PlanetaryLiquid.Brine ? 248.0 : 260.0;
            BuildWetHydrology(descriptor, seed, gridTopology, rawElevation, provinces, bands, cells, oceanLiquid,
                freezeTempK: freezeTempK,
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
                oceanLiquid = baseTemp < 100.0 ? PlanetaryLiquid.Methane : PlanetaryLiquid.Ethane;
                freezeTempK = 72.0;
                hasCryoShell = true;
                BuildWetHydrology(descriptor, seed, gridTopology, rawElevation, provinces, bands, cells, oceanLiquid,
                    freezeTempK: freezeTempK,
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

        return new(descriptor, seed, gridTopology, seaLevelKm, oceanFraction, cells, oceanLiquid, freezeTempK, hasCryoShell);
    }

    private static void RequireSupportedStage(UniverseManifest manifest)
    {
        foreach (var stage in manifest.Stages)
        {
            if (stage.Name != StageName) continue;
            if (stage.Version is 1u or StageVersion) return;
            throw new InvalidDataException(
                $"Generation stage '{StageName}' requires version {stage.Version}, but supported versions are 1 and {StageVersion}.");
        }
        throw new InvalidDataException($"Generation stage '{StageName}' is not pinned in the universe manifest.");
    }

    internal static byte EvaluateProvinceId(Vector3d d, ulong seed)
    {
        // Domain-warped continuous tectonic province field (0=silicate, 1=sediment/basin, 2=volcanic).
        var wx = BackboneNoise.GradNoise(d.X * 2.1, d.Y * 2.1, d.Z * 2.1, seed ^ 0x517cc1b727220a95UL) * 0.24;
        var wy = BackboneNoise.GradNoise(d.X * 2.1, d.Y * 2.1, d.Z * 2.1, seed ^ 0x2545f4914f6cdd1dUL) * 0.24;
        var wz = BackboneNoise.GradNoise(d.X * 2.1, d.Y * 2.1, d.Z * 2.1, seed ^ 0x9e3779b97f4a7c15UL) * 0.24;
        var tectonic = BackboneNoise.GradNoise((d.X + wx) * 3.1, (d.Y + wy) * 3.1, (d.Z + wz) * 3.1, seed ^ 0x94d049bb133111ebUL)
            + 0.35 * BackboneNoise.GradNoise((d.X + wx) * 7.2, (d.Y + wy) * 7.2, (d.Z + wz) * 7.2, seed ^ 0xbf58476d1ce4e5b9UL);
        return tectonic > 0.28 ? (byte)2 : tectonic < -0.22 ? (byte)1 : (byte)0;
    }

    internal static double EvaluateLocalTemperatureK(
        PlanetaryGenerationDescriptor descriptor, Vector3d dir, double elevationKm, double seaLevelKm, ulong seed)
    {
        var baseTemp = descriptor.EstimatedSurfaceTemperatureK ?? descriptor.EquilibriumTemperatureK;
        var absLat = Math.Abs(Math.Asin(Math.Clamp(dir.Z, -1.0, 1.0)));
        // Subtle continuous climate wave (+-2.6 K) curves polar/sea-ice margins organically without sharp jumps.
        var climateWave = 2.6 * BackboneNoise.GradNoise(dir.X * 3.2, dir.Y * 3.2, dir.Z * 3.2, seed ^ 0x7f4a7c159e3779b9UL);
        return baseTemp + 16.0 - 44.0 * (absLat / (Math.PI / 2.0)) - Math.Max(0.0, elevationKm - seaLevelKm) * 5.0 + climateWave;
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

        // Two-scale 3D spherical domain warping creates natural peninsulas, hooked bays, fjords, and island arcs
        // with zero pole or antimeridian distortion.
        var wx = BackboneNoise.GradNoise(d.X * 2.2, d.Y * 2.2, d.Z * 2.2, seed ^ 0x3c6ef372fe94f82aUL) * 0.22
            + BackboneNoise.GradNoise(d.X * 5.8, d.Y * 5.8, d.Z * 5.8, seed ^ 0xbb67ae8584caa73bUL) * 0.055;
        var wy = BackboneNoise.GradNoise(d.X * 2.2, d.Y * 2.2, d.Z * 2.2, seed ^ 0x510e527fade682d1UL) * 0.22
            + BackboneNoise.GradNoise(d.X * 5.8, d.Y * 5.8, d.Z * 5.8, seed ^ 0x9b05688c2b3e6c1fUL) * 0.055;
        var wz = BackboneNoise.GradNoise(d.X * 2.2, d.Y * 2.2, d.Z * 2.2, seed ^ 0x1f83d9abfb41bd6bUL) * 0.22
            + BackboneNoise.GradNoise(d.X * 5.8, d.Y * 5.8, d.Z * 5.8, seed ^ 0x5be0cd19137e2179UL) * 0.055;

        var px = d.X + wx;
        var py = d.Y + wy;
        var pz = d.Z + wz;

        // 6-octave warped continental + coastal relief (canonical & LOD-invariant so coastlines stay intricate at all zooms).
        var continental = BackboneNoise.GradNoise(px * 1.85, py * 1.85, pz * 1.85, seed) * 0.52
            + BackboneNoise.GradNoise(px * 3.9, py * 3.9, pz * 3.9, seed ^ 0x9e3779b97f4a7c15UL) * 0.24
            + BackboneNoise.GradNoise(px * 8.2, py * 8.2, pz * 8.2, seed ^ 0xbf58476d1ce4e5b9UL) * 0.12
            + BackboneNoise.GradNoise(px * 17.5, py * 17.5, pz * 17.5, seed ^ 0x94d049bb133111ebUL) * 0.052
            + BackboneNoise.GradNoise(px * 36.0, py * 36.0, pz * 36.0, seed ^ 0x2545f4914f6cdd1dUL) * 0.022
            + BackboneNoise.GradNoise(px * 74.0, py * 74.0, pz * 74.0, seed ^ 0x6c62272e07bb0142UL) * 0.009;

        // C1-smooth tectonic mountain cordilleras concentrated along plate-like belts.
        var ridgeRaw = BackboneNoise.GradNoise(px * 5.4, py * 5.4, pz * 5.4, seed ^ 0xa0761d6478bd642fUL);
        var ridgeFine = BackboneNoise.GradNoise(px * 12.2, py * 12.2, pz * 12.2, seed ^ 0xe7037ed1a0b428dbUL);
        var beltMask = Math.Clamp(BackboneNoise.GradNoise(px * 2.1, py * 2.1, pz * 2.1, seed ^ 0x8ebc6af09c88c6e3UL) * 0.95 + 0.30, 0.0, 1.0);
        var ridge = ((1.0 - Math.Sqrt(ridgeRaw * ridgeRaw + 0.06)) * 0.20
            + (1.0 - Math.Sqrt(ridgeFine * ridgeFine + 0.08)) * 0.065) * beltMask;

        // Subtle archipelago / coastal island-arc scatter on wet worlds.
        var elevation = (continental + ridge) * reliefScale;
        if (envClass == PlanetaryEnvironmentClass.WetTerrestrial)
        {
            var arcMask = Math.Clamp(1.0 - Math.Abs(continental + 0.05) * 4.0, 0.0, 1.0);
            if (arcMask > 0)
            {
                var islands = BackboneNoise.GradNoise(px * 24.0, py * 24.0, pz * 24.0, seed ^ 0x589965cc75374cc3UL);
                if (islands > 0.15)
                    elevation += (islands - 0.15) * 0.42 * arcMask * reliefScale * 0.28;
            }
        }
        else if (envClass == PlanetaryEnvironmentClass.AirlessRocky)
        {
            elevation += BackboneNoise.EvaluateCraters(d, seed ^ 0x4cf5ad432745937fUL, scale: 5.5, depthKm: 0.72, density: 0.55, centralPeak: true);
            elevation += BackboneNoise.EvaluateCraters(d, seed ^ 0xd1b54a32d192ed03UL, scale: 15.0, depthKm: 0.24, density: 0.62, centralPeak: false);
        }
        else if (envClass == PlanetaryEnvironmentClass.DryTerrestrial)
        {
            elevation += BackboneNoise.EvaluateCraters(d, seed ^ 0x4cf5ad432745937fUL, scale: 6.0, depthKm: 0.48, density: 0.36, centralPeak: true);
            elevation += BackboneNoise.EvaluateCraters(d, seed ^ 0xd1b54a32d192ed03UL, scale: 16.0, depthKm: 0.15, density: 0.38, centralPeak: false);
        }
        else if (envClass == PlanetaryEnvironmentClass.FrozenWorld)
        {
            elevation += BackboneNoise.EvaluateCraters(d, seed ^ 0x4cf5ad432745937fUL, scale: 8.5, depthKm: 0.22, density: 0.26, centralPeak: false);
        }

        return elevation;
    }

    private static void BuildWetHydrology(PlanetaryGenerationDescriptor descriptor, ulong seed, PlanetaryGridTopology gridTopology,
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

        var riverThreshold = Math.Max(12, count / 480);
        var liquidFlags = PlanetaryBackbone.EncodeLiquidFlags(hasLiquid: true, oceanLiquid);

        for (var i = 0; i < count; i++)
        {
            var h = rawElevation[i];
            var localTempK = EvaluateLocalTemperatureK(descriptor, directions[i], h, seaLevelKm, seed);
            var cold = localTempK < freezeTempK;

            if (h <= seaLevelKm)
            {
                var hydro = cold ? (byte)PlanetaryWaterCoverage.FloatingIce : (byte)PlanetaryWaterCoverage.Ocean;
                cells[i] = new(h, (float)seaLevelKm, cold ? 0.004f : 0f, downstream[i], 0, hydro, 1, bands[i], liquidFlags);
            }
            else if (filled[i] > h + 0.055f && !cold)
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

        // Mark 3x3 neighborhood (including diagonals) around every InlandLiquid cell so continuous lake shoreline
        // queries stay O(1) for non-lake terrain and never clip horizontally/vertically at cell corners.
        for (var i = 0; i < count; i++)
        {
            if (cells[i].HydroClass != (byte)PlanetaryWaterCoverage.InlandLiquid) continue;
            cells[i] = cells[i] with { Flags = (byte)(cells[i].Flags | PlanetaryBackbone.FlagNearLake) };
            var nbrs = gridTopology.NeighborsOf(i);
            for (var k = 0; k < nbrs.Length; k++)
            {
                var ni = nbrs[k];
                if (ni < 0) continue;
                cells[ni] = cells[ni] with { Flags = (byte)(cells[ni].Flags | PlanetaryBackbone.FlagNearLake) };
                var diagNbrs = gridTopology.NeighborsOf(ni);
                for (var d = 0; d < diagNbrs.Length; d++)
                {
                    var di = diagNbrs[d];
                    if (di >= 0)
                        cells[di] = cells[di] with { Flags = (byte)(cells[di].Flags | PlanetaryBackbone.FlagNearLake) };
                }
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
            return new CompositeSolEnvironmentRegistry(manifest, catalogue, cache, surveyPacks: null, topology, resolution)
                .DefaultDefinitions(bodies);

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
            return new CompositeSolEnvironmentRegistry(manifest, catalogue, cache, surveyPacks: null, topology, resolution)
                .ResolveRecipe(body, definition);
        if (recipes.TryGetValue(body.Id, out var found))
            return found;
        return AuthoredPlanetaryEnvironmentRegistry.Default.ResolveRecipe(body, definition);
    }

    public string? ExpectedSurveyPackId(string bodyId) =>
        catalogue.Definition.Id == SystemId.Authored("sol")
            ? new CompositeSolEnvironmentRegistry(manifest, catalogue, cache, surveyPacks: null, topology, resolution)
                .ExpectedSurveyPackId(bodyId)
            : null;

    public string? InspectionDatum(string bodyId, BodyReferenceShape shape) =>
        catalogue.Definition.Id == SystemId.Authored("sol")
            ? new CompositeSolEnvironmentRegistry(manifest, catalogue, cache, surveyPacks: null, topology, resolution)
                .InspectionDatum(bodyId, shape)
            : shape.DatumId;

    public CelestialBody? TryGetVirtualBody(string bodyId) =>
        catalogue.Definition.Id == SystemId.Authored("sol")
            ? AuthoredPlanetaryEnvironmentRegistry.Default.TryGetVirtualBody(bodyId)
            : null;

    internal static PlanetaryEnvironmentRecipe BuildGeneratedRecipe(
        UniverseManifest manifest,
        PlanetaryGenerationDescriptor desc,
        PlanetaryBackboneCache cache,
        BackboneTopologyKind topology,
        int resolution,
        string? recipeIdOverride = null,
        string? sourceOverride = null,
        string? statusOverride = null,
        IPlanetaryAtmosphereProvider? atmosphereOverride = null)
    {
        var isPressureLevel = desc.Family is PlanetFormationFamily.GasGiant
            or PlanetFormationFamily.IceGiant or PlanetFormationFamily.SubNeptune;

        if (isPressureLevel)
        {
            return new(recipeIdOverride ?? $"generated/pressure-{desc.EnvironmentClass.ToString().ToLowerInvariant()}-v1", 1,
                PlanetaryEnvironmentRecipeKind.Generated, null,
                PlanetaryHydrology.PressureLevel, PlanetaryGeology.Unavailable,
                atmosphereOverride ?? new GeneratedAtmosphereProvider(desc, isPressureLevel: true));
        }

        Func<PlanetaryBackbone> getBackbone = () => cache.GetOrBuild(manifest, desc, topology, resolution);
        var surface = new BackboneSurfaceProvider(desc, getBackbone, sourceOverride, statusOverride);
        var hydrology = new BackboneHydrologyProvider(desc, getBackbone);
        var geology = new BackboneGeologyProvider(desc, getBackbone);
        var atmosphere = atmosphereOverride ?? new GeneratedAtmosphereProvider(desc, isPressureLevel: false);

        return new(recipeIdOverride ?? $"generated/{desc.EnvironmentClass.ToString().ToLowerInvariant()}-backbone-v2", 2,
            PlanetaryEnvironmentRecipeKind.Generated, null,
            hydrology, geology, atmosphere, surface);
    }

    private PlanetaryEnvironmentRecipe BuildRecipe(PlanetaryGenerationDescriptor desc) =>
        BuildGeneratedRecipe(manifest, desc, cache, topology, resolution);

    private sealed class BackboneSurfaceProvider(
        PlanetaryGenerationDescriptor desc,
        Func<PlanetaryBackbone> getBackbone,
        string? sourceOverride = null,
        string? statusOverride = null)
        : IPlanetarySurfaceProvider
    {
        public GeographyDescription Describe(CelestialBody body, GeographyWorldDefinition? definition, string version) =>
            new(body.Id, version, HasTerrain: true,
                sourceOverride ?? $"Quasar generated {desc.EnvironmentClass} backbone ({PlanetaryBackboneBuilder.StageName} v{PlanetaryBackboneBuilder.StageVersion})",
                desc.Physical.Shape?.Observation?.Value.DatumId ?? "Generated datum",
                EffectiveResolutionKm: desc.EquatorialRadiusKm * Math.PI / (PlanetaryBackboneBuilder.DefaultCubedSphereFaceSize * 2.0),
                VerticalUncertaintyMetres: null, MaxTileLevel: 10, Status: statusOverride);

        public GeographySurface SampleSurface(CelestialBody body, ulong seed, GeodeticPosition location, double? displaySpacingKm = null) =>
            getBackbone().SampleCanonicalSurface(location, displaySpacingKm);

        public double SlopeSpacingKm(CelestialBody body, GeographyWorldDefinition? definition) => 0.5;

        public double[][][]? MappedRiverLines(double west, double south, double east, double north) =>
            getBackbone().ExtractMappedRivers(west, south, east, north);

        public (double[][][]? Lines, int[]? Orders, double[]? WidthsKm) MappedRiverFeatures(double west, double south, double east, double north) =>
            getBackbone().ExtractMappedRiverFeatures(west, south, east, north);

        public string? MappedRiverNear(GeodeticPosition location) =>
            getBackbone().MappedRiverNear(location);
    }

    private sealed class BackboneHydrologyProvider(PlanetaryGenerationDescriptor desc, Func<PlanetaryBackbone> getBackbone)
        : IPlanetaryHydrologyProvider
    {
        private const string SourceText = "Quasar canonical planetary backbone v2";

        public PlanetaryWaterSample Sample(GeodeticPosition location, GeographySurface surface)
        {
            var backbone = getBackbone();
            var coverage = (PlanetaryWaterCoverage)surface.HydroClass;
            var liquid = backbone.OceanLiquid;
            var liquidSurface = surface.LiquidSurfaceHeightKm ?? backbone.SeaLevelKm;
            var elev = surface.EllipsoidHeightKm ?? 0.0;
            var bedElevation = Math.Min(elev, liquidSurface);
            var iceThickness = Math.Max(0.0, elev - (surface.BedrockHeightKm ?? elev));
            return coverage switch
            {
                PlanetaryWaterCoverage.Ocean => new(coverage, liquid, liquidSurface, bedElevation,
                    Math.Max(0, liquidSurface - bedElevation), null, GeographyEvidence.Synthetic, SourceText,
                    $"Canonical global backbone {liquid.ToString().ToLowerInvariant()} ocean."),
                PlanetaryWaterCoverage.InlandLiquid or PlanetaryWaterCoverage.River => new(coverage, liquid,
                    liquidSurface, bedElevation, Math.Max(0, liquidSurface - bedElevation), null,
                    GeographyEvidence.Synthetic, SourceText, $"Canonical Priority-Flood {liquid.ToString().ToLowerInvariant()} basin/channel."),
                PlanetaryWaterCoverage.GroundedIce => new(coverage, null, null, elev - iceThickness,
                    null, iceThickness, GeographyEvidence.Synthetic, SourceText,
                    desc.EnvironmentClass == PlanetaryEnvironmentClass.FrozenWorld ? "Global cryogenic ice shell." : "Polar/highland grounded ice."),
                PlanetaryWaterCoverage.FloatingIce => new(coverage, liquid, liquidSurface, bedElevation,
                    Math.Max(0, liquidSurface - bedElevation), Math.Max(0.004, iceThickness), GeographyEvidence.Synthetic, SourceText,
                    "Sea ice over canonical ocean basin."),
                _ => new(PlanetaryWaterCoverage.Dry, null, null, null, null, null, GeographyEvidence.Synthetic, SourceText, null),
            };
        }
    }

    private sealed class BackboneGeologyProvider(PlanetaryGenerationDescriptor desc, Func<PlanetaryBackbone> getBackbone)
        : IPlanetaryGeologyProvider
    {
        private const string SourceText = "Quasar canonical planetary backbone v2";

        public PlanetaryGeologicUnit? SurfaceUnit(string bodyId, ulong seed, GeodeticPosition location,
            GeographySurface surface, PlanetaryWaterSample water)
        {
            if (water.Coverage == PlanetaryWaterCoverage.GroundedIce)
                return new("backbone-ice", "Glaciated crust", "water-ice", GeographyEvidence.Synthetic, SourceText, "Canonical backbone ice unit.");
            var backbone = getBackbone();
            var dir = PlanetaryBackbone.DirectionFromGeodetic(PlanetaryCoordinates.Normalize(location));
            var province = water.Coverage is PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid
                or PlanetaryWaterCoverage.River or PlanetaryWaterCoverage.FloatingIce
                ? (byte)1
                : PlanetaryBackboneBuilder.EvaluateProvinceId(dir, backbone.Seed);
            return province switch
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
            if (water.Coverage == PlanetaryWaterCoverage.GroundedIce)
                return "water-ice";
            if (water.Liquid is PlanetaryLiquid.Methane or PlanetaryLiquid.Ethane)
                return "hydrocarbons";

            var backbone = getBackbone();
            var dir = PlanetaryBackbone.DirectionFromGeodetic(PlanetaryCoordinates.Normalize(location));
            var province = water.Coverage is PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid
                or PlanetaryWaterCoverage.River or PlanetaryWaterCoverage.FloatingIce
                ? (byte)1
                : PlanetaryBackboneBuilder.EvaluateProvinceId(dir, backbone.Seed);
            var deposit = BackboneNoise.GradNoise(dir.X * 6.5, dir.Y * 6.5, dir.Z * 6.5, seed ^ 0x6c62272e07bb0142UL);
            return province switch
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
            var comp = desc.Physical.Environment?.AtmosphereComposition?.Observation?.Value;
            var molarMass = EstimateMolarMass(comp, isPressureLevel);
            var scaleHeightKm = GasConstant * refT / (1_000.0 * g * molarMass);
            var minH = isPressureLevel ? -scaleHeightKm * Math.Log(2.0) : -10.0;
            var maxH = Math.Clamp(scaleHeightKm * 5.0, 20.0, 300.0);
            if (h < minH - 1e-9 || h > maxH + 1e-9)
                return new(isPressureLevel ? "1 bar" : "Generated datum", h, minH, maxH, null, null, null,
                    GeographyEvidence.Unavailable, SourceText, "Outside supported altitude range.", []);

            var pressure = refP * Math.Exp(-h / scaleHeightKm);
            var temperature = Math.Max(35.0, refT - 4.0 * Math.Clamp(h, 0, scaleHeightKm * 2.0));
            var density = pressure * molarMass / (GasConstant * temperature);
            var list = ImmutableArray.CreateBuilder<AtmosphericConstituent>();
            if (comp is not null)
            {
                foreach (var c in comp.Constituents)
                    list.Add(new(c.Species, c.Fraction, comp.Basis, pressure * c.Fraction, density * c.Fraction));
            }
            return new(isPressureLevel ? "1 bar" : "Generated datum", h, minH, maxH, pressure, temperature, density,
                GeographyEvidence.Synthetic, SourceText, "Bounded isothermal/tropospheric column.", list.ToImmutable());
        }

        private static double EstimateMolarMass(BodyComposition? composition, bool isPressureLevel)
        {
            var fallback = isPressureLevel ? 0.0023 : 0.034;
            if (composition is null || composition.Constituents.IsDefaultOrEmpty
                || composition.Basis == CompositionBasis.MassFraction)
                return fallback;
            var weighted = 0.0;
            var totalFrac = 0.0;
            foreach (var c in composition.Constituents)
            {
                var mm = c.Species switch
                {
                    "H2" => 0.002016,
                    "He" => 0.004003,
                    "CH4" => 0.016043,
                    "H2O" => 0.018015,
                    "N2" or "CO" => 0.028014,
                    "O2" => 0.031998,
                    "Ar" => 0.039948,
                    "CO2" => 0.044010,
                    _ => 0.0,
                };
                if (mm > 0 && c.Fraction > 0)
                {
                    weighted += mm * c.Fraction;
                    totalFrac += c.Fraction;
                }
            }
            return totalFrac >= 0.5 ? weighted / totalFrac : fallback;
        }
    }
}

/// <summary>
/// Unified Sol planetary environment registry implementing Economy Gameplay V1 Phase A parity:
/// preserves exact scientific survey packs when installed, activates provenance-tagged deterministic
/// PlanetaryBackbone v2 fallback when packs are absent, brings Luna and all applicable Sol moons,
/// dwarf planets, and major asteroids onto common generated-world contracts, keeps gas/ice giants
/// on 1-bar pressure-level atmosphere models, and exposes explicit SmallBodyAnchor/NonSurface status.
/// </summary>
public sealed class CompositeSolEnvironmentRegistry : IPlanetaryEnvironmentProviderRegistry
{
    private readonly UniverseManifest manifest;
    private readonly GeneratedSystemCatalogue catalogue;
    private readonly PlanetaryBackboneCache cache;
    private readonly PlanetarySurveyPacks? surveyPacks;
    private readonly BackboneTopologyKind topology;
    private readonly int resolution;
    private readonly Dictionary<string, PlanetaryEnvironmentRecipe> recipes = new(StringComparer.Ordinal);
    private readonly HashSet<string> installedSurveyPackBodies = new(StringComparer.Ordinal);

    private static readonly PlanetaryEnvironmentRecipe SmallBodyAnchorRecipe = new(
        "sol/small-body-anchor-v1", 1, PlanetaryEnvironmentRecipeKind.Unavailable, null,
        PlanetaryHydrology.GenericSurface, PlanetaryGeology.Unavailable, PlanetaryAtmosphere.Unavailable,
        new NonTerrainDescriptionProvider(
            "Small/irregular body physical reference",
            "Small/irregular body (SmallBodyAnchor) — continuous planetographic surface mapping is inapplicable; suited for orbital or micro-gravity anchor operations."));

    private static readonly PlanetaryEnvironmentRecipe PhotosphereRecipe = new(
        "sol/photosphere-v1", 1, PlanetaryEnvironmentRecipeKind.Unavailable, null,
        PlanetaryHydrology.PressureLevel, PlanetaryGeology.Unavailable, PlanetaryAtmosphere.Unavailable,
        new NonTerrainDescriptionProvider(
            "Solar photosphere reference",
            "Stellar photosphere — planetary surface mapping is inapplicable."));

    private static readonly PlanetaryEnvironmentRecipe OrbitalStationRecipe = new(
        "sol/orbital-station-v1", 1, PlanetaryEnvironmentRecipeKind.Unavailable, null,
        PlanetaryHydrology.PressureLevel, PlanetaryGeology.Unavailable, PlanetaryAtmosphere.Unavailable,
        new NonTerrainDescriptionProvider(
            "Orbital installation reference",
            "Orbital station — managed via orbital installation contracts rather than planetary surface terrain."));

    public CompositeSolEnvironmentRegistry(
        UniverseManifest manifest,
        GeneratedSystemCatalogue catalogue,
        PlanetaryBackboneCache cache,
        PlanetarySurveyPacks? surveyPacks = null,
        BackboneTopologyKind topology = BackboneTopologyKind.CubedSphere,
        int resolution = PlanetaryBackboneBuilder.DefaultCubedSphereFaceSize)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(cache);
        this.manifest = manifest;
        this.catalogue = catalogue;
        this.cache = cache;
        this.surveyPacks = surveyPacks;
        this.topology = topology;
        this.resolution = resolution;

        foreach (var (localId, desc) in catalogue.Descriptors)
        {
            var tier = SolBodyDescriptorCatalog.ClassifyTier(localId);
            if (tier == SolSurfaceParityTier.SurveyPackWithBackboneFallback)
            {
                var expectedPack = AuthoredPlanetaryEnvironmentRegistry.Default.ExpectedSurveyPackId(localId);
                if (expectedPack is not null && surveyPacks is not null
                    && surveyPacks.Find(new(localId, PlanetaryGeography.StableSeed(localId), PlanetaryGeography.CurrentVersion, expectedPack)) is not null)
                {
                    installedSurveyPackBodies.Add(localId);
                    continue;
                }

                AuthoredPlanetaryEnvironmentRegistry.AuthoredSolRecipes.TryGetValue(localId, out var authoredSolRecipe);
                recipes[localId] = GeneratedPlanetaryEnvironmentRegistry.BuildGeneratedRecipe(
                    manifest,
                    desc,
                    cache,
                    topology,
                    resolution,
                    recipeIdOverride: $"sol-fallback/{desc.EnvironmentClass.ToString().ToLowerInvariant()}-backbone-v2",
                    sourceOverride: $"Quasar deterministic terrain fallback ({PlanetaryBackboneBuilder.StageName} v{PlanetaryBackboneBuilder.StageVersion} · survey pack '{expectedPack}' not installed)",
                    statusOverride: $"Deterministic fallback terrain active — install survey pack '{expectedPack}' for measured real-world topography.",
                    atmosphereOverride: authoredSolRecipe?.Atmosphere);
            }
            else if (tier == SolSurfaceParityTier.BackboneSolidSurface)
            {
                recipes[localId] = GeneratedPlanetaryEnvironmentRegistry.BuildGeneratedRecipe(
                    manifest,
                    desc,
                    cache,
                    topology,
                    resolution,
                    recipeIdOverride: $"sol-supplemented/{desc.EnvironmentClass.ToString().ToLowerInvariant()}-backbone-v2",
                    sourceOverride: $"Quasar Sol supplemented {desc.EnvironmentClass} backbone ({PlanetaryBackboneBuilder.StageName} v{PlanetaryBackboneBuilder.StageVersion} · real physical baseline + deterministic terrain)",
                    statusOverride: "Real physical baseline supplemented with deterministic terrain (no scientific DEM pack installed).");
            }
        }
    }

    public ImmutableArray<GeographyWorldDefinition> DefaultDefinitions(IReadOnlyDictionary<string, CelestialBody> bodies)
    {
        var list = ImmutableArray.CreateBuilder<GeographyWorldDefinition>();
        foreach (var (localId, desc) in catalogue.Descriptors)
        {
            if (!bodies.TryGetValue(localId, out var body)
                || body.Physical?.Shape?.Observation?.Value is not { } shape
                || !shape.SupportsGeodeticCoordinates())
                continue;

            if (installedSurveyPackBodies.Contains(localId))
            {
                var packId = AuthoredPlanetaryEnvironmentRegistry.Default.ExpectedSurveyPackId(localId);
                list.Add(new(localId, PlanetaryGeography.StableSeed(localId), PlanetaryGeography.CurrentVersion, packId));
            }
            else
            {
                var seed = manifest.RandomFor(desc.BodyId, PlanetaryBackboneBuilder.StageName, "world-def").UInt64(0);
                list.Add(new(localId, seed, PlanetaryGeography.CurrentVersion));
            }
        }
        return list.ToImmutable();
    }

    public PlanetaryEnvironmentRecipe ResolveRecipe(CelestialBody body, GeographyWorldDefinition? definition)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (installedSurveyPackBodies.Contains(body.Id))
            return AuthoredPlanetaryEnvironmentRegistry.Default.ResolveRecipe(body, definition);
        if (recipes.TryGetValue(body.Id, out var parityRecipe))
            return parityRecipe;

        var tier = SolBodyDescriptorCatalog.ClassifyTier(body.Id);
        return tier switch
        {
            SolSurfaceParityTier.PressureLevelAtmosphere =>
                AuthoredPlanetaryEnvironmentRegistry.Default.ResolveRecipe(body, definition),
            SolSurfaceParityTier.SmallBodyAnchor => SmallBodyAnchorRecipe,
            SolSurfaceParityTier.NonSurface when body.Kind == CelestialBodyKind.Star => PhotosphereRecipe,
            SolSurfaceParityTier.NonSurface when body.Kind == CelestialBodyKind.Station => OrbitalStationRecipe,
            _ => AuthoredPlanetaryEnvironmentRegistry.Default.ResolveRecipe(body, definition),
        };
    }

    public string? ExpectedSurveyPackId(string bodyId) =>
        installedSurveyPackBodies.Contains(bodyId)
            ? AuthoredPlanetaryEnvironmentRegistry.Default.ExpectedSurveyPackId(bodyId)
            : null;

    public string? InspectionDatum(string bodyId, BodyReferenceShape shape) =>
        shape.SupportsGeodeticCoordinates()
            ? shape.DatumId ?? AuthoredPlanetaryEnvironmentRegistry.Default.InspectionDatum(bodyId, shape)
            : shape.DatumId;

    public CelestialBody? TryGetVirtualBody(string bodyId) =>
        AuthoredPlanetaryEnvironmentRegistry.Default.TryGetVirtualBody(bodyId);

    private sealed class NonTerrainDescriptionProvider(string source, string status) : IPlanetarySurfaceProvider
    {
        public GeographyDescription Describe(CelestialBody body, GeographyWorldDefinition? definition, string version) =>
            new(body.Id, version, HasTerrain: false, source, body.Physical?.Shape?.Observation?.Value.DatumId,
                null, null, 0, status);

        public GeographySurface SampleSurface(CelestialBody body, ulong seed, GeodeticPosition location, double? displaySpacingKm = null) =>
            new(null, null, GeographyEvidence.NotApplicable);

        public double SlopeSpacingKm(CelestialBody body, GeographyWorldDefinition? definition) => 1.0;
    }
}

internal static class BackboneNoise
{
    internal static double FractalDetail(Vector3d direction, double radiusKm, double spanKm, ulong seed, double? spacingKm)
    {
        var value = 0.0;
        var amp = 0.48;
        var span = spanKm;
        for (var oct = 0; oct < 7; oct++)
        {
            if (spacingKm is { } s)
            {
                if (s * 1.6 >= span) break;
                var fade = Math.Clamp((span / s - 1.6) / 1.4, 0.0, 1.0);
                var freq = radiusKm / span;
                value += amp * fade * GradNoise(direction.X * freq, direction.Y * freq, direction.Z * freq, seed + (ulong)oct * 5279);
            }
            else
            {
                var freq = radiusKm / span;
                value += amp * GradNoise(direction.X * freq, direction.Y * freq, direction.Z * freq, seed + (ulong)oct * 5279);
            }
            amp *= 0.48;
            span *= 0.42;
            if (span < 0.04) break;
        }
        return Math.Clamp(value, -1.0, 1.0);
    }

    /// <summary>
    /// Fast, zero-allocation 2x2x2 lattice Voronoi impact crater field.
    /// Radii stay strictly within 0.40 lattice units so craters never cross outside the 8 nearest cells
    /// (zero boundary discontinuities, 3.4x faster than 3x3x3 Voronoi).
    /// </summary>
    internal static double EvaluateCraters(Vector3d d, ulong seed, double scale, double depthKm, double density, bool centralPeak)
    {
        var px = d.X * scale;
        var py = d.Y * scale;
        var pz = d.Z * scale;
        var bx = (long)Math.Round(px);
        var by = (long)Math.Round(py);
        var bz = (long)Math.Round(pz);
        var total = 0.0;

        for (var ox = -1; ox <= 0; ox++)
        {
            var cx = bx + ox;
            for (var oy = -1; oy <= 0; oy++)
            {
                var cy = by + oy;
                for (var oz = -1; oz <= 0; oz++)
                {
                    var cz = bz + oz;
                    var h = Hash(cx, cy, cz, seed);
                    var chance = ((h >> 11) & 0xFFFF) * (1.0 / 65536.0);
                    if (chance > density) continue;

                    // Deterministic crater center inside [cx - 0.10, cx + 0.10] + cell offset so outer rim stays in 2x2x2 box.
                    var jx = cx + 0.5 + (((h >> 27) & 0x3FF) * (1.0 / 1024.0) - 0.5) * 0.44;
                    var jy = cy + 0.5 + (((h >> 37) & 0x3FF) * (1.0 / 1024.0) - 0.5) * 0.44;
                    var jz = cz + 0.5 + (((h >> 47) & 0x3FF) * (1.0 / 1024.0) - 0.5) * 0.44;
                    var radius = 0.14 + (((h >> 57) & 0x7F) * (1.0 / 128.0)) * 0.14; // [0.14, 0.28]
                    var outerR = radius * 1.32; // <= 0.37

                    var dx = px - jx;
                    var dy = py - jy;
                    var dz = pz - jz;
                    var distSq = dx * dx + dy * dy + dz * dz;
                    if (distSq >= outerR * outerR) continue;

                    var r = Math.Sqrt(distSq) / radius;
                    var sizeScale = radius * (1.0 / 0.28);
                    double shape;
                    if (r < 0.78)
                    {
                        var u = r / 0.78;
                        var bowl = (u * u - 1.0) * 0.92;
                        if (centralPeak && sizeScale > 0.75 && r < 0.24)
                        {
                            var pk = 1.0 - r / 0.24;
                            bowl += 0.28 * pk * pk;
                        }
                        shape = bowl;
                    }
                    else if (r < 1.0)
                    {
                        var u = (r - 0.78) / 0.22;
                        var s = u * u * (3.0 - 2.0 * u);
                        shape = -0.36 * (1.0 - s) + 0.24 * s;
                    }
                    else
                    {
                        var u = 1.0 - (r - 1.0) / 0.32;
                        shape = 0.24 * u * u * (3.0 - 2.0 * u);
                    }
                    total += shape * depthKm * sizeScale;
                }
            }
        }
        return total;
    }

    internal static double ValueNoise(Vector3d p, ulong seed) => GradNoise(p.X, p.Y, p.Z, seed);

    /// <summary>C2-continuous 3D quintic Perlin gradient noise (12 edge gradients, zero heap allocations).</summary>
    internal static double GradNoise(double x, double y, double z, ulong seed)
    {
        var xi = (long)Math.Floor(x);
        var yi = (long)Math.Floor(y);
        var zi = (long)Math.Floor(z);
        var xf = x - xi;
        var yf = y - yi;
        var zf = z - zi;
        var u = Fade(xf);
        var v = Fade(yf);
        var w = Fade(zf);

        var n000 = Grad(Hash(xi, yi, zi, seed), xf, yf, zf);
        var n100 = Grad(Hash(xi + 1, yi, zi, seed), xf - 1.0, yf, zf);
        var n010 = Grad(Hash(xi, yi + 1, zi, seed), xf, yf - 1.0, zf);
        var n110 = Grad(Hash(xi + 1, yi + 1, zi, seed), xf - 1.0, yf - 1.0, zf);
        var n001 = Grad(Hash(xi, yi, zi + 1, seed), xf, yf, zf - 1.0);
        var n101 = Grad(Hash(xi + 1, yi, zi + 1, seed), xf - 1.0, yf, zf - 1.0);
        var n011 = Grad(Hash(xi, yi + 1, zi + 1, seed), xf, yf - 1.0, zf - 1.0);
        var n111 = Grad(Hash(xi + 1, yi + 1, zi + 1, seed), xf - 1.0, yf - 1.0, zf - 1.0);

        var x00 = n000 + u * (n100 - n000);
        var x10 = n010 + u * (n110 - n010);
        var x01 = n001 + u * (n101 - n001);
        var x11 = n011 + u * (n111 - n011);
        var y0 = x00 + v * (x10 - x00);
        var y1 = x01 + v * (x11 - x01);
        return y0 + w * (y1 - y0);
    }

    internal static double HashSigned(ulong key)
    {
        unchecked
        {
            var n = (key ^ (key >> 30)) * 0xbf58476d1ce4e5b9UL;
            n = (n ^ (n >> 27)) * 0x94d049bb133111ebUL;
            return ((n ^ (n >> 31)) >> 11) * (2.0 / (1UL << 53)) - 1.0;
        }
    }

    private static ulong Hash(long i, long j, long k, ulong seed)
    {
        unchecked
        {
            var n = seed ^ (ulong)i * 0x9e3779b185ebca87UL ^ (ulong)j * 0xc2b2ae3d27d4eb4fUL ^ (ulong)k * 0x165667b19e3779f9UL;
            n = (n ^ (n >> 30)) * 0xbf58476d1ce4e5b9UL;
            n = (n ^ (n >> 27)) * 0x94d049bb133111ebUL;
            return n ^ (n >> 31);
        }
    }

    private static double Grad(ulong hash, double x, double y, double z) =>
        (hash & 15) switch
        {
            0 => x + y,
            1 => -x + y,
            2 => x - y,
            3 => -x - y,
            4 => x + z,
            5 => -x + z,
            6 => x - z,
            7 => -x - z,
            8 => y + z,
            9 => -y + z,
            10 => y - z,
            11 => -y - z,
            12 => y + x,
            13 => -y + z,
            14 => y - x,
            _ => -y - z,
        };

    private static double Fade(double t) => t * t * t * (t * (t * 6.0 - 15.0) + 10.0);
}
