import { useState, type FormEvent, type ReactNode } from 'react'
import { formatCoordinate, formatNumber } from './planetary'
import type { GeographyMetadata, GeographyPoint, InspectionLocation } from './planetGeography'
import SubsurfaceGeologyChart from './SubsurfaceGeologyChart'
import type { TerrainLayer, TerrainStyle } from './terrainTiles'

const layers: { id: TerrainLayer; label: string }[] = [
  { id: 'imagery', label: 'Reference map' },
  { id: 'biomes', label: 'Biomes' },
  { id: 'elevation', label: 'Elevation colors' },
  { id: 'relief', label: 'Shaded relief' },
  { id: 'water', label: 'Water and ice' },
  { id: 'geology', label: 'Geology' },
  { id: 'resources', label: 'Resources (type)' },
  { id: 'resource-abundance', label: 'Resource abundance' },
  { id: 'resource-depth', label: 'Resource depth' },
  { id: 'survey-confidence', label: 'Survey confidence' },
  { id: 'site-suitability', label: 'Site suitability' },
]

const economicLayerLegends: Partial<Record<TerrainLayer, string>> = {
  'resource-abundance': 'Low to high surveyed deposit grade, adjusted for measured depletion',
  'resource-depth': 'Cyan: surface accessible (≤80 m) · Magenta: subterranean depth',
  'survey-confidence': 'Dark: unsurveyed · Mid blue: orbital · Bright cyan: prospected',
  'site-suitability': 'Amber → green: combined deposit quality & surface access',
}

const intervals = [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000]

export function GeographyLayerControl({ layer, onLayer }: {
  layer: TerrainLayer
  onLayer: (layer: TerrainLayer) => void
}) {
  return (
    <>
      <label>Map layer
        <select aria-label="Map layer" value={layer} onChange={(event) => onLayer(event.target.value as TerrainLayer)}>
          {layers.map(({ id, label }) => <option key={id} value={id}>{label}</option>)}
        </select>
      </label>
      {economicLayerLegends[layer] && <small>{economicLayerLegends[layer]}</small>}
    </>
  )
}

type GeographySettingsProps = {
  style: Omit<TerrainStyle, 'intervalMetres'>
  onStyle: (style: Omit<TerrainStyle, 'intervalMetres'>) => void
  manualInterval: number | null
  onInterval: (metres: number | null) => void
  intervalMetres: number
  minContour: number
}

export function GeographySettings({ style, onStyle, manualInterval, onInterval, intervalMetres,
  minContour }: GeographySettingsProps) {
  return (
    <>
      <label className="geography-check">
        <input type="checkbox" checked={style.contours} onChange={(event) => onStyle({ ...style, contours: event.target.checked })} />
        Contours
      </label>
      {style.contours && (
        <>
          <label>Contour interval
            <select aria-label="Contour interval" value={manualInterval ?? 'auto'}
              onChange={(event) => onInterval(event.target.value === 'auto' ? null : Number(event.target.value))}>
              <option value="auto">Auto ({formatNumber(intervalMetres)} m)</option>
              {intervals.map((metres) => (
                <option key={metres} value={metres} disabled={metres < minContour}>{formatNumber(metres)} m</option>
              ))}
            </select>
          </label>
          <label className="geography-check">
            <input type="checkbox" checked={style.bathymetry}
              onChange={(event) => onStyle({ ...style, bathymetry: event.target.checked })} />
            Liquid depth
          </label>
          {manualInterval != null && intervalMetres > manualInterval && <small>Showing {formatNumber(intervalMetres)} m at this scale</small>}
        </>
      )}
    </>
  )
}

export function GeographyControls({ metadata, loading, error, retry, ...settings }: GeographySettingsProps & {
  metadata: GeographyMetadata
  loading: boolean
  error: string | null
  retry: () => void
}) {
  const { style, onStyle } = settings
  return (
    <div className="geography-controls" aria-label="Planetary map layers" aria-busy={loading || undefined}>
      <GeographyLayerControl layer={style.layer} onLayer={(layer) => onStyle({ ...style, layer })} />
      <GeographySettings {...settings} />
      {(style.layer !== 'imagery' || style.contours) && metadata.verticalDatum && <small>{metadata.verticalDatum}</small>}
      {error && <small role="status">{error} <button type="button" onClick={retry}>Try again</button></small>}
    </div>
  )
}

export function GeographyPointInput({ selected, isPressureReference, onInspect }: {
  selected: InspectionLocation | null
  isPressureReference: boolean
  onInspect: (location: InspectionLocation) => void
}) {
  const [latitude, setLatitude] = useState(String(selected?.latitudeDegrees ?? ''))
  const [longitude, setLongitude] = useState(String(selected?.longitudeDegrees ?? ''))
  const [height, setHeight] = useState(String(selected?.heightKm ?? 0))
  const [depth, setDepth] = useState(String(selected?.depthKm ?? 5))
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const location = {
      latitudeDegrees: Number(latitude), longitudeDegrees: Number(longitude), heightKm: Number(height),
      depthKm: isPressureReference ? 0 : Number(depth),
    }
    if (latitude.trim() && longitude.trim() && height.trim() && Object.values(location).every(Number.isFinite)
      && Math.abs(location.latitudeDegrees) <= 90) onInspect(location)
  }
  return (
    <form className="geography-point-form" onSubmit={submit}>
      <label>Inspect latitude (°)
        <input type="number" min={-90} max={90} step="any" required value={latitude} onChange={(event) => setLatitude(event.target.value)} />
      </label>
      <label>Inspect longitude (°)
        <input type="number" step="any" required value={longitude} onChange={(event) => setLongitude(event.target.value)} />
      </label>
      <label>{isPressureReference ? 'Height from 1 bar (km)' : 'Point ellipsoid height (km)'}
        <input type="number" step="any" required value={height} onChange={(event) => setHeight(event.target.value)} />
      </label>
      {!isPressureReference && (
        <label>Profile depth (km)
          <input type="number" min={0} max={20} step="any" required value={depth} onChange={(event) => setDepth(event.target.value)} />
        </label>
      )}
      <button type="submit">Inspect point</button>
    </form>
  )
}

const value = (number: number | null | undefined, unit: string, digits = 3) =>
  number != null ? `${formatNumber(number, digits)} ${unit}` : null

const label = (key: string) =>
  key.replace(/([a-z\d])([A-Z])/g, '$1 $2').replace(/[-_]/g, ' ').toLowerCase().replace(/^./, (first) => first.toUpperCase())

function Fact({ title, children }: { title: string; children: ReactNode }) {
  return <div><dt>{title}</dt><dd>{children ?? 'Unavailable'}</dd></div>
}

export function GeographyPointDetails({ point, pressureReference }: {
  point: GeographyPoint
  pressureReference: boolean
}) {
  const { atmosphere, biome, geology, water } = point
  return (
    <div className="geography-point" data-testid="geography-point">
      <p data-testid="geography-coordinates">{formatCoordinate(point)}</p>
      {(pressureReference || atmosphere?.pressurePa != null) && (
        <>
          <dl>
            <Fact title={pressureReference ? 'Height from 1 bar' : 'Profile height'}>{value(atmosphere?.heightFromReferenceKm ?? point.heightKm, 'km')}</Fact>
            <Fact title="Pressure">{value(atmosphere?.pressurePa, 'Pa')}</Fact>
            <Fact title="Temperature">{value(atmosphere?.temperatureK, 'K')}</Fact>
            <Fact title="Density">{value(atmosphere?.densityKgPerCubicMetre, 'kg/m³', 5)}</Fact>
            {atmosphere?.minimumHeightKm != null && atmosphere.maximumHeightKm != null &&
              <Fact title="Profile range">{value(atmosphere.minimumHeightKm, 'km')} to {value(atmosphere.maximumHeightKm, 'km')}</Fact>}
          </dl>
          {atmosphere?.source && <p className="muted">{atmosphere.evidence ? `${label(atmosphere.evidence)} · ` : ''}{atmosphere.source}</p>}
          {!!atmosphere?.constituents?.length && (
            <details>
              <summary>Atmospheric composition</summary>
              <dl>{atmosphere.constituents.map((constituent, i) => (
                <Fact title={label(constituent.species)} key={`${constituent.species}:${i}`}>
                  {value(constituent.fraction == null ? null : constituent.fraction * 100, `% · ${label(constituent.basis)}`)}
                </Fact>
              ))}</dl>
            </details>
          )}
        </>
      )}
      {!pressureReference && (
        <>
          <dl>
            {biome && (
              <Fact title="Biome">
                {biome.name}
                {biome.localTemperatureK != null && ` · ${formatNumber(biome.localTemperatureK, 0)} K`}
              </Fact>
            )}
            <Fact title={point.verticalDatum ? `Elevation · ${point.verticalDatum}` : 'Elevation'}>{value(point.namedElevationKm, 'km')}</Fact>
            <Fact title="Surface ellipsoid height">{value(point.ellipsoidHeightKm, 'km')}</Fact>
            <Fact title="Point ellipsoid height">{value(point.heightKm, 'km')}</Fact>
            <Fact title="Clearance above terrain">{value(point.clearanceKm, 'km')}</Fact>
            {point.depthBelowGroundKm != null && <Fact title="Depth below ground">{value(point.depthBelowGroundKm, 'km')}</Fact>}
            <Fact title="Slope">
              {point.slopeDegrees == null ? null : (
                <>{value(point.slopeDegrees, '°')}{point.slopeSpacingKm != null && ` at ${value(point.slopeSpacingKm, 'km')}`}</>
              )}
            </Fact>
            {point.effectiveResolutionKm != null && <Fact title="Effective resolution">{value(point.effectiveResolutionKm, 'km')}</Fact>}
            {point.verticalUncertaintyMetres != null && <Fact title="Vertical uncertainty">{value(point.verticalUncertaintyMetres, 'm')}</Fact>}
          </dl>
          {(point.evidence || point.source) && <p className="muted">{[point.evidence && label(point.evidence), point.source].filter(Boolean).join(' · ')}</p>}
          {point.qualification && <p className="muted">{point.qualification}</p>}
          {water && (
            <details>
              <summary>Hydrography</summary>
              <dl>
                <Fact title="Coverage">{water.coverage ? label(water.coverage) : null}</Fact>
                {point.nearbyRiverName && <Fact title="Mapped river nearby">{point.nearbyRiverName}</Fact>}
                {water.liquid && <Fact title="Liquid">{label(water.liquid)}</Fact>}
                <Fact title="Liquid surface height">{value(water.liquidSurfaceHeightKm, 'km')}</Fact>
                <Fact title="Bed height">{value(water.bedHeightKm, 'km')}</Fact>
                <Fact title="Liquid depth">{value(water.liquidDepthKm, 'km')}</Fact>
                <Fact title="Clearance above liquid">{value(point.clearanceAboveLiquidKm, 'km')}</Fact>
                <Fact title="Clearance above bed">{value(point.clearanceAboveBedKm, 'km')}</Fact>
                {water.iceThicknessKm != null && <Fact title="Ice thickness">{value(water.iceThicknessKm, 'km')}</Fact>}
              </dl>
              {(water.evidence || water.source || water.qualification) && (
                <p className="muted">{[water.evidence && label(water.evidence), water.source, water.qualification].filter(Boolean).join(' · ')}</p>
              )}
            </details>
          )}
          {geology && (
            <details open>
              <summary>Geology and resources</summary>
              {point.bodySurveyLevel === 'None' && geology.occurrences.length === 0
                && <p className="muted">Resource information is unsurveyed here.</p>}
              <SubsurfaceGeologyChart
                geology={geology}
                coordinatesLabel={formatCoordinate(point)}
              />
            </details>
          )}
        </>
      )}
    </div>
  )
}
