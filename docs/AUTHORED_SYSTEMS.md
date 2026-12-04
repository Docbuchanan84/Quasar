# Authored systems and Galactic frames

A system definition supplies its identity, immutable celestial catalogue, optional local gravity primary and optional Galactic frame. The catalogue reuses the existing validation, analytical propagation, body-fixed transforms and single-instant ephemeris cache. A movement context takes that catalogue as input. Scenario creation still owns starting ships and special Sol trials.

`AuthoredSystems.CreateSol()` exposes the existing Horizons-based Solar System. New games use the same catalogue and epoch as before. `AuthoredSystems.CreateHelios()` exposes the historical test system and can take an explicit placement for an authored demonstration. The historical Helios campaign has no measured or implied Galactic position. A custom authored system supplies the same definition and explicit frame. The definition uses the shared `SystemId` contract. A `ScopedBodyId` pairs it with a local body ID such as `planet-iris`. Scoped reads and body-fixed transforms reject IDs from a different system.

Legacy restore uses the catalogue stored in the checkpoint. It recognizes Sol's Galactic orientation from the complete matching authored orbital catalogue, including the legacy enrichment path. A changed orbit retains its original saved coordinates and sits in a legacy custom scope with no implied Galactic transform. This phase preserves the existing checkpoint format and single-system campaign scope.

## Coordinate contract

- The Galactic frame is Sol-centred, with +X toward Galactic longitude zero, +Z toward the Galactic north pole and +Y completing a right-handed basis. A position stores its parsec anchor and precision-preserving offset in kilometres. An interstellar point needs no system membership. Playable generation bounds do not constrain these coordinates.
- A system frame fixes orthonormal local axes and declares a Galactic origin and velocity at a simulation tick. Its first model has an optional linear origin velocity with fixed axes. Transforming a state applies both rotation and translation to positions and velocities, using signed 100 ns simulation ticks. The Sol fixture has a stationary origin at zero; its existing local J2000 ecliptic frame is preserved. The Sol rotation combines the fixed ICRS-to-Galactic basis with the Horizons J2000 obliquity. This is a declared game reference frame. Galactic dynamics and full astrometric ephemerides are outside its scope.
- A body-fixed state is located through the existing planetary frame, including the body's orbital translation and the cross product of spin with the local offset. System conversion then composes both position and velocity with the Galactic frame. An unplaced legacy system can still be queried locally.
- Use `GalacticPosition.DisplacementFrom` for relative coordinates. It subtracts coarse anchors and fine offsets independently before unit conversion. Flattening all positions into one absolute kilometre vector before subtraction would lose detail. A common anchor preserves close local offsets, while distance calculations still obey the limits of double precision.

The automated compatibility fixtures cover pre-v13 Sol, v1 Helios and a modified Sol checkpoint, identical local IDs in two systems, a three-dimensional interstellar coordinate, a moving far-field transform and round-trip Earth surface velocity.

[Horizons reference frames](https://ssd.jpl.nasa.gov/horizons/manual.html) · [ICRS and Galactocentric convention](https://docs.astropy.org/en/stable/coordinates/galactocentric.html) · [Quasar celestial mechanics](CELESTIAL_MECHANICS.md)
