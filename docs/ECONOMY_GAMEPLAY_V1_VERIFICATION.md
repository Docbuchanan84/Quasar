# Economy Gameplay V1 — Verification & Scale Benchmark Report

**Milestone:** [Issue #128](https://github.com/Docbuchanan84/Quasar/issues/128) — *Economy Gameplay V1: Sol surface parity, resources, industry, logistics and civilian development*
**Implementation Plan:** [ECONOMY_GAMEPLAY_V1_PLAN.md](ECONOMY_GAMEPLAY_V1_PLAN.md)
**Date:** 7 December 2026
**Scope:** Phases A (`#130`), B (`#131`), C (`#132`), D1 (`#133`), D2 (`#134`), E (`#135`), F (`#137`), and G (`#136`) — all implemented headlessly in `Quasar.Simulation`, exposed via observer-scoped HTTP APIs in `Quasar.Server`, and surfaced in desktop/mobile workspaces in `Quasar.Client`.

---

## 1. Phase Delivery & Pull Request Trail

| Phase | Issue | Scope | PR / Commit | Status |
| --- | --- | --- | --- | --- |
| Plan | [#128](https://github.com/Docbuchanan84/Quasar/issues/128) | Dependency-ordered 8-phase technical plan & subordinate issues | [#129](https://github.com/Docbuchanan84/Quasar/pull/129) (`269c7a9`) | Merged |
| **A** | [#130](https://github.com/Docbuchanan84/Quasar/issues/130) | Sol surface parity (40 Sol bodies, `MappingEquatorialRadiusKm`, provenance fallback, composite atmospheres) | [#138](https://github.com/Docbuchanan84/Quasar/pull/138) (`1d270bd`) | Merged & Closed |
| **B** | [#131](https://github.com/Docbuchanan84/Quasar/issues/131) | Resource geography (`25` materials, bounded deposits + LRU + environmental reservoirs), anti-leak surveys & extraction (`Solid`/`Liquid`/`Gas`) | [#139](https://github.com/Docbuchanan84/Quasar/pull/139) (`e767ff1`) | Merged & Closed |
| **C** | [#132](https://github.com/Docbuchanan84/Quasar/issues/132) | Composable facilities, mass-conserving recipes, typed inventories, construction & unified analytical min-heap scheduler | [#140](https://github.com/Docbuchanan84/Quasar/pull/140) (`ea892c5`) | Merged & Closed |
| **D1** | [#133](https://github.com/Docbuchanan84/Quasar/issues/133) | **Gate 1:** Core terrestrial logistics (`CargoRover`, repeat-leg route caching, `GradedRoad`, `PowerConduit`) & First Playable Luna Loop (`SolIndustrialization`) | [#141](https://github.com/Docbuchanan84/Quasar/pull/141) (`c2a8fcf`) | Merged & Closed |
| **D2** | [#134](https://github.com/Docbuchanan84/Quasar/issues/134) | Multi-domain Sea/Air/Space logistics (`CargoShip`, `CargoAircraft`, `freighter`/`shuttle`, Tsiolkovsky cargo Δv), terminals, pipelines/conveyors, resupply policies & `ScheduledCorridorService` | [#142](https://github.com/Docbuchanan84/Quasar/pull/142) (`5f47db7`) | Merged & Closed |
| **E** | [#135](https://github.com/Docbuchanan84/Quasar/issues/135) | Population cohorts (`General`/`Technician`/`Engineer`), environment-aware life support (`BreathableOpen` vs `PressurizedClosedLoop`), non-double-booked workforce allocator & passenger relocation | [#143](https://github.com/Docbuchanan84/Quasar/pull/143) (`96f6872`) | Merged & Closed |
| **F** | [#137](https://github.com/Docbuchanan84/Quasar/issues/137) | Component-up civilian engineering (5 families + parametric SVG schematics + unified Seeded Fusion Torch), immutable `DesignId@Revision` catalog, BOM manufacturing & 14-node technology graph | [#144](https://github.com/Docbuchanan84/Quasar/pull/144) (`4334db1`) | Merged & Closed |
| **G** | [#136](https://github.com/Docbuchanan84/Quasar/issues/136) | Sparse multi-scale economy overview (`/campaign/economy`), dirty-only Seeded autosave + shutdown recovery, generated-system parity, scale benchmarks & release gate | Phase G PR | Implemented & Verified |

---

## 2. Empirical Scale & Performance Benchmarks (Release Mode)

All benchmarks were compiled and executed in `Release` configuration using Quasar's pinned .NET 10 SDK (`dotnet run -c Release`) on the local Windows x64 development host (`.NET 10.0`).

### 2.1 Integrated Multi-Scale Economy Suite (`scripts/Benchmark-EconomyScale.cs`)

During Phase G benchmarking, **Workload 3** initially revealed an empirical $O(F^2)$ bottleneck when 1,500 active facilities across 10 bodies re-evaluated body workforce allocations on every causal wakeup (`20,808 ms` / `6,001.8 MiB` for a 30-day jump; `1,769.8 ms` checkpoint restore). Adding a version-guarded, zero-allocation per-body workforce cache (`bodyWorkforceCache` + `bodyRadiusKmCache`, validated against life-support availability booleans so stale results are mathematically impossible) reduced the same 30-day heavy stress jump by **114×** and transient allocations by **37×**:

| Workload | Scope | Avg Summary Query | 1 s Advance | 1 h Advance | 1 d Advance | 30 d Advance | 30 d Alloc | Checkpoint Size / Save / Restore |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| **W1 — Dormant Galaxy Isolation** | **2,253 stars** (`Local100LightYears`), 1 active (`Sol`), **0 dormant activated**, **0 dormant catalogues built** | `0.075 ms` | `7.17 ms` (`0.8 KiB`) | `0.05 ms` (`0.7 KiB`) | `0.04 ms` (`0.7 KiB`) | **`6.35 ms`** | `177.9 KiB` | `15.1 KiB` / `284.2 ms` / `132.1 ms` |
| **W2 — Industrialized Sol** *(before cache)* | 5 Sol bodies, 250 facilities, 100 cohorts (`100,000` pop), 60 corridors | `4.47 ms` | `0.02 ms` | `0.01 ms` | `50.42 ms` | `327.73 ms` | `95.29 MiB` | `651.6 KiB` / `10.17 ms` / `422.47 ms` |
| **W2 — Industrialized Sol** *(after cache)* | 5 Sol bodies, 250 facilities, 100 cohorts (`100,000` pop), 60 corridors | **`3.54 ms`** | **`0.02 ms`** | **`0.01 ms`** | **`13.93 ms`** | **`59.74 ms`** | **`14.56 MiB`** | `651.6 KiB` / `10.22 ms` / `366.44 ms` |
| **W3 — Heavy Stress Ceiling** *(before cache)* | 10 Sol bodies, 1,500 facilities, 500 cohorts (`500,000` pop), 200 corridors | `18.61 ms` | `0.05 ms` | `0.03 ms` | `664.08 ms` | `20,808.11 ms` | `6,001.84 MiB` | `3.69 MiB` / `36.02 ms` / `1,769.82 ms` |
| **W3 — Heavy Stress Ceiling** *(after cache)* | 10 Sol bodies, 1,500 facilities, 500 cohorts (`500,000` pop), 200 corridors | **`10.70 ms`** | **`0.05 ms`** | **`0.03 ms`** | **`5.96 ms`** | **`181.80 ms`** | **`160.99 MiB`** | `3.69 MiB` / `28.72 ms` / `353.27 ms` |

### 2.2 Subsystem Benchmarks (Phases B–E)

| Benchmark Script | Workload | Measured Result |
| --- | --- | --- |
| `scripts/Benchmark-PlanetaryResources.cs` (Phase B) | 100 generated bodies deposit catalog + LRU + tile overlay | Deterministic bounded deposits, `<= 64` LRU entries, `< 1 ms` per point lookup |
| `scripts/Benchmark-EconomyScheduler.cs` (Phase C) | 1,000 active industrial facilities (`1s`–`30d`) | `0.03 ms` (`1s`–`1d`), `196.83 ms` (`30d`), `0.00E+000 kg` conservation drift |
| `scripts/Benchmark-TerrestrialLogistics.cs` (Phase D1) | Repeat lunar rover loop caching | `1` initial A* search, `0` redundant A* searches on repeat trips |
| `scripts/Benchmark-LogisticsScale.cs` (Phase D2) | 100 individual looping rovers vs 10 `ScheduledCorridorService`s (100 fleet) + 50 pipes/conveyors (`30d`) | `1,874.5 ms` (`857.8 MiB`) vs **`32.6 ms`** (**57.5× faster**, `61.79 MiB` / **13.9× lower alloc**), exact `4,500.0 t` parity |
| `scripts/Benchmark-PopulationScale.cs` (Phase E) | 50 settlements / 150 cohorts / **500,000 inhabitants** (`30d`, 50 life-support events) | **`35.74 ms`**, `7.0 MiB` alloc, **`207.5 KiB`** checkpoint |

### 2.3 Honest Performance Boundaries & Future V2 Optimization Seams

- Individual looping surface vehicles scale linearly with trip-leg count (~`18.7 ms` per rover per 30 days in Release mode); players and automated empire-scale logistics should transition mature high-volume routes to `ScheduledCorridorService`, `Pipeline`, or `Conveyor` links (measured **57.5× faster**).
- Heavy stress checkpoints at 1,500 active facilities serialize in `28.7 ms` (`3.69 MiB`), well within the 300 s dirty-only recovery autosave interval without stalling interactive commands.
- Client GPU rendering performance on physical iPhones is **not** proven by headless simulation benchmarks; see Section 5 below.

---

## 3. Defects Caught & Fixed During Release Gate Verification

1. **Stale extractor watermark on `OutputStorageFull` resume (`SeededCampaign.Logistics.cs`):** Sweeping an extractor whose output buffer had previously hit `OutputStorageFull` left `LastUpdatedTicks` at the historical fill tick, which could back-date the next causal boundary behind `simulation.AtTicks`. Fixed by advancing `LastUpdatedTicks = atTicks` on idle/full sweeps, flushing the co-located facility before deposit, flushing body facilities before rescheduling (`RescheduleBodyFacilitiesLocked`), and guarding `stepTarget >= simulation.AtTicks`.
2. **Multi-body same-tick event canonical ordering (`SeededCampaign.Facilities.cs`):** Sorting pending domain events by `BodyId` before `EntityId` caused same-tick events across multiple bodies in one system to violate `MultiSystemCampaign.ValidateHistory`'s `(SystemId, ObjectId, Kind)` canonical sequence on checkpoint restore. Fixed and covered by `MultiBodySameTickEvents_PreserveCanonicalOrderAcrossSaveAndRestore`.
3. **Mobile bottom navigation grid column count (`shell.css`):** Adding the 5th **Economy** tab required updating `.mobile-bottom-nav` from `repeat(4, 1fr)` to `repeat(5, 1fr)` to prevent tab wrapping on portrait mobile viewports.

---

## 4. Persistence Compatibility & Autosave Verification

- **Seeded checkpoints:** Evolved cleanly from v1 (`state_format = 1001`) to v2 (`state_format = 1002`) with zero SQLite schema migrations. Existing v1 checkpoints remain readable (`EconomyStateDelta` optional/defaulted).
- **Legacy campaigns:** `SystemLab` (`/api/lab`, v1–v14) remains untouched; live campaign migrations were **not** executed.
- **Dirty-only Seeded autosave (`UniverseSession.TryAutosaveIfDirty` & `UniverseRunner`):** Verified clean campaigns emit zero recovery writes, dirty campaigns respect the configured `AutosaveSettings.IntervalSeconds` (default `300 s`), concurrent writes serialize cleanly without head-sequence conflicts, and clean host shutdown (`StopAsync`) flushes a recovery checkpoint that restores exact ticks, inventories, research unlocks, and upgraded hardware on cold restart.

---

## 5. Automated Verification Summary

- Full `pwsh -NoProfile -File .\scripts\Verify.ps1` passed on the Phase G branch:
  - .NET 10 Release/Debug build (`Quasar.slnx`)
  - Full xUnit test suite including `EconomyMilestoneGateTests` (Sol E2E playthrough + cold shutdown recovery, procedurally generated non-Sol system parity, 2,253-star dormant galaxy isolation, dirty-only autosave lifecycle, and multi-body same-tick canonical ordering)
  - `dotnet format` whitespace/code-style verification
  - Client `oxlint` (0 warnings, 0 errors), TypeScript check, Vite production bundle, and PixiJS/Babylon.js package bundling check

---

## 6. Owner Device Acceptance Checklist — Physical iPhone 17 Pro Safari (Pending)

Headless tests and desktop verification do **not** prove physical phone rendering, Safari touch Ergonomics, or iOS backgrounding/reconnect behavior. Before publishing Economy Gameplay V1 to the private Tailscale host (`port 5080`) or closing umbrella issue `#128`, the owner should validate on the physical **iPhone 17 Pro** (recording exact iOS & Safari versions):

- [ ] **Campaign Start & Sol Surface Parity:** Create a new **Sol Industrialization (Luna Bootstrap)** campaign; inspect **Moon**, **Titan**, **Europa**, **Mars**, and **Earth** in both 2D Surface and 3D Globe views, verifying terrain/provenance notices and economic resource overlay layers (`Resource Deposits`, `Survey Coverage`, `Surface Hydrology`, `Atmospheric Reservoirs`).
- [ ] **Bottom Navigation (5 Tabs):** Verify `Map | Economy | Engineering | Events | Menu` sit on a single non-wrapping row above the iOS home indicator safe area with comfortable tap targets (`>= 44 px`).
- [ ] **Economy Overview Drill-Down (`/campaign/economy`):** Check KPI cards, Commodity Balance horizontal scroll, Bottleneck Alerts, and tap **Inspect →** / **Open Body →** to jump directly into **Lunar Base Alpha** and **Earth Staryard**.
- [ ] **Core Industrial & Logistics Controls:** On Luna, inspect **Resources**, **Industry**, **Logistics**, and **Population** tabs in portrait; start a Rover haul, queue a production order, and advance time (`Once` and `Continuous`).
- [ ] **Parametric Engineering & Tech Graph (`/campaign/engineering`):** Adjust drill/pump/power sliders in portrait, confirm live SVG schematic updates smoothly, check teaching cards, and start a technology research node.
- [ ] **Safari Lifecycle & Reconnect:** Lock screen / switch apps for 60+ seconds while paused and while running `Continuous`; return to Safari and confirm authoritative host state, clock, and economy summaries reconcile cleanly without duplicate commands.
- [ ] **Landscape & Cellular:** Rotate to landscape on Map and Economy views; confirm readable layout and acceptable bandwidth over cellular/Tailscale once deployed.
