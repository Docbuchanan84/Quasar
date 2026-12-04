# Universe Generation baseline

Phase A covers the existing authored Sol campaign and the local fleet workload
from [issue #41](https://github.com/Docbuchanan84/Quasar/issues/41). Both exercises
use disposable inputs. The headless scenario uses three staggered finite-burn legs
between Earth-orbit stations and keeps the same initial state, ships, plans,
orders, and horizon with either one catalogue or eight independent copies of Sol.
Round-robin membership puts each ship in a single local context. Each context
advances to its own due events and the shared end of the leg. All advancement
runs serially on the benchmark process. Only detached course planning uses worker
threads.

```powershell
. .\scripts\Use-DevEnvironment.ps1
dotnet run -c Release --file scripts/Benchmark-FleetTravel.cs -- 1000 12 3 1 --count-work
dotnet run -c Release --file scripts/Benchmark-FleetTravel.cs -- 1000 12 3 8 --count-work
dotnet run -c Release --file scripts/Benchmark-FleetTravel.cs -- 10000 12 3 1 --count-work
dotnet run -c Release --file scripts/Benchmark-FleetTravel.cs -- 10000 12 3 8 --count-work
dotnet run -c Release --file scripts/Benchmark-SystemLabHttp.cs -- 100
```

The fleet benchmark warms up with up to 32 ships. It prints wall and process CPU
time, cumulative allocated bytes for each stage, peak working set across the run,
and optional movement work counters. Production uses the same public advance
path with the counters disabled. Work counters count local advances, spacecraft
visits, visits to eligible automatic coasts, search windows, child bodies
screened, candidate boundaries actually searched, and trajectory state samples
requested by those searches. Validation compares every arrival to its committed
plan and checks remaining propellant. The trace hash covers each leg's events in
canonical tick and ship order, then each ship's kinematic state and propellant at
the end of that leg. The query checksum remains comparable to the previous
workload. The event trace and end-state verification run outside the advance
timer.

## Issue 41 result

The original 1,000- and 10,000-ship runs did 9,000 and 70,800 advances,
respectively. The new work counts verify that fleet visits rose from 9 million
to 708 million, a 78.7-fold increase. Eligible coast windows rose from 2,512,427
to 192,691,609, about 76.7-fold. The child-orbit radial-range filter rejected all
of the child candidates in this fixture. No trajectory state samples were taken
by gravity boundary searches. This locates the measured growth in repeated local
fleet iteration and cheap crossing-eligibility and envelope work. Encounter-heavy
operations need a separate benchmark with actual boundary samples.

| Ships | Local contexts | Advances | Ship visits | Coast windows | Advance wall median (range) | Advance CPU median | Advance allocated | Peak process working set |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1,000 | 1 | 9,000 | 9,000,000 | 2,512,427 | 115.570 ms (100.476–134.020) | 140.625 ms | 2.86 MiB | 64.17 MiB |
| 1,000 | 8 | 9,021 | 1,127,625 | 315,580 | 18.209 ms (17.407–32.128) | 15.625 ms | 2.86 MiB | 71.94 MiB |
| 10,000 | 1 | 70,800 | 708,000,000 | 192,691,609 | 10,129.317 ms (9,720.595–10,962.026) | 10,109.375 ms | 26.94 MiB | 109.27 MiB |
| 10,000 | 8 | 70,821 | 88,526,250 | 24,099,969 | 1,379.091 ms (1,374.985–1,473.968) | 1,375.000 ms | 26.95 MiB | 127.61 MiB |

Each row represents three instrumented Release runs on the development PC
specified below. At 10,000 ships, eight contexts reduced visits by 87.5% and
advance wall time from 10.13 to 1.38 seconds, while process working set across
the whole benchmark was 18.34 MiB higher. Short-stage CPU readings are limited by the platform timer
resolution. The 1,000-ship profiles verified 3,000 arrivals, 9,000 events and an
identical query checksum and trace hash across all runs and both partitions.
The 10,000-ship profiles likewise verified 30,000 arrivals, 90,000 events and
their own common query checksum and trace hash. The eight-way profiles each had
21 extra non-event advances to align all contexts at the end of every leg.

Splitting this workload across system-local movement owners reduces repeat visits
when an event in one system leaves another system alone. This is an upper-bound
comparison of the partition's scan savings with balanced membership. The eight
groups depend on ship index modulo 8, and leg duration staggering uses index
modulo 3,600. Ships with the same duration offset therefore belong to the same
context. Independently assigned workloads could require more local advance calls
when events with the same global tick occur in multiple contexts. The test omits
campaign coordinator costs and does not imply identical scaling with one crowded
system, intersystem dependencies, or expensive encounters. Preserve deterministic
hashes and add encounter and deadline-horizon workloads when testing any future
prediction or scan-index optimization. The coast-crossing and simultaneous
gravity-entry/arrival tests already exercise real boundaries. See
[trajectory verification](SPACECRAFT_TRAJECTORIES.md#regression-checks).

## Disposable HTTP control

The loopback harness binds Kestrel to an ephemeral port and creates a fresh Sol
campaign in a unique temporary directory. Its data root, persistence settings,
and empty geology-pack directory are explicit. It measures the existing snapshot
and one fixed synthetic globe tile after warm-up, compares content encoding and
response body size, and reads the first checkpoint's payload and database sizes.
It closes the host and removes the temporary directory at exit. HTTP timings cover
serialization and loopback transfer. They exclude network throttling, headers
from the byte totals, browser rendering, and physical iPhone measurements.

Development PC observations used an Intel Core i5-11600KF (12 logical
processors), Windows 11 x64 build 26320, SDK 10.0.403 and runtime 10.0.14.
The initial campaign POST took 288.794 ms in one cold measurement. Its first
checkpoint stored 81,194 payload bytes in a 102,400-byte database with zero
WAL bytes at observation.

| Response | Encoding | Body bytes | p50 wall | p95 wall | p99 wall |
| --- | --- | ---: | ---: | ---: | ---: |
| Sol lab snapshot | identity | 23,184 | 0.526 ms | 0.726 ms | 0.910 ms |
| Showcase world tile 0/0/0 | identity | 53,161 | 0.977 ms | 1.329 ms | 1.371 ms |
| Showcase world tile 0/0/0 | gzip | 6,066 | 0.864 ms | 1.350 ms | 1.417 ms |

Each response series had 100 warm observations after 12 requests to the same
route and encoding. Port selection and save location are automatic, so the
harness has no argument for a live host.

These controls are evidence for comparisons on the recorded hardware, with the
work-counter ratios more stable than wall time. Later phases should repeat
matched controls alongside candidate runs and record separate cold/warm,
active/dormant, save, transport, and device budgets. The original Planets 0.2
geography and coast results remain useful as independent controls.
