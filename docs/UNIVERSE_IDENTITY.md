# Universe Generation identity and recipe inputs

The Phase B contracts give a seeded world stable catalogue identities and stage-specific random streams. They are headless and do not generate celestial content, load a checkpoint, write campaign state, or limit where an entity can travel. Authored Sol and other authored catalogues can use stable scoped identities independently of a generation preset.

## Identity and coverage

A universe seed is exactly 128 bits entered as 32 ASCII hexadecimal digits and stored in lowercase. Equal seeds and identity presets produce the same world namespace. The preset describes the generation region around Sol in light-years, the effective number density of **represented systems** in systems per cubic parsec, and the fixed lookup sector width in light-years. Density accounts for the modeled stellar subset. These are generation coverage settings, separate from physical frames and arbitrary interstellar locations.

A generated system identity derives from the world namespace and a signed three-axis sector address plus an unsigned candidate slot. A generated body identity adds the stable system, body-kind token, candidate slot, and optional parent's local identity. Assign slots before candidate rejections, naming, or sorting. For generated body identities in hybrid catalogues reserve the `generated/` local prefix. The catalogue adapter scopes old local identifiers without renaming them. A data source implementing a catalogue must detect duplicate resulting identities instead of replacing an earlier entry.

The immutable world namespace does not identify a mutable campaign or active session. Campaign copies may have the same physical baseline and IDs while separately owning orders, discoveries and changes. A generator version change does not rename identities. Existing campaigns must keep using the exact pinned baseline, archive, or explicit compatible migration.

## Stage inputs and samples

A manifest pins an identity encoding version, seed, region, generation epoch (signed simulation ticks), and generation stages. Each stage has a positive version and uniquely named input artifacts. An artifact is an exact SHA-256 digest or a deliberately recorded absence. An omitted entry is distinct from deliberate absence. Stage resolution must request the pinned version or report an unavailable recipe. Phase I will add checkpoint serialization, restore validation, archival compatibility, and pack diagnostics. The manifest by itself does not load or validate artifact content.

`StageFingerprint` includes the world namespace, epoch, one stage's version, its declared pins, and explicitly supplied named upstream fingerprints. Callers must pass any inputs they consume. Use the fingerprint together with scoped identity and sample-specific options in cache keys. Bumping an unrelated stage leaves the identity and unused fingerprints unchanged.

`RandomFor` addresses one sector, system or body and takes explicit stage and feature tags. `UInt64(index)` is a pure draw at the index. A new feature gets its own tag, and retries inside a feature use explicitly assigned indices. Pin distributions and rounding in the stage that interprets the draw. Hash inputs, sample-to-number conversions and generation topology decisions are compatibility contracts. Runtime floating-point tolerance for evaluated ephemerides is a separate matter.

## Version 1 encoding

All hashes use SHA-256. Numeric fields are little-endian. Signed sector components are Int32, slots and versions are UInt32, ticks are Int64, and region values are finite IEEE 754 binary64, with negative zero density normalized. A string is its Int32 byte length followed by strict UTF-8. Namespace and digest inputs are the raw SHA-256 bytes and boolean markers are 0 or 1. Human tokens are lower-case ASCII. Encoded IDs and SHA-256 pins use lowercase hex.

Each derivation prefixes length-encoded `quasar.universe.v1` and the derivation domain. The `world-identity` domain appends the identity version, raw 16-byte seed as written in hex, preset ID, radius, density and width. `system-identity` appends the world namespace and the XYZ address plus slot. `body-identity` appends the world namespace, system ID, body kind, slot, whether a parent exists, and the parent's local ID if present. `stage-inputs` appends the world namespace, epoch, stage name/version, then the declared and upstream pin lists. Each list has an Int32 count and sorts names ordinally. A pin encodes its name, presence marker and digest if present.

`random-key` appends the world namespace, a scope byte (1 sector, 2 system, 3 body), scope fields, stage name/version, and feature tag. The scope fields are XYZ, system ID, or system ID and local body ID, respectively. To draw, hash the 32-byte key followed by the UInt64 sample index. Interpret the first eight digest bytes as a little-endian UInt64. Unit-interval conversion takes the upper 53 bits and divides by 2⁵³ to produce a double in [0,1).

The test suite pins golden values verified with an independent implementation, including negative sector indices, a parent-relative formation ID, a stage fingerprint and explicit draws, and tests order, concurrent access, pin validation and reconstruction. No procedural distribution or calibration is selected by these contracts.
## Identity microbenchmark

From a disposable source checkout with the pinned SDK:

```powershell
. .\scripts\Use-DevEnvironment.ps1
dotnet run -c Release --file scripts/Benchmark-UniverseIdentity.cs -- 10000
```

On the reference development PC (Windows x64, Intel i5-11600KF, .NET 10.0.14), five warm repetitions of 10,000 operations had medians of 15.728 ms and 12,000,000 allocated bytes for system IDs, 19.267 ms and 11,440,056 bytes for independent stream setup and one draw, and 4.012 ms with 56 bytes for repeated draws from one prepared stream. Allocation is activity during the timed stage. Retained cache size, full catalogue latency, scientific sampling and campaign throughput need separate measurements. These values describe individual operations on the named machine.
