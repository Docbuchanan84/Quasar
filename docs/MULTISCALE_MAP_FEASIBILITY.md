# Unified Game Interface 0.1 — A2 Multiscale Map Architecture & Feasibility

**Status:** Proposed (A2 feasibility input to the A3 joint contract and owner review gate for [Issue #105](https://github.com/Docbuchanan84/Quasar/issues/105)).  
**Date:** 5 December 2026  
**Baseline:** `origin/main` at `2eee7eb` (PR #104), reconciled against A1 draft [PR #106](https://github.com/Docbuchanan84/Quasar/pull/106).  
**Isolated prototype & proof suite:** `src/Quasar.Client/src/map-multiscale/` and `src/Quasar.Client/scripts/test-multiscale-map.mjs` (zero edits to A1-owned shell files or production routes).

---

## 1. Independent Audit of Existing Map Code, Renderers & APIs

| Component / File | Current Implementation | Multiscale Limitations Found |
| --- | --- | --- |
| `src/Quasar.Client/src/galaxy-lab/GalaxyMapCanvas.tsx` | Static `420×420` SVG projecting `xParsecs`/`yParsecs` (Top) or `xParsecs`/`zParsecs` (Edge), hardcoded around Sol (`±radiusParsecs`). | No pan, zoom, 3D orbit, viewport spatial query, clustering, or transition into star systems. Clicking a star forces a tab switch (`Galaxy → System`). |
| `src/Quasar.Client/src/SystemMap.tsx` (PixiJS 8.22.0) | 2D XY WebGL map using fixed `mapScale = 1e-6` (`1 unit = 10⁶ km`), `zoom ∈ [0.008, 20_000]`, pixel-accumulated `panX`/`panY` relative to `origin`. | Closest possible zoom is `50 km/px` (meter-separated ships are `0.0002 px` apart); widest is `1.25×10⁸ km/px` (`~0.835 AU/px`, cannot view interstellar distances). `origin` only updates while `focusedId` is active, so free pan/zoom accumulates large pixel offsets. Orbit guides draw unclipped `point * mapScale * zoom` paths in Pixi `Graphics`, which overflows WebGL `float32` vertex precision at deep zoom. Hit picking returns only the single nearest marker within `28 px`, permanently hiding co-located ships/stations. |
| `src/Quasar.Client/src/SpaceMap.tsx` & `spaceCamera.ts` (Babylon.js 9.35.0) | Right-handed Z-up `ArcRotateCamera`, fixed `mapScale = 1e-6`, `radius ∈ [0.015, 30_000]` (Solar), `minZ = 0.0001`, `maxZ = 50_000`. | Closest camera distance is `15,000 km`; widest is `~200 AU`. Fixed `mapScale` puts 1 metre at `10⁻⁹` Babylon units (5 orders of magnitude below `minZ`, breaking ray picking, depth testing, and `ArcRotateCamera` tolerances). `setPoint()` subtracts `origin` only after scaling, and panning moves `camera.target` away from `(0, 0, 0)` without re-anchoring `origin`. `maxZ / minZ = 5×10⁸` stresses 24-bit mobile WebGL depth buffers. |
| `src/Quasar.Client/src/mapCoordinates.ts` & `mapRuler.ts` | `mapScale`, `orbitPath()`, `focusRadius()`, `showObject()`, `mapRuler()` (`km` and `AU` only). | `showObject()` hardcodes `object.parentId === 'star-sun'`, breaking planet/moon visibility filtering in generated systems whose stars have `generated/...` IDs. `mapRuler()` cannot display `m`, `ly`, or `pc`. |
| `src/Quasar.Simulation/SystemReferenceFrame.cs` & `AuthoredSystems.cs` | Canonical `GalacticPosition(AnchorParsecs, OffsetKm)` with `KilometresPerParsec = 30_856_775_814_913.673`. `SystemReferenceFrame` stores orthonormal `(XAxis, YAxis, ZAxis)` + `OriginVelocityKmPerSecond` + `EpochTicks`. `AuthoredSystems.CreateSol()` uses a rotated J2000 ecliptic-to-Galactic `SolFrame`; generated systems use `SystemReferenceFrame.Aligned(summary.Anchor)`. | The C# math already solves high-precision dual-component coordinates cleanly, **but `ScopedSystemDefinitionView` omits `Frame` basis/offset fields** (only `XParsecs/YParsecs/ZParsecs` are serialized). |
| `src/Quasar.Server/UniverseEndpoints.cs`, `UniverseSession.cs` & `LabSession.cs` | Two independent host sessions: legacy `/api/lab` + `/api/campaigns` (full flight orders, continuous host clock, course trajectories) and seeded `/api/universe/*` (read-only scoped galaxy/system/geography with observer projection, step-only clock, no player flight orders). | Eight concrete API gaps (G1–G8 in Section 7), including missing AABB/nearest galactic queries, `includeSummary=true` catalogue materialization during browse, and $O(K \times N)$ `ResolveSummary` sphere scans in civilization `QueryGalaxy`. |

---

## 2. Proposed Object & Frame Identity Contract (for A3 Alignment with A1)

To keep the multiscale map engine independent of campaign family (`/api/lab` vs `/api/universe`), map modules operate on a typed, globally scoped discriminated union (`src/Quasar.Client/src/map-multiscale/types.ts`):

```ts
export type GlobalObjectRef =
  | { readonly kind: 'system'; readonly systemId: string; readonly sectorHint?: SectorAddress }
  | { readonly kind: 'body'; readonly systemId: string; readonly bodyId: string; readonly bodyKind?: 'star' | 'planet' | 'moon' | 'small-body'; readonly sectorHint?: SectorAddress }
  | { readonly kind: 'belt'; readonly systemId: string; readonly beltId: string; readonly sectorHint?: SectorAddress }
  | { readonly kind: 'spacecraft'; readonly systemId: string | null; readonly spacecraftId: string }
  | { readonly kind: 'installation'; readonly systemId: string; readonly bodyId: string | null; readonly installationId: string }
```

### Alignment notes for A3 reconciliation with A1 (`PR #106`)
1. **Campaign wrapper at the shell boundary:** A1 attaches `CampaignRef = { family: 'legacy' | 'seeded'; campaignId: string }` to its route-level `ObjectRef`. Keeping `CampaignRef` on the shell/adapter envelope while passing `GlobalObjectRef` into the map engine keeps renderer code clean and reusable across both families.
2. **Belts & lookup hints:** `ScopedSystemDefinitionView` already returns `belts[]`; including `kind: 'belt'` avoids special-casing belt selection. `sectorHint` is a non-identity optimization hint (never part of `objectRefKey()`).
3. **Interstellar spacecraft readiness:** Allowing `systemId: null` on spacecraft maps cleanly to future unparented interstellar contacts without inventing fake backend data today.
4. **Legacy Sol / Helios adapter:** Legacy `/api/lab` catalogues map cleanly onto `systemId = 'authored/sol'`, `'authored/helios'`, or `'authored/legacy-custom'` (matching `AuthoredSystems.BindLegacyCatalogue`).

---

## 3. Unified Camera & State Contract (2D / 3D Consistency)

Both PixiJS (2D) and Babylon.js (3D) become pure consumers of a single canonical `MultiscaleCameraState` owned by the map controller:

```ts
export type MapAnchor =
  | { readonly kind: 'galactic'; readonly position: GalacticPosition }
  | { readonly kind: 'system'; readonly systemId: string; readonly sectorHint?: SectorAddress; readonly offsetKm: Vec3 }

export type MultiscaleCameraState = {
  readonly anchor: MapAnchor
  readonly kmPerCssPixel: number         // Canonical zoom across 2D and 3D
  readonly rendererMode: '2d' | '3d'
  readonly orientation3d: { readonly alpha: number; readonly beta: number }
  readonly trackedRef: GlobalObjectRef | null // Explicit Track; cleared on pan/2-finger drag
  readonly lockToSingleSystem: boolean   // True for legacy /api/lab single-system campaigns
  readonly overlays: { orbits: boolean; labels: boolean; courses: boolean; grid: boolean; belts: boolean; soi: boolean }
}
```

### Core invariants
- **Selection vs. Focus vs. Track (matches A1):**
  - **Select** updates the shared `selectedRef` and inspector only — it **never** moves `anchor` or `kmPerCssPixel`.
  - **Focus** is a one-shot camera action that frames the selected object's `anchor` and an appropriate `kmPerCssPixel` without locking follow.
  - **Track** sets `trackedRef` so `anchor` follows the object across simulation ticks/snapshots while keeping user zoom and 3D orbit angles intact. Panning or two-finger drag clears `trackedRef` while keeping `selectedRef`.
- **Exact 2D ↔ 3D scale equivalence:**
  - `kmPerCssPixel` is the single canonical zoom quantity.
  - In 2D (PixiJS): `screenX = width/2 + deltaKm.x / kmPerCssPixel`, `screenY = height/2 - deltaKm.y / kmPerCssPixel`.
  - In 3D (Babylon.js): camera distance to the focus pivot is derived directly from `kmPerCssPixel`:
    $$\text{cameraDistanceKm} = \frac{\text{kmPerCssPixel} \cdot \text{viewportHeightCssPx}}{2 \tan(\text{fov}/2)}$$
  - Toggling `2D ↔ 3D` preserves the exact focus point, visible span, selection, and 3D orbit angles (`alpha`, `beta`).
- **Right-handed Z-up convention preserved:** 3D keeps `scene.useRightHandedSystem = true` and `camera.upVector = (0, 0, 1)` looking from `-Y` so `+X` points right, matching 2D.

---

## 4. Coordinate Precision & Floating-Origin Architecture

### Why naive fixed scaling fails in WebGL
WebGL shaders and vertex buffers use IEEE 754 `float32` (24-bit significand, ~7.2 decimal digits). With the current `mapScale = 1e-6`:
- At Earth orbit (`1 AU ≈ 1.496×10⁸ km` → `149.6` scene units), `float32` ULP is `1.53×10⁻⁵` scene units = **`15.3 km`**. Two ships `1 m` or `10 m` apart collapse to **identical GPU vertices**.
- Even with floating-origin subtraction, keeping fixed `mapScale = 1e-6` places `1 m` at `10⁻⁹` Babylon units — 5 orders of magnitude smaller than `camera.minZ = 10⁻⁴`, breaking near-plane clipping, ray picking, and `ArcRotateCamera` tolerances.

### Two-stage precision architecture (proven in `precision.ts` & `test-multiscale-map.mjs`)
1. **Stage 1 — Dual-component `float64` floating origin:**
   - All world positions use either system-local `float64` km (`offsetKm`) or `GalacticPosition(anchorParsecs, offsetKm)` matching C# `SystemReferenceFrame.cs`.
   - `displacementGalacticKm(target, origin)` subtracts `anchorParsecs` and `offsetKm` **separately in `float64`**. Matching anchors (e.g., two ships inside a star system `30 pc` from Sol) cancel identically to `0.0` before subtracting `offsetKm`.
2. **Stage 2 — Power-of-two scale normalization for 3D (`sceneUnitsPerKm = 2^k`) + `float64` viewport clipping for 2D:**
   - **3D (Babylon.js):** Choose an integer power-of-two exponent `k` (stepped in multiples of `4` bits = `16×` bands) so `camera.radius = cameraDistanceKm * 2^k` **always stays inside `[16, 256]` scene units**.
     - `camera.minZ = 0.05`, `camera.maxZ = 50_000` (bounded depth ratio `10⁶`, safe on 24-bit mobile WebGL depth buffers).
     - Within any `16×` zoom range, `2^k` is constant — Babylon's native wheel/pinch zoom and inertia run smoothly with zero geometry rebuilds.
     - Crossing `< 16` or `> 256` steps `k` by `±4` (`×16` / `÷16`). Because `2^k` only shifts the IEEE 754 binary exponent (zero mantissa rounding), screen projection across a band rebase is **pixel-identical (`< 10⁻⁴ px` error)**.
     - Camera-relative subtraction (`objectKm - focusKm`) happens in `float64` **before** multiplying by `2^k` and uploading to `float32`.
   - **2D (PixiJS):** Project `float64` camera-relative km directly into CSS pixels (`deltaKm / kmPerCssPixel`), and run **Liang–Barsky `float64` polyline clipping (`clipPolylineToViewport`)** against `[-64, width + 64] × [-64, height + 64]` before emitting vertices to Pixi `Graphics`. This guarantees a `1 AU` orbit (`1.5×10¹¹ px` radius at `1 m/px`) never pushes out-of-range coordinates into Pixi's WebGL buffers.

### Documented finite numeric and zoom limits (no "infinite zoom" claims)
| Regime / Distance from Frame Anchor | IEEE 754 `float64` ULP | Impact & Operational Policy |
| --- | --- | --- |
| `1 AU` (`1.496×10⁸ km`) | `2⁻²⁵ km ≈ 0.030 mm` | Sub-millimetre precision (`~33,500 ULPs` per metre). |
| `40 AU` (`5.984×10⁹ km`, Kuiper belt) | `2⁻²⁰ km ≈ 0.954 mm` | Sub-millimetre precision (`~1,048 ULPs` per metre). |
| `1,000 AU` (`1.496×10¹¹ km`) | `2⁻¹⁵ km ≈ 30.5 mm` | Centimetre precision (`~32 ULPs` per metre). |
| `35,000 AU` (`5.24×10¹² km`) | `2⁻¹⁰ km ≈ 0.977 m` | Approaching 1-metre single-anchor limit. |
| `> 58,800 AU` (`> 2⁴³ km ≈ 0.93 ly`) | `≥ 1.95 m` | Single `float64` km offset loses 1-metre resolution. Mitigated in interstellar space by anchoring `GalacticPosition.anchorParsecs` locally near the contact/camera. |
| **Closest zoom bound (`MIN_KM_PER_CSS_PIXEL`)** | `1×10⁻⁵ km/px` (`1 cm/px`) | `~10 m` across a `1,000 px` desktop viewport (`~4 m` on phone portrait). Below this, `float64` ULP at `40 AU` reaches `0.1 px`. |
| **Widest zoom bound (`MAX_KM_PER_CSS_PIXEL`)** | `3×10¹³ km/px` (`~0.97 pc/px`) | `~970 pc` across `1,000 px`, comfortably framing the `100 ly` playable preset and `250 pc` API query limit. |

Total verified continuous dynamic range: **`3×10¹⁸` (18.5 orders of magnitude)**.

---

## 5. Frame Transitions, Semantic Zoom / LOD & Overlapping Selection

### Five continuous scale bands (shared identically by 2D and 3D)
| Band | Min Viewport Span (`viewSpanKm`) | Active Frame | Rendered Content & Unit |
| --- | --- | --- | --- |
| **1. Galactic / Regional** | `≥ 0.5 pc` (`~1.54×10¹³ km`) | `galactic` | Scoped star systems in viewport, survey/active badges, galactic reference rings, cluster `+N` badges. Scale bar in `ly` / `pc`. Dormant system catalogues **not** fetched. |
| **2. Interstellar Approach** | `1,000 AU` – `0.5 pc` | `galactic` → `system` (with hysteresis) | Cross-fade into system frame when within `0.15 pc` of a visible system and `viewSpanKm ≤ 0.1 pc` (`SYSTEM_FRAME_ENTER_SPAN_KM`). Exiting back to `galactic` requires `viewSpanKm ≥ 0.25 pc` (`2.5×` hysteresis deadband prevents boundary thrash). Empty interstellar space stays cleanly in `galactic` frame. |
| **3. System Overview** | `0.1 AU` – `1,000 AU` | `system(systemId)` | Primary star, planets, belts, spacecraft, committed/preview/forecast courses, major orbit guides. Scale bar in `AU` / `km`. |
| **4. Planetary / Lunar Vicinity** | `50,000 km` – `0.1 AU` | `system(systemId)` | Planet renders at **true scaled radius** once `radiusKm / kmPerCssPixel ≥ 6 px`. Moons/stations appear when `semiMajorAxisKm / kmPerCssPixel ≥ 18 px` (or when selected/focused/child of focused). Replaces hardcoded `'star-sun'` with data-driven `primaryBodyId`. Scale bar in `km`. |
| **5. Local / Tactical (Meter Scale)** | `5 m` – `50,000 km` | `system(systemId)` or local `galactic` | Meter-separated spacecraft, stations, heading/thrust vectors, local separation readouts, true-scale nearby planet limb. Scale bar in `km` → `m`. |

### Handling rotated system frames (`SolFrame`)
- Sol's ecliptic plane is tilted `~60.2°` relative to Galactic coordinates (`AuthoredSystems.BuildSolFrame()`), while generated systems currently use `SystemReferenceFrame.Aligned`.
- Players navigating Sol expect the ecliptic plane to lie in the tactical XY plane (matching `docs/MAP_NAVIGATION.md`).
- Upon entering a system frame, the camera re-anchors into the system's local frame (`offsetKm` computed via `galacticPointToSystemKm` using the system's `SystemFrameBasis`). In 3D, Babylon can smoothly align the view orientation across the interstellar-approach transition once Gap G3 exposes `frame` on `ScopedSystemDefinitionView`; in 2D, galactic star markers cross-fade cleanly to the system's ecliptic XY projection.

### Overlapping markers & touch-friendly hit selection
- Both 2D and 3D use the same screen-space marker table and `pickMarkersAtPoint()` (`24 CSS px` touch hit radius; `14 CSS px` co-located cluster radius).
- When multiple markers fall inside the same `14 px` stack (e.g., two meter-separated ships viewed at `1,000 km/px`), the map emits `{ kind: 'ambiguous', candidates, screenX, screenY }` sorted deterministically by screen distance → priority (`spacecraft > installation > body > system`) → depth → canonical `objectRefKey`, so the shell can present a compact stack picker or tap-cycle without hiding occluded ships.
- `clusterScreenMarkers()` uses an **$O(N)$ 2D spatial hash grid** to show `+N` count badges on stacked markers without quadratic frame cost.

---

## 6. Scoped Queries, Caching & Renderer Boundary (for A3 & B2)

```text
React Shell (B1/B3) — owns route, selectedRef, observer mode, clock
        │  props: selectedRef, focusRequest, trackRef, cameraState, dataProvider
        ▼
MultiscaleMapController (B2) — owns MultiscaleCameraState, frame hysteresis,
        │                       scoped LRU cache, AbortController sequencing
        ├───────────────► MapDataProvider adapter (C1)
        │                   ├── LegacyLabMapAdapter (/api/lab — single-system)
        │                   └── SeededUniverseMapAdapter (/api/universe — multiscale)
        ├───────────────► MultiscaleMap2d (PixiJS 8.22 — lazy chunk)
        └───────────────► MultiscaleMap3d (Babylon.js 9.35 — lazy chunk)
```

### Bounded workload & visibility invariants
- **Read-only map navigation:** Panning, zooming, or crossing into a dormant system frame calls read endpoints only; it **never** activates a simulation context or advances the clock.
- **Observer authority isolation (addresses A1's downgrade leak finding):** Client LRU caches (galactic viewport tiles, system definitions capped at e.g. `16` entries, system snapshots capped at `8` entries) are keyed by `(family, campaignId, instanceId, mode, observerId)`. Changing observer mode or campaign immediately aborts in-flight requests, clears stale map caches, and revalidates `anchor`, `selectedRef`, and `trackedRef`.
- **Single mounted renderer & mobile lifecycle (iPhone 17 Pro Safari):** Only 2D or 3D is mounted at a time; switching disposes the inactive renderer completely. Render loops stop on `document.hidden`, `IntersectionObserver` off-screen, or WebGL context loss. Pixi caps resolution at `Math.min(devicePixelRatio, 2)`; Babylon keeps `hardwareScalingLevel(1)` and on-demand/throttled DOM label updates.

---

## 7. Backend & Scoped API Gaps Identified for A3

| ID | Gap | Current Code Evidence | Impact on Continuous Multiscale Map | Proposed Minimal Action for A3 |
| --- | --- | --- | --- | --- |
| **G1** | No AABB or nearest-system galactic HTTP query | `UniverseEndpoints.cs:31` exposes only spherical `GET /api/universe/galaxy` (`limit ≤ 200`, `SystemId`-sorted cursor). `GalacticSectorRegistry.FindInBounds` & `FindNearest` exist in `GalacticSectors.cs:222,241` but are not exposed. | Panning a galactic viewport over 2,000+ systems (`local-100ly`) cannot query visible box bounds or nearest system to camera focus without multi-page `SystemId`-ordered scans. | Expose optional AABB params (`minX/Y/Z`, `maxX/Y/Z`) and/or `GET /api/universe/galaxy/nearest` (visibility-projected before serialization) with `truncated` indicator. |
| **G2** | `includeSummary=true` builds dormant catalogues during browse | `GalaxyLabApp.tsx:261` passes `includeSummary=true`; `UniverseSession.cs:413` calls `current.InspectSystem(summary)` for every system in the page, evicting the 64-entry LRU cache. | Rapid galactic panning across hundreds of systems materializes dormant catalogues unnecessarily. | Default map viewport queries to `includeSummary=false` (0 catalogues built); fetch summaries/definitions lazily only for selected, hovered, or approached systems. |
| **G3** | `SystemReferenceFrame` omitted from `ScopedSystemDefinitionView` | `UniverseSession.cs:109–131` serializes `XParsecs/YParsecs/ZParsecs` only, omitting `SystemDefinition.Frame` (`XAxis/YAxis/ZAxis`, `OffsetKm`, `OriginVelocityKmPerSecond`, `EpochTicks`). | Client cannot orient Sol's rotated `SolFrame` (`AuthoredSystems.cs:42`) from server truth during 3D galactic-to-system transitions. | Add optional `frame` object to `ScopedSystemDefinitionView` (identity axes when aligned). |
| **G4** | Seeded snapshots lack ship headings, courses, and flight-order parity | `UniverseSession.cs:146–153` (`ScopedSpacecraftStateView`) has only `id, x/y/z, vx/vy/vz`. Full `mapHeading`, `mapThrusting`, `courses`, `forecast` exist only on legacy `/api/lab`. | Map engine must render both rich legacy Sol trajectories and minimal seeded spacecraft truthfully without faking headings or playable seeded flight orders. | Keep `courses`/`heading`/`thrusting` optional in the B2 map contract; confirm in A3 that seeded flight orders remain a separate milestone (consistent with A1). |
| **G5** | No interstellar (unparented) spacecraft HTTP endpoint | `MultiSystemCampaign` stores ships inside per-system contexts; `GalacticPosition` supports interstellar points in C#, but no HTTP read returns interstellar ships. | Empty interstellar navigation works, with no live interstellar contacts yet. | Keep `systemId: null` support in map types; display honest empty-space status until interstellar transit is implemented. |
| **G6** | Two separate backend sessions (`LabSession` vs `UniverseSession`) | `LabSession.cs` vs `UniverseSession.cs` have distinct clocks, snapshots, and save endpoints. | Map engine must not couple directly to either HTTP API. | Define `MapDataProvider` adapter boundary in A3; wire adapters in C1. |
| **G7** | Hardcoded `'star-sun'` visibility check in existing `mapCoordinates.ts` | `mapCoordinates.ts:57` checks `object.parentId === 'star-sun'`. | Generated systems mis-filter planets/moons in existing `SystemMap`/`SpaceMap`. | Replaced by data-driven `evaluateBodyLod()` using `primaryBodyId` in `scaleAndLod.ts`. |
| **G8** | Civilization `QueryGalaxy` performs full-sphere fallback scans per known system | `UniverseSession.cs:370` calls `current.ResolveSummary(sysId)` without a sector hint; `SeededCampaign.cs:507–518` falls back to scanning the entire generation sphere per non-active detected system ($O(K \times N)$). | Once a civilization detects dozens/hundreds of systems in `local-100ly`, galactic viewport queries degrade linearly with total galaxy size × known count. | Store/cache `SectorAddress` alongside detected system IDs (or maintain a bounded `SystemId → SectorAddress` index in `SeededCampaign`). Also align with A1's note to review contact-level visibility on `ScopedSystemSnapshotView.Spacecraft`. |

---

## 8. Measured Feasibility Proof & Limitations

Executed via `node --test scripts/test-multiscale-map.mjs` on Windows NT (`Node v24.13.0`, Babylon.js `9.35.0` `NullEngine`, PixiJS `8.22.0`):

| Verification Case | Measured Result |
| --- | --- |
| Naive fixed `mapScale = 1e-6` in `float32` (`1 m` & `10 m` ships at `1 AU` and `40 AU`) | Confirmed failure: both ships collapse to identical `float32` coordinates (`0 m` separation). |
| Floating-origin + `2^k` scale-band (`1 m` & `10 m` ships at `1 AU`, `40 AU`, and `30 pc` system anchor) | Passed: recovered separation within `< 1 mm` (`< 10⁻³ m`), zero anchor-cancellation loss at `30 pc`. |
| Real Babylon.js `NullEngine` 3D `ArcRotateCamera` + `MeshBuilder` + `Vector3.Project` + `scene.pick` (`5 m` ships at `40 AU`, `0.1 m/px`) | Passed: 2D separation `50.001 px` (exact to 1 `float64` ULP at `40 AU`), 3D separation matches within `< 0.05 px`, and `scene.pick` resolves each distinct spacecraft cleanly. |
| Continuous zoom sweep across 18.5 orders of magnitude (`3×10¹³` → `10⁻⁵ km/px`, 240 steps) | Passed: `≥ 14` scale-band rebases, `camera.radius ∈ [16, 256]` everywhere, `< 10⁻⁴ px` visual discontinuity across every rebase. |
| Sol rotated `SolFrame` round-trip & Galactic ↔ System hysteresis + empty interstellar space | Passed: `SolFrame` orthonormal (`< 10⁻¹²`), `< 1 cm` round-trip at `40 AU`, zero thrash inside `[0.1 pc, 0.25 pc]` deadband, empty space stays in `galactic` frame. |
| `1 AU` orbit clipped in `float64` at `1 m/px` (`1.5×10¹¹ px` raw radius) into real PixiJS `Graphics` | Passed: all emitted vertices strictly inside `[-64, 1344] × [-64, 784]`. |
| Overlapping markers (`3` objects within `1 px` at wide zoom vs `50 px` at meter zoom) | Passed: deterministic `ambiguous` candidate list + single cluster at wide zoom; clean distinct picks at meter zoom. |
| **Micro-benchmark:** 2,500-system galactic projection + clustering (`1280×720`, `1,598` visible → `1,266` clusters) | **`1.58 ms/frame`** using $O(N)$ spatial-grid clustering (measured **`16.75 ms/frame`** with initial $O(N^2)$ loop — `10.6×` speedup validated by measurement). |
| **Micro-benchmark:** 100-body system LOD + `float32` floating-origin rebase | **`0.0121 ms/frame`**. |

### Explicit limitations (not yet proven by A2 headless checks)
- **GPU frame times & shader depth precision on real hardware:** Headless `NullEngine` and Pixi `Graphics` validate math, matrices, picking, and CPU budgets, **not** live WebGL draw-call GPU times, thermal throttling, or memory pressure on the physical **iPhone 17 Pro Safari**. Those remain explicit Wave 2 (B2) / Wave 4 (D) device checks.
- **Smooth 3D camera orientation slerp across `SolFrame`:** Mathematically defined via `SystemFrameBasis`, pending G3 exposure on `ScopedSystemDefinitionView` and interactive browser feel tuning in B2.
- **Animated course dashes & Pixi/Babylon full scene integration:** Existing `courseStrokes.ts`, `MapMotion`, and `MapGesture` contracts will be integrated into the new B2 map modules only after A3 merges the shared contract.
