# Planetary environment providers (Phase E)

Issue [#75](https://github.com/Docbuchanan84/Quasar/issues/75) extracts authored
Sol, historic showcase, and fallback planetary environment models behind explicit
provider interfaces so query boundaries no longer dispatch on hardcoded Sol body
IDs.

## Contracts

Defined in `src/Quasar.Simulation/PlanetaryEnvironmentProviders.cs`:

- `IPlanetaryEnvironmentProviderRegistry`: injectable registry passed to
  `PlanetaryGeography`. Supplies default definitions, pinned
  `PlanetaryEnvironmentRecipe` instances, expected survey pack IDs, inspection
  datums, and optional virtual legacy bodies (such as the showcase world).
- `PlanetaryEnvironmentRecipe`: immutable recipe pinning `Id`, `Version`,
  `Kind` (`Authored`, `LegacyShowcase`, `Generated`, `Unavailable`),
  `ExpectedSurveyPackId`, `IPlanetaryHydrologyProvider`,
  `IPlanetaryGeologyProvider`, `IPlanetaryAtmosphereProvider`, and an optional
  `IPlanetarySurfaceProvider` seam for future Phase H generated backbones.
- `PlanetaryGeography.PlanetaryWorld` routes `SampleSurface`, `SampleWater`,
  `SampleGeologyUnit`, `SampleGeologyProfile`, `SampleTileResource`, and
  `SampleAtmosphere` through its resolved `Recipe`. `PlanetaryEnvironment.At`,
  `SystemLab.TerrainFixtures`, and `PlanetaryGeographyEndpoints` consume those
  instance methods with no body-ID switches.

## Authored recipe pins

`AuthoredPlanetaryEnvironmentRegistry.Default` preserves Planets 0.2 behavior
verbatim for existing v1–v14 checkpoints and Sol control points:

| Body ID | Recipe ID | Expected survey pack |
| --- | --- | --- |
| `planet-mercury` | `authored/sol-mercury-v1` | `mercury-messenger-v1` |
| `planet-venus` | `authored/sol-venus-v1` | `venus-magellan-v1` |
| `planet-earth` | `authored/sol-earth-v1` | `earth-etopo60-v1` |
| `planet-mars` | `authored/sol-mars-v1` | `mars-mola16-v1` |
| `planet-jupiter` | `authored/sol-jupiter-v1` | *(none; 1-bar pressure level)* |
| `planet-saturn` | `authored/sol-saturn-v1` | *(none; 1-bar pressure level)* |
| `planet-uranus` | `authored/sol-uranus-v1` | *(none; 1-bar pressure level)* |
| `planet-neptune` | `authored/sol-neptune-v1` | *(none; 1-bar pressure level)* |
| `planet-geography-test` | `legacy/showcase-v1` | *(none; synthetic showcase)* |

Legacy static helpers (`PlanetaryHydrology.At`, `PlanetaryGeology.*`,
`PlanetaryAtmosphere.At`) delegate through
`AuthoredPlanetaryEnvironmentRegistry.Default.ResolveLegacy(bodyId)` for
backward compatibility.

## Compatibility and next phase

- Missing packs, wrong content hashes, corrupt manifests, and unknown bodies
  continue to report explicit `Unavailable` or `NotApplicable` states without
  silent substitution.
- `PlanetarySurveyPacks` retains its 64 MiB LRU decoded-block budget and zero
  eager decodes when opening descriptors.
- Phase H (#80/#81) can plug generated planetary backbones into the
  `IPlanetarySurfaceProvider` and `IPlanetaryEnvironmentProviderRegistry` seams
  without touching Sol authored models.
