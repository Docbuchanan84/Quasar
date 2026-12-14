# Quasar decision record

## Proposed / Implemented Slice — Operations & Orders V1–V2 (Aurora + CMO Coordination Layer) (2026-12-14)

**Status: Implemented and deployed locally on owner's host by explicit owner request; long-term domain expansion (military, medical, salvage, character judgment) remains Proposed/Open.**
Built an authoritative C# coordination layer (`src/Quasar.Simulation/Operations/*`, `SeededCampaign.Operations*.cs`) and iPhone-first React workspace (`src/Quasar.Client/src/operations/*`) documented in [Operations & Orders](OPERATIONS_AND_ORDERS.md):

- **Coordinate without replacing physical simulations:** Operations binds to existing spacecraft trajectory planning (`MovementExecution`), orbital docking/refueling/cargo transfers, planetary routing, logistics transport orders/corridors, facility production, and technology research rather than introducing a monolithic universal simulation class.
- **Capability-driven orders & Future Shadow-State unlocking:** `GetEntityCapabilityProfile` resolves valid actions from live entity hardware/modules and projects draft order steps forward so queued actions (such as `DockAtFacility`) dynamically unlock downstream steps (`RefuelAndService`, `LoadCargo`, `UnloadCargo`, `UndockFromFacility`) before commitment.
- **iPhone-first ergonomics & iOS Safari zoom guard:** Consolidated Ops around 4 primary tabs (`Active`, `Command`, `Missions`, `Plan`) with a slide-up mobile bottom-sheet inspector, enforced `16px` mobile input typography to avoid Safari focus auto-zoom, and added Safari gesture/multi-touch zoom guards while preserving single-finger scrolling and map pointer pan/zoom.
- **Scope guard:** Long-term expansion into combat/military doctrine, character-simulated commanders, corporations/budgets, and automatic medical/salvage incident generators remains unapproved and open for design review.

## Approved — Graph Studio recursive coplanar board nesting (#163) (2026-12-13)

**Status: Approved by owner; implemented and verified (including UI declutter, recursive node trees, touch controls, and Playwright stepper-label fix).**
Extended Graph Studio V2 (`formatVersion: 2`) additively with optional `ParentBoardId` on `GraphBoard` so coplanar boards can nest recursively inside same-layer parent boards without breaking V2 schema compatibility, alongside depth-sorted rendering, recursive visibility/lock inheritance, subtree-preserving moves/deletes, and decluttered authoring controls.

## Approved — Graph Studio V2 multi-board coplanar layers and three-level categorization (2026-12-13)

**Status: Approved by owner; implemented and verified on desktop/CI (pending physical iPhone 17 Pro Safari owner acceptance and separate live deployment authorization).**
Authorized execution of [issue #161](https://github.com/Docbuchanan84/Quasar/issues/161)
following the reviewed Option B architecture documented in
[Graph Studio architecture](GRAPH_STUDIO_ARCHITECTURE.md) and verified in
[Graph Studio verification](GRAPH_STUDIO_VERIFICATION.md):

- **Explicit three-level hierarchy (`formatVersion: 2`):** Separate `GraphLayer`
  (elevation container; `GraphLayerPresentation` is the sole owner of `StackIndex`
  and `StackZ`), `GraphBoard` (coplanar rectangle with `LayerId` and planar
  `OriginX`/`OriginY`/`Width`/`Height` in `GraphBoardPresentation`), and
  `GraphNode` (`HomeBoardId`) / `GraphNodeReference` (`HostBoardId`).
- **Deterministic lossless V1→V2 migration:** `GraphStudioCodec.Deserialize`
  accepts `formatVersion: 1` and `2`, preserving legacy V1 rectangle IDs as
  `GraphBoard.Id`, deriving collision-safe parent `GraphLayer.Id` (`elev-<id>`),
  migrating V1 `TargetKind.Layer` properties to `Board`, and mapping V1 edge
  scopes (`local-only` → `same-board-only`, `cross-layer-only` →
  `cross-board-only`, `both` → `both`). Historical V1 SQLite revisions remain
  immutable on disk and migrate in memory when read, diffed, or restored.
- **Strict V2 write gate & presentation-independent progression:** Draft `POST`
  saves enforce raw-JSON `pack.formatVersion == 2` (`400 unsupported-format-version`)
  so stale V1 clients cannot strip V2 fields. `TechnologyCatalogGraphBridge.CompileTechnologyCatalog`
  remains presentation-independent so reorganizing technologies across layers and
  boards never alters Quasar research or prerequisite semantics.
- **Board-identity edge scopes & uniform planar scaling:** Edge classification
  (`intra-board`, `same-layer-cross-board`, `cross-layer`) and scope rules depend
  strictly on board/layer identity rather than Z coordinates. Centralized
  `graphCoordinates.ts` applies `spacingScale` uniformly to board origins and
  local offsets while supporting both **2D Layer** and **2D Board** orthographic
  isolation.

## Approved — Graph Studio V1 hosting, isolation, and phased roadmap (2026-12-12)

**Status: Approved by owner; Milestones 1–5 implemented and verified on desktop/CI (pending physical iPhone 17 Pro Safari owner acceptance).**
Authorized execution of [issue #153](https://github.com/Docbuchanan84/Quasar/issues/153)
under the 5-milestone plan documented in
[Graph Studio architecture](GRAPH_STUDIO_ARCHITECTURE.md) and verified in
[Graph Studio verification](GRAPH_STUDIO_VERIFICATION.md):

- **Hosting inside `Quasar.Server` (ChatGPT Sites declined):** Host Graph Studio
  directly inside `Quasar.Server` at `/graph-studio/` (linked from Developer
  Tools) so desktop and iPhone Tailscale use share one origin and URL with native
  `.NET 10` C# validation parity. ChatGPT Sites was evaluated and declined due to
  lack of `.NET 10` runtime execution and separate platform/quota coupling.
- **Strict isolation from campaign state:** Store authoring drafts, named
  revisions, and publish jobs in a separate SQLite file
  (`%LOCALAPPDATA%\Quasar\graph-studio\studio.db`) behind `/api/graph-studio/*`,
  with zero coupling to `LabSession`, `UniverseSession`, or live campaign saves.
- **Unified Babylon.js 3D/2D rendering & lean C# core:** Reuse installed
  `@babylonjs/core` 9.35.0 for both 3D stacked layer-cake and isolated 2D
  top-down orthographic views (keeping PixiJS as a swap-in fallback seam). Place
  the dependency-free C# graph model, deterministic JSON codec, validator, impact
  analyzer, and 14-tech catalog parity bridge in `src/Quasar.Simulation/Graphs/`.
- **Publishing & content boundaries:** Allowlisted repository content path
  `content/graphs/*.graph.json`, dedicated publisher branch prefix
  `graph-studio/<slug>` (separate from `codex/*` and `agy/*`), explicit PR
  review with passing `verify` CI, and no automatic merge or deployment. Existing
  `TechnologyCatalog.cs` remains the live runtime source in Milestone 1; safe
  validated loading of accepted graphs for playtesting lands in Milestone 4.

## Approved — Economy Gameplay V1 architecture, Sol surface parity, and phased roadmap (2026-12-07)

**Status: Approved by owner ("Proceed according to your best recommendations"); Phases A–G implemented and verified (pending physical iPhone 17 Pro Safari owner acceptance & separate deployment authorization).**
Authorized execution of [issue #128](https://github.com/Docbuchanan84/Quasar/issues/128)
under the 8-phase roadmap documented in
[Economy Gameplay V1 plan](ECONOMY_GAMEPLAY_V1_PLAN.md) (**A, B, C, D1, D2, E, F, G**,
subordinate issues [#130](https://github.com/Docbuchanan84/Quasar/issues/130)–[#137](https://github.com/Docbuchanan84/Quasar/issues/137);
verified in [Economy Gameplay V1 verification report](ECONOMY_GAMEPLAY_V1_VERIFICATION.md)):

- **Primary runtime target:** Implement Economy Gameplay V1 on
  `SeededCampaign` (`/api/universe/*`, evolving checkpoints to v2 /
  `state_format = 1002` with backward-compatible v1 restore and zero SQLite
  schema change), preserving Legacy `SystemLab` (`/api/lab`, v1–v14) intact and
  adding dirty-only autosave/shutdown parity for `UniverseSession`.
- **Sol surface parity (Phase A — Implemented, #130):** Preserve installed
  scientific survey packs (`SurveyDerived`) and use a provenance-tagged
  `PlanetaryBackbone` v2 (`6×64²`) deterministic fallback when packs are absent
  and across all 22 applicable Sol moons, dwarf planets, and major asteroids
  (Luna, Titan, Europa, Io, Ganymede, Callisto, Enceladus, Ceres, Pluto, etc.).
  Attach an IAU-style mean-ellipsoid `MappingEquatorialRadiusKm` to slightly
  triaxial bodies while retaining measured triaxial radii in physical metadata;
  keep gas/ice giants on 1-bar atmospheric contracts and classify extreme
  irregular small bodies explicitly as `SmallBodyAnchor`.
- **Physical-constraint V1 economy & scheduler:** Physical scarcity of
  materials, energy, workforce, transport, and build time governs V1 tradeoffs
  (no abstract currency/banking in V1, retaining V2 seams); compact ~18–20
  commodity catalog across Solid/Liquid/Gas/Refined/Parts; selectable
  **Sol Industrialization (Luna Bootstrap)** preset targeting the First Playable
  Luna Industrial Loop at Phase D1; unified heap-indexed piecewise-analytical
  scheduler inside `SeededCampaign.AdvanceTo` (no external ECS or database),
  analytic Δv/duration surface-to-orbit spaceport transfers, and Phase D2
  benchmarks comparing individual haulers vs. opt-in `ScheduledCorridorService`.
- **Deferred (unchanged):** Combat/weapons, live campaign migrations, and
  private Tailscale host deployment remain deferred pending separate explicit
  owner authorization.

## Approved — Unified Game Interface 0.1 shell, multiscale map, and host adapters (2026-12-05)

**Status: Approved & Implemented (pending owner device/UX acceptance).** The owner
authorized full execution of [issue #105](https://github.com/Docbuchanan84/Quasar/issues/105)
under the reconciled [A3 joint contract](UNIFIED_GAME_INTERFACE_CONTRACT.md)
combining [A1](UNIFIED_GAME_INTERFACE_A1.md) (PR #106) and
[A2](MULTISCALE_MAP_FEASIBILITY.md) (PR #107).

Implemented choices:
- **Shell & routing:** Main Menu (`/`), Active Campaign (`/campaign/map`,
  `/campaign/details`, `/campaign/engineering`, `/campaign/events`), and separated
  Developer Tools (`/tools`), preserving legacy `/?select=`, `/?body=`,
  `/galaxy-lab/`, and `/torch-designer/` compatibility.
- **Host adapters H1–H5 (PR #109):** Read-only `/api/shell/state` +
  `/api/shell/foreground` active-first Continue tracker across both save families
  without altering SQLite schemas, AABB/nearest galactic read queries,
  `SystemReferenceFrame` serialization on system definitions, bounded
  `SystemId → SectorAddress` indexing, and observer visibility on spacecraft and
  seeded events.
- **Unified multiscale 2D/3D map engine:** Single `MultiscaleCameraState` shared
  by PixiJS 2D and Babylon.js 3D across 18.5 orders of magnitude (`1 cm/px` to
  `0.97 pc/px`), dual-component `float64` floating origin, power-of-two `2^k`
  3D scale bands, `float64` 2D polyline clipping, `2.5×` Galactic ↔ System
  hysteresis, data-driven `primaryBodyId` LOD, and `O(N)` spatial-grid overlap
  clustering/disambiguation.
- **Deferred (unchanged):** Seeded multi-system flight orders, seeded host
  Continuous clock, persistent ship/component design libraries, and live hosted
  deployment remain outside this approval until separately authorized.

## Approved — Universe Generation 0.1 Phase D review gate and Phases E–K authorization (2026-12-04)

**Status: Approved.** The owner approved the Phase D architectural review gate
([issue #74](https://github.com/Docbuchanan84/Quasar/issues/74),
[Phase D review](UNIVERSE_PHASE_D.md)), authorized sequential integration of
Phases A–D into `main`, and authorized proceeding with Phases E–K in separate
reviewable pull requests according to the
[Universe Generation 0.1 plan](UNIVERSE_GENERATION_0_1_PLAN.md). Live campaign
migrations and hosted deployments remain outside this authorization and require
separate approval.

Outstanding architectural requirements recorded for subsequent phases:

- Dynamic activation and deactivation of simulation contexts.
- Bounded persistence without unnecessary dormant-system catalogues.
- Scheduler scalability with increasing active-context counts.
- Interstellar entity ownership and context transfers.
- Long-duration coordinate precision and local-offset rebasing.
- Production multi-system persistence and scoped browser integration.

## Approved — Universe Generation 0.1 initial scope (2026-12-04)

- Use a configurable and physically scaled 3D stellar generation volume around
  Sol, initially about 100 light-years in radius. Keep the bounds of generated
  stars separate from arbitrary interstellar locations. Development and exact
  benchmark presets serve separate purposes.
- Preserve legacy single-system campaigns by default and retain their
  established physical baselines and identities. Use pinned versions, archives
  or compatible migrations when the generators evolve.
- Provide scoped civilization knowledge and a developer omniscient view.
  Preserve existing arrival pauses while separating outcomes, interruptions,
  and notifications.
- Phases A–D are authorized as independent review increments. Phase D proves
  deterministic two-system time and restart with measured evidence. It is the
  owner's review gate for later procedural work.

See the [owner-reviewed plan](UNIVERSE_GENERATION_0_1_PLAN.md) and
[issue #69](https://github.com/Docbuchanan84/Quasar/issues/69).

## Approved direction and implemented model — Planets 0.2 (2026-12-04)

Use the same headless procedural terrain system for known and fictional bodies.
Scientific terrain for Sol supplies survey constraints, while the generator
supplies finer gameplay detail. The game exposes the evidence behind both.

The first implementation uses local, independently compressed geographic
blocks prepared offline. It keeps each campaign's geography definition fixed
and renders a bounded visible sample in the existing PixiJS and Babylon.js
views. A pressure-level world keeps its vertical atmospheric reference. Save
v14 pins geography and retains terrain-aware ground leg heights. See the
[workspace guide](PLANETS.md) and [issue #67](https://github.com/Docbuchanan84/Quasar/issues/67).

## Approved — Planets 0.1 foundation (2026-12-03)

Use the existing celestial identities, ephemeris, and campaign clock for
planetary inspection and surface fixtures. Future authored and generated bodies
share the same headless definitions and coordinate queries. Version 0.1 uses
reference-surface ground and atmospheric fixtures on Earth and Mars, with
physical inspection for the modeled Sol bodies. Keep spacecraft navigation
and placement on their respective reference geometries.

Reference geometry uses the existing PixiJS and Babylon.js renderers. Terrain,
procedural generation, and domain-specific planetary simulations remain open.
See the [implemented contract](PLANETS.md) and [Issue #64](https://github.com/Docbuchanan84/Quasar/issues/64).

## Approved — shared component models (2026-11-14)

Use one authoritative spacecraft motion and navigation model with a shared
destination-order interface. Installed propulsion components supply their own
forces, resources, operating limits, and maneuver capabilities. Apply the
same design principle to other equipment families as they are developed,
including sensors. Specific sensor mechanics remain open.

The approved third propulsion prototype is a fission-electric survey ship
with acceleration between the sail and the torch. Verify a velocity-matched
Mars approach from the starter campaign. See [Surveyor](SURVEYOR.md).

## Approved — Fusion Torch Designer first slice (2026-11-11)

Players can tune jet power, effective exhaust speed, and magnetic nozzle
diameter, compare a stock and draft test burn, and fit a validated draft to
Pathfinder. The drive assumes supplied power. The reactor is a separate
future component. See the [Torch Designer guide](TORCH_DESIGNER.md).

## Approved — only arrivals pause the clock automatically (2026-11-11)

Ship arrivals pause at the exact arrival tick. Existing flight notices record
their event and time while the clock continues through the selected interval.
Once still ends after its selected interval or an earlier arrival.

## Approved — iPhone arrival notifications (2026-11-11)

The owner requested an opt-in iPhone push when a ship arrives and the game
pauses. The hosted System Lab submits Web Push delivery after a new arrival
interrupt. The iPhone Home Screen app displays it. Other interrupts keep their
in-game notices. See the [notification contract](SYSTEM_LAB.md#arrival-notifications).

## Approved — parameter-driven engineering and teaching (2026-11-10)

The owner approved deep engineering design as a major gameplay activity across
domains. Players configure components and assemblies with sliders, dropdowns,
numeric and text fields, toggles, palettes, tables and other suitable controls.
**No freehand drawing, art canvas, or CAD construction is required.**

As parameters change, Quasar should generate live, meaningful technical visuals
(the morphing rocket-nozzle cross-section is the reference example), with
readouts, constraints and in-context lessons about what changes, why, and what
that means for the whole machine. C# remains authoritative for engineering
calculations and simulated behavior; browser graphics are representations.

The Fusion Torch Designer is the first implemented slice. Renderer and model
choices for other component families remain open. See the
[design contract](PARAMETRIC_ENGINEERING_DESIGN.md).

## Approved — courses between gravity systems (2026-11-10)

The owner explicitly requested automatic courses from the ship's current
location to any modeled destination, with linked travel-time and reserve
controls and locks. The computer handles intermediate gravity changes.
This extends the original single-primary Issue #28 slice. Finite burns,
propellant accounting, continuous clearance and arrival validation remain
mandatory. This implementation extends the existing patched-conic model;
it does not add component architecture, landing, docking or full n-body physics.

## Approved — starting Pathfinder exploration torch (2026-11-10)

The owner requested the exploration torch as the starting loadout for every
new Pathfinder, replacing the chemical starter. New campaigns start with the
existing 300 kN, 1,000 km/s exhaust, 20,000 kg reaction-mass preset. Saved ships
retain their serialized equipment. No broader component architecture is added.

## Approved — Pathfinder torch refit and linked course controls (2026-11-10)

The owner requested usable interplanetary routes, removal of the 25 km/s UI
limit, a torch-like drive, and linked controls that rebalance unlocked settings.
This slice supplies an idealized exploration torch and links travel time with
minimum propellant reserve. The [fixture](SOLAR_SYSTEM.md#pathfinder-propulsion)
records the performance assumptions. Full propulsion-family engineering and
reactor or thermal modeling remain future work.

## Approved — propulsion-aware course planning scope (issue #28)

Automatic course confirmation requires an executable finite departure and
braking schedule for the installed engine and current propellant. This slice
uses a bounded, single-primary search for approaches and existing orbit presets.
See the [implemented model](SPACECRAFT_TRAJECTORIES.md#propulsion-aware-courses).

## Approved — orbital navigation task scope (issue #27)

The initial navigation slice exposes target states and clarifies body-center
arrival wording. It uses bounded Laplace SOI crossings for new free coasts.
See the [navigation contract](SPACECRAFT_TRAJECTORIES.md#orbital-destination-states-and-automatic-coast-transitions).

## Approved — Continuous play without a connected browser (2026-11-10)

The owner requested that the host continue advancing when the phone locks or
disconnects. Continuous play pauses on Stop or a ship arrival. The game
shows the interrupt and its simulation time when the player returns.
See the [clock contract](SYSTEM_LAB.md#clock-and-execution).

## Approved — finite-thrust task scope (issue #26)

Pathfinder can burn under gravity using installed equipment and stored
propellant. The System Lab uses fixed-at-ignition prograde or retrograde
direction, a bounded powered integration, and an analytical coast after cutoff.
These choices apply to this slice. See the [flight contract](SPACECRAFT_TRAJECTORIES.md#finite-burns).

## Approved — propulsion foundation (issue #25)

The approved sequence starts with component-derived conventional propulsion.
The single-engine Pathfinder configuration is a provisional System Lab fixture.
The [fixture contract](SOLAR_SYSTEM.md#pathfinder-propulsion) records its units
and the boundary with finite-thrust execution.

## Approved — automatic course plotting (2026-11-09)

The player chooses a modeled planet or moon and reviews the fastest and lowest
maneuver-cost routes found for the current departure. A bounded search reuses
the existing direct and single-flyby solver. The player confirms the exact
selected preview. The test maneuver budget is adjustable under Advanced.
See the [course plotting contract](COURSE_PLOTTING.md) for search bounds and
fixed-duration API compatibility.

## Approved — authoritative simulation checkpoint (issue #10)

The owner requested explicit, versioned export and detached restore of
authoritative C# state. Version 1 persists the solved conics and consumed
boundary cursor alongside celestial definitions, the clock, and lab history.
Restore validates the checkpoint and reconstructs the event queue from the
remaining segment ends. See [the format and handoff](SIMULATION_STATE.md).

## Approved — SQLite campaign storage (issue #11)

[Issue #11](https://github.com/Docbuchanan84/Quasar/issues/11) approves SQLite
and Microsoft.Data.Sqlite for local campaign storage. The host-side store uses
one active database per campaign, transactional checkpoint rotation, forward
schema migrations, and verified standalone backups. Database schema versions
are independent of simulation checkpoint versions. The five-checkpoint
recovery default is configurable. See [storage and recovery policy](SQLITE_PERSISTENCE.md).

## Approved — campaign host lifecycle (issue #12)

The owner approved a dirty-only 300-second real-time autosave, five retained
recovery checkpoints by default, optional event triggers, and a best-effort
shutdown save. The host restores the last played campaign from validated storage
and always installs it paused. Manual saves remain available outside recovery
rotation. The [campaign lifecycle](CAMPAIGN_LIFECYCLE.md) documents settings,
recovery and the HTTP handoff. Issue #13 delivered the player-facing controls.

## Approved — Agent 4 course plotting and map integration (2026-11-08)

**Status: Approved by the owner's explicit Agent 4 task; implemented.** Both maps
consume the existing authoritative position/trajectory services. Preview, local
cancellation, flight-duration adjustment and explicit confirmation are separate
steps. The host retains a bounded, revision-bound solved plan for exact
confirmation; changed state requires recalculation. Previewing never executes
movement. Shared samples supply preview/committed paths and departure/future
arrival markers. Missing fuel remains unavailable. Details: [COURSE_PLOTTING.md](COURSE_PLOTTING.md).

This authorizes the requested interaction integration, not new propulsion,
fleet, persistence, scheduler or rendering systems. Physical-phone checks and
sustained large-world budgets remain pending; desktop tests do not approve scale.

## Approved — Agent 3 spacecraft movement scope (2026-11-08)

**Status: Approved by the owner's explicit Agent 3 request and merged in PR #7.** Separate C# planning, execution and presentation; use Agent 2
ephemerides, physical gravitational transfers, delta-v, deterministic queries,
cancellation/replanning and event-aware headless advancement. Conditional fuel
spending remains unavailable because propulsion/mass data do not exist.

Task-scoped implementation: zero-revolution impulsive Lambert transfers,
universal Kepler coasts, explicit parent/child SOI patches with costed corrections,
immutable previews and a bounded event queue. This does not approve finite thrust,
n-body physics, docking/capture, automatic route search, a permanent universal
scheduler or measured capacity. See [spacecraft trajectories](SPACECRAFT_TRAJECTORIES.md).
Automatic course plotting was approved separately. Further propulsion remains
**Proposed**.

## Approved — celestial mechanics task scope (2026-11-08)

The owner explicitly requested analytical Keplerian celestial mechanics,
simulation-authoritative arbitrary-time position/velocity queries, hierarchical
orbital systems, explicit units, cache invalidation and shared 2D/3D data. No
spacecraft orders/course plotting are authorized by that request.

**Implementation status: implemented and locally verified.** Reversible choices:
immutable catalogue replacement, one-timestamp bounded cache, elliptic two-body
propagation, GM-derived periods and approximate Laplace SOI. Fixed lab definitions
preserve existing travel behavior. This does not approve permanent trajectory,
scheduler, persistence or N-body architecture. See [contract](CELESTIAL_MECHANICS.md).

Date: 2026-11-08. This record distinguishes user requirements, reversible setup
choices made for Task 001, and proposals that have not received user approval.

## Established by the supplied brief

- Official project name: **Quasar**; the existing checkout folder remains Quasar4x.
- Original simulation-first 4X/grand strategy game inspired by Aurora C#.
- The simulation is independent of the browser and authoritative over game state.
- Preserve existing files, use a small initial structure, and keep local
  development independent of cloud services.
- Task 001 is initialization only; do not implement game features or commit to a
  database schema, entity architecture, or large enterprise design.
- The supplied technologies are candidates. Major architectural substitutions
  require user approval.
- System-wide installations or significant workstation changes require approval.

## Additional design source supplied by the user

On 2026-11-08 the user supplied the **Quasar — Game Design Record** as a project
source. See [SOURCES.md](SOURCES.md) for the live document and dated snapshot.
The record explicitly distinguishes confirmed direction, candidate approaches,
and open questions. Adding it does not approve candidate mechanisms or its
proposed implementation sequence.

Its stated directions include genuinely 3D galactic space, continuous planetary
coordinates with altitude/depth, and seconds-scale activity through roughly
30-day advances. Scheduling, spatial implementation, persistence, entity
architecture, and engine foundation remain open. Rendering choices were approved
subsequently as recorded below. A 2D
projection is not a decision to use a 2D universe.

## Approved — project knowledge and tracking (2026-11-08)

The owner explicitly selected the shared Google Game Design Record for Quasar
project knowledge, design, and tracking, and instructed that Obsidian not be used
for this project. The Google Doc and repository `AGENTS.md` were updated to match.
This is a Quasar-specific exception to general Obsidian guidance, not a change to
other projects or global integrations. Repository decisions, plans, code/tests,
and snapshots retain their implementation/reference roles. No game architecture
or candidate mechanic was approved by this workflow choice.

## Approved — frontend stack and roles (2026-11-08)

**Status: Approved.** Evidence: after discussing React for controls/data screens,
Babylon.js for 3D, and PixiJS for 2D maps, the owner instructed: "Lock those choices
in in the documentation" and authorized environment preparation.

| Component | Approved responsibility |
| --- | --- |
| React | Browser UI, tables, inspectors, forms, menus, and management screens |
| Babylon.js | 3D galaxy/system views, planetary globes, and meaningful altitude/depth |
| PixiJS | 2D maps, operational/tactical views, deck plans, and schematic views |

Retain the existing TypeScript/Vite toolchain. All views represent the same C#
simulation and will share entity identity and coordinate transformations;
rendering/interpolation is presentation, not authoritative game logic.

**Implementation status (updated after Task 002):** React controls, Babylon 3D,
and Pixi 2D maps are implemented against one authoritative C# fixture.
`@babylonjs/core` 9.35.0 and `pixi.js` 8.22.0 retain their locked versions.
Headless checks, desktop browser workflows, and initial owner phone 2D use are
verified. See FRONTEND_ARCHITECTURE.md and MOBILE_AND_REMOTE_ACCESS.md for bounds.

**Deferred:** MapLibre GL JS is not part of the approved initial stack; no package
was installed. Database, push transport, physics integration, React renderer
wrappers, and other optional libraries were not approved by this selection.

**Still open beyond the lab:** planetary projection/tiling, large-world precision,
level of detail, data volume, and measured rendering budgets. The lab's XYZ
kilometres, selection IDs, coordinate transforms, and labels are documented,
provisional implementation choices rather than universal spatial commitments.
See [FRONTEND_ARCHITECTURE.md](FRONTEND_ARCHITECTURE.md).

## Approved — first-class iPhone browser play (2026-11-08)

**Status: Approved.** The owner stated the game will frequently be played in an
iPhone browser and explicitly requested this philosophy be made a design pillar.
The owner identified **iPhone 17 Pro** as the primary phone target. Its iOS/browser
version remains unknown; Safari is the recommended initial testing baseline.

Core gameplay/inspection must be usable with touch on a phone. Preserve simulation
depth through responsive focused views, drill-down, and progressive disclosure.
Account for small screens, orientation, safe areas, keyboard/zoom accessibility,
mobile rendering/battery limits, app switching, and unreliable connections. C#
remains authoritative. Real-device validation is required before claiming readiness.

See [mobile and remote access](MOBILE_AND_REMOTE_ACCESS.md). This pillar does not
approve offline simulation, a native app, or a specific disconnected-time policy.

## Approved — private remote access via Tailscale Serve (2026-11-08)

The owner explicitly instructed "Lock in and set up tailsacale" and requested a
working skeleton for phone access. Private HTTPS on port 9443 now proxies to the
published ASP.NET host at loopback 5080, serving built React assets and read-only
`/api/health` under one origin. Existing routes on 443/8443 were preserved.
The owner confirmed "Works perfectly" on the actual iPhone 17 Pro.

The deployed app runs through the foreground wrapper in a separate PowerShell process. Automatic background
launch was rejected by approval review; the failed scheduled task was removed.
Unattended startup and future command authorization remain open. No game-time
semantics were changed. See [HOSTING.md](HOSTING.md) for controls and limits.

## Approved — public GitHub, MIT license, and ongoing notes (2026-11-08)

The owner explicitly requested a public codebase with working GitHub access,
good version control, and continuous notes, then selected **MIT**. The repository
is `Docbuchanan84/Quasar`. The initial bootstrap is authorized on `main`; subsequent
work uses focused branches, pull requests, and automated verification.

Keep a concise entry in `docs/DEVLOG.md` with each meaningful implementation
change, plus relevant decision/plan/setup updates. The shared Google Doc remains
the design record. Public code does not change permissions on private documents
or the running Tailscale service. Private access details and full snapshots are
kept locally and ignored by Git. See [CONTRIBUTING.md](../CONTRIBUTING.md).

## Reversible implementation choices used for Task 001

These are setup choices within the requested scope, not additional recorded user
approvals of permanent architecture:

- .NET SDK 10.0.403, with patch roll-forward and previews disabled in `global.json`.
  Installed under `%LOCALAPPDATA%\Quasar\dotnet`; no system SDK was replaced.
- A three-project `.slnx`: simulation library, ASP.NET host, and simulation tests.
  Server/tests reference the simulation. The library has no external packages.
- React/TypeScript/Vite client based on the official React TypeScript template.
  npm was retained because it was already available; no extra package manager.
- Use the existing Node 24 toolchain; record 24.13.0 in `.node-version` and constrain
  supported Node/npm majors in the client package manifest. This file does not
  install or switch Node automatically.
- Lock npm and NuGet dependency graphs; use locked restore in setup/verification.
- Keep the .NET template's xUnit v2 runner stack for now; no coverage framework
  or permanent placeholder tests. Its actual execution is verified separately.
- Loopback-only development listeners, separate client/server commands, and
  VS Code task definitions. No firewall, certificate trust, or Tailscale changes.
- Use the existing Git branch/configuration. No commit, remote, repository
  publication, or push was performed during initialization.

## Historical Task 001 recommendations

The table records the earlier recommendations, not a claim that Task 002 still
lacks an in-process writer or HTTP boundary. The approved System Lab scope below
authorized the minimal implementation choices that now exist. Broader permanent
architecture choices remain open unless explicitly approved.

| Proposal | Reason / tradeoff |
| --- | --- |
| One host process with a headless simulation library | Simple to debug; a separate simulation service is not needed to achieve independence from the UI. |
| Ordered commands and one simulation writer initially | Predictable ownership and reproducibility; parallel work can follow measured need. |
| Domain folders within one simulation assembly initially | Avoid premature interfaces and package boundaries. Split assemblies when actual dependencies justify it. |
| Explicit simulated time and controlled randomness | Enables repeatable tests; calendar, precision, and replay guarantees need definition. |
| HTTP commands/snapshots before push transport | Fewer moving pieces for the first prototype; evaluate WebSockets or SignalR later. |
| Defer persistence and additional map dependencies | Approved renderer packages are prepared; storage and further libraries still require concrete needs and validation. |
| VS Code and .NET CLI as the initial working environment | Already installed and usable by the agent; Visual Studio Community remains a user option. |

No unapproved major replacement of the proposed stack has been made. Mentioning
SQLite, snapshots, or SignalR is an evaluation proposal only. The frontend
renderers above are now approved.

## Questions requiring investigation

- The Game Design Record is now available via [SOURCES.md](SOURCES.md). Reconcile
  future proposals with its stated directions and preserve its open questions.
- What calendar, numerical precision, and long-advance interruption semantics
  implement the seconds-to-roughly-30-day direction? How should pause interact
  with explicit advance commands?
- What spatial representation, projections, and detail management should the
  approved Babylon.js/PixiJS views use for continuous, multi-layer environments?
- How strong must replay determinism be across machines, versions, and platforms?
- What representative universe sizes and acceptable turn times should guide measurements?
- Is the initial target strictly single-player? Who, if anyone, should access it remotely?
- What do persistent history and player saves need to retain, and for how long?
- How should approved views implement arbitrary spherical bodies, custom terrain,
  local assets, and non-Earth units? MapLibre remains deferred.
- Public GitHub visibility and MIT licensing are now approved; no visibility or
  license decision remains pending.

## How to add future decisions

For each consequential decision, record date, status (proposed / approved /
superseded), user approval or other evidence, context, choice, and consequences.
Do not infer design approval from a scaffold or promote exploratory notes into
requirements. Update this record when an actual choice is made.

## Approved — Task 002 System Lab scope (2026-11-08)

The owner requested the playable System Lab and instructed implementation of its
reviewed plan. This replaces the earlier clock-only Task 002 scope. Confirmed
controls: choose an interval, choose Once or Continuous, press Play; stop manually
or at an event requiring attention. Arrival supplies the first interrupt. The
owner selected in-memory state and a small representative surface inset.

Original Task 002 implementation choices: fixed fixture IDs/XYZ kilometres, stationary
planets, constant-speed straight-line travel, checked elapsed ticks, one serialized
in-process writer, HTTP snapshots/commands, and a short browser control lease.
These are provisional mechanics, not permanent physics/scheduler/save decisions.
See SYSTEM_LAB.md. Other proposals above are historical unless superseded here;
databases, push transport, universal entity frameworks, and unattended startup
remain open or deferred. Gravitational movement and course plotting superseded the
original straight-line fixture. Save/load remains a proposed slice.

## Approved — initial System Lab experience baseline (2026-11-08)

**Status: Approved for the initial Task 002 experience.** After using the prototype,
the owner said: "It looks so good already and works just how I want." Two supplied
portrait phone screenshots show the 2D tactical display, selected spacecraft,
changing depth, and stopped/processing Continuous controls. This provides real
device evidence and owner acceptance of the current visual/control direction.

Preserve the restrained technical display and compact interval selector with
Once/Continuous and Play/Stop as the baseline when extending the lab. This is acceptance
of the initial experience, not approval of a permanent scheduler, travel physics,
save format, or every future UI detail. Further features still need a concrete task.

The screenshots do not establish physical-phone 3D support, exact iOS/browser
versions, every gesture, landscape/lifecycle/cellular behavior, or measured scale.
See MOBILE_AND_REMOTE_ACCESS.md for explicit evidence and remaining checks.

## Approved — simplify map navigation (2026-11-08)

**Status: Approved by the owner's explicit navigation task; implemented.** Remove
direction/rotate-step buttons with gesture equivalents, preserve Reset View and
essential recovery, protect map selection, and improve 3D navigation using the
installed Pixi/Babylon input infrastructure. Add useful selected-object focus.

Implementation uses Z-up orbit orientation, distance-scaled screen-plane panning,
bounded proportional/natural zoom, reduced orbit inertia, tap/drag intent tracking,
and explicit focus without recentering on ordinary selection. Details and checks
are in MAP_NAVIGATION.md. No rendering stack, simulation, storage or scheduler
decision changed. Actual-phone validation of these changed controls remains open.


## Approved — Solar System test campaign (2026-11-09)

The owner requested the real Solar System, an O’Neill-style habitat and a
staryard, a single test ship, and automatically selected gravity assists.
The [fixture and course guide](SOLAR_SYSTEM.md) records the implementation
choices for this test campaign. Permanent propulsion remains open.
