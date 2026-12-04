# Authoritative simulation checkpoints

[Issue #10](https://github.com/Docbuchanan84/Quasar/issues/10) adds a headless
checkpoint boundary in `Quasar.Simulation`. The format describes the current
physics model, System Lab spacecraft, and planetary fixtures.

## Capture, encode, and restore

```csharp
SystemLabState state = lab.ExportState(); // Under the simulation writer or session gate.
byte[] payload = SimulationStateJson.Serialize(state);

SystemLabState decoded = SimulationStateJson.Deserialize(payload);
SystemLab candidate = SystemLab.RestoreState(decoded);
```

- `SystemLabState` contains `Simulation`, `LastEventSequence`, and ordered
  `History` entries, with optional `PlanetaryEntities` and `Geography`. `SimulationState`
  contains `FormatVersion`,
  `ElapsedTicks`, `Bodies`, and `Spacecraft`. The nested
  `Simulation.FormatVersion` versions the entire checkpoint. The current version
  is `SimulationState.CurrentFormatVersion` (14). Version 14 adds pinned geography
  definitions and optional terrain-aware fixture state. Version 13 adds optional
  body physical definitions and planetary fixture state. Version 12 adds an optional
  coast before the first burn of a finite course. Version 11 records whether a
  sail course uses the extended search horizon and trim limits. Earlier sail
  courses retain their original limits on restore. Version 10 adds optional
  fission-electric equipment in the shared propellant-drive loadout.
  Version 9 adds confirmed
  sail flyby courses, storing departure state, destination and trim schedule.
  Version 8 adds sail
  equipment, active sail trims, and independent history for the optional
  Sundiver spacecraft. Version 7 adds finite courses
  across gravity systems, recording the arrival primary and burn throttle.
  Thrust and mass flow scale together; the tiny cutoff adjustment places exact
  rocket-equation impulses on integer clock ticks without exceeding rated thrust.
  All patched paths and their boundaries are rebuilt and validated on load,
  including current primary, remaining fuel, and consumed history events.
  Versions 1–13 remain readable with their original equipment and motion state.
  Version 6 adds finite courses.
  Version 5 records automatic
  primary selection on eligible free coasts. Older free coasts keep their
  stored primary until a new coast is created by cancellation or burn cutoff.
  Version 4 added an optional active finite burn. Version 3 stores optional propulsion and current propellant.
  Versions 1 and 2 restore without propulsion and retain their original catalogue.
  Version 2 introduced body radii and optional flyby metadata.
- `CelestialBodyState` and `OrbitState` carry stable IDs, hierarchy, GM,
  reference state and epoch, orbital elements and epoch, and optional physical
  properties with provenance in v13. `SpacecraftState`
  carries the ship ID, gravity primary (last primary while in rendezvous), and
  exactly one of `CoastState`, `CommittedTrajectoryState`, `RendezvousState`,
  `ActiveBurnState`, `FiniteCourseState`, `ActiveSailState`, or `SailCourseState`.
- A coast stores its epoch and initial primary-relative position and velocity.
  A committed plan stores its departure state, target, ordered conic segments,
  impulses, fuel estimate, and zero-based `NextBoundaryIndex`. The segment
  end ticks at and after that index are the pending patch and arrival
  boundaries. An arrived ship stores the target ephemeris or inertial waypoint
  and arrival tick, and follows the target's motion.
- An active burn saves the ignition epoch, primary-relative initial state,
  inertial unit direction, requested duration, and ignition propellant. The
  ship also stores the quantity remaining at the checkpoint clock. Restore
  reconstructs the powered segment from ignition, verifies the current quantity
  and active interval, and schedules the cutoff or exhaustion event once.
- A finite course stores both burn vectors and durations, its exact departure
  state and ignition equipment/fuel, the gravity primary, and requested
  arrival state. Restore rebuilds the burns and analytical coast, checks the
  endpoint and current propellant, and schedules the next boundary from the
  clock. Completed finite courses store a free coast at the achieved state.
  History distinguishes a completed approach, an orbital insertion, and a
  legacy body-center arrival. Older v6 histories used one kind for both finite
  outcomes. Restore resolves those from the original generated event text.
- A Torch Designer fit saves the realized drive in the existing propulsion
  fields. Debug refuel updates the existing tank quantity. Both use the
  existing refit history entry and checkpoint format.
- An active sail trim stores the initial primary-relative position and velocity,
  angle, duration and start tick along with the installed sail area and masses.
  Restore rebuilds the bounded trim and validates its clock, end boundary,
  and ship-specific history before activation.
- A planetary fixture stores its ID, body and datum IDs, dimensions, geodetic
  anchor and heading, anchor tick, and optional destination and reference speed.
  Restore validates the fixture against the saved body and rebuilds its path.
  Terrain-relative ground orders include bounded, equally spaced ellipsoid heights.
  The vertical velocity follows the derivative of that stored height profile.
  A v13 fixture or active order retains its original height mode. Loading a v1–v12 checkpoint in the System Lab adds new physical facts only
  when the complete saved catalogue matches the shipped Sol orbital definitions.
  Legacy saves start with zero fixtures. The authoritative clock, ship state,
  and flight history retain their saved values. See the [planetary guide](PLANETS.md).
- A geography definition stores the body ID, seed, generator version, and the
  ID and content hash of a pinned scientific pack when available. Terrain blocks
  live outside the checkpoint. Restore remains usable with a missing pack and
  marks the dependent point reads and new terrain commands unavailable.
- Export is a detached immutable capture. Bodies and ships are exported in
  ordinal ID order. History, segments, and burns retain their execution order.
  Use the same single-writer synchronization as for world commands. Encoding can
  run after releasing that synchronization.
- Use `SimulationStateJson` for UTF-8 JSON. Fields use camel case, every signed
  64-bit field uses an invariant decimal string (including ticks and event
  sequence), and celestial kinds use camel-case enum names. Nullable fields
  are generally present with JSON null when unused. Absent propulsion, active
  burns, finite courses, sails, and active trims are omitted. The decoder rejects missing,
  unknown, or duplicate fields, invalid tick strings, and unsupported versions.
  It checks the format and shape. The restore factory checks the relationships
  and physics. Malformed payloads and invalid state throw `InvalidDataException`.
- `MovementExecution.ExportState()` and
  `MovementExecution.RestoreState(SimulationState)` also support standalone
  headless multi-ship worlds. The lab factory additionally checks its Pathfinder
  identity and a supported stellar primary (the Sun or legacy Helios) and
  verifies history against the saved motion.
- Restore constructs a separate catalogue and execution owner, checks the solved
  conics and burn continuity, and enqueues only the next live boundary per
  ship. Later boundaries are scheduled as they are reached. It reconstructs
  conic coefficients from their saved initial conditions and GM. A Lambert solve
  is unnecessary. Planner/ephemeris caches and display samples are derived.
  Preview tokens, run controls, and browser state are outside the payload.

## Storage handoff

The [host-side SQLite store](SQLITE_PERSISTENCE.md) persists the exact UTF-8
bytes produced by `SimulationStateJson` alongside a signed 64-bit clock, a
simulation format version, and a SHA-256 digest. It checks the size, digest,
metadata, decoded format and clock, and detached `SystemLab.RestoreState`
before returning a checkpoint. Storage schema and simulation format have
separate versions. Version 13 readers reject v14 checkpoint payloads. Keep a
verified pre-release application and save pair for rollback. The [host lifecycle](CAMPAIGN_LIFECYCLE.md) installs the
validated candidate and starts it stopped.

## Verification

`scripts/Verify.ps1` covers the checkpoint regression cases and existing suites.
Checkpoint cases cover midflight JSON round trips, exact 15-day arrival
interruptions, checkpoints before and at a patch, stable simultaneous events,
cancelled free coasts, moving rendezvous, flyby and Moon course reload,
history sequence and ordering, signed 64-bit tick limits, and invalid
state/JSON rejection without active-world mutation.
