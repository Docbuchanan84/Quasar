import { lazy, Suspense, useMemo, useState, type FormEvent } from 'react'
import CampaignPanel from '../CampaignPanel'
import type { SessionVersion } from '../campaigns'
import { formatTime } from '../lab'
import MapBoundary from '../MapBoundary'
import SimulationClock from '../SimulationClock'
import { useVersionedLabSession } from '../useLabSession'
import { GeographyControls, GeographyPointDetails, GeographyPointInput } from './PlanetGeographyInspector'
import { useGeographyMetadata, useGeographyPoint, useTerrainDisplay, type InspectionLocation } from './planetGeography'
import {
  activeMovement, fixtureKinds, formatCoordinate, formatNumber, planetPath, systemLink, workspaceLink,
  type BodyDefinition, type Coordinate, type FixtureKind, type MapDatum, type PlanetaryEntity, type PlanetarySnapshot,
} from './planetary'
import type { TerrainStyle } from './terrainTiles'
import { useBodyDefinition } from './useBodyDefinition'
import earthTexture from './textures/earth.webp'
import marsTexture from './textures/mars.webp'
import './planets.css'

const Map2D = lazy(() => import('./PlanetMap2d'))
const Map3D = lazy(() => import('./PlanetMap3d'))

const surfaceTextures = new Map([
  ['planet-earth', earthTexture],
  ['planet-mars', marsTexture],
])

type PlanetaryCommand = (operation: string, fields?: Record<string, unknown>, expected?: SessionVersion,
  onSnapshot?: (result: PlanetarySnapshot) => void) => Promise<boolean>

const operations = {
  place: 'Confirm placement',
  reposition: 'Confirm reposition',
  move: 'Issue movement order',
} as const

type Draft = SessionVersion & {
  operation: keyof typeof operations
  kind: FixtureKind
  entityId: string
  latitude: string
  longitude: string
  height: string
  depthMetres: string
  heading: string
  speedMetres: string
  terrainRelative: boolean
}

function mapDatum(shape: BodyDefinition['shape']): MapDatum | null {
  if (!shape?.datumId || !shape.equatorialRadiusKm || !shape.polarRadiusKm) return null
  return { ...shape, datumId: shape.datumId, equatorialRadiusKm: shape.equatorialRadiusKm, polarRadiusKm: shape.polarRadiusKm }
}

function draftPoint(draft: Draft | null): Coordinate | null {
  if (!draft?.latitude.trim() || !draft.longitude.trim()) return null
  const latitudeDegrees = Number(draft.latitude)
  const longitudeDegrees = Number(draft.longitude)
  return Number.isFinite(latitudeDegrees) && Math.abs(latitudeDegrees) <= 90 && Number.isFinite(longitudeDegrees)
    ? { latitudeDegrees, longitudeDegrees } : null
}

function fixtureLabel(entity: PlanetaryEntity) {
  return fixtureKinds.find((fixture) => fixture.kind === entity.kind)?.label ?? 'Fixture'
}

function FixtureDetails({ entity, elapsedTicks }: { entity: PlanetaryEntity; elapsedTicks: string }) {
  const movement = activeMovement(entity, elapsedTicks)
  const { lengthMetres, widthMetres, heightMetres } = entity.dimensions
  return (
    <div className="fixture-details">
      <h3>{fixtureLabel(entity)}</h3>
      <dl>
        <div><dt>Latitude, longitude</dt><dd data-testid="fixture-coordinates">{formatCoordinate(entity)}</dd></div>
        <div><dt>Ellipsoid height</dt><dd>{formatNumber(entity.heightKm, 6)} km</dd></div>
        {entity.depthMetres != null && entity.depthMetres > 0 && (
          <div><dt>Subsurface / submerged depth</dt><dd>{formatNumber(entity.depthMetres, 1)} m</dd></div>
        )}
        <div><dt>Placement reference</dt><dd>{entity.terrainRelative ? 'Local terrain' : 'Reference ellipsoid'}</dd></div>
        <div><dt>Heading</dt><dd>{formatNumber(entity.headingDegrees)}°</dd></div>
        <div><dt>Dimensions</dt><dd>{[lengthMetres, widthMetres, heightMetres].map((value) => formatNumber(value)).join(' × ')} m</dd></div>
        {entity.spatialRegion && (
          <div>
            <dt>2D / 3D Overlaps</dt>
            <dd>{entity.overlapping2dEntityIds?.length ?? 0} 2D · {entity.overlapping3dEntityIds?.length ?? 0} 3D</dd>
          </div>
        )}
        <div><dt>Body-relative speed</dt><dd>{formatNumber(entity.speedKmPerSecond * 1000)} m/s</dd></div>
        {movement && <div><dt>Order speed</dt><dd>{formatNumber(movement.referenceSpeedKmPerSecond * 1000)} m/s</dd></div>}
        <div><dt>Order</dt><dd>{movement ? `Moving · arrives at ${formatTime(movement.arrivalTicks)}` : 'Holding position'}</dd></div>
        {movement && <div><dt>Destination</dt><dd>{formatCoordinate({ latitudeDegrees: movement.destinationLatitudeDegrees,
          longitudeDegrees: movement.destinationLongitudeDegrees })}</dd></div>}
      </dl>
    </div>
  )
}

function PlanetaryWorkspace({ definition, datum, snapshot, disabled, online, command }: {
  definition: BodyDefinition
  datum: MapDatum
  snapshot: PlanetarySnapshot
  disabled: boolean
  online: boolean
  command: PlanetaryCommand
}) {
  const [view, setView] = useState<'2d' | '3d'>('2d')
  const [selectedId, setSelectedId] = useState('')
  const [picked, setPicked] = useState<InspectionLocation | null>(null)
  const [draft, setDraft] = useState<Draft | null>(null)
  const [style, setStyle] = useState<Omit<TerrainStyle, 'intervalMetres'>>({ layer: 'imagery', contours: false, bathymetry: false })
  const [interval, setInterval] = useState<number | null>(null)
  const selected = snapshot.entities.find((entity) => entity.id === selectedId)
  const selectedMovement = selected && activeMovement(selected, snapshot.elapsedTicks)
  const orderTarget = selectedMovement ? { latitudeDegrees: selectedMovement.destinationLatitudeDegrees,
    longitudeDegrees: selectedMovement.destinationLongitudeDegrees } : null
  const supportedKinds = fixtureKinds.filter((fixture) => definition.placement[fixture.kind])
  const paused = !snapshot.running
  const stale = !!draft && (draft.revision !== snapshot.revision || draft.instanceId !== snapshot.instanceId)
  const target = draft ? draftPoint(draft) : picked ?? orderTarget
  const MapView = view === '2d' ? Map2D : Map3D
  const textureUrl = surfaceTextures.get(definition.bodyId)
  const geography = useGeographyMetadata(definition.bodyId, snapshot.instanceId, online)
  const metadata = geography?.value
  const pointLocation = picked ?? (paused ? selected : null) ?? null
  const point = useGeographyPoint(definition.bodyId, snapshot.instanceId, metadata?.version, pointLocation, online)
  const terrain = useTerrainDisplay(
    definition.bodyId,
    metadata,
    online,
    datum.equatorialRadiusKm,
    style,
    interval,
    undefined,
    { hasStaticPhoto: Boolean(textureUrl) },
  )
  const pressureReference = datum.kind === 'pressureLevel'

  function select(id: string) {
    setSelectedId(id)
    setPicked(null)
  }

  function pick(point: Coordinate) {
    if (draft) {
      if (stale || !paused || disabled) return
      setDraft({ ...draft, latitude: String(point.latitudeDegrees), longitude: String(point.longitudeDegrees) })
    } else {
      setSelectedId('')
      setPicked({ ...point, heightKm: picked?.heightKm ?? 0, depthKm: picked?.depthKm })
    }
  }

  function openDraft(operation: Draft['operation']) {
    const entity = operation === 'place' ? undefined : selected
    const kind = entity?.kind ?? supportedKinds[0]?.kind
    if (!kind) return
    const meta = fixtureKinds.find((f) => f.kind === kind)
    const point = operation === 'move' ? null : entity ?? picked
    const terrainRelative = entity?.terrainRelative ?? (entity ? false : !!metadata?.hasTerrain)
    setDraft({
      operation, kind, entityId: entity?.id ?? '', instanceId: snapshot.instanceId, revision: snapshot.revision,
      latitude: point ? String(point.latitudeDegrees) : '',
      longitude: point ? String(point.longitudeDegrees) : '',
      height: String(kind === 'atmosphericVehicle' ? (terrainRelative ? 1 : entity?.heightKm ?? 1) : 0),
      depthMetres: String(entity?.depthMetres ?? meta?.defaultDepthMetres ?? 0),
      heading: String(entity?.headingDegrees ?? 0),
      speedMetres: String(kind === 'groundVehicle' || kind === 'tankCompany' ? 10 : 100),
      terrainRelative,
    })
  }

  async function commit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const point = draftPoint(draft)
    if (!draft || !point || stale || disabled || !paused) return
    const meta = fixtureKinds.find((f) => f.kind === draft.kind)
    const placement = draft.operation === 'place' ? { kind: draft.kind } : { entityId: draft.entityId }
    const dynamics = draft.operation === 'move'
      ? { speedKmPerSecond: Number(draft.speedMetres) / 1000 }
      : {
          heightKm: draft.kind === 'atmosphericVehicle' ? Number(draft.height) : 0,
          headingDegrees: Number(draft.heading),
          ...(meta?.allowDepth ? { depthMetres: Number(draft.depthMetres) } : {}),
        }
    const succeeded = await command(draft.operation, { ...point, ...placement, ...dynamics, terrainRelative: draft.terrainRelative }, draft, (result) => {
      if (result.editedEntityId) select(result.editedEntityId)
    })
    if (succeeded) setDraft(null)
  }

  return (
    <div className="workspace planetary-workspace">
      <section className="map-panel" aria-label="Planetary display">
        <div className="panel-heading">
          <h1>{definition.name}</h1>
          <div className="view-switch" aria-label="Planetary map view">
            <button type="button" aria-pressed={view === '2d'} onClick={() => setView('2d')}>2D</button>
            <button type="button" aria-pressed={view === '3d'} onClick={() => setView('3d')}>3D</button>
          </div>
        </div>
        {metadata?.hasTerrain && (
          <GeographyControls metadata={metadata} style={style} onStyle={setStyle} manualInterval={interval}
            onInterval={setInterval} intervalMetres={terrain.intervalMetres} minContour={terrain.minContour}
            loading={terrain.loading} error={terrain.error} retry={terrain.retry} />
        )}
        <div className="map-viewport">
          <MapBoundary key={view}>
            <Suspense fallback={<p className="loading">Loading planetary map…</p>}>
              <MapView datum={datum} textureUrl={textureUrl} terrain={terrain.display} entities={snapshot.entities} selectedId={selectedId}
                target={target} choosingPoint={!!draft} onSelect={select} onPoint={pick} />
            </Suspense>
          </MapBoundary>
        </div>
        <div className="map-footer planetary-map-footer">
          <span>{view === '2d' ? 'Equirectangular · north up · grid every 30°' : 'Reference ellipsoid · grid every 30°'}</span>
          {textureUrl && <a href="https://www.solarsystemscope.com/textures/" target="_blank" rel="noreferrer">
            Imagery by Solar System Scope (CC BY 4.0)
          </a>}
          {target && (
            <output data-testid="point-coordinates">{formatCoordinate(target)}</output>
          )}
        </div>
        <div className="map-footer planetary-map-footer">
          <span>Latitude north-positive · longitude east-positive · {pressureReference ? '1-bar reference level' : 'ellipsoid heights'}</span>
          <small>{datum.datumId}</small>
        </div>
      </section>
      <aside className="inspector" aria-label="Planetary inspection and fixtures">
        <div className="details-body fixture-panel">
          {(supportedKinds.length > 0 || !!snapshot.entities.length) && <h2>Fixtures</h2>}
          {snapshot.entities.length > 0 && (
            <ul className="fixture-roster">
              {snapshot.entities.map((entity, index) => (
                <li key={entity.id}>
                  <button type="button" disabled={!!draft} aria-pressed={entity.id === selectedId}
                    onClick={() => select(entity.id)}>{fixtureLabel(entity)} {index + 1}</button>
                </li>
              ))}
            </ul>
          )}
          {selected && <FixtureDetails entity={selected} elapsedTicks={snapshot.elapsedTicks} />}
          {!paused && supportedKinds.length > 0 && <p className="muted">Stop time to place or edit fixtures.</p>}
          {!draft && supportedKinds.length > 0 && (
            <div className="order-buttons">
              <button type="button" disabled={disabled || !paused} className="primary" onClick={() => openDraft('place')}>Place fixture</button>
              {selected && <button type="button" disabled={disabled || !paused} onClick={() => openDraft('reposition')}>Reposition</button>}
              {selected && selected.kind !== 'installation' && selected.kind !== 'surfaceFacility' && selected.kind !== 'subterraneanFacility' && (
                <button type="button" disabled={disabled || !paused} onClick={() => openDraft('move')}>Set destination</button>
              )}
              {selected && (
                <button
                  type="button"
                  disabled={disabled || !paused}
                  onClick={() => void command('remove', { entityId: selected.id }, snapshot, () => setSelectedId(''))}
                >
                  Remove
                </button>
              )}
            </div>
          )}
          {draft && (
            <form className="fixture-draft" onSubmit={(event) => void commit(event)}>
              <p>Tap the map or enter coordinates.</p>
              {stale && <p role="alert">Campaign state changed. Cancel this edit and start again.</p>}
              <fieldset disabled={disabled || stale || !paused}>
                <legend>{draft.operation === 'move' ? 'Movement destination' : draft.operation === 'place' ? 'Placement' : 'New position'}</legend>
                {draft.operation === 'place' && (
                  <label>Fixture type
                    <select aria-label="Fixture type" value={draft.kind} onChange={(event) => {
                      const kind = event.target.value as FixtureKind
                      const meta = fixtureKinds.find((f) => f.kind === kind)
                      setDraft({
                        ...draft,
                        kind,
                        height: kind === 'atmosphericVehicle' ? '1' : '0',
                        depthMetres: String(meta?.defaultDepthMetres ?? 0),
                      })
                    }}>
                      {supportedKinds.map((fixture) => <option key={fixture.kind} value={fixture.kind}>{fixture.label}</option>)}
                    </select>
                  </label>
                )}
                <label>Latitude (°)
                  <input type="number" min={-90} max={90} step="any" required value={draft.latitude}
                    onChange={(event) => setDraft({ ...draft, latitude: event.target.value })} />
                </label>
                <label>Longitude (°)
                  <input type="number" step="any" required value={draft.longitude}
                    onChange={(event) => setDraft({ ...draft, longitude: event.target.value })} />
                </label>
                {draft.operation !== 'move' && metadata?.hasTerrain && (
                  <label className="geography-check">
                    <input type="checkbox" checked={draft.terrainRelative} onChange={(event) => setDraft({
                      ...draft, terrainRelative: event.target.checked,
                      height: draft.kind === 'atmosphericVehicle' ? '1' : '0',
                    })} />
                    Place relative to terrain
                  </label>
                )}
                {draft.operation === 'move' ? (
                  <>
                    {draft.terrainRelative && <p>The host checks this route against terrain.</p>}
                    <label>Reference speed (m/s)
                      <input type="number" min={0} step="any" required value={draft.speedMetres}
                        onChange={(event) => setDraft({ ...draft, speedMetres: event.target.value })} />
                    </label>
                  </>
                ) : (
                  <>
                    {draft.kind === 'atmosphericVehicle' && (
                      <label>{draft.terrainRelative ? 'Clearance above terrain (km)' : 'Ellipsoid height (km)'}
                        <input type="number" min={0} step="any" required value={draft.height}
                          onChange={(event) => setDraft({ ...draft, height: event.target.value })} />
                      </label>
                    )}
                    {(draft.kind === 'submarine' || draft.kind === 'subterraneanFacility') && (
                      <label>{draft.kind === 'submarine' ? 'Submersion depth (m)' : 'Burial depth (m)'}
                        <input type="number" min={draft.kind === 'submarine' ? 20 : 10} max={draft.kind === 'submarine' ? 6000 : 10000} step="any" required value={draft.depthMetres}
                          onChange={(event) => setDraft({ ...draft, depthMetres: event.target.value })} />
                      </label>
                    )}
                    <label>Heading (° clockwise from north)
                      <input type="number" step="any" required value={draft.heading}
                        onChange={(event) => setDraft({ ...draft, heading: event.target.value })} />
                    </label>
                  </>
                )}
                <button type="submit" className="primary" disabled={!draftPoint(draft)}>{operations[draft.operation]}</button>
              </fieldset>
              <button type="button" onClick={() => setDraft(null)} disabled={disabled && !stale}>Cancel edit</button>
            </form>
          )}
          {supportedKinds.length === 0 && <p className="muted">Fixture placement is unavailable on {definition.name}.</p>}
          <section className="geography-inspection" aria-label="Geography point inspector">
            <h2>Point inspection</h2>
            {geography?.error && <p role="status">{geography.error}</p>}
            {metadata && !metadata.hasTerrain && !pressureReference && (
              <p className="muted">Terrain is unavailable for this campaign.</p>
            )}
            {!pointLocation && <p className="muted">Tap the map to inspect a location.</p>}
            {pointLocation && metadata && !point && online && <p role="status">Reading location…</p>}
            {point?.error && <p role="status">{point.error}</p>}
            {point?.value && <GeographyPointDetails point={point.value} pressureReference={pressureReference} />}
            <details>
              <summary>Enter coordinates</summary>
              <GeographyPointInput key={picked ? `${picked.latitudeDegrees}:${picked.longitudeDegrees}:${picked.heightKm}:${picked.depthKm}` : 'coordinates'}
                selected={pointLocation} isPressureReference={pressureReference} onInspect={(location) => {
                  setSelectedId('')
                  setPicked(location)
                }} />
            </details>
          </section>
        </div>
      </aside>
    </div>
  )
}

export default function PlanetWorkspace({ bodyId }: { bodyId: string }) {
  const path = planetPath(bodyId)
  const session = useVersionedLabSession<PlanetarySnapshot>({
    snapshotPath: path,
    commandPath: (operation) => operation in operations ? `${path}/commands` : '/api/lab/commands',
  })
  const { snapshot, status, online, pending, notice, scopeNotice, refresh, command } = session
  const body = useBodyDefinition(bodyId, snapshot?.instanceId ?? '', online)
  const shape = body.definition?.shape ?? null
  const datum = useMemo(() => mapDatum(shape), [shape])
  const disabled = !online || pending

  return (
    <main>
      <header className="masthead">
        <span className="brand">QUASAR</span>
        <span className={`connection ${online ? 'connected' : ''}`} role="status">
          {online ? 'HOST CONNECTED' : 'CONNECTING / OFFLINE'}
        </span>
      </header>
      <nav aria-label="Planetary navigation" className="planet-navigation">
        <a href={systemLink(bodyId)} className="planet-link">← System Lab</a>
        {bodyId !== 'planet-geography-test' && <a href={workspaceLink('planet-geography-test')} className="planet-link">Fictional terrain showcase</a>}
      </nav>
      <CampaignPanel status={status} online={online} pending={pending} message={session.campaignMessage} onAction={session.campaignAction} />
      {(notice || scopeNotice || !online) && (
        <div className="notice" role="alert">
          {notice || scopeNotice || 'Waiting for the authoritative host. Orders are disabled.'}
          <button onClick={() => void refresh()}>Refresh state</button>
        </div>
      )}
      {online && !status?.campaign && <p className="muted">Open a campaign to inspect this body.</p>}
      {snapshot && (
        <>
          <SimulationClock clock={snapshot} elapsedTicks={snapshot.elapsedTicks} disabled={disabled} pending={pending} command={command} />
          {body.definition ? (
            datum ? (
              <PlanetaryWorkspace key={`${snapshot.instanceId}:${bodyId}`} definition={body.definition} datum={datum}
                snapshot={snapshot} disabled={disabled} online={online} command={command} />
            ) : <p className="muted">Planetary inspection is unavailable on {body.definition.name}.</p>
          ) : (
            <div className="notice" role="status">
              {body.error ?? 'Loading body reference geometry…'}
              {body.error && <button onClick={body.refresh}>Refresh body</button>}
            </div>
          )}
        </>
      )}
    </main>
  )
}
