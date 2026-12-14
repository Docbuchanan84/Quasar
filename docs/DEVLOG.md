# Development log

## 2026-12-14 — Operations & Orders (V1–V2), iPhone Redesign, Mobile Zoom Guard & Design Handoff Docs

- **Aurora + CMO Operations & Orders Engine (`src/Quasar.Simulation/Operations/*`, `SeededCampaign.Operations*.cs`, `Universe*Operations.cs`):**
  - Implemented the unified 5-tier Operations & Orders coordination layer (`Direct Order`, `AssetOrderQueue`, `OperationMission`, `CampaignOperation`, `MissionTemplate`) persisting inside `SeededCampaignCheckpoint` with strict `SimulationStateJson` round-trip safety.
  - Added authoritative C# capability resolution (`GetEntityCapabilityProfile`) and **Aurora Future Shadow-State Unlocking** (`POST /api/universe/operations/capabilities`): passing draft steps projects location, docked facility, cargo hold tonnage, and propellant tank state forward so queueing `Fly Orbital Course → Dock at Orbital Station` dynamically unlocks `RefuelAndService`, `LoadCargo`, `UnloadCargo`, and `UndockFromFacility` (`UnlockedByShadowState = true`) for subsequent legs.
  - Wired real executors across all existing domains: `OrbitalCourseTransit` (honoring `Fastest` / `Efficient` / `Direct` profiles with default `Fastest` + auto-undock), `DockAtFacility`, `UndockFromFacility`, `RefuelAndService` (`RefuelSpacecraftFromFacility`), `LoadCargo`/`UnloadCargo` (`TransferSpacecraftCargo` updating Δv / `LocationInventory.Transfer`), `SurveyBody`, `MoveToCoordinates`, `HaulCommodity`, `SurfaceToOrbitTransfer`, `RunProductionBatch` (exact `RemainingBatches <= 1e-6` completion), and `StartResearchProject` (operational `research-lab` filtered to unlocked/unresearched techs).
  - Added standing automated missions (`SystemSurveySweep` auto-chaining unsurveyed worlds using high-Δv explorers; `OrbitalFreight` repeating 7-step orbital freighter loops; `IntermodalRelay` surface-to-orbit pipelines), 8 built-in SOP templates, Fidelity Escalation (`Discrete` ↔ `CorridorBatch 57×`), 3-slot lossless Interrupt Stack with return anchors, hysteresis conditional rules including `PropellantLowPercent`, Command Inbox approvals, Dry-Run conflict timelines, and multi-hop Causal Root-Cause Blocker Chains.
  - Extended `OperationsCatalogSnapshot` with human-readable celestial bodies (`catalog.bodies`, 39 Sol worlds with survey levels) and technologies (`catalog.technologies`), live step reordering (`ReorderQueueStep`), and spacecraft inclusion in the unified register.
- **iPhone-First Operations Command Center & Domain Consolidation (`src/Quasar.Client/src/operations/*`, `UnifiedGameApp.tsx`, `ContextualWorkspaces.tsx`, `TerrestrialOpsPanel.tsx`, `FacilityIndustryPanel.tsx`, `LogisticsPanel.tsx`):**
  - Added `Ops` to the mobile bottom navigation bar and redesigned Operations around 4 thumb-friendly primary tabs (`Active` | `Command` | `Missions` | `Plan`), compact tappable status pills, pinned Command Inbox approvals, default-ON `Hide Completed` register filtering, segmented `Ships | Vehicles | Facilities` entity selector cards, cyan `Shadow Unlocked` action cards, quantity/duration preset chips, and a slide-up mobile bottom-sheet inspector (`<= 960px`).
  - Added contextual `Orders & Ops →` / `Manage in Ops →` handoffs across System, Body, Spacecraft, Installation, Terrestrial Ops, Facility Industry, and Logistics panels.
- **iOS Safari Accidental Zoom Guard (`src/Quasar.Client/src/shell/installMobileZoomGuard.ts`, `index.css`, `planets.css`, entry `main.tsx` files):**
  - Enforced `16px` input/select/textarea font sizing on touch/mobile viewports to stop iOS Safari focus auto-zoom, locked `touch-action: none` + `overscroll-behavior: contain` on `.planet-map-frame` and map HUD overlays, applied `touch-action: manipulation` on buttons/tabs, and installed non-passive `gesturestart`/`gesturechange`/`gestureend` and multi-touch `touchmove` prevention while preserving single-finger scrolling and map pointer pan/zoom.
- **Graph Studio Accessibility Fix (`ContextualInspector.tsx`):**
  - Changed the board `Width (Nodes stay local)` and `Height (Nodes stay local)` stepper wrappers from `<label>` to `<div>` so Playwright `getByLabel(...)` uniquely resolves the `<NumericInput>` instead of matching both the `−` button and the input.
- **Design Handoff Documentation (`docs/GAMEPLAY_INVENTORY.md`, `docs/OPERATIONS_AND_ORDERS.md`, `docs/PROJECT_PLAN.md`, `docs/DECISIONS.md`, `README.md`):**
  - Authored a code-audited Gameplay Inventory separating Playable Today, Early Foundation, and Not Built Yet pillars, plus full Operations & Orders architecture documentation for upcoming cross-AI design work.
- **Tests & Verification:**
  - Expanded `OperationsAndOrdersTests.cs` (5 comprehensive simulation, HTTP, Future Shadow-State, `SystemSurveySweep`, `StartResearchProject`, `ReorderQueueStep`, and strict checkpoint round-trip tests) and merged PR #160 (`Cancel carrier orders` regression). Verified via full `scripts/Verify.ps1` and Graph Studio browser regression.

## 2026-12-13 — Graph Studio: Recursive coplanar board nesting (#163)

- **Additive V2 recursive board hierarchy (`GraphStudioModels.cs`, `GraphStudioCodec.cs`, `GraphStudioValidator.cs`, `GraphStudioStore.cs`):**
  - Added optional `ParentBoardId` to `GraphBoard` (omitted in canonical JSON when null, preserving 100% V2 compatibility with existing projects and committed fixtures).
  - Validated same-layer board ancestry (rejecting dangling, self-parenting, cross-layer, and cyclic `ParentBoardId`), exempted valid ancestor/descendant pairs from `board-overlap`, warned on `child-board-out-of-bounds`, included recursive descendant boards in `AnalyzeBoardDeletion`, and tracked `ParentBoardId` changes in semantic diffs.
- **Viewport & intuitive nested authoring (`graphCoordinates.ts`, `graphModelUtils.ts`, `GraphViewport.tsx`, `LayerNavigator.tsx`, `ContextualInspector.tsx`, `GraphStudioApp.tsx`):**
  - Added depth-sorted board rendering with subtle Z lift (no z-fighting), innermost-first board picking, 2D Board isolation including visible nested descendants, recursive visibility/lock inheritance, and subtree-preserving overlap packing.
  - Added collapsible indented board trees with one-tap **`+ Sub`**, one-tap **"Nest inside [Board]"** containment suggestions when a board sits inside another, explicit **Parent Board** / **Unnest** controls (preserving position), **"Grow to Fit Children"** helper, subtree-carrying board moves/nudges/layer reparenting, and safe subtree delete/promote flows.
  - Decluttered the Graph Studio UI, promoted nodes to recursive tree objects with auto-require, fixed numeric input snapping, added Up/Down plane markers, and added touch node move/style controls.

## 2026-12-13 — Cancel carrier orders

- **Cancel Orders** on a planetary carrier now cancels its active haul along
  with movement. It releases reserved inventory, keeps cargo already aboard,
  and makes the carrier available for another dispatch.
- The Luna logistics regression covers canceling and reversing a haul through
  the player-facing commands, plus cargo conservation when canceling in transit.

## 2026-12-13 — Graph Studio V2: Multi-board coplanar layers & three-level categorization (#161)

## 2026-12-13 — Research lab picker

- **Engineering → Tech Graph** lists operational research labs by facility name and
  selects an idle lab when the panel opens. Busy labs and technologies already in
  progress show their status, and missing prerequisites use technology names.
- The facility module is now labeled **Research Lab**. Lab availability comes
  from the current campaign, including loaded saves. An active project continues
  to occupy its lab until completion.
- The simulation regression checks lab availability through research completion
  and save restoration. The Chromium economy regression starts research from
  the picker and checks the busy lab at desktop and phone widths.

## 2026-12-13 — Real-data inner-planet contours and smooth curved contour rendering

- **Restored real-data survey contours on inner planets (`PlanetarySurveyPacks.cs`, `PlanetaryGeography.cs`):**
  - Added lossless `.bin.delta.gz` block decoding (2D residual predictor + byte-plane unpacking with SHA-256 verification of decoded bytes) alongside legacy `.bin.gz` compatibility so installed NASA/NOAA/USGS survey packs (`earth-etopo60-v1`, `mars-mola16-v1`, `mercury-messenger-v1`, `venus-magellan-v1`, and `luna-lola16-v1`) decode cleanly instead of silently returning unavailable elevations.
  - Removed synthetic inter-post fractal perturbation from `SurveyTerrain` and upgraded real DEM sampling to overshoot-free, display-independent $C^1$ separable monotone bicubic (Fritsch-Carlson PCHIP) interpolation so real elevations stay exact at every survey post and contours remain smooth without grid creases even when zoomed past DEM post resolution.
- **Smooth curved contours at every zoom level (`terrainTiles.ts`, `PlanetMap2d.tsx`, `PlanetMap3d.tsx`):**
  - Chained per-cell marching-squares segments into continuous open/closed polylines (`contourPolylines`), cleaned corner-clip micro-segments, and applied convex-hull relaxation while strictly pinning tile-boundary endpoints for seamless tile joins.
  - Upgraded 2D PixiJS contour rendering to screen-space uniform quadratic B-splines (`quadraticCurveTo` with round caps/joins) for automatic sub-pixel curve tessellation at every zoom level, and upgraded 3D Babylon.js globe contours to curvature-adaptive quadratic B-spline sampling (`sampleContourSpline`) with a raised minor-contour vertex budget.
  - Tightened coastal water masking in `contourValues` so sub-zero averaged oceanic atolls do not emit floating `0 m` rings in open ocean while normal land contours continue reaching shorelines cleanly.
- **Verification:**
  - Added unit tests for `.bin.delta.gz` decoding (9-byte and 14-byte bedrock/hydrology strides), $C^1$ monotone bicubic interpolation without overshoot, polyline chaining, curved loop smoothness, tile-seam endpoint pinning, and sub-zero atoll ocean masking.
  - Passed full `scripts/Verify.ps1` and verified Earth, Mars, Mercury, and Venus contours visually in headless Chromium across overview, medium, deep (`2 km`–`5 km` scale), and 3D globe views with zero console errors.

## 2026-12-13 — Quasar MCP token-efficiency & contract discovery upgrades

- Upgraded `Quasar.Mcp` (`v1.1.0`) to sharply reduce agent token usage and
  round-trip turns while remaining backwards-compatible with existing MCP calls:
  - Added reflection-based endpoint contract inspection (`quasar_routes` with
    `path`, `describe: true`, and `grouped: true`) in `RouteInspector.cs` so
    agents discover route/query params and POST JSON body schemas directly
    instead of reading `Quasar.Server` C# source files.
  - Added `JsonQuery.cs` extending `select` beyond strict JSON pointers with
    wildcard tabular projections (`/*/{a,b}`), equality/inequality filters
    (`[id=...]`), array slicing (`[-5:]`), `shape: true` structural outlines,
    automatic `shape` trees on `responseOmitted`, null-property omission
    (`omitNulls: true` default on reads), and configurable `maxChars` (default
    `12,000`, max `24,000`).
  - Added `quasar_brief` (`overview`, `fleet`, `economy`, `engineering`,
    `events`, `saves`) and `quasar_batch` (up to 8 GET reads in one turn), plus
    compact `saves` summaries in `quasar_status`, optional `select` on
    `quasar_start`/`quasar_resume`/`quasar_advance`, and `diff: true` +
    seeded `until` stepping on `quasar_advance`.
- Updated `.agents/skills/quasar-playtest/SKILL.md`, `docs/QUASAR_MCP.md`, and
  expanded `scripts/Test-QuasarMcp.mjs` to verify all new capabilities across
  disposable and live modes.

## 2026-12-13 — Quasar MCP for Codex and Antigravity

- Added a local stdio bridge for campaign inspection, route discovery,
  API reads and commands, campaign resume, disposable campaign creation, and
  one-shot time advancement. Disposable playtests use the regular game API
  pipeline with independent temporary campaign and Graph Studio stores.
- Added optional live gameplay through the owner's Tailscale HTTPS origin,
  a Windows installer for both clients, and the [playtest guide](QUASAR_MCP.md)
  and copyable skill.
- Standard verification exercises both campaign families through MCP, including
  a Sol course preview and commit, rejection of a stale order, and clock
  advancement. Next, capture repeatable scenarios for mechanics that need
  coverage across several game commands.

## 2026-12-12 — Graph Studio V1 Milestones 2–5: Authoring Backend, 3D/2D Babylon PWA, GitHub Publishing & Scale Verification (#153)

- **Isolated SQLite authoring backend & GitHub publisher (`src/Quasar.Server/GraphStudio/GraphStudioStore.cs`, `GraphStudioGitHubPublisher.cs`, `GraphStudioEndpoints.cs`, `Program.cs`, `TechnologyGraph.cs`):**
  - Added dedicated SQLite persistence (`%LOCALAPPDATA%\Quasar\graph-studio\studio.db`) for working drafts, optimistic concurrency tokens (`409 Conflict` on stale edits), named revisions with semantic + unified JSON diffs and non-destructive restore, and idempotent publish jobs—strictly isolated from campaign saves.
  - Built `/api/graph-studio/*` endpoints plus server-side GitHub PR publishing enforcing the `content/graphs/<slug>.graph.json` allowlist, `graph-studio/*` branch prefix, C# validation gate, stale-base conflict detection, idempotent retries, developer-review flagging, and `verify` CI status refresh without auto-merging.
  - Added safe `TechnologyCatalog.TryApplyValidatedOverride` / `ResetToBuiltIn` (plus startup auto-load for accepted modified `content/graphs/quasar-civilian-tech.graph.json`) preserving all 14 core tech IDs required by `EngineeringDesignCatalog.cs` so the owner can immediately playtest edited tech trees on desktop or iPhone over Tailscale.
- **Standalone 3D/2D Graph Studio PWA (`src/Quasar.Client/graph-studio/index.html`, `public/graph-studio-manifest.webmanifest`, `public/graph-studio-icon.svg`, `src/Quasar.Client/src/graph-studio/*`, `DeveloperToolsView.tsx`, `vite.config.ts`):**
  - Implemented unified Babylon.js 9.35.0 **3D Stack** and **Isolated 2D Orthographic Layer** rendering with GPU `ThinInstance` node/reference batching, batched `CreateLineSystem` local & arched cross-layer edges, render-on-demand loop, mathematical ray picking, capped 72-label DOM projection, and `MapGesture` touch safety.
  - Implemented full authoring tools: Project switcher/creator (Blank, Starter, 14-Tech Catalog, 3-Layer Sample, JSON Import), Layer Navigator (create/rename/duplicate/safe-delete with reassign or cascade/reorder/Z/size/color/opacity/hide/lock/isolate/saved views), Contextual Inspector (all entities, dynamic 8-type metadata editor, touch-safe explicit edge creation & shortcut reference placement, multi-select bulk edit), Schema Designer (Node/Edge/Property CRUD + impact preview), searchable/filterable Table View, Undo/Redo, Copy/Paste, Assisted Topological Layout, Validation click-to-focus, Revision Diff/Restore, Apply to Live Test Game, and GitHub PR workflow.
  - Configured standalone iPhone Home Screen PWA metadata (`apple-mobile-web-app-capable`, icon, manifest, safe-area insets) and collapsible mobile bottom-sheet panels.
- **Verification & Measured Scale Benchmarks (`GraphStudioServerTests.cs`, `test-graph-studio.mjs`, `Test-GraphStudioBrowser.ps1`, `.github/workflows/verify.yml`, `docs/GRAPH_STUDIO_VERIFICATION.md`):**
  - Passed full `scripts/Verify.ps1` (including new server/concurrency/publisher xUnit tests and Node Graph Studio tests) and `scripts/Test-GraphStudioBrowser.ps1` in real Chromium (`0` console errors, `0 px` mobile horizontal overflow at `390×844`).
  - Measured real Chromium frame times: **100 nodes / 185 edges** (`2.8 ms` build, `1.93 ms` avg frame), **1,000 nodes / 1,405 edges** (`7.9 ms` build, `2.06 ms` avg frame), **10,000 nodes / 13,215 edges** (`30.6 ms` build, `3.26 ms` avg frame). Physical **iPhone 17 Pro Safari** acceptance recorded as pending owner device verification.
- **Next step:** Merge PR once `verify` CI passes, publish & restart live private Tailscale host per explicit owner authorization, and share the `/graph-studio/` Home Screen link for physical iPhone validation.

## 2026-12-12 — Graph Studio V1 Milestone 1: Architecture, C# Graph Contracts, Validation & 14-Tech Parity (#153)

- **Architecture & decision records (`docs/GRAPH_STUDIO_ARCHITECTURE.md`, `docs/DECISIONS.md`):**
  - Documented the owner-approved hosting decision (hosted inside `Quasar.Server` at `/graph-studio/` with an isolated `studio.db` SQLite store for single-URL desktop/iPhone Tailscale access; ChatGPT Sites evaluated and declined), unified Babylon.js 3D/2D layer-cake rendering strategy, 4-layer portable JSON format (`formatVersion: 1`), security boundaries (`content/graphs/*.graph.json`, `graph-studio/*` branches), and 5-milestone PR roadmap.
- **Dependency-free C# graph model, codec & authoritative validator (`src/Quasar.Simulation/Graphs/GraphStudioModels.cs`, `GraphStudioCodec.cs`, `GraphStudioValidator.cs`):**
  - Implemented the 4-layer data model (`pack`, user-editable `schema`, semantic/descriptive `graphs[]`, and `presentation` with shortcut `references[]` and `edgeAnchors`) plus unknown-extension preservation and tombstoned IDs.
  - Built deterministic canonical JSON serialization (sorted keys/entities, undirected endpoint canonicalization, sparse default-metadata stripping, LF line endings, explicit rejection of unsupported `formatVersion`).
  - Implemented authoritative error/warning validation covering all 8 custom property value types (`text`, `integer`, `decimal`, `boolean`, `enum`, `reference`, `range`, `list`), full-graph progression DAG cycle detection across local, cross-layer, and reference-mediated paths, permitted informational cycles, scope/endpoint checks, active-publication blocking of `future-unimplemented` behavior bindings, and safe node/layer/schema impact analysis.
- **14-node technology catalog bridge & canonical fixtures (`src/Quasar.Simulation/Graphs/TechnologyCatalogGraphBridge.cs`, `content/graphs/quasar-civilian-tech.graph.json`, `content/graphs/sample-multilayer-propulsion.graph.json`):**
  - Exported all 14 existing `TechnologyCatalog` nodes losslessly (preserving stable `TechId`s, starter flags, research costs, summaries, unlock lists, and `requires` prerequisites with `Tier` preserved as data/planar layout) alongside a separate 3-layer multi-topic sample project with shortcut references and cross-layer links.
  - Implemented `CompileTechnologyCatalog` proving 100% behavioral parity with `TechnologyCatalog` and `ArePrerequisitesMet` without altering live campaign runtime or `EngineeringDesignCatalog.cs`.
- **Verification (`tests/Quasar.Simulation.Tests/GraphStudioTests.cs`):**
  - Added focused xUnit tests covering deterministic round-trip, extension preservation, unsupported version rejection, sparse default stripping, cross-layer/reference cycle rejection, permitted informational cycles, all 8 metadata types, safe deletion/schema impact analysis, publication-gate blocking of future bindings, 14-tech behavioral parity, and canonical validation of both committed fixtures under `content/graphs/`.
  - Ran `scripts/Verify.ps1` cleanly in isolated worktree `agy/graph-studio-m1-contracts`.
- **Next step:** Begin **Milestone 2 (`agy/graph-studio-m2-vertical-slice`)** — isolated SQLite `GraphStudioStore` + `/api/graph-studio/*` endpoints and standalone `/graph-studio/` Babylon.js 3D/2D layer-cake editor with live schema editing and save/reload.

## 2026-12-10 — Compact planetary workspace and survey visibility (#149)

- Moved the seeded planetary map above the workspace links. Its toolbar shows the body and classification, a 2D/3D switch, and expandable layer and contour controls. The scale displays distance and units and Reset view shares the zoom buttons' dimensions.
- Added Locate on map and Remove icons to the unit and facility roster. Locate centers the current 2D or 3D view at its current zoom without changing the selected row.
- Scoped point details, resource panels, and both map renderers to the observer's surveys. The map ranks visible deposits using survey-grade data. Local reservoir estimates require a detailed orbital survey. Omniscient mode exposes the full resource view.
- No resource generation or checkpoint schema changes. See [Planetary workspace](PLANETS.md) for the controls and survey levels.

## 2026-12-10 — Restore the Economy campaign route

- Derive the active campaign family and ID together from the route's campaign fields. The Economy workspace now mounts with its seeded clock and campaign navigation intact.
- Added `scripts/Test-EconomyBrowser.ps1` to the Verify workflow. The disposable Sol browser scenario checks real summary data, a Once advance and summary refresh, Moon and Earth Staryard inspection, navigation, and a mobile-width deep-link reload.

## 2026-12-10 — Surface Map scale bars

- Reused the System Map ruler above the zoom controls on both planetary maps.
  The 2D ruler follows the center latitude. The 3D ruler follows the near
  surface depth of the reference ellipsoid. At close zoom the bar can show metres.
- See [Planetary workspace](PLANETS.md) for the measurement conventions.

## 2026-12-07 — Economy Gameplay V1 Phase G: Multi-Scale Economy Overview, Seeded Autosave Lifecycle, Scale Benchmarks & Release Gate (#136 / #128)

- **Sparse multi-scale economy management engine & UI (`EconomySummaryQueries.cs`, `UniverseSession.Economy.cs`, `UniverseEndpoints.cs`, `EconomyOverviewPanel.tsx`, `UnifiedGameApp.tsx`, `routing.ts`, `shellApi.ts`, `shell.css`):**
  - Added `SeededCampaign.GetEconomyOverview(observerId, isOmniscient)` computing empire KPIs, commodity balance ledger (stored, net kg/day, days-of-supply, Surplus/Balanced/Deficit/Exhausted), populated body/station rollups, and severity-ranked bottleneck alerts strictly from populated in-memory structures (zero dormant system activations or catalogue builds).
  - Exposed `GET /api/universe/economy/summary` and added the responsive `/campaign/economy` workspace (`EconomyOverviewPanel`) with 1-tap `Inspect →` / `Open Body →` drill-down, accessible from desktop top navigation and the 5-tab mobile bottom bar (`Map | Economy | Engineering | Events | Menu`, updated `.mobile-bottom-nav` to `repeat(5, 1fr)`).
- **Seeded campaign dirty-only autosave & shutdown recovery (`UniverseSession.cs`, `UniverseSession.Spacecraft.cs`):**
  - Wired `UniverseSession.TryAutosaveIfDirty(AutosaveSettings, force)` and `UniverseRunner` (`ExecuteAsync` + `StopAsync`) to persist recovery checkpoints via `SqliteCampaignStore.SaveSeededRecovery` strictly when dirty and elapsed (default `300 s`) or on clean host shutdown, serialized cleanly against manual named saves.
- **Scale benchmark-driven workforce optimization & release-gate defect fixes (`SeededCampaign.Population.cs`, `SeededCampaign.Facilities.cs`, `SeededCampaign.Logistics.cs`, `SeededCampaign.Engineering.cs`, `SeededCampaign.cs`):**
  - Added a version-guarded, life-support-validated per-body workforce cache (`bodyWorkforceCache` + `bodyRadiusKmCache`), speeding up Workload 3 (`1,500 facilities`, `500,000 pop`, `200 corridors`, 10 Sol bodies, 30-day jump) from `20,808 ms` (`6,001.8 MiB`) down to **`181.8 ms`** (**114× faster**, `161.0 MiB` / **37× lower alloc**) and checkpoint restore from `1,769.8 ms` to **`353.3 ms`** (**5× faster**).
  - Fixed two real release-gate defects: (1) `SweepExtractorIntoFacilityLocked` advancing `LastUpdatedTicks` when resuming from `OutputStorageFull` (plus flushing co-located facilities before rescheduling), and (2) aligning `pendingEvents.Sort` with `MultiSystemCampaign`'s `(AtTicks, SystemId, EntityId, Kind)` canonical order across multi-body same-tick events.
- **Verification & Report (`EconomyMilestoneGateTests.cs`, `Benchmark-EconomyScale.cs`, `docs/ECONOMY_GAMEPLAY_V1_VERIFICATION.md`):**
  - Verified full Sol Industrialization E2E playthrough with zero debug commands across clean host shutdown & cold restart recovery, procedurally generated non-Sol world parity, 2,253-star dormant galaxy isolation (`0` dormant contexts/catalogues), dirty-only autosave lifecycle, and multi-body same-tick canonical event save/restore.
  - Published [Economy Gameplay V1 Verification Report](ECONOMY_GAMEPLAY_V1_VERIFICATION.md) including empirical scale benchmarks and the owner's physical iPhone 17 Pro Safari acceptance checklist.
- **Next step:** Owner review & optional physical **iPhone 17 Pro Safari** acceptance validation (and explicit owner authorization before publishing to the private Tailscale host on port `5080` or migrating any live saves).

## 2026-12-07 — Economy Gameplay V1 Phase F: Civilian Component-Up Engineering, Persistent Design Catalog & Compact Technology Graph (#137)

- **Compact 14-node technology graph & analytical research execution (`TechnologyGraph.cs`, `ProductionRecipes.cs`, `SeededCampaign.Engineering.cs`):**
  - Added a declarative 4-tier, 14-node civilian industrialization technology DAG (`TechnologyCatalog`) spanning starter surface industry, deep subterranean drilling, cryogenic fluid handling, thin-atmosphere compression, heavy cargo frames, bioregenerative life support, multi-junction photovoltaics, high-density fission cores, robotics/automation, cislunar freight architectures, high-field torch nozzles, and outer-Sol cryo rigs.
  - Added the composable `research-lab` module (included on **Lunar Base Alpha** in `SolIndustrialization`) executing analytical `ResearchProjectOrder`s on the unified min-heap (`ScheduledBoundaryDomain.ResearchOrder`) scaled by resident `Engineer` cohorts with zero per-second ticking.
- **Parametric civilian engineering engine, immutable revision catalog & live hardware impact (`EngineeringDesignCatalog.cs`, `SeededCampaign.Engineering.cs`, `EconomyResourceState.cs`):**
  - Implemented `ParametricEngineeringEvaluator` across 5 civilian component families (`ExcavationDrill`, `FluidPump`, `GasSeparator`, `CargoModule`, `PowerGenerator`) plus unified `FusionTorchDrive`, producing deterministic C# performance metrics, strict tech-prerequisite validation, exact BOMs, and contextual *"Teach While Designing"* explanations.
  - Enforced immutable design revisions (`DesignId@Revision`): editing a validated design creates Revision `N+1` without ever mutating already-manufactured/installed Revision `N` hardware across save/restore.
  - Added BOM-consuming `ManufactureComponentDesign`, live-impact `InstallManufacturedHardware` (upgrading real extractor nominal rates, facility power generation, and carrier cargo hold capacities), component-up `SaveAssemblyDesign` rollups, and `RefitSeededSpacecraftTorch` unifying Fusion Torch refits for Seeded campaigns.
- **Scoped HTTP endpoints & Parametric SVG Engineering Workspace (`UniverseSession.Engineering.cs`, `UniverseEndpoints.cs`, `CivilianEngineeringPanel.tsx`, `EngineeringWorkspace.tsx`, `UnifiedGameApp.tsx`, `shellApi.ts`):**
  - Added `/api/universe/engineering/state`, `/preview`, `/design/save`, `/assembly/save`, `/manufacture`, `/install`, `/research/start`, and `/torch/refit`.
  - Upgraded `EngineeringWorkspace` with live auto-reshaping **parametric SVG technical schematics** for all 5 civilian component families, inline teaching cards, Vehicle/Ship/Facility Assembler, interactive 4-tier Technology Graph, and preserved Fusion Torch Designer.
- **Verification (`EconomyEngineeringAndTechTests.cs`):**
  - Verified the complete `Research -> Validate -> Manufacture (real BOM) -> Install` loop on Luna (`deep-drilling` -> `2.2 m` titanium `ExcavationDrill` boosting real `Tranquillitatis Mine` output > 4× baseline), Revision 1 immutability across Revision 2 edits & checkpoint restore, `CargoModule` rover hold upgrade, `PowerGenerator` solar array upgrade, component-up `AssemblyDesign` rollup, and live Seeded Fusion Torch refit.
- **Next step:** Begin **Phase G (#136) — Multi-scale economy overview, Seeded campaign autosave lifecycle, Sol & generated-system parity, scale benchmarks & Economy Gameplay V1 gate**.

## 2026-12-07 — Economy Gameplay V1 Phase E: Population Cohorts, Workforce Allocation & Settlement Support (#135)

- **Population cohorts, environment-aware life support & non-double-booked workforce allocator (`PopulationCohorts.cs`, `IndustrialFacilities.cs`, `ProductionRecipes.cs`):**
  - Introduced `PopulationCohort` (`General`, `Technician`, `Engineer` skill tiers with `1.0× / 1.25× / 1.50×` weighted labor output), `HabitatEnvironmentMode` (`BreathableOpen` vs `PressurizedClosedLoop`), `PassengerTransferOrder`, and `SettlementSupportStatus`.
  - Added 4 composable settlement modules (`habitation-module` 40 beds, `life-support-plant`, `hydroponics-bay`, `civic-services-module` 60 services) and 2 strictly mass-conserving life-support recipes (`life-support-ice-melt`, `hydroponics-consumables`), plus `AutomationFactor`, `LifeSupportShortage`, `InsufficientHousing`, and `LowServices` bottleneck diagnostics.
  - Implemented `WorkforceAllocator`: evaluates surface atmospheres via `PlanetaryGeography` (so Earth's breathable atmosphere requires `0.0 kg/day` bottled O₂ while Luna/Mars/orbital stations continuously consume `0.85 kg/person/day` O₂ alongside recycled water and consumables), enforces `sum(LaborAllocated) <= sum(EffectiveLaborOutput)` in facility priority order across local commute basins (`<= 25 km` or road-linked), and degrades productivity gracefully when services or life support run dry while keeping transparent `SeedWorkforceCapacity` fallback on unpopulated fixtures.
- **Analytical heap integration & conserved passenger relocation (`EconomicSimulationEngine.cs`, `SeededCampaign.Population.cs`, `SeededCampaign.Facilities.cs`, `SeededCampaign.Economy.cs`, `SeededCampaign.Logistics.cs`, `EconomyResourceState.cs`):**
  - Folded habitat life-support consumption directly into `EconomicSimulationEngine.SolveFlow` / `AdvanceToTick`, waking the unified min-heap only on exact exhaustion boundaries and emitting urgent `economy-life-support-shortage` interrupts (`ShouldInterrupt: true`) with zero per-second ticking.
  - Implemented `RelocatePopulationCohort` (`ScheduledBoundaryDomain.PassengerTransfer`) conserving every resident across embarkation, transit, mid-transit checkpoint restore, and destination bed-capacity checks (`Blocked` retention without overcrowding).
  - Staffed **Lunar Base Alpha** (`36` inhabitants) and **Earth Staryard** (`32` inhabitants) with habitats, civic services, and life-support stocks inside the `SolIndustrialization` starter preset; persisted `PopulationCohorts` and `PassengerTransfers` inside Checkpoint v2.
- **Scoped HTTP endpoints & Settlement UI (`UniverseSession.Population.cs`, `UniverseEndpoints.cs`, `SettlementPopulationPanel.tsx`, `ContextualWorkspaces.tsx`, `shellApi.ts`):**
  - Added `/api/universe/economy/population`, `/population/priority`, and `/population/relocate`, plus the mobile/desktop `SettlementPopulationPanel` mounted on both planetary and orbital station workspaces.
- **Verification & 500k-population scale benchmark (`EconomyPopulationAndWorkforceTests.cs`, `Benchmark-PopulationScale.cs`):**
  - Verified non-double-booking priority reallocation, Earth (`BreathableOpen`) vs Luna (`PressurizedClosedLoop`) life-support behavior, bed-cap rejection, `LowServices` efficiency impact, `LifeSupportShortage` interrupt & recovery, and conserved mid-transit passenger relocation across save/restore.
  - Release benchmark (`Benchmark-PopulationScale.cs`): **50 settlements / 150 cohorts / 500,000 inhabitants** over a **30-day jump** (including 50 causal life-support events on day 23.5) completed in **`35.74 ms`** (`7.0 MiB` transient alloc, **`207.5 KiB`** checkpoint size).
- **Next step:** Begin **Phase F (#137) — Civilian component-up engineering, persistent design catalog and compact technology graph**.

## 2026-12-07 — Economy Gameplay V1 Phase D2: Multi-Domain Logistics (Sea, Air, Space), Terminals & Automated Corridor Services (#134)

- **Multi-domain civilian carriers & Tsiolkovsky cargo Δv coupling (`SystemLab.Planetary.cs`, `PlanetaryOperations.cs`, `PlanetarySurfacePlacement.cs`, `SpacecraftPropulsion.cs`, `SystemFlightOperations.cs`, `LogisticsContracts.cs`):**
  - Added `PlanetaryEntityKind.CargoShip` (`500 t / 600 m³` @ `150 kg/s` operating across Water, Brine, Methane, and Ethane seas including Earth & Titan) and `PlanetaryEntityKind.CargoAircraft` (`25 t / 55 m³` @ `20 kg/s` certified for dense and thin atmospheres including Earth, Titan, and Mars), plus `freighter` (200 t cargo hold) and `shuttle` (35 t cargo hold) orbital spacecraft classes.
  - Added optional backward-compatible `CargoMassKg` to `SpacecraftPropulsion` so loaded orbital cargo directly increases `DryMassKg` and reduces Tsiolkovsky Δv and initial acceleration across burns and trajectory plans.
- **Intermodal terminals, explicit surface-to-orbit transfers & continuous infrastructure (`ProductionRecipes.cs`, `SpaceportTransfer.cs`, `SeededCampaign.Logistics.cs`, `SeededCampaign.Logistics.MultiDomain.cs`, `EconomyResourceState.cs`):**
  - Added 4 composable terminal modules (`seaport-terminal`, `airfield-terminal`, `spaceport-pad`, `orbital-dock`) enforced during maritime, aerial, spaceport, and orbital docking transfers (missing terminals transition cleanly to `Blocked` while retaining cargo).
  - Implemented `SpaceportTransferModel` (analytic gravity-loss + atmospheric drag Δv curve, Tsiolkovsky `refined-propellant` consumption from facility tanks, realistic flight duration, and atomic conservation across mid-flight save/restore).
  - Implemented orbital freighter docking (`DockSpacecraftAtFacility` / `UndockSpacecraft`), Δv-coupled cargo loading/unloading (`TransferSpacecraftCargo`), and real facility-tank refueling (`RefuelSpacecraftFromFacility`).
  - Extended `InfrastructureLinkKind` with analytical `Pipeline` (`20 kg/s` liquids/gases/cryo) and `Conveyor` (`30 kg/s` bulk solids) waking on the unified min-heap only on exhaustion/fill boundaries.
  - Added automated demand-driven `ResupplyPolicy` pull rules and opt-in analytical `ScheduledCorridorService` batch fleets; enriched `SolIndustrialization` with `station-staryard` orbital dock + `Cislunar Clipper` freighter + Lunar Base Alpha `spaceport-pad`.
- **Scoped HTTP endpoints & multi-domain UI (`UniverseSession.Logistics.cs`, `UniverseEndpoints.cs`, `LogisticsPanel.tsx`, `planetary.ts`, `PlanetMap2d.tsx`, `PlanetMap3d.tsx`, `ContextualWorkspaces.tsx`, `shellApi.ts`):**
  - Added endpoints for pipelines/conveyors, surface-to-orbit estimates & launches, orbital dock cargo/refuel, resupply policies, and scheduled corridor services.
  - Added distinct 2D/3D markers for `cargoShip` and `cargoAircraft` and upgraded `LogisticsPanel` with Carriers, Links, Automation, and Spaceport/Orbit tabs (mounted on both planetary and orbital station workspaces).
- **Verification & A/B scale benchmark (`EconomyMultiDomainLogisticsTests.cs`, `Benchmark-LogisticsScale.cs`):**
  - Verified Titan cryogenic methane `CargoShip` + `SeaportTerminal` enforcement, Mars thin-atmosphere `CargoAircraft` + `AirfieldTerminal` enforcement, `Pipeline`/`Conveyor` StorageForm gating & conservation, Luna -> Earth Staryard shuttle ascent + mid-flight checkpoint restore, orbital freighter Δv drop + real tank refueling, automated `ResupplyPolicy`, and `ScheduledCorridorService` parity.
  - Release A/B benchmark (`Benchmark-LogisticsScale.cs`, 30-day jump):
    - **[A] 100 individual looping rovers:** `1,874.5 ms` | `300 trips` | `4,500.0 t` delivered | `100` A* searches | `857.8 MiB` alloc | `300` events.
    - **[B] 10 `ScheduledCorridorService`s (100-vehicle fleet) + 50 `Pipeline`/`Conveyor` links:** `32.6 ms` (**57.5× faster**) | `300 trips` | `4,500.0 t` + `1,200.0 t` pipes/conveyors | `0` A* searches | `61.79 MiB` alloc (**13.9× lower**) | `0` routine noise events.
- **Next step:** Begin **Phase E (#135) — Population cohorts, workforce allocation and settlement support**.

## 2026-12-07 — Economy Gameplay V1 Phase D1: Core Terrestrial Cargo Logistics, Minimum Infrastructure & First Playable Luna Loop (#133 — Gate 1)

- **Shared domain-agnostic logistics & `CargoRover` archetype (`LogisticsContracts.cs`, `SystemLab.Planetary.cs`, `PlanetaryOperations.cs`, `PlanetarySurfacePlacement.cs`, `EconomyResourceState.cs`):**
  - Introduced `TransportDomain`, `TransportOrder`, `CargoHoldSpec` (`15 t / 24 m³` multi-form hold at `10 kg/s` loading/unloading), and `InfrastructureLink` (`GradedRoad` `1.35×` corridor speed bonus and `PowerConduit` `500 kW` local grid sharing up to `25 km`).
  - Added `PlanetaryEntityKind.CargoRover` with `PlanetaryMobilityProfile.CargoRoverDefault`, optional conserved `LocationInventory? CargoHold` on `ScopedPlanetaryEntityRecord`, and non-interrupting default arrival notifications (`InterruptOnArrival = false`, `InterruptOnObstruction = true`) so autonomous logistics fleets loop smoothly across multi-day advances.
- **Conserved loading/transit/unloading/repeat engine & local power grid (`SeededCampaign.Logistics.cs`, `SeededCampaign.Facilities.cs`, `SeededCampaign.Economy.cs`, `SeededCampaign.cs`, `EconomicSimulationEngine.cs`):**
  - Implemented the atomic `Reserve -> Load -> Route -> Arrive -> Unload -> Release` state machine inside the unified min-heap (`ScheduledBoundaryDomain.TransportOrder`), reusing validated Auto A* route waypoints across repeat legs (`0` redundant A* searches on repeat trips), retaining cargo safely in `CargoHold` when destination storage is full or orders are cancelled, and automatically pulling delivered construction materials into waiting `ConstructionQueue` projects.
  - Added cycle-safe `PowerConduit` surplus-power sharing into `EconomicSimulationEngine.SolveFlow` and persisted `TransportOrders` + `InfrastructureLinks` inside `SeededCampaignCheckpoint` v2 (`state_format = 1002`).
- **Selectable `Sol Industrialization (Luna Bootstrap)` starter preset & UI (`UniverseSession.cs`, `UniverseSession.Logistics.cs`, `UniverseEndpoints.cs`, `MainMenu.tsx`, `planetary.ts`, `PlanetMap2d.tsx`, `PlanetMap3d.tsx`, `LogisticsPanel.tsx`, `ContextualWorkspaces.tsx`, `shellApi.ts`):**
  - Added `sol-industrialization` preset initializing **Lunar Base Alpha** (600 kW reactor, warehouse, ore smelter, sintering kiln, parts fabricator, construction bay, finite starter supplies), **Tranquillitatis Mine** (active ilmenite extractor on `moon-moon-dep-001`), a starter `PowerConduit` + `GradedRoad` corridor, and **Rover-1 Hauler** with zero debug commands required.
  - Added `/api/universe/economy/logistics`, `/logistics/haul`, `/logistics/cancel`, and `/infrastructure/build`, distinct 2D/3D civilian hauler markers, and the mobile/desktop `LogisticsPanel`.
- **Verification & Gate 1 benchmark (`EconomyLunaPlayableLoopTests.cs`, `Benchmark-TerrestrialLogistics.cs`):**
  - Verified the full zero-debug-spawn **First Playable Luna Industrial Loop** end-to-end over HTTP (bootstrap -> extract ilmenite -> repeat haul via `CargoRover` -> smelt `titanium-alloy` + `steel-alloy` + `oxygen` -> fabricate `structural-frames` -> expand Lunar Base Alpha with a constructed `solar-power-array`), plus anti-double-allocation, safe cancel retention, mid-transit SQLite restore conservation, and `PowerConduit` sharing.
  - Release benchmark (`Benchmark-TerrestrialLogistics.cs`, 7-day Lunar continuous repeat hauling): `20` haulers -> `1,782` trips / `237.1 t` delivered in `2,385.6 ms` with exactly `20` Auto A* searches; `50` haulers -> `4,541` trips / `237.7 t` delivered in `3,335.4 ms` with exactly `50` Auto A* searches (`0` redundant repeat A* calls — establishing the empirical baseline for Phase D2's `ScheduledCorridorService` A/B comparison).
- **Next step:** Begin **Phase D2 (#134) — Multi-domain logistics (sea, air, space), terminals and automated corridor services**.

## 2026-12-07 — Economy Gameplay V1 Phase C: Composable Facilities, Recipes, Inventories & Unified Min-Heap Scheduler (#132)

- **Atomic physical inventory ledger & composable industrial facilities (`InventoryLedger.cs`, `IndustrialFacilities.cs`, `ProductionRecipes.cs`):**
  - Added immutable `LocationInventory` enforcing typed `StorageForm` mass (`kg`) and volume (`m³`) pools (`BulkSolid`, `LiquidTank`, `PressurizedGas`, `CryoTank`, `CratedParts`, `EngineeredUnit`), `AvailableKg` vs. `ReservedKg` reservations, atomic transfers, and all-or-nothing multi-commodity deltas.
  - Separated `EconomicFacility` (shared across `Surface`, `Subterranean`, and `Orbital` environments including `station-oneill` and `station-staryard`), `InstalledFacilityModule` (`8` composable `FacilityModuleBlueprint` entries), `ProductionRecipe` (`15` strictly mass-conserving V1 recipes where `TotalInputMassKg == TotalOutputMassKg + TailingsKg`), `ProductionOrder`, and material-/work-rate-limited `ConstructionProject` queues.
- **Steady-state analytical production solver & unified generation-stamped min-heap scheduler (`EconomicSimulationEngine.cs`, `SeededCampaign.Facilities.cs`, `SeededCampaign.cs`, `SeededCampaign.Economy.cs`, `EconomyResourceState.cs`):**
  - Implemented `EconomicSimulationEngine.SolveFlow` with priority-ordered capability/power/labor contention, steady-state chained producer-consumer flow resolution (zero step chatter on multi-tier chains), automatic construction material pulling, exact causal boundary calculation (`OutputStorageFull`, `InsufficientInput`, `OrderCompleted`, `ConstructionComplete`), and pure read-only `SampleAt` UI projection.
  - Replaced `SeededCampaign.AdvanceTo`'s `guard++ < 512` cap and linear entity scan with a generation-stamped `PriorityQueue` coordinating `PlanetaryEntity`, `SurveyOrder`, `ExtractionSite`, and `EconomicFacility` deadlines in canonical deterministic order (`O(1)` fast path for dormant/idle states), bridging co-located Phase B extractor output directly into `EconomicFacility.Inventory` and persisting `Facilities` inside `SeededCampaignCheckpoint` v2 (`state_format = 1002`).
- **Scoped HTTP endpoints & mobile/desktop Facility Industry Workspace (`UniverseSession.Economy.cs`, `UniverseEndpoints.cs`, `FacilityIndustryPanel.tsx`, `ContextualWorkspaces.tsx`, `shellApi.ts`):**
  - Added `/api/universe/economy/catalog`, `/facilities`, `/facilities/initialize`, `/facilities/module/queue`, `/facilities/order/set`, `/facilities/order/remove`, and `/facilities/inventory/transfer`.
  - Replaced the read-only orbital station placeholder and extended planetary workspaces with the shared `FacilityIndustryPanel` (Overview & Bottlenecks, typed Inventory & Storage pools, Production Orders, and Construction Queue).
- **Verification & scale benchmark (`EconomyFacilitiesAndSchedulerTests.cs`, `Benchmark-EconomyScheduler.cs`):**
  - Added 4 end-to-end simulation & HTTP tests proving recipe mass conservation, typed mass/volume & reservation enforcement, capability gating, priority power contention, material-gated construction, `1-hour × 120` vs. `1 × 5-day` vs. mid-batch/mid-construction SQLite restart equivalence, orbital `station-oneill` binding, and Lunar extractor-to-smelter HTTP integration.
  - Release benchmark (`Benchmark-EconomyScheduler.cs` across 150–300 dormant systems):
    - `10` facilities (`1` body, `26.5 KiB` checkpoint): `1h = 0.01 ms`, `1d = 0.00 ms`, `30d = 13.82 ms` (`20` events, `0.00E+000 kg` equivalence diff).
    - `100` facilities (`5` bodies, `253.0 KiB` checkpoint): `1s/1h/1d = 0.01 ms`, `30d = 25.64 ms` (`200` events, `0.00E+000 kg` diff).
    - `1,000` facilities (`20` bodies, `2,520.7 KiB` checkpoint): `1s/1h/1d = 0.03 ms` (`0.5 KiB` alloc), `30d = 196.83 ms` (`2,000` events, `0.00E+000 kg` diff).
- **Next step:** Begin **Phase D1 (#133) — Core terrestrial cargo logistics, minimum infrastructure and first playable Luna industrial loop (Gate 1)**.

## 2026-12-07 — Economy Gameplay V1 Phase B: Resource Geography, Survey Knowledge, Overlays & Extraction (#131)

- **Unified V1 commodity catalog & bounded finite deposits (`PlanetaryGeology.cs`, `EconomyMaterials.cs`, `PlanetaryResourceCatalog.cs`, `PlanetaryBackbone.cs`):**
  - Extended `PlanetaryMaterialPhase` with `Gas` and introduced `EconomyMaterials` (25 canonical commodities across Raw Solids, Raw Liquids, Raw Gases, Refined Materials, and Standardized Parts with `StorageForm` and density).
  - Created `PlanetaryResourceCatalog` generating deterministic, bounded finite `ResourceDeposit` footprints (`DepositId`, center, radius, top/bottom depth, grade, finite `InitialReserveKg`, `RequiresSubterranean`) indexed in a per-body `10° × 10°` spatial grid with a bounded 64-body LRU cache, plus `EnvironmentalReservoir` evaluation for collisional atmospheric gas collection and surface/coastal liquid pumping.
  - Enforced geological realism guards (crude `hydrocarbons` restricted exclusively to Earth and temperate wet terrestrial worlds; polar cold-trap `water-ice` on Luna/Mercury/Mars; cryogenic `liquid-methane` seas and N₂/CH₄ atmosphere on Titan; H₂/He at 1-bar on gas giants; zero atmospheric gas reservoirs in vacuum) and wired `BackboneGeologyProvider` to emit canonical finite occurrences.
- **Observer-scoped survey progression, three-phase analytical extraction & Checkpoint v2 (`EconomyResourceState.cs`, `ExtractionEngine.cs`, `SeededCampaign.cs`, `SeededCampaign.Economy.cs`, `SqliteCampaignStore.Seeded.cs`):**
  - Added sparse `ObserverResourceSurveyState` (`None` -> `OrbitalCoarse` -> `OrbitalDetailed` + per-deposit `Prospected`), timed causal survey orders (`OrbitalCoarseScan` 6h, `OrbitalDetailedScan` 24h, `SurfaceProspect` 4h), sparse `DepositDepletionRecord` (0 bytes for untouched deposits), and default `civ-sol` starting baseline (Earth `OrbitalDetailed`, Luna `OrbitalCoarse` + 2 prospected starter sites, outer Sol `None`).
  - Implemented `ExtractionEngine` supporting `SolidExcavation`, `LiquidPumping`, and `GasCollection` with site/phase/subterranean-depth/survey validation, strict mass conservation, analytical rate integration, and exact causal stop ticks (`OutputStorageFull`, `DepositDepleted`) integrated into `SeededCampaign.AdvanceTo` with zero per-second ticking.
  - Evolved `SeededCampaignCheckpoint` from v1 (`state_format = 1001`) to v2 (`state_format = 1002`) with automatic backward-compatible v1 -> v2 restore and zero SQLite schema changes.
- **Anti-leak economic overlays, server endpoints & client workspace (`PlanetaryLocalGeography.cs`, `PlanetaryGeographyEndpoints.cs`, `UniverseSession.cs`, `UniverseSession.Economy.cs`, `UniverseEndpoints.cs`, `terrainTiles.ts`, `PlanetGeographyInspector.tsx`, `ResourceEconomyPanel.tsx`, `ContextualWorkspaces.tsx`, `shellApi.ts`, `universeApi.ts`):**
  - Projected `/api/universe/system/geography/point`, `/tiles`, and `/economy/resources` through `ResourceOverlayProjection` before serialization and partitioned tile caches by `surveyRevision` + `bodyLevel` so unsurveyed deposits never leak across observers or survey states.
  - Added `/api/universe/economy/materials`, `/economy/resources`, `/economy/survey/start`, and `/economy/extractor/configure`.
  - Extended 2D/3D planetary maps with 4 survey-gated economic layers (`resource-abundance`, `resource-depth`, `survey-confidence`, `site-suitability`) and added the mobile/desktop `ResourceEconomyPanel` for orbital scans, point prospecting, deposit inspection, and facility extractor configuration.
- **Verification & benchmark (`EconomyResourcesAndExtractionTests.cs`, `Benchmark-PlanetaryResources.cs`):**
  - Added 5 end-to-end simulation & HTTP tests covering deterministic parallel deposit generation, geological realism guards, omniscient vs. civilization anti-leak & tile cache isolation across timed survey completion, three-phase extraction + subterranean depth rejection + analytical equivalence + conservation, and SQLite v1 -> v2 upgrade + v2 round-trip.
  - Release benchmark (`Benchmark-PlanetaryResources.cs`): 10,000 spatial deposit lookups in `0.33–0.35 ms` warm (`16.36 ms` JIT warmup on Luna); 64 economic overlay tiles across Luna, Earth, Titan, and a generated wet world in `9.42–11.84 ms` median, using `7,239.5 KiB` (`~7.07 MiB`) of the `16.0 MiB` tile cache budget (`0` evictions).
- **Next step:** Begin **Phase C (#132) — Composable facilities, recipes, physical inventories and analytical scheduler**.

## 2026-12-07 — Economy Gameplay V1 Phase A: Sol Surface Parity & Unified Planetary Contracts (#130)

- **Sol physical & descriptor parity (`PlanetaryModels.cs`, `PlanetaryCoordinates.cs`, `SolBodyDescriptorCatalog.cs`, `SystemCatalogueBuilder.cs`):**
  - Added optional `MappingEquatorialRadiusKm` (`GeodeticEquatorialRadiusKm`) on `BodyReferenceShape` so slightly triaxial bodies (`moon-titan`, `moon-io`, `moon-europa`, `moon-enceladus`, `moon-rhea`, `moon-miranda`, `moon-ariel`, `asteroid-vesta`, `asteroid-pallas`) gain an IAU-style mean-ellipsoid geodetic mapping datum while preserving their exact measured triaxial radii for physical inspection and volume/density calculations.
  - Added `SolBodyDescriptorCatalog` classifying all 40 modeled Sol bodies into explicit `SolSurfaceParityTier` values (`4` survey-pack-eligible inner planets, `22` solid moons/dwarf planets/major asteroids including Luna & Titan, `4` 1-bar giant planets, `7` `SmallBodyAnchor` irregular micro-bodies, and `3` non-surface entries) and populating 30 `PlanetaryGenerationDescriptor` entries in `SystemCatalogueBuilder.Build(AuthoredSol)` with zero ephemeris drift and zero changes to Legacy `SolarSystem.CreateCatalogue()`.
- **Unified Sol + Generated geography registry (`PlanetaryBackbone.cs`, `SeededCampaign.cs`):**
  - Added `CompositeSolEnvironmentRegistry` and wired `SeededCampaign.InspectBodyGeography` to preserve exact `SurveyDerived` scientific survey packs when installed while activating provenance-tagged `PlanetaryBackbone` v2 (`6×64²`) fallback terrain (paired with authored Sol atmospheres) when packs are absent, plus full `PlanetaryBackbone` v2 terrain/hydrology/geology/atmosphere on Luna, Titan (cryogenic Methane seas + 1.47 bar N₂/CH₄ atmosphere), Europa, Io, Ganymede, Callisto, Enceladus, Ceres, Pluto, and other solid Sol bodies.
  - Upgraded `GeneratedAtmosphereProvider` to compute mole-fraction-weighted molar mass from `AtmosphereComposition` for realistic Titan/Pluto/Triton and generated-world atmospheric densities.
- **Server, Client provenance & controls fix (`UniverseSession.cs`, `UniverseSession.Planetary.cs`, `ContextualWorkspaces.tsx`, `TerrestrialOpsPanel.tsx`, `shellApi.ts`, `planetGeography.ts`, `universeApi.ts`):**
  - Exposed `SurfaceParityTier` on `ScopedBodyDefinitionView` and `status` on client `GeographyMetadata`.
  - Prevented static photographic Earth/Mars textures from draping over deterministic fallback terrain so coastlines stay 1:1 aligned when offline survey packs are absent; displayed explicit provenance notices and truthful `SmallBodyAnchor` / pressure-level / non-surface status text in Celestial Body Workspace.
  - Fixed the audited mid-course control mismatch (`TerrestrialOpsPanel.tsx` / `shellApi.ts` `'controls'` -> `'update'`, with backward-compatible `'controls'` alias in `UniverseSession.Planetary.cs`).
- **Verification & Sol parity benchmark (`SolSurfaceParityTests.cs`, `Benchmark-PlanetaryBackbone.cs`):**
  - Added 6 focused tests covering the 40-body Sol matrix, Luna vs. generated `AirlessRocky` geography/placement/Auto-A* routing/checkpoint parity, Titan triaxial preservation + cryogenic Methane sea `NavalShip` & `AtmosphericCraft` flight, installed `TestMarsPack` `SurveyDerived` preservation vs. honest missing-pack fallback, Jupiter 1-bar high-lift flight & `SmallBodyAnchor` rejection, and HTTP tile/placement/mid-course control aliases.
  - Release-mode `CubedSphere res=64` (24,576 cells, `576.2 KiB` retained, `0.0` pole/seam error, acyclic drainage): `sol-luna` `25.96 ms` build / `6.92 ms` 4k samples; `sol-titan` `29.46 ms` / `10.23 ms` (`Methane`); `sol-europa` `24.19 ms` / `6.59 ms`; `sol-earth-fb` `30.37 ms` / `8.02 ms`.
- **Next step:** Begin **Phase B (#131) — Resource geography, survey knowledge, overlays and extraction**.

## 2026-12-06 — Economy Gameplay V1 Technical Audit & Implementation Plan (Issue #128)

- **Comprehensive codebase, persistence, UI, and design-record audit (`origin/main` @ `224fc1f`):**
  - Audited all 40 modeled Sol bodies + 2 belts across `SolarSystem*.cs`, `SystemCatalogueBuilder.cs`, `PlanetaryEnvironmentProviders.cs`, `PlanetaryBackbone.cs`, `PlanetaryGeology.cs`, `PlanetarySurfacePlacement.cs`, `PlanetaryOperationsEngine.cs`, `SeededCampaign.cs`, `SqliteCampaignStore*.cs`, `UniverseSession*.cs`, and `src/Quasar.Client/`.
  - Confirmed live read of the owner's shared *Quasar — Game Design Record* (last reconciled 5 December 2026; Tab 2 placeholder empty; no edits made) and reconciled open issues (`#67`, `#69`, `#105`, `#41`, closed `#124`) and open doc PRs (`#117`, `#55`).
  - Documented concrete code gaps to address during implementation: Sol's empty `Descriptors` map and `AuthoredPlanetaryEnvironmentRegistry` 8-planet limit, missing-pack fallback unavailability on Earth/Mars/Mercury/Venus, triaxial `SupportsGeodeticCoordinates()` hard-block on Titan/Europa/Io/Enceladus, null reserve mass/radius in `BackboneGeologyProvider`, `SeededCampaign.AdvanceTo` `guard < 512` cap and linear entity scan, `UniverseSession` lacking `CampaignLifecycle` autosave/shutdown parity, `TorchDesigner` Legacy-only UI wiring, and the `TerrestrialOpsPanel` `'controls'` vs `'update'` command mismatch.
- **Durable plan & tracking (`docs/ECONOMY_GAMEPLAY_V1_PLAN.md`, `docs/DECISIONS.md`, `docs/PROJECT_PLAN.md`):**
  - Authored an 8-phase dependency-ordered technical implementation plan (**A, B, C, D1 [First Playable Luna Loop Gate], D2, E, F, G**) covering all 10 required dimensions per phase, a unified heap-indexed analytical economy scheduler, atomic mass-conserving inventory ledger, benchmark matrix, risk register, and explicit owner decision gates.
  - Recorded proposals separately from approvals in `docs/DECISIONS.md` and indexed the milestone in `docs/PROJECT_PLAN.md`.
- **Next step:** Owner review and approval of the material design/architecture decisions in `docs/ECONOMY_GAMEPLAY_V1_PLAN.md` §8 before beginning **Phase A — Sol surface parity**.

## 2026-12-06 — Global Deployed-Forces Object Hierarchy & 2D/3D Galactic/System Asset Icons

- **Sparse campaign asset directory & galaxy counts (`SeededCampaign.cs`, `UniverseSession.cs`, `UniverseSession.Planetary.cs`, `UniverseEndpoints.cs`):**
  - Added `GET /api/universe/assets` returning observer-scoped deployed starships and terrestrial forces across the entire campaign grouped by `System -> Ships & Bodies -> Units/Facilities` without activating or materializing unpopulated systems.
  - Added O(1) `SpacecraftCount` and `TerrestrialCount` to `GalaxySystemView` so galaxy queries report asset presence immediately without loading dormant catalogues.
- **Global asset finder in Object Navigator (`ObjectNavigator.tsx`, `UnifiedGameApp.tsx`, `shellApi.ts`):**
  - Added a collapsible **Deployed Forces** hierarchy at the top of `ObjectNavigator` (searchable across all systems, bodies, ships, and surface units from anywhere in the galaxy; tapping a surface unit opens its parent planet workspace with that unit selected, tapping a system or ship jumps straight to it), plus an **Assets** filter chip, **Sort: Assets** option, and inline `▲`/`◆` asset badges on Star System rows.
- **2D PixiJS & 3D Babylon.js Galactic and System presence badges (`MultiscaleMap2d.tsx`, `MultiscaleMap3d.tsx`, `mapDataTypes.ts`, `multiscaleMap.css`):**
  - Rendered emerald ship chevron (`▲`) and amber surface diamond (`◆`) presence badges next to populated star systems on 2D/3D Galactic maps (with boosted priority and visible count cues even when zoomed far out) and amber surface diamond (`◆`) badges next to planets/moons hosting terrestrial units in 2D/3D System view without ever leaking surface coordinates or individual surface markers onto space maps.

## 2026-12-06 — Simulation Clock Controls in Celestial Body & Details Workspace

- **Mobile & desktop time controls in Details views (`UnifiedGameApp.tsx`, `shell.css`):**
  - Enabled the full `SimulationClock` control bar (step duration, `Once` / `Continuous` / `Real time`, `Start` / `Stop`, and live interrupt notices) on `campaign-details` routes (including the Celestial Body Workspace) for both Seeded and Legacy campaigns so players on mobile and desktop can advance time and watch terrestrial units move live on the 2D/3D planetary surface map without leaving the planet workspace.

## 2026-12-06 — Terrestrial Operations V1 (Issue #124)

- **Authoritative terrestrial operations & world-agnostic mobility (`PlanetaryOperations.cs`, `PlanetaryEnvironmentalMobility.cs`, `PlanetaryRouting.cs`, `PlanetaryOperationsEngine.cs`, `PlanetarySurfacePlacement.cs`, `SeededCampaign.cs`):**
  - Added data-driven `PlanetaryMobilityProfile`, `PlanetaryNotificationPreferences`, `PlanetaryWaypoint`, `PlanetaryRoutePlan`, `PlanetaryActiveRoute`, `PlanetaryDirectOrder`, `PlanetaryVerticalTransition`, and `AtmosphericCraft` archetype with three bundled airframe presets (`Fixed-Wing Aircraft`, `VTOL / Rotary Craft`, `Thin-Atmosphere High-Lift`) alongside `TankCompany` (aggregate quantity 14), `NavalShip`, `Submarine`, `SurfaceFacility`, and `SubterraneanFacility`.
  - Implemented deterministic, world-agnostic environmental mobility derived directly from body geography, hydrology, biome, atmosphere, and gravity providers: ground biome/slope/gravity/river rules; surface naval fluid-density buoyancy draft and fluid drag across `water`/`brine`/`methane`/`ethane`; submarine hydrostatic crush depth and seabed clearance; atmospheric density-gravity stall speed, dynamic ceiling, AGL floor, vacuum rejection, and pressure-level gas-giant flight.
  - Built geodesic routing (`PlanetaryGeodesics`, pole & ±180° antimeridian invariant): bounded tangent-frame spherical A\* (`3,500`-node cap + string-pulling) for `Auto` mode, strict barrier validation without silent detouring for `Manual` mode, and 6-hour / 1,800 km binary-search direct-heading obstacle lookahead preventing barrier tunneling across large time jumps.
  - Integrated closed-form piecewise kinematics and causal terrestrial event boundaries (`terrestrial-arrival`, `terrestrial-waypoint`, `terrestrial-obstruction`, `terrestrial-vertical-complete`) into `SeededCampaign.AdvanceTo`, incrementally synchronizing per-body `PlanetarySpatialTree` indexes and persisting sparse, backward-compatible checkpoints.
- **Scoped server API & observer authority (`UniverseSession.Planetary.cs`, `UniverseSession.Spacecraft.cs`, `UniverseSession.cs`, `UniverseEndpoints.cs`):**
  - Added `/api/universe/system/planetary/summary`, `/configure`, `/route/preview`, and `/order`, extended `/validate`, `/place`, and `/reposition`, and attached observer-gated `TerrestrialSummary` to body and system definitions without leaking any terrestrial markers or coordinates into `/api/universe/system/snapshot`.
- **CMO-inspired client controls, 2D/3D surface symbology, object tree & info cards (`TerrestrialOpsPanel.tsx`, `terrestrialMapGeometry.ts`, `PlanetMap2d.tsx`, `PlanetMap3d.tsx`, `ContextualWorkspaces.tsx`, `ObjectNavigator.tsx`, `UniversalInspector.tsx`, `UnifiedGameApp.tsx`, `planets.css`):**
  - Added desktop (`F2`/`F3` shortcuts) and touch-friendly operational controls inside Celestial Body Workspace: live KPI & environmental modifier readouts, Direct Control (speed presets/exact input, heading slider, depth/altitude control, mid-course speed/vertical updates, Hold/Loiter/Cancel), Course Plotting (`Auto` vs `Manual`, map-tap waypoints, per-waypoint speed/vertical overrides, live validated preview), per-unit interrupt toggles, and a collapsible Developer Unit & Facility Creation drawer with airframe presets and custom mobility overrides.
  - Upgraded 2D PixiJS and 3D Babylon.js planetary views with domain symbology, live heading vectors, pooled DOM unit tags, committed routes, and dashed/color-coded draft previews (user vs generated waypoints, invalid leg highlights, blocking markers).
  - Nested terrestrial entities under their parent bodies in `ObjectNavigator` (opening the parent body workspace with that entity pre-selected) and added observer-scoped terrestrial presence summaries (`Unsurveyed` vs `None` vs counts) to Planet and System inspector cards.
- **Tests, benchmark & docs (`TerrestrialOperationsTests.cs`, `TerrestrialOperationsHttpTests.cs`, `TerrestrialWorkloadBenchmarkTests.cs`, `map-coordinates.test.mjs`, `docs/TERRESTRIAL_OPERATIONS.md`):**
  - Verified world-agnostic mobility (wet terrestrial, Sol Mars thin atmosphere, Sol Mercury vacuum, Titan-like cryogenic methane sea), strict Manual vs Auto A\* routing, antimeridian/polar geodesics, zero-tunneling obstacle lookahead, large-jump vs small-step causality + checkpoint round-trip, legacy record compatibility, HTTP revision/observer/snapshot isolation, and client antimeridian/tag geometry.
  - Multi-body workload benchmark (`300` moving units across `3` wet worlds): `24 × 15-min` advances (`6 h` total) + spatial tree sync in `444.86 ms` (`18.54 ms/step`), `9` bounded Auto A\* routes in `3.61 ms` (`0.40 ms/route`), `300` sparse system summaries in `14.51 ms`.

## 2026-12-06 — Procedural Planetary Surface Fidelity v2 & Hybrid Ever-Scaling Vector Rendering

- **Authoritative v2 procedural surface engine (`PlanetaryBackbone.cs`, `PlanetaryLocalGeography.cs`, `PlanetaryGeography.cs`, `PlanetaryEnvironmentProviders.cs`, `SeededCampaign.cs`, `PlanetaryGeographyEndpoints.cs`):**
  - Bumped `planetary-environment` to **v2** (retaining restore compatibility with v1 manifests so existing local saves upgrade smoothly) and raised default cubed-sphere backbone resolution to **`6 × 64²` (24,576 cells, 576.2 KiB/planet)** using the globally shared immutable `PlanetaryGridTopology`.
  - Replaced plain 3-octave value noise with zero-allocation C²-continuous 3D quintic Perlin gradient noise, two-scale 3D spherical domain warping (producing natural peninsulas, bays, fjords, and island arcs/archipelagos), tectonic cordillera belts, and a fast 2×2×2 lattice Voronoi multi-scale impact crater field for airless, dry, and frozen worlds (`0.0` pole error, `0.0` antimeridian seam error, and strict cross-LOD `HydroClass` invariance).
  - Eliminated coarse cubed-sphere water/ice/geology square artifacts: inland lakes (`InlandLiquid`) smooth against continuous basin spill elevations, polar/sea ice uses continuous climate+elevation fields, geology/resource provinces use continuous domain-warped fields, and rivers no longer flood entire backbone cells.
  - Fixed `ExtractMappedRivers` / added `ExtractMappedRiverFeatures` to clip Strahler multi-order (`1..5`) Chaikin-smoothed, continuously meandering river polylines (with 6-step binary-search coastline mouth snapping and authoritative `RiverWidthsKm`) via Liang–Barsky into tile-normalized `[0..1, 0..1]` coordinates, backed by an O(1) CSR cell-to-segment spatial index for gentle river valley incision (`>85%` of cells skip with zero loop work) and an 8-neighbor `FlagNearLake` fast path eliminating squared lake corners.
- **2D PixiJS hybrid ever-scaling vector renderer (`terrainTiles.ts`, `planetGeography.ts`, `PlanetMap2d.tsx`, `planets.css`):**
  - Decoupled clean raster terrain underlays (`128 × 128` 4× sub-cell bilinear shoreline/ice/hillshade rendering = 64 KiB VRAM/tile, 4× smaller GPU footprint than the old 256×256 bitmaps) from cached vector geometry (`coastlineSegments`, `extractTerrainVectors`) so toggling contours or stepping contour intervals reuses GPU textures with zero pixel regeneration; masked underwater contours out of oceans and lakes unless `Liquid depth` is checked.
  - Lifted coastlines/lake shorelines, Strahler multi-order rivers (scaled to physical `RiverWidthsKm` with rounded caps/joins and progressively revealing fine tributaries on zoom), and major/minor contours into batched live screen-space PixiJS `Graphics` strokes that stay hairline-sharp at every zoom level.
  - Replaced blurry rasterized contour text with a pooled 20-element screen-space DOM label overlay using GPU-composited `translate3d`, greedy de-overlap, and a bottom-left safe zone clearing the zoom controls.
- **3D Babylon.js globe vector overlays (`PlanetMap3d.tsx`):**
  - Added GPU-texture reuse across contour updates and 2–4 batched `MeshBuilder.CreateLineSystem` vector overlays (coastlines, rivers, major/minor contours with a 6,000-segment mobile cap) draped cleanly onto the 3D ellipsoid.
- **Performance & verification (`PlanetaryBackboneTests.cs`, `map-coordinates.test.mjs`, `Benchmark-PlanetaryBackbone.cs`):**
  - Release-mode benchmark (`CubedSphere res=64`, 24,576 cells, `576.2 KiB` retained, `0.0` pole/seam error, acyclic drainage): `4,000` surface samples in `7.36 ms` (dry + 2-scale craters, `1.84 µs/sample`), `14.24 ms` (frozen), `14.74 ms` (wet including first-sample river network build).
  - Verified full `scripts/Verify.ps1` suite (`472` xUnit tests, `0` warnings/errors, `oxlint`, renderer check, all client coordinate/vector/map tests, Vite production build) and live desktop browser inspection on generated `WetTerrestrial` world `QS-DB4FEA0E A III` in both 2D Surface (overview + 4× zoom) and 3D Globe with zero console or network errors. Physical iPhone 17 Pro Safari validation remains an explicit owner check.

## 2026-12-06 — Celestial Body Workspace map-first layout, 2D full-viewport infinite wrap, smooth zoom contours, and subsurface geology chart

- **Map-first Celestial Body Workspace (`ContextualWorkspaces.tsx`):**
  - Moved the 2D/3D planetary surface map panel (`SeededBodyGeographyPanel`) directly underneath the Celestial Body Workspace title and navigation bar (`Back to Map`, `Focus on Map`, `Open in New Window`) above the body summary facts card, and streamlined its heading so the interactive map appears immediately on phone and desktop viewports.
- **Full-viewport 2D planetary map with letterbox zoom-out & seamless horizontal wrap (`PlanetMap2d.tsx`, `planetProjection.ts`):**
  - Added `computeMap2dFrame`, `computeMap2dMinZoom`, and `clampMap2dPanY` so the default 2D view (`zoom = 1` / `Reset view`) fills 100% of the viewport height with zero black bars while horizontal world copies wrap continuously across the entire viewport width.
  - Lowered `minZoom` below `1` so pinching or zooming out smoothly reveals the full 360° map with top/bottom letterbox bars, anchored pinch/wheel zooming around the gesture midpoint/cursor, clamped vertical panning to prevent pole detachment, removed the artificial vertical ±180° border seam, and dynamically pooled horizontal copies for Civilization-style infinite east-west scrolling at any aspect ratio.
- **Smooth zoom-responsive contour intervals (`terrainTiles.ts`, `planetGeography.ts`, `PlanetGeographyInspector.tsx`):**
  - Added `contourStepNearest` and `minimumContourStep` and updated `automaticContourStep` to scale smoothly with screen resolution (`fullMapPixels`) and local single-tile relief, stepping naturally into finer contour intervals (`200 m -> 100 m -> 50 m -> 20 m -> 10 m -> 5 m`) with hysteresis and a steep-slope clutter guard.
  - Wired debounced zoom-settle contour updates in `useTerrainDisplay` (zero mid-gesture canvas rebuilds, zero extra tile fetches) and expanded manual interval options to include `1 m` and `2 m` when local relief permits.
- **Performant subsurface geology inspector chart (`subsurfaceChartModel.ts`, `SubsurfaceGeologyChart.tsx`, `PlanetGeographyInspector.tsx`, `planets.css`):**
  - Replaced the text-only strata and resource list with a vector SVG stratigraphic column and mineral enrichment inspector featuring patterned geology fills (`regolith`, `sediment`, `silicate-rock`, `basalt`, `water-ice`), mineral enrichment tracks, auto-fitted depth scale with `Fit zones` / `Full` depth toggle, collision-resolved survey interpretation callouts, and an interactive inspection-depth cursor/slider (memoized static layers so depth scrubbing only transforms the cursor and updates the live readout).
- **Verification:** Added Node regression tests in `map-coordinates.test.mjs` covering 2D viewport fill/letterbox/wrap geometry, zoom-responsive contour progression, and subsurface chart layout/inspection; verified with `Setup.ps1` and `Verify.ps1` (458 xUnit tests, 0 lint warnings/errors, all client test suites, renderer check, and production build).

## 2026-12-06 — Hierarchical Planetary Spatial Indexing & Shared Cubed-Sphere Grid Topology

- **Hierarchical planetary spatial index (`PlanetarySpatialHierarchy.cs`, `PlanetarySurfacePlacement.cs`):**
  - Added `PlanetarySpatialTree`: a hybrid sparse 6-face cubed-sphere quadtree
    with adaptive vertical binary splitting (local 3D across subterranean,
    aquatic, surface, and atmospheric layers), multi-scale single-owner
    placement (for 200 m tactical units through 800+ km weather/biome/excavation
    regions), exact 64-byte cache-line nodes, and outward-rounded 32-byte
    unit-sphere + altitude bounds (`SpatialBounds4f`) mathematically guaranteed
    to have zero false negatives across poles, the ±180° antimeridian,
    cube-face seams, and oblate ellipsoids.
  - Added a small-N hybrid fast path (`DefaultLinearThreshold = 48`) that avoids
    allocating any tree nodes on lightly populated worlds while still using
    cached 32-byte bounds for fast filtering.
  - Added full point, radius+vertical slab, 2D OBB footprint, 3D OBB volume,
    3D body-fixed spherical volume (`QuerySphericalVolumeKm`), combined 2D/3D
    overlap (`FindOverlaps`), and `PlanetaryBackbone` cell (`QueryBackboneCell`)
    queries with both deterministically ordered `ImmutableArray` APIs and
    zero-allocation `List<T>` buffer-filling overloads supporting lock-free
    concurrent readers.
- **Shared immutable grid topology (`PlanetaryBackbone.cs`):**
  - Extracted `PlanetaryGridTopology` (keyed by `(BackboneTopologyKind, Resolution)`)
    so unit-sphere cell directions and 4-neighbor adjacency arrays are shared
    across all planets instead of duplicated per `PlanetaryBackbone`, cutting
    per-planet retained backbone memory by 40% (`240.2 KiB -> 144.2 KiB` at
    `6×32²`; `960.2 KiB -> 576.2 KiB` at `6×64²`).
- **Session & simulation integration (`SeededCampaign.cs`, `SystemLab.Planetary.cs`, `UniverseSession.Planetary.cs`, `LabSession.Planetary.cs`):**
  - Maintained sparse, lazily materialized per-body spatial indexes updated
    incrementally on placement, relocation, removal, and moving-fixture clock
    advancement (0 bytes for untouched bodies; full save compatibility preserved).
  - Replaced $O(N^2)$ workspace overlap computation with $O(N \log N)$
    hierarchical queries and added per-body `ReaderWriterLockSlim` protection
    in `SeededCampaign` for concurrent readers.
- **Validation, benchmarks & documentation (`PlanetarySpatialHierarchyTests.cs`, `Benchmark-PlanetarySpatialIndex.cs`, `docs/PLANETARY_SPATIAL_INDEXING.md`):**
  - Measured 100 to 1,000,000 entities across Uniform, Clustered, Overlapping,
    and MultiScale distributions: at 1,000,000 uniform entities (`130.23 MB`,
    `344 ms` build), point queries drop from `13,278 µs -> 1.24 µs` (10,708×),
    50 km radius from `13,782 µs -> 5.92 µs` (2,328×), overlaps from
    `16,381 µs -> 0.69 µs` (23,741×), with 0 B/query allocations and
    `2.53M queries/sec` across 12 logical cores.
  - Verified full `scripts/Verify.ps1` suite and 0 accuracy mismatches against
    brute-force reference queries.

## 2026-12-05 — Fixed-position multiscale map HUD, larger zoom buttons, and preset zoom dropdown

- **Non-shifting bottom HUD (`multiscaleMap.css`, `UnifiedSpaceMap.tsx`):**
  - Changed `.multiscale-bottom-hud` from a wrapping horizontal row to a vertical
    stack so the dynamic-width scale bar (`2,000 km`, `10,000 km`,
    `10,000 km at focus depth`, `50 ly`) always sits cleanly above the camera
    controls and never causes buttons to jump between one and two rows.
  - Added deterministic container-query layout (`@container (min-width: 540px)`)
    and fixed-width `Track`/`Tracking` and preset-select geometry so buttons
    remain in the exact same position during zoom and tracking toggles.
- **Larger zoom controls & preset zoom dropdown (`cameraActions.ts`, `UnifiedSpaceMap.tsx`, `test-multiscale-map.mjs`):**
  - Enlarged `+` and `−` zoom buttons to `52 × 44 px` touch targets (`1.35rem`
    glyphs) and placed zoom controls along the bottom edge on narrow screens.
  - Added a grouped **Preset zoom level** `<select>` (`Local & Planetary`,
    `Star System`, and `Galactic` in `ly`/`pc` when unlocked) backed by
    `getZoomPresets`, `findMatchingZoomPreset`, and `setCameraViewSpan`, with
    regression tests covering exact span snapping, Galactic ↔ System frame
    transitions, and single-system lock behavior.

## 2026-12-05 — Planetary Surface Placement MVP (5 archetypes + 2D/3D spatial regions), Biomes, Multi-Fluid Hydrography & Resource Realism

- **Planetary placement archetypes & 2D/3D spatial index (`PlanetarySurfacePlacement.cs`, `SystemLab.Planetary.cs`, `SeededCampaign.cs`):**
  - Added the 5 data-driven MVP placement archetypes (`TankCompany`, `NavalShip`,
    `Submarine`, `SurfaceFacility`, `SubterraneanFacility`) while keeping legacy
    fixture kinds backward-compatible.
  - Enforced authoritative domain rules via `PlanetaryPlacementValidator`:
    solid land for tanks/facilities/subterranean facilities, eligible ocean
    fluids (`Water`, `Brine`, `Methane`, `Ethane`) + draft for ships, submerged
    `Water`/`Brine` above the seabed for submarines, and player-configured
    burial depth (`10–10,000 m`) for subterranean facilities.
  - Added authoritative `PlanetarySpatialRegion` (oriented 2D footprint + 3D
    vertical slab + body-fixed ECEF bounding sphere) and `PlanetarySpatialIndex`
    (exact 2D OBB SAT overlap, 3D volume overlap, point & radius queries) so
    downstream systems can detect surface, submerged, and underground entities.
  - Persisted sparse `ScopedPlanetaryEntityRecord` entries in
    `SeededCampaignCheckpoint` (backward-compatible with existing SQLite saves)
    and wired full Seeded + Legacy placement, validation, and removal APIs
    (`UniverseSession.Planetary.cs`, `UniverseEndpoints.cs`, `LabSession.Planetary.cs`,
    `PlanetaryEndpoints.cs`).
- **Surface fidelity: biomes, multi-fluid hydrography, rivers & resources (`PlanetaryBiomes.cs`, `PlanetaryBackbone.cs`, `PlanetaryGeology.cs`, `PlanetaryLocalGeography.cs`):**
  - Added separated `IPlanetaryBiomeProvider` / `PlanetaryBiomeClassifier`
    covering marine, exotic hydrocarbon/brine seas, cryospheric, vegetated,
    arid, alpine, volcanic, barren, and atmospheric regimes, exposed in point
    queries and tiles (`BiomeIds`) with a new **Biomes** map layer.
  - Encoded surface liquid chemistry (`Water`, `Brine`, `Methane`, `Ethane`) in
    `BackboneCell.Flags` (0 bytes extra memory), generating Titan-like
    cryo-hydrocarbon seas on dense-atmosphere frozen worlds and tracing real
    downhill Priority-Flood river polylines (`ExtractMappedRivers`).
  - Added C1-smooth tectonic mountain ridges in `PlanetaryBackboneBuilder` and
    province-coupled geological resource occurrences (`iron-oxide-ore`,
    `sulfide-ore`, `titanium-ilmenite`, `rare-earth-elements`, `hydrocarbons`,
    `water-ice`).
- **Finely pointed 2D/3D placement UI (`ContextualWorkspaces.tsx`, `PlanetWorkspace.tsx`, `PlanetMap2d.tsx`, `PlanetMap3d.tsx`, `terrainTiles.ts`):**
  - Added live-validated Surface Placement directly in Planetary Details for
    both Seeded campaigns and Legacy Sol (tap/click map picking, numeric
    lat/lon/heading/depth controls, 2D oriented footprint boxes at zoom up to
    2048×, distinct 2D/3D archetype icons, overlap badges, and removal).
- **Architecture documentation:** Created
  [`docs/PLANETARY_SURFACE_SYSTEMS.md`](PLANETARY_SURFACE_SYSTEMS.md) detailing
  subsystem separation and extension hooks for upcoming hydrography, terrain,
  biome, and resource work.

## 2026-12-05 — Fix 3D globe north-up UV orientation, deep-zoom orbit-line alignment, and seeded station icons

- **3D globe & 2D North-Polar orientation (`MultiscaleMap3d.tsx`, `planetArtCanvas.ts`):**
  - Fixed inverted North/South UV orientation on 3D spheres: Babylon.js
    `MeshBuilder.CreateSphere` assigns `v = 0` to `+Z` North Pole and `v = 1`
    to `-Z` South Pole after `RotationX(π/2) * RotationZ(π)`, so photo and
    procedural equirectangular textures (`diffuseTex`, `emissiveTex`, and
    atmosphere `shellTex`) now use `invertY = false` (matching `PlanetMap3d.tsx`),
    putting the Arctic at `+Z` North and Antarctica at `-Z` South with
    unmirrored East/West longitudes.
  - Corrected 2D North-Polar top-down longitude chirality (`rz = ny`) so East
    increases counter-clockwise around the North Pole with zero horizontal
    mirroring.
- **Sub-pixel accurate adaptive orbit lines (`mapDataTypes.ts`, `MultiscaleMap2d.tsx`, `MultiscaleMap3d.tsx`):**
  - Added `sampleOrbitAdaptiveKm`: scales closed-ellipse segment density
    (`96..360`) for moderate screen radii (`< 0.25 px` chord sagitta) and
    switches to a high-precision 160-vertex local eccentric-anomaly arc around
    the camera focus at deep zoom, reducing Earth's 1 AU orbit-line sagitta
    from `45,060 km` (3.5× Earth's diameter) to `< 0.2 km` (< 0.0002 px) in
    both 2D and 3D while computing 3D arc vertices in float64 floating-origin
    coordinates to prevent float32 drift and far-clip disappearance.
- **Seeded station icon classification (`UnifiedGameApp.tsx`):**
  - Preserved `kind: 'station'` when normalizing seeded Sol bodies so
    `Earth Staryard` and `O'Neill Habitat` render as orbital stations rather
    than irregular rocky small bodies.

## 2026-12-05 — Smooth 60 fps planetary rotation in 2D & 3D, steady rings, and Inspector rotation readout

- **Smooth sub-snapshot time & motion interpolation (`mapMotion.ts`, `MultiscaleMap2d.tsx`, `MultiscaleMap3d.tsx`):**
  - Fixed a per-frame shim array reallocation in both `MultiscaleMap2d` and
    `MultiscaleMap3d` that previously broke `MapMotion.sync` identity checks on
    frame 2 and prevented smooth 60 fps interpolation between server polls.
  - Extended `MapMotion` with BigInt sub-snapshot tick interpolation
    (`displayedTicks()`, `timeAdvancing`, `timeBlendState()`) so planetary
    rotation and orbital motion both glide at 60 fps during `Continuous` time
    advancement and stop at 0% idle CPU/GPU when paused or in `Once` mode.
- **Anti-strobe multi-day warp spin (`planetArtModel.ts`):**
  - Added `computeDisplayPlanetSpinRadians`, which uses exact authoritative
    sidereal spin angles at normal speeds (`<= 1.25 rev/poll`) and smoothly
    caps extreme multi-day warps (`+5d`/`+15d`/`+30d`) to a seam-free
    `1 + remainder` revolution sweep in the true prograde/retrograde direction
    that lands on the exact authoritative longitude at the end of every poll
    and whenever paused.
- **Ringed planet rotation in 2D & 3D (`planetArtCanvas.ts`, `MultiscaleMap2d.tsx`, `MultiscaleMap3d.tsx`):**
  - Split 2D North-Polar ring art into a separate cached sprite layer
    (`getPlanetArt2dRingCanvas`) so ringed worlds (Saturn, Uranus, ringed
    procedural giants) spin smoothly inside steady rings on the 2D map.
  - Counter-rotated 3D ring planes (`ringMesh.rotation.z = -spinRad`) so 3D
    rings stay steady in the planet's tilted equatorial plane while the globe
    spins inside them.
- **Inspector rotation readout (`UniversalInspector.tsx`, `planetArtModel.ts`):**
  - Added `formatRotationPeriod` and a **Rotation** fact row (e.g., `23.9 h`,
    `9.9 h`, `243.0 d (retrograde)`, `Tidally locked`) for celestial bodies in
    the Universal Inspector while keeping Planetary Details coordinate-locked
    and Inspector portraits statically cached.

## 2026-12-05 — Terrain-aligned Reference map imagery, North-Polar 2D alignment, 3D asteroid belts with zoom-in floaty rocks, and toggleable atmospheres

- **Planetary Details `Reference map` imagery (`terrainTiles.ts`, `planetGeography.ts`, `ContextualWorkspaces.tsx`, `PlanetWorkspace.tsx`):**
  - Implemented scalable, tile-based terrain-aligned natural-color biome imagery
    for the `Reference map` (`imagery`) layer on worlds without static
    photographic maps, rasterized directly from authoritative tile elevation,
    hydrology, ocean depth, latitude, slope hillshading, and planet climate so
    coastlines and mountain ranges match `Contours` 1:1 and refine cleanly at
    every tile zoom level.
- **True North-Polar 2D alignment (`planetArtCanvas.ts`, `MultiscaleMap2d.tsx`):**
  - Switched 2D top-down orbital map planet/moon sprites from equatorial side
    projections to true North-Polar orthographic projections (North Pole/Arctic
    centered, equator at the limb, rings foreshortened by real obliquity, and
    live axial spin synced to simulation time while star-lit day/night
    terminators stay locked to the primary star), keeping equatorial side
    portraits in the Inspector.
- **Asteroid/Kuiper belts in 2D & 3D + zoom-in floaty rocks (`SystemCatalogueBuilder.cs`, `beltField.ts`, `MultiscaleMap2d.tsx`, `MultiscaleMap3d.tsx`, `UnifiedGameApp.tsx`):**
  - Added authored Sol **Main Asteroid Belt** (2.1–3.3 AU) and **Kuiper Belt**
    (30–50 AU) to `AuthoredSol` (complementing Sol's existing Pluto, Ceres,
    Eris, Haumea, Makemake, Vesta, Pallas, Hygiea, Eros, and Bennu bodies) and
    added dedicated dwarf planet visual presets in `planetArtModel.ts`.
  - Added translucent 3D orbital belt annulus bands (`getBeltBandDiscCanvas`)
    mirroring the 2D bands plus deterministic, viewport-culled procedural
    "floaty rocks" when zooming near or inside any belt (craggy 2D polygons in
    PixiJS; single-draw-call `ThinInstance` star-lit tumbling icospheres in
    Babylon 3D via `sampleVisibleBeltRocks`).
- **Low-cost procedural atmospheres + toggle + Inspector hook-in (`UniverseSession.cs`, `types.ts`, `UnifiedSpaceMap.tsx`, `UniversalInspector.tsx`, `ObjectPreviewCard.tsx`):**
  - Exposed authoritative `AtmosphereCompositionSummary` and Sol surface
    pressures on `ScopedBodyDefinitionView`.
  - Added `Overlays -> Atmospheres` toggle (synced with an **Atmo: On/Off**
    button and Atmosphere/Gases facts in `UniversalInspector.tsx`) controlling
    both outer atmospheric scattering shells/halos AND cloud decks across 2D,
    3D, and Inspector previews for clear surface inspection when toggled off.

## 2026-12-05 — 3D procedural equirectangular planet textures, real star lighting, and 2D/3D planetary day/night

- Extended `ScopedBodyDefinitionView` (`src/Quasar.Server/UniverseSession.cs`)
  with `RotationPeriodHours` (survey-visibility projected) and added
  authoritative Sol rotation periods plus `computePlanetSpinRadians`,
  `computeStarScreenAngle2d`, `computeStarLightScenePosition`, and
  `starLightTintRgb` in `src/Quasar.Client/src/planets/planetArtModel.ts`.
- Upgraded `src/Quasar.Client/src/planets/planetArtCanvas.ts` to share a single
  3D spherical geophysical surface evaluator across Inspector portraits, 2D map
  albedo sprites, and seamless 256×128 3D equirectangular globe textures (plus
  emissive lava-rift maps for scorched worlds, 256×256 alpha planetary ring
  annulus textures, soft radial star corona billboards, and two shared 160×160
  curved day/night terminator overlays).
- **2D Map real-time day/night (`MultiscaleMap2d.tsx`):** Switched 2D celestial
  sprites to evenly lit albedo canvases paired with a shared GPU terminator
  sprite rotated each frame toward the system's primary star so every planet and
  moon displays accurate 360° star-driven day/night phases with zero per-frame
  CPU rendering cost.
- **3D Map procedural globes & star lighting (`MultiscaleMap3d.tsx`):** Added an
  ultra-performant floating-origin star `PointLight` (tinted by the primary
  star's spectral class and safely clamped at extreme deep zoom) plus subtle
  galactic `HemisphericLight` fill, 32-segment Z-up textured spheres (native
  Earth/Mars photos + procedural equirectangular globes), built-in atmospheric
  Fresnel limb scattering, emissive volcanic night-side rifts, 3D tilted
  planetary rings, additive star corona billboards, irregular asteroid scaling,
  and live axial-tilt day/night rotation synced to simulation ticks (and tidal
  locking for tidally locked moons/planets). Added unit tests in
  `src/Quasar.Client/scripts/test-multiscale-map.mjs`.

## 2026-12-05 — Data-driven procedural planet art shared across 2D map and inspector

- Extended `ScopedBodyDefinitionView` (`src/Quasar.Server/UniverseSession.cs`)
  with optional geophysical fields (`BondAlbedo`, `VolatileFraction`,
  `CoreMassFraction`, `ObliquityDegrees`, `TidallyLocked`), preserving observer
  survey-visibility projection.
- Built a deterministic, Aurora 4X v3.3-inspired layered procedural planet art
  generator (`src/Quasar.Client/src/planets/planetArtModel.ts` and
  `planetArtCanvas.ts`):
  - Sol system keeps authored Earth/Mars spherical photographic textures and
    calibrated physical presets for Sun, Mercury, Venus, Moon, Jupiter, Saturn
    (with multi-band Cassini-division rings), Uranus, Neptune, Io, Europa,
    Titan, Enceladus, and irregular small bodies.
  - Every procedurally generated planet, moon, and small body outside Sol is
    rendered on the fly into a bounded LRU-cached 160×160 spherical canvas from
    its authoritative C# physical data: 3D seam-free fBM topography, impact
    craters, hydrosphere ocean basins and coastal shelves (`VolatileFraction`),
    latitude/temperature polar ice caps and tidally-locked terminators, Europa-
    like ice fracture lineae, emissive volcanic magma rifts on scorched worlds,
    Sudarsky-class turbulent gas/ice giant bands with storm ovals and optional
    tilted rings, dynamic cloud decks and Fresnel atmospheric rim scattering
    (`SurfacePressurePa`), and irregular lobes for asteroids/small moons.
- Wired the exact same cached planet art into both `ObjectPreviewCard.tsx`
  (Inspector) and `MultiscaleMap2d.tsx` (PixiJS 8 GPU sprites), scaling smoothly
  from crisp symbolic markers at system overview zoom up to exact true-scale
  orbital radius on close zoom (with float64 horizon limb arc fallback above
  520 px) and offsetting labels past the body's visual radius so text never
  overlaps the planet art. Added deterministic model tests in
  `src/Quasar.Client/scripts/test-multiscale-map.mjs`.

## 2026-12-05 — Save As New campaigns, loadable checkpoints in Main Menu, and mobile footer clearance

- Added **Save As New** alongside **Save Checkpoint** for both Seeded Universe
  (`POST /api/universe/campaigns/save-as`, `UniverseSession.SaveAsNewCampaign`)
  and Legacy Sol (`POST /api/campaigns/save-as`, `CampaignLifecycle.SaveAs`) so
  players can either record a named checkpoint inside the active campaign or
  fork the current simulation state into a separate stored campaign entry.
- Extended `/api/shell/state` (`StoredCampaignEntryView`) with
  `latestCheckpointLabel` and `checkpointCount`, updated
  `POST /api/universe/campaigns/load` to accept an optional `checkpointId`, and
  added an expandable **Saves (N)** checkpoint drawer on each campaign card in
  Main Menu → Load Campaign (`MainMenu.tsx`) so players can inspect and load
  any named checkpoint or recovery autosave directly.
- Added HTTP integration test
  `SaveAsCreatesSeparateCampaignAndCheckpointsAreDiscoverableAndLoadable` in
  `tests/Quasar.Simulation.Tests/ShellAndMultiscaleApiTests.cs`.
- Fixed fixed mobile bottom navigation bar (`.mobile-bottom-nav`) overlapping
  bottom content in full-page workspaces (such as the `Geology and resources`
  dropdown in planetary Details) by adding safe-area-aware bottom clearance on
  `.shell-page` and `main.map-workbench` under `@media (max-width: 960px)` in
  `shell.css` and comfortable disclosure padding/scroll margins in `planets.css`.

## 2026-12-05 — Smooth high-zoom planetary contours, compact filterable/sortable navigator, PC viewport lock, and inspector previews

- Fixed squared-off/stair-stepped contours at higher zoom levels on generated
  planets (`src/Quasar.Simulation/PlanetaryBackbone.cs`): `SampleCanonicalSurface`
  now evaluates the continuous spherical base relief function (matching cell
  centers bit-for-bit) with smooth shoreline detail blending instead of flat
  nearest-cell cubed-sphere plateaus, and bathymetry bed elevations follow the
  continuous surface. Added regression test
  `HighZoomSurfaceSamplesRemainSmoothAcrossCubedSphereCellBoundaries` in
  `tests/Quasar.Simulation.Tests/PlanetaryBackboneTests.cs`.
- Redesigned `ObjectNavigator.tsx` and `shell.css` for compact rows in all
  contexts (overriding global 44px button bloat), removed the "Go" buttons so
  single tap/click focuses and selects the item on the map while double-click or
  long-press opens Details, and added object/system filtering and sorting
  (defaulting to inner-to-outer orbital order for planets/moons and nearest
  distance for star systems).
- Locked desktop map workbench height to `100dvh` (`shell.css`) so the map
  always ends cleanly at the bottom of the screen with all camera controls and
  the dynamic scale bar visible without vertical scrolling; moved the active
  object inspector directly below the map on stacked mobile view and fixed
  overlapping `.inspector-facts` labels.
- Added `ObjectPreviewCard.tsx` to render shaded graphical previews of inspected
  planets (including Earth/Mars textures and environment-styled procedural
  globes), moons, spectral-tinted stars/systems, belts, stations, and
  drive-class spacecraft schematic placeholders in `UniversalInspector.tsx`.

## 2026-12-05 — Seeded Universe spacecraft operations, Continuous clock, and Dev Tools vessel spawner

- Generalized spacecraft factory, telemetry, finite-burn/patched course search,
  solar sail sunlight physics (using any system's primary star rather than
  hardcoding Sol), flight forecasts, manual burns, sail trims, and refits across
  all active systems (`src/Quasar.Simulation/SystemFlightOperations.cs`,
  `MultiSystemCampaign.cs`, `SeededCampaign.cs`, `MovementExecution.*.cs`,
  `SailTrajectory.cs`, `SimulationState.cs`).
- Updated new Seeded Universe campaigns to start with `ship-pathfinder`
  ("Pathfinder") equipped with the stock Exploration Fusion Torch in Sol so
  flight controls, course plotting, and flight paths work immediately on new
  procedural saves.
- Added host-owned Once / Continuous / Real-Time clock execution
  (`UniverseRunner`, `POST /api/universe/clock/command`) and scoped spacecraft
  endpoints (`GET /api/universe/vessel-classes`,
  `GET /api/universe/spacecraft/{course-preview,course-availability,flight-path,sail-preview}`,
  `POST /api/universe/spacecraft/{spawn,command}`) with backward-compatible
  `ScopedSpacecraftStateView` telemetry fields and SQLite checkpoint persistence.
- Connected `SimulationClock`, `SpacecraftInspector`, `CoursePanel`, `SailPanel`,
  flight forecasts, trajectory overlays, heading/plume vectors, and multi-page
  starfield loading (`local-100ly` full region) to Seeded campaigns in
  `UnifiedGameApp.tsx`, and added the **Spawn Test Vessel** control under
  Developer Tools (`/tools`) to instance Pathfinder, Sundiver, or Surveyor
  around any star, planet, or moon in any system (auto-activating dormant
  systems on demand).
- Added focused regression tests in `tests/Quasar.Simulation.Tests/SeededSpacecraftOpsTests.cs`.

## 2026-12-05 — Unified Game Interface 0.1 complete implementation (Issue #105)

- Completed and merged Wave 1 ([PR #106](https://github.com/Docbuchanan84/Quasar/pull/106)
  A1 audit, [PR #107](https://github.com/Docbuchanan84/Quasar/pull/107) A2 multiscale
  feasibility & proof suite, [PR #108](https://github.com/Docbuchanan84/Quasar/pull/108)
  A3 reconciled contract) and minimal host adapters H1–H5
  ([PR #109](https://github.com/Docbuchanan84/Quasar/pull/109)).
- Implemented the unified multiscale 2D (PixiJS) and 3D (Babylon.js) map engine
  (`src/Quasar.Client/src/map-multiscale/`): floating-origin `float64` coordinates,
  `2^k` 3D scale bands (`camera.radius ∈ [16, 256]`), `float64` 2D polyline clipping,
  `2.5×` Galactic ↔ System hysteresis, true-scale planet discs/spheres, `O(N)`
  spatial-grid overlap clustering (`1.40 ms/frame` for 2,500 systems), adaptive
  `pc/ly/AU/km/m` scale bar, and shared 2D/3D screen-space picking.
- Implemented the unified game shell (`src/Quasar.Client/src/shell/`),
  contextual object workspaces (`src/Quasar.Client/src/workspaces/`), and
  Engineering (`src/Quasar.Client/src/engineering/`): Main Menu with active-first
  Continue across both save families, Return-to-Menu pause/leave-running prompt,
  lazy searchable hierarchical navigator, universal inspector with preserved real
  legacy spacecraft/course/sail controls, consolidated authored/generated planet
  workspaces with detached desktop window support, embedded Fusion Torch Designer,
  Event History, and separated Developer Tools (`/tools`) with authority-switch
  cache purge.
- Verified locally with `scripts/Verify.ps1` (449 .NET Release tests, 45 client
  tests across maps/coordinates/multiscale/inspector/galaxy, `oxlint` 0 warnings,
  `dotnet format`, renderer loading/bundling, and Vite production build).
- Physical **iPhone 17 Pro Safari** testing (portrait/landscape touch, 2D/3D
  multiscale zoom, inspector reveal, and live preview deployment) remains an
  explicit owner acceptance step; live host port `5080` and existing saves were
  not modified.

## 2026-12-05 — Unified Game Interface 0.1 A1 audit

- Audited the existing system, galaxy, planetary and engineering routes and
  the legacy and seeded host capabilities on main at `2eee7eb`.
- Recorded the earlier map-first work's provenance and its pending GitHub
  handoff. Proposed stable routes, one selection contract, a shared inspector,
  and campaign-family adapters in the [A1 audit](UNIFIED_GAME_INTERFACE_A1.md).
- `scripts/Verify.ps1` passed with 447 .NET and 35 client tests, formatting,
  lint, renderer checks and the production build. The existing large-chunk
  notice still appeared in the Vite build.
- Review the A1 and A2 proposals together at the A3 gate in
  [issue #105](https://github.com/Docbuchanan84/Quasar/issues/105).

## 2026-12-04 — Universe Generation 0.1 Phase K verification gate and milestone readiness

- Added `scripts/Benchmark-UniverseScale.cs` covering the 10 / 100 / 1,000 /
  10,000 workload matrix (manifest-only dormant control, fixed 2-system control,
  active-growth up to 100 systems / 2,000 ships, LRU cache-pressure eviction
  parity, cold/warm planetary tiles, and forced 10,000-system sweep vs.
  demand-only lazy materialization).
- Added `tests/Quasar.Simulation.Tests/UniverseMilestoneGateTests.cs` verifying
  order/parallel/eviction/reload determinism, genuine interstellar positions
  without system membership, multi-system view-order invariance, scientific
  invariants across a generated stellar/planetary corpus, and disposable SQLite
  backup/corruption/rollback recovery for both legacy Sol and seeded campaigns.
- Recorded measured results, Definition of Done traceability, architectural
  requirement status, and open physical iPhone 17 Pro check in
  [Universe Generation 0.1 verification report](UNIVERSE_GENERATION_0_1_VERIFICATION.md)
  and updated [project plan](PROJECT_PLAN.md) for
  [Phase K issue #85](https://github.com/Docbuchanan84/Quasar/issues/85).

## 2026-12-04 — Universe Generation 0.1 Galaxy Lab workspace and seeded campaign entry

- Added the `/galaxy-lab/` multi-page client entry
  (`src/Quasar.Client/galaxy-lab/index.html`, `GalaxyLabApp.tsx`,
  `GalaxyMapCanvas.tsx`, `universeApi.ts`, `galaxyLab.css`), linked from
  `SiteNav.tsx` and built in `vite.config.ts`.
- Extended `useGeographyMetadata`, `useGeographyPoint`, and `useTerrainDisplay`
  in `src/Quasar.Client/src/planets/planetGeography.ts` with optional
  authority-scoped `GeographyEndpoint` support so generated worlds render in
  the existing `PlanetMap2d` (PixiJS) and `PlanetMap3d` (Babylon.js) workspaces
  and generated star systems render in the existing `SystemMap` and `SpaceMap`
  workspaces.
- Added `src/Quasar.Client/scripts/test-galaxy-lab.mjs` (wired into
  `Verify.ps1`) and [Galaxy Lab](GALAXY_LAB.md) for
  [Phase J2 issue #84](https://github.com/Docbuchanan84/Quasar/issues/84).

## 2026-12-04 — Universe Generation 0.1 scoped universe API and visibility-aware geography

- Added `UniverseSession` (`src/Quasar.Server/UniverseSession.cs`) and
  `UniverseEndpoints` (`src/Quasar.Server/UniverseEndpoints.cs`), wired in
  `src/Quasar.Server/Program.cs` under `/api/universe` alongside legacy Sol
  `/api/lab` and `/api/campaigns` routes.
- Kept read/inspection scope strictly separate from physical context activation,
  enforced bounded galaxy paging, implemented server-side minimal civilization
  visibility projection vs. header- and policy-authorized developer omniscient
  access (`X-Quasar-Developer-View: 1`), authority-aware geography tile cache
  keys, and stale/cross-scope command protection.
- Added `UniverseApiTests` and [scoped universe API](SCOPED_UNIVERSE_API.md)
  for [Phase J1 issue #83](https://github.com/Docbuchanan84/Quasar/issues/83).

## 2026-12-04 — Universe Generation 0.1 seeded campaign persistence and bounded materialization

- Upgraded `MultiSystemCampaign` with dynamic `ActivateContext` /
  `DeactivateContext` lifecycle and a `PriorityQueue` boundary heap so advancing
  scales cleanly with active-context counts while keeping dormant work at zero.
- Added `SeededCampaign`, `SeededCampaignCheckpoint`, `SeededContextDelta`,
  `CivilizationKnowledgeState`, and `UniverseGeneratorPins` in
  `src/Quasar.Simulation/SeededCampaign.cs`, persisting manifest-pinned sparse
  active contexts and knowledge without dormant-system catalogues.
- Extended `SqliteCampaignStore` in
  `src/Quasar.Server/Persistence/SqliteCampaignStore.Seeded.cs` for seeded
  create/save/load/recovery/backup/rollback under storage format `1001` with
  explicit old-reader rejection and strict isolation from legacy v1–v14 Sol
  campaigns (no live campaign migration).
- Added `SeededPersistenceTests` and [seeded persistence](SEEDED_PERSISTENCE.md)
  for [Phase I issue #82](https://github.com/Docbuchanan84/Quasar/issues/82).

## 2026-12-04 — Universe Generation 0.1 canonical local geography and bounded view tiles

- Added `PlanetaryLocalGeographyService`, `CanonicalPointGeography`,
  `CanonicalGeographyTile`, `PlanetaryLocalGeographyOptions`,
  `PlanetaryLocalGeographyStats`, and `PlanetaryLocalGeographyBusyException` in
  `src/Quasar.Simulation/PlanetaryLocalGeography.cs` to unify headless local
  geography point queries and bounded view-tile generation under an explicit
  byte-budgeted LRU cache, single-flight miss coalescing, and bounded
  worker/queue admission.
- Refactored `PlanetaryGeographyWork` in
  `src/Quasar.Server/PlanetaryGeographyEndpoints.cs` to delegate tile sampling
  and bounded queueing to `PlanetaryLocalGeographyService` while preserving
  existing HTTP contracts and surfacing tile provenance (`worldVersion`,
  `source`, `verticalDatum`, `tileSpacingKm`).
- Added `PlanetaryLocalGeographyTests`, 2D/3D tile-coordinate consistency test
  in `src/Quasar.Client/scripts/map-coordinates.test.mjs`, and
  [planetary local geography](PLANETARY_LOCAL_GEOGRAPHY.md) for
  [Phase H2 issue #81](https://github.com/Docbuchanan84/Quasar/issues/81).

## 2026-12-04 — Universe Generation 0.1 planetary environment backbones

- Added `PlanetaryBackbone`, `PlanetaryBackboneBuilder`,
  `PlanetaryBackboneCache`, and `GeneratedPlanetaryEnvironmentRegistry` in
  `src/Quasar.Simulation/PlanetaryBackbone.cs` for stage
  `planetary-environment` v1, wired into Phase E's
  `IPlanetaryEnvironmentProviderRegistry` seam.
- Implemented both `CubedSphere` (adopted default, `6×32²` / `6×64²`) and
  `LatitudeLongitude` comparator topologies with Priority-Flood acyclic
  drainage, canonical wet/frozen/dry/airless/pressure-level recipes, zero-error
  pole/antimeridian seams, LOD-invariant hydro classes, and a byte-budgeted LRU
  cache with single-flight deduplication.
- Added `PlanetaryBackboneTests`, `scripts/Benchmark-PlanetaryBackbone.cs`, and
  [planetary backbones](PLANETARY_BACKBONES.md) for
  [Phase H1 issue #80](https://github.com/Docbuchanan84/Quasar/issues/80).

## 2026-12-04 — Universe Generation 0.1 physical descriptors and celestial catalogues

- Added `SystemCatalogueBuilder`, `GeneratedSystemCatalogue`,
  `PlanetaryGenerationDescriptor`, and `PlanetaryEnvironmentClass` in
  `src/Quasar.Simulation/SystemCatalogueBuilder.cs` for stage
  `system-catalogues` v1, and registered the pin in
  `UniversePresets.CreateManifest`.
- Implemented a single mass/radius/GM/density/gravity/escape-velocity pipeline
  with separate calibrated composition domains (rocky, ice, sub-Neptune, ice
  giant, gas giant), elliptic time-mean irradiation, explicit pressure-level vs
  solid-surface physical definitions, final periapsis/Roche/Hill validation,
  and `SystemDefinition` / `CelestialPositionService` construction while
  routing Sol through `AuthoredSystems.CreateSol()`.
- Added `SystemCatalogueBuilderTests` and [system catalogues](SYSTEM_CATALOGUES.md)
  for [Phase G2 issue #79](https://github.com/Docbuchanan84/Quasar/issues/79).

## 2026-12-04 — Universe Generation 0.1 system formation candidates and small-body fields

- Added `SystemFormationGenerator`, `SystemFormationBlueprint`,
  `PlanetCandidate`, `MoonCandidate`, `AggregateSmallBodyField`,
  `PlanetFormationFamily`, and `SmallBodyFieldKind` in
  `src/Quasar.Simulation/SystemFormation.cs` for stage `system-formation` v1.
- Implemented correlated solid/volatile disk budgets conditioned on host mass
  and metallicity, pre-rejection `BodyFormationAddress` slot identities,
  separate planet/moon/belt RNG streams, mutual-Hill and apsis screening,
  bounded moon systems inside the pericenter Hill region, empty-system
  coverage, and aggregate rocky/Kuiper/debris belts.
- Added `SystemFormationTests` and [system formation](SYSTEM_FORMATION.md) for
  [Phase G1 issue #78](https://github.com/Docbuchanan84/Quasar/issues/78).

## 2026-12-04 — Universe Generation 0.1 bounded main-sequence stellar descriptors

- Added `StellarGenerator`, `StellarDescriptor`, `SpectralClassLetter`, and
  `StellarPopulationSummary` in `src/Quasar.Simulation/StellarDescriptors.cs`
  for stage `stellar-descriptors` v1, and included the stage pin in
  `UniversePresets.CreateManifest`.
- Implemented a bounded two-segment Kroupa IMF (`0.08–2.50` solar masses)
  truncated by main-sequence lifetime at the system's regional age, continuous
  piecewise mass–luminosity and mass–radius relations with bounded metallicity
  shifts, exact IAU Stefan–Boltzmann closure, and `A0V`–`M9V` classification
  while preserving exact authored Sol constants.
- Added `StellarDescriptorTests` covering Sol parity, Stefan–Boltzmann closure,
  breakpoint monotonicity, age-survival conditioning, M-dwarf-dominated
  population statistics, and stage-pin validation. See
  [stellar descriptors](STELLAR_DESCRIPTORS.md) and
  [Phase F2 issue](https://github.com/Docbuchanan84/Quasar/issues/77).

## 2026-12-04 — Universe Generation 0.1 bounded 3D sectors and system summaries

- Added `GalacticSectorRegistry`, `SystemSummary`, `GalacticBounds`,
  `GalacticSphere`, `SystemQueryPage`, `UniversePresets` (`Local100LightYears`,
  `DevSmall`, `DevMedium`), and the separate `GalacticExactCountFixture` in
  `src/Quasar.Simulation/GalacticSectors.cs` for stage `galactic-sectors` v1.
- Implemented floor-indexed half-open 3D sectors across negative and positive
  coordinates, per-sector bounded Poisson occupancy with slot assignment before
  filtering, Sol reservation at `(0, 0, 0)` with a 1.0 pc exclusion radius,
  unbounded physical coordinate addressability outside the generation sphere,
  LRU-bounded lazy sector caching, and paginated AABB/sphere/nearest queries.
- Added `GalacticSectorTests` and `scripts/Benchmark-GalacticSectors.cs`. See
  [galactic sectors](GALACTIC_SECTORS.md) and
  [Phase F1 issue](https://github.com/Docbuchanan84/Quasar/issues/76).

## 2026-12-04 — Universe Generation 0.1 authored planetary environment providers

- Extracted Sol, legacy showcase, and fallback planetary models behind
  injectable `IPlanetaryEnvironmentProviderRegistry`,
  `PlanetaryEnvironmentRecipe`, and per-layer surface, hydrology, geology, and
  atmosphere provider interfaces in `PlanetaryEnvironmentProviders.cs`.
- Removed hardcoded Sol body-ID dispatch from `PlanetaryGeography`,
  `PlanetaryEnvironment`, `PlanetaryHydrology`, `PlanetaryGeology`,
  `PlanetaryAtmosphere`, `SystemLab.TerrainFixtures`, and
  `PlanetaryGeographyEndpoints`, routing runtime queries through
  `PlanetaryWorld.Recipe` while preserving legacy static entry points and v14
  checkpoints.
- Added `PlanetaryEnvironmentProviderTests` covering all eight pinned Sol
  recipes, custom injected providers overriding colliding body IDs, unknown
  and missing-pack failure modes, and lazy descriptor opening with zero eager
  decoded survey bytes. See [planetary providers](PLANETARY_PROVIDERS.md) and
  [Phase E issue](https://github.com/Docbuchanan84/Quasar/issues/75).

## 2026-12-04 — Universe Generation 0.1 two-system clock and restart

- Proved ordered arrivals and same-tick gravity handoffs across separate
  authored scopes. Only due movement contexts materialize. Committed
  outcomes drive a separate arrival-pause policy and bounded notification
  reads.
- Added a detached demonstration checkpoint with preserved system frames.
  The two-process test resumed the second spacecraft with identical event
  order and final state. Legacy campaign files and browser entry points
  continue to use their existing format.
- Replayed the 1,000-ship queued-arrival trace and held the two-system
  workload constant with 1,000 dormant catalogue entries. Recorded the owner's
  Phase D gate approval and six outstanding architectural requirements for
  Phases E–K in `docs/DECISIONS.md` and `docs/UNIVERSE_PHASE_D.md`. See the
  [Phase D review and commands](UNIVERSE_PHASE_D.md) and
  [review gate](https://github.com/Docbuchanan84/Quasar/issues/74).

## 2026-12-04 — Universe Generation 0.1 authored system scopes and frames

- Routed Sol, Helios and modified legacy catalogues through a shared authored
  system definition. Each catalogue keeps its original orbit, gravity, figure,
  and terrain inputs. Scenario creation still owns starting ships and trials.
- Added a Sol-centred three-dimensional frame that retains fine local offsets
  and velocities independently of stellar generation bounds. The built-in
  Sol catalogue uses its existing J2000 ecliptic basis. Historical Helios and
  modified legacy catalogues remain unplaced without an explicit frame.
- Tested legacy restores, cross-system body references, moving far-field
  transforms, and Earth body-fixed velocity. See the
  [authored system contract](AUTHORED_SYSTEMS.md) and
  [Phase C issue](https://github.com/Docbuchanan84/Quasar/issues/73).

## 2026-12-04 — Universe Generation 0.1 deterministic identities

- Added a headless universe manifest with a canonical seed, Sol-centered
  generation coverage, exact recipe and artifact pins, and separate scoped
  authored and generated catalogue identities.
- Published the version 1 byte encoding and deterministic, indexed random
  streams in the [identity contract](UNIVERSE_IDENTITY.md). Independent
  golden vectors and concurrent reordered requests exercise reproducibility.
- Benchmarked 10,000 operations per stage on the development PC. Median
  system ID derivation took 15.728 ms and prepared-stream draws took 4.012 ms.
  The benchmark isolates these operations from catalogue generation.
- Phase B tracks [issue #72](https://github.com/Docbuchanan84/Quasar/issues/72).
  The authored catalogue adapter and shared-clock demonstration are subsequent
  increments.

## 2026-12-04 — Universe Generation phase A baseline

- Added opt-in movement work counters and a fixed-fleet experiment with
  system-local partitions. Eight contexts reduced 10,000-ship advance time from
  10.13 to 1.38 seconds and spacecraft visits from 708.0 million to 88.5 million
  while preserving the event and final-state hashes. This fixture screened
  candidate orbits without sampling detailed gravity crossings.
- Measured a fresh Sol checkpoint and the HTTP sizes of its lab snapshot and
  one synthetic geography tile on a disposable host. Use the
  [baseline recipes and limitations](UNIVERSE_GENERATION_BASELINE.md) to compare
  Phase D coordination and an encounter-heavy control before selecting a gravity
  search optimization.

## 2026-12-04 — Universe Generation 0.1 owner-reviewed plan

- Recorded the approved local stellar generation scale and lifetime baseline
  guarantees, legacy scope, discovery model, and configurable interruption design.
- Phase D is a two-system clock and checkpoint review gate for later generation.
  The [implementation plan](UNIVERSE_GENERATION_0_1_PLAN.md) and
  [issue #69](https://github.com/Docbuchanan84/Quasar/issues/69) carry the details.

## 2026-12-04 — Multi-agent Codex and Antigravity workflow

- Updated `AGENTS.md`, `CONTRIBUTING.md`, and `docs/SHARED_DESIGN_WORKFLOW.md`
  so Codex and Antigravity share root `AGENTS.md` (under the 24 KB rule budget)
  without creating a competing `GEMINI.md`, and coordinate strictly through
  GitHub (branches, PRs, Issues, and reviews) like separate human contributors
  rather than sharing local worktrees or uncommitted files.
- Standardized non-colliding branch prefixes (`codex/<task>` and `agy/<task>`),
  pre-flight checks against `origin/main` and active worktrees, isolated
  worktrees outside OneDrive (`%LOCALAPPDATA%\Quasar\worktrees`), PowerShell 7
  (`pwsh`) invocation from Windows PowerShell 5.1 shells, and port `5080`
  hosted-preview protection.
- Added the shared workspace skill `.agents/skills/quasar-workflow/SKILL.md`
  (discovered by both Codex and Antigravity) and the helper script
  `scripts/New-AgentWorktree.ps1` with `-WhatIf` support.
- Verified in an isolated worktree from `origin/main` (`00efbbb`) without
  disturbing existing checkouts: `pwsh -NoProfile -File .\scripts\Setup.ps1`,
  `pwsh -NoProfile -File .\scripts\Verify.ps1` (376 xUnit, 9 map, 17
  coordinate, and 3 inspector tests, `dotnet format`, `oxlint`, renderer check,
  and Vite build), `New-AgentWorktree.ps1 -Agent agy -Task sample-check -NoFetch -WhatIf`,
  and live read-only Google Docs access to the Game Design Record via `gdocs`.
- Next step: merge the workflow PR after `verify` CI passes, then decide how to
  handle the uncommitted `codex/map-first-interface` work in the OneDrive
  checkout and prune older merged worktrees.

## 2026-12-04 — Planets 0.2 geography

- Added data-backed procedural terrain for Mercury, Venus, Earth, and Mars,
  a reproducible fictional test world, and representative giant-planet profiles.
  Planetary workspaces share C# geography and expose it in both map views.
- Added terrain, water, ice, geological units, resources, point and depth
  inspection, and adaptive contours. See the [planetary guide](PLANETS.md) for
  controls and the [data guide](PLANETARY_DATA.md) for source packs and coverage.
- Checkpoint v14 records geography identity and terrain-relative movement
  profiles while retaining existing fixture anchors and active orders. Source
  packs stay outside Git and campaign state.
- Verified 833 survey blocks across the four local packs, about 250 MB
  combined. Rebuilding Mars reproduced the pack manifest and its tile hashes.
- `scripts/Benchmark-PlanetaryGeography.cs` opened 10,000 definitions in
  8.65 ms with zero eagerly decoded blocks on the development PC. After a
  broad five-world sweep, the decoded cache was 63.88 MiB. The active-set point
  query p95 was 0.021 ms warm and 3.324 ms with Quasar's decoded cache empty.
  The test allowed the OS to cache files. Four concurrent readers and a paced
  clock were also exercised. These are headless results.
- The disposable four-pack host passed the planetary browser scenario in
  desktop Chromium and at a 402 × 681 CSS px emulated touch viewport. It
  exercised all eight planet workspaces, the 3D drape, and a Mars terrain
  order. Physical iPhone measurements are pending.
- See [issue #67](https://github.com/Docbuchanan84/Quasar/issues/67) for the owner
  brief and acceptance criteria.

## 2026-12-03 — Planet imagery and system-map colors

- The Earth and Mars workspaces load body-specific imagery in the 2D map and
  3D globe. The imagery follows the same east-positive longitude and north-up
  latitude conventions as the coordinate grid.
- Both system maps and the object list show the eight planets with individual
  colors drawn from their visible appearance. See the [planetary guide](PLANETS.md#map-imagery-and-system-colors)
  for texture attribution and palette sources.

## 2026-12-03 — Planets 0.1

- Extended the existing Sol catalogue with sourced physical definitions for
  38 natural bodies. All eight planets have reference geometry, rotation, and
  selected environmental facts. The additional data leaves the existing
  flight radius, gravity parameters, orbital elements, and system snapshot intact.
- Earth and Mars have a shared 2D and 3D workspace for a stationary
  installation, a ground vehicle, and an atmospheric vehicle. The fixtures use
  the campaign clock and report both body-relative and inertial state.
- Checkpoint v13 preserves physical definitions and active fixture orders.
  Stock Sol saves in v1–12 can load with the new metadata and their original
  motion. A verified pre-upgrade copy is needed to roll back to a v12 binary.
- This release includes the previously hosted ship-heading, inspector, and
  committed-flight-plan changes reviewed in #61–63. See the [planetary guide](PLANETS.md)
  for controls, source conventions, and compatibility, and
  [issue #64](https://github.com/Docbuchanan84/Quasar/issues/64) for verification
  and deployment evidence.

## 2026-12-02 — Flight plans for all spacecraft

- The shared ship inspector reads the selected ship's committed timeline.
  Powered courses show burns and coasts, while sail courses show feathered
  coasts, scheduled trims and the flyby.
- The snapshot exposes exact phase boundaries and propulsion-specific details
  from active flight state. Arrival, cancellation and reload follow the current
  committed course.

## 2026-12-02 — Ship inspector readouts and flight plan

- Distance to arrival follows the scale of the transfer, using metres,
  kilometres or AU. Ship telemetry shows readable display precision.
  Full-precision navigation and equipment values stay available on demand.
- The committed flight plan has a to-scale overview and a swipeable row of
  phase durations. Its view follows the current point, lets a drag inspect
  any phase, and returns to the current point on release.

## 2026-12-02 — Spacecraft facing and rocket exhaust

- Both system maps use the commanded thrust direction for the ship marker during
  a manual or scheduled rocket burn. At other times the marker follows
  system-relative velocity.
- Active rocket thrust shows a blue plume behind the ship, including while time
  is paused mid-burn. The plume clears at cutoff. Sail trim and legacy impulse
  orders have no rocket exhaust.

## 2026-12-02 — Spacecraft Inspector V2

- Moved mission, orders and live telemetry to the top of the existing spacecraft
  inspector. Engineering, coordinates, manual controls and developer tools open
  on demand. The same layout handles rockets and sails.
- Sundiver keeps live telemetry visible while following a flyby course. Closing
  its trim controls clears the preview and aborts any pending preview request.
- Rocket mass bars show current dry mass and remaining propellant. Pathfinder's
  finite committed course can show its existing burn schedule and arrival
  reserve. Surveyor and Sundiver use the committed mission summary.

## 2026-12-02 — Real-time advancement

- Added **Real time** to the interval dropdown. Once advances one second.
  Continuous follows elapsed time on the host, including while the browser
  is disconnected, and excludes time spent paused.
- A deterministic clock test covers one-second Once, uneven host ticks,
  Stop, and resuming after a pause.

## 2026-12-02 — Smooth map motion during Continuous play

- Both maps animate short movements between confirmed positions while the
  visible browser checks for updates at the host's 250 ms cadence. Stop,
  arrival pauses, Once, and reduced motion show confirmed positions directly.
- Frame updates follow the displayed positions for camera focus and object
  selection. They reuse route and orbit geometry while moving the view.
  Long steps that could hide substantial orbital motion use the confirmed
  positions directly.

## 2026-12-01 — Smooth map course strokes

- Gave preview paths regular gold dashes and committed paths a solid mint
  stroke on both maps. A slow directional dash or highlight flows along the
  displayed trajectory. The paths stay still when reduced motion is enabled.
- The 3D map uses camera-facing strokes on the original samples. The 2D
  renderer clips dash work to the viewport and retains static map graphics
  between animation frames. Forecasts along a committed order use its mint
  color while keeping their gravity-handoff marks.

## 2026-12-01 — Compare fast and efficient solar approaches

- After verifying a solar approach, the automatic preview also probes shorter
  flights that may cross a planetary gravity region. Fastest, Most efficient,
  and Most direct rank the verified results from both searches within the
  existing deadline. Destination availability and exact travel-time locks
  retain their existing search.
- A synthetic departure near Saturn verifies a fast Earth approach under
  100 days, a lower-propellant alternative, and exact commitment and execution.

## 2026-11-14 — Filter the destination picker by verified routes

- **Plot Course** checks nearby destinations from the selected ship's current
  state and constraints. Destinations appear as their routes pass verification. Changing the
  arrival condition or constraints refreshes the list. Map and object selections
  still allow a direct check of a specific destination.

## 2026-11-14 — Search future ignition windows

- A powered ship can coast to a favorable planetary alignment when it cannot
  complete an immediate solar transfer. The shared order previews the coast
  and both finite burns as one course. Checkpoints preserve the coast,
  ignition epoch, and remaining propellant.

## 2026-11-14 — More departure geometries for Surveyor and Sundiver

- When the first solar-transfer sweep finds no powered route, the planner
  samples more densely around the nominal half-orbit travel time. A later
  Surveyor launch can now find a velocity-matched Venus approach the first
  sweep skipped.
- If short sail trims and coasts find no flyby, the shared destination order
  tries longer trims and looks up to five years ahead. Checkpoint v11 preserves
  the extended plan and keeps earlier sail courses on their original limits.

## 2026-11-14 — Surveyor fission-electric ship

- Added an optional third ship. Surveyor derives thrust from electrical
  power, conversion efficiency, and exhaust speed. It uses the shared
  propellant, flight execution, destination orders, and forecast.
- The powered solver handles multi-day burns with shorter integration
  steps near gravity primaries. Existing engine paths retain their step
  size. Checkpoint v10 preserves installed electric drives and in-progress
  courses.
- The fresh-campaign Mars route passed preview, execution, save and restore,
  and verified position and velocity at arrival. See [Surveyor](SURVEYOR.md).

## 2026-11-14 — Destination orders across propulsion types

- **Plot Course** lets the player select a destination and compare the fastest,
  most efficient, and most direct verified routes using the ship's installed
  propulsion planner. Manual sail controls and rocket constraints remain
  available for detailed control.
- Sail orders can schedule separate trims and coasts, follow patched-conic
  gravity through encounters, and pause at the confirmed destination flyby.
  Checkpoint v9 restores an active sail course. The current sail search covers
  flybys within two years and has a bounded set of steering candidates.

## 2026-11-13 — Live spacecraft flight forecasts

- The selected spacecraft shows its predicted path on both maps while
  paused or advancing time. The forecast uses the ship's current motion
  and marks predicted changes of gravity primary.
- Flight tests cover a solar-sail trim and Earth flyby, a rocket burn
  followed by coast, and the remaining leg of a committed course.

## 2026-11-13 — Sundiver solar sail trial

- Added an opt-in sailcraft alongside Pathfinder. Its installed component
  supplies sunlight-driven acceleration without fuel. Both craft use the same
  movement owner, integrator step, gravity handoffs, and checkpoint pipeline.
- In the starter trial, a one-day +35° trim changed closest Earth altitude from
  14,000 km to about 3,503 km. The Sun-relative speed gain across the encounter
  increased from 4.12 km/s to 5.69 km/s.
- Headless tests cover force, flyby geometry, mixed propulsion, and save and
  restore. Phone-sized Chromium exercised the two map views, preview,
  confirmation, Earth entry and exit, and named-save rewind mid-trim.
  Physical iPhone play remains to be checked.
- The trial uses manual trim and a prepared encounter. See the [flight
  guide](SOLAR_SAIL.md) for the model and how to try it.

## 2026-11-13 — Map scale indicators

- Added a zoom-responsive scale bar to the 2D and 3D System Lab maps, with
  kilometres for local distances and astronomical units for system-wide views.
  The 3D bar uses the depth of the camera focus. See
  [map navigation](MAP_NAVIGATION.md).

## 2026-11-11 — Consolidated phone release

- Consolidated the privately played fleet runtime, arrival notifications and
  clock behavior, debug refuel, Torch Designer, and shared navigation for
  release from `main`. Included the approved parametric engineering spec
  and the [designer handoff](DESIGNER_HANDOFF.md).
- The owner’s iPhone Lock Screen screenshot confirmed delivery of Quasar’s
  arrival alert for Pathfinder at Earth. Torch Designer layout and navigation
  were checked in a phone-sized browser. The fitted drive survived a
  disposable campaign restart and flew an Earth approach.

## 2026-11-11 — Fusion Torch Designer

- Added a standalone page for designing a fusion drive with jet power,
  exhaust speed and nozzle diameter. The page explains their effects and
  compares the draft with Pathfinder’s stock drive in a simulated test burn.
- Campaign refits preserve the installed tank and remaining reaction mass.
  The existing checkpoint records the realized drive and the refit event.
  See the [designer guide](TORCH_DESIGNER.md) and [issue #44](https://github.com/Docbuchanan84/Quasar/issues/44).
- Added shared top navigation with a current-page indicator for System Lab
  and Torch Designer.

## 2026-11-11 — Arrival-only pauses, iPhone alerts, and debug refuel

- The clock consumes the remaining interval across burn cutoffs, braking,
  and gravity events. Only arrivals pause automatically. Those other events
  are recorded and shown as flight notices. Opt-in iPhone Web Push sends an
  alert after the host pauses at arrival. See [PR #42](https://github.com/Docbuchanan84/Quasar/pull/42).
- **Debug refuel** fills the installed tank while the ship is paused and
  coasting. A disposable campaign verified the refill through a restart.
  See [PR #43](https://github.com/Docbuchanan84/Quasar/pull/43).

## 2026-11-10 — Headless 1,000-ship travel benchmark

- A fresh Solar System fleet completed 3,000 finite-burn station approaches.
  Each run handled 9,000 events and queried position and velocity one million
  times. See the [fixture and results](SPACECRAFT_TRAJECTORIES.md#repeated-fleet-travel-benchmark).
- Indexing gravity children, reusing each course's boundary schedule, and
  removing allocations from segment lookup preserved event ticks and the query
  checksum. At six planner workers, median event processing fell from 689 ms
  to 100 ms and allocations fell from 1,579.13 MiB to 2.84 MiB.
- Twelve detached planner workers solved the 3,000 locked-duration routes in
  1.40 s median on the test PC. `scripts/Verify.ps1` passed 291 xUnit tests and
  11 client tests, formatting, lint, renderer loading, and production bundling.
- The 10,000-ship scale run verified 30,000 arrivals and 10 million queries.
  Event processing reached 9.62 s median with 70,800 staggered advances.
  The next scheduling experiment should target the repeated fleet scans for
  potential free-coast gravity changes. [Issue #41](https://github.com/Docbuchanan84/Quasar/issues/41)
  tracks that follow-up. The benchmark build was also published to the private
  preview with a verified backup and an exact paused campaign restore.

## 2026-11-10 — Courses across gravity systems

- The owner clarified that the computer must plan between locations across
  gravity systems and rebalance unlocked course controls. Callisto was blocked
  by a single-primary guard, despite the starting torch's capability.
- Finite departure and braking burns now support primary changes inside RK
  steps. Analytical coasts use continuous SOI detection and actual-interval
  surface clearance. Full forward arrival tolerances remain 10 m and 1 mm/s.
  Tight-orbit departures use damped shooting. A near-full-thrust adjustment
  aligns exact rocket-equation burn impulses with integer clock ticks.
- All 40 modeled destinations returned verified routes from the starting state
  in a disposable sweep (0 failed; maximum observed 4.021 s). Orbit-to-moon,
  moon-to-planet, station and outer-system routes are covered. This is measured
  fixture coverage, not a promise that every fuel/lock/geometry combination is
  feasible. Searches stop after four seconds and retain completed candidates;
  bounded caches support repeated slider requests.
- Reserve edits retain the requested minimum while asynchronous results arrive;
  actual remaining fuel is reported separately. This prevents a completed
  calculation from moving the control during an ongoing edit.
- High-reserve recalculations probe fuel-appropriate durations before polishing
  a previous fast route, so the bounded search retains a viable slower option.
- Checkpoint v7 rebuilds transitions and validates primary, fuel and history.
  Versions 1–6 remain readable. Callisto regressions cover execution, momentum,
  cancellation around every boundary, HTTP restart and Continuous interrupts.
- `scripts/Verify.ps1` passed 291 xUnit tests and 11 Node checks, formatting,
  lint, renderer loading and production bundling. Disposable Chromium passed
  Callisto's linked controls and locks, exact confirmation, 3D review and
  393 px portrait layout. The existing course browser scenario also passed.
  Physical iPhone validation remains separate.
- The live Google design record was read on 10 November (title and revision
  verified); its earlier release summary is historical. It was not modified.
- PR review found two edge cases: small-body insertion presets must fit inside
  the destination SOI, and zero-GM stations need the explicit 10 km approach
  fallback. Both are corrected, with six focused regressions covering Bennu,
  Deimos, Phobos (including HTTP) and both stations.

## 2026-11-10 — Starting Pathfinder exploration torch

- Every new campaign starts Pathfinder with the exploration torch and 20,000 kg
  of reaction mass. The owner requested this as the default, replacing the
  chemical starter. Existing checkpoints retain their serialized equipment.
- Explicit chemical fixtures preserve the existing exhaustion, low-reserve,
  finite-course cancellation and restore regressions. New-game tests execute
  Mercury, Venus and Mars approaches from both the initial epoch and two hours
  later; HTTP tests create two campaigns and plan Mars without a refit.
- `scripts/Verify.ps1` passed 261 xUnit tests and 11 Node checks, formatting,
  lint, renderer checks and the production build. Both disposable browser
  scenarios passed: linked controls and locks, exact order confirmation,
  Continuous interrupts, arrival wording, 3D review and a 393 px portrait
  layout. Actual iPhone validation remains separate. The planner still uses
  the existing bounded single-primary model and does not support every route.

## 2026-11-10 — Exploration torch and linked course controls

- The owner requested useful routes for Pathfinder, a torch-like drive, and
  linked controls with locks. A paused-coast refit supplies 300 kN thrust,
  1,000 km/s exhaust velocity and 20,000 kg of reaction mass. The client uses
  the installed capability without the previous 25 km/s limit.
- Automatic courses support burns up to one day. Full forward arrival checks
  retain their tolerances while refinement can continue around tick rounding.
  The torch supplies executable Mercury, Venus and Mars approaches from the
  tested two-hour starter state. Gravity handoffs remain outside this planner.
- Travel time and minimum reserve adjust together. Locks preserve constraints,
  and conflicting constraints disable order confirmation. The chosen adjusted
  route uses the existing exact-preview confirmation contract.
- `scripts/Verify.ps1` passed 257 xUnit tests and 11 Node checks. Disposable
  Chromium verified refitting, linked controls, conflicts, exact confirmation,
  3D review and a 393 px portrait layout. Long-burn cases cover fuel spending,
  cancellation and checkpoint restore.

## 2026-11-10 — Propulsion-aware automatic courses

- The private release of `65def4c` verified a restored v5 legacy course, a
  disposable finite Earth approach, its 10.141 kg reserve warning, and the
  advisory fixed-duration endpoint. The stopped save directory was backed up.
  Merged-main checks passed 250 .NET and 11 client tests.
- [Issue #28](https://github.com/Docbuchanan84/Quasar/issues/28) makes automatic
  course confirmation depend on the installed engine, current mass and fuel,
  and forward verification of the requested arrival state.
- The course panel shows departure and braking burns, propellant cost and
  reserve, and arrival conditions. The bounded search supports direct
  approaches and same-primary Earth or Moon orbit presets.
- Finite courses interrupt at burn boundaries and coast from the state
  achieved at final cutoff. Checkpoint v6 restores the same active course and
  remaining propellant across departure, coast, and braking.
- `scripts/Verify.ps1` passed 236 xUnit tests and 11 Node checks. The focused
  planner, confirmation, and HTTP restart run passed 19 cases. Disposable
  Chromium covered feasibility, exact selected-route confirmation, desktop
  2D/3D review, and a 393 px portrait viewport. All seven disposable campaign
  browser phases passed. The next phone check is a
  complete approach from preview to final cutoff on the physical device.
- The merge review added coverage for JSON restore and cancellation at burn
  boundaries, executed orbital insertion, Continuous interrupts, and the search
  evaluation ceiling. `scripts/Verify.ps1` passed 244 xUnit tests and 11 Node
  checks. The review found two remaining issues in PR #34. Legacy orders can
  bypass fuel accounting in a propulsion-equipped campaign, and one-second
  powered samples can miss a brief gravity boundary crossing.
- The follow-up closes both order paths for equipped ships and verifies powered
  clearance between samples. The fastest stock Earth approach displays its
  10.141 kg reserve and a warning below 1% of departure propellant. Approach,
  orbital insertion, and legacy arrival have distinct clock and history labels.
- `scripts/Verify.ps1` passed 250 xUnit tests and 11 Node checks. Chromium passed
  the course flow on desktop and at 393 px and all seven legacy campaign phases
  with a checkpoint written by the pre-fix server. On the same workstation,
  warm Earth preview p95 fell from 21.2 to 14.4 ms and the 3 kN fixture from
  260.9 to 45.8 ms. These are fixture measurements.

## 2026-11-10 — Automatic SOI crossing audit

- Integrated host-owned Continuous play from PR #32. An automatic primary
  change stops the run and appears in the clock notice and event history.
- Replaced one-minute sampling with acceleration-bounded subdivision. A
  500 km/s Earth grazing fly-through penetrates for under one second with both
  minute endpoints outside. Tests cover that entry, brief exit near apoapsis,
  tangencies, overlapping spheres, coincident arrival and entry, inertial
  continuity, and equal results after resuming to the same tick in large or
  small advances. The high-speed case also exposed and fixed hyperbolic
  propagation overflow when seeding the solver bracket.
- SQLite tests restored formats v1–v5. The coast prediction horizon accepts
  30 days exactly and explicitly rejects the next tick.
- A 30-day event-free advance with 1,000 eligible coasts took 5.785 ms median
  in Release, down from 66.996 s with the minute scan. The
  [trajectory notes](SPACECRAFT_TRAJECTORIES.md#thirty-day-automatic-coast-benchmark)
  include the smaller fleets, fixture and scheduling opportunities.
- `scripts/Verify.ps1` passed with 232 xUnit tests and 11 Node checks.
  The focused physics, SQLite, and HTTP run passed 88 tests. Seven disposable
  Chromium phases passed on desktop and at iPhone dimensions. They covered a
  save written by the previous v4 host, v5 saves and recovery, the prediction
  limit, the SOI notice after reconnect, and body-center arrival.

## 2026-11-10 — Orbital reference frames and target states

- [Issue #27](https://github.com/Docbuchanan84/Quasar/issues/27) adds read-only
  orbit, station, and spacecraft targets. Existing orders and arrivals carry
  the body-center label.
- Eligible free coasts change primaries at bracketed Laplace SOI crossings.
  Position and velocity are preserved, and v5 checkpoints retain eligibility.
  Legacy free coasts retain their stored primary.
- `scripts/Verify.ps1` passed with 222 xUnit tests. Disposable Chromium verified
  the target endpoint, preview and explicit confirmation, arrival wording at
  desktop and phone widths, and save/restart. Physical iPhone testing remains open.

## 2026-11-10 — Continuous play through browser disconnects

- Private release `347acc4` restored the paused checkpoint. In a disposable
  campaign, Continuous advanced 32 simulated seconds over eight wall-clock
  seconds with Chromium closed. Stop held the clock after reopening.
- The host advances Continuous play through phone lock, tab closure, and lost
  connections. Stop from a connected browser or a game interrupt pauses it.
  Once still advances one selected interval, with interrupts able to end it early.
- The clock shows the interrupt message and simulation time, including on
  reconnect. Event history retains the event. Phone push delivery remains open.
- `scripts/Verify.ps1` passed with 211 xUnit cases and 11 Node checks. The
  disposable HTTP test ran for six seconds without browser requests and stopped
  the run using a different client and an older snapshot.
- An iPhone-sized Chromium session advanced exactly five seconds in Once,
  disconnected during Continuous play, then showed the exact burn cutoff at
  35 seconds after reconnect and reload. The broader campaign browser script
  stopped at an outdated course-form selector before reaching its arrival check.

## 2026-11-10 — Finite-thrust burns

- The first [issue #26](https://github.com/Docbuchanan84/Quasar/issues/26)
  slice computes a full-thrust segment under central gravity using Pathfinder's
  installed propulsion and decreasing mass. RK4 uses one-second steps anchored
  to ignition, with a partial final step through physical depletion.
- Timed cutoff and exhaustion interrupt both Once and Continuous processing.
  Manual cutoff preserves position and velocity, and the inspector reports
  current propellant. Checkpoint v4 restores the active burn and re-enqueues its
  completion boundary, addressing the missed restore event identified in PR #19.
- `scripts/Verify.ps1` passed with 215 xUnit tests. Disposable Chromium checks
  at 320 and 1440 CSS pixels covered ignition,
  mid-burn save and host restart, exhaustion at 150 seconds during a 30-day
  advance, manual cutoff, and an impulsive course after cutoff. Physical
  iPhone testing remains open.

## 2026-11-10 — Pathfinder propulsion foundation

- [Issue #25](https://github.com/Docbuchanan84/Quasar/issues/25) gives new
  Solar System Pathfinder ships one test chemical engine and tank. The
  inspector shows C#-derived mass, flow, acceleration, and theoretical delta-v.
- Checkpoint v3 stores the equipment and tank quantity. Versions 1 and 2
  restore without propulsion. Existing impulsive courses retain their flight
  and fuel-estimate behavior.
- `scripts/Verify.ps1` passed with 205 xUnit tests. Disposable Chromium
  checks covered 320 and 1440 CSS pixel widths, preview, order, advance,
  named save and reload, and v2 in-flight restore without equipment.
  Physical iPhone testing remains open.

## 2026-11-09 — System object tree

- Private release `58c8a6b` verified paused campaign restoration and tree
  expansion, station selection, and collapse over private HTTPS in Chromium.
- Replaced the object grid with a collapsible tree based on the campaign's
  orbital hierarchy. Planet rows run from Mercury to Neptune by orbital size.
  Moons stay with their planets, stations appear under Constructed, and small
  bodies have their own branch. Pathfinder stays accessible when Sol is closed.
- Kept tree labels separate from saved object names and reused the existing
  map, inspector, and course selection path.
- `scripts/Verify.ps1` passed. A disposable Chromium session with iPhone
  emulation checked the hierarchy, tap and keyboard toggles, selection, course
  destination updates, and tree widths from 320 to 1024 CSS pixels. Physical
  iPhone validation remains open.

## 2026-11-09 — Course planning release and documentation

- Automatic course planning merged into `main` through
  [PR #21](https://github.com/Docbuchanan84/Quasar/pull/21). The published
  build and the merge use the same gameplay source.
- The private HTTPS preview served the updated client and restored the active
  campaign from the same checkpoint. A portrait browser check verified route
  selection and the maneuver budget control. The owner gave positive feedback.
- Reconciled the public gameplay, checkpoint, hosting, and validation guides
  with the current implementation. Historical results remain in the log.

## 2026-11-09 — Automatic course planning

- Plot Course accepts planets and moons and compares the fastest and lowest
  maneuver-cost routes found within the test budget. The selected preview
  determines the map path and the exact order committed.
- In one disposable-host run from the Solar System starting state, the Jupiter
  search took 2.45 seconds at 25 km/s and 1.02 seconds for the full no-route
  search at 1 km/s. The Moon search took 1.71 seconds at 25 km/s. These are
  local HTTP timings.
- Chromium checked Jupiter and the Moon, including the portrait layout and a
  Moon order in 3D. The automated checkpoint test reloads a committed Moon
  course. Physical iPhone verification remains open.


## 2026-11-09 — Solar System starter

New campaigns use the [Solar System catalogue and test course workflow](SOLAR_SYSTEM.md).
Both views share the authoritative body positions and orbit geometry. The Venus
assist regression checks exact encounter and arrival boundaries through checkpoint
reload. Format 1 Helios checkpoints remain readable.

Local verification passed 192 .NET tests, locked restore, formatting, renderer
checks, client tests, and the production build. The disposable API test passed
all nine intervals. Chromium checked the new campaign in desktop and iPhone 17
Pro emulation. Physical-device testing is still pending.


## 2026-11-08 — Private campaign release

- PR #17 merged as `f86ffd2` and passed main Verify. Published the merged
  build to the existing private Tailscale route. The prior release, deployment
  metadata, and read-only snapshots of the in-memory lab were retained privately.
- A disposable preflight created a paused campaign and confirmed the exact
  build ID. On the live route, the homepage, JS bundle, campaign status, and
  first-run screen loaded. The campaign library started empty and autosave
  was enabled. The Tailscale routing configuration was preserved.
- Physical iPhone Safari gameplay feedback is pending. See the
  [campaign workflow](CAMPAIGN_LIFECYCLE.md) and [rollback guide](HOSTING.md).

## 2026-11-08 — Campaign controls and restart verification

- [Issue #13](https://github.com/Docbuchanan84/Quasar/issues/13) adds New Game,
  Continue, retained manual saves, and checkpoint selection. The browser
  requires confirmation before replacing the active world, reports durable
  saves and recovery failures, and refreshes the authoritative map and
  controller state after a campaign switch.
- Disposable Chromium and SQLite regressions cover exact halfway restore,
  subsequent orders, cancellation, completed arrival, corrupt checkpoint
  recovery, and incompatible schema rejection. See the
  [campaign lifecycle](CAMPAIGN_LIFECYCLE.md) for commands and the
  [hosting guide](HOSTING.md) for release and rollback.
- Full verification passed 187 xUnit and 11 Node tests, formatting, lint,
  and the renderer/build checks. A disposable release publication preserved
  the hashes of all four save artifacts. Git ignores campaign databases,
  sidecars, and last-played markers.
- Physical iPhone campaign validation remained pending at implementation handoff.

## 2026-11-08 — Campaign lifecycle and crash recovery

- Implemented [issue #12](https://github.com/Docbuchanan84/Quasar/issues/12)
  from `72290c3` after PR #15 merged. The System Lab host restores the last-played
  campaign, creates separate campaigns, and supports manual saves, listing,
  explicit load, and Continue. A replacement always pauses and invalidates the
  previous session, preview plans, and controller lease.
- The default is one dirty recovery autosave per 300 seconds of real time.
  Captures are detached before disk I/O, and SQLite checks the observed head on
  every commit. Verified older checkpoints and independent backups support
  recovery. Failed recovery leaves an explicit error and the original data.
- `scripts/Verify.ps1` passed 186 xUnit tests, including 24 new lifecycle and HTTP
  tests, plus 11 Node tests, formatting, lint, and renderer/build checks.
  `scripts/Test-SystemLabApi.ps1` passed against a separate disposable server.
  Tests used temporary storage and included killing an isolated server process.
  Campaign validation ran entirely on disposable servers.
- Next is the [issue #13](https://github.com/Docbuchanan84/Quasar/issues/13)
  save/load UI using the [campaign API contract](CAMPAIGN_LIFECYCLE.md).

## 2026-11-08 — SQLite campaign checkpoint storage

- Implemented [issue #11](https://github.com/Docbuchanan84/Quasar/issues/11)
  on `codex/sqlite-save-storage` from `35b5b2c`. The host-side store persists
  the existing checkpoint bytes, validates SHA-256 and detached restore, and
  commits the checkpoint, sequence, and recovery rotation together.
- Named saves survive rotation. Recovery retains five checkpoints by default.
  Schema upgrades are forward-only. Verified SQLite backups include committed
  WAL data, retain prior copies, and restore under a new campaign ID so a
  damaged original remains available for inspection.
- `scripts/Verify.ps1` passed 162 xUnit cases, including 24 SQLite integration
  cases, plus 11 Node cases, format, lint, and production and renderer checks.
  An isolated run of `Publish-HostedApp.ps1` preserved the SHA-256 hashes of
  disposable campaign and backup files and included the native SQLite library.
- Next is [issue #12](https://github.com/Docbuchanan84/Quasar/issues/12). See
  [the storage API and lifecycle handoff](SQLITE_PERSISTENCE.md).

## 2026-11-08 — Versioned headless simulation state

- Implemented issue #10 on `codex/save-state-contracts`. The immutable version
  1 checkpoint retains catalogue definitions and epochs, spacecraft motion,
  solved conics and burns, exact pending boundaries, and ordered lab history.
  The UTF-8 codec writes Int64 values as decimal strings.
- Restore validates a detached world and rebuilds the live boundary queue. It
  preserves midflight and cancelled-coast physics and prevents consumed
  patches and arrivals from firing again. The private host and shared design
  record were outside the change.
- Verified with `scripts/Verify.ps1` (138 xUnit cases, including 39 checkpoint
  cases, plus 11 Node cases, format, lint, and production/renderer build checks).
- Next is [issue #11](https://github.com/Docbuchanan84/Quasar/issues/11) after
  merge. See [simulation state](SIMULATION_STATE.md) for the version 1 API and
  the SQLite checkpoint handoff.

## 2026-11-08 — Course release deployment and documentation

- PR #8 merged as `a3a052f` after passing CI and was published through the
  existing private preview. The release restart reset the in-memory lab. Prior
  releases and rollback metadata were retained. Private HTTPS returned the
  updated client, readiness, and a 65-point Iris course preview.
- Reconciled the player guide, simulation and HTTP contracts, hosting, milestone,
  test, and source records with the deployed code. The live Google Game Design
  Record now summarizes the current release near the top and keeps the earlier design and
  Task 002 evidence as historical context. The scoped native edit was verified
  by revision readback, headings, and links.
- Current course and 3D validation on the physical iPhone 17 Pro remains open.

## 2026-11-08 — Agent 4 course plotting and map integration

- Created isolated `codex/course-plotting` from navigation `a8190fe`; integration
  commit `6a09985` merges Agent 3 `afe1ca4` (including Agent 2 `2f79207`) while
  retaining all expanded time settings and newer gesture/camera behavior.
- Added the ship → Plot Course → planet selection → preview/adjust → Issue Order
  workflow. Preview cancellation is local. Explicit confirmation uses a bounded
  server token for the exact reviewed solved plan; stale/evicted/cross-instance
  tokens fail without movement. Existing direct API compatibility is preserved.
- Both maps display the same sampled paths, departure markers and future arrival
  markers with distinct preview/committed styling. The panel exposes physical
  data actually supplied by planning, approximate sampled distance, unavailable
  fuel and feasibility/model warnings. No client-side physical integration.
- Improved map reuse: event-driven Pixi redraw/retained symbols, linear hit scan,
  stable course references, Babylon object reconciliation and batched/cached DOM
  label projection. A 1,000-object synthetic check identified layout thrashing;
  fixing repeated layout reads reduced one two-button desktop automation sample
  from 2,271 ms to 326 ms. This is not a sustained performance/capacity claim.
- `scripts/Verify.ps1` passed: 99 xUnit cases, nine navigation and two coordinate
  Node cases, locked restore/build/format, frontend lint, renderer package/bundle
  checks and production build. The existing large lazy Babylon chunk warning
  remains. New tests cover preview isolation, exact commit, token lifetime and
  mapless long-jump arrival. Updated the older interval test for gravitational coast.
- Playwright CLI passed 22 course checks and 38 desktop/native Chromium
  touch navigation checks on isolated `:5094` / Vite `:5174`. Synthetic 1,000-object
  rendering/zoom/reset passed with zero planning calls or page exceptions. Desktop
  and 393 × 852 panel screenshots were visually reviewed; no horizontal overflow.
  Physical-iPhone/Safari and sustained large-world measurements remain open.
- Live **Quasar — Game Design Record** read verified on 8 November 2026; no shared
  document edit was requested/performed and write access was not tested. Updated
  README, decisions, plan, map/service contracts and [COURSE_PLOTTING.md](COURSE_PLOTTING.md).
- Owner subsequently authorized consolidation of Agents 1–5. Prerequisites are
  merged through integration PR #7 before this course branch is pushed against
  main. No force-push, private deployment, live-world reset, runtime dependency,
  system reconfiguration or private-source publication. Original OneDrive checkout
  remains on its navigation branch.
- Repeated browser remount/resize testing caught Pixi boolean-true cleanup releasing
  global batch pools still used by a replacement asynchronous initialization.
  Explicit app-local destruction preserves shared pools; a repeated StrictMode
  remount/resize regression now passes alongside all existing gesture checks.
- Next: owner physical iPhone 17 Pro validation of plotting/confirmation and both
  maps, with browser/OS versions. No new product/architecture decision is pending
  for the implemented scope; fuel/fleet/waypoint support remains future work.

## 2026-11-08 — prerequisite integration for Agents 1–5

- Owner explicitly requested coherent merging of all five recent agent tasks,
  with latitude to adjust conflicts. Consolidated the System Lab baseline,
  Agent 2 celestial service, Agent 3 spacecraft movement, Agent 1 time expansion
  and Agent 5 navigation before publishing Agent 4 course plotting separately.
- Preserved shared XYZ transforms/reference geometry, authoritative trajectory
  samples and gravitational movement, all nine time intervals, gesture-safe
  selection and the corrected Z-up 3D camera/focus controls. Retained both sets
  of frontend verification scripts when resolving package/script conflicts.
- Updated the interval regression and HTTP smoke script: an unordered ship now
  coasts under gravity. Exact clock checks compare positions with the existing
  authoritative future query instead of expecting stationary/Idle state.
- Verification and branch/PR publication recorded in AGENT_INTEGRATION.md.
  No runtime dependency or new product decision. Hosted game unchanged.

## 2026-11-08 — Agent 3 spacecraft trajectories and movement

- Inspected the checkout and Agent 2 working tree as well as their commits; both
  were clean before task changes. No fleet/engine/mass/fuel model exists. Created
  `codex/spacecraft-trajectories` in an isolated worktree from Agent 2's `2f79207`;
  navigation/time-control branches and the owner's running hosted world are untouched.
- Added separate pure Lambert planning, universal-variable gravitational coasts,
  immutable committed execution plans, event-ordered advancement, cancellation
  retaining momentum, explicit parent/child SOI-patched legs, delta-v budgets and
  future fuel-estimation adapter. No frame integration or new runtime dependency.
- Integrated read-only preview/state APIs and same-origin revision-checked
  travel/cancel commands. The lab begins on a gravitational coast and uses
  six-hour impulsive transfers. Both maps draw server samples from the same conics.
  Corrected course status messaging. Fixed planets and abstract rendezvous remain
  lab limitations, explicitly documented in SPACECRAFT_TRAJECTORIES.md.
- Verified `scripts/Verify.ps1`: 64 xUnit cases pass, zero build warnings/errors,
  .NET format, frontend lint, renderer loading/browser bundling, two coordinate
  tests and production TypeScript/Vite build. Existing lazy 3D chunk-size advisory
  remains; it is not a measured GPU result.
- Isolated port-5093 HTTP tests passed: Agent 2 celestial contract, all 65 trajectory
  samples equal authoritative position/velocity queries, preview leaves revision/
  world/history unchanged, cancel/replan, invalid inputs, origin denial, exact
  tick strings and arrival interruption with no maps open.
- Chromium smoke checks rendered curved routes in Pixi 2D and Babylon 3D,
  advanced one hour and cancelled without changing position/speed at cancellation;
  desktop and 393x852 layouts inspected, zero browser console errors. Screenshots
  remain ignored under output/playwright. This is not actual iPhone validation.
  Disposable browser/host were closed; the live host was not redeployed.
- Preliminary Release measurement, 1,000 ships sharing one plan: cold solve
  8.925 ms, 1,000 position queries 1.085 ms, first no-event advance 2.065 ms,
  simultaneous arrivals 1.030 ms. Not a capacity guarantee; JIT/shared route limit it.
- Live Google design record read verified (title and headings) on 8 November.
  Edit tool available, write execution untested; no external design-record edit.
  Physics is task-scoped, not approval of n-body, finite-thrust or automatic route
  search. Fuel remains unavailable. Next: define propulsion/mass data before
  fuel spending/finite thrust. Review this branch against Agent 2's branch.

## 2026-11-08 — Agent 2 celestial mechanics and position service

- Added immutable celestial definitions/state vectors, pure elliptic Keplerian
  propagation and simulation-owned hierarchical queries. Explicit km, km/s,
  radians, GM and signed ticks; analytical velocity, derived periods and
  approximate Laplace SOI. No runtime packages, per-second motion loop or UI
  authority. Catalogue replacement invalidates descendants/derived metadata.
- Integrated lab snapshots and a read-only arbitrary-time HTTP query. Kept fixed
  lab planets/travel behavior; moving-target orders/course plotting remain outside
  scope. Both maps share scaling/projection/reference geometry.
- Used an isolated worktree from `8c1a722` to preserve simultaneous unrelated
  time-control/map work. Branch `codex/celestial-mechanics`; no hosted session
  restarted or republished.
- Verification: 48 xUnit cases passed, including 27 new celestial cases; full
  `scripts/Verify.ps1` build/format/lint/renderers, two coordinate tests and
  frontend build passed. New celestial and existing System Lab HTTP smoke passed
  on isolated loopback 5091. A first coordinate assertion exposed ordinary
  multiplication/division rounding and was corrected to use a tolerance.
- Measured 10,001 bodies across 20 uncached extreme-time bulk queries at
  133.035 ms total in a warmed Release run here; tested a 10,000-level hierarchy
  without recursion. Synthetic headless results, not phone/rendering capacity.
- Read live Game Design Record on 8 November 2026 (revision prefix `AHj4eMQHPFgN`).
  Early pre-production prose is historical relative to its Task 002 update.
  Write tools present; write access untested and external record unchanged.
- DECISIONS distinguishes requested scope from reversible choices;
  [CELESTIAL_MECHANICS.md](CELESTIAL_MECHANICS.md) documents interfaces and limits.
- Next task: recoverable versioned save/load including celestial elements/epochs.

Keep concise entries for completed work. Include the date, result, validation,
decisions/pending questions, and one next step. Commit the entry with the related
change so Git history and notes remain connected. This is an implementation log;
the owner's shared Google Doc remains the design discussion record.

## 2026-11-08 — Public repository and version-control foundation

- Owner approved a public GitHub repository and explicitly chose MIT licensing.
- Prepared `main`, a reproducible CI verification workflow, contribution guidance,
  and this ongoing development log. Actions are pinned to reviewed commit SHAs.
- Separated private deployment addresses, owner-only source access, and full
  document snapshots from the public source. Local copies remain recoverable.
- Existing foundation: headless C#/.NET 10 library; ASP.NET serving a built React
  skeleton and read-only health endpoint; React/Babylon.js/PixiJS approved roles.
- Mobile play is a pillar; the owner confirmed the private skeleton on iPhone 17
  Pro. No simulation clock, game-state API, maps, or persistence exists yet.
- Validation: local build/format/lint/type/bundle and renderer checks pass. The
  initial [GitHub verification run](https://github.com/Docbuchanan84/Quasar/actions/runs/42510877465)
  passed on a fresh Windows runner. Anonymous Git access and connected-plugin
  README readback were verified; the working branch tracks its GitHub remote.
- Repository controls: PRs and passing up-to-date `verify` checks are required on
  `main`, including for the owner; force-push/deletion are blocked. Squash merging
  and merged-branch cleanup are enabled. Secret scanning/push protection and
  dependency vulnerability alerts are enabled. A solo owner is not required to
  obtain an impossible self-approval.
- Limit: private hosting currently uses a foreground process; unattended startup
  remains unresolved. The simulation test project has no behavior tests yet.
- Next implementation task: the minimal headless universe clock with focused
  behavior tests. Durable private hosting is a separate operational follow-up.

## 2026-11-08 — Task 002 System Lab

- Replaced the clock-only milestone with the owner's requested playable vertical
  slice: Helios, Iris, Nereid, and Pathfinder; fixed identities and true XYZ state.
- Added headless analytic travel, retargeting, checked elapsed time, exact arrival
  history/interrupts, and snapshots independent of web/rendering packages.
- Added a serialized in-memory host session and same-origin JSON HTTP boundary.
  Once/Continuous Play processes selected intervals; Stop cannot lose to a tick.
  The browser control lease expires after five seconds without renewal.
- Added shared React selection/inspection/orders/history, lazy Pixi/Babylon maps,
  pan/zoom/rotation/selection and explicit touch controls, illustrative surface
  inset, hidden-view cleanup, no unchanged Pixi redraws, and map-load recovery.
- Validation: `scripts/Verify.ps1` passed: 21 xUnit cases, zero .NET warnings/errors,
  formatting, frontend lint/type/build, and renderer loading/bundling. Vite's lazy
  3D chunk warning remains (~1.09 MB raw/~265 KB gzip); no runtime packages added.
- `scripts/Test-SystemLabApi.ps1` passed against isolated loopback 5090 and deployed
  private HTTPS: snapshots, one-shot execution, invalid input, stale revision,
  origin/content-type rejection, no-store, and unknown API 404.
- Browser checks passed on actual Chromium renderers: order/hour advance, arrival,
  Once/Continuous/Stop, refresh retention, shared inspector XYZ, both canvas/mesh
  selection, camera controls, reference toggle, eight view switches with one
  canvas, illustrative surface, offline lease expiry/reconnect, and map-import
  failure containment/reload. Desktop and 402/320 px portrait plus landscape
  layouts had no horizontal overflow. Screenshots were visually reviewed.
  Deliberate offline and blocked-map tests generated expected network errors;
  ordinary loaded views had no browser warnings/page errors.
- Measurement: 100,000 idle 30-day C# advances took 6.366 ms locally (Release test).
  This demonstrates the tested analytic path, not a universe-scale guarantee.
- Deployed using existing publication/Stop/Start scripts. Release retained outside
  the checkout with previous releases and pre-task deployment metadata preserved.
  Health reports system-lab over private HTTPS; deployed orders/clock/3D and shared
  XYZ were checked. Tailscale configuration compared equal before/after; other
  services/routes were untouched. Hosting remains a managed foreground session.
- Shared design source: live Game Design Record read on 2026-11-08. The authorized
  progress update is recorded there; private links/snapshots remain excluded.
- Approved scope: System Lab and Once/Continuous controls. Provisional: stationary
  bodies, 25 km/s straight-line travel, reference guides, runner cadence and lease.
  No scheduler, persistent save format, calendar, database, or terrain model selected.
- At implementation handoff: actual iPhone 17 Pro gameplay/rendering/touch/lifecycle
  checks and exact iOS/browser version were pending. The subsequent owner check
  below confirms basic portrait 2D use; broader device coverage remains open.
  No functional blocker for the deployed lab; phone capacity remains unmeasured.
- Next: small versioned save/load with atomic writes and recoverable backups.

## 2026-11-08 — Owner phone acceptance and documentation follow-up

- The owner reported: "It looks so good already and works just how I want" and
  requested a thorough documentation update, supplying two phone screenshots.
- Recorded actual-device evidence separately from automated tests and the owner's
  broader acceptance: portrait 2D tactical rendering, connected host, selected
  Pathfinder, stopped/processing Continuous controls, and changing position/depth.
  The two visible clocks differ by five simulated minutes; no wall-clock/GPU
  performance is inferred. Neither image shows 3D or an arrival/gesture sequence.
- Preserved original screenshots and SHA-256 provenance under ignored source
  evidence. Private address/browser content was not staged or published.
- Reconciled README, mobile/frontend/hosting/setup guidance, source index,
  implementation contracts, milestones, decisions, and agent handoff guidance.
  Removed stale current-tense claims that maps/game endpoints do not exist.
- Marked Task 002 implemented/deployed and its initial phone experience accepted.
  Provisional physics/time mechanisms remain provisional; the feedback does not
  authorize a new feature or settle permanent architecture.
- Recorded the owner-requested post-deployment reset: only Quasar restarted;
  verified zero clock, paused, ship idle, four objects and one initial event.
  Later owner play is preserved; this documentation work does not reset the host.
- Implementation CI passed for `32d45a8`:
  [run 42517246183](https://github.com/Docbuchanan84/Quasar/actions/runs/42517246183).
  Follow-up documentation is on [PR #2](https://github.com/Docbuchanan84/Quasar/pull/2);
  consult its live checks/merge status rather than treating a dated note as current.
- Updated the shared Google Game Design Record with the owner's acceptance,
  screenshot observations, and narrowed open device checks; readback verifies
  the change. This was an explicit documentation request, not a dummy access edit.
- Validation for this follow-up: documentation/link/status consistency, screenshot
  copy hashes and Git-ignore checks, staged privacy/whitespace review, and PR CI.
  No new runtime behavior tests or deployment are needed for documentation only.
- Still open: exact iOS/browser versions, physical-phone 3D, full gesture/order/
  arrival flow, landscape/scaling, lock/app-switch recovery, cellular-only access,
  measured capacity/heat/battery, save/load, and unattended host startup.
- Next development task: recoverable versioned save/load; no Task 003 work started.

## 2026-11-08 — White-screen report / stopped-host recovery

- Owner reported a white screen after previously successful phone play.
- Inspection found no running Quasar/.NET host process and loopback 5080 refused
  connections. Serve routes still targeted their existing ports. The host log
  contained no termination cause; the reason for process exit is unconfirmed.
- Started the existing published release with Start-HostedApp.ps1. No source,
  release, Tailscale, startup-service, or system configuration change was needed.
- Verified private HTTPS page/health/snapshot responses, stage system-lab, four
  fixture objects, paused clock at zero, and rendered browser controls/map. The
  browser reported zero console warnings/errors during this recovery check.
- State from the stopped process was already lost: the lab is in-memory. Recovery
  started the fixture; it did not restore the owner's earlier session.
- Remaining availability limitation: hosting still depends on a managed foreground
  process. No permanent unattended supervisor was installed. Startup reliability
  now warrants an operational follow-up before relying on continuous access;
  recoverable save/load remains the next game-development task.

## 2026-11-08 — Repeat outage / phone download prompt

- The owner still saw an empty page and supplied a phone screenshot offering
  `document.txt`. Inspection again found no host process; Serve returned empty
  502 responses for `/` and `/index.html`, with no Content-Type. Healthy HTML was
  not being served. The exact phone browser download handling remains unproven.
- The previous agent-managed foreground start had not remained available. Launched
  the existing Start-HostedApp.ps1 in its own separate visible PowerShell console
  through the approved GUI launch, and verified the host is its child process.
  The console remains open for the owner to see/control. No hidden service,
  scheduled task, auto-start, release rebuild, or Tailscale change was introduced.
- Verified private HTTPS page status 200, Content-Type text/html, no attachment
  header, referenced JS/CSS status 200 and correct MIME types, health ready,
  and browser map/controls with zero warnings/errors. Another fresh navigation
  was supplied to bypass the old failed phone navigation/download prompt.
- Updated hosting/setup guidance to require a separate visible terminal instead
  of relying on a temporary agent command. The already-stopped in-memory world
  could not be recovered; a fresh fixture starts with the host.
- The owner opened the fresh navigation and confirmed "Game loads now" on the
  phone. This confirms recovery of the reported blank/download experience.
- Still open: persistence and durable unattended supervision. Keep the host
  window open in the meantime; this is not a Windows service or reboot recovery.

## 2026-11-08 — Expanded simulation time controls

- Added 5 seconds, 30 seconds, 5 days, and 15 days in ascending order to the
  existing native selector and server duration validation. Retained all five
  earlier intervals, the one-hour default, and numeric seconds in the API.
- Inspection confirmed that the authoritative C# clock already uses checked
  integer ticks, analytic movement from departure state, and exact arrival
  interruption. These paths need no change or per-second/frame processing.
  Arrival still stops early and discards unused time; Play starts a fresh interval.
- Extended simulation/session coverage to 51 passing cases, including all nine
  intervals, 1,800 repeated advances with interval changes, matching movement and
  event history, short/long arrival boundaries, Once/Continuous, Stop/Play resume,
  paused wall-clock time, lease expiry, and invalid duration atomicity.
- `scripts/Verify.ps1` passed: locked restore, Release build (zero warnings/errors),
  all 51 xUnit cases, .NET formatting, frontend lint, renderer loading/bundling,
  TypeScript and production build. Existing large lazy 3D chunk warning remains.
- `scripts/Test-SystemLabApi.ps1` passed against an isolated loopback 5090 host;
  it now checks every interval and transitions through the real HTTP runner.
- Playwright/Chromium checks passed for selector values/labels/order, exact Once
  advances for all nine intervals, all four new Continuous/Stop/resume flows,
  exact arrival interruption, and desktop/402/320 px layouts. Screenshots were
  visually reviewed at 320 px; no page errors, console errors, or warnings.
  Browser artifacts remain ignored. This is not a new physical-iPhone check.
- Live Google Game Design Record read verified its title and time/System Lab
  sections on 8 November 2026. Its existing arrival/Stop/analytic semantics agree
  with this extension. Edit tooling is exposed; no write was attempted because
  this task does not explicitly request a shared-document update.
- No dependencies, simulation schemas, or save formats changed; the lab still
  has no persistent save/load. The running private host and its in-memory play
  state were preserved. Only the isolated verification host was started/stopped.
- Publication uses a focused branch stacked on the unmerged Task 002 PR #2;
  no merge, force-push, deployment, or private-source publication is performed.
- No implementation blocker or new architecture choice. Next: recoverable
  versioned save/load under a separately scoped task.

## 2026-11-08 — Simplify map navigation and repair 3D camera controls

- Implemented the owner's navigation task in `SystemMap.tsx`, `SpaceMap.tsx`,
  `mapGestures.ts`, `spaceCamera.ts` and map styles. Removed four directional
  buttons from both views and the redundant 3D rotate-step button. Kept compact
  zoom alternatives, consistent **Reset View**, and added **Focus Selected**.
- Diagnosed default Y-up versus Quasar's XY/Z frame, fixed-distance pan speed,
  origin-only orbit pivot, persistent motion after Reset, and tap/drag ambiguity.
  Use Z-up, screen-scaled panning, proportional/natural bounded zoom, reduced
  orbit inertia and explicit selected-object focus/follow. Panning/two-finger
  navigation releases follow while preserving selection. No renderer replacement.
- Shared gesture intent tracking protects selection from jitter, drags and pinch
  handoff; cancellations/lost capture/blur clear the gesture. Babylon retains its
  camera input/capture/math; Pixi retains its Pointer Events path. Browser testing
  also caught Babylon's attach-time bridge overwriting a prepended middle-button
  pan entry; the corrected mapping has an attachment regression test.
- Visual review also corrected the 3D home angle so positive X points right,
  matching the 2D home view. A projection-direction regression assertion covers it.
- `scripts/Verify.ps1` passed: locked restore, Release build (zero warnings/errors),
  51 xUnit cases, .NET formatting, frontend lint, renderer loading/bundling,
  **nine new Node/Babylon navigation tests**, TypeScript and production build.
  The existing lazy 3D bundle-size warning remains; no new runtime dependency.
- Playwright CLI passed **37 browser checks** on real Pixi/Babylon canvases:
  desktop mouse orbit/pan/wheel/jitter/reset/focus, native Chromium touch tap,
  swipe, two-finger pan, pinch/handoff/cancel, shared selection, course/reference
  overlays and following a moving ship. Tests used an isolated loopback 5092 host.
  Desktop and 393 × 852 screenshots were visually reviewed; artifacts are ignored.
  The production build also rendered both maps and exercised 3D focus/reset in
  Chromium against that isolated host without page errors.
  These are not physical-iPhone/Safari tests or measured GPU capacity claims.
- Updated README, frontend/mobile/setup guidance, approval and plan records, and
  [MAP_NAVIGATION.md](MAP_NAVIGATION.md) with control mappings, diagnosis and
  reproducible checks. The live Google Game Design Record was read on 8 November
  2026 (title/interface/mobile headings verified). Edit tools are exposed but no
  external-document write was requested or attempted.
- Existing time-control work was preserved as the parent commit. Publication is
  a focused stacked PR; no merge, force-push, hosted deployment/restart, system
  configuration change, private-source publication, or live-world mutation.
- No implementation blocker or new product/architecture proposal. Next: validate
  these navigation changes on the owner's iPhone 17 Pro and record its versions.
