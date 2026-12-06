using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Quasar.Simulation;

/// <summary>Live structural and memory telemetry for a <see cref="PlanetarySpatialTree"/> instance.</summary>
public readonly record struct PlanetarySpatialIndexStats(
    int EntityCount,
    int NodeCount,
    int MaxDepth,
    int PopulatedFaces,
    bool IsTreeMaterialized,
    int LinearThreshold,
    long EstimatedBytes,
    int StaleBoundUpdates,
    int RebuildCount);

/// <summary>
/// Conservative outward-rounded 32-byte 4D bounding volume:
/// unit-sphere direction AABB (X, Y, Z in [-1, 1]) + ellipsoid normal height interval [MinH, MaxH] in km.
///
/// Mathematical guarantee against <c>PlanetarySpatialIndex.LocalOffsetMetres</c>:
/// For any two geodetic points (φ₁, λ₁) and (φ₂, λ₂) with |Δλ| ≤ π,
///   ‖u₁ - u₂‖₂² = 4 sin²(Δφ/2) + 4 cos(φ₁) cos(φ₂) sin²(Δλ/2)
///               ≤ Δφ² + cos²((φ₁ + φ₂)/2) Δλ² = (d_local / R)²
/// because 4 sin²(x/2) ≤ x² and cos²((φ₁ + φ₂)/2) - cos(φ₁) cos(φ₂) = sin²((φ₁ - φ₂)/2) ≥ 0.
/// Therefore any pair within LocalOffsetMetres limit L has unit-sphere chord ≤ L / R, so outward-rounded
/// unit-sphere AABB intersection is strictly conservative (zero false negatives) across poles,
/// the ±180° antimeridian, cube-face seams, and oblate ellipsoids.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly struct SpatialBounds4f
{
    private const float UnitSphereLimit = 1.0001f;

    public readonly float MinX, MaxX;
    public readonly float MinY, MaxY;
    public readonly float MinZ, MaxZ;
    public readonly float MinH, MaxH;

    public SpatialBounds4f(float minX, float maxX, float minY, float maxY, float minZ, float maxZ, float minH, float maxH)
    {
        MinX = minX;
        MaxX = maxX;
        MinY = minY;
        MaxY = maxY;
        MinZ = minZ;
        MaxZ = maxZ;
        MinH = minH;
        MaxH = maxH;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float FloorUnit(double value) => MathF.Max(-UnitSphereLimit, MathF.BitDecrement((float)value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float CeilUnit(double value) => MathF.Min(UnitSphereLimit, MathF.BitIncrement((float)value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float FloorHeight(double value) => MathF.BitDecrement((float)value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float CeilHeight(double value) => MathF.BitIncrement((float)value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SpatialBounds4f FromRegion(
        PlanetarySpatialRegion region,
        double invEffectiveRadiusM,
        out byte face,
        out float u,
        out float v,
        out float chordF)
    {
        var (sinLat, cosLat) = Math.SinCos(double.DegreesToRadians(region.CenterLatitudeDegrees));
        var (sinLon, cosLon) = Math.SinCos(double.DegreesToRadians(region.CenterLongitudeDegrees));
        var ux = cosLat * cosLon;
        var uy = cosLat * sinLon;
        var uz = sinLat;
        var (f, fu, fv) = PlanetaryBackbone.FaceUvFromDirection(new(ux, uy, uz));
        face = (byte)f;
        u = (float)fu;
        v = (float)fv;

        // Use max(FootprintRadiusMetres, BoundingRadiusKm * 1000) so tall vertical structures are also
        // strictly enclosed for 3D Euclidean spherical-volume queries.
        var radiusM = Math.Max(region.FootprintRadiusMetres, region.BoundingRadiusKm * 1000.0);
        var chord = (radiusM + 0.01) * invEffectiveRadiusM + 2e-6;
        chordF = (float)chord;
        return new(
            FloorUnit(ux - chord), CeilUnit(ux + chord),
            FloorUnit(uy - chord), CeilUnit(uy + chord),
            FloorUnit(uz - chord), CeilUnit(uz + chord),
            FloorHeight(region.BottomHeightKm - 1e-6), CeilHeight(region.TopHeightKm + 1e-6));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SpatialBounds4f FromPointRadius(
        GeodeticPosition normalizedCenter,
        double radiusKm,
        double? minHeightKm,
        double? maxHeightKm,
        double invEffectiveRadiusM,
        double extraChordPadding = 0.0)
    {
        var (sinLat, cosLat) = Math.SinCos(normalizedCenter.LatitudeRadians);
        var (sinLon, cosLon) = Math.SinCos(normalizedCenter.LongitudeRadians);
        var ux = cosLat * cosLon;
        var uy = cosLat * sinLon;
        var uz = sinLat;
        var chord = (Math.Max(0.0, radiusKm) * 1000.0 + 0.01) * invEffectiveRadiusM + 2e-6 + extraChordPadding;
        return new(
            FloorUnit(ux - chord), CeilUnit(ux + chord),
            FloorUnit(uy - chord), CeilUnit(uy + chord),
            FloorUnit(uz - chord), CeilUnit(uz + chord),
            minHeightKm is { } lo ? FloorHeight(lo - 1e-6) : float.NegativeInfinity,
            maxHeightKm is { } hi ? CeilHeight(hi + 1e-6) : float.PositiveInfinity);
    }

    public static SpatialBounds4f FromCubedSphereCell(
        int face, int resolution, int i, int j,
        double? minHeightKm, double? maxHeightKm)
    {
        var (minU, maxU, minV, maxV) = PlanetaryGridTopology.CubedSphereCellUvBounds(resolution, i, j);
        var midU = (minU + maxU) * 0.5;
        var midV = (minV + maxV) * 0.5;

        // Sample all 4 corners, 4 edge midpoints, and center; a gnomonic patch on the unit sphere is
        // convex along great-circle edges, and sampling midpoints plus a small sagitta pad encloses the spherical cap.
        ReadOnlySpan<(double U, double V)> pts =
        [
            (minU, minV), (maxU, minV), (minU, maxV), (maxU, maxV),
            (midU, minV), (midU, maxV), (minU, midV), (maxU, midV),
            (midU, midV),
        ];

        double minX = 1, maxX = -1, minY = 1, maxY = -1, minZ = 1, maxZ = -1;
        for (var k = 0; k < pts.Length; k++)
        {
            var d = PlanetaryBackbone.DirectionFromFaceUv(face, pts[k].U, pts[k].V);
            if (d.X < minX) minX = d.X;
            if (d.X > maxX) maxX = d.X;
            if (d.Y < minY) minY = d.Y;
            if (d.Y > maxY) maxY = d.Y;
            if (d.Z < minZ) minZ = d.Z;
            if (d.Z > maxZ) maxZ = d.Z;
        }

        // Conservative outward sagitta margin for curved spherical patch edges between sample points
        var halfStep = 1.0 / resolution;
        var sagittaPad = Math.Min(0.15, halfStep * halfStep * 0.5 + 1e-5);
        return new(
            FloorUnit(minX - sagittaPad), CeilUnit(maxX + sagittaPad),
            FloorUnit(minY - sagittaPad), CeilUnit(maxY + sagittaPad),
            FloorUnit(minZ - sagittaPad), CeilUnit(maxZ + sagittaPad),
            minHeightKm is { } lo ? FloorHeight(lo - 1e-6) : float.NegativeInfinity,
            maxHeightKm is { } hi ? CeilHeight(hi + 1e-6) : float.PositiveInfinity);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SpatialBounds4f Union(in SpatialBounds4f a, in SpatialBounds4f b) => new(
        MathF.Min(a.MinX, b.MinX), MathF.Max(a.MaxX, b.MaxX),
        MathF.Min(a.MinY, b.MinY), MathF.Max(a.MaxY, b.MaxY),
        MathF.Min(a.MinZ, b.MinZ), MathF.Max(a.MaxZ, b.MaxZ),
        MathF.Min(a.MinH, b.MinH), MathF.Max(a.MaxH, b.MaxH));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Overlaps(in SpatialBounds4f other) =>
        MinX <= other.MaxX && MaxX >= other.MinX
        && MinY <= other.MaxY && MaxY >= other.MinY
        && MinZ <= other.MaxZ && MaxZ >= other.MinZ
        && MinH <= other.MaxH && MaxH >= other.MinH;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool OverlapsHorizontal(in SpatialBounds4f other) =>
        MinX <= other.MaxX && MaxX >= other.MinX
        && MinY <= other.MaxY && MaxY >= other.MinY
        && MinZ <= other.MaxZ && MaxZ >= other.MinZ;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ContainsPoint(float ux, float uy, float uz, float heightKm, bool checkVertical) =>
        ux >= MinX && ux <= MaxX
        && uy >= MinY && uy <= MaxY
        && uz >= MinZ && uz <= MaxZ
        && (!checkVertical || (heightKm >= MinH && heightKm <= MaxH));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Contains(in SpatialBounds4f inner) =>
        inner.MinX >= MinX && inner.MaxX <= MaxX
        && inner.MinY >= MinY && inner.MaxY <= MaxY
        && inner.MinZ >= MinZ && inner.MaxZ <= MaxZ
        && inner.MinH >= MinH && inner.MaxH <= MaxH;
}

/// <summary>
/// Sparse hierarchical planetary spatial index combining:
/// <list type="bullet">
///   <item>A small-N linear fast path (default ≤ 48 entities) using cached 32-byte 4D bounds with zero tree allocation.</item>
///   <item>A sparse 6-face cubed-sphere quadtree aligned with <see cref="PlanetaryBackbone"/>'s canonical projection,
///         materializing only occupied faces and cells.</item>
///   <item>Multi-scale single-owner placement so large regional regions (weather systems, biomes, excavations) remain
///         at scale-appropriate ancestors with zero duplicate entity references.</item>
///   <item>Adaptive vertical binary splitting when dense clusters span multiple altitude/depth layers
///         (subterranean, aquatic, surface, atmospheric).</item>
///   <item>Tight conservative 32-byte unit-sphere + altitude bounds for zero-false-negative pruning across poles,
///         the ±180° antimeridian, oblate ellipsoids, and cube-face boundaries, paired with exact geometric verification.</item>
/// </list>
///
/// Concurrency: all read/query methods are strictly read-only and stack-allocated, allowing unlimited concurrent
/// readers without locks whenever no writer (<see cref="Upsert"/>, <see cref="Remove"/>, <see cref="Clear"/>,
/// <see cref="RefitBounds"/>, <see cref="Rebuild"/>) is running concurrently.
/// </summary>
public sealed class PlanetarySpatialTree
{
    /// <summary>Default small-collection threshold below which a flat bounds-filtered linear scan is used.</summary>
    public const int DefaultLinearThreshold = 48;

    private const int MaxLeafCapacity = 16;
    private const int MaxHorizontalDepth = 18; // 2^18 subdivisions/face (~30 m cell width on Earth)
    private const int MaxTotalDepth = 24;
    private const byte FlagNonEmpty = 1;
    private const byte FlagUnsplittable = 2;

    // Exact 64-byte single-cache-line node layout
    [StructLayout(LayoutKind.Sequential)]
    private struct Node
    {
        public SpatialBounds4f Bounds; // 32 B
        public int Parent;             // 4 B
        public int FirstChild;         // 4 B (-1 for leaf)
        public int HeadEntity;         // 4 B (-1 for empty direct entity list)
        public int EntityCount;        // 4 B (direct entities attached at this node)
        public float CenterU;          // 4 B
        public float CenterV;          // 4 B
        public float SplitParam;       // 4 B (halfSpanU for quad/leaf; splitHeightKm for vertical split)
        public byte ChildCount;        // 1 B (0 = leaf, 2 = vertical split, 4 = quad split)
        public byte Face;              // 1 B
        public byte Depth;             // 1 B
        public byte Flags;             // 1 B
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EntitySlot
    {
        public PlanetarySpatialEntry Entry;
        public SpatialBounds4f Bounds;
        public float U;
        public float V;
        public float Chord;
        public int NodeIndex;
        public int PrevInNode;
        public int NextInNode;
        public byte Face;
        public byte Active;
    }

    private static readonly Comparison<PlanetarySpatialEntry> EntryIdComparison = static (a, b) =>
        string.CompareOrdinal(a.EntityId, b.EntityId);

    private readonly double bodyRadiusKm;
    private readonly double effectiveRadiusKm;
    private readonly double invEffectiveRadiusM;
    private readonly double minSurfaceRadiusKm;
    private readonly int linearThreshold;

    private Node[]? nodes;
    private int nodeCount;
    private EntitySlot[] slots;
    private int slotCount;
    private int activeCount;
    private readonly Stack<int> freeSlots = new();
    private readonly Dictionary<string, int> idToSlot;
    private readonly int[] faceRoots = [-1, -1, -1, -1, -1, -1];
    private bool isTreeMaterialized;
    private int maxDepthObserved;
    private int staleBoundUpdates;
    private int rebuildCount;
    private double minRecordedBottomHeightKm;
    private float maxRecordedChord;

    public PlanetarySpatialTree(
        BodyReferenceShape shape,
        int linearThreshold = DefaultLinearThreshold,
        int initialCapacity = 0)
        : this(
            Math.Sqrt(RequireShape(shape).EquatorialRadiusKm * shape.PolarRadiusKm),
            Math.Min(shape.EquatorialRadiusKm, shape.PolarRadiusKm),
            linearThreshold,
            initialCapacity)
    {
    }

    public PlanetarySpatialTree(
        double bodyRadiusKm,
        int linearThreshold = DefaultLinearThreshold,
        int initialCapacity = 0)
        : this(bodyRadiusKm, bodyRadiusKm, linearThreshold, initialCapacity)
    {
    }

    private PlanetarySpatialTree(double bodyRadiusKm, double minSurfaceRadiusKm, int linearThreshold, int initialCapacity)
    {
        if (!double.IsFinite(bodyRadiusKm) || bodyRadiusKm <= 0)
            throw new ArgumentOutOfRangeException(nameof(bodyRadiusKm), "Body radius must be finite and positive.");
        ArgumentOutOfRangeException.ThrowIfNegative(linearThreshold);
        ArgumentOutOfRangeException.ThrowIfNegative(initialCapacity);

        this.bodyRadiusKm = bodyRadiusKm;
        effectiveRadiusKm = Math.Max(1.0, bodyRadiusKm);
        invEffectiveRadiusM = 1.0 / (effectiveRadiusKm * 1000.0);
        this.minSurfaceRadiusKm = Math.Max(1.0, Math.Min(minSurfaceRadiusKm, bodyRadiusKm));
        this.linearThreshold = linearThreshold;

        var cap = Math.Max(8, initialCapacity);
        slots = new EntitySlot[cap];
        idToSlot = new Dictionary<string, int>(initialCapacity, StringComparer.Ordinal);
        minRecordedBottomHeightKm = 0.0;
        maxRecordedChord = 0f;
    }

    public double BodyRadiusKm => bodyRadiusKm;
    public int Count => activeCount;
    public int LinearThreshold => linearThreshold;
    public bool IsTreeMaterialized => isTreeMaterialized;

    /// <summary>Creates and populates a spatial tree from an initial collection of entries.</summary>
    public static PlanetarySpatialTree Create(
        BodyReferenceShape shape,
        IEnumerable<PlanetarySpatialEntry> entries,
        int linearThreshold = DefaultLinearThreshold)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(entries);
        var initialCapacity = entries.TryGetNonEnumeratedCount(out var count) ? count : 0;
        var tree = new PlanetarySpatialTree(shape, linearThreshold, initialCapacity);
        tree.UpsertRange(entries);
        return tree;
    }

    /// <summary>Creates and populates a spatial tree from an initial collection of entries.</summary>
    public static PlanetarySpatialTree Create(
        double bodyRadiusKm,
        IEnumerable<PlanetarySpatialEntry> entries,
        int linearThreshold = DefaultLinearThreshold)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var initialCapacity = entries.TryGetNonEnumeratedCount(out var count) ? count : 0;
        var tree = new PlanetarySpatialTree(bodyRadiusKm, linearThreshold, initialCapacity);
        tree.UpsertRange(entries);
        return tree;
    }

    public void UpsertRange(IEnumerable<PlanetarySpatialEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries is PlanetarySpatialEntry[] array)
        {
            EnsureCapacity(activeCount + array.Length);
            for (var i = 0; i < array.Length; i++)
                Upsert(array[i]);
            return;
        }
        if (entries is ImmutableArray<PlanetarySpatialEntry> immutable && !immutable.IsDefault)
        {
            EnsureCapacity(activeCount + immutable.Length);
            for (var i = 0; i < immutable.Length; i++)
                Upsert(immutable[i]);
            return;
        }
        foreach (var entry in entries)
            Upsert(entry);
    }

    public void EnsureCapacity(int entityCapacity)
    {
        if (entityCapacity > slots.Length)
            Array.Resize(ref slots, Math.Max(slots.Length * 2, entityCapacity));
        idToSlot.EnsureCapacity(entityCapacity);
        if (entityCapacity > linearThreshold && nodes is null)
            MaterializeTree(entityCapacity);
    }

    public bool Contains(string entityId)
    {
        ArgumentNullException.ThrowIfNull(entityId);
        return idToSlot.ContainsKey(entityId);
    }

    public bool TryGet(string entityId, out PlanetarySpatialEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entityId);
        if (idToSlot.TryGetValue(entityId, out var slotIdx))
        {
            entry = slots[slotIdx].Entry;
            return true;
        }
        entry = default;
        return false;
    }

    /// <summary>
    /// Inserts a new entity or relocates/resizes an existing entity.
    /// In-cell relocations execute in O(1) without tree restructuring.
    /// </summary>
    public void Upsert(PlanetarySpatialEntry entry)
    {
        if (string.IsNullOrEmpty(entry.EntityId))
            throw new ArgumentException("EntityId must be non-empty.", nameof(entry));
        ArgumentNullException.ThrowIfNull(entry.Region);

        var bounds = SpatialBounds4f.FromRegion(entry.Region, invEffectiveRadiusM, out var face, out var u, out var v, out var chord);
        if (entry.Region.BottomHeightKm < minRecordedBottomHeightKm)
            minRecordedBottomHeightKm = entry.Region.BottomHeightKm;
        if (chord > maxRecordedChord)
            maxRecordedChord = chord;

        if (idToSlot.TryGetValue(entry.EntityId, out var slotIdx))
        {
            ref var slot = ref slots[slotIdx];
            var shrunk = !bounds.Contains(in slot.Bounds);
            slot.Entry = entry;
            slot.Bounds = bounds;
            slot.U = u;
            slot.V = v;
            slot.Chord = chord;

            if (!isTreeMaterialized)
            {
                slot.Face = face;
                return;
            }

            var curNode = slot.NodeIndex;
            ref var node = ref nodes![curNode];

            // Fast path: entity stayed inside its current leaf cell and did not outgrow its scale tier
            if (slot.Face == face && node.ChildCount == 0
                && MathF.Abs(u - node.CenterU) <= node.SplitParam
                && MathF.Abs(v - node.CenterV) <= node.SplitParam
                && (node.Depth == 0 || chord <= node.SplitParam * 1.5f)
                && !CrossedVerticalParentSplit(curNode, (float)entry.Region.CenterHeightKm))
            {
                if (!node.Bounds.Contains(in bounds))
                    ExpandAncestors(curNode, in bounds);
                if (shrunk)
                    TrackStaleBoundUpdate();
                return;
            }

            // Cross-cell move or scale change: O(1) detach + O(depth) reinsert
            DetachFromNode(slotIdx);
            slot.Face = face;
            InsertSlot(slotIdx);
            TrackStaleBoundUpdate();
            return;
        }

        int newSlot;
        if (freeSlots.Count > 0)
        {
            newSlot = freeSlots.Pop();
        }
        else
        {
            if (slotCount == slots.Length)
                Array.Resize(ref slots, slots.Length * 2);
            newSlot = slotCount++;
        }

        slots[newSlot] = new EntitySlot
        {
            Entry = entry,
            Bounds = bounds,
            U = u,
            V = v,
            Chord = chord,
            NodeIndex = -1,
            PrevInNode = -1,
            NextInNode = -1,
            Face = face,
            Active = 1,
        };
        idToSlot[entry.EntityId] = newSlot;
        activeCount++;

        if (!isTreeMaterialized)
        {
            if (activeCount > linearThreshold)
                MaterializeTree(activeCount);
        }
        else
        {
            InsertSlot(newSlot);
        }
    }

    /// <summary>Removes an entity in O(1) time without array shifting.</summary>
    public bool Remove(string entityId)
    {
        ArgumentNullException.ThrowIfNull(entityId);
        if (!idToSlot.Remove(entityId, out var slotIdx))
            return false;

        if (isTreeMaterialized)
            DetachFromNode(slotIdx);

        slots[slotIdx].Active = 0;
        slots[slotIdx].Entry = default;
        freeSlots.Push(slotIdx);
        activeCount--;

        if (activeCount == 0)
        {
            ClearInternal();
            return true;
        }

        if (isTreeMaterialized)
            TrackStaleBoundUpdate();

        return true;
    }

    /// <summary>Clears all entities and releases tree node storage.</summary>
    public void Clear()
    {
        idToSlot.Clear();
        ClearInternal();
    }

    /// <summary>
    /// Tightens all internal node bounding volumes bottom-up without reallocating tree nodes.
    /// Safe to invoke on the writer thread after heavy removals or relocations.
    /// </summary>
    public void RefitBounds()
    {
        staleBoundUpdates = 0;
        RecomputeGlobalExtrema();
        if (!isTreeMaterialized || nodes is null)
            return;

        for (var f = 0; f < 6; f++)
        {
            var root = faceRoots[f];
            if (root >= 0)
                RefitSubtree(root);
        }
    }

    /// <summary>
    /// Rebuilds the spatial hierarchy cleanly from active entities, reclaiming fragmented nodes and
    /// demoting back to the zero-node linear fast path if <see cref="Count"/> ≤ <see cref="LinearThreshold"/>.
    /// </summary>
    public void Rebuild()
    {
        rebuildCount++;
        staleBoundUpdates = 0;

        if (activeCount == 0)
        {
            ClearInternal();
            return;
        }

        // Compact active slots densely
        var compact = new EntitySlot[Math.Max(8, activeCount)];
        var write = 0;
        minRecordedBottomHeightKm = 0.0;
        maxRecordedChord = 0f;
        for (var i = 0; i < slotCount; i++)
        {
            if (slots[i].Active == 0)
                continue;
            var s = slots[i];
            s.NodeIndex = -1;
            s.PrevInNode = -1;
            s.NextInNode = -1;
            compact[write] = s;
            idToSlot[s.Entry.EntityId] = write;
            if (s.Entry.Region.BottomHeightKm < minRecordedBottomHeightKm)
                minRecordedBottomHeightKm = s.Entry.Region.BottomHeightKm;
            if (s.Chord > maxRecordedChord)
                maxRecordedChord = s.Chord;
            write++;
        }

        slots = compact;
        slotCount = write;
        freeSlots.Clear();
        Array.Fill(faceRoots, -1);
        nodeCount = 0;
        maxDepthObserved = 0;

        if (activeCount <= linearThreshold)
        {
            nodes = null;
            isTreeMaterialized = false;
            return;
        }

        isTreeMaterialized = true;
        nodes = new Node[Math.Max(32, activeCount / 4 + 16)];
        for (var i = 0; i < slotCount; i++)
            InsertSlot(i);
    }

    public PlanetarySpatialIndexStats GetStats()
    {
        var populatedFaces = 0;
        if (isTreeMaterialized && nodes is not null)
        {
            for (var f = 0; f < 6; f++)
                if (faceRoots[f] >= 0 && (nodes[faceRoots[f]].Flags & FlagNonEmpty) != 0)
                    populatedFaces++;
        }

        long bytes = (long)slots.Length * Unsafe.SizeOf<EntitySlot>()
            + (long)idToSlot.Count * 40 // approximate Dictionary bucket/entry overhead
            + (long)freeSlots.Count * sizeof(int)
            + (nodes is not null ? (long)nodes.Length * Unsafe.SizeOf<Node>() : 0L)
            + 256;

        return new(
            activeCount,
            nodeCount,
            maxDepthObserved,
            populatedFaces,
            isTreeMaterialized,
            linearThreshold,
            bytes,
            staleBoundUpdates,
            rebuildCount);
    }

    public ImmutableArray<PlanetarySpatialEntry> SnapshotEntries()
    {
        if (activeCount == 0)
            return [];
        var list = new List<PlanetarySpatialEntry>(activeCount);
        CopyEntriesTo(list);
        list.Sort(EntryIdComparison);
        return [.. list];
    }

    public void CopyEntriesTo(List<PlanetarySpatialEntry> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var localSlots = slots;
        var count = slotCount;
        for (var i = 0; i < count; i++)
        {
            if (localSlots[i].Active != 0)
                destination.Add(localSlots[i].Entry);
        }
    }

    // =========================================================================
    // Queries — Zero-Allocation Buffer Overloads & Deterministic ImmutableArray
    // =========================================================================

    /// <summary>Finds all entities whose 2D footprint (and optional 3D vertical band) covers <paramref name="point"/>.</summary>
    public ImmutableArray<PlanetarySpatialEntry> QueryPoint(GeodeticPosition point, bool checkVertical = false)
    {
        if (activeCount == 0)
            return [];
        var results = new List<PlanetarySpatialEntry>(8);
        QueryPoint(point, checkVertical, results);
        if (results.Count > 1)
            results.Sort(EntryIdComparison);
        return [.. results];
    }

    /// <summary>Zero-allocation point query appending matching entities into <paramref name="results"/>.</summary>
    public void QueryPoint(GeodeticPosition point, bool checkVertical, List<PlanetarySpatialEntry> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (activeCount == 0)
            return;

        var norm = PlanetaryCoordinates.Normalize(point);
        var (sinLat, cosLat) = Math.SinCos(norm.LatitudeRadians);
        var (sinLon, cosLon) = Math.SinCos(norm.LongitudeRadians);
        var ux = (float)(cosLat * cosLon);
        var uy = (float)(cosLat * sinLon);
        var uz = (float)sinLat;
        var h = (float)norm.HeightKm;
        var localSlots = slots;

        if (!isTreeMaterialized)
        {
            var count = slotCount;
            for (var i = 0; i < count; i++)
            {
                if (localSlots[i].Active != 0
                    && localSlots[i].Bounds.ContainsPoint(ux, uy, uz, h, checkVertical)
                    && PlanetarySpatialIndex.ContainsPoint(localSlots[i].Entry.Region, norm, bodyRadiusKm, checkVertical))
                {
                    results.Add(localSlots[i].Entry);
                }
            }
            return;
        }

        var localNodes = nodes!;
        Span<int> stack = stackalloc int[160];
        var sp = 0;
        for (var f = 0; f < 6; f++)
        {
            var r = faceRoots[f];
            if (r >= 0 && (localNodes[r].Flags & FlagNonEmpty) != 0
                && localNodes[r].Bounds.ContainsPoint(ux, uy, uz, h, checkVertical))
            {
                stack[sp++] = r;
            }
        }

        while (sp > 0)
        {
            ref readonly var node = ref localNodes[stack[--sp]];
            for (var s = node.HeadEntity; s >= 0; s = localSlots[s].NextInNode)
            {
                if (localSlots[s].Bounds.ContainsPoint(ux, uy, uz, h, checkVertical)
                    && PlanetarySpatialIndex.ContainsPoint(localSlots[s].Entry.Region, norm, bodyRadiusKm, checkVertical))
                {
                    results.Add(localSlots[s].Entry);
                }
            }
            if (node.ChildCount > 0)
            {
                var fc = node.FirstChild;
                for (var c = 0; c < node.ChildCount; c++)
                {
                    var ci = fc + c;
                    if ((localNodes[ci].Flags & FlagNonEmpty) != 0
                        && localNodes[ci].Bounds.ContainsPoint(ux, uy, uz, h, checkVertical))
                    {
                        stack[sp++] = ci;
                    }
                }
            }
        }
    }

    /// <summary>Finds all entities whose footprint intersects a circular search radius and optional vertical slab.</summary>
    public ImmutableArray<PlanetarySpatialEntry> QueryRadiusKm(
        GeodeticPosition center,
        double radiusKm,
        double? minHeightKm = null,
        double? maxHeightKm = null)
    {
        if (activeCount == 0)
            return [];
        var results = new List<PlanetarySpatialEntry>(16);
        QueryRadiusKm(center, radiusKm, minHeightKm, maxHeightKm, results);
        if (results.Count > 1)
            results.Sort(EntryIdComparison);
        return [.. results];
    }

    /// <summary>Zero-allocation radius + vertical slab query appending matches into <paramref name="results"/>.</summary>
    public void QueryRadiusKm(
        GeodeticPosition center,
        double radiusKm,
        double? minHeightKm,
        double? maxHeightKm,
        List<PlanetarySpatialEntry> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (activeCount == 0)
            return;

        var norm = PlanetaryCoordinates.Normalize(center);
        var qBounds = SpatialBounds4f.FromPointRadius(norm, radiusKm, minHeightKm, maxHeightKm, invEffectiveRadiusM);
        var centerLatDeg = double.RadiansToDegrees(norm.LatitudeRadians);
        var centerLonDeg = double.RadiansToDegrees(norm.LongitudeRadians);
        var radiusM = Math.Max(0.0, radiusKm) * 1000.0;
        var metresPerRad = effectiveRadiusKm * 1000.0;
        var localSlots = slots;

        if (!isTreeMaterialized)
        {
            var count = slotCount;
            for (var i = 0; i < count; i++)
            {
                if (localSlots[i].Active != 0 && localSlots[i].Bounds.Overlaps(in qBounds))
                    VerifyRadiusCandidate(in localSlots[i].Entry, centerLatDeg, centerLonDeg, radiusM, metresPerRad, minHeightKm, maxHeightKm, results);
            }
            return;
        }

        var localNodes = nodes!;
        Span<int> stack = stackalloc int[160];
        var sp = 0;
        for (var f = 0; f < 6; f++)
        {
            var r = faceRoots[f];
            if (r >= 0 && (localNodes[r].Flags & FlagNonEmpty) != 0 && localNodes[r].Bounds.Overlaps(in qBounds))
                stack[sp++] = r;
        }

        while (sp > 0)
        {
            ref readonly var node = ref localNodes[stack[--sp]];
            for (var s = node.HeadEntity; s >= 0; s = localSlots[s].NextInNode)
            {
                if (localSlots[s].Bounds.Overlaps(in qBounds))
                    VerifyRadiusCandidate(in localSlots[s].Entry, centerLatDeg, centerLonDeg, radiusM, metresPerRad, minHeightKm, maxHeightKm, results);
            }
            if (node.ChildCount > 0)
            {
                var fc = node.FirstChild;
                for (var c = 0; c < node.ChildCount; c++)
                {
                    var ci = fc + c;
                    if ((localNodes[ci].Flags & FlagNonEmpty) != 0 && localNodes[ci].Bounds.Overlaps(in qBounds))
                        stack[sp++] = ci;
                }
            }
        }
    }

    /// <summary>Finds all entities whose 2D oriented footprint intersects <paramref name="footprint"/>.</summary>
    public ImmutableArray<PlanetarySpatialEntry> QueryFootprint(PlanetarySpatialRegion footprint, string? excludeEntityId = null)
    {
        ArgumentNullException.ThrowIfNull(footprint);
        if (activeCount == 0)
            return [];
        var results = new List<PlanetarySpatialEntry>(8);
        QueryFootprint(footprint, excludeEntityId, results);
        if (results.Count > 1)
            results.Sort(EntryIdComparison);
        return [.. results];
    }

    /// <summary>Zero-allocation 2D OBB footprint intersection query.</summary>
    public void QueryFootprint(PlanetarySpatialRegion footprint, string? excludeEntityId, List<PlanetarySpatialEntry> results)
    {
        ArgumentNullException.ThrowIfNull(footprint);
        ArgumentNullException.ThrowIfNull(results);
        if (activeCount == 0)
            return;

        var qBounds = SpatialBounds4f.FromRegion(footprint, invEffectiveRadiusM, out _, out _, out _, out _);
        var localSlots = slots;

        if (!isTreeMaterialized)
        {
            var count = slotCount;
            for (var i = 0; i < count; i++)
            {
                if (localSlots[i].Active != 0 && localSlots[i].Bounds.OverlapsHorizontal(in qBounds))
                    VerifyFootprintCandidate(in localSlots[i].Entry, footprint, excludeEntityId, results);
            }
            return;
        }

        var localNodes = nodes!;
        Span<int> stack = stackalloc int[160];
        var sp = 0;
        for (var f = 0; f < 6; f++)
        {
            var r = faceRoots[f];
            if (r >= 0 && (localNodes[r].Flags & FlagNonEmpty) != 0 && localNodes[r].Bounds.OverlapsHorizontal(in qBounds))
                stack[sp++] = r;
        }

        while (sp > 0)
        {
            ref readonly var node = ref localNodes[stack[--sp]];
            for (var s = node.HeadEntity; s >= 0; s = localSlots[s].NextInNode)
            {
                if (localSlots[s].Bounds.OverlapsHorizontal(in qBounds))
                    VerifyFootprintCandidate(in localSlots[s].Entry, footprint, excludeEntityId, results);
            }
            if (node.ChildCount > 0)
            {
                var fc = node.FirstChild;
                for (var c = 0; c < node.ChildCount; c++)
                {
                    var ci = fc + c;
                    if ((localNodes[ci].Flags & FlagNonEmpty) != 0 && localNodes[ci].Bounds.OverlapsHorizontal(in qBounds))
                        stack[sp++] = ci;
                }
            }
        }
    }

    /// <summary>Finds all entities whose 3D region (2D OBB + vertical band) intersects <paramref name="volume"/>.</summary>
    public ImmutableArray<PlanetarySpatialEntry> QueryVolume(PlanetarySpatialRegion volume, string? excludeEntityId = null)
    {
        ArgumentNullException.ThrowIfNull(volume);
        if (activeCount == 0)
            return [];
        var results = new List<PlanetarySpatialEntry>(8);
        QueryVolume(volume, excludeEntityId, results);
        if (results.Count > 1)
            results.Sort(EntryIdComparison);
        return [.. results];
    }

    /// <summary>Zero-allocation 3D volume (2D OBB + vertical band) intersection query.</summary>
    public void QueryVolume(PlanetarySpatialRegion volume, string? excludeEntityId, List<PlanetarySpatialEntry> results)
    {
        ArgumentNullException.ThrowIfNull(volume);
        ArgumentNullException.ThrowIfNull(results);
        if (activeCount == 0)
            return;

        var qBounds = SpatialBounds4f.FromRegion(volume, invEffectiveRadiusM, out _, out _, out _, out _);
        var localSlots = slots;

        if (!isTreeMaterialized)
        {
            var count = slotCount;
            for (var i = 0; i < count; i++)
            {
                if (localSlots[i].Active != 0 && localSlots[i].Bounds.Overlaps(in qBounds))
                    VerifyVolumeCandidate(in localSlots[i].Entry, volume, excludeEntityId, results);
            }
            return;
        }

        var localNodes = nodes!;
        Span<int> stack = stackalloc int[160];
        var sp = 0;
        for (var f = 0; f < 6; f++)
        {
            var r = faceRoots[f];
            if (r >= 0 && (localNodes[r].Flags & FlagNonEmpty) != 0 && localNodes[r].Bounds.Overlaps(in qBounds))
                stack[sp++] = r;
        }

        while (sp > 0)
        {
            ref readonly var node = ref localNodes[stack[--sp]];
            for (var s = node.HeadEntity; s >= 0; s = localSlots[s].NextInNode)
            {
                if (localSlots[s].Bounds.Overlaps(in qBounds))
                    VerifyVolumeCandidate(in localSlots[s].Entry, volume, excludeEntityId, results);
            }
            if (node.ChildCount > 0)
            {
                var fc = node.FirstChild;
                for (var c = 0; c < node.ChildCount; c++)
                {
                    var ci = fc + c;
                    if ((localNodes[ci].Flags & FlagNonEmpty) != 0 && localNodes[ci].Bounds.Overlaps(in qBounds))
                        stack[sp++] = ci;
                }
            }
        }
    }

    /// <summary>
    /// Finds all entities whose 3D body-fixed bounding sphere intersects a true 3D Euclidean sphere
    /// centered at <paramref name="center"/> with radius <paramref name="radiusKm"/>.
    /// Useful for 3D radar, sonar, seismic, and blast spheres across surface, aquatic, subterranean, and atmospheric domains.
    /// </summary>
    public ImmutableArray<PlanetarySpatialEntry> QuerySphericalVolumeKm(
        BodyReferenceShape shape,
        GeodeticPosition center,
        double radiusKm)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (activeCount == 0)
            return [];
        var results = new List<PlanetarySpatialEntry>(16);
        QuerySphericalVolumeKm(shape, center, radiusKm, results);
        if (results.Count > 1)
            results.Sort(EntryIdComparison);
        return [.. results];
    }

    /// <summary>Zero-allocation 3D Euclidean spherical volume query in body-fixed coordinates.</summary>
    public void QuerySphericalVolumeKm(
        BodyReferenceShape shape,
        GeodeticPosition center,
        double radiusKm,
        List<PlanetarySpatialEntry> results)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(results);
        if (activeCount == 0)
            return;

        var norm = PlanetaryCoordinates.Normalize(center);
        var clampedRadiusKm = Math.Max(0.0, radiusKm);
        var centerEcef = PlanetaryCoordinates.ToBodyFixed(shape, norm);

        // Compute conservative minimum radial distance to guarantee zero false negatives on oblate or subterranean queries
        var minRadiusKm = Math.Max(1.0, minSurfaceRadiusKm + Math.Min(0.0, Math.Min(norm.HeightKm - clampedRadiusKm, minRecordedBottomHeightKm)));
        var radialScale = Math.Max(1.0, effectiveRadiusKm / minRadiusKm);
        var extraChord = (clampedRadiusKm / minRadiusKm - clampedRadiusKm / effectiveRadiusKm)
            + (radialScale - 1.0) * maxRecordedChord + 1e-5;
        var qBounds = SpatialBounds4f.FromPointRadius(norm, clampedRadiusKm, null, null, invEffectiveRadiusM, extraChord);
        var localSlots = slots;

        if (!isTreeMaterialized)
        {
            var count = slotCount;
            for (var i = 0; i < count; i++)
            {
                if (localSlots[i].Active != 0 && localSlots[i].Bounds.OverlapsHorizontal(in qBounds)
                    && PlanetarySpatialIndex.IntersectsSphericalVolumeKm(localSlots[i].Entry.Region, centerEcef, clampedRadiusKm))
                {
                    results.Add(localSlots[i].Entry);
                }
            }
            return;
        }

        var localNodes = nodes!;
        Span<int> stack = stackalloc int[160];
        var sp = 0;
        for (var f = 0; f < 6; f++)
        {
            var r = faceRoots[f];
            if (r >= 0 && (localNodes[r].Flags & FlagNonEmpty) != 0 && localNodes[r].Bounds.OverlapsHorizontal(in qBounds))
                stack[sp++] = r;
        }

        while (sp > 0)
        {
            ref readonly var node = ref localNodes[stack[--sp]];
            for (var s = node.HeadEntity; s >= 0; s = localSlots[s].NextInNode)
            {
                if (localSlots[s].Bounds.OverlapsHorizontal(in qBounds)
                    && PlanetarySpatialIndex.IntersectsSphericalVolumeKm(localSlots[s].Entry.Region, centerEcef, clampedRadiusKm))
                {
                    results.Add(localSlots[s].Entry);
                }
            }
            if (node.ChildCount > 0)
            {
                var fc = node.FirstChild;
                for (var c = 0; c < node.ChildCount; c++)
                {
                    var ci = fc + c;
                    if ((localNodes[ci].Flags & FlagNonEmpty) != 0 && localNodes[ci].Bounds.OverlapsHorizontal(in qBounds))
                        stack[sp++] = ci;
                }
            }
        }
    }

    /// <summary>
    /// Finds both 2D footprint overlaps and 3D volume overlaps against <paramref name="candidate"/> in a single traversal.
    /// Returns deterministically ordered entity IDs.
    /// </summary>
    public (ImmutableArray<string> Overlaps2d, ImmutableArray<string> Overlaps3d) FindOverlaps(
        PlanetarySpatialRegion candidate,
        string? excludeEntityId = null)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (activeCount == 0)
            return ([], []);
        var o2 = new List<string>(8);
        var o3 = new List<string>(8);
        FindOverlaps(candidate, excludeEntityId, o2, o3);
        if (o2.Count > 1) o2.Sort(StringComparer.Ordinal);
        if (o3.Count > 1) o3.Sort(StringComparer.Ordinal);
        return ([.. o2], [.. o3]);
    }

    /// <summary>Zero-allocation combined 2D/3D overlap query appending matching IDs into caller-provided buffers.</summary>
    public void FindOverlaps(
        PlanetarySpatialRegion candidate,
        string? excludeEntityId,
        List<string> overlaps2d,
        List<string> overlaps3d)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(overlaps2d);
        ArgumentNullException.ThrowIfNull(overlaps3d);
        if (activeCount == 0)
            return;

        var qBounds = SpatialBounds4f.FromRegion(candidate, invEffectiveRadiusM, out _, out _, out _, out _);
        var localSlots = slots;

        if (!isTreeMaterialized)
        {
            var count = slotCount;
            for (var i = 0; i < count; i++)
            {
                if (localSlots[i].Active != 0 && localSlots[i].Bounds.OverlapsHorizontal(in qBounds))
                    VerifyOverlapCandidate(in localSlots[i].Entry, candidate, excludeEntityId, overlaps2d, overlaps3d);
            }
            return;
        }

        var localNodes = nodes!;
        Span<int> stack = stackalloc int[160];
        var sp = 0;
        for (var f = 0; f < 6; f++)
        {
            var r = faceRoots[f];
            if (r >= 0 && (localNodes[r].Flags & FlagNonEmpty) != 0 && localNodes[r].Bounds.OverlapsHorizontal(in qBounds))
                stack[sp++] = r;
        }

        while (sp > 0)
        {
            ref readonly var node = ref localNodes[stack[--sp]];
            for (var s = node.HeadEntity; s >= 0; s = localSlots[s].NextInNode)
            {
                if (localSlots[s].Bounds.OverlapsHorizontal(in qBounds))
                    VerifyOverlapCandidate(in localSlots[s].Entry, candidate, excludeEntityId, overlaps2d, overlaps3d);
            }
            if (node.ChildCount > 0)
            {
                var fc = node.FirstChild;
                for (var c = 0; c < node.ChildCount; c++)
                {
                    var ci = fc + c;
                    if ((localNodes[ci].Flags & FlagNonEmpty) != 0 && localNodes[ci].Bounds.OverlapsHorizontal(in qBounds))
                        stack[sp++] = ci;
                }
            }
        }
    }

    /// <summary>
    /// Queries all entities overlapping a canonical <see cref="PlanetaryBackbone"/> cubed-sphere cell
    /// (plus optional vertical slab). Bridges planetary geography/terrain/biome modifications directly to entities.
    /// </summary>
    public ImmutableArray<PlanetarySpatialEntry> QueryBackboneCell(
        int face,
        int resolution,
        int i,
        int j,
        double? minHeightKm = null,
        double? maxHeightKm = null)
    {
        if ((uint)face >= 6u)
            throw new ArgumentOutOfRangeException(nameof(face), "Cubed-sphere face must be in [0, 5].");
        var results = new List<PlanetarySpatialEntry>(16);
        QueryBackboneCell(face, resolution, i, j, minHeightKm, maxHeightKm, results);
        if (results.Count > 1)
            results.Sort(EntryIdComparison);
        return [.. results];
    }

    /// <summary>Zero-allocation cubed-sphere backbone cell query.</summary>
    public void QueryBackboneCell(
        int face,
        int resolution,
        int i,
        int j,
        double? minHeightKm,
        double? maxHeightKm,
        List<PlanetarySpatialEntry> results)
    {
        if ((uint)face >= 6u)
            throw new ArgumentOutOfRangeException(nameof(face), "Cubed-sphere face must be in [0, 5].");
        ArgumentNullException.ThrowIfNull(results);
        if (activeCount == 0)
            return;

        var cellBounds = SpatialBounds4f.FromCubedSphereCell(face, resolution, i, j, minHeightKm, maxHeightKm);
        var (minU, maxU, minV, maxV) = PlanetaryGridTopology.CubedSphereCellUvBounds(resolution, i, j);
        var localSlots = slots;

        if (!isTreeMaterialized)
        {
            var count = slotCount;
            for (var s = 0; s < count; s++)
            {
                if (localSlots[s].Active != 0 && localSlots[s].Bounds.Overlaps(in cellBounds))
                    VerifyBackboneCellCandidate(in localSlots[s], face, minU, maxU, minV, maxV, minHeightKm, maxHeightKm, results);
            }
            return;
        }

        var localNodes = nodes!;
        Span<int> stack = stackalloc int[160];
        var sp = 0;
        for (var f = 0; f < 6; f++)
        {
            var r = faceRoots[f];
            if (r >= 0 && (localNodes[r].Flags & FlagNonEmpty) != 0 && localNodes[r].Bounds.Overlaps(in cellBounds))
                stack[sp++] = r;
        }

        while (sp > 0)
        {
            ref readonly var node = ref localNodes[stack[--sp]];
            for (var s = node.HeadEntity; s >= 0; s = localSlots[s].NextInNode)
            {
                if (localSlots[s].Bounds.Overlaps(in cellBounds))
                    VerifyBackboneCellCandidate(in localSlots[s], face, minU, maxU, minV, maxV, minHeightKm, maxHeightKm, results);
            }
            if (node.ChildCount > 0)
            {
                var fc = node.FirstChild;
                for (var c = 0; c < node.ChildCount; c++)
                {
                    var ci = fc + c;
                    if ((localNodes[ci].Flags & FlagNonEmpty) != 0 && localNodes[ci].Bounds.Overlaps(in cellBounds))
                        stack[sp++] = ci;
                }
            }
        }
    }

    // =========================================================================
    // Internal Tree Construction, Splitting & Maintenance
    // =========================================================================

    private void ClearInternal()
    {
        Array.Clear(slots, 0, slotCount);
        slotCount = 0;
        activeCount = 0;
        freeSlots.Clear();
        Array.Fill(faceRoots, -1);
        nodes = null;
        nodeCount = 0;
        isTreeMaterialized = false;
        maxDepthObserved = 0;
        staleBoundUpdates = 0;
        minRecordedBottomHeightKm = 0.0;
        maxRecordedChord = 0f;
    }

    private void MaterializeTree(int expectedEntities)
    {
        isTreeMaterialized = true;
        nodes = new Node[Math.Max(32, expectedEntities / 4 + 16)];
        nodeCount = 0;
        maxDepthObserved = 0;
        Array.Fill(faceRoots, -1);
        for (var i = 0; i < slotCount; i++)
        {
            if (slots[i].Active != 0)
                InsertSlot(i);
        }
    }

    private int AllocNodes(int count)
    {
        if (nodeCount + count > nodes!.Length)
            Array.Resize(ref nodes, Math.Max(nodes.Length * 2, nodeCount + count));
        var start = nodeCount;
        nodeCount += count;
        return start;
    }

    private int GetOrCreateFaceRoot(byte face)
    {
        var idx = faceRoots[face];
        if (idx >= 0)
            return idx;

        idx = AllocNodes(1);
        nodes![idx] = new Node
        {
            Parent = -1,
            FirstChild = -1,
            HeadEntity = -1,
            EntityCount = 0,
            CenterU = 0f,
            CenterV = 0f,
            SplitParam = 1f,
            ChildCount = 0,
            Face = face,
            Depth = 0,
            Flags = 0,
        };
        faceRoots[face] = idx;
        return idx;
    }

    private void InsertSlot(int slotIdx)
    {
        ref var slot = ref slots[slotIdx];
        var cur = GetOrCreateFaceRoot(slot.Face);

        while (true)
        {
            ref var node = ref nodes![cur];
            if ((node.Flags & FlagNonEmpty) == 0)
            {
                node.Bounds = slot.Bounds;
                node.Flags |= FlagNonEmpty;
            }
            else
            {
                node.Bounds = SpatialBounds4f.Union(in node.Bounds, in slot.Bounds);
            }

            if (node.ChildCount == 0)
            {
                AttachToNode(cur, slotIdx);
                if (node.EntityCount > MaxLeafCapacity
                    && node.Depth < MaxTotalDepth
                    && (node.Flags & FlagUnsplittable) == 0)
                {
                    SplitLeaf(cur);
                }
                return;
            }

            if (node.ChildCount == 4)
            {
                // Multi-scale single-owner rule: entities wider than the child cell stay at this ancestor.
                if (slot.Chord > node.SplitParam * 0.75f)
                {
                    AttachToNode(cur, slotIdx);
                    return;
                }
                var q = (slot.U >= node.CenterU ? 1 : 0) | (slot.V >= node.CenterV ? 2 : 0);
                cur = node.FirstChild + q;
            }
            else
            {
                // Adaptive vertical binary split
                var child = (float)slot.Entry.Region.CenterHeightKm >= node.SplitParam ? 1 : 0;
                cur = node.FirstChild + child;
            }
        }
    }

    private void SplitLeaf(int nodeIdx)
    {
        var depth = nodes![nodeIdx].Depth;
        var cu = nodes[nodeIdx].CenterU;
        var cv = nodes[nodeIdx].CenterV;
        var half = nodes[nodeIdx].SplitParam;
        var face = nodes[nodeIdx].Face;
        var head = nodes[nodeIdx].HeadEntity;

        var doVertical = depth >= MaxHorizontalDepth;
        if (!doVertical && depth >= 12)
        {
            var b = nodes[nodeIdx].Bounds;
            var hSpread = b.MaxH - b.MinH;
            var xySpreadKm = MathF.Max(MathF.Max(b.MaxX - b.MinX, b.MaxY - b.MinY), b.MaxZ - b.MinZ) * (float)effectiveRadiusKm;
            if (hSpread > xySpreadKm * 0.5f && hSpread > 0.05f)
                doVertical = true;
        }

        if (!doVertical)
        {
            // Verify at least one entity is small enough to descend before allocating child nodes.
            var canDescend = false;
            for (var c = head; c >= 0; c = slots[c].NextInNode)
            {
                if (slots[c].Chord <= half * 0.75f)
                {
                    canDescend = true;
                    break;
                }
            }
            if (!canDescend)
            {
                // All entities in this leaf are huge; try vertical split before marking unsplittable.
                doVertical = true;
            }
        }

        if (!doVertical)
        {
            nodes[nodeIdx].HeadEntity = -1;
            nodes[nodeIdx].EntityCount = 0;

            var firstChild = AllocNodes(4);
            var childHalf = half * 0.5f;
            var childDepth = (byte)(depth + 1);
            if (childDepth > maxDepthObserved)
                maxDepthObserved = childDepth;

            nodes[nodeIdx].FirstChild = firstChild;
            nodes[nodeIdx].ChildCount = 4;

            for (var q = 0; q < 4; q++)
            {
                nodes[firstChild + q] = new Node
                {
                    Parent = nodeIdx,
                    FirstChild = -1,
                    HeadEntity = -1,
                    EntityCount = 0,
                    CenterU = cu + ((q & 1) == 0 ? -childHalf : childHalf),
                    CenterV = cv + ((q & 2) == 0 ? -childHalf : childHalf),
                    SplitParam = childHalf,
                    ChildCount = 0,
                    Face = face,
                    Depth = childDepth,
                    Flags = 0,
                };
            }

            var cur = head;
            while (cur >= 0)
            {
                var next = slots[cur].NextInNode;
                slots[cur].PrevInNode = -1;
                slots[cur].NextInNode = -1;

                if (slots[cur].Chord > half * 0.75f)
                {
                    AttachToNode(nodeIdx, cur);
                }
                else
                {
                    var q = (slots[cur].U >= cu ? 1 : 0) | (slots[cur].V >= cv ? 2 : 0);
                    var ci = firstChild + q;
                    ref var cn = ref nodes[ci];
                    if ((cn.Flags & FlagNonEmpty) == 0)
                    {
                        cn.Bounds = slots[cur].Bounds;
                        cn.Flags |= FlagNonEmpty;
                    }
                    else
                    {
                        cn.Bounds = SpatialBounds4f.Union(in cn.Bounds, in slots[cur].Bounds);
                    }
                    AttachToNode(ci, cur);
                }
                cur = next;
            }
            return;
        }

        // Adaptive vertical split along CenterHeightKm
        double sumH = 0;
        var count = 0;
        var minH = double.PositiveInfinity;
        var maxH = double.NegativeInfinity;
        for (var c = head; c >= 0; c = slots[c].NextInNode)
        {
            var ch = slots[c].Entry.Region.CenterHeightKm;
            sumH += ch;
            count++;
            if (ch < minH) minH = ch;
            if (ch > maxH) maxH = ch;
        }

        if (maxH - minH < 1e-6)
        {
            nodes[nodeIdx].Flags |= FlagUnsplittable;
            return;
        }

        var splitH = (float)(sumH / count);
        var lowCount = 0;
        for (var c = head; c >= 0; c = slots[c].NextInNode)
            if ((float)slots[c].Entry.Region.CenterHeightKm < splitH)
                lowCount++;

        if (lowCount == 0 || lowCount == count)
        {
            nodes[nodeIdx].Flags |= FlagUnsplittable;
            return;
        }

        nodes[nodeIdx].HeadEntity = -1;
        nodes[nodeIdx].EntityCount = 0;

        var vFirstChild = AllocNodes(2);
        var vChildDepth = (byte)(depth + 1);
        if (vChildDepth > maxDepthObserved)
            maxDepthObserved = vChildDepth;

        nodes[nodeIdx].FirstChild = vFirstChild;
        nodes[nodeIdx].ChildCount = 2;
        nodes[nodeIdx].SplitParam = splitH;

        for (var q = 0; q < 2; q++)
        {
            nodes[vFirstChild + q] = new Node
            {
                Parent = nodeIdx,
                FirstChild = -1,
                HeadEntity = -1,
                EntityCount = 0,
                CenterU = cu,
                CenterV = cv,
                SplitParam = half,
                ChildCount = 0,
                Face = face,
                Depth = vChildDepth,
                Flags = 0,
            };
        }

        var vCur = head;
        while (vCur >= 0)
        {
            var next = slots[vCur].NextInNode;
            slots[vCur].PrevInNode = -1;
            slots[vCur].NextInNode = -1;

            var ci = vFirstChild + ((float)slots[vCur].Entry.Region.CenterHeightKm >= splitH ? 1 : 0);
            ref var cn = ref nodes[ci];
            if ((cn.Flags & FlagNonEmpty) == 0)
            {
                cn.Bounds = slots[vCur].Bounds;
                cn.Flags |= FlagNonEmpty;
            }
            else
            {
                cn.Bounds = SpatialBounds4f.Union(in cn.Bounds, in slots[vCur].Bounds);
            }
            AttachToNode(ci, vCur);
            vCur = next;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool CrossedVerticalParentSplit(int leafNodeIdx, float centerHeightKm)
    {
        var parentIdx = nodes![leafNodeIdx].Parent;
        if (parentIdx < 0)
            return false;
        ref readonly var parent = ref nodes[parentIdx];
        if (parent.ChildCount != 2)
            return false;
        var expectedChild = parent.FirstChild + (centerHeightKm >= parent.SplitParam ? 1 : 0);
        return expectedChild != leafNodeIdx;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AttachToNode(int nodeIdx, int slotIdx)
    {
        ref var node = ref nodes![nodeIdx];
        var oldHead = node.HeadEntity;
        slots[slotIdx].NodeIndex = nodeIdx;
        slots[slotIdx].PrevInNode = -1;
        slots[slotIdx].NextInNode = oldHead;
        if (oldHead >= 0)
            slots[oldHead].PrevInNode = slotIdx;
        node.HeadEntity = slotIdx;
        node.EntityCount++;
        // Clear unsplittable marker if new entity introduces vertical separation
        node.Flags = (byte)((node.Flags | FlagNonEmpty) & ~FlagUnsplittable);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void DetachFromNode(int slotIdx)
    {
        ref var slot = ref slots[slotIdx];
        var nodeIdx = slot.NodeIndex;
        if (nodeIdx < 0)
            return;

        ref var node = ref nodes![nodeIdx];
        var prev = slot.PrevInNode;
        var next = slot.NextInNode;
        if (prev >= 0)
            slots[prev].NextInNode = next;
        else
            node.HeadEntity = next;
        if (next >= 0)
            slots[next].PrevInNode = prev;

        node.EntityCount--;
        if (node.EntityCount == 0 && node.ChildCount == 0)
            node.Flags = 0;

        slot.NodeIndex = -1;
        slot.PrevInNode = -1;
        slot.NextInNode = -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ExpandAncestors(int nodeIdx, in SpatialBounds4f bounds)
    {
        var cur = nodeIdx;
        while (cur >= 0)
        {
            ref var n = ref nodes![cur];
            if ((n.Flags & FlagNonEmpty) == 0)
            {
                n.Bounds = bounds;
                n.Flags |= FlagNonEmpty;
            }
            else if (n.Bounds.Contains(in bounds))
            {
                break;
            }
            else
            {
                n.Bounds = SpatialBounds4f.Union(in n.Bounds, in bounds);
            }
            cur = n.Parent;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void TrackStaleBoundUpdate()
    {
        staleBoundUpdates++;
        var threshold = Math.Max(512, activeCount * 2);
        if (staleBoundUpdates >= threshold)
            RefitBounds();
    }

    private bool RefitSubtree(int nodeIdx)
    {
        ref var node = ref nodes![nodeIdx];
        var hasAny = false;
        SpatialBounds4f bounds = default;

        for (var s = node.HeadEntity; s >= 0; s = slots[s].NextInNode)
        {
            bounds = hasAny ? SpatialBounds4f.Union(in bounds, in slots[s].Bounds) : slots[s].Bounds;
            hasAny = true;
        }

        if (node.ChildCount > 0)
        {
            var fc = node.FirstChild;
            for (var c = 0; c < node.ChildCount; c++)
            {
                var ci = fc + c;
                if (RefitSubtree(ci))
                {
                    bounds = hasAny ? SpatialBounds4f.Union(in bounds, in nodes[ci].Bounds) : nodes[ci].Bounds;
                    hasAny = true;
                }
            }
        }

        if (hasAny)
        {
            node.Bounds = bounds;
            node.Flags |= FlagNonEmpty;
        }
        else
        {
            node.Flags &= unchecked((byte)~FlagNonEmpty);
        }

        return hasAny;
    }

    private void RecomputeGlobalExtrema()
    {
        var minH = 0.0;
        var maxC = 0f;
        for (var i = 0; i < slotCount; i++)
        {
            if (slots[i].Active == 0)
                continue;
            if (slots[i].Entry.Region.BottomHeightKm < minH)
                minH = slots[i].Entry.Region.BottomHeightKm;
            if (slots[i].Chord > maxC)
                maxC = slots[i].Chord;
        }
        minRecordedBottomHeightKm = minH;
        maxRecordedChord = maxC;
    }

    // =========================================================================
    // Exact Candidate Verification Helpers
    // =========================================================================

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void VerifyRadiusCandidate(
        in PlanetarySpatialEntry entry,
        double centerLatDeg,
        double centerLonDeg,
        double radiusM,
        double metresPerRad,
        double? minHeightKm,
        double? maxHeightKm,
        List<PlanetarySpatialEntry> results)
    {
        var r = entry.Region;
        if (minHeightKm is { } minH && r.TopHeightKm < minH) return;
        if (maxHeightKm is { } maxH && r.BottomHeightKm > maxH) return;

        var dLatRad = double.DegreesToRadians(r.CenterLatitudeDegrees - centerLatDeg);
        var dLonDeg = r.CenterLongitudeDegrees - centerLonDeg;
        if (dLonDeg > 180.0) dLonDeg -= 360.0;
        if (dLonDeg < -180.0) dLonDeg += 360.0;
        var meanLatRad = double.DegreesToRadians((centerLatDeg + r.CenterLatitudeDegrees) * 0.5);
        var eastM = double.DegreesToRadians(dLonDeg) * Math.Cos(meanLatRad) * metresPerRad;
        var northM = dLatRad * metresPerRad;
        var limit = radiusM + r.FootprintRadiusMetres;
        if (eastM * eastM + northM * northM <= limit * limit + 1e-6)
            results.Add(entry);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void VerifyFootprintCandidate(
        in PlanetarySpatialEntry entry,
        PlanetarySpatialRegion footprint,
        string? excludeEntityId,
        List<PlanetarySpatialEntry> results)
    {
        if (excludeEntityId is not null && string.Equals(entry.EntityId, excludeEntityId, StringComparison.Ordinal))
            return;
        if (PlanetarySpatialIndex.Intersects2d(footprint, entry.Region, bodyRadiusKm))
            results.Add(entry);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void VerifyVolumeCandidate(
        in PlanetarySpatialEntry entry,
        PlanetarySpatialRegion volume,
        string? excludeEntityId,
        List<PlanetarySpatialEntry> results)
    {
        if (excludeEntityId is not null && string.Equals(entry.EntityId, excludeEntityId, StringComparison.Ordinal))
            return;
        if (PlanetarySpatialIndex.Intersects3d(volume, entry.Region, bodyRadiusKm))
            results.Add(entry);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void VerifyOverlapCandidate(
        in PlanetarySpatialEntry item,
        PlanetarySpatialRegion candidate,
        string? excludeEntityId,
        List<string> overlaps2d,
        List<string> overlaps3d)
    {
        if (excludeEntityId is not null && string.Equals(item.EntityId, excludeEntityId, StringComparison.Ordinal))
            return;
        if (!PlanetarySpatialIndex.Intersects2d(candidate, item.Region, bodyRadiusKm))
            return;
        overlaps2d.Add(item.EntityId);
        if (candidate.BottomHeightKm <= item.Region.TopHeightKm + 1e-9
            && item.Region.BottomHeightKm <= candidate.TopHeightKm + 1e-9)
        {
            overlaps3d.Add(item.EntityId);
        }
    }

    private void VerifyBackboneCellCandidate(
        in EntitySlot slot,
        int targetFace,
        double minU,
        double maxU,
        double minV,
        double maxV,
        double? minHeightKm,
        double? maxHeightKm,
        List<PlanetarySpatialEntry> results)
    {
        var r = slot.Entry.Region;
        if (minHeightKm is { } minH && r.TopHeightKm < minH) return;
        if (maxHeightKm is { } maxH && r.BottomHeightKm > maxH) return;

        var (sinLat, cosLat) = Math.SinCos(double.DegreesToRadians(r.CenterLatitudeDegrees));
        var (sinLon, cosLon) = Math.SinCos(double.DegreesToRadians(r.CenterLongitudeDegrees));
        var entityDir = new Vector3d(cosLat * cosLon, cosLat * sinLon, sinLat);
        var (entityFace, entityU, entityV) = PlanetaryBackbone.FaceUvFromDirection(entityDir);

        // Exact check: entity center lies directly inside the cell, or its footprint reaches the closest point on the cell.
        if (entityFace == targetFace && entityU >= minU && entityU <= maxU && entityV >= minV && entityV <= maxV)
        {
            results.Add(slot.Entry);
            return;
        }

        // Project onto the target face if on the same hemisphere; otherwise clamp to nearest face edge.
        var clampedU = entityFace == targetFace ? Math.Clamp(entityU, minU, maxU) : ProjectClampedU(entityDir, targetFace, minU, maxU);
        var clampedV = entityFace == targetFace ? Math.Clamp(entityV, minV, maxV) : ProjectClampedV(entityDir, targetFace, minV, maxV);
        var closestDir = PlanetaryBackbone.DirectionFromFaceUv(targetFace, clampedU, clampedV);

        var dx = entityDir.X - closestDir.X;
        var dy = entityDir.Y - closestDir.Y;
        var dz = entityDir.Z - closestDir.Z;
        var chordSq = dx * dx + dy * dy + dz * dz;
        var limit = (r.FootprintRadiusMetres + 0.01) * invEffectiveRadiusM + 1e-8;
        if (chordSq <= limit * limit)
            results.Add(slot.Entry);
    }

    private static double ProjectClampedU(Vector3d d, int face, double minU, double maxU)
    {
        var (num, den) = face switch
        {
            0 => (d.Y, d.X),
            1 => (-d.Y, -d.X),
            2 => (-d.X, d.Y),
            3 => (d.X, -d.Y),
            4 => (d.X, d.Z),
            _ => (d.X, -d.Z),
        };
        if (den <= 1e-9) return num >= 0 ? maxU : minU;
        return Math.Clamp(num / den, minU, maxU);
    }

    private static double ProjectClampedV(Vector3d d, int face, double minV, double maxV)
    {
        var (num, den) = face switch
        {
            0 => (d.Z, d.X),
            1 => (d.Z, -d.X),
            2 => (d.Z, d.Y),
            3 => (d.Z, -d.Y),
            4 => (d.Y, d.Z),
            _ => (-d.Y, -d.Z),
        };
        if (den <= 1e-9) return num >= 0 ? maxV : minV;
        return Math.Clamp(num / den, minV, maxV);
    }

    private static BodyReferenceShape RequireShape(BodyReferenceShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        shape.Validate();
        return shape;
    }
}
