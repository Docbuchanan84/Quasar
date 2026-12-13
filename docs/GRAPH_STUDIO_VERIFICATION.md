# Quasar Graph Studio V1 — Verification, Scale Benchmarks & Setup Guide

**Tracking issue:** [#153](https://github.com/Docbuchanan84/Quasar/issues/153)  
**Date:** 2026-12-12  
**Status:** Milestones 1–5 implemented and verified on desktop Chromium, .NET 10 xUnit, and Node unit suites. Physical **iPhone 17 Pro Safari** Home Screen & gesture acceptance remains explicitly pending owner test on the device.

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

- **Same-origin command protection:** All mutating `/api/graph-studio/*` `POST` endpoints enforce `Quasar.Server`'s same-origin + `application/json` check and require optimistic concurrency tokens (`expectedRevisionToken` → HTTP `409 Conflict` on stale tabs/devices).
- **Allowlisted repository path:** The GitHub publisher only accepts slugs matching `^[a-z0-9][a-z0-9-]{0,63}$`, writing exclusively to `content/graphs/<slug>.graph.json`. Path traversal, workflow edits, code edits, merges, and deployments are rejected.
- **Branch convention:** `graph-studio/<slug>-r<rev>-<shortSha>` (distinct from `codex/*` and `agy/*`).
- **Credentials:** Optional direct GitHub PR submission reads a server-side repo-scoped token from `QUASAR_GITHUB_TOKEN` (or `Quasar:GraphStudio:GitHubToken`). Tokens are never sent to the browser, written to logs, or stored in exports/Git. When unconfigured, deterministic JSON export, local diffing against `content/graphs/`, and **Apply to Live Test Game** continue working cleanly, and the UI clearly discloses that server-side GitHub credentials are not configured.
- **Fast safe playtesting:** **Apply to Live Test Game** compiles the active project through C# (`TechnologyCatalogGraphBridge.CompileTechnologyCatalog`), verifies all 14 core technology IDs required by `EngineeringDesignCatalog.cs` remain present, and activates the edited catalog in-memory on the host with one-tap **Reset to Built-In**. At host startup, a modified valid `content/graphs/quasar-civilian-tech.graph.json` also loads safely without breaking existing saves.

## 3. Measured Desktop Browser Scale Benchmarks

Measured via `scripts/Test-GraphStudioBrowser.ps1` (`scripts/playwright/graph-studio.js`) on Windows x64 desktop Chromium (Playwright `@playwright/cli@0.1.23`, Babylon.js 9.35.0 with GPU `ThinInstance` node batching, batched `CreateLineSystem` edges, render-on-demand loop, and 72-label DOM cap):

| Fixture | Layers | Canonical Nodes | Edges | Shortcut Refs | Scene Rebuild (ms) | Last Frame (ms) | Avg Frame (ms) | Rendered Labels |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 100 Nodes | 5 | 100 | 185 | 5 | 2.8 ms | 1.7 ms | 1.93 ms | 38 |
| 1,000 Nodes | 5 | 1,000 | 1,405 | 50 | 7.9 ms | 1.8 ms | 2.06 ms | 72 (capped) |
| 10,000 Nodes | 5 | 10,000 | 13,215 | 160 | 30.6 ms | 4.9 ms | 3.26 ms | 72 (capped) |

> **Scope note:** Desktop Chromium measurements do not prove physical iPhone GPU/thermal capacity at 10,000 nodes. Real-device iPhone 17 Pro Safari validation is tracked explicitly below.

## 4. Automated Verification Summary

- **`tests/Quasar.Simulation.Tests/GraphStudioTests.cs` (10 xUnit tests):** Deterministic JSON round-trip, unknown-extension preservation, unsupported `formatVersion` rejection, sparse default metadata stripping & schema-default compilation, undirected edge canonicalization, all 8 property types & malformed regex handling, cross-layer/reference progression cycle rejection, permitted informational cycles, prerequisite-binding DAG enforcement, safe deletion/schema impact analysis, active-publication blocking of `future-unimplemented` bindings, 14-tech behavioral parity, and canonical validation of committed fixtures under `content/graphs/`.
- **`tests/Quasar.Simulation.Tests/GraphStudioServerTests.cs` (3 xUnit tests):** SQLite persistence across restart, optimistic concurrency `409` protection, named revision diff & non-destructive restore with auto-backup, safe `TechnologyCatalog.TryApplyValidatedOverride` + core-ID protection + reset, and mocked GitHub publisher verification (path allowlist, `graph-studio/*` branch, stale-base conflict, idempotent retry without duplicate PRs, auth failure, and `verify` CI status polling).
- **`src/Quasar.Client/scripts/test-graph-studio.mjs` (3 Node tests):** Scale fixture acyclicity across 100 / 1,000 / 10,000 nodes, cross-layer progression vs. informational cycle rules, undirected canonicalization, and overlap-free assisted topological layout.
- **`scripts/Test-GraphStudioBrowser.ps1` (Chromium E2E + mobile viewport + scale benchmarks):** Verified 14-tech C# parity on startup, creating a blank project with 3 topic layers, defining custom node/edge/property types in the Schema UI, creating nodes, switching 3D Stack ↔ 2D Layer, undo/redo, SQLite save + full reload persistence, 100 / 1,000 / 10,000-node rendering measurements, PWA manifest presence, and 390×844 portrait layout with `0 px` horizontal overflow and `0` console/page errors.

## 5. Pending Physical iPhone 17 Pro Safari Acceptance Checklist

Record exact iOS / Safari version after testing on the physical phone over Tailscale:

- [ ] Open `/graph-studio/` over Tailscale HTTPS and add to Home Screen (**Share → Add to Home Screen**); confirm standalone launch, dark status bar, and safe-area padding.
- [ ] Orbit/pan/pinch in 3D Stack view and pan/pinch in isolated 2D Layer view; verify tap vs. drag selection accuracy.
- [ ] Create a layer, add/connect nodes using tap-only controls (no drag required), edit properties, and confirm autosave persists across app background/reopen.
- [ ] Tap **Apply to Live Test Game**, open Quasar's Engineering/Research view, and confirm edited tech names/costs/summaries appear cleanly.
- [ ] Confirm acceptable thermal/responsiveness behavior on desktop-sized and representative larger graphs on physical iPhone hardware.
