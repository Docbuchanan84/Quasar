# Quasar agent workflow

## Mission and implementation baseline

- **Quasar** is an original, simulation-first, browser-based 4X/grand strategy game inspired by Aurora 4X. The player manages a civilization across space, planets, economics, logistics, engineering, military operations, politics, and characters. The goal is inspectable state, meaningful controls at different levels of detail, persistent history, and flexible time advancement.
- The current foundation (Task 001, 8 November 2026) consists of a C#/.NET 10 simulation library, ASP.NET Core host, React + TypeScript + Vite browser client, xUnit tests project, Git repository, and local development scripts. This is a **historical baseline**; inspect code and history for current status. No game mechanics were implemented in Task 001.
- **Authority:** the C# simulation owns canonical game state; the ASP.NET host exposes operations/state; the browser visualizes state and submits commands. Simulations must remain usable headlessly without a running browser.
- **Approved frontend (8 November 2026):** React for controls/data screens, Babylon.js for 3D views/globes, and PixiJS for 2D maps, operational views, and plans. Retain TypeScript/Vite. The C# simulation remains authoritative; 2D/3D views describe the same world. See `docs/FRONTEND_ARCHITECTURE.md` for boundaries, packages, and validation.
- PostgreSQL, WebSockets, Docker workflows, and variable-fidelity implementation techniques remain **candidates**. MapLibre GL JS is **deferred**, outside the approved initial frontend stack. Private Tailscale Serve access is approved and deployed for the skeleton; further dependencies still need a concrete task and appropriate review.
- **Spatial direction:** true 3D galactic space and continuous planetary coordinates are stated project directions. Symbolic/technical maps and data-driven presentation are preferences for rendering and interaction; they do **not** imply a two-dimensional simulation world.
- Use **Quasar** consistently; **Qasar** is an obsolete spelling.

## Parametric engineering and learning pillar

- **Approved (10 November 2026):** detailed component and assembly engineering
  is a core cross-domain gameplay direction. Players configure with dropdowns,
  sliders, exact numeric inputs, text fields, toggles, palettes, and structured
  drill-down. No freehand drawing, CAD, or hand-built geometry is required.
- **Generated interactive visuals:** changing dimensions and parameters should
  reshape useful technical graphics (e.g. a nozzle section). Match highlighted
  features to controls, derived results, constraints and explanations. SVG is a
  promising candidate, not a universal mandatory renderer.
- **Teach while designing:** explain what a parameter means, why a change matters,
  its limits, and its consequences for connected equipment and game behavior.
- **One engineering truth:** authoritative C# calculations govern validity,
  performance and simulated outcomes. The frontend does not invent physics.
- **Scope guard:** this principle is approved but the reusable designer is not
  implemented. Do not assume approved component schema, physics equations,
  technical rendering architecture or specific sprint. See
  [parametric engineering design](docs/PARAMETRIC_ENGINEERING_DESIGN.md).

## iPhone browser pillar

- **Approved (8 November 2026):** frequent iPhone browser play is a core Quasar pillar. The owner's iPhone 17 Pro is the primary phone test device; iOS/browser version remains to be recorded. See `docs/MOBILE_AND_REMOTE_ACCESS.md`.
- Design core inspection, map selection, orders, pause/advance controls, and management flows for readable touch use in portrait, with useful landscape and desktop layouts. Preserve depth through focused views and drill-down. Avoid hover-only, mouse-only, or keyboard-required workflows; respect safe areas, software keyboards, text scaling, and browser zoom.
- Budget mobile GPU, memory, battery/heat, and bandwidth. Load/render needed views and stop unnecessary work while hidden. Treat backgrounding, screen lock, network changes, and reconnect as normal. The backend remains authoritative; do not silently replay uncertain orders or advance canonical time in a browser tab.
- Validate on the actual iPhone 17 Pro as well as desktop; responsive emulation is not proof of mobile rendering or lifecycle reliability. Safari is the recommended initial browser baseline, not a confirmed installed version. Do not claim measured capacity or phone readiness without device checks.
- **Task 002 owner check (8 November 2026):** the owner accepted the initial look/interaction and supplied actual phone portrait screenshots of the working 2D map, selection/movement, and stopped/processing Continuous controls. Basic 2D phone use is confirmed. Exact iOS/browser versions, physical-phone 3D, full gesture/lifecycle/cellular coverage, and measured capacity remain open. See `docs/MOBILE_AND_REMOTE_ACCESS.md`; keep private screenshot originals out of Git.
- **Approved remote skeleton (8 November 2026):** private Tailscale HTTPS proxies to the published ASP.NET/client host on loopback 5080. The owner's connection address is in the ignored `docs/LOCAL_PROJECT_CONTEXT.md`, not the public repository. The owner confirmed iPhone access. Preserve other Serve routes. Unattended startup remains unresolved; see `docs/HOSTING.md`.

## Project knowledge and shared tracking

- For Quasar, the shared Google Game Design Record is the persistent source for project knowledge, design discussions, questions, decisions, progress, and handoffs.
- Do not use Obsidian for Quasar: do not search, read, create, or update vault notes for this project. This project-specific instruction overrides general Obsidian guidance for Quasar only; other projects and global integrations are unaffected.
- Repository documents support implementation and reference the shared Google Doc. Code and tests describe implemented behavior; dated snapshots are offline references, not separate live project records.
- Preserve the distinction between confirmed direction, candidate approaches, and open questions. Updating the shared record does not approve a proposed product or architecture choice.

## Project scope and sources

- Read `README.md`, `docs/DECISIONS.md`, and the relevant project-plan section.
- Read `docs/SOURCES.md` and the linked Game Design Record before consequential
  game-design or architecture work. Use the live Google Doc when current source
  content matters; the dated local snapshot supports offline reference. Preserve
  its confirmed/candidate/open distinctions. True 3D galactic space and continuous
  planetary coordinates are stated directions, not optional assumptions.
- Task 001 initializes tooling only. Do not silently continue into game feature
  work; implement the next task when requested.
- Keep proposals distinct from approvals. Do not infer requirements from
  exploratory notes or adopt a major stack substitution without approval.
- Keep the simulation independent of ASP.NET, the browser, storage frameworks,
  and map libraries. Do not add speculative abstractions or domain assemblies.
- Preserve existing work and data. Do not move the OneDrive checkout, start or
  reconfigure Docker, change system software, or publish a GitHub repo merely to
  make local development work.

## Shared design sources and collaboration

**Game Design Record (Google Docs):**
Access details are in the owner's ignored `docs/LOCAL_PROJECT_CONTEXT.md` when
working on that PC. Public clones use `docs/SOURCES.md` and public decision/plan
records; ask the owner for private context when a design task requires it. Do not
publish the live document link or full private snapshots to make access easier.

- Preserve distinct roles for sources: the **live Google Game Design Record** is Quasar's shared source for project knowledge, design, and tracking; `docs/SOURCES.md` indexes source access and snapshots; `docs/DECISIONS.md` tracks technical decision status; code/tests document implemented behavior; `docs/PROJECT_PLAN.md` tracks implementation milestones. Keep relevant repository records consistent with the shared document without treating local copies as a competing project knowledge system.
- Start by inspecting `docs/SOURCES.md`. It already refers to the Game Design Record and a dated local snapshot. Do not create competing copies or pretend the snapshot is current. Where a design decision depends on current text, prefer a **verified live read**, and report the source and date/version used.
- A Google Docs URL or another chat's connection does **not** prove that the current Codex or Antigravity session can call Google APIs. Discover existing connectors/CLIs/MCP capabilities first (for example `gdocs` in Antigravity or the Google plugin in Codex); verify read access by fetching the actual title and headings. Report read and write capability **separately**. Inspect the existing Google integration before installing or reconfiguring anything. Do not perform a dummy edit to prove write access.
- If live access is unavailable, use the existing dated snapshot for clearly labeled offline reference, and identify exactly what user action is needed to re-establish a live connection. Never represent exported files as automatic synchronization.
- Changes to the Game Design Record require an explicit user instruction for the specific change; preserve structure, context, and distinctions between **confirmed**, **candidate**, and **open** items. Confirm execution/results before saying an external document was modified. Do not insert unapproved concepts as settled rules.
- ChatGPT, Codex, Antigravity, and the owner do not automatically share hidden conversation context or filesystem state. Provide concise, reusable design and implementation handoffs in repository documents, and note which external source was actually updated.
- When evidence or sources conflict, surface the discrepancy to the owner rather than silently selecting the most convenient interpretation.

## Multi-agent collaboration (Codex and Antigravity)

- **Coordinate through GitHub like separate human contributors:** Even though Codex and Antigravity run on the same Windows PC, treat each other as teammates on separate machines. GitHub (remote branches, Pull Requests, PR comments, Issues, and `origin/main`) is the only code coordination channel. Always commit and push your changes to your own remote branch (`codex/<task>` or `agy/<task>`) and open/update a PR; never leave handoff work as uncommitted local edits or local-only branches, and never read, cherry-pick from, or depend on another agent's local worktree or unpushed local branch.
- **Single shared instruction source:** Both Codex and Antigravity automatically load root `AGENTS.md` and discover project skills under `.agents/skills/*/SKILL.md`. Keep shared rules in `AGENTS.md` and reusable runbooks in `.agents/skills/` rather than creating competing agent-specific root files (such as `GEMINI.md`) that can drift out of sync. Keep `AGENTS.md` under 24 KB so neither tool truncates it.
- **Branch naming:** Start every task from current `origin/main` (or an explicitly requested remote PR branch) on a focused, agent-prefixed branch so ownership is obvious and parallel work never collides: `codex/<task>` for Codex and `agy/<task>` for Antigravity. Both merge into `main` only through GitHub pull requests with passing `verify` CI.
- **Pre-flight before editing:** Run `git fetch origin`, `gh pr list --state open`, `gh issue list --state open`, and `git worktree list` before starting work. Never assume the OneDrive checkout's `HEAD` or local `main` matches `origin/main`, and never overwrite, stash, switch branches in, or edit inside a dirty checkout or another agent's active worktree.
- **Isolated local worktrees outside OneDrive:** Use a dedicated Git worktree under `%LOCALAPPDATA%\Quasar\worktrees\<agent>-<task>` (overrideable via `QUASAR_WORKTREE_ROOT`) via `pwsh -NoProfile -File .\scripts\New-AgentWorktree.ps1 -Agent <codex|agy> -Task <slug>`. Worktrees are strictly a local sandbox to prevent OneDrive sync locks and filesystem collisions — never a cross-agent handoff channel. Remove merged worktrees (`git worktree remove <path>` then `git worktree prune`) once their PR merges on GitHub.
- **Shared runtime safety:** Port `5080` and `%LOCALAPPDATA%\Quasar\host` serve the private Tailscale preview. Do not stop, republish, or bind port `5080` unless explicitly asked; use an alternate loopback port (`5090+`) for isolated local checks.

## GitHub and ongoing notes

- **Approved by the owner (8 November 2026):** the codebase is public on GitHub at `Docbuchanan84/Quasar`, under the explicitly selected MIT license. Initial repository creation, baseline commits, publication, CI, and ongoing implementation notes are authorized.
- For completed authorized project work, update `docs/DEVLOG.md` and relevant decision/plan/setup records, make coherent descriptive commits, and push the focused task branch. Use `codex/<task>` (Codex) or `agy/<task>` (Antigravity) branches and pull requests with passing CI for subsequent work. Report commits, checks, and publication status. Do not silently merge or force-push shared history.
- Keep Google Docs as the owner's shared design record. Repository notes are the public implementation trail. Mark decisions Proposed / Approved / Rejected / Deferred and distinguish implementation status from approval.
- Never stage private connection details, credentials, owner-only source documents, local audit backups, generated output, or live game data. `docs/LOCAL_PROJECT_CONTEXT.md` and `docs/sources/` are ignored. Review staged files before each public push. See `CONTRIBUTING.md`.

## Hosted preview commands

The private host serves built React assets, `/api/health`, and the authoritative
System Lab snapshot/command API from one ASP.NET origin. Use
`scripts/Publish-HostedApp.ps1`, `scripts/Stop-HostedApp.ps1`, and
`scripts/Start-HostedApp.ps1` for updates. The current launcher runs in a separate
PowerShell process. For manual starts, keep the host terminal open. Published
files live under `%LOCALAPPDATA%\Quasar\host`, outside the OneDrive checkout.
Do not run the development backend on port 5080 while the published host uses it.

## Agent gameplay and API testing

Use the [quasar-playtest skill](.agents/skills/quasar-playtest/SKILL.md)
and [MCP guide](docs/QUASAR_MCP.md). The `quasar` MCP connection runs a
disposable campaign from the installed worktree build. The `quasar-live`
connection plays the owner's Tailscale game when requested. Call
`quasar_status` before acting and use the game's identifiers and revisions
for commands. Run browser and device checks for rendering and interaction.

## Commands on this Windows PC

Use PowerShell 7 (`pwsh`). If your agent shell defaults to Windows PowerShell 5.1 (for example Antigravity's terminal), invoke scripts through `pwsh -NoProfile -File <script>`. These scripts resolve paths from their own location:

```powershell
pwsh -NoProfile -File .\scripts\New-AgentWorktree.ps1 -Agent agy -Task <slug> # Isolated worktree from origin/main
pwsh -NoProfile -File .\scripts\Setup.ps1        # Locked restores; user-local SDK install if absent
pwsh -NoProfile -File .\scripts\Verify.ps1       # Build, xUnit runner, .NET format, frontend lint/build
pwsh -NoProfile -File .\scripts\Start-Server.ps1 # Foreground host at 127.0.0.1:5080
pwsh -NoProfile -File .\scripts\Start-Client.ps1 # Foreground Vite at 127.0.0.1:5173
```

For individual .NET commands, dot-source the session environment first:

```powershell
. .\scripts\Use-DevEnvironment.ps1
dotnet --version
dotnet test Quasar.slnx
```

The machine's system SDK inventory differs from Quasar's pinned local SDK;
do not assume a plain `dotnet` resolves the right version. Quasar's local SDK is
`%LOCALAPPDATA%\Quasar\dotnet`; an explicit alternate local
root can be supplied using `QUASAR_DOTNET_ROOT`. Do not edit the system PATH.

## Verification and reporting

- Run checks appropriate to the change. After source/configuration changes,
  `scripts/Verify.ps1` is the standard full check, including the renderer package
  loading and browser-bundling check. It does not establish GPU performance.
- The System Lab has simulation and session tests. Add focused regression tests
  when changing simulation behavior.
- Keep `package-lock.json` and `packages.lock.json` files under version control.
  When deliberately changing packages, update locks using `npm install` or
  `dotnet restore --force-evaluate`, then rerun locked verification.
- The approved Babylon.js/PixiJS packages are installed in the client. Do not add
  further database, map, WebSocket, coverage, or benchmark packages until a
  concrete task needs them. Do not require cloud services for local development.
- Keep generated output, credentials, saved games, and live databases out of Git.
- Summarize what changed and what was actually verified. Record any unresolved
  setup issue in `docs/DEVELOPMENT_SETUP.md`.

## Development practices and owner collaboration

- The project owner is learning C# and software engineering. Explain **why** important changes are made using accessible language and correct terminology; provide enough context to understand the code without pages of tutorial filler.
- For each task: establish the active objective and smallest deliverable; inspect existing code and decisions; separate facts from hypotheses; implement only requested scope; verify; then give a succinct handoff and **one next step**. Support exploration but flag when it distracts from the active task.
- Keep abstractions and file/module boundaries proportionate to a real problem. Avoid speculative frameworks, early event-sourcing commitments, universal ECS/schema decisions, distributed services, or domain assembly proliferation without explicit approval.
- Prefer readable, idiomatic C# and TypeScript, descriptive names, simple dependencies, and comments explaining invariants or non-obvious decisions. Keep simulation changes testable and deterministic where appropriate; include invalid-input and boundary tests for real behavior.
- The user alone approves material product/architecture decisions. Mark entries in `docs/DECISIONS.md` as **Proposed / Approved / Rejected / Deferred** with rationale and date; testing a candidate does not constitute approval. Implementation status is separate from decision status.
- Never claim specific performance or scale capabilities without measurement. In particular, the time architecture (seconds to long jumps, simultaneous domains, look-ahead and variable fidelity) requires experiments before selecting a definitive implementation.
- Avoid destructive operations, force pushes, silent Git commits/publishing, broad installs, and edits to shared documents outside the explicit task scope. Protect credentials and use official authenticated connection flows.
- End significant work with: changed files, what was verified (including commands/results), decisions made vs still pending, blockers, and the single recommended next task. Do not claim checks passed if they were not run.

## Task 002 implementation update (2026-11-08)

The owner authorized and implemented the System Lab vertical slice. Treat the
Task 001 descriptions above as historical. Current behavior and contracts are
in `docs/SYSTEM_LAB.md`; current scope/next task are in `docs/PROJECT_PLAN.md`.
Simulation/session behavior tests now exist. The host exposes authoritative game
commands as well as health; maintain its same-origin JSON validation and private
network access. No permanent scheduler, save format, or new runtime dependency
was selected by implementing the provisional lab mechanics.
