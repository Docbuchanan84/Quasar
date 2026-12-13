# Quasar Graph Studio — Architecture & Contracts

**Tracking issues:** [#153](https://github.com/Docbuchanan84/Quasar/issues/153) (V1 baseline), [#161](https://github.com/Docbuchanan84/Quasar/issues/161) (V2 multi-board coplanar layers & three-level categorization)  
**Status:** V1 Milestones 1–5 and V2 multi-board coplanar layers implemented and verified on desktop Chromium, .NET 10 xUnit, and Node unit suites (physical iPhone 17 Pro Safari owner acceptance pending).

## 1. Purpose and Scope

**Quasar Graph Studio V1** is a standalone browser-based authoring tool for designing, editing, validating, versioning, and publishing simulation-informative multilayer graphs from desktop or iPhone without writing code.

- **Owner-confirmed direction:** adaptable user-editable schemas (no frozen taxonomy); **three-level hierarchy** (**Layers** at 3D Z elevations → **Coplanar Boards** arranged side-by-side or ahead/behind on each layer → **Nodes / Shortcut References** inside each board); typed intra-board, same-layer cross-board, and cross-layer relationships; single authoritative home board per canonical node with shortcut references elsewhere; deterministic portable JSON (`formatVersion: 2` with lossless `formatVersion: 1` migration); explicit GitHub Pull Request publishing with passing `verify` CI and no auto-merge or auto-deploy.
- **Explicitly out of scope for V1:** redesigning the research simulation, arbitrary user scripting, a global mod loader/marketplace, new rendering frameworks, live campaign save editing, AI-generated content, or real-time multiplayer editing.

## 2. Hosting & Process Isolation (Owner-Approved)

### Evaluation of ChatGPT Sites vs. In-Host Quasar.Server
Issue #153 asked to evaluate **ChatGPT Sites** before committing to a host. ChatGPT Sites runs on an edge serverless JS/D1 runtime managed through OpenAI's conversational deployment flow—meaning it cannot execute Quasar's `.NET 10` C# validation library directly, adds a separate platform/quota dependency, and would require a second URL alongside the owner's private Tailscale Quasar preview.

Following owner review, **Graph Studio V1 is hosted directly inside `Quasar.Server`** at `/graph-studio/` (with a decoupled link from `DeveloperToolsView.tsx`) so desktop and iPhone Tailscale play share one URL, while remaining **strictly isolated from gameplay state**:

- **Isolated persistence:** Graph Studio drafts, named revisions, and publish jobs live in their own SQLite database under `%LOCALAPPDATA%\Quasar\graph-studio\studio.db`, completely separate from `SqliteCampaignStore`, `LabSession`, and `UniverseSession`.
- **Isolated API surface:** All authoring requests use `/api/graph-studio/*`, inheriting `Quasar.Server`'s same-origin JSON `POST` guard, optimistic concurrency revision tokens (`409 Conflict` on stale writes), and a strict raw-JSON `formatVersion == 2` write gate (`400 Bad Request`, `code: "unsupported-format-version"`) so stale V1 browser sessions cannot silently strip V2 board fields.
- **Zero runtime dependency:** The game runtime never depends on Graph Studio being open or online. Accepted content lives in Git under `content/graphs/*.graph.json`.

## 3. Unified 3D & 2D Rendering Strategy

Graph Studio reuses Quasar's approved frontend stack (`@babylonjs/core` 9.35.0, React 19, TypeScript, Vite multi-page entry at `/graph-studio/`):

- **Babylon.js for 3D Stack, 2D Layer, and 2D Board views:** One Babylon scene owns coplanar board rectangles, nodes, references, edges, picking, board title badges, and screen-space DOM labels. Switching to **2D Layer** isolates all coplanar boards sharing a Z elevation in top-down `ORTHOGRAPHIC_CAMERA`; switching to **2D Board** focuses a single board's local rectangle while keeping ghosted directional portal stubs for connections to hidden boards.
- **Centralized planar coordinate math (`graphCoordinates.ts`):** All world/local transforms, bounding boxes, aspect-ratio-aware orthographic framing, and coplanar overlap detection/packing flow through one module. Uniform planar `spacingScale` scales both board origins (`originX`/`originY`) and local node/reference offsets (`worldX = (originX + localX) * scale`), preserving visual sibling-board gaps at every spacing scale.
- **Mobile & scale discipline:** Reuses `MapGesture` and `spaceCamera` patterns, runs a **render-on-demand** loop (idle when untouched to preserve iPhone battery/thermals), batches large graphs with `ThinInstance` and grouped line meshes (`O(1)` map-indexed edge classification and anchor lookup), caps projected node DOM labels at 72 while reserving dedicated board title badges, and keeps PixiJS available as a drop-in 2D fallback if physical iPhone testing ever requires it.
- **Touch-first editing:** Every critical action (selecting, creating/nudging/resizing/reparenting boards, placing nodes, connecting edges across sibling boards or layers via explicit Inspector controls or a persistent tap-connect banner, placing shortcut references, and editing properties) has an explicit tap/form flow—never drag-only or hover-only.

## 4. Data Model, Identity & Four-Layer Separation

Implemented in `src/Quasar.Simulation/Graphs/GraphStudioModels.cs` and `GraphStudioCodec.cs`:

| Section | Responsibility | Simulation Consumes? |
| --- | --- | --- |
| `pack` | `formatVersion` (currently `2`, supporting lossless read migration from `1`, independent of `contentRevision`), `projectId`, collision-safe `namespace`, `packVersion`, optional `dependencies`, `tombstonedIds` | Header/version check only |
| `schema` | User-editable `nodeTypes`, `edgeTypes` (`same-board-only`, `cross-board-only`, `both`), `propertyDefinitions` (all 8 types: `text`, `integer`, `decimal`, `boolean`, `enum`, `reference`, `range`, `list`, targeting `node`, `edge`, `board`, `layer`, or `graph`), constraints, and `behaviorBinding` | Validated bindings only |
| `graphs[]` | Authoritative semantic & descriptive entities: `layers` (Z-elevation containers), `boards` (each belonging to exactly one `layerId`), canonical `nodes` (each belonging to exactly one `homeBoardId`), canonical `edges` (always canonical node IDs; undirected endpoints canonicalized lexicographically) | Yes (narrow compiled view) |
| `presentation` | `layers` (sole owner of `stackIndex`, `stackZ`, `visible`, `locked`), `boards` (`originX`, `originY`, `width`, `height`, `color`, `opacity`, `visible`, `locked`, `order`), board-local `nodes` (`x`/`y`), shortcut `references[]` (`hostBoardId`, `x`/`y`), optional `edgeAnchors`, `savedViews` (with `isolatedLayerId`, `isolatedBoardId`, `hiddenLayerIds`, `hiddenBoardIds`) | No |
| `extensions` | Preserves unknown namespaced extension blocks intact on round-trip | Ignored unless supported |

### Canonical Identity, Multi-Board & V1→V2 Migration Rules
- IDs remain stable across renames, board reparenting, and reorders; deleted IDs recorded in `tombstonedIds` cannot be reused for different objects.
- **Single source of truth for elevation:** `GraphLayerPresentation` is the sole owner of `StackIndex` and `StackZ`. Boards inherit Z from their parent layer and store only planar geometry (`OriginX`, `OriginY`, `Width`, `Height`) in `GraphBoardPresentation`.
- A canonical node has **exactly one** `homeBoardId`. Shortcut placements (`GraphNodeReference`) display that node on other boards (`hostBoardId`, either a sibling board on the same layer or a board on another layer) with independent local `x`/`y` and visual style overrides only—never duplicating the node or its unlocks.
- Edges attached visually through a shortcut reference store canonical `SourceNodeId` / `TargetNodeId` in `GraphEdge` and optionally record the visual shortcut occurrence in `Presentation.EdgeAnchors`.
- **Board-identity edge classification & scopes:** `GraphStudioValidator.ClassifyEdgeLocation` derives `intra-board`, `same-layer-cross-board`, or `cross-layer` strictly from endpoint `homeBoardId` and parent `layerId`—independent of Z coordinates. Edge scope rules (`same-board-only`, `cross-board-only`, `both`) evaluate board identity rather than elevation differences.
- **Deterministic lossless V1→V2 migration:** `GraphStudioCodec.Deserialize` accepts both `formatVersion: 1` and `formatVersion: 2` (rejecting unsupported versions). Each legacy V1 layer rectangle preserves its exact ID as a V2 `GraphBoard.Id` while its parent `GraphLayer.Id` is derived collision-safely (`elev-<id>`), preserving `homeBoardId`/`hostBoardId`, reference metadata, saved-view isolation, and migrating V1 `TargetKind.Layer` properties → `Board`, `local-only` → `same-board-only`, and `cross-layer-only` → `cross-board-only`. Historical SQLite V1 revision blobs remain immutable on disk and migrate in memory when read, diffed, or non-destructively restored.
- Metadata stores sparse overrides only: canonical serialization strips entries equal to the schema property's `defaultValue`.

## 5. Validation, Safe Changes & Behavior Bindings

Implemented in `src/Quasar.Simulation/Graphs/GraphStudioValidator.cs`:

- **Errors vs. Warnings:** Drafts may contain warnings (such as non-blocking `board-overlap` warnings when two coplanar boards on the same layer intersect) or work-in-progress errors while authoring, but publication to active simulation content requires zero errors.
- **Progression DAG Acyclicity:** Directed DFS cycle detection runs across the **full canonical graph** over all edges whose edge type has `participatesInProgression == true`, automatically rejecting intra-board, same-layer cross-board, cross-layer, and reference-mediated progression cycles while allowing configured informational cycles (`allowCycles == true`, `participatesInProgression == false`).
- **Behavior Bindings:**
  - `informational`: descriptive/editorial only; never activates C# behavior.
  - `supported-csharp`: must reference a known C# binding key (`tech.civilian-node`, `tech.prerequisite`).
  - `future-unimplemented`: editable and exportable in drafts with a `future-binding-review` warning, and **blocked** from active simulation publication (`forActiveSimulationPublication: true`) until C# implements the binding.
- **Impact Analysis:** `AnalyzeNodeDeletion`, `AnalyzeBoardDeletion`, `AnalyzeLayerDeletion`, and `AnalyzeSchemaElementImpact` compute affected boards, nodes, edges, references, metadata pointers, and schema consumers before destructive operations. Duplicating a board or layer requires explicit confirmation before copying canonical semantic nodes.

## 6. Quasar Technology Catalog Integration & GitHub Publishing

- **14-Node Technology Parity & Committed V2 Fixtures (`TechnologyCatalogGraphBridge.cs`):**
  - `content/graphs/quasar-civilian-tech.graph.json` faithfully represents all 14 existing technologies in `TechnologyCatalog` in canonical V2 format (byte-for-byte identical to V1→V2 migration), preserving every `TechId`, starter flag, research point cost, summary, unlock list, and prerequisite edge, with `Tier` preserved as data and planar column layout.
  - `content/graphs/sample-multilayer-propulsion.graph.json` preserves the 3-layer propulsion sample in canonical V2 format (byte-for-byte identical to V1→V2 migration).
  - `content/graphs/sample-multiboard-layer-cake.graph.json` is a dedicated multi-board demonstration fixture with **2 elevation layers and 5 non-overlapping boards** (3 coplanar boards on Layer 1 arranged both side-by-side and ahead/behind; 2 coplanar boards on Layer 2), showcasing branching local paths, sibling-board and cross-elevation `requires`, `cross-board-only` `enables`, shortcut references with anchors, an allowed reciprocal informational cycle, and 3 saved views.
  - `TechnologyCatalogGraphBridge.CompileTechnologyCatalog` remains strictly presentation-independent: reorganizing technologies across layers and boards never changes prerequisite satisfaction or research progression semantics.
- **GitHub Publishing & Semantic Diffing:**
  - **Allowlisted paths only:** Publisher may only write canonical JSON under `content/graphs/<slug>.graph.json`. It cannot edit code, workflows, or arbitrary repository files.
  - **Dedicated branch convention:** `graph-studio/<slug>` (distinct from `codex/*` and `agy/*`).
  - **Semantic vs. layout-only diffs:** Revision and GitHub preview diffs normalize V1 baselines through the V2 migrator so format upgrades are clearly surfaced (`fromFormatVersion` → `toFormatVersion`) without noisy false node/edge churn, and distinguish semantic edits (added/removed/modified/reparented boards, moved nodes, edges, schema) from pure layout/presentation edits (`isLayoutOnly`).
  - **Credentials & Review:** Server-side scoped GitHub credentials stored strictly outside the repo and frontend (never in logs or exports). Every submission validates in C#, previews a diff, opens a PR triggering `verify` CI, and never merges or deploys automatically.

## 7. Delivery Milestones

1. **M1 (`agy/graph-studio-m1-contracts`):** Architecture doc, C# graph model, deterministic JSON codec, validator, impact analyzer, 14-tech parity bridge, committed fixtures, and xUnit tests. *(Complete)*
2. **M2 (`agy/graph-studio-m2-vertical-slice`):** Isolated SQLite store + `/api/graph-studio/*` endpoints, standalone `/graph-studio/` Vite app, unified Babylon.js 3D/2D viewport, 2+ editable layers, references, local/cross-layer edges, contextual inspector, live schema edits, and save/reload. *(Complete)*
3. **M3 (`agy/graph-studio-m3-authoring`):** Full Layer Navigator, full Schema Designer (all 8 property types + safe migration), undo/redo, multi-select/bulk edit, copy/paste, assisted layout, saved views, searchable table view, named revisions/diff/restore, and mobile collapsible ergonomics. *(Complete)*
4. **M4 (`agy/graph-studio-m4-publishing`):** Export/import UI, 14-tech & sample loaders, live diff against `main`, server-side GitHub PR publisher with conflict/retry/CI status, and safe opt-in loading of accepted tech graphs for playtesting. *(Complete)*
5. **M5 (`agy/graph-studio-m5-verification`):** 100 / 1,000 / 10,000-node scale benchmarks, ThinInstance/label optimizations, Playwright desktop/mobile browser test suite, accessibility/touch checks, and physical iPhone 17 Pro Safari owner acceptance checklist. *(Complete on desktop/CI; physical iPhone pending)*
6. **V2 Multi-Board Coplanar Layers (`agy/graph-studio-multiboard`, #161):** `formatVersion: 2`, explicit `Layer -> Board -> Node` hierarchy, deterministic V1→V2 migration, strict V2 draft API gate, centralized `graphCoordinates.ts`, 2D Layer vs. 2D Board isolation, overlap warnings & pack solver, safe board/layer delete/duplicate flows, semantic/layout-only diffing, `sample-multiboard-layer-cake.graph.json` fixture, and multi-board scale benchmarks. *(Complete on desktop/CI; physical iPhone pending)*
