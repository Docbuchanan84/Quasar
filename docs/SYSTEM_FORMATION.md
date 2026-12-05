# System formation candidates & aggregate small-body fields (Phase G1)

Issue [#78](https://github.com/Docbuchanan84/Quasar/issues/78) implements stage
`system-formation` v1 in `src/Quasar.Simulation/SystemFormation.cs`.

## Model & guarantees

- **Correlated disk budgets:** Solid mass budget scales with
  $M_\star^{1.1} \cdot 10^{[\text{Fe/H}]}$ (clamped to `[0.5, 450]` Earth
  masses) with a correlated volatile budget; accepted planets deduct solid and
  volatile mass so total used mass never exceeds the disk budget.
- **Stable candidate slots before filtering:** Planet slots (`0..11`), moon
  slots (`0..3` per planet), and aggregate small-body belt slots (`0..2`) derive
  their `ScopedBodyId` via `UniverseManifest.BodyIdAt` before acceptance or
  rejection. Separate feature streams (`formation-disk`, `formation-planets`,
  `formation-moons`, `formation-belts`) prevent a rejection in one subsystem
  from perturbing another.
- **Bounded spacing & architectures:** Planets step outward across the star's
  `SnowLineAu`, screening apsis overlap and conservative mutual-Hill separation
  ($\ge 8\,R_{H,\text{mutual}}$). Moons stay inside `0.35` of the planet's
  pericenter Hill sphere. Systems include zero-planet architectures, mixed
  terrestrial/super-Earth/sub-Neptune/ice-giant/gas-giant families, moons, and
  aggregate rocky belts, Kuiper-like outer belts, and debris disks.
- **Next step:** Phase G2 (#79) derives unified physical descriptors (`mass`,
  `GM`, `radius`, `shape`, `rotation`, `equilibrium temperature`) and finalizes
  validated `SystemDefinition` / `CelestialPositionService` catalogues from
  `SystemFormationBlueprint`.
