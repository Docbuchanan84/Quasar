# Canonical local geography and bounded view tiles (Phase H2)

Issue [#81](https://github.com/Docbuchanan84/Quasar/issues/81) moves canonical
local geography point sampling and bounded view-tile generation into the
headless simulation assembly (`src/Quasar.Simulation/PlanetaryLocalGeography.cs`)
and routes `Quasar.Server`'s planetary geography endpoints through the same
service.

## Architecture

- **`PlanetaryLocalGeographyService`:**
  - Evaluates canonical point queries (`QueryPoint` / `QueryPointAsync`) and
    bounded display tiles (`SampleTile` / `GetTileAsync`) directly from the
    same `PlanetaryGeography.PlanetaryWorld` (authored Sol/surveyed worlds and
    generated Phase H1 backbones alike).
  - Enforces an explicit byte-budgeted LRU tile cache (`MaxTileCacheBytes`,
    default 16 MiB), bounded worker concurrency (`MaxConcurrentWorkers`,
    default 4), and bounded admission queueing (`MaxQueuedRequests`, default
    24), returning `PlanetaryLocalGeographyBusyException` (HTTP 429) on
    overload instead of unbounded queuing.
  - Coalesces concurrent identical tile misses (`inFlight` single-flight
    deduplication) so concurrent requests for the same key publish at most one
    tile build, and supports optional `scopeKey` partitioning to prepare
    authority/observer-aware cache keys for Phase J1.
- **Provenance and cross-LOD consistency:**
  - `CanonicalPointGeography` and `CanonicalGeographyTile` both carry
    `WorldVersion`, `Source`, and `VerticalDatum` (plus `TileSpacingKm` on
    tiles and `EffectiveResolutionKm`/`VerticalUncertaintyMetres` on points).
  - `CanonicalGeographyTile.PointAtVertex` defines one shared geodetic vertex
    mapping across headless simulation queries, `Quasar.Server` tile endpoints,
    and both 2D (`PlanetMap2d`) and 3D (`PlanetMap3d`) client renderers.
  - Across display levels (`0..MaxTileLevel`), request order, LRU cache
    eviction, and fresh cache/backbone reload, canonical hydrology, geology,
    and resource classifications remain invariant and elevation stays within
    the documented fine-detail representation envelope (`≤ 0.15 km`, exact
    `0.1 m` rounding at tile spacing).
