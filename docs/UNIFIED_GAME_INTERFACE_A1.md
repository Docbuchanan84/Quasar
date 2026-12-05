# Unified Game Interface 0.1 — A1 audit and shell proposal

Status **Proposed**, 5 December 2026. Baseline `2eee7eb` (PR #104).
[Issue #105](https://github.com/Docbuchanan84/Quasar/issues/105) approves the
map-first direction and defines the review gates. The shell contract below is
an input to A3 owner review. The live Game Design Record was read on 5 December
(last modified 1 December Central time). Its interface, map and engineering
sections establish the design pillars. Issue #105 supplies the newer milestone
scope. Write access was not tested.

## Existing player and developer surfaces

| Entry | Implementation and dependencies | Behavior to preserve |
| --- | --- | --- |
| `/`, `/?select=<id>` | `App.tsx` gates the map on `CampaignPanel` and `useLabSession`. The clock, `SystemObjectTree`, `CelestialInspector`, `SpacecraftInspector`, `CoursePanel`, and event history use the same legacy snapshot. `SystemMap` and `SpaceMap` are the Pixi 2D and Babylon 3D views. | Old links select the same local object in the attached campaign. Preserve gestures, reset, scale bar, guides, trajectories and selection in either renderer. Focus currently frames and follows. Preserve the ability to track through the proposed explicit Track action. |
| `/?body=<id>` | `planets/PlanetWorkspace.tsx` uses the legacy clock and body endpoints. `PlanetMap2d`, `PlanetMap3d` and `PlanetGeographyInspector` resolve the same body-fixed point. The return link uses `/?select=<id>`. | Preserve authored Earth/Mars imagery with authoritative picking, geography and source quality, terrain/liquid/bedrock/resource layers, planet-appropriate pressure readouts, and versioned fixture placement, reposition and vehicle orders where supported. Preserve `/?body=planet-geography-test`. |
| `/galaxy-lab/` | `galaxy-lab/GalaxyLabApp.tsx` has its own seed/clock/save controls, galaxy/system/planet views, and dropdown or canvas selection in React state. `GalaxyMapCanvas` is an SVG top/edge projection. The system view reuses the 2D/3D renderers. `ScopedPlanetPanel` uses scoped generated geography and shared planet visuals. | Keep bounded system browsing, summaries and filters, local 2D/3D and valid geography inspection. Preserve activation, test-scout and survey controls in Developer Tools. Current map/system/body navigation jumps between views. The proposal changes selection to update the inspector. |
| `/torch-designer/` | `torch-designer/TorchDesigner.tsx` owns one browser draft. The preview and test-burn endpoints compute results on the server. Fitting a candidate uses legacy campaign fit status plus a guarded lab command. | Retain stock/draft inputs, schematic, comparative test burn, and eligible Pathfinder refit with explicit confirmation. Preserve the draft across navigation. The current save captures the fitted drivetrain. A persistent library and arbitrary ship assembly are future decisions. |

`SiteNav.tsx` uses full page links and Vite builds independent HTML entries.
The host uses default/static files without a single-page fallback. The legacy
map heading says **Helios Test System** even for a new Sol save. System and
authored planet layouts stack at 800 CSS pixels, Galaxy at 900 and Engineering
at 700. Legacy phone selection can leave the inspector below the tree.

### Browser baseline

Captured all four surfaces in a disposable local host using Playwright and Edge
159.0.4402.43. The three actual CSS viewports were 1440 × 1000 desktop,
402 × 681 phone portrait and 756 × 352 phone landscape. The phone descriptor
used touch and a device pixel ratio of 3. All 12 initial renders fit their
viewport width.

| Surface | Desktop | Portrait / landscape |
| --- | --- | --- |
| Legacy map | Map starts at y=458 px under full-width campaign and clock panels. The inspector docks at 310 px wide. | Map starts at y=600 / 475 px. The inspector starts at y=1,579 / 1,437 px below the map and object tree. Both orientations require scrolling to inspect. |
| Seeded galaxy | Navigation, observer and clock above the top/edge map with campaign controls alongside. | Map starts at y=547 / 423 px. Main content comes before campaign controls and the system list. The small seeded fixture displays 41 markers in developer view. |
| Earth details | Surface view with a separate facts and geography panel. | The panel starts at y=1,053 / 898 px below the surface controls and map. |
| Torch design | Inputs and results in two columns. | Inputs and results stack in portrait. Landscape restores two columns. |

In both touch viewports, tapping Earth in the legacy tree updated the
inspector in place. Its heading stayed below the viewport, at y=1,175 px
after the portrait tap and y=758 px after the landscape tap. Desktop 3D
initialized the Babylon canvas and displayed Focus Selected Object.

Verified selection of Earth in the desktop tree, opening
`/?body=planet-earth` and returning to `/?select=planet-earth`. A 30-second
stock-versus-draft torch test returned 9 kg propellant and 300.05 m/s for
both. Navigation and the test burn left the instance, revision and ticks
unchanged in both disposable campaigns. These are responsive browser
captures. Physical iPhone 17 Pro Safari remains an owner check.

### Campaign and authority audit

| Capability | Legacy campaigns | Seeded campaigns |
| --- | --- | --- |
| Active authority | `LabSession` with lifecycle and background runner. Separate campaign UUID, current instance and revision. | `UniverseSession` with its own clock, campaign UUID, instance and revision. Both families can be active on the same host. |
| Save and Continue | SQLite named and recovery checkpoints, exact load, host startup recovery and the legacy last-played UUID. The existing Continue operation restores a checkpoint under a new paused instance. | Independently stored seeded checkpoints. HTTP supports new, named save and latest-valid load. The store has exact seeded checkpoint load. The host begins with no active seeded campaign after restart. |
| Clock and events | Once and host-owned Continuous, fixed steps and real time, cross-tab Stop, arrival pauses, other flight notices, event history and device opt-in. | Explicit versioned advance. Persisted events have an internal bounded reader. A player-safe history endpoint and background Continuous are absent. |
| Ship and surface orders | Ship-specific automatic preview and exact commit, stop/cancel, engine/sail controls, supported refits and eligible surface fixtures and vehicles. | Visible scope reads, ship position/velocity in active snapshots and surveyed geography. Activation, scout creation and survey writes are developer tools. Player flight/refit/fixture commands have no seeded HTTP equivalent. |

Use existing `/api/campaigns`, `/api/lab`, `/api/torch-designer` and
`/api/universe` operations through campaign-family adapters.
`Program.cs` enforces same-origin JSON POSTs. A new route or read must never
activate a world, replay an order or advance time. When a legacy player selects
a valid target during plotting, it can populate the separate draft destination.
A confirmed preview still belongs to its ship, instance, version and exact
command parameters. Preserve refusal on stale state and read back on uncertain
network outcomes. Keep the current same-instance Stop behavior during clock
ticks.

For seeded creation the host exposes `dev-small`, `dev-medium` and
`local-100ly`, an optional 128-bit seed, and a start flag that activates Sol
and creates its scout. The initial `civ-sol` knowledge already surveys Sol.
The developer presets and start flag need owner-reviewed player labels and
defaults. Current save metadata has an update timestamp. Label it **Last
saved** where applicable and use **Last played** only when actual play
metadata is available.

Seeded region, definition, snapshot and geography queries are bounded and
knowledge-scoped. Unknown systems are omitted or return an unavailable result.
Detected systems expose the primary star. Visited systems can expose bodies and
orbits, with terrain gated on survey knowledge. Galaxy Lab can enter developer
omniscient mode and stores prior model selections across mode changes. A
downgrade kept the generated planet name and class visible even after a
civilization geography request returned 404 and the page displayed its
unavailable message. This was reproduced in the disposable browser.
The current snapshot also returns active spacecraft in visible systems without
a demonstrated contact-level visibility projection. Review the player ship
projection before exposing those rows or related event history. Keep raw
active-system IDs, aggregate diagnostics and developer-only survey actions
on the Developer Tools surface.

A disposable HTTP check confirmed the independent sessions. Starting either
family left the other unchanged and each library listed only its own save.
A seeded 60-second step produced exactly 600,000,000 ticks while legacy stayed
at zero. After restart, legacy restored paused and seeded remained empty
until explicit Load, which restored the saved ticks. A legacy Continue POST
replaced its instance. A cross-family save returned 409, and a POST missing
its Origin returned 403.

The seeded fixture returned one system in civilization view and 41 in
developer view. Unknown system lookup from the player view returned 404.
Omniscient reads without the developer header returned 403. Reading the
definition and snapshot of a dormant system in developer view left the
campaign ticks, revision and active-context count unchanged.

### Previous map-first work

The originating Codex session reported a pass focused on the clock, map and
selected ship, a docked desktop inspector, tighter phone layout, collapsible
management/tree/history sections, actual system names, shared map controls and
label priority. Keep those goals where they fit the shared shell. Resolve
grouping from authoritative parent or scope. Nearby-object distance may be
displayed as a fact. Maintain a command-specific target picker and explicit
confirmation independently of overall navigation. Adapt improvements to both
campaign families and keep developer controls on their own surface.

The reported branch has no commit outside the committed main history and no
remote head. The older browser probe failed to demonstrate selection of
Surveyor in one flow. The dirty checkout remains with its originating session.
A reviewed GitHub handoff from that session is the recovery path. Any source
reuse requires checking it against current main and the A3 contract. Obtain
owner approval before reconstruction if the handoff cannot be recovered.

## Proposed shell, routing and selection

**Main Menu** offers Continue, New Campaign, Load Campaign, Settings,
Developer Tools and Credits. Show saved campaign name and simulation date
where available. The shared **Campaign** layout keeps identity, authoritative
clock controls, current notices, Map, Engineering, Event History and Campaign
Menu available while switching workspaces. The menu covers Resume, Save,
Load, Settings, Developer Tools and Return to Main Menu. Settings show
working controls such as display and device notifications. A temporary
unsupported clock or action has a reason and an available recovery path.

| Candidate route | State expected |
| --- | --- |
| `/` | Main Menu. Recognize the legacy `select` and `body` query shapes before routing plain root to the menu. |
| `/campaign/map?family=...&campaign=...` | Map, navigator and inspector. Optional public selection fields can enter a validated selection. |
| `/campaign/details?family=...&campaign=...&kind=...&system=...&object=...` | A context workspace. Include body scope when required by the object identity. The same URL can open independently on desktop. |
| `/campaign/engineering`, `/campaign/events` | Use the same campaign reference. Scope component pages beneath Engineering as they become functional. |
| `/tools` | Explicit Developer Tools entry, with any diagnostic observer state isolated from the player shell. |

Use query fields encoded independently so identities such as `authored/sol`
survive navigation and proxying. Keep old `/galaxy-lab/` and
`/torch-designer/` addresses as compatibility entries or redirects with
equivalent context. Configure explicit application routes so unknown API URLs
retain API error responses. Back/forward restores the view and applicable
inspected item. Selecting while panning around the map must stay within the
map history entry. Details return to the map with its prior presentation.
Loading a details URL for an inactive or unavailable campaign offers explicit
opening or recovery. A link, new tab or refresh can attach to the same live
host instance without changing it. Validate legacy IDs against the loaded
catalogue, including pre-Sol campaigns.

Use a typed `CampaignRef` of save family and campaign UUID. Proposed shape for
A3 discussion, with identity rules to be checked against A2:

```ts
type CampaignRef = { family: 'legacy' | 'seeded'; campaignId: string }

type ObjectRef = CampaignRef & (
  | { kind: 'region'; regionId: string }
  | { kind: 'system'; systemId: string }
  | { kind: 'star' | 'planet' | 'moon' | 'small-body'; systemId: string; objectId: string }
  | { kind: 'installation'; systemId: string; objectId: string; bodyId?: string }
  | { kind: 'spacecraft' | 'surface-vehicle'; assetId: string; scope: AssetIdentityScope }
)
```

`AssetIdentityScope` must match the owning catalogue so that a stable asset
remains selected as its location changes. A3 needs to confirm where current
identifiers are unique and where lookup requires an additional scope. Keep live
`instanceId` and `revision` on the host snapshot or write guard. A shared
`ObjectRef` joins the campaign with a discriminated kind and authoritative
scope plus ID. Region and system references use canonical region/system
identities. A body or system-local asset includes the system and its local ID,
and an installation includes its body scope if ownership uses that scope.
Model interstellar assets only when their authoritative identity can be
queried. Coordinates, object names, and a moving parent are presentation
or lookup data. A legacy adapter needs a stable way to distinguish older
catalogues. Settle the frame locator and moving-asset identity with A2 in A3.

One route-aware React campaign state owns the selected reference. Map picks,
tree picks and related-object links use that path. The navigator expands
lazily from region to system to bodies and orbiting objects, with a distinct
root for visible interstellar or unparented assets. Search and filters work
within supported scopes and disclose their coverage. Keep the selection
when changing 2D/3D or query scope while permission and identity still resolve.
Separate **Focus** (center/frame once) and **Track** (follow while visible)
from selection and from the flight-order draft. The map emits picks and
zoom/navigation intent. The inspector consumes the same selected reference
and offers explicit focus, tracking and details actions.

Inspectors compose a common header, type, known facts, status and applicable
actions from family/object adapters. Keep the real ship controls, and reuse a
summary for stars, planets, moons, small bodies, systems and installations
where data exists. Explain unavailable actions or unknown facts using current
capabilities. The server validates observer, target and write guard for every
operation. Scope request and cache keys by campaign, instance, observer and
authority, query scope and data generation/version. On a change of authority
discard old visible results and pending requests before rendering new data.
Restore presentation preferences per campaign and authority only after
revalidating selection and focus. A persisted display profile cannot enable
developer authority.

### Responsive sketch

```text
Desktop
Campaign and clock | Play / Stop / notices | Campaign Menu
Map   Engineering   Event History
Objects and search | Map, view and scale controls | Selected object
                   |                             | Focus  Track  Details

Phone portrait
Campaign, clock, Stop and notices
Map with scale, 2D/3D and display controls
Objects                     Selected object
                            Focus  Track  Details
Map   Engineering   Event History   Menu
```

On phones, an object pick expands or reveals the inspector and scrolls it into
view when needed without leaving the map. Explicit Close/Back restores the map
and focus location. Keep Stop reachable with the phone keyboard closed and
honor safe areas. Use a compact map/inspector split in landscape when height
permits, with a drawer when the controls would otherwise crowd the map.
Details are a dedicated screen on small devices. Desktop keeps keyboard access
to the tree, map controls and docked inspector.

### Minimal host changes to review at A3

1. Provide a versioned host-owned foreground/resume selector with family and
   campaign UUID, and a legacy marker fallback. Continue first attaches to
   the matching active authoritative instance via reads. Otherwise explicitly
   recover the last valid checkpoint. Preserve the existing running and dirty
   state when attaching. Disable Continue for an empty host with no valid
   target, and distinguish an unavailable checkpoint from an empty library.
   Decide how two already-active families and the legacy background clock are
   presented before implementation.
2. Reuse existing save families and keep their payload formats. Provide seeded
   checkpoint discovery/exact-load only if required by the agreed Load UI. A
   seeded New needs the same version guard as other new shell writes. Capture
   seeded save state with its version, serialize writes to an expected disk
   head, and recheck the load version before installing a detached restore.
   Test overlapping mutations, save and load so stale snapshots cannot clear
   dirty state or replace a newer session.
3. Provide only the scoped object, visibility and event read adapters needed
   by the agreed shell. Apply knowledge before serialization. Seeded flight and
   fixture writes, seeded background play, and persistent engineering design
   require separate review if needed. Avoid treating seeded debug commands as
   substitutes for player actions.

## Gates and regression coverage

- B1 owns shell, routes, lifecycle and hosted entry compatibility. B3 owns
  the tree, selection and inspector after B1's contracts stabilize.
- A2/B2 owns the map engine and precision tests. Review shared identity,
  camera, scopes and API changes in A3 before either implementation edits
  common files. C1 follows B2 merge. C2 follows C1 and the route contract.
  C3 can proceed in its engineering modules after the shell/router gate.
- Preserve legacy and seeded saves, older catalogue IDs, active Continue
  without a restore, explicit pause versus leave running, and no clock
  advancement on route changes or tab opens. Verify same-origin command
  guards, stale tabs, reconnect and unsure POST outcomes.
- Exercise known/unknown observer visibility on scope change, ordered responses,
  navigation between map/details, separate Focus and Track, overlap and
  gestures, course preview through an arrival, 2D/3D planet picking and
  source labels, fixture writes and Torch Designer fit safeguards.
- Use `scripts/Verify.ps1` and the focused browser flows under
  `src/Quasar.Client/scripts/` for maps, planets, courses, spacecraft and torch.
  `scripts/Test-CampaignBrowser.ps1` covers disposable checkpoint recovery.
  Final desktop and iPhone validation, including #69's separate physical
  Safari gate, remain owner acceptance items.

Relevant baseline documents include [decisions](DECISIONS.md),
[project plan](PROJECT_PLAN.md), [campaign lifecycle](CAMPAIGN_LIFECYCLE.md),
[scoped API](SCOPED_UNIVERSE_API.md), [world identity](UNIVERSE_IDENTITY.md),
[map navigation](MAP_NAVIGATION.md), [planetary workspaces](PLANETS.md), and
[engineering handoff](DESIGNER_HANDOFF.md).
