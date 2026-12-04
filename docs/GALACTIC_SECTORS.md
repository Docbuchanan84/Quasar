# Galactic 3D sectors and system summaries (Phase F1)

Issue [#76](https://github.com/Docbuchanan84/Quasar/issues/76) introduces lazy,
deterministic 3D sector generation and bounded spatial queries over Phase B's
`UniverseManifest` (`stage: galactic-sectors`, version 1).

## Presets vs exact-count benchmark fixtures

Defined in `src/Quasar.Simulation/GalacticSectors.cs`:

- **Playable preset (`UniversePresets.Local100LightYears`):** Sol-centered
  100 light-year (~30.66 pc) sphere, `0.04` single main-sequence systems per
  cubic parsec (~4,800 expected systems), `10` light-year (~3.07 pc) cubic
  sectors.
- **Development presets (`DevSmall` 20 ly, `DevMedium` 40 ly):** compact
  Sol-centered volumes for fast local runs and tests.
- **Exact-count fixture (`GalacticExactCountFixture.Create`):** intentionally
  separate from the playable density preset; deterministically produces exact
  `10`, `100`, `1,000`, or `10,000` unique system anchors for controlled scale
  benchmarks.

## Spatial conventions and determinism

- **Half-open 3D lattice:** `SectorOf(Position3)` uses floor division across
  positive and negative coordinates so `[x·W, (x+1)·W)` partitions all of 3D
  Galactic XYZ without gaps or overlap.
- **Physical space vs generation extent:** `GalacticPosition` and `SectorOf`
  accept arbitrary 3D coordinates outside the 100-light-year generation sphere;
  out-of-region sectors return empty with zero wasted scans.
- **Legacy Sol reservation:** `AuthoredSol` (`authored/sol`) is pinned at
  `(0, 0, 0)` pc in sector `(0, 0, 0)`. Procedural candidates inside the
  `1.0 pc` (`SolExclusionRadiusParsecs`) exclusion radius are rejected after
  stable slot assignment so Sol's immediate neighborhood stays clean without a
  global neighbor pass.
- **Bounded lazy cache & queries:** `GalacticSectorRegistry` caches up to
  `maxCachedSectors` (default 512) sectors via LRU eviction; eviction never
  alters system IDs or positions. `FindInBounds`, `FindInSphere`, and
  `FindNearest` clamp scans to intersected lattice cells, filter exact
  geometry, sort by `SystemId.Value` (or distance + `SystemId.Value`), and
  enforce explicit `limit` and `maxSectors` caps.

## Benchmark

```powershell
. .\scripts\Use-DevEnvironment.ps1
dotnet run -c Release --file scripts/Benchmark-GalacticSectors.cs
```
