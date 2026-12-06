# Quasar

[![Verify](https://github.com/Docbuchanan84/Quasar/actions/workflows/verify.yml/badge.svg)](https://github.com/Docbuchanan84/Quasar/actions/workflows/verify.yml) · MIT

Quasar is a simulation-first 4X and grand strategy project inspired by Aurora C#.
The current repository provides a seeded universe and unified game interface. See the [development log](docs/DEVLOG.md) for dated release history.

## Current repository baseline — 5 December 2026

Implementation through [PR #116](https://github.com/Docbuchanan84/Quasar/pull/116) (`f6407018`), 19:01 CST. This describes code merged into main, not a verified private hosted revision. Physical iPhone 17 Pro acceptance of the unified shell remains open.

- **Universe Generation 0.1:** deterministic, version-pinned 3D sectors within a configurable local 100-light-year radius, authored Sol, bounded main-sequence stars, generated planets/moons/belts, canonical physical catalogues, scoped civilization knowledge and developer omniscience. Dormant catalogues materialize on demand; inspection and physical activation are separate.
- **Unified Game Interface 0.1:** Main Menu, map, Details, Engineering, Events and separate Developer Tools; shared PixiJS/Babylon.js multiscale camera, double-precision floating origin, adaptive parsec-to-meter scale, compact searchable/sortable navigator and universal inspector. Legacy entry points remain compatible.
- **Spacecraft:** seeded campaigns start with Pathfinder in Sol; course plotting, finite burns, forecasts, solar sail trim and local-star illumination, manual burns and refits across active systems. Developer Tools spawns Pathfinder, Sundiver or Surveyor in any system, activating the context on demand. Host-owned Once, Continuous and Real-Time share the authoritative clock.
- **Planets:** generated cubed-sphere environment backbones and canonical bounded geography tiles; continuous high-zoom terrain, hydrology, geology, resources and atmosphere. Data-driven 2D portraits and 3D spherical textures, stellar lighting, axial rotation, tidal locking, rings, volcanic emissive features and dynamic day/night. Rendering approximations are not canonical geography.
- **Campaigns:** Save Checkpoint, Save As New (separate campaign), Main Menu Load Campaign with checkpoint/recovery selection. Seeded sparse SQLite storage format 1001 is separate from legacy Sol v1–v14; no live migration implied.
- **Engineering:** embedded Fusion Torch Designer; persistent general component and ship design libraries remain future work.

**Not implemented:** active interstellar/gate transit and transfer, multi-century interstellar rebasing, full civilization/economy/industry/logistics, personnel and military organizations/combat. The owner’s latest gate concept (1 December) is manufactured point-to-point links with capability-dependent range, replacing independent FTL; mechanics remain open. The owner also wants deep layered officer/enlisted personnel simulation across domains. Neither design discussion authorizes implementation.

**Verification:** [Phase K](docs/UNIVERSE_GENERATION_0_1_VERIFICATION.md) generated 10,000 systems (69,819 bodies, 12,254 aggregate belts) in 1.348 s. Dormant manifests were ~800 B; 100 active systems/2,000 ships advanced 30 days in 0.103 ms in a bounded scheduler control, not a full workload benchmark. Unified interface milestone recorded 449 .NET and 45 client tests plus lint/format/build. Later changes have targeted regressions; no fresh verification or deployment claim is made here.

## Play the unified game

Open Main Menu at `/` and create or continue a campaign. Choose a seeded universe for procedural exploration or legacy Sol for compatibility. In Campaign Map, select a system or body using the map or navigator; tap/click to focus and long-press/double-click for Details. Engineering contains the Fusion Torch Designer; Events shows campaign history; `/tools` contains developer controls. The older System Lab instructions below describe the compatible single-system workflow, and some labels differ in the unified shell.


New campaigns start with the Sun, eight planets, selected moons and small bodies,
two fictional Earth stations, and Pathfinder. C# advances their 3D positions on
the simulation clock. Select Earth and use **Focus Selected** in either map for
the local view. See the [Solar System guide](docs/SOLAR_SYSTEM.md).

1. Select Pathfinder in either map or the object list. Stop time processing before plotting.
   Every new Pathfinder starts with an exploration torch and 20,000 kg of
   reaction mass for interplanetary flight.
2. Choose **Plot Course**, select any modeled body or station, and choose an arrival
   condition. Quasar compares **Fastest**, **Most efficient**, and **Most direct**
   among verified routes the ship can execute. Start with an Earth approach in
   a fresh campaign.
3. Use the linked travel-time and propellant-reserve controls to adjust the
   course. Lock either to hold it while Quasar searches the other choices.
   Review the burn schedule, ETA, propellant, and braking reserve. Select **Issue Order** to
   commit that course. **Cancel preview** keeps the existing movement state.
   Gold dashes show previews and green shows
   committed paths. Both views show departure and future arrival markers.
4. Choose **Real time** or a fixed interval, then select **Once** or
   **Continuous** and press **Play**. Real time advances one second in Once and
   follows wall-clock time in Continuous. Continuous runs on the host even when
   you lock your phone or close the browser. A ship arrival or **Stop** pauses
   it. The clock displays flight events and their simulation time.

On iPhone, open Quasar from the Home Screen, tap **Enable arrival notifications**,
and allow the permission prompt. Quasar can then alert you when an arrival
pauses the game. Tap the notification to return to Quasar.

Drag or swipe to pan in 2D. In 3D, drag to orbit and use right/middle/Ctrl-drag or
two fingers to pan. Both views support wheel/pinch zoom and **Reset View**.
**Focus Selected** tracks the selected object in either view.

C# owns the simulation clock and movement. Automatic courses refine Lambert
transfer guesses into finite burns connected by analytical coasts, with automatic
gravity transitions during burns and coasting. The reusable
simulation also supports hierarchical celestial queries and moving targets.
Use **Engine burn** on Pathfinder to command a
prograde or retrograde burn while paused and freely coasting. Course burn
boundaries, timed cutoff, and propellant exhaustion appear as flight notices.
The lab is shared across browsers. The host restores SQLite checkpoints. Main Menu exposes Continue, New Campaign and Load Campaign; the active campaign supports Save Checkpoint and Save As New. Expand Saves to choose a checkpoint or recovery save.
See the [campaign workflow](docs/CAMPAIGN_LIFECYCLE.md) for first run,
confirmation, and recovery.

Open **Fusion Torch Designer** through Engineering (or the compatible legacy designer route) to compare fusion drives in a test burn or fit a validated design to the
campaign ship. **Debug refuel** fills the installed tank while paused and
coasting. See the [Torch Designer guide](docs/TORCH_DESIGNER.md).

Use the Developer Tools vessel spawner in a seeded campaign, or **Launch Sundiver sail trial** in a paused legacy Solar System campaign to add a
solar sailcraft and compare sail trim with a ballistic Earth gravity assist.
See the [Sundiver flight guide](docs/SOLAR_SAIL.md).

Use the vessel spawner or legacy **Launch Surveyor** to add a fission-electric ship and plot a multi-day
burn to Mars through the same **Plot Course** interface. See the
[Surveyor flight guide](docs/SURVEYOR.md).

## Explore Earth and Mars

Select Earth or Mars and choose **Open planetary workspace** in the body
inspector. While the clock is stopped, place an installation or vehicle on the
reference map, switch between 2D and 3D, and issue a destination order to a
vehicle. The system and planetary views share one campaign and clock. See the
[planetary guide](docs/PLANETS.md) for controls, physical data, and limitations.

## Inspect planetary geography

Choose **Open planetary workspace** in a planet's System Lab inspector. Explore
terrain, water, rock, resources, and atmospheric profiles in the linked 2D
map and 3D globe. The **Geography test world** demonstrates detailed generated
terrain. The [planetary data guide](docs/PLANETARY_DATA.md) explains how to
install the local scientific packs for Mercury, Venus, Earth, and Mars.

## Run and verify

Use PowerShell 7:

```powershell
.\scripts\Setup.ps1
.\scripts\Verify.ps1
# Separate foreground terminals:
.\scripts\Start-Server.ps1 # loopback 5080
.\scripts\Start-Client.ps1 # loopback 5173
```

Port 5080 must be free before starting the development server. The scripts select
the pinned user-local .NET SDK. Verification covers xUnit, Node navigation and
coordinate checks, formatting, lint, TypeScript, and renderer package/bundle
checks. See [development setup](docs/DEVELOPMENT_SETUP.md) and the disposable
[campaign](docs/CAMPAIGN_LIFECYCLE.md#verification) and
[course planning](docs/COURSE_PLOTTING.md#verification) browser checks.

## Project records

- [Parametric engineering designers](docs/PARAMETRIC_ENGINEERING_DESIGN.md)
  documents the approved engineering and teaching direction behind the
  Fusion Torch Designer.
- [Designer handoff](docs/DESIGNER_HANDOFF.md) covers the playable workflow,
  the first slice’s design decisions, and the questions for the next slice.

- [System Lab](docs/SYSTEM_LAB.md) covers the clock, movement, and HTTP contract.
- [Course plotting](docs/COURSE_PLOTTING.md) and [map navigation](docs/MAP_NAVIGATION.md)
  cover controls and verification.
- [Celestial mechanics](docs/CELESTIAL_MECHANICS.md) and
  [spacecraft trajectories](docs/SPACECRAFT_TRAJECTORIES.md) cover the reusable simulation.
- [Hosting](docs/HOSTING.md) covers private Tailscale publishing and rollback.
  [Mobile validation](docs/MOBILE_AND_REMOTE_ACCESS.md) records initial physical-phone
  2D acceptance and outstanding checks for the current release.
- [Decisions](docs/DECISIONS.md), [project plan](docs/PROJECT_PLAN.md), and
  [development log](docs/DEVLOG.md) separate approved choices, shipped features,
  and open work. The live Google Game Design Record is the shared design source.
  Access details are documented in [sources](docs/SOURCES.md).

Public code: [Docbuchanan84/Quasar](https://github.com/Docbuchanan84/Quasar).
See [contributing](CONTRIBUTING.md) for the branch and CI workflow.
