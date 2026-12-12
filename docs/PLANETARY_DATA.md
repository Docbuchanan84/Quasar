# Planetary survey packs

Earth, Luna, Mars, Mercury, and Venus use published relief at the installed
survey grid's resolution. Point queries and map tiles interpolate those same
posts. Survey gaps are returned as unavailable, and zoom does not add detail
to measured terrain. Other solid worlds use procedural terrain. The geology
inspector distinguishes source observations from inferred strata and
gameplay estimates.

## Build or verify a pack

Use Python 3.13 in a dedicated authoring environment. The running game reads the
packs with .NET and has no Python or GDAL runtime dependency.

```powershell
$planetData = Join-Path $env:LOCALAPPDATA 'Quasar-PlanetaryData'
python -m venv (Join-Path $planetData 'authoring')
$planetPython = Join-Path $planetData 'authoring/Scripts/python.exe'
& $planetPython -m pip install 'numpy==2.3.5' 'rasterio==1.4.4' 'pyshp==3.0.3'
& $planetPython scripts/Build-PlanetaryPacks.py all --download `
  --inputs (Join-Path $planetData 'inputs') --output (Join-Path $planetData 'packs')
& $planetPython scripts/Build-PlanetaryPacks.py layers --download `
  --inputs (Join-Path $planetData 'inputs') --output (Join-Path $planetData 'packs')
& $planetPython scripts/Build-PlanetaryPacks.py all --verify `
  --output (Join-Path $planetData 'packs')
$env:Quasar__Geography__DataRoot = Join-Path $planetData 'packs'
```

Run these commands from the repository root. Replace `all` with `mars`,
`earth`, `luna`, `mercury`, or `venus` to build or check only that pack. The Mars
pack is useful for an initial import test. Earth, Mercury, and Venus use GDAL
during authoring through rasterio. After fetching the sources, omit
`--download` to rebuild from the cached inputs offline. The builder refuses
to overwrite an existing pack. Build into a fresh output folder to compare
or validate a new copy. To shrink existing packs without downloading the raw
sources, specify `--compact-from <old-pack-root>` in place of `--inputs`.
For the four older datasets the compact build preserves the manifest and
the decoded tile hashes, so existing campaign pins remain valid.

Reserve about 3 GB for source downloads, the Python environment, and authoring
output. Earth's three source rasters are about 1.37 GB in total. Keep the source
data and packs outside Git. Start the host with `Quasar__Geography__DataRoot`
set, or install the pack folders into its default local geography directory.

## Source handling

| Pack | Source and conversion | Anchor scale |
| --- | --- | --- |
| `luna-lola16-v1` | NASA LRO LOLA LDEM_16 v3.1. Use the published 0.5 m sample scale and 1,737.4 km reference sphere. The archive uses DE421 Mean Earth/Polar Axis coordinates, aligned at planning scale with Quasar's lunar frame. Posts are marked interpolated because the published grid fills gaps between laser tracks. | 1.90 km equatorial posts. |
| `mars-mola16-v1` | NASA PDS Mars Global Surveyor MOLA MEGDR v2 MEG016. Combine median topography with the GMM3 areoid radius and use the count raster to identify interpolated source cells. Normalize IAU 2000 planetocentric coordinates to Quasar’s oblate geodetic frame, with the axes compared at the Sol campaign epoch. | 3.7 km equatorial posts. Original inter-track gaps can reach 12 km. |
| `earth-etopo60-v1` | NOAA ETOPO 2022 v1 surface, bedrock, and geoid grids. Average to 5 arc minutes and add the EGM2008 geoid undulation to both source elevations for WGS84 ellipsoid heights. Natural Earth 1:10m vectors provide independent liquid and ice masks and major river lines. | 9.3 km equatorial posts. The coastal mask is suitable for planning and can disagree with mixed relief pixels. |
| `mercury-messenger-v1` | USGS MESSENGER MDIS DEM v2. Apply the 0.5 m scale from the source GeoTIFF, add radial elevation to the 2,439.4 km source sphere, and reproject to the Quasar ellipsoid. | 2.66 km equatorial posts, averaged from 665 m. |
| `venus-magellan-v1` | USGS Magellan GTDR v2. Add radial relief to the 6,051 km archive sphere before converting to the 6,051.8 km Quasar sphere. Preserve source gaps through averaging and remapping. | About 9.3 km posts. The altimeter footprint is about 10–30 km. |

Mercury and Venus use the archive’s nominal pole and east-positive prime
meridian aligned with Quasar’s declared body axes. This is a planning-scale
approximation. Individual data samples can summarize many observations.
Encoding elevations to a decimetre preserves conversions and interpolation
without implying that level of physical accuracy.

Bathymetry and ice surfaces are independent of wet coverage. Earth uses
explicit ocean, inland lake, land ice, and ice shelf polygons. Lake Erie has
a separate mask value for its representative water-level model. The Earth
river layer uses named Natural Earth reaches up to scale rank 5. It describes
the course of those rivers at map scale, with depth and width available only
when a separate source supports them.

- Mars source product and geometry. [NASA PDS Geosciences Node](https://pds-geosciences.wustl.edu/missions/mgs/megdr.html)
- Earth relief, EGM2008 conversion, and product terms. [NOAA ETOPO](https://www.ncei.noaa.gov/products/etopo-global-relief-model) · [User guide](https://www.ngdc.noaa.gov/mgg/global/relief/ETOPO2022/docs/1.2%20ETOPO%202022%20User%20Guide.pdf)
- Mercury and Venus datasets, attribution and coverage. [USGS MESSENGER](https://astrogeology.usgs.gov/search/map/mercury_messenger_global_dem_665m) · [USGS Magellan](https://astrogeology.usgs.gov/search/map/Venus/Magellan/RadarProperties/Venus_Magellan_Topography_Global_4641m_v02.cub.xml) · [NASA PDS Magellan user guide](https://pds-geosciences.wustl.edu/mgn/urn-nasa-pds-magellan_gxdr/document/gxdr_userguide.pdf)
- Hydrographic geometry and terms. [Natural Earth 1:10m physical vectors](https://www.naturalearthdata.com/downloads/10m-physical-vectors/) · [Natural Earth public-domain terms](https://www.naturalearthdata.com/about/terms-of-use/)

## Water, geology and resources

- Earth uses independent mapped coverage for oceans, lakes, grounded ice,
  floating ice, and major rivers. The same survey root accepts a compact USGS
  MRDS layer with 474 medium and large historical or operating iron sites.
  Hamersley and the Permian Basin are regional gameplay models anchored to
  documented occurrences. [USGS MRDS](https://mrdata.usgs.gov/mrds/) · [Geoscience Australia](https://www.ga.gov.au/education/minerals-energy/australian-mineral-facts/iron) · [USGS Permian Basin assessments](https://www.usgs.gov/centers/central-energy-resources-science-center/science/permian-basin-oil-and-gas-assessments)
- Mars uses the mapped USGS SIM 3292 perennial polar cap unit. The mask
  represents surface coverage. Local ice thickness and the fraction of water
  versus carbon dioxide are unresolved. Separate prospective resource sites
  include Phoenix and a northern ice scarp, plus Meridiani hematite.
  [USGS SIM 3292](https://pubs.usgs.gov/sim/3292/) · [NASA Phoenix](https://science.nasa.gov/mission/mars-phoenix/) · [Mars ice scarp data](https://doi.org/10.3847/PSJ/ae7b38) · [USGS Meridiani hematite](https://pubs.usgs.gov/publication/70022667)
- Luna includes the LCROSS water-ice site in Cabeus and the titanium-bearing
  Mare Tranquillitatis province. Mercury includes the MESSENGER ice detection
  in Prokofiev. The ice occurrences use the resource overlay and are separate
  from liquid-water coverage. [NASA LCROSS](https://science.nasa.gov/mission/lcross/) · [NASA lunar titanium](https://ntrs.nasa.gov/citations/20000040486) · [NASA MESSENGER](https://science.nasa.gov/photojournal/icy-view-of-prokofiev/)
- Venus has a dry surface and no mapped extractable ore reserves in this
  catalogue. The Venera 14 landing region carries a basalt interpretation.
  The atmospheric profile still supports the existing gas resource model.
  [Venera surface measurements](https://pubs.geoscienceworld.org/gsa/gsabulletin/article-abstract/96/1/137/202982/)
- The resource catalogue models local footprint, grade, extractable depth and
  reserves for gameplay. Those values are estimates. Coverage outside these
  sites remains unresolved. Existing extraction targets can resolve their
  legacy IDs. New prospecting uses the observed site catalogue on bodies with
  installed survey packs. Civilization visibility still follows orbital and
  local survey knowledge.

The `layers` build writes a 129,600-byte decoded Mars bit mask and a compact
Earth site list directly under the survey root. Both load lazily and are
checksum-verified. Locally hosted packs without the supplementary files
retain the earlier generalized Mars cap and curated Earth site list.

## Format and integrity

The manifest records the dimensions, tile width, source identity and file
checksums, vertical datum, and optional layers. Pixel centres increase east and
south. The column coordinate is `(longitude + 180) * width / 360 − 0.5` and the
row is `(90 − latitude) * height / 180 − 0.5`. Longitude wraps, and the nearest
northern and southern rows cover the half cells at the poles.

Each tile decodes to a fixed 256 × 256 row-major grid. Each pixel has a
little-endian signed 32-bit named elevation in decimetres, a signed 32-bit
ellipsoid elevation in decimetres, and an evidence byte. Evidence value 0 is
missing, 1 is derived from survey data, and 2 includes publisher-interpolated or
modeled data. A missing elevation uses `INT32_MIN`. Packs can append a signed
32-bit ellipsoid bedrock elevation in decimetres when `hasBedrock` is true, then
a hydrographic byte when `hasHydrology` is true. Those codes are 0 unknown,
1 dry land, 2 ocean, 3 inland lake, 4 grounded ice, 5 floating ice, and 8 Lake
Erie.

Legacy tiles are stored as `x-y.bin.gz`. Compact tiles use
`x-y.bin.delta.gz`. Before gzip, the latter stores the elevation planes as
2D integer differences and byte-shuffles them. The ellipsoid and bedrock
planes encode their differences from the preceding height plane. Checksums
still cover the original interleaved bytes after decoding. The server reads
only requested tiles and shares a bounded 64 MiB decoded cache.

Each tile's SHA-256 covers the decompressed bytes. For Earth, `rivers.json.gz`
contains named line geometries as JSON, with decimal longitude and latitude
pairs. The manifest's `riversHash` covers the decompressed geometry file. The
pack content hash covers the UTF-8 manifest serialized with sorted keys, compact
separators, ASCII escaping, and the `contentHash` key omitted. The builder pins
source checksums and `--verify` checks the manifest and every tile. Upstream
product corrections and changes to the normalization need a new pack revision.


## Reference build

The compact build contains 1,109 tiles plus the two small observed layers
and major Earth river geometry. The four original elevation packs shrink from
249,616,738 to 125,116,925 bytes without losing resolution or precision.
Including Luna and the observed layers brings the installed total to
153,988,391 bytes (146.9 MiB).

| Pack | Compressed files | Tiles |
| --- | ---: | ---: |
| Mars | 44,068,240 bytes | 276 |
| Earth | 26,261,743 bytes | 153 |
| Luna | 28,862,341 bytes | 276 |
| Mercury | 36,576,272 bytes | 276 |
| Venus | 18,210,670 bytes | 128 |

Representative bilinear controls are listed in metres to the precision useful
for confirming the import. The runtime interpolates these same posts for gameplay and display.

| Location | Quasar latitude, east longitude | Named elevation | Ellipsoid height |
| --- | --- | ---: | ---: |
| Olympus Mons sector, Mars | 18.66°, −133.8° | 19,139.0 | 20,933.0 |
| Hellas plains, Mars | −42.7°, 70° | −5,680.3 | −4,712.4 |
| Qattara Depression, Earth | 29.9°, 27.2° | −77.9 | −60.6 |
| Central Lake Erie bed, Earth | 42.18°, −81.3° | 152.0 | 116.2 |
| Caloris basin, Mercury | 30.7°, 162° | −537.6 | −1,077.0 |
| Maxwell Montes sector, Venus | 65.2°, 3.0° | 10,733.6 | 9,933.7 |

The Earth checks also confirmed Atlantic open-ocean coverage, dry coverage in
Qattara below the geoid, distinct Greenland bedrock and ice-surface elevations,
and floating-ice coverage on the Ross Ice Shelf. The Caspian Sea uses its
published footprint as an inland feature. The Venus pack keeps missing-data
flags at about 8.4% of its output grid cells.
