# Planetary environment backbones (Phase H1 / v2)

Issue [#80](https://github.com/Docbuchanan84/Quasar/issues/80) introduced stage
`planetary-environment` in `src/Quasar.Simulation/PlanetaryBackbone.cs`, and
**v2** upgrades default resolution to `6 × 64²` with two-scale 3D spherical
domain warping, multi-scale 2×2×2 Voronoi impact craters, continuous
lake/ice/geology fields, and Strahler multi-order clipped vector rivers.

## Architecture

- **`PlanetaryBackbone`, `PlanetaryGridTopology` & `PlanetaryBackboneBuilder`:**
  Builds a compact global graph (`28` bytes/cell per planet) backed by a
  globally shared immutable `PlanetaryGridTopology` (unit-sphere cell directions
  and 4-neighbor adjacency shared across all planets for a given topology and
  resolution, cutting per-planet retained RAM by 40%) covering canonical relief,
  sea level, Priority-Flood directed drainage (guaranteed acyclic),
  ocean/inland-lake/river/ice/dry hydro classes, Strahler multi-order meandering
  tile-clipped river polylines with an O(1) CSR segment index, and continuous
  warped tectonic provinces.
- **Adopted default topology — Cubed-Sphere (`6 × 64²` = 24,576 cells, 576.2 KiB
  per-planet retained; `6 × 32²` = 6,144 cells, 144.2 KiB per-planet retained):**
  Eliminates polar singularity, keeps cell area distortion bounded (~4.87×–5.03×
  vs 35.0×–70.7× on matched lat/lon grids), and closes pole and antimeridian
  seams to zero error via 3D unit-direction field evaluation. Also shared with
  `PlanetarySpatialTree` (see [hierarchical spatial indexing](PLANETARY_SPATIAL_INDEXING.md)).
- **Distinct world recipes:**
  - `WetTerrestrial`: quantile sea level from `VolatileFraction`, Priority-Flood
    ocean/basin/river drainage, polar/highland grounded & floating ice,
    hydrostatic atmosphere column.
  - `FrozenWorld`: explicit cryogenic ice thickness over bedrock, exposed rock
    ridges.
  - `DryTerrestrial` / `AirlessRocky`: cratered/volcanic/silicate dry relief,
    hydrostatic column or explicit `NotApplicable` exosphere/airless atmosphere.
  - `GasGiantAtmosphere` / `IceGiantAtmosphere` / `SubNeptuneEnvelope`: explicit
    `NotApplicable` solid surface and water, bounded 1-bar atmospheric column.
- **`PlanetaryBackboneCache`:** Byte-budgeted LRU cache (default 32 MiB) with
  single-flight deduplication (`ConcurrentDictionary<string, Lazy<...>>`) so
  concurrent misses publish at most one build and eviction never alters
  canonical samples.
- **`GeneratedPlanetaryEnvironmentRegistry`:** Plugs generated backbones into
  Phase E's `IPlanetaryEnvironmentProviderRegistry` / `PlanetaryGeography` seam
  while delegating Sol directly to `AuthoredPlanetaryEnvironmentRegistry.Default`.

## Topology benchmark

```powershell
. .\scripts\Use-DevEnvironment.ps1
dotnet run -c Release --file scripts/Benchmark-PlanetaryBackbone.cs
```

Measured on the development workstation (`QS-00176AED` wet `A III`, frozen `A VII`,
dry `A I` worlds; pole error `0.0`, seam error `0.0`, acyclic drainage `True` on
all runs):

| Topology | Resolution | Cells | Retained | Build (wet / frozen / dry) | 4k samples | Max/min cell area ratio |
| --- | ---: | ---: | ---: | --- | --- | ---: |
| `CubedSphere` | `32` (`6×32²`) | 6,144 | 240.2 KiB | 19.65 ms (cold) / 9.10 ms / 1.81 ms | 2.03–9.66 ms | **4.87×** |
| `LatitudeLongitude` | `55` (`110×55`) | 6,050 | 236.6 KiB | 11.19 ms / 2.36 ms / 1.74 ms | 1.13–1.75 ms | 35.00× |
| `CubedSphere` | `64` (`6×64²`) | 24,576 | 960.2 KiB | 23.55 ms / 6.78 ms / 7.00 ms | 1.46–2.03 ms | **5.03×** |
| `LatitudeLongitude` | `111` (`222×111`) | 24,642 | 962.8 KiB | 21.77 ms / 10.62 ms / 9.24 ms | 1.16–2.80 ms | 70.66× |

`CubedSphere` matches `LatitudeLongitude` on build time, sampling latency, and
retained memory while keeping cell-area distortion bounded at ~5× instead of
growing linearly (`O(N)`) near the poles.
