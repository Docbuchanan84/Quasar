# Course plotting and map integration

**Current scope (5 December 2026):** Course plotting, availability, forecasts, finite burns, solar sail trims and flight paths now also operate in seeded active systems through the unified Campaign Map and spacecraft inspector (PR #112). Local primary stars govern sunlight, not hardcoded Sol. Legacy API details below retain their original scope. See [scoped universe API](SCOPED_UNIVERSE_API.md) for seeded routes. Gate travel remains outside the implemented planner.

Select a spacecraft and open **Plot Course** while simulation time is stopped.
Choose an arrival condition supported by the installed propulsion. The destination
picker fills with places for which the planner has verified a route from the ship's
current state under the selected constraints. Select a body on the map or in the
object list to check it directly. Quasar compares **Fastest**, **Most efficient**,
and **Most direct** among executable routes found. More than one priority can
lead to the same course. Select a route to see it on the map, then use
**Issue Order** to commit it or **Cancel preview** to close the panel.

Efficiency means less propellant for rockets and less maneuvering time under
sail in this prototype. Directness favors fewer intermediate assists, then
shorter distance. View estimated arrival and propulsion use in the comparison.
Open **Maneuvers and navigation** to inspect the details. Installed propulsion
supplies the planner and supported arrival options through one course contract.

## Committed flight plan

After **Issue Order**, select the spacecraft to see its phases in **Flight
plan**. The overview is to scale. Swipe the phase cards to read individual
durations and release to return to the current phase. Powered courses show
scheduled burns and coasts. Sail courses show feathered coasts and any
scheduled trims, with flyby as the arrival event.

The selected spacecraft's optional `flightPlan` in `GET /api/lab` supplies
ordered phase boundaries as exact simulation tick strings, the arrival
condition, and propulsion-specific details where available. The server
derives these timings from the committed course.

## Rocket courses

The rocket panel shows the arrival condition and error, burn start times and
durations, expected propellant spent, and the propellant reserve after braking.
Reserve is shown in kilograms and as a percentage of departure propellant.
Below 1%, the option and confirmation panel warn about the small margin for
later maneuvers. The warning leaves the decision to the player.
The installed engine and propellant inventory constrain the search. The client
applies no additional fixed delta-v limit. Infeasible results identify
fuel, thrust, geometry, or arrival conditions that prevented a course.

The planner checks 40 whole-second durations over a range of one second to ten
Julian years, then checks additional times around the earliest feasible and
lowest-cost results. It refines direct Lambert arcs into two fixed-direction
burns and analytical coasts with automatic gravity-primary changes. The approach
endpoint lies at 110% of the target's Laplace SOI on the outward radial, with
the velocity of that moving point. Stations use a 10 km offset. A stellar
approach uses a standoff where gravity is at most one percent of initial thrust
acceleration, or 110% of its radius, whichever is larger, and matches a circular
parking point there. It does not stop at the stellar center. Orbital insertion
uses an Earth 400 km or Moon 100 km preset; other gravitating bodies use
100 km or 10% of body radius, whichever is larger. These are approaches or
orbits, not landing or docking. Small-body presets are capped between the
modeled surface and SOI. If no such interval exists (for example Phobos),
insertion returns an explicit explanation and approach remains selectable.
Burns and coasts may cross gravity boundaries.
The search can miss narrow windows and does not optimize gravity assists. See
[trajectory limits](SPACECRAFT_TRAJECTORIES.md#propulsion-aware-courses).

Each search has a four-second cancellation deadline and returns the best
verified candidates found before that deadline. Already completed candidates
survive timeout. Cross-primary searches probe geometry-based flight times first.
When an immediate solar approach yields a verified route, the comparison can
also check shorter times with the solver that handles planetary gravity
transitions. The extra probes use the ship's available delta-v and requested
reserve. The three priorities rank the verified results, including any longer
coasting routes. The destination picker only needs to establish reachability
and skips these extra comparisons once it has a route.

For same-primary solar transfers, a missed initial sweep triggers a denser
search around the nominal half-orbit travel time. This helps find windows
where a slower drive can complete both burns with the available propellant.
If an immediate heliocentric approach to a Sun-orbiting destination still
fails, the planner can search up to three years of later ignition dates. It
uses impulsive estimates to shortlist dates, then verifies the actual coast,
finite burns, surface clearance, propellant, and arrival state. The preview
shows the initial coast separately. The requested travel time includes that
coast. Locking travel time retains the existing immediate-ignition search.
The immutable planner caches up to 256 solved/rejected patched candidates for
slider recalculation; caches never enter checkpoints. A failed bounded search
does not prove the destination is physically unreachable.

## Linked controls

**Advanced constraints** links rocket travel time and propellant reserve. Moving travel time
asks for the nearest executable duration found. Moving reserve asks Quasar to
retain at least that percentage of the current departure propellant and choose
a route. The other control follows the resulting trajectory. Locking reserve
holds its minimum while time adjusts. Locking travel time requires that exact
duration. Conflicting locked constraints produce an explicit failure and disable
confirmation. Unlock a constraint to let Quasar adjust again.

The search adds the requested duration and nearby candidates to its existing
bounded search. A locked duration evaluates only that duration. Arrival
tolerances, equipment and fuel checks still apply. The controls describe a
departure burn, coast and braking burn within the current flight model.

## Exact confirmation and stale state

`GET /api/lab/course-preview?mode=auto&shipId=...&destinationId=...`
uses the ship's installed planner. It also returns `mostDirect`, and uses
`arrivalKind=flyby` for a sail flyby. Send the returned `shipId` with
`commit-course` and its `previewId`.

`GET /api/lab/course-availability` runs the same search for one candidate
destination. It takes the ship, destination, arrival condition and optional
travel time and reserve constraints along with the current host instance and
revision. It returns an availability verdict without creating order tokens.

`GET /api/lab/course-preview?mode=auto&destinationId=...` returns a
`fastest` preview and an optional distinct `lowestManeuverCost` preview. Pass
`arrivalKind=approach` (default) or `arrivalKind=orbit`.
Optional `preferredFlightSeconds`, `reservePercent` (0–99), and `lockFlightTime`
drive the linked controls. A `tuned` preview contains the selected adjusted
route. Each executable choice has its own revision-bound confirmation token.
Both previews are null when no candidate satisfies the search, with details in
`infeasibleReasons`. Each preview carries an
opaque `previewId`, host instance and revision, ship and destination IDs,
warnings, trajectory samples, burn schedule, and arrival conditions. An optional
`maneuverBudget` sets an additional limit in km/s. Fixed-duration callers can
continue using `flightSeconds` without `mode=auto` for a legacy impulsive
calculation. For a spacecraft with modeled propulsion the result is advisory
and `previewId` is null.
Automatic search uses captured departure state outside the session lock and
checks that the session still matches before registering tokens.

The sampled-distance figure sums consecutive server-supplied sample chords; it
is a rendering approximation, not an analytical physical path length.

The host retains at most 32 immutable solved plans as disposable confirmation
tokens. Preview reads change no canonical position, velocity, clock, revision,
orders or history. Discarding a preview needs no server command. Tokens are
instance-bound and are invalidated by any successful command or clock tick.
An expired/evicted token receives HTTP 409 and requires recalculation/review.

`commit-course` on the existing same-origin JSON command endpoint accepts only
`previewId` in addition to the normal instance/revision/client envelope. It commits
the retained **solved plan**, never browser geometry or a newly solved plan from
potentially changed inputs. Execution also validates the departure state, time,
catalogue and installed propulsion. A successful commit consumes all outstanding previews.
Direct `travel` returns a conflict for ships with modeled propulsion. Previously
saved impulsive courses still load and execute, and ships from campaigns without
modeled propulsion retain the legacy order API. Use `cancel-travel` to cancel a
committed course.

The React hook keys results by host instance/revision, ship, destination, maneuver
budget and explicit retry. Old overlays and confirmation eligibility disappear
immediately on a key change. Cleanup aborts in-flight requests; late results are
ignored. Polling/reconnect refreshes state. Host restart discards plotting state.
No uncertain order is automatically replayed; the plotting panel closes after a
confirmation attempt so another attempt starts with a new review.

## Shared visualization and performance

React shares the same committed and preview sample arrays with either lazy map.
Both use Agent 2's system XYZ kilometres and the existing shared map scale.
Pixi projects XY; Babylon preserves XYZ. Neither integrates gravity, extrapolates
ship motion, advances time or sends a command from its camera/render loop.

- Gold preview dashes and a mint highlight on the solid committed path drift
  toward the destination. The strokes stay readable as the map zoom changes.
  Reduced motion keeps both paths static. A replacement preview can coexist
  with the committed course until explicit confirmation.
- Departure markers use squares/boxes. Arrival/future-destination markers use
  outlined diamonds at the final authoritative trajectory sample, rather than
  the destination's present position. Markers are unpickable in 3D, preserving
  physical-object selection. The map legend explains the shapes and colors.
- The full departure-to-arrival path remains fixed while the ship symbol follows
  authoritative snapshots. Arrival removes the completed path via server state.
  Switching/closing maps does not change execution or the retained plan.
- Solving/sampling is server work on meaningful requests/commit, never redraw.
  Polling preserves an unchanged committed path reference after one comparison
  per new snapshot; Babylon rebuilds course meshes only when shared layers change.
- Pixi retains symbols and labels between state, input and viewport changes.
  Visible route animation only repaints its own graphics. Hit testing scans
  once without sorting.
- Babylon reconciles object meshes on snapshot changes, caches unchanged label
  projections, and reads viewport layout before writing label styles. Camera
  operations remain local. Existing lazy loading, hidden-tab pause and disposal
  behavior remain. App-local Pixi disposal explicitly preserves global pools so
  late StrictMode initialization cleanup cannot invalidate an active replacement.

## Verification

`scripts/Verify.ps1` covers the headless search, exact selected-route commit,
and finite-course checkpoint reload. The browser scenario exercises an
Jupiter and Earth approaches, unsupported station orbit insertion, default and
alternate options, 2D/3D review, portrait layout, and exact order confirmation.
`check-cross-primary-browser.js` exercises Callisto, automatic gravity changes,
reserve/time adjustment, locks, conflicting constraints and exact confirmation.

Run the browser scenario against an isolated same-origin host serving the built
client. Set a disposable persistence data root before starting the host, and
create a fresh Solar System campaign. From the repo root:

```powershell
New-Item -ItemType Directory -Force output/playwright
npx --yes --package @playwright/cli@0.1.23 playwright-cli -s=quasar-course open $disposableAddress
npx --yes --package @playwright/cli@0.1.23 playwright-cli -s=quasar-course run-code --filename src/Quasar.Client/scripts/check-course-browser.js
npx --yes --package @playwright/cli@0.1.23 playwright-cli -s=quasar-course close
```

The scenario commits an Earth approach. Use a fresh disposable campaign for each
run. See [mobile validation](MOBILE_AND_REMOTE_ACCESS.md) for hosted portrait
checks and physical-device coverage.
