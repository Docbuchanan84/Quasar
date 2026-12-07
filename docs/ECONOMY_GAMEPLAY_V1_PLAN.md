# Economy Gameplay V1 — Technical Implementation Plan

**Proposed plan for owner review · 6 December 2026**

Transform Quasar from a physical multi-system and planetary simulation into a playable, causally consistent simulation of humanity industrializing the Solar System. Bring Sol's applicable worlds onto the exact same geography, placement, mobility, and map contracts as procedurally generated systems first; then deliver a playable Luna industrial loop early (Phases A–D1) before broadening into multi-domain logistics, population cohorts, component-up civilian engineering, technology progression, and integrated Sol gameplay (Phases D2–G).

Umbrella milestone: [Issue #128](https://github.com/Docbuchanan84/Quasar/issues/128) · Baseline audited: `origin/main` @ `224fc1f` (6 December 2026).

[1. Scope & Authority](#1-scope-and-authority) · [2. Current-State Code & Issue Audit](#2-current-state-code-and-issue-audit) · [3. Core Architecture & Shared Contracts](#3-core-architecture-and-shared-contracts) · [4. Dependency-Ordered Implementation Phases (A–G)](#4-dependency-ordered-implementation-phases-ag) · [5. Subordinate GitHub Issues](#5-subordinate-github-issues) · [6. Performance & Benchmarking Strategy](#6-performance-and-benchmarking-strategy) · [7. Risks & Mitigations](#7-risks-and-mitigations) · [8. Material Decisions Requiring Owner Approval](#8-material-decisions-requiring-owner-approval) · [9. V1 Definition of Done & Deferrals](#9-v1-definition-of-done-and-explicit-deferrals)

---

## 1. Scope and Authority

- **Established requirements ([Issue #128](https://github.com/Docbuchanan84/Quasar/issues/128), [DECISIONS.md](DECISIONS.md)):**
  - C# (`Quasar.Simulation`) owns canonical game state, calculations, conservation laws, and time advancement headlessly without a running browser.
  - React (controls/data/inspectors), PixiJS (2D maps/schematics), and Babylon.js (3D space/globes) visualize the same authoritative state across desktop and iPhone 17 Pro Safari (portrait and landscape).
  - Sol surface parity is the first dependency; Sol and generated systems must execute the same economic, resource, facility, and logistics rules with zero Sol-only gameplay engine.
  - Achieve a repeatable, player-driven industrial loop early (Luna extraction -> physical cargo hauling -> processing/manufacturing -> facility construction/expansion) without mandatory developer spawning or teleporting supplies.
  - Combat, weapon design, and battle resolution are explicitly deferred while preserving existing military archetypes (`TankCompany`, `NavalShip`, `Submarine`, `AtmosphericCraft`) and movement capabilities.
  - Do not migrate live campaigns, republish the private Tailscale preview host, or add unapproved major runtime dependencies (new databases, ECS frameworks, WebSockets) without explicit owner authorization.
- **Shared Game Design Record provenance:**
  - Verified live read of the owner's shared *Quasar — Game Design Record* (accessed via [SOURCES.md](SOURCES.md)) on 6 December 2026. Tab 1's latest reconciliation entry is dated 5 December 2026 (`f6407018`); Tab 2 (*The Component Designer*) is currently an empty placeholder. Read access was verified; write access was not tested and no external edits were made.
  - Confirmed design directions reconciled here: continuous multi-layer planetary environments, hybrid permanent bodies + aggregate small-body fields, seconds-to-30-day causal time advancement with pause look-ahead, parameter-driven engineering without manual CAD/drawing, teaching while engineering, cohort-based ordinary populations alongside future individual characters, technical command-and-control UI philosophy, and iPhone-first touch usability.
- **Proposal vs. Approval boundary:**
  - Everything in Sections 3–8 below is **Proposed** unless explicitly linked to an existing **Approved** entry in [DECISIONS.md](DECISIONS.md). Implementation of Phase A onward begins after owner review of the material architectural decisions in Section 8.

---

## 2. Current-State Code and Issue Audit

Audited directly against `origin/main` (`224fc1fce295ba1b560bae485230355401193edd`), inspecting `src/Quasar.Simulation/`, `src/Quasar.Server/`, `src/Quasar.Client/`, and `tests/Quasar.Simulation.Tests/`.

### 2.1 Implemented Foundations vs. Concrete Code Gaps

| Domain | Verified Shipped Implementation (`origin/main`) | Concrete Code-Level Gaps for Economy V1 |
| --- | --- | --- |
| **Authored Sol & Generated Systems** | `SolarSystem.cs` defines 40 `CelestialBody` entries (Sun, 8 planets, 5 dwarf planets, 18 moons, 5 asteroids, 1 comet, 2 Earth stations) + 2 `AggregateSmallBodyField` belts (`belt-main`, `belt-kuiper`). `SystemCatalogueBuilder.cs` derives full `PlanetaryGenerationDescriptor` records for generated worlds. | `SystemCatalogueBuilder.Build` (`:94-102`) returns an **empty** `Descriptors` dictionary for Sol. `SeededCampaign.InspectBodyGeography` (`:283`) and `GeneratedPlanetaryEnvironmentRegistry` (`PlanetaryBackbone.cs:1525-1561`) hard-branch Sol to `AuthoredPlanetaryEnvironmentRegistry.Default`, which defines recipes for **only the 8 major planets**. |
| **Planetary Geography & Backbones** | `PlanetaryBackbone.cs` v2 (`6×64²` cubed-sphere, 576.2 KiB/planet via shared `PlanetaryGridTopology`), Priority-Flood rivers, multi-fluid hydrography (`Water`, `Brine`, `Methane`, `Ethane`), `PlanetaryBiomes.cs`, `PlanetaryLocalGeographyService` (16 MiB LRU tile cache, 4 workers, 24 queue), `PlanetarySurveyPacks` (4 offline packs: Earth, Mars, Mercury, Venus). | **1)** Without offline survey packs installed (e.g. fresh clones, CI, default `SeededCampaign.AdvanceTo(deadline)`), even Earth/Mars/Mercury/Venus return `HasTerrain=false` (`Unavailable`) and reject placement. **2)** All 18 Sol moons (including **Luna** and **Titan**), 5 dwarf planets, and 6 small bodies fall through to `GenericUnavailableRecipe` (`HasTerrain=false`). **3)** 14 Sol bodies (including Titan, Europa, Io, Enceladus, Vesta) specify `IntermediateRadiusKm`, causing `BodyReferenceShape.SupportsGeodeticCoordinates()` (`PlanetaryModels.cs:49`) to return `false` and hard-block coordinates, geography, atmosphere, and placement. |
| **Resources & Survey Knowledge** | `PlanetaryGeology.cs` defines 11 materials (`Solid` / `Liquid`), `PlanetaryOccurrence` (with depth/grade/mass/center/radius fields), and `BackboneGeologyProvider` (`PlanetaryBackbone.cs:1645-1763`). `PlanetaryAtmosphere.cs` exposes `AtmosphericConstituent` partial pressures and densities. `CivilizationKnowledgeState` (`SeededCampaign.cs:58-97`) gates system/body visibility (`Unknown/Detected/Visited/Surveyed`). | **1)** `PlanetaryMaterialPhase` lacks `Gas`. **2)** `BackboneGeologyProvider.Profile` sets `InPlaceMassKg = null`, `RadiusKm = null`, and non-unique `$"{bodyId}-{resourceId}"` IDs — no bounded finite deposits exist on generated worlds. **3)** Sol volatiles (`mercury-polar-ice-potential`, `mars-shallow-ice-potential`, `earth-appalachian-groundwater-potential`) have all numeric fields `null`. **4)** No mutable depletion delta, no dispersed reservoir extraction rate model, no sub-body prospecting/survey knowledge, and no unified link between geology/fluids/gases/spacecraft propellants. |
| **Placement, Spatial Index & Terrestrial Ops** | `PlanetarySurfacePlacement.cs` defines 6 MVP archetypes (`TankCompany`, `NavalShip`, `Submarine`, `AtmosphericCraft`, `SurfaceFacility`, `SubterraneanFacility`), 2D OBB / 3D slab `PlanetarySpatialRegion`, and `PlanetarySpatialTree` (`PlanetarySpatialHierarchy.cs`, 64-byte nodes, 0 B/query allocations). `PlanetaryOperationsEngine.cs` + `PlanetaryRouting.cs` provide world-agnostic mobility, Auto A* (3,500-node cap), Manual strict routing, direct lookahead, and causal arrivals. | **1)** `SurfaceFacility` and `SubterraneanFacility` carry dimensions/label/quantity only — no installed modules, recipes, storage, power, labor, or construction. **2)** No civilian cargo/passenger vehicle archetypes, cargo holds, fuel/endurance, or infrastructure links. **3)** **Existing bug discovered in audit:** `TerrestrialOpsPanel.tsx:859` & `shellApi.ts:447` send `operation: 'controls'` to `/api/universe/system/planetary/order`, whereas `UniverseSession.Planetary.cs:448` expects `"update"`/`"updatecontrols"` (HTTP 400). |
| **Spacecraft, Stations & Engineering** | `SystemFlightOperations.cs` supports arbitrary seeded spacecraft (`pathfinder`, `surveyor`, `sundiver`), finite burns, patched courses, solar sails, and refits (`fit-designed-torch` already exists on `UniverseSession.Spacecraft.cs`). `FusionTorchDesigner.cs` computes authoritative parametric engine physics and 30 s comparison burns. | **1)** `station-oneill` and `station-staryard` are static `CelestialBody` markers (`Physical=null`) — cannot hold inventory, dock ships, run industry, or be built. **2)** Spacecraft have no cargo/passenger holds, no variable payload mass in `SpacecraftPropulsion`, and no docking/surface-to-orbit transfer. **3)** `TorchDesignerEndpoints` `/fit-status` and `TorchDesigner.tsx` hardcode `LabSession` (Legacy only); `EngineeringWorkspace` Ship Designer tab is read-only; no persistent C# component/assembly design library or tech graph exists. |
| **Clock, Scheduler & Persistence** | `MultiSystemCampaign.cs` uses a generation-stamped `PriorityQueue` min-heap and `CampaignEventChain.Resolve` (Kahn topological sort) for deterministic same-tick spacecraft events. `SeededCampaignCheckpoint` v1 (`state_format = 1001`) stores sparse deltas in SQLite (`user_version = 2`, WAL, SHA-256, Online Backup API) with 0 bytes for dormant systems. `UniverseRunner` drives Continuous/RealTime ticks every 250 ms. | **1)** `SeededCampaign.AdvanceTo` (`:372-420`) has a hard `guard++ < 512` loop cap (risks silently truncating long advances with many events!) and linearly scans `planetaryEntities.Values` on every boundary. **2)** `SeededCampaign.Restore` (`:1240`) enforces strict `FormatVersion == CurrentFormatVersion` (needs explicit `v1 -> v2` forward reader when Economy state lands). **3)** `CampaignLifecycle` / `CampaignRunner` (300 s autosave, startup recovery, shutdown save) currently manages **Legacy `LabSession` only**, leaving `UniverseSession` manual-save-only! |

### 2.2 Sol Body-by-Body Parity Audit Summary (40 Modeled Entities + 2 Belts)

| Parity Tier | Modeled Sol Bodies | Current Runtime Status on `origin/main` | Target Phase A Parity Contract |
| --- | --- | --- | --- |
| **Tier 1A: Inner Solid Worlds (Survey-Pack Eligible)** | `planet-mercury`, `planet-venus`, `planet-earth`, `planet-mars` (4) | Authored recipes exist, but **fail completely (`HasTerrain=false`) when offline packs are absent**; Mercury & Venus lack `DatumId` and `Placement`. | Preserve exact scientific packs (`SurveyDerived`) when installed; activate explicit provenance-tagged `PlanetaryBackbone` v2 fallback when packs are absent; add `DatumId` + valid `Placement` to Mercury & Venus. |
| **Tier 1B: Major Solid Moons & Dwarf Worlds (Spherical/Oblate)** | `moon-moon` (**Luna**), `moon-ganymede`, `moon-callisto`, `moon-iapetus`, `moon-umbriel`, `moon-titania`, `moon-oberon`, `moon-triton`, `moon-charon`, `dwarfplanet-pluto`, `dwarfplanet-ceres`, `dwarfplanet-eris` (12) | `Shape.Kind = ApproximateFigure`, `DatumId = null`, **no recipe (`Unavailable`)**, `HasTerrain=false`, placement blocked, Pluto's atmosphere inaccessible. | Promote to `SolidSurface` with IAU reference `DatumId`, real-world `BodyEnvironment`/`Classification` + curated `PlanetaryGenerationDescriptor`, deterministic `PlanetaryBackbone` v2 terrain/geology/atmosphere, full 2D/3D maps, placement & mobility. |
| **Tier 1C: Nearly-Spherical Triaxial Moons & Large Asteroids** | `moon-titan`, `moon-io`, `moon-europa`, `moon-enceladus`, `moon-rhea`, `moon-miranda`, `moon-ariel`, `asteroid-vesta`, `asteroid-pallas`, `asteroid-hygiea` (10) | **Hard-blocked** by `SupportsGeodeticCoordinates() == false` (e.g. Titan blocked by 0.014% triaxiality despite having `TitanEnvironment()`!), or missing `Rotation` (Hygiea). | Preserve measured triaxial axes in physical inspection while exposing an explicit IAU-style **mean-ellipsoid geodetic mapping datum** (`SolidSurface`), curated descriptors (including Titan's 1.47 bar N₂/CH₄ atmosphere + methane/ethane seas and Europa/Enceladus ice shells), and full 2D/3D parity. |
| **Tier 2: Gas & Ice Giants** | `planet-jupiter`, `planet-saturn`, `planet-uranus`, `planet-neptune` (4) | `AtmosphericPressureLevel` (1 bar), 0.1–2 bar atmosphere columns; allows `Atmospheric` placement only; `HasTerrain=false`. | Keep explicit 1-bar pressure-level & orbital contract (no fictitious solid ground); align descriptors so atmospheric gas-collection & aerostat operations use the same contracts as generated giants. |
| **Tier 3: Extreme Irregular / Micro-Gravity Small Bodies** | `moon-phobos`, `moon-deimos`, `asteroid-eros`, `asteroid-bennu`, `dwarfplanet-haumea`, `dwarfplanet-makemake`, `comet-halley` (7) | Triaxial or `GM=0` (Makemake, Halley) or missing rotation (Bennu, Haumea, Makemake, Halley); cryptic `"No geography model is configured."` | Explicitly classify as `SmallBodyAnchor` (low-gravity micro-site / orbital anchor representation with clear capability flags and truthful UI status rather than broken surface terrain). |
| **Tier 4: Non-Surface Celestial & Aggregate Entries** | `star-sun` (1), `station-oneill`, `station-staryard` (2), `belt-main`, `belt-kuiper` (2) | Sun = `Photosphere`; stations = static orbit points (`Physical=null`); belts = `SmallBodyFields` only. | Sun remains `Photosphere` (future solar flux source); stations gain first-class `OrbitalFacility` economic identity in Phase C/D2; belts retain aggregate regional survey/mining extension seam. |

### 2.3 Open Issues & Pull Requests Reconciliation

| Item | State | Relationship to Economy Gameplay V1 |
| --- | --- | --- |
| **[Issue #128](https://github.com/Docbuchanan84/Quasar/issues/128)** | Open | Umbrella milestone for this plan. |
| **[Issue #67](https://github.com/Docbuchanan84/Quasar/issues/67)** (Planets 0.2) | Open | Implemented in code; open for physical-device & finer scientific pack coverage. Economy V1 reuses its geography, hydrology, geology, and survey-pack contracts verbatim. |
| **[Issue #69](https://github.com/Docbuchanan84/Quasar/issues/69)** (Universe Gen 0.1) | Open | Phases A–K merged; open for physical iPhone `/galaxy-lab/` check. Economy V1 extends `SeededCampaign`, `PlanetaryBackboneCache`, `CivilizationKnowledgeState`, and `/api/universe/*`. |
| **[Issue #105](https://github.com/Docbuchanan84/Quasar/issues/105)** (Unified UI 0.1) | Open | Implemented in PRs #106–#127; open for physical iPhone acceptance. Economy V1 extends the existing shell, maps, workspaces, and Engineering tab without adding a separate lab. |
| **[Issue #124](https://github.com/Docbuchanan84/Quasar/issues/124)** (Terrestrial Ops V1) | Closed | Merged in PR #125. Reused for ground/sea/sub/air mobility, routing, and `PlanetarySpatialTree`. Audit bug (`operation: 'controls'` mismatch) will be fixed in Phase A. |
| **[Issue #41](https://github.com/Docbuchanan84/Quasar/issues/41)** (Fleet gravity scan) | Open | Performance warning: Economy V1 must use heap-indexed analytical scheduling and never add per-step linear scans over dormant systems or idle fleets. |
| **[PR #117](https://github.com/Docbuchanan84/Quasar/pull/117)** & **[PR #55](https://github.com/Docbuchanan84/Quasar/pull/55)** | Open (docs) | Both are documentation-only reconciliation PRs touching `docs/DECISIONS.md`, `docs/PROJECT_PLAN.md`, `docs/DEVLOG.md`. Merge/close conflict awareness flagged in Section 8. |

---

## 3. Core Architecture and Shared Contracts

### 3.1 System Context & Data Flow

```mermaid
flowchart TB
  subgraph Immutable["Immutable / Seeded World Layer (0 bytes saved for dormant worlds)"]
    M["UniverseManifest + Pinned Stage Versions"]
    S["SolBodyDescriptorCatalog + Optional Scientific Survey Packs"]
    G["GeneratedSystemCatalogue + PlanetaryBackbone v2 (6x64^2)"]
    R["Deterministic Deposit & Reservoir Catalog (Solid / Liquid / Gas)"]
    M --> S
    M --> G
    S --> R
    G --> R
  end

  subgraph Authoritative["Authoritative Mutable Economy & Operations (Sparse SeededCampaign State)"]
    K["CivilizationKnowledgeState + ResourceSurveyState"]
    D["Sparse Deposit Depletion Deltas"]
    F["EconomicFacilities (Surface / Subterranean / Orbital) + InstalledConfigurations"]
    I["LocationInventories (Atomic Mass/Volume/Phase Ledger)"]
    P["ProductionOrders + ConstructionProjects"]
    L["TransportOrders + CargoHolds + InfrastructureLinks + Terminals"]
    C["PopulationCohorts + WorkforceAllocation"]
    E["EngineeringDesignCatalog + TechnologyState"]
  end

  subgraph Scheduler["Unified Causal Clock (SeededCampaign.AdvanceTo)"]
    H1["Spacecraft Heap (MultiSystemCampaign)"]
    H2["Terrestrial Mobility Heap (PlanetaryOperationsEngine)"]
    H3["Analytical Economy Heap (Next Stockout / Full / Completion / Delivery)"]
    EV["Canonical Same-Tick Event Coordinator + Interrupt Policy"]
    H1 --> EV
    H2 --> EV
    H3 --> EV
  end

  R --> K
  R --> F
  D --> F
  F <--> I
  P <--> I
  L <--> I
  C --> F
  E --> F
  E --> L
  F --> H3
  P --> H3
  L --> H2
  L --> H1
  C --> H3
  Authoritative --> API["Observer-Gated /api/universe/* + SQLite Checkpoint v2 (1002)"]
  API --> UI["Unified React Shell + PixiJS 2D + Babylon.js 3D (Desktop & iPhone)"]
```

### 3.2 Key Architectural Principles & Domain Contracts

1. **Primary Runtime Family (`SeededCampaign`):**
   - Economy Gameplay V1 targets `SeededCampaign` (`/api/universe/*`, SQLite `state_format = 1001 -> 1002`) because it already provides authored Sol alongside generated systems, `PlanetarySpatialTree`, `PlanetaryOperationsEngine`, observer visibility gating, global asset discovery, and `UniverseRunner` Continuous time.
   - Legacy `SystemLab` (`/api/lab`, v1–v14) remains untouched, regression-tested, and backward-compatible.
2. **Unified Sol + Generated Environment Registry (`CompositeSolEnvironmentRegistry`):**
   - Instead of `AuthoredPlanetaryEnvironmentRegistry.Default` returning `Unavailable` for 32 of 40 Sol bodies (and for Earth/Mars/Mercury/Venus when packs are absent), `SystemCatalogueBuilder.Build(Sol)` supplies curated `PlanetaryGenerationDescriptor` entries grounded in real-world NASA/JPL/IAU data for all applicable Sol bodies.
   - When an offline scientific survey pack (`earth-etopo60-v1`, `mars-mola16-v1`, `mercury-messenger-v1`, `venus-magellan-v1`) is installed, it remains the authoritative elevation/hydrology source (`SurveyDerived`). When absent — and for all Sol moons, dwarf planets, and major asteroids — the common `PlanetaryBackbone` v2 (`6×64²`) generates deterministic terrain, hydrology, biomes, and geology with honest `Modelled`/`Synthetic` provenance.
   - Slightly triaxial bodies (Titan, Europa, Io, Enceladus, Rhea, Miranda, Ariel, Vesta, Pallas) keep their exact measured triaxial radii in physical properties while providing an explicit IAU-style **mean-ellipsoid mapping datum** (`GeodeticMappingShape`) so geodetic coordinates, tiles, placement, and mobility work identically to generated worlds.
3. **Material, Deposit, Reservoir & Inventory Separation (Conservation of Mass):**
   - Extend `PlanetaryMaterialPhase` to `{ Solid, Liquid, Gas }`.
   - Separate **immutable resource potential** from **mutable reserves** (`DepositDepletionDelta: DepositId -> ExtractedMassKg`) and **observer survey knowledge** (`ResourceSurveyState: ObserverId -> BodySurveyLevel + ProspectedDepositIds`).
   - Distinguish **finite geological deposits** (bounded canonical `DepositId`, center, radius, depth, grade, initial mass kg) from **dispersed environmental reservoirs** (atmospheric species and surface liquid bodies governed by local density/partial pressure and collector capacity — never infinite per-pixel taps).
   - **Starter V1 Commodity Catalog (~18–20 core commodities + engineered units):**
     - *Raw Solids:* `iron-ore`, `ilmenite-ore` (lunar Ti/Fe/O₂), `silicate-regolith`, `water-ice`, `rare-earth-ore`.
     - *Raw Liquids:* `water`, `crude-hydrocarbons` (biogenic worlds such as Earth only — never scattered implausibly on dead worlds), `liquid-methane` (cryo-worlds such as Titan).
     - *Raw Gases:* `hydrogen`, `helium`, `methane`, `carbon-dioxide`, `oxygen`, `nitrogen`.
     - *Refined Materials:* `steel-alloy`, `titanium-alloy`, `silicate-ceramics`, `refined-propellant` (bridging into spacecraft propellant tanks), `polymers-feedstock`.
     - *Standardized Parts:* `structural-frames`, `pressure-hulls`, `machinery-parts`, `electronic-components`, `life-support-consumables`.
     - *Engineered Equipment Units:* versioned `(DesignId, Revision)` instances manufactured from BOMs.
   - **Atomic `InventoryLedger`:** Every location (`SurfaceFacility`, `SubterraneanFacility`, `OrbitalStation`, `CargoVehicle`, `Spacecraft`) owns a `LocationInventory` with typed `StorageCapacity` per `StorageForm` (`BulkSolid`, `LiquidTank`, `PressurizedGas`, `CryoTank`, `CratedParts`, `UnitBay`) enforcing both mass (`kg`) and volume (`m³`). Every stock draw, reservation, transfer, and recipe step is atomic: no negative stock, no silent creation, and explicit accounting of tailings/waste/vented byproducts.
4. **Composable Facility Model (Distinct Concepts, Shared Across Environments):**
   - `EconomicFacility` (instance, scoped location/body/station, owner, construction state, inventory, priority)
   - `FacilityConfiguration` (installed equipment/module instantiated from a stock or designed `DesignId`, granting `CapabilityTags`, throughput scale, power demand/generation, labor demand, automation factor, and environment envelope)
   - `ProductionRecipe` (declarative inputs, outputs, byproducts, base duration, energy, labor hours, required capabilities, required tech)
   - `ProductionOrder` (execution state, batch/target/continuous mode, progress, effective rate, explicit `BottleneckReason`)
   - The same rules execute on surface pads, subterranean mines, future subsea/atmospheric platforms, and orbital stations (`station-oneill`, `station-staryard`, and player-built orbital stations); environment affects structural/life-support/utility prerequisites and modifiers, not separate codebases.
5. **Analytical Event-Driven Economy Scheduler (Zero Per-Second Ticking):**
   - Rather than iterating every facility, population cohort, and commodity every simulated second, each active economic site computes its **piecewise-constant net rates** whenever state changes (order edited, shipment delivered, storage filled, stock depleted, construction finished, cohort reassigned) and analytically calculates its **exact next causal boundary tick**:
     $$t_{\text{next}} = t_{\text{now}} + \min(\Delta t_{\text{input empty}},\ \Delta t_{\text{output full}},\ \Delta t_{\text{batch/build done}},\ \Delta t_{\text{deposit depleted}},\ \Delta t_{\text{cohort supply out}})$$
   - `SeededCampaign.AdvanceTo` replaces the current `guard++ < 512` loop and linear `planetaryEntities.Values` scan with a **unified generation-stamped min-heap** coordinating spacecraft (`MultiSystemCampaign`), terrestrial mobility (`PlanetaryOperationsEngine`), and economic deadlines (`EconomicSimulationEngine`), resolving simultaneous ticks in deterministic canonical order (`SystemId -> BodyId -> DomainPriority -> EntityId -> EventKind`).
   - UI reads between boundaries call a pure `EvaluateAnalyticalStateAt(atTicks)` projection without mutating state — guaranteeing numerical equivalence (within `1e-6` relative / `1e-9 kg` mass tolerance) between 1-second steps, 1-hour steps, and 30-day jumps!
6. **Sparse Persistence & Checkpoint Compatibility:**
   - Reuse SQLite `user_version = 2` (no SQLite schema migration needed).
   - Evolve `SeededCampaignCheckpoint` from v1 (`state_format = 1001`) to v2 (`state_format = 1002`) with explicit backward-compatible `v1 -> v2` restore (initializing empty economic state for existing v1 saves) and clean rejection by older v1 readers.
   - Persist only canonical mutable deltas (`EconomyStateDelta`), never UI caches, derived rates, or untouched generated deposits/worlds (0 bytes for dormant systems).

---

## 4. Dependency-Ordered Implementation Phases (A–G)

To achieve a playable industrial economy early without sacrificing long-term architecture, logistics is staged into **Phase D1 (Core Terrestrial Cargo + First Playable Luna Loop Gate)** and **Phase D2 (Multi-Domain Sea/Air/Space Logistics, Terminals & Automated Resupply)**, yielding **8 focused phases**.

---

### Phase A — Sol Surface Parity & Unified Planetary Contracts

1. **Gameplay objective:** Give Luna and all applicable Sol planets, moons, dwarf planets, and major asteroids the same usable 2D/3D surface maps, point/tile inspection, biome/geology/atmosphere queries, entity placement, and environmental mobility already available on procedurally generated worlds — while preserving scientific survey packs and realistic 1-bar gas-giant gameplay.
2. **Existing systems reused or extended:** `SolarSystem.cs`, `SolarSystem.Physical.cs`, `SolarSystem.Environments.cs`, `PlanetaryModels.cs`, `PlanetaryEnvironmentProviders.cs`, `PlanetaryBackbone.cs`, `PlanetaryLocalGeography.cs`, `PlanetarySurfacePlacement.cs`, `PlanetaryEnvironmentalMobility.cs`, `SystemCatalogueBuilder.cs`, `SeededCampaign.cs`, `UniverseSession.Planetary.cs`, `PlanetMap2d.tsx`, `PlanetMap3d.tsx`, `ContextualWorkspaces.tsx`, `TerrestrialOpsPanel.tsx`.
3. **New systems and architectural changes required:**
   - Create `SolBodyDescriptorCatalog` mapping all applicable Sol bodies (26 solid-surface bodies + 4 pressure-level giants + 7 explicit `SmallBodyAnchor` bodies) to curated real-world astronomical parameters (`EnvironmentClass`, `CoreMassFraction`, `VolatileFraction`, `BondAlbedo`, `EquilibriumTemperatureK`, `AtmosphereComposition`, `SurfacePressurePa`, `RotationPeriodHours`, `PhysicalProvenance`).
   - Add an explicit `GeodeticMappingShape` (mean-ellipsoid mapping datum) on `BodyReferenceShape` for slightly triaxial bodies (`moon-titan`, `moon-io`, `moon-europa`, `moon-enceladus`, `moon-rhea`, `moon-miranda`, `moon-ariel`, `asteroid-vesta`, `asteroid-pallas`) while preserving exact measured triaxial radii for physical inspection and volume calculations.
   - Populate missing `Classification`, `Environment`, and `DatumId` metadata across Sol moons/dwarf planets (preserving real provenance and marking modeled/estimated values honestly).
   - Introduce `CompositeSolEnvironmentRegistry`: uses installed scientific survey packs (`earth-etopo60-v1`, `mars-mola16-v1`, `mercury-messenger-v1`, `venus-magellan-v1`) as the authoritative `SurveyDerived` source when present, and deterministically generates `PlanetaryBackbone` v2 (`6×64²`) terrain/hydrology/biomes/geology/atmosphere when packs are absent AND for all Sol moons/dwarf planets/asteroids — always carrying honest provenance (`SurveyDerived` vs `Modelled` vs `Synthetic`).
   - Wire `SystemCatalogueBuilder.Build(Sol)` and `SeededCampaign.InspectBodyGeography` to use `CompositeSolEnvironmentRegistry`, keeping `AuthoredPlanetaryEnvironmentRegistry.Default` intact for legacy v1–v14 `SystemLab` saves.
   - Fix the audited Terrestrial Ops bug (`TerrestrialOpsPanel.tsx:859` & `shellApi.ts:447` sending `operation: 'controls'` instead of `'update'`).
4. **Dependencies and integration contracts:** No upstream Economy dependencies (first gate). Establishes `IPlanetaryEnvironmentProviderRegistry` parity and stable `ScopedBodyId` + `DatumId` site coordinates for Phases B–G.
5. **Player-facing interfaces and interactions:**
   - Opening Celestial Body Workspace on **Luna**, **Mars**, **Earth**, **Titan**, **Europa**, **Io**, **Ganymede**, **Callisto**, **Ceres**, **Pluto**, **Mercury**, or **Venus** immediately renders interactive 2D/3D maps, contours, biomes, geology, atmosphere, placement, and vehicle movement (even without offline 250 MB packs installed, with clear provenance badges distinguishing survey-pack data vs deterministic fallback).
   - Gas giants (`Jupiter`, `Saturn`, `Uranus`, `Neptune`) display clear 1-bar atmospheric pressure-level guidance; extreme irregular small bodies (`Phobos`, `Deimos`, `Eros`, `Bennu`, `Haumea`, `Makemake`, `Halley`) display explicit `SmallBodyAnchor` capability notices instead of cryptic unavailable errors.
6. **Persistence and compatibility implications:**
   - Zero changes to Legacy Sol v1–v14 checkpoints or `AuthoredPlanetaryEnvironmentRegistry.Default`.
   - Seeded checkpoints remain v1 (`state_format = 1001`); `UniverseGeneratorPins` retains `planetary-environment` v1 & v2 compatibility while pinning `sol-descriptors` cleanly (with backward-compatible default for existing v1 seeded saves).
   - Site coordinates (`lat`, `lon`, `DatumId`, `depthMetres`) remain stable across zoom, reload, and save/restore.
7. **Performance considerations and benchmark strategy:**
   - `PlanetaryBackboneCache` (32 MiB LRU) and shared `PlanetaryGridTopology` ensure Sol moons materialize lazily on first inspection (0 bytes at campaign start for unvisited Sol bodies).
   - Extend `Benchmark-PlanetaryBackbone.cs` to measure cold build + 4,000 samples on Luna, Titan, Europa, and Earth-fallback alongside generated worlds; assert parity within existing ~15 ms cold-build / <580 KiB retained budget per body.
8. **Automated tests and measurable acceptance criteria:**
   - Matrix test iterating all 40 Sol `CelestialBody` entries verifying exact tier classification, deterministic terrain/hydrology/biome/atmosphere/geology queries, zero pole/antimeridian seam errors, and honest provenance (never claiming `SurveyDerived` without a verified pack).
   - Parity test proving Luna (`authored/sol` / `moon-moon`) and a comparable generated `AirlessRocky` moon execute identical point/tile/placement/Auto-A* routing/mobility/save-reload flows; Titan (`moon-titan`) validates cryogenic methane-sea `NavalShip` and dense-atmosphere `AtmosphericCraft` parity!
   - Regression test verifying Earth/Mars/Mercury/Venus with temporary synthetic survey packs still return exact `SurveyDerived` control points and zero legacy v1–v14 regressions.
   - HTTP test confirming mid-course `update` control fix works end-to-end.
9. **Risks, open questions and decisions requiring owner approval:**
   - **Decision A1 (Owner Review):** Approve the provenance-tagged `PlanetaryBackbone` v2 fallback for Sol when scientific packs are absent, and the IAU-style mean-ellipsoid mapping datum for slightly triaxial Sol moons (`Titan`, `Europa`, `Io`, `Enceladus`, etc.) while keeping true triaxial radii in physical metadata.
   - **Risk:** Earth's procedural fallback when ETOPO pack is absent will not match real-world continents geographically; must display a prominent provenance banner (`"Deterministic terrain — install earth-etopo60-v1 pack for real-world Earth topography"`) so players never confuse generated continents with real Earth.
10. **Reviewable implementation and pull request boundaries:**
    - **PR A1 (`agy/economy-a1-sol-descriptors`):** `SolBodyDescriptorCatalog`, `GeodeticMappingShape`, `CompositeSolEnvironmentRegistry`, `SeededCampaign` wiring, parity matrix tests, and `TerrestrialOpsPanel` `'controls' -> 'update'` fix.
    - **PR A2 (`agy/economy-a2-sol-ui-provenance`):** Client provenance badges, `SmallBodyAnchor` / gas-giant truthful workspace messaging, Luna & Titan client/HTTP integration checks, and updated `Benchmark-PlanetaryBackbone` evidence.

---

### Phase B — Resource Geography, Survey Knowledge, Overlays & Extraction

1. **Gameplay objective:** Let players explore from system -> body -> regional occurrences -> specific sites using honest survey knowledge and map overlays, prospect promising solid, liquid, and gas sites, and operate configurable extraction facilities whose outputs enter local physical inventory subject to real reserves, energy, labor, storage capacity, and environmental limits.
2. **Existing systems reused or extended:** `PlanetaryGeology.cs`, `PlanetaryBackbone.cs` (`BackboneGeologyProvider`), `PlanetaryHydrology.cs`, `PlanetaryAtmosphere.cs`, `PlanetaryLocalGeography.cs`, `CivilizationKnowledgeState` (`SeededCampaign.cs`), `ScopedPlanetaryEntityRecord`, `PlanetMap2d.tsx`, `PlanetMap3d.tsx`, `PlanetGeographyInspector.tsx`, `SubsurfaceGeologyChart.tsx`, `terrainTiles.ts`, `UniverseEndpoints.cs`.
3. **New systems and architectural changes required:**
   - **Unified Material & Commodity Catalog (`EconomyMaterials.cs`):** Extend `PlanetaryMaterialPhase` to include `Gas`. Define the V1 starter catalog (~18–20 commodities) mapping geological materials, surface liquids, atmospheric gases, refined materials, standardized parts, and spacecraft propellants with `Phase`, `StorageForm`, and `DensityKgPerM3`.
   - **Bounded Finite Deposits & Dispersed Reservoirs (`PlanetaryResourceCatalog.cs`):**
     - Upgrade both generated (`BackboneGeologyProvider`) and Sol geology providers to emit discrete, deterministic regional/local `ResourceDeposit` footprints with stable `DepositId` (`{systemId}/{bodyId}/dep-{province}-{slot}`), canonical `(lat, lon, radiusKm, topDepthKm, bottomDepthKm)`, `MaterialId`, `GradeMassFraction`, `InitialReserveKg`, and geological realism guards (e.g., `crude-hydrocarbons` restricted to Earth/biogenic regimes; lunar polar cold-trap `water-ice` & mare `ilmenite-ore`; Titan `liquid-methane`; Venus/Mars `CO2`; gas-giant `H2`/`He`).
     - Add `EnvironmentalReservoir` evaluation for atmospheric gas collection (driven by local `AtmosphericConstituent.DensityKgPerCubicMetre` & `PartialPressurePa`) and liquid pumping (surface `Ocean`/`InlandLiquid`/`River` or subsurface aquifers), with bounded local collection rates rather than infinite pixel taps.
     - Add sparse `DepositDepletionDelta` (`DepositId -> ExtractedMassKg`) in `SeededCampaign` (0 bytes for untouched deposits).
   - **Observer-Scoped Resource Survey State (`ResourceSurveyState.cs`):**
     - Extend `CivilizationKnowledgeState` with sparse per-observer survey progression: `BodyResourceSurveyLevel` (`None` -> `OrbitalCoarse` -> `OrbitalDetailed`) and `ProspectedDeposits` (`DepositId -> ProspectedRecord { Tier, Confidence, ObservedAtTicks }`).
     - Add bounded prospecting commands (`POST /api/universe/economy/survey/start` — orbital scan or surface prospecting action taking real simulated time and completing causally on the campaign clock!).
     - Gate all resource tiles, point occurrences, and site-suitability responses through `ObserverSurveyKnowledge` BEFORE serialization, and include `surveyRevision` in `PlanetaryLocalGeographyService` cache `scopeKey`.
   - **Configurable Extraction Core (`ExtractionEngine.cs`):**
     - Support 3 phase-compatible extraction modes via facility configurations: `SolidExcavation` (surface regolith/open-pit or subterranean deposit at matching depth), `LiquidPumping` (surface fluid or aquifer), and `GasCollection` (atmospheric intake/separator in collisional atmosphere).
     - Validate site compatibility (reject gas collector in vacuum, reject surface excavator on a deep deposit without subterranean access, reject liquid pump on dry regolith).
     - Route extracted output into local facility inventory (introduced cleanly here or shared with Phase C's `InventoryLedger`), throttling or pausing with explicit `BottleneckReason` when storage fills or reserves deplete.
4. **Dependencies and integration contracts:** Depends on **Phase A** (Sol parity). Publishes stable `CommodityId`, `DepositId`, `ResourceSurveyState`, and `ExtractionYieldModel` contracts consumed by Phases C–G.
5. **Player-facing interfaces and interactions:**
   - **Multi-scale discovery:** System/Body inspector shows honest survey status (`Unsurveyed` / `Coarse Orbital` / `Detailed`) and summarized resource potential without leaking unprospected deposits.
   - **Planetary Map Overlays (`GeographyControls` + `PlanetMap2d` / `PlanetMap3d`):** Extend `TerrainLayer` with survey-gated economic layers: `Resource Type`, `Abundance / Grade`, `Depth / Altitude`, `Survey Confidence`, and `Site Suitability` (combining resource quality with slope, hydrology, and environment). Keep mobile-friendly legends and zero extra GPU bitmap churn.
   - **Point & Subsurface Inspector:** Shows deposit ID, confidence range vs prospected reserve, remaining mass, phase, extraction suitability, and a one-tap **Prospect Site** / **Establish Extractor** workflow (desktop + touch).
6. **Persistence and compatibility implications:**
   - Introduces `SeededCampaignCheckpoint` **v2 (`state_format = 1002`)** carrying optional `EconomyStateDelta` (`ResourceSurveys`, `DepositDepletions`, initial `Facilities`/`Inventories`), with automatic backward-compatible restore of v1 (`1001`) saves.
   - Pin stage `planetary-resources` v1 in `UniverseGeneratorPins` (defaulting cleanly for restored v1 manifests).
   - Untouched deposits and unsurveyed worlds add **0 bytes** to saves.
7. **Performance considerations and benchmark strategy:**
   - Deposit spatial queries use a lightweight per-body deposit spatial bucket/grid (cached lazily alongside `PlanetaryBackbone`, evicted with LRU).
   - Benchmark: 10,000 point/deposit lookups + 64 economic overlay tile builds on Luna, Earth, Titan, and a generated wet world; verify tile generation stays within existing `PlanetaryLocalGeographyService` 16 MiB cache budget and `< 15 ms/tile` median.
8. **Automated tests and measurable acceptance criteria:**
   - Deterministic deposit generation across parallel calls, cache evictions, and reload (SHA-256 checksum).
   - Geological realism tests (no petroleum on Luna/Mercury/Mars; polar ice on Luna/Mercury; methane seas on Titan; H₂/He on Jupiter/Saturn).
   - Observer anti-leak HTTP tests: unsurveyed civilization mode receives zero deposit coordinates/grades in `/geography/point`, `/geography/tiles`, and `/economy/deposits`; omniscient mode sees truth; tile caches never bleed across observers or survey tiers.
   - Three-phase extraction tests: solid excavation (Luna ilmenite/ice), liquid pumping (Earth water / Titan methane), gas collection (Mars CO₂ / Jupiter H₂-He); invalid site/config rejected; finite reserve depletion stops extraction; full local storage stops extraction with explainable `OutputStorageFull` reason; survey & depletion deltas survive SQLite save/load.
9. **Risks, open questions and decisions requiring owner approval:**
   - **Decision B1 (Owner Review):** Confirm the compact V1 starter commodity catalog (~18–20 commodities across Solid/Liquid/Gas/Refined/Parts) and starting Sol survey knowledge (e.g., Earth fully surveyed, Luna coarse orbital survey + 1–2 prospected starter sites, outer Sol coarse astronomical knowledge requiring orbital/surface prospecting for exact deposits).
   - **Risk:** Adding 4 new map overlays must not bloat `CanonicalGeographyTile` payload size on mobile cellular connections; compute scalar overlay arrays lazily only when an economic layer is requested or use compact quantized `byte[]` arrays (`0..255`).
10. **Reviewable implementation and pull request boundaries:**
    - **PR B1 (`agy/economy-b1-catalog-deposits`):** `PlanetaryMaterialPhase.Gas`, `EconomyMaterials`, deterministic finite deposits & dispersed reservoirs for Sol + generated worlds, depletion deltas, and checkpoint v2 (`1002`) foundation with v1 backward compatibility.
    - **PR B2 (`agy/economy-b2-survey-extraction`):** `ResourceSurveyState`, observer-gated prospecting commands, three-phase extraction core, and HTTP/simulation tests.
    - **PR B3 (`agy/economy-b3-economic-overlays`):** Planetary 2D/3D economic map overlays (`Abundance`, `Depth`, `Survey Confidence`, `Site Suitability`), inspector updates, and tile/mobile benchmarks.

---

### Phase C — Composable Facilities, Recipes, Physical Inventories & Analytical Production Engine

1. **Gameplay objective:** Turn static surface/subterranean/orbital sites into functioning industrial complexes with real physical inventories, composable equipment modules, declarative production recipes, capacity-limited construction, shared power/labor/storage contention, and inspectable bottlenecks advancing smoothly from 1 second to 30 days.
2. **Existing systems reused or extended:** `ScopedPlanetaryEntityRecord` (`SurfaceFacility`, `SubterraneanFacility`), `PlanetaryPlacementValidator`, `PlanetarySpatialTree`, Sol orbital stations (`station-oneill`, `station-staryard`), `SeededCampaign.AdvanceTo`, `MultiSystemCampaign.boundaryHeap` pattern, `CampaignEventChain`, `EconomyMaterials` (Phase B).
3. **New systems and architectural changes required:**
   - **Atomic Physical Inventory Ledger (`InventoryLedger.cs`):**
     - `LocationInventory` keyed by `(LocationId, OwnerId)` with typed storage pools (`BulkSolid`, `LiquidTank`, `PressurizedGas`, `CryoTank`, `CratedParts`, `UnitBay`) tracking mass (`kg`), volume (`m³`), `AvailableKg`, `ReservedKg`, and versioned `UnitItems`.
     - Transactional `Reserve`, `Release`, `Transfer`, `ConsumeAndProduce` enforcing strict conservation (no negative stock, no overflow, explicit byproduct/tailings accounting).
   - **Composable Facility & Recipe Engine (`IndustrialFacility.cs`, `ProductionRecipes.cs`):**
     - Clean separation of `EconomicFacility` (instance/location/owner/construction state), `FacilityConfiguration` (installed module/line from stock or engineered design), `ProductionRecipe` (inputs, outputs, byproducts, duration, energy, labor, required capability tags), and `ProductionOrder` (execution state, priority, effective throughput, `BottleneckReason`).
     - Shared site contention resolver: when multiple lines share one facility's power budget, seed workforce (replaced by real cohorts in Phase E), or storage pool, allocate deterministically by order priority and expose exact fractional throughput (`e.g. 64% — limited by Power`) and `BottleneckReason`.
     - **Capacity-limited Construction & Expansion:** Placing a new facility or adding a module creates a `ConstructionProject` (`Planned` -> `UnderConstruction` -> `Operational`) that consumes delivered construction parts (`structural-frames`, `machinery-parts`, `electronic-components`, `pressure-hulls`) over real work-hours capped by local construction capacity.
     - **Orbital Station Economic Binding:** Give `station-oneill` and `station-staryard` (and future player-built orbital stations) the exact same `EconomicFacility` contract (with vacuum/microgravity environment constraints).
   - **Analytical Heap-Driven Economy Scheduler (`EconomicSimulationEngine.cs`):**
     - Computes exact piecewise-constant net production/consumption/extraction/construction rates per active site and schedules only the **next causal boundary tick** in a generation-stamped `PriorityQueue`.
     - Integrates into `SeededCampaign.AdvanceTo` alongside `MultiSystemCampaign` and `PlanetaryOperationsEngine`, removing the unsafe `guard++ < 512` cap and replacing linear entity scans with heap-indexed boundaries + canonical same-tick event ordering (`production-batch-complete`, `construction-complete`, `stock-exhausted`, `storage-full`, `deposit-depleted`) with configurable player interrupt preferences!
     - Provides pure `EvaluateAnalyticalStateAt(t)` for live UI progress bars, rates, and days-of-supply without mutating state.
4. **Dependencies and integration contracts:** Depends on **Phase B** (commodities, deposits, extraction). Exposes `InventoryLedger`, `EconomicFacility`, `ConstructionProject`, and `EconomicSimulationEngine` for Phases D1–G.
5. **Player-facing interfaces and interactions:**
   - **Installation / Facility Workspace (`ContextualWorkspaces.tsx`):** Replaces the current read-only orbital placeholder and extends planetary facilities with tabbed/collapsible sections (mobile portrait/landscape friendly):
     - *Overview & Bottlenecks* (active throughput %, power balance, labor utilization, explicit bottleneck badges, days of supply).
     - *Inventory & Storage* (mass/volume bars per containment form, available vs reserved stock).
     - *Configurations & Production* (installed lines, queue/edit recipes, priorities, projected completion ETA).
     - *Construction & Expansion* (deliverable BOM progress bar, add module/expand storage).
   - **Map-first placement:** Place a new facility from the planetary map with live validation, construction BOM preview, and clear environment requirement feedback.
6. **Persistence and compatibility implications:**
   - Persists `Facilities`, `Inventories`, `ProductionOrders`, and `ConstructionProjects` inside `SeededCampaignCheckpoint` v2 (`EconomyStateDelta`).
   - Mid-production and mid-construction saves store exact `LastMaterializedTicks` and fractional progress so restoring and resuming produces identical completion ticks and mass totals.
7. **Performance considerations and benchmark strategy:**
   - **Key benchmark (`Benchmark-EconomyScheduler.cs`):**
     - Measure 10, 100, and 1,000 active facilities across 1, 5, and 20 populated bodies (plus 100 dormant systems) advancing **1 second, 1 hour, 1 day, and 30 days**.
     - Record wall time, allocated bytes, event count, heap ops, and save payload size.
     - Verify O(1) cost for dormant systems and verify `30 × 1-day` vs `1 × 30-day` equivalence!
8. **Automated tests and measurable acceptance criteria:**
   - Conservation of mass tests across multi-step chains (`ilmenite-ore` + `water-ice` -> `titanium-alloy`, `iron-ore` -> `steel-alloy`, `oxygen`, `refined-propellant`, `structural-frames`, `machinery-parts`); inputs + byproducts strictly balanced.
   - Recipe eligibility derived strictly from installed `FacilityConfiguration` capabilities (no factory-level magic).
   - Contention & bottleneck tests: power deficit scales throughput by priority; missing input pauses with `InsufficientInput`; full output pauses with `OutputStorageFull`; construction halts until required materials arrive in local inventory.
   - Step-size equivalence test: 1-second, 1-minute, 1-hour, and 30-day advances reach identical final inventories and completion ticks (within `1e-9 kg` mass tolerance).
   - Mid-batch & mid-construction SQLite save/restore round-trip determinism test.
9. **Risks, open questions and decisions requiring owner approval:**
   - **Decision C1 (Owner Review):** Confirm adopting the unified heap-indexed analytical scheduler inside `SeededCampaign.AdvanceTo` (replacing the `guard < 512` loop and linear terrestrial scan) without introducing an external ECS or separate database.
   - **Risk:** Simultaneous circular production dependencies within one facility (e.g. Line A produces intermediate X consumed by Line B on the same site) can cause tiny step chatter if naively discretized; mitigate cleanly by solving **steady-state net flow rates** per site (`netRate_X = prod_X - cons_X`) so balanced producer-consumer pairs advance smoothly over full multi-day intervals without micro-stepping!
10. **Reviewable implementation and pull request boundaries:**
    - **PR C1 (`agy/economy-c1-inventory-facilities`):** `InventoryLedger`, `EconomicFacility`, `FacilityConfiguration`, `ProductionRecipe`, `ProductionOrder`, `ConstructionProject`, orbital station binding, and conservation/contention unit tests.
    - **PR C2 (`agy/economy-c2-analytical-scheduler`):** `EconomicSimulationEngine` + unified heap-indexed `SeededCampaign.AdvanceTo` coordinator, equivalence/restart tests, and `Benchmark-EconomyScheduler.cs`.
    - **PR C3 (`agy/economy-c3-facility-ui`):** Scoped HTTP facility/inventory/order/construction endpoints + mobile/desktop Facility Workspace UI and HTTP integration tests.

---

### Phase D1 — Core Terrestrial Cargo Logistics, Minimum Infrastructure & First Playable Luna Industrial Loop (Gate 1)

1. **Gameplay objective:** **Achieve the first complete, repeatable, zero-debug-spawn playable industrial loop on Luna!** Player prospects/selects a Lunar extraction site, builds an extractor and a separate processor/workshop, connects them with basic surface infrastructure and a physical Cargo Rover, hauls extracted ore/ice to the processor, refines & manufactures structural/machinery parts, hauls parts to build/expand a new facility, and watches the whole chain run live across time advances.
2. **Existing systems reused or extended:** `PlanetaryEntityArchetypes`, `PlanetaryEnvironmentalMobility`, `PlanetaryRouting` (Auto A* / Manual), `PlanetaryOperationsEngine`, `PlanetarySpatialTree`, `InventoryLedger`, `EconomicFacility`, `EconomicSimulationEngine`, `PlanetMap2d.tsx`, `PlanetMap3d.tsx`, `TerrestrialOpsPanel.tsx`.
3. **New systems and architectural changes required:**
   - **Shared `TransportOrder` & `Shipment` Contract (`LogisticsContracts.cs`):** Domain-agnostic order record (`ShipmentId`, `OwnerId`, `OriginRef`, `DestinationRef`, `Manifest`, `State: Planned|Loading|InTransit|Unloading|Delivered|Blocked|Cancelled`, `CarrierRef`, `RepeatPolicy`). Designed from day one to serve land, sea, air, and space without parallel engines.
   - **Civilian Terrestrial Cargo Archetype:** Add `CargoRover` / `SurfaceHauler` to `PlanetaryEntityArchetypes` with explicit `CargoHold` (mass capacity kg, volume m³, compatible `StorageForm`s), loading/unloading transfer rate (`kg/s`), and payload-aware mobility modifier (heavily laden rover climbs slopes slightly slower).
   - **Loading / Unloading / Conservation Execution (`LogisticsEngine.cs`):**
     - Integrates with `PlanetaryOperationsEngine` arrivals: `Reserve at Origin -> Load (timed) -> Route via Auto A* -> Arrive at Destination -> Verify Facility/Pad Compatibility -> Unload (timed) -> Release`.
     - If destination storage is full or blocked, shipment transitions to `Blocked` (cargo safely retained in vehicle hold — never lost, duplicated, or teleported!).
     - Basic **Repeat Haul Assignment** (loop A -> B -> A) so the player does not have to manually re-click every single lunar ore truck trip!
   - **Minimum Physical Infrastructure (`InfrastructureLinks.cs`):**
     - **Surface Track / Graded Road Corridor:** Geodesic polyline between two surface sites, constructed via real work/materials (or starter site corridor), granting a terrain/slope traversal bonus (`PlanetaryEnvironmentalMobility` queries nearby road segments) and rendered cleanly on 2D/3D planetary maps.
     - **Local Power / Utility Conduit:** Links facilities within a local site radius (`e.g. <= 15 km`) into one shared `LocalPowerGrid` so a lunar solar/fission power plant supplies an adjacent extractor, refinery, and construction site.
   - **Starter Luna Bootstrap Scenario (`SolIndustrializationPreset`):**
     - Selectable New Campaign preset starting with Earth baseline + **Lunar Base Alpha** (starter solar power, starter warehouse with finite initial parts, 1 starter Cargo Rover, small explicit seed workforce/utility allowance clearly labeled as V1 Phase D1 bootstrap until Phase E replaces it) + `Pathfinder` in Earth orbit.
4. **Dependencies and integration contracts:** Depends on **Phases A, B, and C**. Proves the shared `TransportOrder` + `CargoHold` + `InfrastructureLink` contracts before Phase D2 broadens them to sea, air, and space.
5. **Player-facing interfaces and interactions:**
   - **Luna Map & Logistics UX:** Select a Cargo Rover -> **Assign Haul** (pick origin facility, destination facility, commodity/quantity or `Repeat`, preview Auto A* route + round-trip ETA + throughput `t/day`, confirm).
   - **2D/3D Map Visuals:** Distinct civilian hauler symbol, loaded/empty indicator, active supply route line, constructed road corridors, and local power-link lines.
   - **Playable Loop Walkthrough verified end-to-end:** Prospect lunar deposit -> Place/Build Extractor -> Assign Cargo Rover -> Smelt/Fabricate parts at Processor -> Haul parts to expand Warehouse or build second Extractor -> Advance time (`Once` / `Continuous` / multi-day jump) -> Inspect throughput & bottlenecks!
6. **Persistence and compatibility implications:**
   - Adds `TransportOrders`, `CargoHolds` (on `ScopedPlanetaryEntityRecord`), and `InfrastructureLinks` to `SeededCampaignCheckpoint` v2.
   - Mid-loading, mid-transit, and mid-unloading shipments restore atomically with exact conserved mass (zero double-allocation or lost cargo).
7. **Performance considerations and benchmark strategy:**
   - Benchmark 50 and 200 active looping lunar haulers over 7-day and 30-day advances alongside 100 active facilities; measure A* route caching (reuse validated route path on repeat trips while terrain/infrastructure revision is unchanged — zero redundant A* searches per loop!).
8. **Automated tests and measurable acceptance criteria (FIRST PLAYABLE GATE):**
   - **End-to-End Luna Industrial Loop Automated Test (Headless + HTTP):** Starting strictly from the `SolIndustrialization` preset with zero debug commands, script the complete player flow (prospect -> construct extractor -> haul ore/ice via `CargoRover` -> process into alloy & parts -> deliver parts -> complete construction of a new facility -> repeat cycle) and verify strict mass conservation across every facility, vehicle hold, and deposit!
   - Shipment edge-case tests: no double-reservation of same stock by two haulers; blocked destination storage pauses unloading cleanly; cancelled in-transit shipment retains cargo in vehicle; save/restore mid-loading and mid-transit preserves every kilogram.
   - Repeat route caching test verifying zero redundant A* expansions on unchanged repeat legs.
9. **Risks, open questions and decisions requiring owner approval:**
   - **Decision D1 (Owner Review — Gate 1 Review):** Confirm the **Sol Industrialization (Luna Bootstrap)** starter preset contents (starting epoch, initial Lunar Base Alpha assets, finite seed stockpile, no debug spawn required) and whether the first playable loop should be validated by the owner before starting Phase D2.
   - **Risk:** Repeat haulers making short 10 km round trips over a 30-day jump could generate hundreds of arrival events per vehicle; cache validated route geometry and plan the Phase D2 aggregate corridor service benchmark early!
10. **Reviewable implementation and pull request boundaries:**
    - **PR D1a (`agy/economy-d1-cargo-haulers`):** `TransportOrder`, `CargoHold`, `CargoRover` archetype, `LogisticsEngine` (loading/transit/unloading/repeat + route reuse), and conservation/restart tests.
    - **PR D1b (`agy/economy-d1-infrastructure-luna-gate`):** Surface road corridors, local power conduits, `SolIndustrialization` preset, client Haul Assignment UI + 2D/3D logistics/link overlays, and the **First Playable Luna Industrial Loop** E2E verification gate!

---

### Phase D2 — Multi-Domain Logistics (Sea, Air, Space), Intermodal/Surface-to-Orbit Terminals & Automated Services

1. **Gameplay objective:** Extend physical logistics cleanly across all four operational domains — land, sea (Earth oceans & Titan hydrocarbon seas), air (Earth/Mars/Titan atmospheres), and space (Earth <-> Luna <-> Orbital Stations <-> Mars) — with real intermodal terminals, explicit time/propellant-costed surface-to-orbit transfers, demand-driven resupply, and high-volume corridor scalability.
2. **Existing systems reused or extended:** `LogisticsContracts` & `LogisticsEngine` (Phase D1), `PlanetaryEntityArchetypes` (`NavalShip`, `AtmosphericCraft`), `PlanetaryEnvironmentalMobility` (buoyancy/draft/stall/ceiling), `SystemFlightOperations` & `MovementExecution` (finite-burn/patched courses), `SpacecraftPropulsion`, `OrbitalNavigation`.
3. **New systems and architectural changes required:**
   - **Multi-Domain Civilian Carriers:**
     - *Maritime:* `CargoShip` & `BulkLiquidTanker` (`OceanSurface`, fluid-density draft scaling with cargo load across `Water`/`Brine`/`Methane`/`Ethane`, requires `SeaportTerminal` for transfer).
     - *Atmospheric:* `CargoAircraft` (`Atmospheric`, payload mass increases dynamic stall speed & lowers ceiling, requires `Airstrip`/`VTOLPad` terminal).
     - *Space:* `OrbitalFreighter` & `SurfaceToOrbitShuttle` spacecraft classes in `SystemFlightOperations` with `CargoHold` whose `LoadedMassKg` directly adds to spacecraft dry/wet mass in `SpacecraftPropulsion.CalculatePerformance()` (real Tsiolkovsky Δv penalty for heavy cargo!).
   - **Intermodal Terminals, Docking & Surface-to-Orbit Interface (`SpaceportTransfer.cs`):**
     - Add `SeaportTerminal`, `AirfieldTerminal`, `SpaceportPad`, and `OrbitalDockingBay` facility configurations with explicit throughput (`kg/s`), max vessel class, and propellant fueling links (replacing `debug-refuel` with real propellant transfer from facility/station tanks!).
     - **Explicit Surface-to-Orbit Transfer (No Instant Teleportation!):** Define a deterministic `LaunchWindow / Ascent-Descent Transfer` between a surface `SpaceportPad` and an orbital station / low parking orbit (`LaunchDeltaV = f(v_escape, g, atmosphericDrag)`, required propellant mass from spaceport tank, real ascent/descent duration, and terminal turnaround/pad capacity). Reject launches when propellant, pad capacity, or atmospheric/gravity rating is insufficient.
   - **Continuous Short-Range Infrastructure:** Add **Conveyor / Pipeline / Rail Link** (`InfrastructureLink` subtype) transferring compatible solids/liquids/gases analytically at fixed capacity (`kg/s`) with power consumption between connected facilities — zero moving vehicle overhead for dense industrial clusters!
   - **Demand-Driven Automated Resupply & Scheduled Corridor Services (`LogisticsAutomation.cs`):**
     - **Demand-Driven Orders:** Facilities declare `MinStockThreshold` / `TargetStock` pull requests; assigned transport fleets or automated dispatchers generate real `TransportOrder`s automatically when stock dips and supply is available.
     - **Scheduled Corridor Services (Evaluated via Benchmark!):** Allow bundling multiple identical carriers on an established corridor into an analytical scheduled service delivering periodic conserved batches with real travel time, fuel/power spend, and terminal occupancy — dramatically reducing event count at scale while remaining inspectable and convertible back to individual vehicles.
4. **Dependencies and integration contracts:** Depends on **Phase D1** (proven Luna loop). Connects surface industry to `station-oneill`, `station-staryard`, and interplanetary destinations.
5. **Player-facing interfaces and interactions:**
   - **Unified Logistics Assignment UI:** Same assignment flow for `CargoRover`, `CargoShip`, `CargoAircraft`, `OrbitalFreighter`, and `SurfaceToOrbitShuttle`; clearly displays payload mass impact on Δv/ceiling/draft, propellant required, and terminal compatibility warnings.
   - **Orbital Station & Spaceport Panels:** Docked ships list, real **Refuel from Station/Spaceport Tank**, **Load/Unload Cargo**, and **Launch to Orbit / Land at Spaceport** controls.
   - **Logistics Network Overlay:** Toggleable supply corridors, pipelines/rail, and active route utilization on 2D/3D planetary and system maps.
6. **Persistence and compatibility implications:**
   - Adds optional `CargoHold` & `DockedAtFacilityId` on `SpacecraftState` (backward-compatible JSON defaults for existing ships), `ScheduledCorridorServices`, and `PullDemandRules` inside `EconomyStateDelta`.
7. **Performance considerations and benchmark strategy:**
   - **A/B Scaling Experiment (`Benchmark-LogisticsScale.cs`):** Compare **500 individual looping vehicles** vs **50 Scheduled Corridor Services representing 500 vehicles** + **100 pipelines/conveyors** + **50 orbital freighters** over a 30-day jump; record exact wall time, event count, heap operations, allocations, and verify identical delivered tonnage!
8. **Automated tests and measurable acceptance criteria:**
   - Representative multi-domain tests: Earth maritime tanker (`Water`), Titan cryogenic methane tanker (`Methane`), Mars thin-atmosphere cargo aircraft (`CO2`), Earth/Luna surface-to-orbit shuttle transfer (`SpaceportPad` <-> `Earth Staryard`), and orbital freighter Earth -> Luna cargo flight with real payload Δv reduction!
   - Terminal enforcement tests: arriving without a compatible seaport/airstrip/docking bay/spaceport blocks unloading with explicit reason (never silently transfers).
   - Pipeline/conveyor analytical flow conservation test + demand-driven automated resupply sustaining a multi-day refinery without player clicks.
   - Save/restore mid-ascent, mid-docking, mid-interplanetary cargo flight.
9. **Risks, open questions and decisions requiring owner approval:**
   - **Decision D2 (Owner Review):** Approve the simplified V1 **Surface-to-Orbit Transfer** physics model (analytic gravity-loss + drag Δv curve, real propellant consumption, real ascent/descent flight duration, pad capacity limits — deferring full atmospheric reentry aerodynamics & launch-azimuth trajectory integration to V2) and the **Scheduled Corridor Service** aggregation opt-in backed by Phase D2 benchmark data.
   - **Risk:** Spacecraft orbital freighters interacting with Issue #41 (free-coast gravity scan); ensure docked or idle freighters are excluded from active coast scans!
10. **Reviewable implementation and pull request boundaries:**
    - **PR D2a (`agy/economy-d2-sea-air-pipelines`):** Maritime/air civilian cargo carriers, seaports/airfields, pipelines/conveyors/rail analytical links, and multi-environment tests (Earth + Mars + Titan).
    - **PR D2b (`agy/economy-d2-space-terminals`):** Spacecraft `CargoHold` + wet-mass Δv coupling, orbital docking/refueling, `SpaceportPad` surface-to-orbit shuttle transfers, and orbital freighter integration.
    - **PR D2c (`agy/economy-d2-automation-benchmark`):** Demand-driven resupply, `ScheduledCorridorService`, client Logistics UI/overlays, and `Benchmark-LogisticsScale.cs` report.

---

### Phase E — Population Cohorts, Workforce Allocation, Habitation & Settlement Support

1. **Gameplay objective:** Replace the Phase D1 seed workforce placeholder with living settlements made of population cohorts requiring real habitation, breathable atmosphere/water/food/power, and basic services/recreation — so expanding humanity across Luna, orbital habitats (`O'Neill Habitat`), Mars, and beyond creates genuine human logistics and settlement tradeoffs.
2. **Existing systems reused or extended:** `EconomicFacility` & `FacilityConfiguration` (Phase C), `InventoryLedger`, `TransportOrder` & passenger holds (Phase D1/D2), `EconomicSimulationEngine` analytical scheduler, `PlanetaryAtmosphere` (breathable vs pressurized/vacuum detection).
3. **New systems and architectural changes required:**
   - **Population Cohorts (`PopulationCohorts.cs`):**
     - `PopulationCohort`: `CohortId`, `OwnerId`, `SettlementFacilityId` (habitat/residential facility), `Count`, `SkillTier` (`General`, `Technician`, `Engineer`), `Efficiency [0..1]`, `SupplyStatus`, `ServiceSatisfaction [0..1]`.
     - Zero individual-citizen agents in V1; cohort counts and consumption integrate analytically on the existing economy heap.
   - **Habitation, Life Support & Services Configurations:**
     - Add `HabitationModule` (`BedCapacity`, `EnvironmentRating`: `BreathableOpen` vs `PressurizedClosedLoop`, `WaterRecyclingEfficiency`), `LifeSupportPlant` (converts `water-ice`/power into `water` + `oxygen`), `HydroponicsModule` (produces `life-support-consumables`), and `CivicRecreationModule` (`ServicesCapacity`).
     - Authoritative environment check: Earth surface habitats don't require external `oxygen` tanks; Luna, Mars, and orbital stations DO consume `oxygen` & pressurized power continuously!
   - **Deterministic Workforce Allocator (`WorkforceAllocator.cs`):**
     - Matches available labor in habitats to facilities within local commute radius (e.g. `<= 25 km` surface or road-linked, or same orbital station) in strict facility priority order — guaranteeing **zero double-booking** (`sum(allocated) <= available`).
     - Supports `AutomationFactor` on `FacilityConfiguration` (automated equipment shifts demand from labor to power).
   - **Passenger Cohort Transport:** Extends Phase D's `TransportOrder` + `PassengerModule` (rovers, aircraft, shuttles, orbital liners) to relocate cohort groups across sites/bodies over real transit time, constrained by destination bed capacity.
   - **Distinct Shortage & Bottleneck Reporting:** Explicitly separates `InsufficientLabor(skillTier)`, `LowWorkforceEfficiency(services/rationing)`, `InsufficientHousing`, `LifeSupportShortage(water/oxygen/food/power)`, and `InsufficientInput(material)` in simulation state and UI.
4. **Dependencies and integration contracts:** Depends on **Phases C & D1/D2** (facilities, inventories, transport). Removes Phase D1's temporary seed-workforce abstraction cleanly.
5. **Player-facing interfaces and interactions:**
   - **Settlement & Workforce Panel (Body / Facility Inspector):** Shows total inhabitants by skill, housing occupancy (`180 / 200 beds`), life-support days of supply (`Water: 42 d`, `O₂: 18 d`, `Consumables: 29 d`), services coverage %, and a clear facility workforce allocation table with priority controls.
   - **Relocate Workers Action:** Select source habitat -> target habitat -> cohort size & skill -> assign passenger rover/shuttle -> watch physical transit and housing check!
6. **Persistence and compatibility implications:**
   - Adds `PopulationCohorts` to `EconomyStateDelta` in `SeededCampaignCheckpoint` v2; removes/migrates Phase D1's seed-workforce flag cleanly on new campaigns while remaining safe on older v2 saves.
7. **Performance considerations and benchmark strategy:**
   - Cohort consumption rates fold directly into the parent site's analytical net-flow rate vector — **zero extra per-tick work** when life-support stocks are healthy; heap wakes only on exact supply exhaustion or cohort arrival!
   - Benchmark 50 populated settlements (500,000+ total inhabitants across 500 cohorts) over 30-day jumps verifying `< 10 ms` scheduler overhead.
8. **Automated tests and measurable acceptance criteria:**
   - Non-double-booking invariant across competing facilities with priority changes.
   - Environment-aware life-support tests: Earth habitat consumes water + consumables without bottled O₂; Luna/orbital habitat consumes water + O₂ + consumables + power and triggers `LifeSupportShortage` interrupt if supply runs dry.
   - Housing cap rejects overcrowding; missing recreation/services degrades workforce efficiency with explicit reason; delivering habitat/service modules or transporting additional workers restores full facility throughput.
   - Passenger cohort transport conservation across embarkation, transit, arrival, and save/load.
9. **Risks, open questions and decisions requiring owner approval:**
   - **Decision E1 (Owner Review):** Confirm authored initial cohort counts & consumption rates (no individual households, wages, fertility, or political unrest in V1), and whether cohort shortage causes **graceful productivity degradation + urgent interrupt** (recommended for V1) vs immediate fatality modeling.
   - **Risk:** Sudden life-support starvation during a 30-day jump could surprise players; emit a configurable early-warning interrupt (e.g. `LowLifeSupportWarning` at 3 days remaining) in addition to exhaustion!
10. **Reviewable implementation and pull request boundaries:**
    - **PR E1 (`agy/economy-e1-cohorts-workforce`):** `PopulationCohort`, `WorkforceAllocator`, habitation/life-support/services configurations, analytical consumption integration, and unit tests.
    - **PR E2 (`agy/economy-e2-passenger-settlement-ui`):** Passenger cohort transport, HTTP endpoints, Settlement & Workforce UI (desktop & mobile), and end-to-end Luna/O'Neill Habitat staffing tests.

---

### Phase F — Component-Up Civilian Engineering, Persistent Design Catalog & Compact Technology Graph

1. **Gameplay objective:** Fulfill Quasar's approved parameter-driven engineering pillar for civilian industrialization: players unlock capabilities through a compact technology graph, parameterize real civilian equipment and assemblies in C# with live generated SVG technical schematics and contextual explanations, manufacture validated designs through their actual supply chains, install them into facilities/vehicles/ships, and observe measurable real-world improvements.
2. **Existing systems reused or extended:** `FusionTorchDesigner.cs`, `TorchDesigner.tsx`, `EngineeringWorkspace.tsx` (Component Designer + Ship Designer tabs), `SpacecraftPropulsion.cs`, `UniverseSession.Spacecraft.cs` (which already supports `fit-designed-torch`!), `FacilityConfiguration` (Phase C), `PlanetaryEntityArchetypes` (Phase D), `InventoryLedger` (versioned `UnitItems`).
3. **New systems and architectural changes required:**
   - **Persistent Versioned Design Catalog (`EngineeringDesignCatalog.cs`):**
     - `ComponentDesignRecord`: `(DesignId, Revision, Family, Name, Parameters, Status: Draft|Validated|Obsolete, DerivedSpecs, BillOfMaterials, ManufacturingWorkHours, RequiredTechIds, Explanations)`.
     - **Initial Consequential Civilian Component Families (5+):**
       1. `ExcavationDrill` (bore diameter, drive power, cutter alloy -> excavation rate `kg/h`, max depth rating, power draw, wear/mass, BOM).
       2. `FluidPump` (impeller diameter, pressure head, seal/cryo rating -> pump rate `L/s`, max depth/cryo compatibility, power draw, BOM).
       3. `GasSeparator` (intake area, compressor ratio, cryo stage -> gas collection efficiency, min ambient pressure, power draw, BOM).
       4. `CargoModule` (volume `m³`, containment form `BulkSolid`/`LiquidTank`/`CryoTank`/`PressurizedGas`, structural alloy -> dry mass, max payload mass, BOM).
       5. `PowerGenerator` (solar array area & cell efficiency OR compact fission core thermal power & radiator area -> electrical `kW`, mass, footprint, BOM).
       6. **Existing `FusionTorchDrive` (`FusionTorchDesigner`)** unified into the same catalog and wired cleanly to `UniverseSession` (fixing the Legacy-only UI lock!).
     - **`AssemblyDesignRecord` (Component-Up Composition):** Composes validated component designs + chassis/hull parameters into deployable:
       - **Civilian Vehicles / Vessels** (e.g., Custom Heavy Lunar Hauler = chassis + designed `CargoModule` + drivetrain -> real payload, speed, slope grade, BOM; Custom Orbital Freighter = hull + designed `CargoModule` + designed `PropulsionDrive` + tank -> real wet mass & Δv!).
       - **Facility Blueprints** (e.g., Upgraded Ilmenite Extractor = pad + designed `ExcavationDrill` + designed `PowerGenerator` -> real extraction rate, labor/automation, BOM!).
       - **Infrastructure Blueprint Seam** (`InfrastructureBlueprint` contract ready for pipelines/spaceports without requiring full V1 civil-engineering simulation).
   - **Compact Declarative Technology Graph (`TechnologyGraph.cs`):**
     - ~14-node directed acyclic graph spanning 4 tiers (Starter -> Lunar Industrial -> Orbital/Deep Subsurface -> Advanced Cryo/Automation/Torch Refinement).
     - `ResearchOrder` executed inside `ResearchLab` facility configurations (consuming power + Engineer cohort labor -> advancing research analytically on the economy heap!).
     - Unlocks new recipes, wider component parameter bounds (e.g. deeper drilling, cryo-methane pumps, higher-efficiency solar/fission, higher automation factor, expanded torch nozzle limits), and harsh environment ratings — with explicit UI lock explanations!
   - **Manufacturing & Installation Loop:**
     - Validated designs automatically generate deterministic assembly recipes executable in `FabricationWorkshop` / `Staryard` facilities consuming the design's exact BOM.
     - Manufactured units enter local inventory as `(DesignId, Revision)` items -> can be installed/retrofitted into facilities, deployed as new vehicles/vessels, or shipped to another world!
     - Installed hardware pins its `(DesignId, Revision)` snapshot so editing a design into Revision 2 never mutates already-built Revision 1 machines!
4. **Dependencies and integration contracts:** Depends on **Phases C, D1/D2, and E** (manufacturing facilities, cargo delivery of components, engineer cohorts).
5. **Player-facing interfaces and interactions:**
   - **Upgraded Engineering Workspace (`/campaign/engineering`, desktop & mobile):**
     - **Component Designer:** Selector across civilian equipment families + Fusion Torch; sliders + exact numeric fields with units; live auto-generated **parametric SVG technical schematics** (drill/bore cross-section, pump impeller/casing, pressure vessel/tank, power array/radiator, existing torch nozzle) that visibly reshape as parameters change; inline *"What is it / What changes & why / System impact"* teaching cards derived directly from C# calculations; Save Draft / Validate / Compare Revisions!
     - **Vehicle, Ship & Facility Assembler:** Replaces the read-only Ship Designer placeholder with real component-slot assembly showing rolled-up mass, payload, throughput, power balance, Δv/mobility envelope, BOM, and **Queue for Manufacture**.
     - **Technology Graph View:** Clean dependency DAG showing unlocked/available/locked nodes, research ETA, and exact unlocked recipes/parameter ranges.
6. **Persistence and compatibility implications:**
   - Persists `DesignCatalog` (immutable validated revisions + editable drafts) and `TechnologyState` inside `SeededCampaignCheckpoint` v2 (`EconomyStateDelta`).
   - Immutability invariant: deleting/obsoleting a catalog entry never breaks deployed facilities/vehicles referencing an earlier revision.
7. **Performance considerations and benchmark strategy:**
   - Component evaluation is pure stateless C# math (`< 50 µs` per preview); debounced 120 ms on client slider drag; zero WebGL requirement for 2D parametric SVG schematics (low phone heat/battery!).
   - Benchmark 1,000 design evaluations + BOM manufacturing + multi-revision checkpoint round-trip.
8. **Automated tests and measurable acceptance criteria:**
   - End-to-end engineering test: research a tech node -> validate an upgraded `ExcavationDrill` or `CargoModule` design (rejecting out-of-range/locked parameters) -> manufacture it from real mined/refined inventory -> install/deploy it on Luna -> assert **measurably higher** extraction rate or cargo payload in actual simulation advances!
   - Revision immutability test: creating Revision 2 leaves existing deployed Revision 1 equipment performance unchanged across save/restore.
   - Unified Torch Designer test: designing and fitting a custom Fusion Torch works in `SeededCampaign` (as well as preserving Legacy `LabSession`).
9. **Risks, open questions and decisions requiring owner approval:**
   - **Decision F1 (Owner Review):** Approve the initial ~5 civilian component families + unified Fusion Torch and the compact ~14-node technology graph scope (deferring competing in-world design bureaus, manufacturing defects/tolerances, and vast tech trees to V2).
   - **Risk:** Engineering UI complexity on a 393 px iPhone portrait screen; enforce stacked collapsible parameter cards, 16 px numeric inputs, and lightweight SVG views toggleable independently of C# evaluation.
10. **Reviewable implementation and pull request boundaries:**
    - **PR F1 (`agy/economy-f1-tech-design-catalog`):** `TechnologyGraph`, research execution on economy heap, `EngineeringDesignCatalog` (5 civilian component families + unified Fusion Torch + assembly rollups), BOM manufacturing/installation, and simulation tests.
    - **PR F2 (`agy/economy-f2-engineering-ui`):** Seeded Torch Designer refit wiring, parametric SVG civilian designers + teaching cards, Vehicle/Ship/Facility Assembler UI, compact Technology Graph view, and HTTP/client tests.

---

### Phase G — Integrated Economy Management, Sol Industrialization Scenario, Scale Benchmarks & V1 Hardening

1. **Gameplay objective:** Tie the entire system together into an intuitive, inspectable, repeatable civilization-scale Sol industrialization experience: multi-scale economic balances and bottleneck drill-down, a rich integrated Earth–Luna–Orbit starter scenario, generated-system parity proof, seeded campaign autosave/recovery safety, comprehensive scale benchmarks, and desktop + physical iPhone acceptance preparation.
2. **Existing systems reused or extended:** All Phase A–F simulation/HTTP systems, `UnifiedGameApp.tsx` shell & navigation, `ObjectNavigator.tsx`, `UniversalInspector.tsx`, `CampaignLifecycle.cs` (extending autosave/shutdown recovery pattern to `UniverseSession`), `SqliteCampaignStore.Seeded.cs`, `UniverseMilestoneGateTests.cs`.
3. **New systems and architectural changes required:**
   - **Multi-Scale Economy Read Models (`EconomySummaryQueries.cs`):**
     - Sparse, observer-gated aggregation across **Empire -> System -> Body -> Site -> Facility** without activating dormant systems or scanning unpopulated worlds:
       - Net production vs. consumption rates per commodity (`kg/day`), stockpiles & days of supply, deficit/surplus highlights, active bottleneck counts (material / power / labor / storage / logistics), route & terminal utilization, idle capacity, and workforce demand/supply.
     - Optional minimal **Budget / Operating Cost** ledger *only if* approved in Decision 8.3; otherwise strictly physical-constraint management with clean extension seams for V2 currency/firms.
   - **Integrated Sol Industrialization Scenario (`SolScenarios.cs`):**
     - Polished starter campaign: Earth surface + orbital seed base (`Earth Staryard`, `O'Neill Habitat`), **Lunar Base Alpha** with initial survey/extraction/refining/construction loop, real Earth <-> Luna <-> Orbit logistics chain, clear early bottlenecks (e.g., lunar oxygen/water-ice expansion, power expansion, cargo capacity upgrade via Phase F engineering) — 100% playable without developer tools.
   - **Seeded Campaign Autosave & Shutdown Lifecycle (`SeededCampaignLifecycle.cs`):**
     - Closes the major operational gap found in our audit: brings `UniverseSession` to parity with `LabSession`'s dirty-only 300 s autosave, 5-checkpoint recovery rotation, and clean shutdown save (without migrating any existing live Legacy campaigns!).
   - **Economy V1 Scale Benchmark & Release Gate Suite (`EconomyMilestoneGateTests.cs`, `Benchmark-EconomyScale.cs`):**
     - Comprehensive headless + HTTP + client verification proving scale, determinism, conservation, observer gating, save/restore, and generated-system parity.
4. **Dependencies and integration contracts:** Depends on **Phases A–F**. Final integration & V1 Definition of Done gate.
5. **Player-facing interfaces and interactions:**
   - **Economy Overview (`/campaign/economy` or top-level Economy/Operations drawer in `UnifiedGameApp.tsx`):**
     - Responsive desktop table + phone-friendly summary cards with one-tap drill-down directly into any bottlenecked body, facility, route, or settlement!
     - Inline alert pills in the campaign header / Event History linking directly to stockouts, completed builds, blocked shipments, or low life support.
     - Mobile bottom navigation updated cleanly to stay ergonomic (`<= 5` items with `>= 46 px` tap targets and safe-area clearance).
6. **Persistence and compatibility implications:**
   - Full SQLite backup, corruption-detection, rollback, and `v1 (1001) -> v2 (1002)` upgrade verification on disposable databases; zero impact on legacy `v1–v14` Sol saves.
   - Strict policy reminder: **no live campaign migration or private Tailscale host deployment** without explicit owner authorization after Phase G passes!
7. **Performance considerations and benchmark strategy:**
   - **Full Economy V1 Benchmark Matrix (`Benchmark-EconomyScale.cs`):**
     - *Workload 1 (Dormant Galaxy Isolation):* 1,000 generated systems, 1 active Sol economy -> 0 dormant catalogues built, 0 dormant bytes saved, `< 1 ms` economy summary read.
     - *Workload 2 (Industrialized Sol):* 5 populated bodies (Earth, Luna, Mars, `Earth Staryard`, `O'Neill Habitat`), 250 facilities, 100 cohorts, 60 active routes/services, 20 orbital freighters -> measure 1 s, 1 h, 1 d, and 30 d advances, wall time, GC allocations, event count, and SQLite checkpoint size.
     - *Workload 3 (Heavy Stress):* 20 populated bodies, 1,500 facilities, 500 cohorts, 200 scheduled services -> establish measured CPU/RAM/save ceilings honestly without inventing guarantees!
     - *Workload 4 (HTTP & UI Responsiveness):* Scoped `/api/universe/economy/summary`, `/assets`, and planetary tile latency under load.
8. **Automated tests and measurable acceptance criteria:**
   - **Integrated Sol Playthrough Test:** Executes the complete multi-step Sol industrialization loop (Earth + Luna + `Earth Staryard` orbital transfer -> prospect & exploit new lunar/Martian site -> hit & resolve real labor/power/material bottleneck -> research tech -> design, manufacture & install upgraded equipment -> verify measurable throughput gain -> save/reload -> continue advancing 30 days) with zero debug commands and strict conservation.
   - **Generated-System Parity Regression:** Runs an equivalent extraction -> haul -> refine -> manufacture -> construct -> staff loop on a procedurally generated non-Sol rocky moon and wet terrestrial world, proving zero Sol-specific shortcuts!
   - Full `scripts/Verify.ps1` green + Playwright desktop/narrow-viewport E2E check on disposable host + explicit **Physical iPhone 17 Pro Safari Acceptance Checklist** prepared for the owner.
9. **Risks, open questions and decisions requiring owner approval:**
   - **Decision G1 (Owner Review):** Approve adding dirty-only 300 s autosave + shutdown save to `UniverseSession`, and confirm whether any live campaign migration or private Tailscale host publish is wanted *after* owner physical-iPhone acceptance.
10. **Reviewable implementation and pull request boundaries:**
    - **PR G1 (`agy/economy-g1-management-dashboard`):** Multi-scale `EconomySummaryQueries`, Economy Overview UI (desktop + mobile drill-down), bottleneck alerts, and `SolIndustrialization` scenario polish.
    - **PR G2 (`agy/economy-g2-lifecycle-benchmarks-gate`):** `SeededCampaignLifecycle` autosave/shutdown parity, `Benchmark-EconomyScale.cs`, integrated Sol + generated-system parity E2E tests, Playwright disposable-host checks, and V1 verification/iPhone-checklist handoff report.

---

## 5. Subordinate GitHub Issues

Following Quasar's established umbrella-issue convention (`Universe 0.1 A..K` under `#69`), Economy Gameplay V1 is decomposed into **8 subordinate GitHub issues** linked to [Issue #128](https://github.com/Docbuchanan84/Quasar/issues/128):

| Phase | GitHub Issue | Depends On | Primary Gate |
| --- | --- | --- | --- |
| **A** | [#130](https://github.com/Docbuchanan84/Quasar/issues/130) — `Economy V1 A — Sol surface parity and unified planetary contracts` | *(none)* | Sol Parity Gate (Luna + all applicable Sol bodies on common contracts) |
| **B** | [#131](https://github.com/Docbuchanan84/Quasar/issues/131) — `Economy V1 B — Resource geography, survey knowledge, overlays and extraction` | #130 | Three-Phase Extraction & Anti-Leak Survey Gate |
| **C** | [#132](https://github.com/Docbuchanan84/Quasar/issues/132) — `Economy V1 C — Composable facilities, recipes, physical inventories and analytical scheduler` | #131 | Conservation, Contention & 30-Day Equivalence Gate |
| **D1** | [#133](https://github.com/Docbuchanan84/Quasar/issues/133) — `Economy V1 D1 — Core terrestrial cargo logistics, minimum infrastructure and first playable Luna loop` | #130, #131, #132 | **First Playable Industrial Loop Gate (Luna)** |
| **D2** | [#134](https://github.com/Docbuchanan84/Quasar/issues/134) — `Economy V1 D2 — Multi-domain logistics (sea, air, space), terminals and automated services` | #133 | Multi-Domain Transfer & Logistics Scale Benchmark Gate |
| **E** | [#135](https://github.com/Docbuchanan84/Quasar/issues/135) — `Economy V1 E — Population cohorts, workforce allocation and settlement support` | #132, #133 | Staffed Settlement & Life-Support Gate |
| **F** | [#137](https://github.com/Docbuchanan84/Quasar/issues/137) — `Economy V1 F — Civilian component-up engineering, persistent design catalog and technology graph` | #132, #133, #135 | Research -> Design -> Manufacture -> Install Impact Gate |
| **G** | [#136](https://github.com/Docbuchanan84/Quasar/issues/136) — `Economy V1 G — Economy management, Sol industrialization scenario, scale benchmarks and V1 gate` | #134, #135, #137 | Integrated Sol + Generated Parity & V1 Acceptance Gate |

---

## 6. Performance and Benchmarking Strategy

Quasar will measure rather than assume. Every performance-sensitive phase ships a repeatable Release-mode benchmark and records host CPU, .NET version, wall time, GC allocations, retained memory, event counts, and checkpoint size:

| Phase | Benchmark Harness | Target Workload | Key Invariants & Metrics |
| --- | --- | --- | --- |
| **A** | `Benchmark-PlanetaryBackbone.cs` (extended) | Sol Luna, Titan, Europa, Earth-fallback (`6×64²`) | Cold build ms, 4k samples ms, retained KiB (parity with generated ~576 KiB/world), 0 pole/seam error |
| **B** | `Benchmark-PlanetaryResources.cs` | 10k deposit queries + 64 economic overlay tiles | Tile gen ms, LRU cache bytes (`<= 16 MiB`), 0 bytes for untouched deposits |
| **C** | `Benchmark-EconomyScheduler.cs` | 10 / 100 / 1,000 facilities across 1–20 worlds + 100 dormant systems; 1 s -> 30 d jumps | Wall ms, event count, allocations, 0 dormant probes, `30×1d == 1×30d` equivalence |
| **D1/D2** | `Benchmark-LogisticsScale.cs` | 500 individual haulers vs 50 Scheduled Corridor Services + 100 pipelines + 50 freighters over 30 d | Wall ms, A* cache hit rate, event count reduction, exact tonnage conservation |
| **E/F/G** | `Benchmark-EconomyScale.cs` | Full Industrialized Sol (250 facilities, 100 cohorts, 60 routes) & Heavy Stress (1,500 facilities, 20 worlds) + HTTP summary reads | Wall ms, RAM, SQLite checkpoint KiB, HTTP p95 ms, mobile tile payload KiB |

Existing baselines for context (different workloads, not economy claims):
- Universe 0.1 Phase K: 10,000 systems generated in `1.348 s`; dormant save `~800 bytes`; 100 active systems / 2,000 idle ships advanced 30 days in `0.103 ms`.
- Terrestrial Operations V1 (Dec 6): 300 moving units across 3 wet worlds advanced 24 × 15-min steps in `444.86 ms` (`18.54 ms/step`); 9 Auto A* routes in `3.61 ms`.

---

## 7. Risks and Mitigations

| Risk | Severity | Mitigation |
| --- | --- | --- |
| **Event chatter during 30-day jumps** (short haul loops or tight producer-consumer buffers firing thousands of micro-events) | High | Solve steady-state site net-flow rates analytically in Phase C; remove `guard < 512` silent truncation; cache repeat A* routes in Phase D1; benchmark & support `ScheduledCorridorService` + pipelines/conveyors in Phase D2. |
| **Misleading Sol terrain when scientific survey packs are absent** | High | Always surface explicit provenance (`SurveyDerived` vs `Modelled`/`Synthetic`) in API and UI banners; preserve exact scientific packs automatically when installed. |
| **Observer knowledge leakage via economic map tiles or summaries** | High | Project deposits/occurrences/summaries through `CivilizationKnowledgeState` + `ResourceSurveyState` BEFORE serialization; partition `PlanetaryLocalGeographyService` cache `scopeKey` by `(observerId, surveyRevision)`. |
| **Mass duplication / negative inventory across concurrent production, shipping, and save/reload** | High | Route every stock change through atomic `InventoryLedger` with explicit `Available` vs `Reserved` buckets; validate mass-balance invariants in unit, fuzz, and mid-operation checkpoint restore tests. |
| **Data loss in seeded campaigns on host restart** (`CampaignLifecycle` currently skips `UniverseSession`) | Medium | Add dirty-only autosave & shutdown save parity (`SeededCampaignLifecycle`) in Phase G (or earlier if owner prioritizes it) while preserving explicit manual saves. |
| **Mobile Safari portrait/landscape crowding & GPU/bandwidth limits** | Medium | Progressive disclosure (Summary -> Body -> Facility drill-down), compact quantized overlay tile arrays, pooled DOM labels, SVG parametric schematics instead of heavy 3D canvases, and an explicit physical iPhone 17 Pro Safari validation gate. |
| **Merge conflicts with open doc PRs (#117, #55)** | Low | Keep this plan isolated in `docs/ECONOMY_GAMEPLAY_V1_PLAN.md` with concise additive entries in `DECISIONS.md`, `PROJECT_PLAN.md`, and `DEVLOG.md`; coordinate with owner on #117/#55 before merging. |

---

## 8. Material Decisions Requiring Owner Approval

Please review and confirm (or adjust) these concrete product and architectural decisions before Phase A implementation begins:

1. **Primary Runtime Target (`SeededCampaign` vs. Legacy `SystemLab`):** Confirm implementing Economy Gameplay V1 exclusively on `SeededCampaign` (`/api/universe/*`, SQLite `state_format = 1002`) while leaving Legacy Sol (`SystemLab`, `/api/lab`, v1–v14) intact and untouched. Also confirm whether to bring `UniverseSession` up to autosave/shutdown-save parity (`SeededCampaignLifecycle`).
2. **Sol Surface Parity Policy (Missing Packs & Slightly Triaxial Moons):**
   - Confirm using a provenance-tagged `PlanetaryBackbone` v2 fallback when scientific packs are absent (while preserving exact survey packs when installed).
   - Confirm giving slightly triaxial Sol moons/asteroids (`Titan`, `Europa`, `Io`, `Enceladus`, `Rhea`, `Miranda`, `Ariel`, `Vesta`, `Pallas`) an IAU-style **mean-ellipsoid geodetic mapping datum** (retaining true triaxial radii in physical notes) while placing extreme irregular micro-bodies (`Phobos`, `Deimos`, `Eros`, `Bennu`, `Haumea`, `Makemake`, `Halley`) into explicit `SmallBodyAnchor` mode.
3. **Player Economic Role & Monetary Model for V1:**
   - **Option 1 (Recommended):** Physical-constraint / Sol Industrialization Authority model — real scarcity of materials, power, workforce, transport, and build time governs tradeoffs, with **no abstract currency/banking layer in V1** (keeping ownership/cost extension seams for V2 corporations/markets).
   - **Option 2:** Add a lightweight single-currency construction/operating budget (`Credits`) alongside physical constraints.
4. **Starting Epoch & Seed Economy Preset:** Confirm offering a **"Sol Industrialization (Luna Bootstrap)"** New Campaign preset (starting with Earth/Orbit baseline + modest Lunar Base Alpha with finite initial supplies, 1 starter Cargo Rover, small starter cohort, and `Pathfinder`, alongside the existing minimal sandbox preset) at the current Sol epoch (`2026-11-09 00:00 TDB`, or let us know if you prefer a near-future epoch such as `2045`/`2060`).
5. **Initial Resource Catalog & Survey Baseline:** Confirm the compact ~18–20 commodity catalog across Solid/Liquid/Gas/Refined/Parts (Section 3.2) and starting with Earth surveyed, Luna coarse-surveyed (with 1–2 starter prospected sites), and outer Sol requiring prospecting to pinpoint deposits.
6. **Analytical Scheduler & High-Volume Freight Architecture:** Confirm adopting the unified heap-indexed piecewise-analytical scheduler in `SeededCampaign.AdvanceTo` (no external ECS or new DB engine), plus benchmarking individual vehicles vs. opt-in `ScheduledCorridorService` in Phase D2 and using analytic Δv/duration surface-to-orbit spaceport transfers for V1.
7. **Checkpoint Format v2 (`state_format = 1002`) & Open Doc PRs (#117, #55):** Confirm bumping `SeededCampaignCheckpoint` to v2 with automatic backward-compatible v1 -> v2 restore (zero SQLite schema change, zero live campaign migration or live host publish until separately approved), and confirm how you want to handle open documentation PRs #117 and #55.

---

## 9. V1 Definition of Done and Explicit Deferrals

### Definition of Done (aligned with [Issue #128](https://github.com/Docbuchanan84/Quasar/issues/128))
- [ ] **Phase A:** Sol geography parity across Luna and all applicable Sol bodies using common generated-world contracts, honest provenance, and zero legacy regressions.
- [ ] **Phase B:** Prospect and extract solid, liquid, and gas resources via survey-gated overlays and configurable extractors with finite reserves and local inventory.
- [ ] **Phase C:** Composable facilities, recipes, physical inventories, construction, contention/bottlenecks, and analytical event-driven scheduling equivalent from 1 s to 30 d.
- [ ] **Phase D1:** Verified, repeatable **First Playable Luna Industrial Loop** (prospect -> extract -> haul -> process/manufacture -> construct/expand) with zero debug commands.
- [ ] **Phase D2:** Representative land, sea, air, and space cargo logistics, intermodal terminals, explicit surface-to-orbit transfer, pipelines/rail, and automated resupply.
- [ ] **Phase E:** Staffed settlements using population cohorts, non-double-booked workforce allocation, housing, essential life support, and basic services.
- [ ] **Phase F:** Compact technology graph + persistent parametric civilian component/assembly engineering (including unified Seeded Fusion Torch) with manufactured upgrades measurably improving operations.
- [ ] **Phase G:** Integrated Sol industrialization scenario + generated-system parity regression, multi-scale economy dashboard, autosave/save-load integrity, measured benchmark reports, green CI, and desktop + physical iPhone 17 Pro Safari validation checklist.

### Explicitly Deferred Beyond V1 (Extension Seams Preserved)
- Combat, weapon design, sensor warfare, damage models, and battle resolution (existing military unit movement preserved without combat dependencies).
- Full macroeconomics, banking, stock markets, inflation, currencies, autonomous corporate AI, and multi-faction trade markets.
- Exhaustive industrial chemistry, individual household/citizen agents, wages, politics, and population demographics/fertility.
- Vast multi-century tech trees, competing in-world design bureaus, manufacturing tolerances/defects, and full civil-engineering terrain sculpting.
- Interstellar trade routes and manufactured gate mechanics.
