# Seeded campaign persistence and bounded materialization (Phase I)

Issue [#82](https://github.com/Docbuchanan84/Quasar/issues/82) extends Phase D's
multi-system clock and `SqliteCampaignStore` to save and restore seeded
multi-system campaigns with bounded materialization, dynamic context
activation/deactivation, explicit generator pin verification, verified backup
and rollback, and strict isolation from legacy v1–v14 Sol campaigns.

## Architecture

- **Dynamic context lifecycle & heap-indexed scheduler (`MultiSystemCampaign`):**
  - Supports `ActivateContext` and `DeactivateContext` (spacecraft-free dormant
    systems can be removed cleanly from memory and active scheduling).
  - Replaces repeated full scans of active contexts with a `PriorityQueue`
    min-heap keyed by each context's next boundary tick, re-probing only the
    contexts that commit at each boundary while preserving exact canonical
    same-tick event resolution (`CampaignEventChain`).
- **Sparse seeded persistence (`SeededCampaign` & `SeededCampaignCheckpoint`):**
  - Persists `UniverseManifest` (seed, region, pinned stage versions), shared
    clock tick, interruption mode, sparse `ActiveContexts` (`SeededContextDelta`
    carrying `SystemId`, `SectorAddress`, `ElapsedTicks`, and mutable
    `SpacecraftState` only — **0 bytes** for dormant systems and **0 generated
    `CelestialBodyState` rows**), committed `Events`, and sparse
    `CivilizationKnowledgeState`.
  - Detached restore (`SeededCampaign.Restore`) validates format version and
    all required stage pins (`UniverseGeneratorPins`) before constructing a new
    `SeededCampaign`, materializing ONLY active contexts via $O(1)$
    `SectorAddress` lookup (zero dormant catalogues built).
  - Read-only `InspectSystem` / `InspectBodyGeography` use a bounded LRU cache
    and never activate simulation contexts or bloat saves.
- **SQLite integration (`SqliteCampaignStore.Seeded.cs`):**
  - Stores seeded checkpoints under dedicated storage format band
    `state_format = 1001` (`1000 + SeededCampaignCheckpoint.FormatVersion`),
    leaving SQLite schema `user_version = 2` and legacy single-system v1–v14
    campaigns completely untouched.
  - Enforces strict campaign-kind isolation (no silent mixing or live migration
    between legacy Sol and seeded campaigns), explicit old-reader rejection,
    CAS (`expectedHead`), SHA-256 verification, and verified standalone backup
    and rollback (`CreateBackup` / `RestoreBackup`).
