# Scoped universe API and visibility-aware geography (Phase J1)

Issue [#83](https://github.com/Docbuchanan84/Quasar/issues/83) exposes scoped
HTTP endpoints under `/api/universe` (`src/Quasar.Server/UniverseSession.cs`
and `src/Quasar.Server/UniverseEndpoints.cs`) while leaving legacy `/api/lab`
and `/api/campaigns` routes completely intact.

## Contracts

- **Read scope vs. physical activation:**
  - `GET /api/universe/galaxy`, `GET /api/universe/system/definition?systemId=...`,
    `GET /api/universe/system/snapshot?systemId=...`, and
    `GET /api/universe/system/geography[/point|/tiles/{l}/{x}/{y}]?systemId=...&bodyId=...`
    are strictly read-only. Passing canonical `systemId` (which contains a
    namespace slash, e.g. `authored/sol` or `generated/<hash>`) in query
    parameters avoids proxy path-encoding ambiguity. Inspecting dormant
    generated systems and terrain uses bounded LRU caches and **never**
    activates a simulation context or alters the campaign clock.
- **Observer visibility projection and privileged authorization:**
  - `mode=civilization` (default) projects knowledge **before serialization**:
    - Unknown systems are omitted from galaxy queries and return `404 Not Found`
      on direct definition, snapshot, or geography reads (no existence oracle
      or cursor leak).
    - `detected` systems expose only the primary star; planets and belts are
      redacted and surface geography returns `404`.
    - `visited` systems expose orbits/bulk physicals while surface geography
      requires `surveyed` system or per-body survey status.
  - `mode=omniscient` requires both host policy
    `Quasar:Universe:AllowDeveloperOmniscient=true` and explicit request header
    `X-Quasar-Developer-View: 1` (otherwise `403 Forbidden`).
  - Tile caching passes an authority-aware `scopeKey`
    (`omniscient|{instanceId}` vs `civ:{observerId}:{level}|{instanceId}`) into
    `PlanetaryLocalGeographyService` so cached omniscient tiles never leak into
    restricted observers.
- **Bounded responses & command guards:**
  - Galaxy queries enforce `limit ∈ [1, 200]` and `radiusParsecs ∈ (0, 250]`.
  - All `POST /api/universe/*` commands enforce same-origin JSON headers,
    `instanceId` + `revision` optimistic concurrency (`409 Conflict` on stale
    state), and system/body scope validation (`400 Bad Request` on cross-scope
    body IDs or route/payload mismatches).
