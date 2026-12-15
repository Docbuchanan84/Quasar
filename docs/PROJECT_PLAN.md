# Quasar implementation plan

For a code-audited overview of what gameplay exists today, what is partial, and
what is not built yet (intended for design sessions), see the
[Gameplay Inventory & Design Handoff](GAMEPLAY_INVENTORY.md).

## Current status (2026-12-14)

Quasar's seeded campaign (`Sol Industrialization`) now combines the 3D galaxy
and Solar System simulation, real-data planetary geography/contours, civilian
industrial economy and multi-domain logistics, engineering & Graph Studio V2,
Quasar MCP agent tooling, and the Aurora + CMO **Operations & Orders** command
center. The [development log](DEVLOG.md) records when features landed.

| Milestone / Track | Status (2026-12-14) | Key Reference |
| --- | --- | --- |
| **System Lab & Propulsion** | Implemented & deployed (torch, fission-electric, solar sail, finite-burn courses, SQLite saves, iPhone arrival alerts) | [SYSTEM_LAB.md](SYSTEM_LAB.md), [COURSE_PLOTTING.md](COURSE_PLOTTING.md) |
| **Universe Generation 0.1 (#69)** | Implemented & verified (Phases A–K; physical iPhone 17 Pro Safari check pending) | [UNIVERSE_GENERATION_0_1_VERIFICATION.md](UNIVERSE_GENERATION_0_1_VERIFICATION.md) |
| **Unified Game Interface 0.1 (#105)** | Implemented & verified (multiscale 2D/3D map, shell, inspector, contextual workspaces; mobile zoom guard added 2026-12-14; physical iPhone check pending) | [UNIFIED_GAME_INTERFACE_CONTRACT.md](UNIFIED_GAME_INTERFACE_CONTRACT.md) |
| **Economy Gameplay V1 (#128)** | Implemented & verified (Phases A–G: Sol surface parity, surveys, extraction, facilities, recipes, 57× corridors, spaceports, population, 14-tech tree, lab picker, haul cancellation) | [ECONOMY_GAMEPLAY_V1_VERIFICATION.md](ECONOMY_GAMEPLAY_V1_VERIFICATION.md) |
| **Real-Data Inner-Planet Contours** | Implemented & merged (`.bin.delta.gz` decoding, $C^1$ PCHIP interpolation, curved B-spline 2D/3D contours) | [PLANETS.md](PLANETS.md), [PLANETARY_DATA.md](PLANETARY_DATA.md) |
| **Quasar MCP (`v1.1.0`)** | Implemented & merged (token-efficient disposable & live campaign playtesting and contract discovery) | [QUASAR_MCP.md](QUASAR_MCP.md) |
| **Graph Studio V1, V2 & Nested Boards (#153, #161, #163)** | Implemented & verified (standalone `/graph-studio/`, 3-level Layer → recursive Board → Node hierarchy, 3D/2D Babylon viewport, catalog parity) | [GRAPH_STUDIO_ARCHITECTURE.md](GRAPH_STUDIO_ARCHITECTURE.md), [GRAPH_STUDIO_VERIFICATION.md](GRAPH_STUDIO_VERIFICATION.md) |
| **Operations & Orders (V1–V2)** | Implemented & verified (5-tier Aurora+CMO engine, Future Shadow-State unlocking, multi-leg starship queues, standing `SystemSurveySweep`/`OrbitalFreight`/`IntermodalRelay` missions, iPhone 4-tab + bottom-sheet UI; physical iPhone acceptance pending) | [OPERATIONS_AND_ORDERS.md](OPERATIONS_AND_ORDERS.md) |
| **Next Design Horizon (Open)** | Unapproved candidates: Exploration & Discovery loop, Shipyard hull/colony-kit construction, Interstellar transit, Living Civilization vs. Rivals/Sensors/Combat | [GAMEPLAY_INVENTORY.md](GAMEPLAY_INVENTORY.md) |

## Historical System Lab baseline

The playable System Lab brings together the Solar System starter campaign,
automatic course planning, interactive maps, and persistent campaigns. The
[development log](DEVLOG.md) records when features landed and were deployed.

| Delivered | Scope |
| --- | --- |
| System Lab | Solar System starter, Pathfinder, inspectable XYZ, shared 2D/3D selection, and event history |
| Clock | Real time and nine fixed intervals, host-owned Once/Continuous, Stop, exact arrival pauses, non-pausing flight notices, and smooth map motion during Continuous play |
| Arrival alerts | Per-device iPhone Home Screen Web Push opt-in for new arrivals that pause the clock |
| Celestial mechanics | Analytical hierarchical position and velocity queries and sphere-of-influence data |
| [Planetary geography](PLANETS.md) | Continuous coordinates, data-backed procedural Sol terrain, fictional test world, shared geography rendering and inspection, terrain-aware Earth and Mars fixtures, and v14 checkpoints |
| Spacecraft movement | Lambert transfers, analytical coasting, impulses, and headless event execution |
| Navigation | Collapsible system object tree, gesture-safe selection, pan/orbit/zoom, Reset View, and Focus Selected in both maps |
| Course plotting | All modeled destinations, automatic gravity transitions, finite burns, approach/orbit arrival, linked time/reserve controls and locks, shared map preview, and revision-bound commit |
| Destination orders | Shared route comparison and confirmation, with engine-specific rocket approaches or sail flybys |
| Propulsion 1/4 | Single engine and tank, starting exploration torch, read-only Pathfinder performance, and compatible v3 checkpoints |
| Propulsion 2/4 | Finite burns, fuel depletion notices, and active-burn v4 checkpoints |
| Engineering prototype | [Fusion Torch Designer](TORCH_DESIGNER.md), comparative test burns, and compatible Pathfinder campaign refits |
| Propulsion trial | [Sundiver solar sail](SOLAR_SAIL.md), timed trim and coast comparisons, ballistic Earth flyby, and v8 checkpoints |
| Propulsion trial | [Surveyor fission-electric](SURVEYOR.md), shared course planning and multi-day finite burns, and v10 checkpoints |
| Testing controls | Debug refill of the selected ship’s installed propellant tank |
| Navigation 1/2 | Orbital target states, automatic coast primary changes, and checkpoint v5 |
| Campaigns | SQLite checkpoints, autosave, startup restore, and player-facing New Game, Save Game, Named Save, and Load Game |

The [System Lab guide](SYSTEM_LAB.md), [integration record](AGENT_INTEGRATION.md),
and [development log](DEVLOG.md) document contracts, source branches, and test
evidence. The original lab's physical-phone portrait 2D acceptance remains
recorded in [mobile validation](MOBILE_AND_REMOTE_ACCESS.md).

## Economy Gameplay V1 (Implemented — Pending Owner Device Acceptance — Issue #128)

[Issue #128](https://github.com/Docbuchanan84/Quasar/issues/128) defines the
civilian industrialization milestone turning Quasar's physical multi-system and
planetary simulation into a playable industrial economy across Sol and generated
worlds (combat deferred).

- **Approved implementation plan:**
  [Economy Gameplay V1 plan](ECONOMY_GAMEPLAY_V1_PLAN.md) established an
  8-phase dependency-ordered delivery roadmap (**A** Sol Surface Parity ->
  **B** Resource Geography, Survey & Extraction -> **C** Composable Facilities,
  Recipes, Inventories & Analytical Scheduler -> **D1** Core Terrestrial Cargo &
  **First Playable Luna Industrial Loop Gate** -> **D2** Multi-Domain Sea/Air/Space
  Logistics & Terminals -> **E** Population Cohorts & Settlement Support ->
  **F** Component-Up Civilian Engineering & Compact Technology Graph -> **G**
  Economy Management, Integrated Sol Scenario, Scale Benchmarks & V1 Gate).
- **Progress:** All 8 phases (**A** [#130](https://github.com/Docbuchanan84/Quasar/issues/130),
  **B** [#131](https://github.com/Docbuchanan84/Quasar/issues/131),
  **C** [#132](https://github.com/Docbuchanan84/Quasar/issues/132),
  **D1** [#133](https://github.com/Docbuchanan84/Quasar/issues/133),
  **D2** [#134](https://github.com/Docbuchanan84/Quasar/issues/134),
  **E** [#135](https://github.com/Docbuchanan84/Quasar/issues/135),
  **F** [#137](https://github.com/Docbuchanan84/Quasar/issues/137), and
  **G** [#136](https://github.com/Docbuchanan84/Quasar/issues/136)) are
  implemented, benchmarked, and verified. See the
  [Economy Gameplay V1 verification report](ECONOMY_GAMEPLAY_V1_VERIFICATION.md)
  for empirical Release scale benchmarks, persistence verification, and the
  physical **iPhone 17 Pro Safari** acceptance checklist. Live campaign
  migrations and private Tailscale host deployment remain outside scope until
  separately authorized by the owner.

## Unified Game Interface 0.1

[Issue #105](https://github.com/Docbuchanan84/Quasar/issues/105) consolidates
System Lab, Galaxy Lab, planetary workspaces, and Engineering into one
map-first game interface under the [A3 joint contract](UNIFIED_GAME_INTERFACE_CONTRACT.md):

- **Wave 1 (A1–A3, PRs #106–#108):** Audited baseline surfaces, proved
  floating-origin + power-of-two scale-band precision (`1 cm/px` to `0.97 pc/px`),
  and merged the reconciled shell/map/identity contract.
- **Wave 2–3 (H1–H5 PR #109 + Unified UI PR):** Implemented host foreground &
  scoped AABB/nearest/frame/event adapters, the unified 2D/3D multiscale map
  engine (`src/map-multiscale/`), Main Menu with active-first Continue across
  legacy and seeded families, hierarchical object navigator, universal inspector
  (preserving real ship/course/sail controls), contextual object workspaces
  (consolidating authored and generated planetary views + detached desktop tabs),
  Engineering (Component Designer with embedded Fusion Torch Designer + Ship
  Designer), Event History, and separated Developer Tools (`/tools`).
- **Owner acceptance pending:** Desktop + physical **iPhone 17 Pro Safari**
  portrait/landscape touch & WebGL validation (alongside the separate #69
  physical-device gate) before deploying to the live private host or closing #105.

## Universe Generation 0.1

The [owner-reviewed implementation plan](UNIVERSE_GENERATION_0_1_PLAN.md)
defines the milestone and its review gates. Phases A–D passed the Phase D owner
review gate on 4 December 2026, and Phases E–K (provider decoupling, 3D
galactic sectors, bounded main-sequence stars, system formation, physical
catalogues, cubed-sphere planetary backbones, canonical local geography/tiles,
sparse seeded persistence/rollback, scoped visibility-aware API, Galaxy Lab
2D/3D workspace, and the 10 / 100 / 1,000 / 10,000 verification gate) have been
implemented and verified in separate pull requests. See the
[verification report](UNIVERSE_GENERATION_0_1_VERIFICATION.md) and
[issue #69](https://github.com/Docbuchanan84/Quasar/issues/69). Physical
iPhone 17 Pro Safari validation on `/galaxy-lab/` remains an explicit owner
device check, and live campaign migrations or hosted deployments require
separate owner authorization.

## Solar System starter

New campaigns use the [Solar System fixture](SOLAR_SYSTEM.md), with analytical
planet and satellite motion, two fictional stations, and a finite-course test
ship. Existing Helios campaigns retain their original world when loaded.

## Next validation

Lock Screen arrival delivery has been confirmed by the owner. Validate the
designer’s controls, test burn and refit flow on the physical iPhone. Keep
explicit coverage for both system and planetary maps, fixture placement and
movement, save/load, reconnect, landscape, and cellular access. Record the iOS
and browser versions alongside device evidence.

## Persistence sequence

- [Issue #10](https://github.com/Docbuchanan84/Quasar/issues/10) implements the
  version 1 headless simulation checkpoint contract and detached restore.
  See [simulation state](SIMULATION_STATE.md) for the API and verification.
- [Issue #11](https://github.com/Docbuchanan84/Quasar/issues/11) implements SQLite
  campaign storage, named and rotating checkpoints, schema upgrades, and
  verified backups. See the [storage contract](SQLITE_PERSISTENCE.md).
- [Issue #12](https://github.com/Docbuchanan84/Quasar/issues/12) integrates
  startup recovery, autosave, and campaign operations with the System Lab.
  See the [HTTP and lifecycle contract](CAMPAIGN_LIFECYCLE.md).
- [Issue #13](https://github.com/Docbuchanan84/Quasar/issues/13) adds the
  player-facing New Game, Continue, Save, and Load workflow. Chromium and
  disposable-host regressions cover restart and recovery. Physical iPhone
  campaign validation remains pending.

## Open implementation and design work

- Extend the first torch prototype toward the approved cross-domain engineering
  direction. Component architecture, reactor and thermal behavior, and a design
  library remain open. See the [design contract](PARAMETRIC_ENGINEERING_DESIGN.md)
  and [designer handoff](DESIGNER_HANDOFF.md).

- Player-facing fleets, collision, docking, and moving-target or waypoint
  selection remain open. The
  headless trajectory planner already supports moving-target interception.
- Permanent scheduling, variable fidelity, look-ahead, and large-world HTTP
  and rendering performance remain subjects for measurement. Planets 0.2
  benchmarks describe headless geography. Physical-phone geography checks and
  finer scientific regional coverage remain open.
- Private hosting uses manual startup after reboot. Unattended startup remains open.

The [decision record](DECISIONS.md) tracks approvals and candidates. The shared
Google Game Design Record carries project direction and discussion.
