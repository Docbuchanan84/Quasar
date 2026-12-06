# Planetary Surface Systems, Placement MVP & Extension Hooks

This document records the separated architecture for Quasar's planetary surface
representation, hydrography, biomes, geology/resources, and finely pointed
2D/3D entity placement. Each subsystem is intentionally isolated behind explicit
C# seams so future simulation depth (hydrography, fluid chemistry, rivers,
tectonics, climate circulation, military sensors, logistics, and subsurface
networks) can evolve independently without breaking saves or renderers.

## 1. Subsystem Separation & Ownership

All canonical truth lives in `Quasar.Simulation`. The server exposes read/write
endpoints and persists sparse deltas; the browser renders 2D/3D tiles and
footprints and submits placement commands.

| Subsystem | Primary Files | Responsibility |
| --- | --- | --- |
| **Global Relief & Drainage Backbone** | `PlanetaryBackbone.cs` | Compact 28-byte `BackboneCell` cubed-sphere grid with globally shared immutable `PlanetaryGridTopology` (directions + 4-neighbor adjacency shared across all planets, cutting per-planet retained RAM by 40%): elevation, sea level, acyclic Priority-Flood drainage (`DownstreamCell`, `FlowAccumulation`), river polylines, fluid flags, tectonic provinces. |
| **Hydrography & Surface Fluids** | `PlanetaryHydrology.cs`, `PlanetaryBackbone.cs` | `IPlanetaryHydrologyProvider`: coverage classes (`Dry`, `Ocean`, `InlandLiquid`, `River`, `GroundedIce`, `FloatingIce`) and surface fluid types (`Water`, `Brine`, `Methane`, `Ethane`). |
| **Climate & Biomes** | `PlanetaryBiomes.cs` | `IPlanetaryBiomeProvider` / `PlanetaryBiomeClassifier`: deterministic biome IDs & categories (`Marine`, `Freshwater`, `ExoticLiquid`, `Cryospheric`, `Vegetated`, `Arid`, `Alpine`, `Volcanic`, `Barren`, `Atmospheric`) derived from climate, hydrology, and relief. |
| **Geology & Resources** | `PlanetaryGeology.cs`, `PlanetaryBackbone.cs` | `IPlanetaryGeologyProvider`: strata, surface units, and province-coupled resource occurrences (`iron-oxide-ore`, `sulfide-ore`, `titanium-ilmenite`, `rare-earth-elements`, `hydrocarbons`, `water-ice`). |
| **Local Point & Tile Service** | `PlanetaryLocalGeography.cs` | Byte-budgeted LRU tile & point query service producing `CanonicalGeographyTile` (heights, beds, liquid levels, hydro classes, geology, resources, rivers, biomes) and `CanonicalPointGeography`. |
| **Placement Rules & Hierarchical 2D/3D Spatial Index** | `PlanetarySurfacePlacement.cs`, `PlanetarySpatialHierarchy.cs` | Data-driven `PlanetaryEntityArchetypes`, `PlanetaryPlacementValidator`, 2D/3D `PlanetarySpatialRegion`, exact geometric checks (`PlanetarySpatialIndex`), and the hybrid sparse cubed-sphere + adaptive vertical 3D index (`PlanetarySpatialTree`). See [hierarchical spatial indexing](PLANETARY_SPATIAL_INDEXING.md). |
| **Terrestrial Operations & Environmental Mobility** | `PlanetaryOperations.cs`, `PlanetaryEnvironmentalMobility.cs`, `PlanetaryRouting.cs`, `PlanetaryOperationsEngine.cs` | World-agnostic mobility envelopes across land, surface naval, submarine, and atmospheric domains; direct heading lookahead; Manual/Auto spherical A\* routing; causal analytical kinematics & configurable interrupts. See [terrestrial operations](TERRESTRIAL_OPERATIONS.md). |
| **Campaign Persistence** | `SeededCampaign.cs`, `SystemLab.Planetary.cs` | Sparse `ScopedPlanetaryEntityRecord` list on `SeededCampaignCheckpoint` (0 bytes for untouched bodies; backward-compatible with older SQLite saves) and `PlanetaryEntityDefinition` in Legacy Sol. |

## 2. Planetary Placement & Operational Archetypes

Six data-driven archetypes live in `PlanetaryEntityArchetypes.MvpArchetypes`:

| Archetype | API Key | Required Domain | Eligible Fluids | Vertical / Depth Behavior | Default Footprint (L × W × H) |
| --- | --- | --- | --- | --- | --- |
| **Tank Company** | `tankCompany` | Solid land (`Dry`, `GroundedIce`) | — | Rests on local ground `[ground, ground + H]` (default quantity 14) | 240 × 180 × 5 m |
| **Naval Ship** | `navalShip` | `Ocean` or `InlandLiquid` | `Water`, `Brine`, `Methane`, `Ethane` | Floats on liquid surface; checks fluid-density-adjusted draft | 180 × 26 × 32 m |
| **Submarine** | `submarine` | `Ocean` or `InlandLiquid` | `Water`, `Brine` | Player-set submersion depth (`20–6,000 m`); seabed clearance & hydrostatic crush depth | 110 × 12 × 18 m |
| **Atmospheric Craft** | `atmosphericCraft` | Collisional atmosphere (`Atmospheric`) | — | Datum altitude (`km`), terrain AGL clearance, density-gravity stall & dynamic ceiling | 18 × 14 × 5 m |
| **Surface Facility** | `surfaceFacility` | Solid land (`Dry`, `GroundedIce`) | — | Fixed complex resting on local ground `[ground, ground + H]` | 420 × 320 × 36 m |
| **Subterranean Facility** | `subterraneanFacility` | Solid land (`Dry`, `GroundedIce`) | — | Player-set overburden depth (`10–10,000 m`); vertical slab sits strictly below `[ground - depth - H, ground - depth]` | 360 × 280 × 28 m |

### 2D/3D Spatial Region & Detection Seam
Every placed entity publishes an authoritative `PlanetarySpatialRegion`:
- **2D footprint:** oriented rectangle (`LengthMetres × WidthMetres`, `HeadingDegrees`, `FootprintRadiusMetres`, geodetic envelope) tested via exact local tangent-plane **Oriented Bounding Box Separating Axis Theorem** (`PlanetarySpatialIndex.Intersects2d`).
- **3D volume:** combines 2D footprint with exact vertical slab `[BottomHeightKm, TopHeightKm]` (`PlanetarySpatialIndex.Intersects3d`) plus body-fixed ECEF center & bounding sphere (`BodyFixedCenterKm`, `BoundingRadiusKm`).
- **Overlap policy (MVP):** overlapping placements are permitted and flagged distinctly as **2D plot overlap** vs **3D volume overlap** (for example, a `SubterraneanFacility` 80 m below a `SurfaceFacility` reports `2D overlap = true, 3D overlap = false`).
- **Downstream hooks:** `PlanetarySpatialTree` (hierarchical sparse cubed-sphere + adaptive vertical 3D index with small-N linear fast path) and `PlanetarySpatialIndex` (exact geometric verification) provide `QueryPoint(...)`, `QueryRadiusKm(..., minHeightKm, maxHeightKm)`, `QueryFootprint(...)`, `QueryVolume(...)`, `QuerySphericalVolumeKm(...)`, `QueryBackboneCell(...)`, and `FindOverlaps(...)` for future radar/sonar/seismic detection, orbital bombardment, terrain/biome modifications, supply corridors, and ground/naval combat. See [hierarchical spatial indexing](PLANETARY_SPATIAL_INDEXING.md).

## 3. Extension Hooks for Upcoming Surface & Hydrography Work

### Hydrography & Fluid Chemistry
- `PlanetaryLiquid` (`Water`, `Brine`, `Methane`, `Ethane`) is already packed into bits 2–3 of `BackboneCell.Flags` (0 bytes extra memory) and checked per archetype in `PlanetaryEntityArchetype.EligibleLiquids`.
- **Next hooks:** add fluid physical property tables (density, viscosity, freezing/boiling curves, corrosivity, acoustic speed for sonar), expand `PlanetaryLiquid` (e.g., `AmmoniaWater`, `SupercriticalCO2`, `SilicateLava`), refine `PlanetaryBackbone.ExtractMappedRivers` with Strahler stream order / channel width / discharge, and add watershed basins, estuaries, and ocean currents.

### Terrain Variation & Tectonics
- `PlanetaryBackboneBuilder.EvaluateBaseElevationKm` is isolated from drainage and sampling so plate-tectonic boundaries, subduction trenches, shield volcanoes, impact crater catalogs, and hydraulic river-valley incision can be layered without changing `BackboneCell` layout or breaking LOD smoothness invariants.

### Biomes & Climate
- `IPlanetaryBiomeProvider` is a clean interface separate from relief and hydrology. Future global wind circulation, rain-shadow moisture advection, seasonal axial-tilt temperature swings, and alien biosphere evolution can swap in a richer `IPlanetaryBiomeProvider` implementation while keeping the `Biomes` map layer and point inspector unchanged.

### Realistic Planet & Resource Distribution
- `SystemFormationGenerator` (`SystemFormation.cs`) + `SystemCatalogueBuilder` already derive correlated solid/volatile disk budgets, core mass fractions, and environment classes per star metallicity and snow line.
- `BackboneGeologyProvider` couples resource occurrences (`iron-oxide-ore`, `sulfide-ore`, `titanium-ilmenite`, `rare-earth-elements`, `hydrocarbons`, `water-ice`) to tectonic province, volatile fraction, and core mass fraction.
- **Next hooks:** add explicit ore-body reserve mass/depletion state, deep-mantle vs hydrothermal deposit depths tied to `SubterraneanFacility` burial depth, and survey-grade uncertainty before geophysical prospecting.
