# Operations & Orders System (Aurora + CMO Architecture)

*Implemented across `src/Quasar.Simulation/Operations/`, `src/Quasar.Simulation/SeededCampaign.Operations*.cs`, `src/Quasar.Server/Universe*Operations.cs`, and `src/Quasar.Client/src/operations/` (14 December 2026).*

The **Operations & Orders** system unifies bottom-up asset command (inspired by **Aurora C#**) with top-down objective delegation and operations planning (inspired by **Command: Modern Operations**) inside one authoritative C# coordination layer and an iPhone-first React command center.

> **Design status:** Core civilian, orbital, survey, production, and research coordination (V1–V2) is **implemented and verified**. Long-term expansion into military, medical, salvage, character-driven commander judgment, and multi-organization doctrine remains **proposed/open** pending owner design approval.

---

## 1. Core Architectural Principle: Coordinate, Don't Duplicate

The Operations layer **does not replace** Quasar's physical simulations:
- Spacecraft trajectories still run through `MovementExecution` and `TrajectoryPlanner`.
- Orbital docking, refueling, and cargo holds still run through `SeededCampaign.Logistics.MultiDomain.cs`.
- Planetary movement and cargo hauls still run through `PlanetaryOperationsEngine` and `SeededCampaign.Logistics.cs`.
- Industrial production and research still run through `EconomicSimulationEngine` and `SeededCampaign.Engineering.cs`.

Instead, Operations provides standardized **identity, hierarchy, capability discovery, future shadow-state projection, scheduling boundaries, dependencies, fidelity escalation, lossless interruptions, approvals, dry-run conflict checks, causal diagnostics, and audit history**.

---

## 2. Five-Tier Instruction Hierarchy

1. **Direct Order:** A single concrete action on an entity (e.g., fly to Mars, dock at Earth Staryard, start researching a tech, run 4 smelter batches).
2. **Order Sequence (`AssetOrderQueue`):** An Aurora-style ordered list of `QueuedOrderStep`s with optional **Repeat Loop**, live step reordering (`↑`/`↓`), per-step future shadow-state forecasts, a **3-slot lossless interrupt stack**, and hysteresis-gated conditional rules.
3. **Mission (`OperationMission`):** A CMO-style objective (`SystemSurveySweep`, `OrbitalFreight`, `IntermodalRelay`, `LogisticsSupply`, `IndustrialProduction`, `FacilityConstruction`, `ResourceSurvey`, `PlanetaryPatrol`, `OrbitalTransit`, `SupportAndRescue`) that persists independently of individual vehicles/ships, supports dependency triggers (`AfterMissionSatisfied`, `InventoryAtLeast`, etc.), autonomy envelopes (`Manual` / `Supervised` / `Autonomous`), notification policies (`SilentLog` / `Notify` / `RequireDecision` / `PauseClock`), and **Fidelity Escalation** (`Discrete` ↔ `CorridorBatch 57×` ↔ `AutoEscalate`).
4. **Operation (`CampaignOperation`):** A multi-mission campaign grouping subordinate missions, shared command metadata, progress roll-up, and conflict checking.
5. **Standing Policy / Template (`MissionTemplate`):** Parameterized, reusable SOP blueprints applicable across Luna, Mars, Europa, or generated worlds. Includes 8 built-in templates (including `tpl-system-survey-sweep` and `tpl-orbital-freight-line`) plus player-saved custom SOPs.

---

## 3. Capability-Driven Orders & Future Shadow-State Unlocking

Players never pick invalid actions for an asset. When an entity (spacecraft, rover/vehicle, or facility) is selected, C# resolves its physical hardware and installed operational modules via `GetEntityCapabilityProfile(observerId, isOmniscient, assetId, targetId, draftSteps)`:

- **Spacecraft:** Evaluates propulsion type (torch / fission-electric / solar sail), propellant tank state (`MovementExecution.PropulsionOf`), cargo hold presence, orbital sensor capability, and current or **projected** docked facility.
  - **Future Shadow-State Unlocking:** Passing pending `draftSteps` into `POST /api/universe/operations/capabilities` simulates the sequence forward (`PreviewOrderQueueShadowStateLocked`). For example, an undocked freighter (*Cislunar Clipper*) initially locks `RefuelAndService`, `LoadCargo`, `UnloadCargo`, and `UndockFromFacility`. As soon as the player adds `OrbitalCourseTransit → DockAtFacility`, those actions dynamically become `Available = true` with `UnlockedByShadowState = true` for subsequent steps, displaying projected location, dock, hold tonnage, and propellant remaining.
- **Planetary Vehicles:** Exposes `MoveToCoordinates`, `HaulCommodity`, `LoadCargo`, `UnloadCargo`, `WaitDuration`, and `HoldStandby` based on mobility and cargo hold specs.
- **Economic Facilities:** Exposes `RunProductionBatch` filtered strictly to recipes supported by installed operational modules, `StartResearchProject` filtered strictly to unlocked/unresearched technologies when an operational `research-lab` is present, and `SurfaceToOrbitTransfer` when a spaceport/mass-driver pad is present.

### Real Domain Executors

| `OrderStepActionKind` | Authoritative Domain Binding | Completion Signal |
| --- | --- | --- |
| `OrbitalCourseTransit` | Auto-undocks if docked; plots & commits real finite-burn course (`Fastest` / `Efficient` / `Direct`, default `Fastest`) | `course:{sys}:{ship}` reaches `ArrivalTicks` |
| `DockAtFacility` / `UndockFromFacility` | `DockSpacecraftAtFacility` / `UndockSpacecraft` | Docking/undocking window elapsed |
| `RefuelAndService` | `RefuelSpacecraftFromFacility` (spacecraft) or timed service cycle | Propellant transferred / service elapsed |
| `LoadCargo` / `UnloadCargo` | `TransferSpacecraftCargo` (updates ship mass & Δv) or `LocationInventory.Transfer` | Transfer elapsed |
| `SurveyBody` | `StartOrbitalSurveyOrder` (24h detailed orbital survey) | `survey:{id}` completes |
| `MoveToCoordinates` | `IssuePlanetaryRouteOrder` (real terrain A* routing) | `move:{entityId}` reaches holding/stationary |
| `HaulCommodity` | `CreateTransportOrder` (real cargo reservation & carrier dispatch) | `transport:{orderId}` reaches `Delivered` |
| `SurfaceToOrbitTransfer` | `DispatchSurfaceToOrbitTransfer` (spaceport shuttle) | `sto:{transferId}` reaches `Delivered` |
| `RunProductionBatch` | `SetFacilityProductionOrder` (`FixedBatches`) | `prod:{facId}:{orderId}` hits `RemainingBatches <= 1e-6` |
| `StartResearchProject` | `StartTechnologyResearch` on operational research lab | `research:{orderId}` completes |

---

## 4. Standing Automation, Lossless Interrupts & Diagnostics

- **`SystemSurveySweep`:** Prioritizes the player's target body first, then orders unsurveyed planets/moons/small bodies; automatically selects an idle high-Δv explorer (preferring non-freighter torch ships), dispatches a 2-step `OrbitalCourseTransit → SurveyBody` queue, and chains the next unsurveyed body as soon as each completes.
- **`OrbitalFreight`:** Maintains a repeating 7-step multi-leg orbital freighter loop (Fly Origin → Dock → Refuel → Load → Fly Destination → Dock → Unload).
- **3-Slot Lossless Interrupt Stack:** Pushing a manual or conditional diversion (`ActiveDiversion` / `EmergencyOverride`) saves an `InterruptReturnAnchor` (`ResumeStepIndex`, reason, timestamp) without deleting pending queue steps, and seamlessly resumes when the diversion completes or is popped.
- **Hysteresis Conditional Rules:** Supports enter/exit thresholds + cooldowns across `PropellantLowPercent`, `DestinationStorageFullPercent`, `OriginStockLowPercent`, `DestinationStockLowKg`, `CarrierBlocked`, `PowerDeficitPercent`, and `DistressInSystem`.
- **Command Inbox & Service Requests:** Missions in `Manual` or `AutoEscalate` mode emit one-tap `CommandProposal` approval cards; facilities/queues emit derived `ServiceRequest` tickets alongside manual distress/medevac/salvage tickets.
- **Dry-Run Forecast & Causal Blocker Chains:** `RunOperationDryRun` projects mission/queue timelines and flags overlapping asset conflicts before execution; `BlockerChains` trace multi-hop root causes (e.g., stalled haul → full destination storage → power deficit) with jump links directly to the offending body.

---

## 5. HTTP API & Persistence Contract

All endpoints live under `/api/universe/operations/*` (`UniverseEndpoints.Operations.cs`):

- `GET /workspace` — full `OperationsWorkspaceView` (operations, missions, queues, inbox, requests, templates, history, blocker chains, unified register including live spacecraft, dry-run forecast, and catalog of facilities, assets, commodities, recipes, 39+ bodies, and technologies).
- `GET /dry-run` — scoped or global `OperationDryRunReport`.
- `GET /capabilities` & `POST /capabilities` — entity capability profile with optional `steps[]` for live Future Shadow-State unlocking.
- `POST /queue/preview` — standalone shadow-state projection for draft steps.
- `POST /operation`, `POST /mission`, `POST /queue` (`create`, `append-step`, `remove-step`, `reorder-step`, `update`, `add-rule`, `remove-rule`, `divert`, `resume`, `delete`), `POST /inbox/decide`, `POST /request`, `POST /template` (`save`, `instantiate`).

**Persistence:** Operations state (`OperationsStateDelta`) is stored inside `SeededCampaignCheckpoint` (`SimulationStateJson.Options`: `UnmappedMemberHandling.Disallow`, `RespectRequiredConstructorParameters = true`). All computed properties are `[JsonIgnore]` and all additive optional record parameters carry explicit defaults for backward-compatible save restoration.

---

## 6. iPhone-First UI & Consolidation (`src/Quasar.Client/src/operations/`)

- **4 Primary Tabs:** `Active` (Command Inbox pinned at top, Hide Completed toggle ON by default, quick category chips, unified register, service requests), `Command` (segmented `Ships | Vehicles | Facilities` entity deck, Shadow-State banner, Shadow-Unlocked action cards, multi-leg step editor with `↑`/`↓`/`✕` and quantity/duration presets, active queues & interrupt stack), `Missions` (8 standing templates with human-readable Target Body picker + custom mission/operation builders), and `Plan` (`Timeline & Dry-Run` + `Dep Graph & Relays`).
- **Slide-Up Mobile Bottom Sheet (`<= 960px`):** Selecting any item opens a sticky-header bottom sheet inspector instead of burying details below the fold; desktop keeps a pinned 3-pane Command Center.
- **Domain Panel Handoffs:** `Orders & Ops →` / `Manage in Ops →` buttons in `ContextualWorkspaces`, `TerrestrialOpsPanel`, `FacilityIndustryPanel`, and `LogisticsPanel` jump directly into Ops scoped to the active entity or body.
