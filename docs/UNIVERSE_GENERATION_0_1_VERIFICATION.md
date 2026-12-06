# Universe Generation 0.1 verification report (Phase K)

**Scope:** This is the recorded Phase K benchmark and verification report, not a fresh benchmark of PR #116. Later merged changes introduce the unified game interface and seeded vessel operations; current physical iPhone acceptance and hosted-revision verification remain open. See [project plan](PROJECT_PLAN.md) and [development log](DEVLOG.md).

Issue [#85](https://github.com/Docbuchanan84/Quasar/issues/85) verifies
determinism, 10 / 100 / 1,000 / 10,000 system scale behavior, scientific
invariants, Sol legacy compatibility, backup/rollback recovery, and milestone
readiness for umbrella issue [#69](https://github.com/Docbuchanan84/Quasar/issues/69).

## Environment and reproduction

- **Workstation:** Windows NT `10.0.26320.0`, 12 logical cores
- **Runtime / SDK:** `.NET 10.0.14` / SDK `10.0.403`, Node `v24.13.0`, npm `11.14.1`
- **Reproducible commands:**

```powershell
pwsh -NoProfile -File .\scripts\Setup.ps1
pwsh -NoProfile -File .\scripts\Verify.ps1
. .\scripts\Use-DevEnvironment.ps1
dotnet run -c Release --file scripts/Benchmark-UniverseScale.cs
dotnet run -c Release --file scripts/Benchmark-PlanetaryBackbone.cs
dotnet run -c Release --file scripts/Benchmark-GalacticSectors.cs
```

## 10 / 100 / 1,000 / 10,000 scale workload results

Measured with `scripts/Benchmark-UniverseScale.cs` (Release build, seed
`0123456789abcdef0123456789abcdef`, 30-day advance = `2,592,000 s`):

### 1. Manifest-only save & dormant 30-day advance (dormant growth control)

| Potential systems tier | Save bytes | Save (ms) | Restore (ms) | 30-day advance (ms) | Context probes | Context commits | Catalogues materialized |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 10 | 796 B | 0.187 | 0.218 | 0.015 | 0 | 0 | 0 |
| 100 | 798 B | 0.070 | 0.090 | 0.001 | 0 | 0 | 0 |
| 1,000 | 797 B | 0.034 | 0.050 | 0.001 | 0 | 0 | 0 |
| 10,000 | 798 B | 0.024 | 0.043 | 0.001 | 0 | 0 | 0 |

Structural guarantee verified: manifest-only save size is flat (`~800 B`) with
**zero** dormant catalogue rows, **zero** dormant probes, and **zero**
materialized catalogues across 10 → 10,000 systems.

### 2. Fixed 2-active-system control (Sol + 1 generated, 20 ships total)

| Potential systems tier | 30-day advance (ms) | Advance alloc (KiB) | Probes | Commits | Save bytes | Save (ms) | Restore (ms) | Restored catalogues |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 10 (cold) | 2.016 | 0.0 | 2 | 0 | 6,750 B | 7.544 | 6.579 | 2 |
| 100 | 0.012 | 0.0 | 2 | 0 | 6,756 B | 0.156 | 0.728 | 2 |
| 1,000 | 0.006 | 0.0 | 2 | 0 | 6,732 B | 0.136 | 0.550 | 2 |
| 10,000 | 0.006 | 0.0 | 2 | 0 | 6,739 B | 0.126 | 0.823 | 2 |

Structural guarantee verified: increasing dormant scope 1,000× from 10 to
10,000 adds zero dormant context probes, zero dormant body builds on restore,
and flat sparse save size (`~6.7 KiB`).

### 3. Active-growth workload (2 / 10 / 50 / 100 active systems × 10–20 ships)

| Tier | Active systems | Active ships | 30-day advance (ms) | Advance alloc (KiB) | Probes | Save size (KiB) | Save (ms) | Restore (ms) |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 10 | 2 | 20 | 0.004 | 0.0 | 2 | 6.6 | 0.106 | 0.439 |
| 100 | 10 | 100 | 0.010 | 0.0 | 10 | 32.6 | 2.066 | 2.291 |
| 1,000 | 50 | 1,000 | 0.064 | 8.0 | 50 | 317.9 | 2.893 | 24.637 |
| 10,000 | 100 | 2,000 | 0.103 | 16.0 | 100 | 636.8 | 4.698 | 43.184 |

### 4. Cache-pressure switching & planetary tile latency

- **Catalogue LRU stress (`maxCachedCatalogues = 32`, 80 systems swept forward & reversed):** `12.32 ms` sweep, resident count capped at `32`, `evictionParity = True` (bit-for-bit identical canonical fingerprints after eviction).
- **Planetary tile on generated wet world (`CubedSphere 6×32²` backbone + `33×33` tile):** cold tile (including cold backbone build) `41.65 ms`; warm cached tile `0.376 ms`; estimated tile size `80,456 B` (`78.6 KiB`).

### 5. Forced 10,000-system catalogue sweep vs. demand-only materialization

- **Forced 10,000-system sweep (`GalacticExactCountFixture`):** generated **69,819 celestial bodies** and **12,254 aggregate belts** in **1,348.0 ms** (`0.1348 ms/system`), `+4.48 MiB` managed heap delta.
- **Demand-only lazy campaign (`SeededCampaign.Create`):** `0` catalogues materialized at startup and during dormant advance.

## Milestone Definition of Done traceability (#69)

| Requirement | Delivered by | Verification evidence | Status |
| --- | --- | --- | --- |
| Explicit seed, authored Sol, 3D XYZ sectors, compatibility views | Phases B, C, E, F1 (PRs #88, #90, #91, #92) | `UniverseIdentityTests`, `AuthoredSystemsTests`, `GalacticSectorTests`, `PlanetaryEnvironmentProviderTests` | Verified |
| Bounded stellar/formation/catalogue pipeline & 2D/3D system + planet inspection | Phases F2, G1, G2, H1, H2, J2 (PRs #93–#97, #100) | `StellarDescriptorTests`, `SystemFormationTests`, `SystemCatalogueBuilderTests`, `PlanetaryBackboneTests`, `PlanetaryLocalGeographyTests`, `test-galaxy-lab.mjs` | Verified |
| Legacy v1–v14 Sol compatibility, detached validation, backup & rollback | Phase I & K (PRs #98, #101) | `SqliteCampaignStoreTests`, `SeededPersistenceTests`, `UniverseMilestoneGateTests.DisposableBackupAndRollbackExerciseRecoversBothLegacySolAndSeededCampaigns` | Verified (zero live migration) |
| Two+ active systems on shared clock, view-order invariance, genuine interstellar point | Phases D, I, K (PRs #87, #98, #101) | `MultiSystemCampaignTests`, `Demo-TwoSystemCampaign.cs`, `UniverseMilestoneGateTests` | Verified |
| Determinism across order/parallelism/eviction/reload & science invariants | Phases F2–K (PRs #93–#101) | `UniverseMilestoneGateTests`, `PlanetaryLocalGeographyTests`, `PlanetaryBackboneTests` | Verified |
| 10 / 100 / 1,000 / 10,000 measured workload report & structural budgets | Phase K (PR #101) | `scripts/Benchmark-UniverseScale.cs` & tables above | Verified |
| Scoped HTTP, visibility isolation, stale/cross-scope command guards | Phases J1, J2 (PRs #99, #100) | `UniverseApiTests`, `test-galaxy-lab.mjs`, `Verify.ps1` | Verified |
| Physical iPhone 17 Pro Safari validation | Owner device check | Desktop/headless checks pass; physical phone Safari check on `/galaxy-lab/` remains open for owner hardware validation | Open (owner device check) |

## Phase D architectural requirements status

1. **Dynamic activation and deactivation of simulation contexts:** Implemented in Phase I (`MultiSystemCampaign.ActivateContext` / `DeactivateContext`, `SeededCampaign.ActivateSystem` / `DeactivateSystem`).
2. **Bounded persistence without unnecessary dormant-system catalogues:** Implemented in Phase I (`SeededCampaignCheckpoint` sparse deltas; `~798 B` manifest-only across 10 → 10,000 systems).
3. **Scheduler scalability with increasing active-context counts:** Implemented in Phase I (`PriorityQueue` min-heap boundary scheduling; `0.103 ms` for 100 active systems / 2,000 ships over 30 days).
4. **Production multi-system persistence and scoped browser integration:** Implemented in Phases I, J1, J2 (`SqliteCampaignStore.Seeded`, `/api/universe/*`, `/galaxy-lab/`).
5. **Interstellar entity ownership and context transfers:** Interstellar `GalacticPosition` without system membership is supported and tested; active interstellar transit/gate transfer handoff remains deferred to a future gameplay milestone (per #69 out-of-scope rules).
6. **Long-duration coordinate precision and local-offset rebasing:** Local-offset displacement precision is verified; dynamic multi-century local-offset rebasing for moving interstellar ships remains scoped for future interstellar transit work.

## Live campaign safety

No live hosted campaign (`%LOCALAPPDATA%\Quasar\host` / loopback `5080` or user
saves) was modified, stopped, republished, or migrated during Phases A–K. All
SQLite backup, corruption, and rollback exercises ran exclusively in disposable
temporary directories.
