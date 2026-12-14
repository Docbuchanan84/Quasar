# Quasar Gameplay Inventory & Design Handoff

*Last audited against code: 14 December 2026 (`src/Quasar.Simulation`, `src/Quasar.Server`, `src/Quasar.Client`).*

This document is the public, code-grounded map of **what gameplay actually exists in Quasar today**, **what exists only as an early foundation**, and **what has not been built yet**. It is intended for the project owner and collaborating design/engineering assistants so design conversations start from verified implementation facts rather than assumptions.

> **Source-of-truth boundary:** Code and tests define what is *implemented*. `docs/DECISIONS.md` defines what is *approved vs. proposed/deferred*. The owner's private Google Game Design Record carries overarching design discussions and unapproved brainstorms. Implementing a playable slice does not lock in permanent product architecture unless marked Approved in `docs/DECISIONS.md`.

---

## 1. Architectural Invariants (Non-Negotiable Baseline)

Any new gameplay design must respect these confirmed project pillars:

1. **Authoritative C# Simulation (`Quasar.Simulation`):** All canonical state, physics, scheduling, logistics, and validation live in headless `.NET 10` C# with zero dependency on ASP.NET, React, or map libraries.
2. **True 3D Space & Continuous Planetary Coordinates:** Galactic space is 3D (`GalacticSectors`, `SystemReferenceFrame`); planetary surfaces use continuous geodetic latitude/longitude/elevation/depth coordinates (`PlanetaryCoordinates`), not hex/tile grids.
3. **Host-Owned Time & Persistence (`Quasar.Server`):** `Once` / `Continuous` time advancement, exact event pauses, and SQLite campaign checkpoints (`SeededCampaignCheckpoint`, strict `SimulationStateJson`) run on the host—never in browser tab timers.
4. **iPhone 17 Pro Safari Pillar:** Core inspection, map navigation, orders, and management must work comfortably on a portrait iPhone screen without hover-only, mouse-only, or keyboard-required controls, alongside desktop views.
5. **Parametric Engineering & Learning Pillar:** Component/assembly designers use structured parameters (dropdowns, sliders, exact numbers, toggles) that drive real C# physics and reshape technical visuals while explaining trade-offs.
6. **Approved Frontend Stack:** React + TypeScript + Vite for UI/data, PixiJS for 2D maps, Babylon.js for 3D maps/globes and Graph Studio.

---

## 2. Current Playable Gameplay Loop (`Sol Industrialization`)

Today, a player starting a seeded **Sol Industrialization (Luna Bootstrap)** campaign can play a complete **civilian spaceflight and lunar industrialization sandbox**:

1. **Survey & Inspect:** View the 3D Sol system and 2D/3D planetary terrain/contours (real NASA/NOAA/USGS survey packs on Mercury, Venus, Earth, Mars, and Luna, plus deterministic `PlanetaryBackbone` v2 across 22+ moons/dwarf planets/asteroids).
2. **Extract & Refine:** Mine lunar regolith/ilmenite/water-ice at *Tranquillitatis Mine* and process it at *Lunar Base Alpha* (smelters, sintering kilns, parts fabricators, electrolysis, construction bays, research labs, fission/solar power grids).
3. **Automate Multi-Domain Logistics:** Dispatch rovers directly or via **Operations & Orders** repeating queues, resupply policies, or 57× **Corridor Batch** services; launch cargo from lunar spaceports to **Earth Staryard**; dock, refuel, load, and fly **Cislunar Clipper** across multi-leg orbital sequences.
4. **Research & Design:** Run projects across the 14-node civilian technology tree at operational research labs, design/test-burn/refit custom fusion torch drives, and inspect/edit tech & design graphs in `/graph-studio/`.
5. **Command & Delegate (Aurora + CMO Style):** Use the **Ops** tab to command individual ships/rovers/facilities with Future Shadow-State multi-leg queues, deploy standing missions (*Autonomous System Survey Sweep*, *Interplanetary Orbital Freight Line*, *Intermodal Relay*), approve/reject Command Inbox proposals, inspect Dry-Run timeline conflicts, and trace Causal Root-Cause blocker chains.

**Where the loop currently stops:** After mining, smelting, researching, and hauling cargo to Earth Staryard, there is **not yet a shipyard vessel-construction pipeline** to turn those refined materials into brand-new custom ships/colony kits, **no rich discovery/anomaly rewards** for exploring beyond Luna, and **no interstellar transit mechanic** to fly out of Sol into the generated 3D star systems.

---

## 3. Subsystem-by-Subsystem Audit

### A. Implemented & Playable Today

| Domain | Implemented Mechanics & Simulation Modules | Player Surfaces | Key Limitations / Pending Checks |
| --- | --- | --- | --- |
| **Galaxy, Orbits & Maps** | 3D deterministic galaxy (`GalacticSectors`, `SystemFormation`, `StellarDescriptors`), authored Sol (`SolarSystem`, `AuthoredSystems`, `KeplerianPropagator`), floating-origin multiscale 2D PixiJS & 3D Babylon.js maps (`1 cm/px` to `0.97 pc/px`), Lock Screen iPhone arrival push alerts. | `/campaign/map` (2D/3D), `/galaxy-lab/` | Physical iPhone 17 Pro Safari 3D/cellular/lifecycle sign-off still pending. |
| **Spacecraft Propulsion & Flight** | Finite-burn Lambert course planning (`TrajectoryPlanner*`, `CourseSearch`, `FiniteCourse`), `Fastest` / `Efficient` / `Direct` profiles, gravity-well transitions, fuel depletion, fusion torch, fission-electric (`Surveyor`), solar sail (`Sundiver`), orbital docking/refueling/cargo transfers recalculating ship mass & Δv (`SeededCampaign.Logistics.MultiDomain.cs`). | Map Inspector, `CoursePanel`, `Ops → Command` | No collision avoidance, orbital rendezvous-with-moving-ship UI, or towing physics yet. |
| **Planetary Geography & Surface Mobility** | Continuous lat/lon worlds, `.bin.delta.gz` real DEM survey packs with $C^1$ monotone bicubic interpolation & curved B-spline contours, bathymetry, atmosphere/pressure, subsurface geology (`PlanetaryGeography`, `PlanetaryGeology`, `PlanetaryHydrology`, `PlanetaryAtmosphere`), placement & A*/waypoint routing for rovers, boats, subs, and aircraft (`PlanetaryOperationsEngine`, `PlanetaryRouting`). | Body Workspace (`ContextualWorkspaces`, `PlanetMap2d`, `PlanetMap3d`, `TerrestrialOpsPanel`) | Real-data packs exist for 5 Sol worlds; other Sol/generated worlds use deterministic backbone. |
| **Industrial Economy & Logistics** | ~18–20 physical commodities (`EconomyMaterials`), composable facility modules (`IndustrialFacilities`), production recipes (`ProductionRecipes`), resource deposits & extraction (`ExtractionEngine`), inventory reservations (`InventoryLedger`), piecewise-analytical heap scheduler (`SeededCampaign.AdvanceTo`), discrete hauls, resupply policies, roads/pipelines/conveyors, 57× `ScheduledCorridorService`, analytic spaceport ascent/descent (`SpaceportTransfer`), workforce cohorts (`PopulationCohorts`). | `/campaign/economy`, `FacilityIndustryPanel`, `LogisticsPanel`, `SettlementPopulationPanel`, `Ops` | Physical constraints only (no money/markets in V1); no shipyard hull-building yet. |
| **Operations & Orders (V1–V2)** | Unified Aurora + CMO command layer (`OperationsModels`, `OperationsCapabilities`, `OperationsTemplates`, `SeededCampaign.Operations*.cs`): 5 instruction tiers, Future Shadow-State contextual unlocking, multi-leg ship/rover/facility queues, step reordering, 3-slot lossless interrupt stack, hysteresis conditional rules (including `PropellantLowPercent`), standing missions (`SystemSurveySweep`, `OrbitalFreight`, `IntermodalRelay`, `LogisticsSupply`, `IndustrialProduction`, etc.), 8 SOP templates, Command Inbox, Dry-Run conflict timeline, Causal Blocker Chains. | `/campaign/operations` (`Active` / `Command` / `Missions` / `Plan` + mobile bottom-sheet inspector) + contextual `Orders & Ops →` handoffs | Physical iPhone 17 Pro Safari check pending; military/medical/salvage remain future domain plugins on the shared contract. |
| **Engineering, Tech & Graph Studio** | Interactive Fusion Torch Designer with test burns & refits (`FusionTorchDesigner`), component/ship design catalog (`EngineeringDesignCatalog`), 14-node civilian tech graph with facility research labs (`TechnologyGraph`), standalone Graph Studio V1/V2 + recursive coplanar nested boards (`src/Quasar.Simulation/Graphs/`, `src/Quasar.Client/src/graph-studio/`). | `/campaign/engineering`, `/torch-designer/`, `/graph-studio/` | Full cross-domain parametric designer (reactors, hulls, sensors, weapons) not yet built beyond the torch prototype & catalog v1. |
| **Persistence, Hosting & Agent MCP** | SQLite campaigns & rotating checkpoints (`SimulationStateJson`), dirty-only autosave, private Tailscale hosting scripts, token-efficient `Quasar.Mcp` (`v1.1.0`) for disposable & live playtesting. | Main Menu (`/`), `/tools`, `Quasar.Mcp` | Unattended Windows startup after reboot remains open. |

### B. Early Foundation (Plumbing Exists, Gameplay Loop Is Thin)

| Area | What Exists Today | What Is Missing |
| --- | --- | --- |
| **Exploration & Discovery** | Orbital surveys upgrade resource knowledge (`None → RemoteScan → OrbitalDetailed`); `SystemSurveySweep` automates multi-body flights. | No anomalies, geological/scientific sites, surface rover sampling expeditions, multi-stage mystery chains, or research/tech/story payoffs from discovery. |
| **Shipbuilding & Fleet Organization** | Component/ship designs, orbital staryards, facility module construction, and test/scenario `SpawnVessel`. | No shipyard slipways converting refined materials into custom ships/rovers/colony kits; no naval task-force/fleet hierarchies, formations, or detach/attach inheritance. |
| **Colonies, Economics & Society** | Population skill cohorts (Workers/Technicians/Engineers) staffing facilities and consuming life-support commodities. | No budgets/currency/trade markets, private civilian corporations, colony growth/migration/morale, hospitals, or simulated industrial accidents/emergencies. |
| **Interstellar Travel** | Thousands of deterministic 3D star systems & procedural planets exist in `GalacticSectors` / `SystemFormation`. | No jump points, warp/interstellar drives, or slow-boat transit allowing a civilization's ships to actually depart Sol and colonize another star. |
| **Onboarding & Visual Feedback** | Playable Sol sandbox + Operations Register + Blocker diagnostics. | No guided opening advisor/milestones/tutorial, and no animated map indicators for active cargo corridors, mining pulses, or construction progress. |

### C. Not Built Yet (Zero Simulation Code)

- **AI Civilizations & Diplomacy:** No alien or rival human empires, neutral factions, treaties, trade partners, or intelligence/espionage.
- **Characters & Leadership Simulation:** Commander/director names in Operations are display strings only—no character attributes, skills, XP, workload, aging, promotions, or AI commander judgment.
- **Space Sensors, Stealth & Fog-of-War Contacts:** No active/passive thermal/EM/radar detection of spacecraft, stealth signatures, ECM, or unidentified contacts.
- **Military, Combat, Damage & Salvage:** No weapons, missiles, armor, shields, point defense, component damage, ship repairs, towing disabled ships, or salvageable wrecks (explicitly deferred during Economy V1).
- **Politics, Government & Civilian Institutions:** No laws, taxation, public/private budgets, independent shipping lines, or autonomous emergency/medical institutions generating real tickets.
- **Audio & Victory/Era Progression:** No sound effects/music or era victory/milestone system.

---

## 4. Candidate Next Design Tracks (For Owner + Design AI Discussion)

None of the following are approved yet; they represent the highest-leverage next milestones given today's codebase:

1. **Exploration & Discovery Gameplay:** Model discoverable signatures, anomalies, scientific sites, and hazards across Sol and generated worlds; link **Orbital Survey → Surface Rover/Lander Investigation → Research / Tech / Rare Resource / Narrative Payoffs** directly through Operations & Orders.
2. **Shipyard Construction & Expansion Loop:** Close the industrial loop by allowing orbital shipyards (starting with *Earth Staryard*) and surface vehicle bays to build new ships, rovers, and colony starter kits from mined/refined BOMs, unlocking genuine multi-world colonization (Mars, Europa, Titan, Ceres).
3. **Interstellar Travel & Multi-System Expansion:** Add a physically grounded interstellar travel mechanism (jump points, gateway construction, or high-energy interstellar drives) so players can actually use the generated 3D galaxy.
4. **Living Civilization vs. Rivals & Military Fork:** Decide whether the next major post-expansion pillar is **Civilian Depth** (characters with real judgment, private corporations, money/contracts, medical/salvage incidents) or **Sensors, Fleets & Rivals** (detection/contacts, fleet hierarchy, diplomacy, combat).
