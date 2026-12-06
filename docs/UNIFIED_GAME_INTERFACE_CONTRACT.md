# Unified Game Interface 0.1 — A3 Joint Design & Implementation Contract

**Status:** Historical A3 contract — approved and implemented (PRs #109–#110); owner device/UX acceptance pending for [Issue #105](https://github.com/Docbuchanan84/Quasar/issues/105).  
**Date:** 5 December 2026  
**Baseline:** `origin/main` (`2eee7eb`, PR #104).  
**Inputs reconciled:**
- **A1 (Shell, routing, selection & campaign audit):** [PR #106](https://github.com/Docbuchanan84/Quasar/pull/106) (`docs/UNIFIED_GAME_INTERFACE_A1.md`, CI `verify` passing).
- **A2 (Multiscale map architecture & precision proof):** [PR #107](https://github.com/Docbuchanan84/Quasar/pull/107) (`docs/MULTISCALE_MAP_FEASIBILITY.md`, `src/Quasar.Client/src/map-multiscale/`, `test-multiscale-map.mjs`, CI `verify` passing).

> **Historical scope & approval guard:** This contract consolidates A1 and A2 into one reviewable specification before Wave 2 implementation begins. Nothing here silently approves new 4X gameplay mechanics, seeded flight orders, new save formats, or live deployment. Merging Wave 1 (`#106`, `#107`, and this A3 contract) requires owner approval of the explicit decisions in Section 10.

> **Current-state note (5 December):** PR #112 subsequently implements seeded spacecraft orders and host-owned clock modes; PRs #113–#116 add navigator, terrain, campaign and planetary rendering refinements. This contract preserves the pre-implementation decisions and is not the latest operating guide. See [project plan](PROJECT_PLAN.md) and [development log](DEVLOG.md). Live deployment remains separately verified.

---

## 1. Application Shell & Route Hierarchy

Consolidate the four separate lab surfaces (`/`, `/?body=`, `/galaxy-lab/`, `/torch-designer/`) into one map-first application without exposing internal lab or renderer names ("System Lab", "Galaxy Lab", "2D PixiJS", "3D Babylon") in player-facing chrome.

| Route | Purpose | Behavior & Compatibility |
| --- | --- | --- |
| `/` | **Main Menu** (or legacy query redirect) | Offers **Continue**, **New Campaign**, **Load Campaign**, **Settings**, **Developer Tools**, **Credits**. If `/?select=<id>` or `/?body=<id>` is present, preserves legacy deep-link compatibility by routing directly into the attached legacy campaign map or planetary workspace (including `/?body=planet-geography-test`). |
| `/campaign/map?family=&campaign=` | **Active Campaign — Map** | Persistent campaign header (name, location/scale, authoritative clock, Play/Stop, notices, Campaign Menu) + primary navigation (**Map**, **Engineering**, **Event History**). Optional selection query parameters enter a validated selection. Panning/selecting on the map stays within the map history entry (no browser history spam). |
| `/campaign/details?family=&campaign=&kind=&system=&object=` | **Contextual Object Workspace** | Opened from the selected-object inspector (**Open Details**), not top-level nav. Supports **Star System**, **Celestial Body** (retaining 2D/3D surface maps, geography layers, point inspection, and supported fixtures/vehicles), **Spacecraft**, and **Installation** (minimal meaningful detail where data exists). Includes optional `body=` when installation scope requires it. Can open in an independent desktop tab/window sharing the same live host campaign & clock. |
| `/campaign/engineering` | **Engineering** | Organizes **Ship Designer** and **Component Designer** (housing the existing Fusion Torch Designer with stock/draft comparison, test burns, and compatible Pathfinder refit). Keeps design editing strictly separate from live ship operations. Unsupported persistence/assembly/thermal/reactor features are disclosed truthfully rather than mocked. |
| `/campaign/events` | **Event History** | Persistent campaign timeline/interrupt history for supported campaign families (explicitly disclosing current read scope in seeded campaigns until a player-safe event endpoint is added). |
| `/tools` | **Developer Tools** | Explicit developer surface for generation diagnostics, observer mode switching (`Minimal Civilization` vs `Developer Omniscient`), test-scout activation, survey overrides, and legacy debug refuel. Visibly separated from player controls; cannot be silently enabled by saved UI preferences. |
| `/galaxy-lab/`, `/torch-designer/` | **Legacy Compatibility Entries** | Preserved as redirects/compatibility entries carrying equivalent context into `/campaign/map`, `/campaign/engineering`, or `/tools`. Unknown `/api/*` paths keep their JSON/HTTP API error responses (never caught by SPA fallback). |

---

## 2. Responsive Layout & Wireframes

```text
Desktop (>= 960 px)
+------------------------------------------------------------------------------+
| Campaign Name · Location · Scale | Clock · Play/Stop · Notices | Menu        |
| [Map]  [Engineering]  [Event History]                                        |
+--------------------+--------------------------------------+------------------+
| Object Navigator   | Continuous 2D/3D Map                 | Selected Object  |
| [Search / Filter]  |                                      | Header & Type    |
| ▸ Region           |  [2D|3D] [Overlays] [+][-][Reset]    | Key Facts/Status |
|   ▾ System         |  [Scale Bar: pc / ly / AU / km / m]  | [Focus] [Track]  |
|     • Bodies/Ships |                                      | [Open Details]   |
|                    |                                      | Context Actions  |
+--------------------+--------------------------------------+------------------+

iPhone Portrait (~393–402 px wide; safe-area aware)
+------------------------------------------+
| Campaign · Clock · [Stop] · Notice       |
+------------------------------------------+
| Continuous 2D/3D Map (primary viewport)  |
| [2D|3D] [Overlays] [Scale Bar]           |
+------------------------------------------+
| [Objects]          [Selected Object ▾]   |  <- Tapping an object reveals &
|  (drawer/sheet)     Header · Facts       |     scrolls inspector into view
|                     [Focus][Track][Det.] |     without leaving the map.
+------------------------------------------+
| [Map]  [Engineering]  [Events]  [Menu]   |
+------------------------------------------+

iPhone Landscape (~756–852 px wide)
+----------------------------------------------------------------------+
| Campaign · Location · Clock · [Stop] · [Map|Eng|Events|Menu]         |
+----------------------------------------+-----------------------------+
| Continuous 2D/3D Map                   | Collapsible Inspector /     |
| [2D|3D] [Overlays] [Scale Bar]         | Navigator Drawer            |
+----------------------------------------+-----------------------------+
```

- **Phone ergonomics:** Selection reveals/scrolls the inspector cleanly without page navigation; **Close/Back** restores the map and camera focus. **Stop** remains reachable without opening the keyboard. Touch hit radius is `24 CSS px` (`48×48 px` target).
- **Detached desktop workspaces:** Opening Details in a new browser tab/window attaches to the same authoritative host instance via read-only attach — never starting a second simulation or advancing the clock.

---

## 3. Unified Globally Scoped Object Reference Contract

Reconciling A1's `CampaignRef & ObjectRef` and A2's `GlobalObjectRef` into **one canonical shared contract**:

```ts
export type CampaignFamily = 'legacy' | 'seeded'

export type CampaignRef = {
  readonly family: CampaignFamily
  readonly campaignId: string
}

export type SectorAddress = {
  readonly x: number
  readonly y: number
  readonly z: number
}

export type CelestialBodyKind = 'star' | 'planet' | 'moon' | 'small-body'

/**
 * Campaign-agnostic spatial/entity identity consumed by the multiscale map engine,
 * navigator tree, and cross-family inspectors.
 * Note: `sectorHint` is strictly a non-identity lookup optimization, never part of objectRefKey().
 */
export type GlobalObjectRef =
  | { readonly kind: 'region'; readonly regionId: string }
  | { readonly kind: 'system'; readonly systemId: string; readonly sectorHint?: SectorAddress }
  | {
      readonly kind: 'body'
      readonly systemId: string
      readonly bodyId: string
      readonly bodyKind?: CelestialBodyKind
      readonly sectorHint?: SectorAddress
    }
  | { readonly kind: 'belt'; readonly systemId: string; readonly beltId: string; readonly sectorHint?: SectorAddress }
  | { readonly kind: 'spacecraft'; readonly systemId: string | null; readonly spacecraftId: string }
  | {
      readonly kind: 'installation'
      readonly systemId: string
      readonly bodyId: string | null
      readonly installationId: string
    }
  | {
      readonly kind: 'surface-vehicle'
      readonly systemId: string
      readonly bodyId: string
      readonly vehicleId: string
    }

/** Route- and shell-level reference binding a GlobalObjectRef to its owning campaign. */
export type CampaignObjectRef = CampaignRef & { readonly target: GlobalObjectRef }
```

### Identity & URL rules
- **Canonical key (`objectRefKey`):** Deterministic string key independent of mutable display names, parent orbits, or `sectorHint` (e.g., `body:authored/sol:planet-earth`, `spacecraft:authored/sol:ship-pathfinder`, `spacecraft:interstellar:<id>`).
- **URL encoding:** Query fields are encoded independently (`family`, `campaign`, `kind`, `system`, `object`, optional `body`) so slash-namespaced IDs (`authored/sol`, `generated/<64-hex>`) survive reverse proxies (including Tailscale Serve) without path-encoding ambiguity.
- **Legacy catalogue mapping:** Legacy `/api/lab` sessions map to `systemId = 'authored/sol'`, `'authored/helios'`, or `'authored/legacy-custom'` (matching `AuthoredSystems.BindLegacyCatalogue`), keeping legacy `/?select=<id>` and `/?body=<id>` links 100% compatible.

---

## 4. Shared Selection vs. Focus vs. Track Contract

One route-aware React campaign store owns `selectedRef: GlobalObjectRef | null`. Map picks, navigator tree rows, and detail links all read/write this single reference.

| Action | Camera Effect | Selection Effect | Notes |
| --- | --- | --- | --- |
| **Select** (map tap, tree tap, link) | **None** | Updates `selectedRef` & inspector | Preserved across `2D ↔ 3D` toggles and zoom/scope changes while still resolvable under current observer authority. Never modifies flight-order target draft implicitly unless user is explicitly choosing a course destination. |
| **Focus** (explicit button / double-tap) | One-shot center & frame (`anchor` + `kmPerCssPixel`) | Retains `selectedRef` | Does **not** lock continuous camera follow. |
| **Track** (explicit toggle) | Sets `trackedRef`; `anchor` follows object across snapshots while preserving zoom & 3D orbit angles | Retains `selectedRef` | Released automatically by user pan or two-finger drag (retaining `selectedRef`). |
| **Reset View** | Cancels inertia, clears `trackedRef`, restores sensible framing for current scope | Retains `selectedRef` | Presentation only; never resets simulation. |

---

## 5. Unified Multiscale Map Camera, Precision & LOD Contract

Full technical audit, math, and proofs live in [docs/MULTISCALE_MAP_FEASIBILITY.md](MULTISCALE_MAP_FEASIBILITY.md) (PR #107). Summary of the binding contract for **B2**:

- **Single `MultiscaleCameraState` across 2D (PixiJS 8.22) and 3D (Babylon.js 9.35):**
  - Canonical `anchor`: `{ kind: 'galactic', position: GalacticPosition }` or `{ kind: 'system', systemId, sectorHint?, offsetKm }`.
  - Canonical zoom: `kmPerCssPixel` (`1e-5 km/px` = `1 cm/px` to `3e13 km/px` ≈ `0.97 pc/px` — **18.5 orders of magnitude** finite range).
  - Exact 2D ↔ 3D equivalence: $\text{cameraDistanceKm} = \frac{\text{kmPerCssPixel} \cdot \text{viewportHeightCssPx}}{2 \tan(\text{fov}/2)}$, preserving `orientation3d` (`alpha`, `beta`) and right-handed Z-up orientation.
- **Precision architecture (proven in `test-multiscale-map.mjs`):**
  - Dual-component `GalacticPosition(anchorParsecs, offsetKm)` subtraction in `float64` (same-anchor cancellation to `0.0`) **before** any `float32` GPU upload.
  - **3D (Babylon.js):** Power-of-two scale bands (`sceneUnitsPerKm = 2^k`, `16×` steps) keeping `camera.radius ∈ [16, 256]`, `minZ = 0.05`, `maxZ = 50,000` (`< 10⁻⁴ px` rebase error across all 18.5 decades; `< 1 mm` error for meter-separated ships at `1 AU`, `40 AU`, and `30 pc`; Babylon `NullEngine` `Vector3.Project` + `scene.pick` agrees with 2D within `< 0.05 px` at `5 m` separation at `40 AU`).
  - **2D (PixiJS):** Direct `float64` camera-relative pixel projection + Liang–Barsky `float64` polyline clipping (`[-64, W+64] × [-64, H+64]`) so a `1 AU` orbit at `1 m/px` (`1.5×10¹¹ px` raw radius) never overflows WebGL `float32` vertex buffers.
  - **Finite numeric limits documented honestly:** Single-anchor `float64` km maintains `< 1 mm` ULP out to `40 AU`, `< 3.1 cm` at `1,000 AU`, and crosses `1 m` ULP above `2⁴³ km` (`~58,800 AU / 0.93 ly`, mitigated in deep interstellar space via local `anchorParsecs`).
- **Semantic zoom, hysteresis & overlapping picks:**
  - Five continuous scale bands (**Galactic → Interstellar Approach → System → Planetary → Local/Tactical**) with `2.5×` Galactic ↔ System entry/exit hysteresis (`0.1 pc` enter / `0.25 pc` exit) and clean empty interstellar space navigation.
  - Data-driven hierarchy LOD using `primaryBodyId` + projected pixel thresholds (`≥ 18 px` child orbit radius, `≥ 6 px` true-scale planet disc/sphere), fixing the hardcoded `'star-sun'` bug.
  - Adaptive `1-2-5` scale bar spanning `pc`, `ly`, `AU`, `km`, `m`.
  - Shared 2D/3D screen-space picking (`24 px` touch hit radius, `14 px` stack merge) with deterministic `ambiguous` candidate lists and `O(N)` spatial-grid `+N` clustering (**measured `1.57 ms/frame`** for 2,500 systems vs `16.75 ms/frame` naive `O(N²)`; **`0.021 ms/frame`** for 100-body local LOD + rebase).
- **Renderer isolation & mobile lifecycle:** One renderer mounted at a time (`MapDataProvider` decouples map engine from `/api/lab` vs `/api/universe`), paused when hidden/off-screen, DPR capped (`≤ 2` Pixi / `hardwareScalingLevel(1)` Babylon). Physical **iPhone 17 Pro Safari** GPU/thermal/touch validation remains an explicit Wave 2/Wave 4 owner gate.

---

## 6. Campaign Lifecycle, Continue Behavior & Authority Isolation

- **Continue (active-first, zero implicit restarts):**
  1. Check host foreground/active session first via read endpoints; if an authoritative campaign is already live, **attach** to it directly preserving its running/paused and dirty state (no silent checkpoint reload!).
  2. Otherwise, explicitly recover the last valid checkpoint of the foreground/most-recent campaign (installing it paused, consistent with existing recovery policy).
  3. If no valid campaign exists, **Continue** is disabled and distinguishes an empty library from a corrupted/unavailable checkpoint with recovery guidance.
- **Return to Main Menu:** When the active campaign clock is running, explicitly asks **Pause & Return to Menu** vs **Keep Running in Background & Return to Menu**. Navigation, tab opening, or refreshing never creates/restarts a simulation or advances time.
- **Observer authority & cache isolation:** Every read request and client LRU cache is keyed by `(family, campaignId, instanceId, mode, observerId, scope, version)`. Any authority change (e.g., `Developer Omniscient → Minimal Civilization`) immediately aborts in-flight requests, clears cached map/inspector/geography entries, and revalidates `anchor`, `selectedRef`, and `trackedRef` before rendering (closing the Galaxy Lab downgrade leak reproduced in A1).

---

## 7. Truthful Capability Matrix: Legacy Sol vs. Seeded Campaigns

The UI must expose real capabilities truthfully and never display inert buttons or fake multi-system flight controls.

| Capability | Legacy Campaigns (`/api/lab` + `/api/campaigns`) | Seeded Campaigns (`/api/universe/*`) | Unified UI 0.1 Handling |
| --- | --- | --- | --- |
| **Multiscale Map** | Single system (`authored/sol`, `authored/helios`, or legacy custom); `lockToSingleSystem = true` | Full 3D Galactic space (`100 ly` / dev presets) ↔ System ↔ Planet ↔ Meter scale | Shared multiscale map engine; legacy displays clear single-system scope indicator; seeded enables continuous galactic zoom. |
| **Clock & Execution** | Once / host-owned Continuous / Real-Time, 9 intervals, cross-tab Stop, arrival interrupts, Web Push alerts | Explicit versioned step advance (`/api/universe/clock/advance`); no host background Continuous runner | Legacy keeps full clock/Continuous/Push controls. Seeded exposes real step advance controls and clearly states Continuous/Push are not yet available for seeded campaigns. |
| **Spacecraft Orders & Trajectories** | Automatic & tuned finite-burn courses, solar sail trim/coast, forecasts, stop/cancel, refuel | Active spacecraft `x/y/z` & `vx/vy/vz` read-only in active snapshots; no player flight-order HTTP commands | Legacy retains full flight-order & course-overlay experience. Seeded displays live telemetry truthfully and notes flight orders are planned for a subsequent gameplay milestone. |
| **Planetary Workspaces** | Authored Earth/Mars imagery, geography layers, point inspection, surface fixtures & vehicle orders | Authored Sol + generated world terrain/geography layers & point inspection (gated on survey knowledge) | Consolidated `PlanetWorkspace` contract in C2; fixtures/vehicles shown only where supported by body capability. |
| **Engineering** | Fusion Torch Designer preview, comparative test burn, compatible Pathfinder refit | No seeded ship refit/component library backend | Component Designer hosts Fusion Torch Designer; refit enabled only for eligible legacy ships; seeded campaigns can still run design/test burns while noting refit is unavailable. |
| **Event History** | Full event & interrupt feed on `/api/lab` snapshot | Events stored internally; no player-safe filtered HTTP history endpoint yet | Legacy shows full history; seeded uses minimal player-safe read adapter if approved in A3, otherwise discloses read-only status. |
| **Developer Controls** | Debug propellant refill | Omniscient toggle (`X-Quasar-Developer-View: 1`), system activation/deactivation, test scout, manual survey | Grouped strictly under **Developer Tools (`/tools`)**, never mixed into player actions. |

---

## 8. Minimal Backend Adapters Proposed for Owner Review (A3)

Consolidated from A1 (#106) and A2 (#107, Gaps G1–G8):

| ID | Proposed Minimal Host Change | Required For | Rationale & Scope Guard |
| --- | --- | --- | --- |
| **H1** | Versioned host foreground/resume metadata (last active `family` + `campaignId`, reading active live sessions first without reloading) + version-guarded seeded New/Save/Load concurrency checks | **B1** (Main Menu & Continue) | Prevents Continue from silently replacing a running legacy session or guessing between legacy and seeded families. Preserves both existing SQLite formats untouched. |
| **H2** | Scoped galactic AABB (`minX/Y/Z`, `maxX/Y/Z`) and/or nearest-system (`GET /api/universe/galaxy/nearest`) read endpoint (visibility-projected, `includeSummary=false` default) | **B2** (Multiscale Map) | Wraps existing `GalacticSectorRegistry.FindInBounds` & `FindNearest` (already implemented in C#) so panning/zooming 2,000+ systems is bounded without `SystemId`-order multi-page scans or dormant catalogue builds (G1, G2). |
| **H3** | Expose optional `frame` (`anchorParsecs`, `offsetKm`, `xAxis`, `yAxis`, `zAxis`, `epochTicks`) on `ScopedSystemDefinitionView` | **B2** (Sol ↔ Galactic 3D) | Serializes existing `SystemDefinition.Frame` so Sol's rotated J2000 ecliptic (`SolFrame`) aligns from server truth during continuous 3D transitions (G3). |
| **H4** | Cache/index `SystemId → SectorAddress` for known systems in `SeededCampaign` / `UniverseSession.QueryGalaxy` | **B2** (Civilization Map Performance) | Eliminates `O(K × N)` full-sphere `ResolveSummary` fallback scans per detected system in civilization galaxy queries (G8). |
| **H5** | Review & enforce observer contact-visibility projection on `ScopedSystemSnapshotView.Spacecraft` (and optional read-only player-safe event summary endpoint) | **B1 / B3 / C1** | Ensures civilization mode cannot leak unknown spacecraft or unprojected events (A1 audit finding). |
| **Deferred** | Seeded player flight orders, seeded host Continuous clock, interstellar spacecraft transit endpoints, persistent ship/component design library | **Post-0.1** | Explicitly out of scope for Unified Game Interface 0.1; tracked as separate gameplay/engineering milestones. |

---

## 9. Reconciliation of Previous Local `codex/map-first-interface` Work

- **Factual status:** The local OneDrive checkout on `codex/map-first-interface` has uncommitted edits rooted at commit `4c586f9` (**14 November 2026**, PR #54) — **28 commits behind `origin/main`** (`2eee7eb`, 5 December 2026), predating Planets 0.1/0.2, smooth trajectories/time, spacecraft inspector v2, and all of Universe Generation 0.1 (Phases A–K). No commits were pushed to GitHub, and the originating Codex session ran out of credits before publishing a handoff.
- **Recommended action for owner approval:** Do **not** cherry-pick or port those 28-commit-stale local diffs. Preserve the dirty checkout untouched until the owner chooses to archive/discard it, and cleanly reconstruct its desired UX improvements (compact map-first layout, docked desktop inspector, actual system names, label priority, nearby-object distance facts, collapsible navigator/history) on current `origin/main` within Wave 2 (**B1/B2/B3**).

---

## 10. Wave 2 & Wave 3 File Ownership & Dependency Plan

Following Issue #105's dependency gates (zero overlapping edits across parallel modules):

| Package | Primary Modules Owned | Blocked By | Notes |
| --- | --- | --- | --- |
| **B1** (Shell, Main Menu, Lifecycle, H1) | `src/Quasar.Client/src/shell/*`, routing, Main Menu, Campaign Menu, host foreground/resume adapter (`H1`) | **A3 owner approval & Wave 1 merge** | Preserves `/`, `/?select=`, `/?body=`, `/galaxy-lab/`, `/torch-designer/`. |
| **B2** (Unified Multiscale Map Engine, H2–H4) | `src/Quasar.Client/src/map-multiscale/*` (controller, Pixi 2D, Babylon 3D, LOD, tests) + scoped map read endpoints (`H2–H4`) | **A3 owner approval & Wave 1 merge** | Runs cleanly alongside B1 using `MapDataProvider` contract. |
| **B3** (Navigator Tree & Universal Inspector) | `src/Quasar.Client/src/navigator/*`, `src/Quasar.Client/src/inspector/*` | **B1 shell contracts** | Consumes shared `CampaignObjectRef`, Selection, Focus, Track. |
| **C1** (Joint Map + Shell + Adapters Integration) | Wires `LegacyLabMapAdapter`, `SeededUniverseMapAdapter`, clock, authority purge, and replaces legacy player-facing lab views | **B1 + B2 + B3 merged** | Truthful capability parity; zero regressions on flight orders/saves. |
| **C2** (Contextual Object Workspaces) | `src/Quasar.Client/src/workspaces/*` + consolidated `planets/*` workspace contract | **C1 merged** | System, Celestial Body (authored + generated), Spacecraft, Installation workspaces + detached desktop tabs. |
| **C3** (Engineering Navigation & Workspaces) | `src/Quasar.Client/src/engineering/*` + `torch-designer/*` integration | **B1 routing stable** (parallel with C2) | Ship Designer & Component Designer framing; retains real Torch Designer test burns & Pathfinder refit. |
| **D** (End-to-End Acceptance & Benchmarks) | Browser/disposable-host E2E suite, benchmarks, docs (`DEVLOG`, `DECISIONS`, `PROJECT_PLAN`), physical iPhone 17 Pro Safari checklist | **C1 + C2 + C3 merged** | Owner device acceptance required before deployment or closing #105. |

---

## 11. Explicit Owner Decisions Needed to Approve A3 & Start Wave 2

Please confirm (or adjust) these five concrete items so Wave 1 (`#106`, `#107`, and this A3 contract) can merge and Wave 2 can begin:

1. **Shell, Routes & Wireframes (§1–§2):** Approve the Main Menu + Active Campaign layout, `/campaign/*` + `/tools` route structure, legacy URL compatibility, and desktop/phone responsive wireframes?
2. **Unified `ObjectRef` & Select / Focus / Track (§3–§4):** Approve the reconciled `CampaignObjectRef` / `GlobalObjectRef` schema and separating **Select**, one-shot **Focus**, and continuous **Track**?
3. **Minimal Backend Adapters H1–H5 (§8):** Approve implementing the minimal read/lifecycle adapters **H1** (foreground/Continue selector + seeded concurrency guards), **H2** (AABB/nearest galactic read), **H3** (`SystemReferenceFrame` on system definition), **H4** (civilization `SystemId → SectorAddress` index), and **H5** (spacecraft contact-visibility review), while keeping seeded flight orders / seeded Continuous clock / engineering persistence deferred to post-0.1 milestones?
4. **Dual Active Campaign Families Policy:** When both a legacy campaign (`LabSession`) and a seeded campaign (`UniverseSession`) are simultaneously loaded on the host, should **Continue** resume the most recently active foreground family (tracked by `H1`), and should **Load Campaign** display a single combined list with explicit family badges (`Legacy Sol` vs `Seeded Universe`)?
5. **Previous Dirty `codex/map-first-interface` Checkout (§9):** Confirm reconstructing its UX goals cleanly on current `origin/main` in Wave 2 rather than porting the 28-commit-stale local checkout?
