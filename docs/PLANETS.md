# Planets 0.1

Planets 0.1 adds physical and environmental inspection to the existing System
Lab and a playable reference-surface workspace for Earth and Mars. The C#
catalogue owns body identity, shape, rotation, and orbital state. Both planetary
renderers read the same campaign and the same authoritative body-fixed
coordinates. [Issue #64](https://github.com/Docbuchanan84/Quasar/issues/64)

## Inspect a body and place a fixture

1. Select Earth or Mars in the system map or object list. Open the selected
   body's inspector and choose **Open planetary workspace**. The workspace can
   also be opened in another tab through the same link. It uses the current
   campaign, simulation clock, host instance, and revision.
2. Stop time processing and choose **Place fixture**. Pick an installation,
   ground vehicle, or atmospheric vehicle. Select a point on the map or specify
   latitude and longitude. Ground fixtures use zero ellipsoid height. Give an
   atmospheric fixture a positive height in kilometres. Choose **Confirm placement**.
3. Switch between **2D** and **3D** to inspect the same location and selection.
   Use **Reposition** and **Confirm reposition** to move a fixture immediately.
   For a vehicle, choose **Set destination**, enter a positive reference speed,
   and use **Issue movement order**. An order starts at the vehicle's position
   at the current clock.
4. Advance the shared simulation with **Once**, **Continuous**, or **Real time**.
   An installation retains its local coordinates. The vehicles follow their
   orders and stop at the selected destination. Planetary movement completes
   within the current interval without interrupting the shared clock. The
   campaign's existing ship events still apply.

The 2D view is north-up and equirectangular. Longitude wraps at the antimeridian.
The 3D view shows the same reference ellipsoid and intersects it analytically when
picking a point. Both views show the same Earth or Mars imagery underneath the
coordinate grid and fixtures. Both views provide zoom and reset buttons. Drag
to pan the map, drag to orbit the globe, and use pinch zoom on a touch screen.
Use **← System Lab** to return. Terrain elevation, weather, launch, landing, and
vehicle dynamics remain separate work.

### Map imagery and system colors

The Earth day map and Mars map are by [Solar System Scope (INOVE)](https://www.solarsystemscope.com/textures/)
under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Quasar
re-encodes the original 2048 × 1024 images as WebP and serves them with the
client. The map is illustrative. Placement and picking use the coordinate datum.
If the image is unavailable, the reference grid is still usable.

Both system maps and the object tree use a shared palette based on visible
appearance. Earth is blue, Mars is rusty red, and Neptune is a slightly bluer
shade of blue-green than Uranus. The colors are chosen for legibility at
system-map scale. [Oxford study on Uranus and Neptune](https://doi.org/10.1093/mnras/stad3761).

Earth and Mars support all three fixtures. The other bodies have physical
inspection where data are available. Jupiter, Saturn, Uranus, and Neptune use
1-bar atmospheric reference figures, at 100,000 Pa. Sol uses a photospheric
reference. Triaxial figures such as Phobos and Haumea expose their measured or
estimated axes for inspection.

## Physical and coordinate contracts

| Layer | Contract |
| --- | --- |
| Identity and orbit | The existing immutable `CelestialBody` and `KeplerianOrbit` carry the ID, primary, saved GM, navigation radius, and motion inputs. The original ephemeris continues to supply system-inertial positions and velocities. |
| Reference data | `BodyPhysicalDefinition` attaches optional shape, rotation, classification, environment, and placement capabilities. Known facts carry a source, evidence class, and qualifications. The inspector distinguishes unknown, unavailable, and not applicable facts from a known zero. |
| Headless queries | `IPlanetaryBodyQueries` exposes properties, orientation, and the frame at a given tick. `IPlanetaryEnvironmentQueries` exposes local conditions separately from the body-wide reference summary. Future catalogue sources can supply the same records and consumers use the same queries. |
| Derived quantities | The reference equatorial gravity and escape speed use a point-mass approximation and the reference equatorial radius. Density uses modeled mass and volume of the declared shape. Missing dynamical GM yields unknown physical mass. |
| Body-fixed frame | Right-handed Cartesian coordinates in kilometres, with +X on the prime meridian at the equator and +Z on the declared pole. Kilometres per second describe motion in the specified frame. Angular phase advances from a reference epoch at a signed rate about +Z. |
| Geodetic and local frames | Latitude follows the ellipsoid normal. East-positive longitude is canonical on `[-180°, 180°)` and zero at exact poles. The local tangent axes are east, north, and ellipsoid-normal up. The core uses radians and kilometres and the workspace presents degrees. |

The existing Sol inertial axes are J2000 ecliptic and tick zero is JD 2461353.5
TDB. An inertial fixture transform adds the body centre's orbital position and
velocity, then rotates the local position and velocity and adds the rotational
velocity `ω × r`. The inverse subtracts both velocity contributions before
rotating back. See the [celestial mechanics contract](CELESTIAL_MECHANICS.md).

Ellipsoid height is measured along the reference normal. Reference shape
support covers spheres and rotational ellipsoids. Deep interior points where
geodetic coordinates are ambiguous and triaxial geodetic transformations are
outside the implemented conversion. Local terrain height and environmental
conditions are unavailable in 0.1. The display identifies global samples such as
mean-radius Martian pressure and temperature at a giant planet's 1-bar level.

An order uses a great-circle arc of ellipsoid-normal directions and samples it
onto the declared ellipsoid at fixed height. Its clock uses the corresponding
arc length on the volume-equivalent reference sphere. Actual body-fixed speed
can vary slightly along an ellipsoidal path. Near-antipodal destinations require
an intermediate order. The simulation samples a leg analytically, including
after long advances. Queries earlier than a fixture's latest retained placement
or order anchor cannot replay its history.

## Sol data sources

The authored dataset covers all 38 natural bodies in the existing starter
catalogue. All eight planets include a reference shape, rotation, and environment
summary. The Sun, Luna, Pluto, and Titan also have selected global environmental
facts. Available measurements and modeled figures populate other natural
bodies. The two fictional stations remain orbital objects. References and
qualifications travel with the facts into the checkpoint and inspector.

- Shape and rotation use NASA/JPL NAIF `pck00011.tpc` (2022-12-27) where
  applicable. At the starter epoch, the +X and +Z columns of the SPICE rotation
  from each source body frame to `ECLIPJ2000` yield the prime meridian and pole.
  The simulation then holds the pole fixed and uses the kernel's signed linear
  prime-meridian rate. This approximation omits later precession and libration.
  [NAIF kernel](https://naif.jpl.nasa.gov/pub/naif/generic_kernels/pck/pck00011.tpc),
  [Horizons frame conventions](https://ssd.jpl.nasa.gov/horizons/manual.html),
  [IAU rotational elements](https://www.usgs.gov/publications/report-iau-working-group-cartographic-coordinates-and-rotational-elements-2015).
- Earth uses WGS 84 for the reference ellipsoid and nominal spin. The epoch
  orientation was sampled offline from `earth_000101_270228_261202.bpc` using
  `ITRF93` to `ECLIPJ2000`. The epoch sample anchors the game convention and
  subsequent fixed-spin motion is an approximation.
  [NGA WGS 84](https://earth-info.nga.mil/?action=wgs84&dir=wgs84),
  [pinned Earth kernel](https://naif.jpl.nasa.gov/pub/naif/generic_kernels/pck/earth_000101_270228_261202.bpc).
- The JPL tables and NASA planetary fact sheets supply reference data and
  environmental summaries. Individual observation papers and mission sources
  are carried with supplementary small-body facts. Composition summaries use
  the reported basis and can cover selected constituents only. Earth includes
  selected modeled bulk elemental mass fractions. Other bodies' bulk composition
  remains unknown in the reference dataset.
  [Whole-Earth composition model](https://doi.org/10.1016/B0-08-043751-6/02015-6),
  [JPL physical parameters](https://ssd.jpl.nasa.gov/planets/phys_par.html),
  [JPL natural-satellite parameters](https://ssd.jpl.nasa.gov/sats/phys_par/),
  [NASA fact sheet notes](https://nssdc.gsfc.nasa.gov/planetary/factsheet/fact_notes.html).
- Sol's nominal photospheric scale and effective temperature are IAU 2015
  convention values. The dynamical GM and navigation radius are retained from
  the original Sol fixture. Shape dimensions can differ from the original
  single navigation radius, as with Mercury.
  [IAU Resolution B3](https://www.iau.org/static/resolutions/IAU2015_English.pdf),
  [Solar System fixture](SOLAR_SYSTEM.md).

The public repository carries selected numerical facts and attributed
transforms. Kernels and SPICE tooling were used offline during authoring.
Quasar runs and builds the dataset offline. The NAIF rules describe kernel
redistribution conditions. [NAIF terms](https://naif.jpl.nasa.gov/naif/rules.html),
[NASA scientific data licensing](https://science.data.nasa.gov/about/license).

For source reproducibility, the input kernel SHA-256 values are
`3dff7b1dbeceaa01f25467767d3fa25816051c85d162d1edf04acb310ee28bb1`
for `pck00011.tpc` and
`f377e9abfb5bb8ebdafafbf9ff174a9731a76809fa036e62404376dadf975f9a`
for the pinned Earth binary. The sampling epoch is
`(2461353.5 - 2451545.0) * 86400` TDB seconds past J2000.

## Host and persistence

| Route | Use |
| --- | --- |
| `GET /api/lab/celestial/{bodyId}/definition` | Body properties and provenance, orbital summary, and placement capability for inspection. |
| `GET /api/lab/planets/{bodyId}` | The selected world's fixture samples and shared clock and session version. |
| `GET /api/lab/planets/{bodyId}/entities/{entityId}/state?atTicks=<ticks>` | Geodetic state, body-fixed position and velocity, and inertial position and velocity at the requested tick. |
| `POST /api/lab/planets/{bodyId}/commands` | Explicit `place`, `reposition`, or `move` with the current host instance, revision, browser identity, and operation data. |

The fixture commands share the host session's same-origin rules, validation,
revision check, and campaign save path. A stale revision or active clock rejects
an edit. Read responses reflect authoritative ticks. JSON response timestamps use
decimal strings so JavaScript can retain every tick. The spacecraft and existing
system map APIs remain available through their current routes.

Version 13 checkpoints carry physical definitions and planetary fixture
identities, datum IDs, dimensions, anchors, headings, and active movement
inputs. The host checks this state during detached restore and reconstructs the
analytical path. Legacy v1–v12 checkpoints stay readable. A full match to the
shipped Sol orbital catalogue permits additive physical enrichment during
System Lab restore, while the saved orbital definitions, ship equipment, fuel,
and clock carry through. Legacy campaigns begin with zero planetary fixtures.
See [simulation checkpoints](SIMULATION_STATE.md).

Before release, protect a verified copy of the full existing save directory
with the current host stopped. Exercise the previous format and v13 on a
disposable copy. A v12 binary cannot open a new v13 save. Rollback uses the
pre-release application and save pair and archives any v13 progress separately.
[Campaign release and rollback](HOSTING.md#campaign-release-and-rollback)
