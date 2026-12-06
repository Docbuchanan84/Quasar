# Seeded Galaxy Lab workspace (Phase J2)

**Historical compatibility workspace:** Phase J2 predates the unified game shell. For current gameplay, enter Main Menu (`/`), select a seeded campaign and use Campaign Map, Details, Engineering, Events or Developer Tools. The current shared 2D/3D map supports galaxy/system transitions, compact navigator, planetary inspections and seeded spacecraft operations with a host-owned clock. The original `/galaxy-lab/` route remains compatible; the controls below describe that earlier workspace, not the unified interface. See [README](../README.md) and PRs #110–#116. Physical device acceptance remains open.

Issue [#84](https://github.com/Docbuchanan84/Quasar/issues/84) adds the
`/galaxy-lab/` browser entry (`src/Quasar.Client/galaxy-lab/index.html` and
`src/Quasar.Client/src/galaxy-lab/`) alongside the then-current System Lab and Torch Designer (`/torch-designer/`).

## Capabilities

- **Seeded campaign entry and persistence:** Create seeded campaigns from
  configured presets (`Dev Small`, `Dev Medium`, `Local 100 Light-Years`) with
  custom or generated 32-hex seeds, save named checkpoints, and load stored
  seeded campaigns via `/api/universe/campaigns/*`.
- **Shared clock and active-context telemetry:** Advance the shared
  `MultiSystemCampaign` clock (`+1h`, `+1d`, `+7d`), inspect active context
  and materialized catalogue counts, and explicitly activate dormant systems
  onto the shared clock.
- **Observer visibility toggle:** Switch live between **Minimal Civilization
  (`civ-sol`)** and **Developer Omniscient** (attaching
  `X-Quasar-Developer-View: 1` only when omniscient and enabled by host
  policy), plus record system surveys to observe civilization visibility expand
  without cache leakage.
- **Reuse of existing 2D and 3D workspaces:**
  - **Galaxy view:** Interactive 3D-projected (`X–Y` top / `X–Z` edge) star
    region canvas and bounded paginated system list with stale-request
    cancellation (`AbortController` + request sequence tokens).
  - **System view:** Renders generated star systems and active spacecraft in
    the existing **`SystemMap` (PixiJS 2D)** and **`SpaceMap` (Babylon.js 3D)**
    components.
  - **Planet view:** Renders generated wet, frozen, dry, airless, and
    pressure-level worlds in the existing **`PlanetMap2d` (PixiJS 2D)** and
    **`PlanetMap3d` (Babylon.js 3D)** components with `GeographyControls` and
    `GeographyPointDetails`, wired to `/api/universe/system/geography` with
    authority-aware client cache keys.

## Device validation note

Automated verification covers unit tests, TypeScript/Vite bundling, renderer
package loading, and headless API/HTML checks. Physical iPhone 17 Pro Safari
validation on live portrait/landscape touch interaction remains an explicit
owner device check and is not claimed from desktop checks alone.
