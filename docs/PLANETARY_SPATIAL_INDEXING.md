# Hierarchical Planetary Spatial Indexing

This document records the architecture investigation, benchmark evidence,
selected design, rejected alternatives, and future recommendations for
planetary spatial indexing in `Quasar.Simulation`.

## 1. Problem & Strategic Objective

Quasar's initial planetary spatial seam (`PlanetarySpatialIndex` in
`PlanetarySurfacePlacement.cs`) performed linear $O(N)$ scans over
`IEnumerable<PlanetarySpatialEntry>` for point, radius, and overlap queries,
and $O(N^2)$ pairwise overlap checks when building workspace snapshots
(`UniverseSession.Planetary.cs` and `LabSession.Planetary.cs`). In addition,
`SeededCampaign` rebuilt all `PlanetarySpatialRegion` records on every
validation call and linearly filtered a galaxy-wide dictionary of entities,
while `PlanetaryBackbone` allocated private per-planet neighbor arrays (`96 KiB`
at resolution 32; `384 KiB` at resolution 64) for identical cubed-sphere grid
topologies.

As Quasar scales toward thousands of simulated planets and up to millions of
geographically distributed entities—plus future mines, excavations, tunnels,
infrastructure networks, resource depletion zones, weather fronts, and biome
modifications—exhaustive linear scanning becomes prohibitive (13–16 ms per
single query at 1,000,000 entities).

## 2. Selected Architecture

### 2.1 Hybrid Sparse Cubed-Sphere Quadtree + Adaptive Vertical 3D Split (`PlanetarySpatialTree`)

Implemented in `src/Quasar.Simulation/PlanetarySpatialHierarchy.cs`:

1. **Small-N Hybrid Fast Path (`DefaultLinearThreshold = 48`):**
   - Planets with `Count <= 48` entities allocate **zero tree nodes** (`NodeCount == 0`).
   - Entities live in a compact flat slot array with precomputed 32-byte
     conservative 4D bounds (`SpatialBounds4f`), running 7×–13× faster than the
     unindexed linear scan while using zero tree memory for lightly populated
     outposts across thousands of worlds.
   - Crossing `LinearThreshold` lazily materializes the hierarchical tree only
     for occupied cube faces and cells. `Rebuild()` demotes back to the flat
     path if entity counts drop back below threshold.

2. **Sparse 6-Face Cubed-Sphere Quadtree (Aligned with `PlanetaryBackbone`):**
   - Uses Quasar's exact canonical cubed-sphere projection
     (`PlanetaryBackbone.FaceUvFromDirection` / `DirectionFromFaceUv`), so empty
     cube faces and empty quadrants are never allocated.
   - Subdivides horizontally up to `MaxHorizontalDepth = 18` (~30 m cell width
     on an Earth-sized world) inside a flat pooled array of exact **64-byte
     single-cache-line `Node` structs** (zero per-node GC heap allocations).

3. **Multi-Scale Single-Owner Placement:**
   - An entity whose angular chord radius exceeds `0.75 × childHalfSpan` stays
     at its scale-appropriate ancestor node rather than being duplicated into
     hundreds of leaf cells.
   - Every entity belongs to **exactly one node**, eliminating duplicate query
     hits and `HashSet` deduplication allocations—critical when 200 m tactical
     units coexist with 800 km weather systems or regional biome/excavation
     modifications.

4. **Adaptive Vertical Binary Splitting (Local 3D):**
   - When dense leaves reach `MaxHorizontalDepth` or exhibit strong vertical
     spread relative to horizontal extent (e.g., mines, tunnels, subterranean
     bunkers, submarines, surface complexes, and aircraft stacked over the same
     city), the leaf splits along `CenterHeightKm` (up to `MaxTotalDepth = 24`),
     isolating subterranean, aquatic, surface, and atmospheric layers.

5. **Conservative 32-Byte 4D Bounds (`SpatialBounds4f`) & Zero-False-Negative Guarantee:**
   - Every node and entity slot caches an outward-rounded (`MathF.BitDecrement` /
     `MathF.BitIncrement`) 32-byte `SpatialBounds4f`: unit-sphere direction AABB
     `(MinX..MaxX, MinY..MaxY, MinZ..MaxZ)` plus normal height band
     `[MinH, MaxH]` in km.
   - **Mathematical proof against `PlanetarySpatialIndex.LocalOffsetMetres`:**
     For any two geodetic points $(\phi_1, \lambda_1)$ and $(\phi_2, \lambda_2)$
     with $|\Delta\lambda| \le \pi$:
     $$\|\mathbf{u}_1 - \mathbf{u}_2\|_2^2 = 4\sin^2\!\left(\frac{\Delta\phi}{2}\right) + 4\cos\phi_1\cos\phi_2\sin^2\!\left(\frac{\Delta\lambda}{2}\right) \le (\Delta\phi)^2 + \cos^2\!\left(\frac{\phi_1+\phi_2}{2}\right)(\Delta\lambda)^2 = \left(\frac{d_{\text{local}}}{R}\right)^2$$
     because $4\sin^2(x/2) \le x^2$ and
     $\cos^2((\phi_1+\phi_2)/2) - \cos\phi_1\cos\phi_2 = \sin^2((\phi_1-\phi_2)/2) \ge 0$.
   - Therefore, pruning in 3D unit-sphere space is unconditionally conservative
     (**zero false negatives**) across North/South poles, the $\pm 180^\circ$
     antimeridian, cube-face seams, and oblate ellipsoids.
   - Final candidate verification always delegates to Quasar's exact
     double-precision geometric checks (`Intersects2d` OBB SAT, `Intersects3d`,
     `ContainsPoint`, `IntersectsSphericalVolumeKm`, and `LocalOffsetMetres`).

6. **Dynamic Updates, Zero-Allocation Reads & Lock-Free Concurrent Readers:**
   - `Upsert` handles insert, relocation, and resizing. In-cell movement updates
     in $O(1)$ without restructuring; cross-cell or scale-tier changes perform
     $O(1)$ doubly-linked detach + $O(\text{depth})$ reinsert. Stale bounds
     automatically refit bottom-up after heavy mutation turnover (and can be
     explicitly refit/rebuilt via `RefitBounds()` / `Rebuild()`).
   - `Remove` executes in $O(1)$ with free-slot reuse.
   - All query methods (`QueryPoint`, `QueryRadiusKm`, `QueryFootprint`,
     `QueryVolume`, `QuerySphericalVolumeKm`, `FindOverlaps`,
     `QueryBackboneCell`) are strictly read-only and traverse using `stackalloc`
     stacks:
     - Buffer-filling overloads (`List<T>`) incur **0 bytes/query** allocation.
     - `ImmutableArray<T>` overloads return deterministically sorted results
       (`StringComparer.Ordinal` by `EntityId`).
     - Unlimited concurrent reader threads can query a quiescent
       `PlanetarySpatialTree` simultaneously with zero locks. At the shared
       campaign boundary (`SeededCampaign`), per-body `ReaderWriterLockSlim`
       allows concurrent read/validation requests while safely serializing writes.

### 2.2 Shared Immutable Grid Topology (`PlanetaryGridTopology`)

Implemented in `src/Quasar.Simulation/PlanetaryBackbone.cs`:

- `PlanetaryGridTopology` caches immutable unit-sphere cell directions and
  4-neighbor adjacency arrays keyed by `(BackboneTopologyKind, int Resolution)`
  and shares one singleton instance across all planets in the galaxy.
- Reduces per-planet retained `PlanetaryBackbone` memory by **40.0%**:
  - `CubedSphere res=32`: `240.2 KiB -> 144.2 KiB` (`96 KiB` saved per planet,
    or `96 MiB` per 1,000 cached worlds).
  - `CubedSphere res=64`: `960.2 KiB -> 576.2 KiB` (`384 KiB` saved per planet,
    or `384 MiB` per 1,000 cached worlds).
- Eliminates recomputing cubed-sphere/lat-lon direction and neighbor geometry on
  every backbone build, and provides canonical `CubedSphereCellUvBounds` /
  `CubedSphereCellIndex` shared directly with `PlanetarySpatialTree.QueryBackboneCell`.

## 3. Rejected Alternatives

| Candidate | Why Rejected |
| --- | --- |
| **Pure Linear Scan (baseline)** | $O(N)$ queries and $O(N^2)$ workspace overlap computation reach 13–16 ms/query at 1M entities (~23,000× slower than `PlanetarySpatialTree`). Retained only via the `Bounds4f`-filtered fast path for `Count <= 48`. |
| **Global 3D Octree (ECEF)** | Planetary entities occupy a thin spherical shell (<5% of radius), leaving most octants empty and slicing the curved surface at oblique angles without aligning to `PlanetaryBackbone` cells. |
| **Cubed-Sphere Morton LBVH / Dynamic BVH** | Benchmarked head-to-head against `CSQuad`: fast on bulk builds, but **1.3×–1.9× slower** than `CSQuad` on 100k–1M uniform and multi-scale queries (`2.37 µs` vs `1.48 µs` point @ 1M; `2.61 µs` vs `1.40 µs` on multi-scale 100k) because large 800 km regions placed next to small units by center Morton code inflate leaf and ancestor bounds. |
| **R-tree / R*-tree** | Higher dynamic update/reinsertion complexity for moving entities and degraded pruning under heavily overlapping regions without beating cubed-sphere multi-scale partitioning. |
| **Cubed-Sphere Spatial Hash** | Benchmarked head-to-head: degrades sharply on large search radii (`4.5–54 µs` on 500 km queries), collapses on clustered/overlapping worlds (`313–560 µs` point queries @ 100k vs `1.5–2.6 µs` for `PlanetarySpatialTree`), and degrades globally when a single large weather system expands the query cell neighborhood. |
| **GPU Compute Acceleration (RTX 3060)** | Dispatching single or small-batch spatial queries over PCIe incurs ~50–200 µs round-trip latency versus `0.2–6 µs` on CPU (25×–1000× faster on CPU). For large batches, transferring tens of megabytes competes with Babylon.js/PixiJS rendering, adds non-portable GPU dependencies to headless `Quasar.Simulation`, and risks cross-vendor floating-point nondeterminism. Lock-free multi-threaded CPU queries already achieve **2.5–35M queries/sec** on the reference 6C/12T CPU. |

## 4. Benchmark Evidence

Measured on the reference Windows workstation (`Intel Core i5-11600KF`, 6 cores /
12 logical processors, ~12 GB RAM, `.NET 10.0.14 X64`, Release build) using:

```powershell
. .\scripts\Use-DevEnvironment.ps1
dotnet run -c Release --file scripts/Benchmark-PlanetarySpatialIndex.cs
```

Every configuration verified **0 accuracy mismatches** against brute-force
`PlanetarySpatialIndex` reference queries (including poles and the antimeridian).

### 4.1 Small-N Crossover (Uniform, Bounds4f-Linear vs Tree)

- `N <= 24`: Flat `Bounds4f`-filtered linear scan (`0.104–0.132 µs`) beats tree
  traversal (`0.116–0.142 µs`) while allocating **0 tree nodes** and beating the
  unindexed linear scan by 3×–5×.
- `N = 32..48`: Crossover point (`0.138–0.185 µs` tree vs `0.146–0.281 µs`
  `Bounds4f`-linear vs `0.879–2.438 µs` unindexed linear).
- Chosen default threshold: `PlanetarySpatialTree.DefaultLinearThreshold = 48`.

### 4.2 Full Scalability Matrix (100 to 1,000,000 Entities)

| Distribution | N | Build (ms) | Mem (MB) | Linear Pt (µs) | Tree Pt (µs) | Linear R50 (µs) | Tree R50 (µs) | Linear Ovlp (µs) | Tree Ovlp (µs) | Move (µs) | Ins+Rem (µs) | Alloc/Q (B) | Parallel 50 km (q/s) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **Uniform** | 100 | 0.04 | 0.01 | 4.47 | **0.16** | 4.28 | **0.19** | 5.57 | **0.20** | 0.16–5.30 | 0.75 | 0 | 1,472,797 |
| **Uniform** | 1,000 | 0.30 | 0.13 | 41.53 | **0.26** | 39.86 | **0.25** | 49.31 | **0.26** | 0.320 | 0.746 | 0 | 7,311,010 |
| **Uniform** | 10,000 | 5.86 | 1.26 | 256.40 | **0.45** | 92.52 | **0.49** | 119.02 | **0.46** | 0.485 | 0.577 | 0 | 2,074,215 |
| **Uniform** | 100,000 | 57.00 | 12.82 | 1,249.13 | **0.79** | 1,345.45 | **1.14** | 1,592.12 | **0.40** | 0.321 | 0.244 | 0 | 5,788,712 |
| **Uniform** | 1,000,000 | 344.33 | 130.23 | 13,277.62 | **1.24** | 13,781.89 | **5.92** | 16,381.25 | **0.69** | 4.922 | 0.560 | 0 | 2,527,806 |
| **Clustered** | 100 | 0.05 | 0.01 | 0.90 | **0.11** | 0.87 | **0.17** | 1.05 | **0.17** | 0.159 | 0.214 | 0 | 21,358,394 |
| **Clustered** | 1,000 | 0.19 | 0.15 | 6.56 | **0.20** | 11.50 | **0.94** | 10.05 | **0.58** | 0.179 | 0.214 | 0 | 5,682,464 |
| **Clustered** | 10,000 | 2.28 | 1.42 | 70.13 | **0.40** | 86.57 | **11.35** | 99.72 | **4.01** | 0.199 | 0.224 | 0 | 700,899 |
| **Clustered** | 100,000 | 28.79 | 12.82 | 1,212.32 | **1.49** | 1,251.31 | **294.21** | 1,366.09 | **86.15** | 0.378 | 0.363 | 0 | 24,374 |
| **Overlapping** | 100 | 0.05 | 0.02 | 0.78 | **0.22** | 0.86 | **0.57** | 1.30 | **0.44** | 0.213 | 0.199 | 0 | 13,867,702 |
| **Overlapping** | 1,000 | 0.23 | 0.15 | 7.09 | **0.26** | 9.41 | **3.68** | 10.20 | **2.53** | 0.169 | 0.264 | 0 | 1,508,318 |
| **Overlapping** | 10,000 | 3.36 | 1.26 | 65.99 | **0.55** | 87.28 | **49.20** | 88.82 | **24.54** | 0.228 | 0.244 | 0 | 150,155 |
| **Overlapping** | 100,000 | 33.08 | 12.82 | 1,471.86 | **2.62** | 1,444.08 | 1,681.43* | 1,424.38 | **555.62** | 0.447 | 0.446 | 0 | 3,547 |
| **MultiScale** | 100 | 0.03 | 0.01 | 0.80 | **0.15** | 0.80 | **0.13** | 1.01 | **0.15** | 0.168 | 0.163 | 0 | 35,637,919 |
| **MultiScale** | 1,000 | 0.14 | 0.13 | 7.66 | **0.20** | 9.31 | **0.21** | 11.48 | **0.21** | 0.142 | 0.166 | 0 | 27,085,590 |
| **MultiScale** | 10,000 | 1.43 | 1.26 | 74.21 | **0.44** | 92.34 | **0.40** | 114.09 | **0.33** | 0.151 | 0.156 | 0 | 14,334,862 |
| **MultiScale** | 100,000 | 17.43 | 12.82 | 1,303.11 | **1.24** | 1,317.92 | **1.52** | 1,541.42 | **0.78** | 0.310 | 0.240 | 0 | 5,480,954 |

\* In `Overlapping` at `N = 100,000`, 50,000 entities are packed inside a 3 km
patch, so a 50 km radius query legitimately matches and returns 50,000 entities
($O(K)$ output dominance).

## 5. Memory Tradeoffs & Remaining Limitations

- **Memory footprint:** ~134–137 bytes per indexed entity (including
  `Dictionary<string, int>`, `EntitySlot[]`, and sparse `Node[]`), totaling
  `12.82 MB` at 100,000 entities and `130.23 MB` at 1,000,000 entities (~1% of
  12 GB RAM). Empty planets consume 0 bytes.
- **Intrusive linked-list locality on huge output sets:** When a single query
  matches tens of thousands of entities (like `Overlapping 100k Rad50`), chasing
  `NextInNode` indices across a 12+ MB slot array is slightly slower than linear
  array scanning. This only matters when $K \approx N/2$ (a query returning half
  the planet); for selective queries ($K \ll N$), the tree is 500×–23,000×
  faster.
- **Fragmentation under extreme churn:** `Remove` frees slots into a free-list
  stack and `RefitBounds()` tightens node bounds automatically, but permanently
  abandoned empty internal nodes are reclaimed only on `Rebuild()` or `Clear()`.
- **Continuous moving-entity queries:** `SystemLab` synchronizes only moving
  fixtures on tick advance (`GetPlanetarySpatialIndex(bodyId, atTicks)`), keeping
  stationary entities untouched. A future continuous swept-volume or
  time-interval broad phase will be needed if high-speed planetary projectiles
  or interceptors require sub-tick collision detection.

## 6. Recommendations for Future Planetary Simulation Systems

1. **Geographically Bounded Terrain & Environmental Modifications:** Store
   excavations, open-pit mines, underground tunnel segments, resource depletion
   envelopes, biome restoration zones, and active weather fronts in dedicated
   per-layer `PlanetarySpatialTree` instances (or typed spatial registries
   backed by `PlanetarySpatialTree`) so terrain/biome sampling only evaluates
   modifications intersecting the queried point or `PlanetaryBackbone` cell
   (`QueryBackboneCell`).
2. **Separate Static vs High-Frequency Dynamic Trees (When Needed):** When a
   planet hosts hundreds of thousands of static structures alongside thousands
   of rapidly moving vehicles/aircraft, splitting static and dynamic layers into
   two `PlanetarySpatialTree` instances lets static trees remain compact and
   lock-free while dynamic trees refit/rebuild cheaply every simulation tick.
3. **Zero-Allocation Hot Simulation Loops:** Future sensor sweeps, artillery /
   orbital bombardment, logistics catchment, and hazard propagation systems
   should use the `List<T>` buffer-reusing overloads (`QueryRadiusKm`,
   `QuerySphericalVolumeKm`, `QueryVolume`, `FindOverlaps`) with thread-local
   scratch buffers under `Parallel.For` to sustain multi-million-QPS throughput
   with zero GC pauses.
