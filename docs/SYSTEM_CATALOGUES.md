# Physical body descriptors and celestial catalogues (Phase G2)

Issue [#79](https://github.com/Docbuchanan84/Quasar/issues/79) implements stage
`system-catalogues` v1 in `src/Quasar.Simulation/SystemCatalogueBuilder.cs`,
converting Phase G1 `SystemFormationBlueprint`s into unified
`PlanetaryGenerationDescriptor`s and validated `SystemDefinition` /
`CelestialPositionService` catalogues.

## Unified mass–radius–gravity pipeline

- **One source of truth:** `DerivePhysicalMetrics` computes `MassKg`,
  `GravitationalParameterKm3PerSecond2` ($\mu = GM$), `EquatorialRadiusKm`,
  `PolarRadiusKm`, `MeanDensityKgPerCubicMetre`, `SurfaceGravityMPerS2`, and
  `EscapeSpeedKmPerSecond` once per body. `CelestialPositionService.GetBodyProperties(id).Derived`
  agrees with `PlanetaryGenerationDescriptor` to machine precision.
- **Separate composition domains:** Rocky `Terrestrial`/`SuperEarth` bodies use
  core-mass-fraction solid-planet scaling; `IceWorld`, `SubNeptune`, `IceGiant`,
  and `GasGiant` each use dedicated calibrated mass–radius bounds rather than
  extrapolating rocky fits outside their domain.
- **Irradiation & explicit availability:** Static irradiation uses the exact
  elliptic orbit time mean $F = L / (a^2 \sqrt{1 - e^2})$ and Bond-albedo
  equilibrium temperature. Giants and sub-Neptunes carry `1 bar`
  `AtmosphericPressureLevel` shapes with `Placement = None` and null solid
  surface temperature; rocky/ice bodies carry `SolidSurface` datums and
  explicit `AtmosphereKind` (`Atmosphere`, `Exosphere`, `NoAtmosphere`) without
  claiming habitability or life.
- **Final validation:** Enforces stellar periapsis clearance
  ($> 3(R_\star + R_p)$), moon Roche clearance ($> 2.44 R_p + R_m$), and Hill
  containment ($< 0.45 R_H$), then constructs a validated
  `CelestialPositionService` and `SystemDefinition` anchored at
  `SystemSummary.Anchor`. Authored Sol routes directly through
  `AuthoredSystems.CreateSol()`.
