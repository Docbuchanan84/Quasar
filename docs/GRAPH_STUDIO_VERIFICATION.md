# Quasar Graph Studio — Verification, Scale Benchmarks & Setup Guide

**Tracking issues:** [#153](https://github.com/Docbuchanan84/Quasar/issues/153) (V1), [#161](https://github.com/Docbuchanan84/Quasar/issues/161) (V2 multi-board coplanar layers)  
**Date:** 2026-12-13  
**Status:** V1 Milestones 1–5 and V2 multi-board coplanar layers implemented and verified on desktop Chromium, .NET 10 xUnit, and Node unit suites. Physical **iPhone 17 Pro Safari** Home Screen & gesture acceptance remains explicitly pending owner test on the device.

## 1. Launch, PWA Home Screen & Setup

Graph Studio V1 runs inside `Quasar.Server` at `/graph-studio/` (and is linked from **Developer Tools** at `/tools`).

- **Local development:**
  1. `pwsh -NoProfile -File .\scripts\Start-Server.ps1` (loopback `5080`)
  2. `pwsh -NoProfile -File .\scripts\Start-Client.ps1` (loopback `5173`) → open `http://127.0.0.1:5173/graph-studio/`
- **Private hosted preview (Tailscale):**
  - Open `https://<your-tailnet-host>:9443/graph-studio/` in Safari on iPhone.
  - Tap **Share → Add to Home Screen** to install **Graph Studio** as a standalone full-screen web app (`graph-studio-manifest.webmanifest`, custom icon, safe-area insets).
- **Isolated storage:** Authoring drafts, named revisions, and publish jobs persist in `%LOCALAPPDATA%\Quasar\graph-studio\studio.db` (overrideable via `Quasar:GraphStudio:DataRoot` or `QUASAR_GRAPH_STUDIO_DATA`). Campaign saves under `%LOCALAPPDATA%\Quasar\saves` are never modified by Graph Studio edits.

## 2. Security Boundaries & GitHub Publishing

- **Same-origin command protection & format-version write gate:** All mutating `/api/graph-studio/*` `POST` endpoints enforce `Quasar.Server`'s same-origin + `application/json` check and require optimistic concurrency tokens (`expectedRevisionToken` → HTTP `409 Conflict` on stale tabs/devices). Draft saves additionally validate raw-JSON `pack.formatVersion == 2` (`400 Bad Request`, `code: "unsupported-format-version"`), preventing stale V1 clients from overwriting V2 multi-board drafts while still migrating legacy V1 records losslessly on read, import, diff, and restore.
- **Allowlisted repository path:** The GitHub publisher only accepts slugs matching `^[a-z0-9][a-z0-9-]{0,63}$`, writing exclusively to `content/graphs/<slug>.graph.json`. Path traversal, workflow edits, code edits, merges, and deployments are rejected.
- **Branch convention:** `graph-studio/<slug>-r<rev>-<shortSha>` (distinct from `codex/*` and `agy/*`).
- **Credentials:** Optional direct GitHub PR submission reads a server-side repo-scoped token from `QUASAR_GITHUB_TOKEN` (or `Quasar:GraphStudio:GitHubToken`). Tokens are never sent to the browser, written to logs, or stored in exports/Git. When unconfigured, deterministic JSON export, local diffing against `content/graphs/`, and **Apply to Live Test Game** continue working cleanly, and the UI clearly discloses that server-side GitHub credentials are not configured.
- **Fast safe playtesting:** **Apply to Live Test Game** compiles the active project through C# (`TechnologyCatalogGraphBridge.CompileTechnologyCatalog`), verifies all 14 core technology IDs required by `EngineeringDesignCatalog.cs` remain present, and activates the edited catalog in-memory on the host with one-tap **Reset to Built-In**. At host startup, a modified valid `content/graphs/quasar-civilian-tech.graph.json` also loads safely without breaking existing saves.

## 3. Measured Desktop Browser Scale Benchmarks

Measured via `scripts/Test-GraphStudioBrowser.ps1` (`scripts/playwright/graph-studio.js`) on Windows x64 desktop Chromium (Playwright `@playwright/cli@0.1.23`, Babylon.js 9.35.0 with GPU `ThinInstance` node batching, batched `CreateLineSystem` edges with `O(1)` map-indexed classification/anchors, render-on-demand loop, 72-label node DOM cap, and dedicated board title badges):

### V2 Multi-Board Measurements (2026-12-13 — 3 Layers × 3 Coplanar Boards = 9 Boards)

| Fixture | Layers | Boards | Canonical Nodes | Edges | Shortcut Refs | Scene Rebuild (ms) | Last Frame (ms) | Avg Frame (ms) | Rendered Node Labels | Rendered Board Titles |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 100 Nodes | 3 | 9 | 100 | 219 | 6 | 2.3 ms | 0.7 ms | 1.17 ms | 30 | 8 |
| 1,000 Nodes | 3 | 9 | 1,000 | 1,386 | 50 | 9.1 ms | 2.3 ms | 1.27 ms | 72 (capped) | 4 |
| 10,000 Nodes | 3 | 9 | 10,000 | 13,130 | 172 | 34.8 ms | 4.3 ms | 1.68 ms | 72 (capped) | 2 |

### Historical V1 Single-Board-Per-Layer Baseline (2026-12-12 — 5 Layers)

| Fixture | Layers | Canonical Nodes | Edges | Shortcut Refs | Scene Rebuild (ms) | Last Frame (ms) | Avg Frame (ms) | Rendered Labels |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 100 Nodes | 5 | 100 | 185 | 5 | 2.8 ms | 1.7 ms | 1.93 ms | 38 |
| 1,000 Nodes | 5 | 1,000 | 1,405 | 50 | 7.9 ms | 1.8 ms | 2.06 ms | 72 (capped) |
| 10,000 Nodes | 5 | 10,000 | 13,215 | 160 | 30.6 ms | 4.9 ms | 3.26 ms | 72 (capped) |

> **Scope note:** Desktop Chromium measurements do not prove physical iPhone GPU/thermal capacity at 10,000 nodes. Real-device iPhone 17 Pro Safari validation is tracked explicitly below.

## 4. Automated Verification Summary

- **`tests/Quasar.Simulation.Tests/GraphStudioTests.cs` (13 xUnit tests):** Deterministic V2 JSON round-trip, unknown-extension preservation, unsupported `formatVersion` rejection, sparse default metadata stripping & schema-default compilation, undirected edge canonicalization, all 8 property types & malformed regex handling, lossless V1→V2 migration (preserving legacy IDs as `GraphBoard.Id`, collision-safe `elev-*` parent layers, `TargetKind.Layer` → `Board`, legacy scope mapping, byte-for-byte match against migrated fixtures), board-identity edge scope validation independent of Z, 3-category progression cycle rejection (intra-board, same-layer cross-board, cross-layer, reference-mediated) vs. permitted informational cycles, non-blocking coplanar `board-overlap` warnings, safe node/board/layer/schema impact analysis, active-publication blocking of `future-unimplemented` bindings, 14-tech multi-board catalog parity + cross-board prerequisite runtime enforcement, and canonical validation of all 3 committed fixtures under `content/graphs/`.
- **`tests/Quasar.Simulation.Tests/GraphStudioServerTests.cs` (4 xUnit tests):** SQLite persistence across restart, optimistic concurrency `409` protection, strict raw-JSON `formatVersion == 2` draft write guard (`400 unsupported-format-version`), non-destructive V1 historical SQLite read/diff/restore without mutating historical bytes/SHA, semantic vs. layout-only diffing (board reparenting, node moves, format-upgrade annotations, V1 GitHub baseline normalization), safe `TechnologyCatalog.TryApplyValidatedOverride` with multi-board prerequisite enforcement + core-ID protection + reset, and mocked GitHub publisher verification.
- **`src/Quasar.Client/scripts/test-graph-studio.mjs` (5 Node tests):** `graphCoordinates.ts` local↔world round-trip at non-default `spacingScale`, coplanar overlap detection and non-overlapping `packLayerBoardsWithoutOverlap` packing, multi-board scale fixture acyclicity across 100 / 1,000 / 10,000 nodes (3 layers × 3 boards), 3-category progression vs. informational cycle rules, legacy scope validation independent of Z, undirected canonicalization, and overlap-free assisted topological board layout.
- **`scripts/Test-GraphStudioBrowser.ps1` (Chromium E2E + mobile viewport + scale benchmarks):** Verified 14-tech C# parity on startup, switching to the seeded 2-layer / 5-board **Multi-Board Layer Cake Demo**, authoring a sibling board on Layer 1, moving via touch-friendly nudge + resizing + reparenting to Layer 2, adding a node and connecting it across boards via Inspector controls, switching **2D Layer** vs. **2D Board** vs. **3D Stack**, undo/redo, SQLite save + full reload persistence, creating a blank project with custom schema, multi-board (9-board) 100 / 1,000 / 10,000-node rendering measurements, PWA manifest presence, and 390×844 portrait layout (including expanded nested Layer → Board mobile sheet) with `0 px` horizontal overflow and `0` console/page errors.

## 5. Pending Physical iPhone 17 Pro Safari Acceptance Checklist

Record exact iOS / Safari version after testing on the physical phone over Tailscale:

- [ ] Open `/graph-studio/` over Tailscale HTTPS and add to Home Screen (**Share → Add to Home Screen**); confirm standalone launch, dark status bar, and safe-area padding.
- [ ] Orbit/pan/pinch in **3D Stack** view and pan/pinch in both **2D Layer** (multiple coplanar boards) and **2D Board** (single isolated board) views; verify tap vs. drag selection accuracy across sibling boards.
- [ ] Create a coplanar sibling board, nudge/resize/reparent it, add nodes, and connect edges across sibling boards and layers using tap-only controls (Inspector or cross-board tap-connect banner — no drag required); confirm autosave persists across app background/reopen.
- [ ] Trigger a coplanar board overlap warning, run **Resolve Overlaps**, and test safe Board/Layer delete and duplicate confirmation modals.
- [ ] Tap **Apply to Live Test Game**, open Quasar's Engineering/Research view, and confirm edited tech names/costs/summaries and cross-board prerequisites appear cleanly.
- [ ] Confirm acceptable thermal/responsiveness behavior on desktop-sized and representative multi-board graphs on physical iPhone hardware.
