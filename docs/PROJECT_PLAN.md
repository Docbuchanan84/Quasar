# Quasar implementation plan

## Current repository baseline — 5 December 2026

Implementation through [PR #116](https://github.com/Docbuchanan84/Quasar/pull/116) (`f6407018`), 19:01 CST. This describes code merged into main, not a verified private hosted revision. Physical iPhone 17 Pro acceptance of the unified shell remains open.

- **Universe Generation 0.1:** deterministic, version-pinned 3D sectors within a configurable local 100-light-year radius, authored Sol, bounded main-sequence stars, generated planets/moons/belts, canonical physical catalogues, scoped civilization knowledge and developer omniscience. Dormant catalogues materialize on demand; inspection and physical activation are separate.
- **Unified Game Interface 0.1:** Main Menu, map, Details, Engineering, Events and separate Developer Tools; shared PixiJS/Babylon.js multiscale camera, double-precision floating origin, adaptive parsec-to-meter scale, compact searchable/sortable navigator and universal inspector. Legacy entry points remain compatible.
- **Spacecraft:** seeded campaigns start with Pathfinder in Sol; course plotting, finite burns, forecasts, solar sail trim and local-star illumination, manual burns and refits across active systems. Developer Tools spawns Pathfinder, Sundiver or Surveyor in any system, activating the context on demand. Host-owned Once, Continuous and Real-Time share the authoritative clock.
- **Planets:** generated cubed-sphere environment backbones and canonical bounded geography tiles; continuous high-zoom terrain, hydrology, geology, resources and atmosphere. Data-driven 2D portraits and 3D spherical textures, stellar lighting, axial rotation, tidal locking, rings, volcanic emissive features and dynamic day/night. Rendering approximations are not canonical geography.
- **Campaigns:** Save Checkpoint, Save As New (separate campaign), Main Menu Load Campaign with checkpoint/recovery selection. Seeded sparse SQLite storage format 1001 is separate from legacy Sol v1–v14; no live migration implied.
- **Engineering:** embedded Fusion Torch Designer; persistent general component and ship design libraries remain future work.

**Not implemented:** active interstellar/gate transit and transfer, multi-century interstellar rebasing, full civilization/economy/industry/logistics, personnel and military organizations/combat. The owner’s latest gate concept (1 December) is manufactured point-to-point links with capability-dependent range, replacing independent FTL; mechanics remain open. The owner also wants deep layered officer/enlisted personnel simulation across domains. Neither design discussion authorizes implementation.

**Verification:** [Phase K](UNIVERSE_GENERATION_0_1_VERIFICATION.md) generated 10,000 systems (69,819 bodies, 12,254 aggregate belts) in 1.348 s. Dormant manifests were ~800 B; 100 active systems/2,000 ships advanced 30 days in 0.103 ms in a bounded scheduler control, not a full workload benchmark. Unified interface milestone recorded 449 .NET and 45 client tests plus lint/format/build. Later changes have targeted regressions; no fresh verification or deployment claim is made here.

## Earlier delivered single-system foundation

The legacy Sol lab remains supported, including flight orders, arrival notifications, planetary fixtures and recoverable checkpoints. See [System Lab](SYSTEM_LAB.md), [campaign lifecycle](CAMPAIGN_LIFECYCLE.md), and [development log](DEVLOG.md).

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
iPhone 17 Pro Safari validation of the unified interface (including the compatible `/galaxy-lab/` route where relevant) remains an explicit owner device check, and live campaign migrations or hosted deployments require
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

## Historical persistence sequence (legacy Sol)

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
