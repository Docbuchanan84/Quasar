# Quasar Graph Studio V1 — Architecture & Contracts

**Tracking issue:** [#153](https://github.com/Docbuchanan84/Quasar/issues/153)  
**Status:** Milestone 1 (architecture, contracts, C# model/validator, and 14-tech parity bridge) implemented; Milestones 2–5 planned in sequential reviewable PRs.

## 1. Purpose and Scope

**Quasar Graph Studio V1** is a standalone browser-based authoring tool for designing, editing, validating, versioning, and publishing simulation-informative multilayer graphs from desktop or iPhone without writing code.

- **Owner-confirmed direction:** adaptable user-editable schemas (no frozen taxonomy); topic-based 2D progression planes stacked in genuine 3D ("layer cake"); typed local and cross-layer relationships; single authoritative home layer per canonical node with shortcut references elsewhere; deterministic portable JSON; explicit GitHub Pull Request publishing with passing `verify` CI and no auto-merge or auto-deploy.
- **Explicitly out of scope for V1:** redesigning the research simulation, arbitrary user scripting, a global mod loader/marketplace, new rendering frameworks, live campaign save editing, AI-generated content, or real-time multiplayer editing.

## 2. Hosting & Process Isolation (Owner-Approved)

### Evaluation of ChatGPT Sites vs. In-Host Quasar.Server
Issue #153 asked to evaluate **ChatGPT Sites** before committing to a host. ChatGPT Sites runs on an edge serverless JS/D1 runtime managed through OpenAI's conversational deployment flow—meaning it cannot execute Quasar's `.NET 10` C# validation library directly, adds a separate platform/quota dependency, and would require a second URL alongside the owner's private Tailscale Quasar preview.

Following owner review, **Graph Studio V1 is hosted directly inside `Quasar.Server`** at `/graph-studio/` (with a decoupled link from `DeveloperToolsView.tsx`) so desktop and iPhone Tailscale play share one URL, while remaining **strictly isolated from gameplay state**:

- **Isolated persistence:** Graph Studio drafts, named revisions, and publish jobs live in their own SQLite database under `%LOCALAPPDATA%\Quasar\graph-studio\studio.db`, completely separate from `SqliteCampaignStore`, `LabSession`, and `UniverseSession`.
- **Isolated API surface:** All authoring requests use `/api/graph-studio/*`, inheriting `Quasar.Server`'s same-origin JSON `POST` guard plus optimistic concurrency revision tokens (`409 Conflict` on stale writes).
- **Zero runtime dependency:** The game runtime never depends on Graph Studio being open or online. Accepted content lives in Git under `content/graphs/*.graph.json`.

## 3. Unified 3D & 2D Rendering Strategy

Graph Studio reuses Quasar's approved frontend stack (`@babylonjs/core` 9.35.0, React 19, TypeScript, Vite multi-page entry at `/graph-studio/`):

- **Babylon.js for both 3D Stack and Isolated 2D Top-Down views:** One Babylon scene owns layer planes, nodes, references, edges, picking, and screen-space DOM labels. Switching to isolated 2D switches the camera to top-down `ORTHOGRAPHIC_CAMERA` on the target layer plane, avoiding dual-renderer drift.
- **Mobile & scale discipline:** Reuses `MapGesture` and `spaceCamera` patterns, runs a **render-on-demand** loop (idle when untouched to preserve iPhone battery/thermals), batches large graphs with `ThinInstance` and grouped line meshes, and caps projected DOM labels. A clean `GraphViewport` interface keeps PixiJS available as a drop-in 2D fallback if physical iPhone testing ever requires it.
- **Touch-first editing:** Every critical action (selecting, creating edges between source and target, placing shortcut references, moving nodes, editing properties) has an explicit tap/form flow—never drag-only or hover-only.

## 4. Data Model, Identity & Four-Layer Separation

Implemented in `src/Quasar.Simulation/Graphs/GraphStudioModels.cs` and `GraphStudioCodec.cs`:

| Section | Responsibility | Simulation Consumes? |
| --- | --- | --- |
| `pack` | `formatVersion` (currently `1`, independent of `contentRevision`), `projectId`, collision-safe `namespace`, `packVersion`, optional `dependencies`, `tombstonedIds` | Header/version check only |
| `schema` | User-editable `nodeTypes`, `edgeTypes`, `propertyDefinitions` (all 8 types: `text`, `integer`, `decimal`, `boolean`, `enum`, `reference`, `range`, `list`), constraints, and `behaviorBinding` | Validated bindings only |
| `graphs[]` | Authoritative semantic & descriptive entities: `layers`, canonical `nodes` (exactly one `homeLayerId`), canonical `edges` (always canonical node IDs; undirected endpoints canonicalized lexicographically) | Yes (narrow compiled view) |
| `presentation` | Layer stack positions/dimensions/colors/opacity/visibility/lock, coplanar node `x`/`y` (`z` derived from home layer), shortcut `references[]`, optional `edgeAnchors`, `savedViews` | No |
| `extensions` | Preserves unknown namespaced extension blocks intact on round-trip | Ignored unless supported |

### Canonical Identity & Reference Rules
- IDs remain stable across renames and reorders; deleted IDs recorded in `tombstonedIds` cannot be reused for different objects.
- A node has **exactly one** `homeLayerId`. Shortcut placements (`GraphNodeReference`) display that node on other layers with independent `x`/`y` and visual style overrides only—never duplicating the node or its unlocks.
- Edges attached visually through a shortcut reference store canonical `SourceNodeId` / `TargetNodeId` in `GraphEdge` and optionally record the visual shortcut occurrence in `Presentation.EdgeAnchors`.
- Local vs. cross-layer edge status is derived from endpoint home layers (`GraphStudioValidator.IsCrossLayerEdge`), never stored as duplicate mutable truth.
- Metadata stores sparse overrides only: canonical serialization strips entries equal to the schema property's `defaultValue`.

## 5. Validation, Safe Changes & Behavior Bindings

Implemented in `src/Quasar.Simulation/Graphs/GraphStudioValidator.cs`:

- **Errors vs. Warnings:** Drafts may contain warnings or work-in-progress errors while authoring, but publication to active simulation content requires zero errors.
- **Progression DAG Acyclicity:** Directed DFS cycle detection runs across the **full canonical graph** over all edges whose edge type has `participatesInProgression == true`, automatically rejecting local, cross-layer, and reference-mediated progression cycles while allowing configured informational cycles (`allowCycles == true`, `participatesInProgression == false`).
- **Behavior Bindings:**
  - `informational`: descriptive/editorial only; never activates C# behavior.
  - `supported-csharp`: must reference a known C# binding key (`tech.civilian-node`, `tech.prerequisite`).
  - `future-unimplemented`: editable and exportable in drafts with a `future-binding-review` warning, and **blocked** from active simulation publication (`forActiveSimulationPublication: true`) until C# implements the binding.
- **Impact Analysis:** `AnalyzeNodeDeletion`, `AnalyzeLayerDeletion`, and `AnalyzeSchemaElementImpact` compute affected edges, references, metadata pointers, and schema consumers before destructive operations.

## 6. Quasar Technology Catalog Integration & GitHub Publishing

- **14-Node Technology Parity (`TechnologyCatalogGraphBridge.cs`):**
  - `content/graphs/quasar-civilian-tech.graph.json` faithfully represents all 14 existing technologies in `TechnologyCatalog`, preserving every `TechId`, starter flag, research point cost, summary, unlock list, and prerequisite edge, with `Tier` preserved as data and planar column layout.
  - `content/graphs/sample-multilayer-propulsion.graph.json` is a separate, clearly marked 3-layer sample demonstrating stacked topic planes, shortcut references, typed cross-layer edges, and all 8 property types.
  - `TechnologyCatalogGraphBridge.CompileTechnologyCatalog` proves 100% behavioral parity with `TechnologyCatalog` without altering existing live campaign saves or `EngineeringDesignCatalog.cs` constants.
- **GitHub Publishing Security Boundaries (Milestone 4):**
  - **Allowlisted paths only:** Publisher may only write canonical JSON under `content/graphs/<slug>.graph.json`. It cannot edit code, workflows, or arbitrary repository files.
  - **Dedicated branch convention:** `graph-studio/<slug>` (distinct from `codex/*` and `agy/*`).
  - **Credentials & Review:** Server-side scoped GitHub credentials stored strictly outside the repo and frontend (never in logs or exports). Every submission validates in C#, previews a diff, opens a PR triggering `verify` CI, and never merges or deploys automatically.

## 7. Delivery Milestones

1. **M1 (`agy/graph-studio-m1-contracts`):** Architecture doc, C# graph model, deterministic JSON codec, validator, impact analyzer, 14-tech parity bridge, committed fixtures, and xUnit tests. *(This milestone)*
2. **M2 (`agy/graph-studio-m2-vertical-slice`):** Isolated SQLite store + `/api/graph-studio/*` endpoints, standalone `/graph-studio/` Vite app, unified Babylon.js 3D/2D viewport, 2+ editable layers, references, local/cross-layer edges, contextual inspector, live schema edits, and save/reload.
3. **M3 (`agy/graph-studio-m3-authoring`):** Full Layer Navigator, full Schema Designer (all 8 property types + safe migration), undo/redo, multi-select/bulk edit, copy/paste, assisted layout, saved views, searchable table view, named revisions/diff/restore, and mobile collapsible ergonomics.
4. **M4 (`agy/graph-studio-m4-publishing`):** Export/import UI, 14-tech & sample loaders, live diff against `main`, server-side GitHub PR publisher with conflict/retry/CI status, and safe opt-in loading of accepted tech graphs for playtesting.
5. **M5 (`agy/graph-studio-m5-verification`):** 100 / 1,000 / 10,000-node scale benchmarks, ThinInstance/label optimizations, Playwright desktop/mobile browser test suite, accessibility/touch checks, and physical iPhone 17 Pro Safari owner acceptance checklist.
