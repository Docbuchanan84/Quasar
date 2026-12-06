# Quasar project sources

## Public implementation sources

- `README.md`: current implementation baseline and unified game entry points; live deployment is a separate evidence question.
- `docs/UNIVERSE_GENERATION_0_1_VERIFICATION.md`: bounded generation, scale tests and open acceptance checks.
- `docs/UNIFIED_GAME_INTERFACE_CONTRACT.md`: original A3 contract; later changes are recorded in `docs/DEVLOG.md` and `docs/DECISIONS.md`.
- `docs/DECISIONS.md`: approved choices, proposals, and open technical questions.
- `docs/PROJECT_PLAN.md`: incremental milestones.
- `docs/DEVLOG.md`: dated development results and validation.
- `docs/SYSTEM_LAB.md` and `docs/COURSE_PLOTTING.md`: legacy single-system and shared flight contracts; seeded API in `docs/SCOPED_UNIVERSE_API.md`.
- `docs/PLANETS.md`: planetary data provenance, continuous coordinates, workspace,
  and campaign compatibility.
- `docs/TORCH_DESIGNER.md`, `docs/PARAMETRIC_ENGINEERING_DESIGN.md`, and
  `docs/DESIGNER_HANDOFF.md`: the playable designer, approved engineering
  direction, and current review questions.
- `docs/AGENT_INTEGRATION.md`: source branches and merged release history.
- Code, tests, pull requests, and CI: implemented behavior and its verification.
- `docs/MOBILE_AND_REMOTE_ACCESS.md`: owner feedback, screenshot observations,
  device validation coverage, and remaining checks for the implemented prototype.

## Owner's shared design record

The owner maintains **Quasar — Game Design Record** in Google Docs for project
knowledge, design discussions, questions, decisions, progress, and handoffs.
Quasar does not use Obsidian. The record distinguishes confirmed directions,
candidate mechanisms, and open questions; exploratory ideas are not approvals.

The Google Doc's access details are private working context. On the owner's PC,
consult the ignored `docs/LOCAL_PROJECT_CONTEXT.md` for the live link and local
snapshot location. Full source snapshots under `docs/sources/` are intentionally
excluded from the public repository. Do not publish those files or assume that
possession of a URL establishes authenticated access.

For design work that depends on current private content, use the available
Google Drive/Docs connector to verify a live read. If access is unavailable, say
which public or dated local material was used and ask the owner for the necessary
context. Building and running this repository does not require Google access.
Do not create competing knowledge vaults or automatic two-way synchronization.

Check the revision of the live record before using its implementation summaries.
Use repository code, tests, and the development log to verify shipped behavior.

## Task 002 owner evidence (2026-11-08)

The owner confirmed the System Lab's initial look and interaction and supplied
two phone screenshots. Hash-verified originals and provenance are retained in
ignored `docs/sources/task002-phone-validation-2026-11-08/`. They contain a private
access address/browser chrome and are excluded from the public repository.
Public implementation records describe what is visible, separately from the
owner's broader acceptance and tests that remain outstanding. The shared Google
Game Design Record holds the corresponding project progress/acceptance update.

## Established directions reflected publicly

- An authoritative, headless C# simulation independent of presentation.
- True 3D galactic space and continuous planetary coordinates.
- Variable time advancement and persistent causality; scheduling/replay details
  still require modeling and validation.
- React for controls/data UI, Babylon.js for 3D, and PixiJS for 2D maps.
- Frequent iPhone browser play as a pillar, with iPhone 17 Pro as the initial
  physical phone target alongside desktop.
- Private remote access through Tailscale Serve. The code is public; the owner's
  running instance and design-document permissions are not made public by GitHub.

See [decisions](DECISIONS.md) for approval scope and [collaboration workflow](SHARED_DESIGN_WORKFLOW.md)
for how implementation notes and the shared design record relate.
