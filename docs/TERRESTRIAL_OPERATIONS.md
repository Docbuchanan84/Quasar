# Terrestrial Operations V1

This document describes the authoritative simulation, environmental mobility approximations, routing rules, operational controls, and scope boundaries implemented for **Terrestrial Operations V1** (GitHub Issue #124).

## 1. Scope & Supported Domains

Terrestrial Operations V1 extends Quasar's planetary surface foundation with live, clock-integrated operations across four mobile domains plus stationary surface and subterranean facilities:

| Archetype | API Key | Domain | Default Quantity | Vertical / Envelope Control |
| --- | --- | --- | --- | --- |
| **Tank Company** | `tankCompany` | Solid land (`LandSurface`) | 14 | Ground-following, biome/slope/gravity-limited, river barrier (unless amphibious) |
| **Naval Ship** | `navalShip` | Eligible open liquid (`OceanSurface`) | 1 | Fluid surface, buoyancy/draft margin (`MinDraftMetres`), fluid drag |
| **Submarine** | `submarine` | Submerged liquid (`SubmergedLiquid`) | 1 | Submersion depth (`MinDepthMetres`..`MaxDepthMetres`), seabed clearance, hydrostatic crush limit |
| **Atmospheric Craft** | `atmosphericCraft` | Collisional atmosphere (`Atmospheric`) | 1 | Datum altitude (`km`), terrain AGL floor (`MinAglMetres`), density-gravity stall & dynamic ceiling |
| **Surface Facility** | `surfaceFacility` | Solid land (`LandSurface`) | 1 | Stationary ground installation |
| **Subterranean Facility** | `subterraneanFacility` | Underground (`SubterraneanLand`) | 1 | Stationary buried installation |

Three atmospheric airframe presets are bundled in `PlanetaryMobilityProfile`:
- **Fixed-Wing Aircraft** (`FixedWingAircraftDefault`): high cruise speed (`220 m/s`), requires minimum airspeed (`MinAirspeedMps = 65 m/s`), enters circular `Loitering` orbit upon arrival or Hold/Loiter order.
- **VTOL / Rotary Craft** (`HoverRotaryAircraftPreset`): slower cruise (`65 m/s`), `CanHover = true`, `MinAirspeedMps = 0`, holds stationary hover upon arrival or Hold order.
- **Thin-Atmosphere High-Lift** (`LowDensityAtmosphericPreset`): low minimum atmospheric density (`0.004 kg/m³`) for Mars-like CO₂ worlds where conventional fixed-wing airframes cannot generate lift.

## 2. World-Agnostic Environmental Mobility Approximations

All constraints are computed deterministically in `Quasar.Simulation/PlanetaryEnvironmentalMobility.cs` from each body's actual geography, hydrology, biome, atmosphere, and gravity providers:

- **Ground (`LandSurface`):**
  - Blocks open ocean, inland lakes, floating ice, and unbridged rivers (unless `CanCrossRivers = true`).
  - Applies biome traversal modifiers (grassland/plains `1.0×`, desert/tundra/steppe `0.85×`, forest/wetland `0.62–0.70×`, alpine/volcanic/ice `0.45–0.65×`).
  - Computes local slope from orthogonal surface samples; rejects slopes exceeding `MaxSlopeDegrees` and scales speed downward smoothly as slope approaches the vehicle limit.
  - Scales ground traction/grade performance gently with local surface gravity relative to $g_0 = 9.80665\ \text{m/s}^2$.
- **Surface Naval (`OceanSurface`):**
  - Requires `Ocean` or `InlandLiquid` composed of an `EligibleLiquids` fluid (`water`, `brine`, `methane`, `ethane`).
  - Adjusts effective hull draft for fluid density ($\text{draft}_{\text{eff}} = \text{MinDraftMetres} \cdot \sqrt{1000 / \rho_{\text{fluid}}}$) and applies fluid drag modifiers (e.g. dense hypersaline brine `0.94×`, cryogenic methane `1.06×`).
  - Rejects unresolved bathymetry conservatively when bed depth cannot be verified safe.
- **Submarine (`SubmergedLiquid`):**
  - Enforces eligible fluids, hydrostatic crush depth scaling with local fluid density and gravity ($\rho g h$), minimum safe keel clearance above seabed (`depth + H/2 + clearance <= liquidDepth`), and minimum dive depth.
  - Vertical depth changes interpolate linearly at `VerticalRateMps`.
- **Atmospheric (`Atmospheric`):**
  - Rejects airless bodies and altitudes lacking collisional atmosphere density (`< MinAtmosphereDensityKgPerM3`).
  - Computes dynamic stall speed scaling with $\sqrt{(g / g_0) \cdot (\rho_{\text{ref}} / \rho_{\text{local}})}$ and dynamic altitude ceiling where required stall airspeed exceeds `MaxSpeedMps` or density drops below `MinAtmosphereDensityKgPerM3`.
  - Enforces terrain/liquid AGL clearance (`MinAglMetres`) on solid-surface worlds; supports 1-bar pressure-level operations on gas/ice giants.

## 3. Orders, Routing & Time-Advancement Causality

- **Direct Course vs Route Priority:** Issuing a Direct Heading order (`operation: "direct"`) replaces any active waypoint route; issuing a Route order (`operation: "route"`) replaces any active direct order; issuing `operation: "controls"` adjusts ordered speed, target depth, or target altitude **mid-course** without canceling an active route or teleporting the unit.
- **Direct Heading Obstacle Lookahead:** `PlanetaryRouting.ProjectDirectHeadingLookahead` probes up to 6 hours (capped at 1,800 km) ahead and binary-searches any environmental barrier so units halt cleanly (`Blocked`) before crossing into impassable water, steep cliffs, or terrain during arbitrarily large time jumps — zero tunneling.
- **Multi-Waypoint Routing:**
  - **Manual (`PlanetaryRouteMode.Manual`):** Strictly validates every leg between user waypoints and returns explicit blocking coordinates + reason on violation. Never silently injects detour waypoints.
  - **Auto (`PlanetaryRouteMode.Auto`):** Runs bounded spherical tangent-frame A\* (3,500-node budget) with environmental traversal costs and line-of-sight string-pulling, marking player points `IsUserWaypoint = true` and engine-generated detour points `IsUserWaypoint = false`.
- **Analytical Time Advancement:** `PlanetaryOperationsEngine` evaluates piecewise analytical kinematics (trapezoidal speed ramp, yaw turn interpolation, linear vertical transitions, and closed-form circular loiter orbits around an immutable orbit center) and advances entities causally at exact event ticks (`terrestrial-arrival`, `terrestrial-waypoint`, `terrestrial-obstruction`, `terrestrial-vertical-complete`) with configurable per-unit interrupt flags (`PlanetaryNotificationPreferences`).
- **Spatial Indexing & Sparse Persistence:** `SeededCampaign` incrementally updates each body's `PlanetarySpatialTree` (`PlanetarySpatialHierarchy.cs`) on placement, configuration, movement, and removal, while preserving sparse backward-compatible checkpoints (0 bytes for bodies without terrestrial entities).

## 4. Presentation & Space-Map Isolation

- Terrestrial entities render **only** on 2D PixiJS (`PlanetMap2d.tsx`) and 3D Babylon.js (`PlanetMap3d.tsx`) planetary surface maps inside the Celestial Body Workspace.
- System and galaxy space maps (`MultiscaleMap2d` / `MultiscaleMap3d`) and `/api/universe/system/snapshot` (`spacecraft`) **never** display terrestrial markers or coordinates.
- Planet and System info cards (`UniversalInspector.tsx`) and the expandable Object Navigator tree (`ObjectNavigator.tsx`) display observer-scoped terrestrial presence counts and nested surface units (distinguishing `Unsurveyed` from `None`), opening the parent body's workspace with that entity selected on click/tap.

## 5. Known Limitations & Explicit V2+ Exclusions

The following systems are intentionally excluded from Terrestrial Operations V1 and deferred to future milestones:
- Multiselect, active formation movement, and ORBAT / unit composition editing (`ParentOrganizationId` and `Quantity` are persisted foundation fields only).
- Fuel consumption, logistics/supply chains, maintenance, and endurance limits.
- Airfields, takeoff/landing cycles, carrier operations, and RTB automation.
- Roads, bridges, tunnels, canals, and player-built mobility infrastructure.
- Weather, dynamic winds, ocean currents, and tidal cycles.
- Combat, weapons, sensors/detection cones, radar/sonar propagation, and damage models.
- Orbital launch, reentry, and transatmospheric transport.
