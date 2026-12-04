# Universe Generation 0.1 phase D review

Issue [#74](https://github.com/Docbuchanan84/Quasar/issues/74) is the architectural review gate. The demonstration runs the existing orbital simulation in two independent authored systems, on one headless campaign clock. The current browser and legacy campaign entry points continue to use the single-system path.

## Run the demonstration

From an isolated Quasar checkout in PowerShell 7, use the pinned SDK. Supply a fresh file path for the demonstration checkpoint.

```powershell
. .\scripts\Use-DevEnvironment.ps1
$demoCheckpoint = Join-Path ([IO.Path]::GetTempPath()) ("quasar-two-system-{0}.json" -f [guid]::NewGuid())
dotnet run -c Release --file scripts/Demo-TwoSystemCampaign.cs -- save $demoCheckpoint
dotnet run -c Release --file scripts/Demo-TwoSystemCampaign.cs -- resume $demoCheckpoint
dotnet run -c Release --file scripts/Demo-TwoSystemCampaign.cs -- measure
```

Both systems start with a committed course. The first process pauses at the first arrival, **2,500 simulation seconds**, and saves the demonstration file with the second system still in flight. The second process restores it, queries both system scopes and advances to the second arrival at **4,500 seconds**. Its event and checkpoint bytes match an in-memory control. The targeted tests cover simultaneous arrivals and an actual two-link, same-tick automatic-primary handoff.

## Clock and checkpoint

- The campaign publishes one authoritative tick. A context's elapsed tick identifies its last materialized movement state. Passive analytical reads evaluate at the campaign tick, possibly long after the local anchor. A detached context with no spacecraft is never probed by the scheduler.
- The existing movement code probes to the next scheduled boundary or a bounded automatic-coast search target. Each active context retains the resulting boundary or safe-through time while other systems commit. Only due contexts stage writes. Journaling and publication run on one serialized campaign writer, and caches never decide physical scope or results.
- Staging temporarily inspects the local derived queue and copies only due spacecraft and their due queue entries. Its live queue is restored before any validation can fail. Legitimate consecutive gravity transitions can happen at one tick. Repeated transitions into the same primary, missing causal predecessors, contradictory event IDs and cyclic dependencies abort the staged boundary. A cap also bounds the length of a chain. Independent ready outcomes use ordinal system and ship identities with a local ordinal. Causal predecessors always publish before their dependents. The tick scopes those event identities. The committed stream has a separate increasing cursor so a consumer can retry notifications without reapplying effects.
- The interruption policy consumes the completed chain. The default pauses for the same arrival kinds as the legacy lab. The alternative continues. Scope reads and notification reads are read-only. A checkpoint persists its pause policy, clock, context anchors, local movement and committed event history in the demonstration envelope. It reuses the locked-down movement payload format while validating context ticks and already-resolved boundaries in a newly constructed campaign. Broader storage integration and retention remain in phase I.
- This gate proves independent movement and same-tick causal outcomes. Cross-system transfers, campaign command routing, procedural populations, phone UI and production storage integration remain subsequent work. The benchmark's dormant systems are explicitly supplied authored definitions. They incur no tick work, and their catalogue rows are present in these demonstration saves.

## Development PC observations

Windows x64, Intel Core i5-11600KF, 12 logical processors, .NET 10.0.14, Release. Workload setup and restore are outside the advance timer. Sample counts are small for the larger traces. Read these as reference observations for the review, with physical iPhone testing reserved for the scoped UI work.

| Workload | Samples | Advance p50 / p95 | Context probes / commits | Mean advance allocation | Initial save |
| --- | ---: | ---: | ---: | ---: | ---: |
| 2 active, 2 ships | 40 | 0.016 / 0.018 ms | 4 / 2 | 6,520 bytes | 4,423 bytes |
| Same activity, 1,000 supplied dormant systems | 40 | 0.045 / 0.070 ms | 4 / 2 | 6,520 bytes | 1,117,987 bytes |
| 1 active, 1,000 staggered queued arrivals | 8 | 33.391 / 35.016 ms | 1,000 / 999 | 3,086,872 bytes | 1,047,292 bytes |
| 8 active, 1,000 staggered queued arrivals | 8 | 3.845 / 6.064 ms | 1,008 / 1,000 | 3,089,008 bytes | 1,055,071 bytes |

The two-process pause checkpoint was **3,788 bytes**. The two-system and
1,000-dormant-system case had equal execution work counts and measured advance
allocations. Their median save/restore times were **0.052 / 0.151 ms** and
**13.435 / 32.029 ms**, reflecting the prototype envelope's full authored
catalogues. The benchmark records each case's final SHA-256 and checks it
after every restore. The larger queued-arrival cases measured **312 ms** and
**47 ms** total process CPU respectively across their eight timed advances.

The first atomic prototype copied every spacecraft in a due context. That
allocated about **260 MB** for the 1,000-arrival single-context trace. Staging
only the due spacecraft reduced it to about **3.1 MB** while preserving the
trace and state validation. The active context still probes its own fleet.
The effect of partitioning depends on the event distribution and local
hazards. No total-universe performance budget follows from these tests.

The [Phase A baseline](UNIVERSE_GENERATION_BASELINE.md) for Issue [#41](https://github.com/Docbuchanan84/Quasar/issues/41) measures the separate staggered automatic-coast workload. In that fixture, eight independent partitions reduced 10,000-ship visits from **708.0 million to 88.5 million**, with no detailed gravity boundary samples in either run. The same duration offsets tend to stay together in its assignment. Those results establish that repeated fleet scans drive this workload and that partitioning can reduce them. They do not establish integration speed for arbitrary clock and orbit mixes.

## Gate approval and outstanding architectural requirements (2026-12-04)

The owner approved the Phase D review gate on 4 December 2026 and authorized
Phases E–K as separate reviewable pull requests while keeping live campaign
migrations under separate authorization. The following outstanding
architectural requirements carry forward into subsequent phases:

- Dynamic activation and deactivation of simulation contexts.
- Bounded persistence without unnecessary dormant-system catalogues.
- Scheduler scalability with increasing active-context counts.
- Interstellar entity ownership and context transfers.
- Long-duration coordinate precision and local-offset rebasing.
- Production multi-system persistence and scoped browser integration.
