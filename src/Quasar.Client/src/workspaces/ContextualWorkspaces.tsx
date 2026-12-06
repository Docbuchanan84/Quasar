import { lazy, Suspense, useCallback, useEffect, useMemo, useState } from 'react'
import MapBoundary from '../MapBoundary.tsx'
import { GeographyControls, GeographyPointDetails } from '../planets/PlanetGeographyInspector.tsx'
import {
  useGeographyMetadata,
  useGeographyPoint,
  useTerrainDisplay,
  type InspectionLocation,
} from '../planets/planetGeography.ts'
import {
  formatCoordinate,
  formatNumber,
  mvpFixtureKinds,
  type Coordinate,
  type MapDatum,
  type MvpFixtureKind,
  type PlanetaryEntity,
  type PlanetaryPlacementEvaluation,
} from '../planets/planetary.ts'
import type { TerrainStyle } from '../planets/terrainTiles.ts'
import earthTexture from '../planets/textures/earth.webp'
import marsTexture from '../planets/textures/mars.webp'
import {
  buildScopedGeographyEndpoint,
  type ScopedBodyDefinition,
  type UniverseMode,
} from '../galaxy-lab/universeApi.ts'
import type { MapStarSystemItem, MapSystemData } from '../map-multiscale/mapDataTypes.ts'
import { KM_PER_AU } from '../map-multiscale/precision.ts'
import {
  objectRefKey,
  type CampaignFamily,
  type GlobalObjectRef,
} from '../map-multiscale/types.ts'
import {
  shellApi,
  type ScopedPlanetaryEntityView,
  type ScopedSystemDefinitionWithFrame,
} from '../shell/shellApi.ts'
import type { LegacyControlsBundle } from '../shell/UniversalInspector.tsx'
import SpacecraftInspector from '../SpacecraftInspector.tsx'
import CoursePanel from '../CoursePanel.tsx'
import '../planets/planets.css'

const LegacyPlanetWorkspace = lazy(() => import('../planets/PlanetWorkspace.tsx'))
const PlanetMap2d = lazy(() => import('../planets/PlanetMap2d.tsx'))
const PlanetMap3d = lazy(() => import('../planets/PlanetMap3d.tsx'))

function toMapEntity(item: ScopedPlanetaryEntityView): PlanetaryEntity {
  return {
    id: item.id,
    kind: item.kind,
    label: item.label,
    latitudeDegrees: item.latitudeDegrees,
    longitudeDegrees: item.longitudeDegrees,
    heightKm: item.heightKm,
    depthMetres: item.depthMetres,
    headingDegrees: item.headingDegrees,
    dimensions: {
      lengthMetres: item.dimensions.lengthMetres,
      widthMetres: item.dimensions.widthMetres,
      heightMetres: item.dimensions.heightMetres,
    },
    speedKmPerSecond: 0,
    bodyFixedState: {
      positionKm: item.spatialRegion.bodyFixedCenterKm,
      velocityKmPerSecond: { x: 0, y: 0, z: 0 },
    },
    spatialRegion: item.spatialRegion,
    overlapping2dEntityIds: [...item.overlapping2dEntityIds],
    overlapping3dEntityIds: [...item.overlapping3dEntityIds],
    movement: null,
  }
}

function SeededBodyGeographyPanel({
  system,
  body,
  instanceId,
  revision,
  running,
  mode,
  observerId,
  onRevisionBump,
}: {
  readonly system: Pick<MapStarSystemItem, 'systemId' | 'displayName' | 'sectorHint'>
  readonly body: ScopedBodyDefinition
  readonly instanceId: string
  readonly revision: number
  readonly running: boolean
  readonly mode: UniverseMode
  readonly observerId: string
  readonly onRevisionBump?: (nextRevision: number) => void
}) {
  const [view, setView] = useState<'2d' | '3d'>('2d')
  const [style, setStyle] = useState<Omit<TerrainStyle, 'intervalMetres'>>({
    layer: 'imagery',
    contours: true,
    bathymetry: false,
  })
  const [manualInterval, setManualInterval] = useState<number | null>(null)
  const [inspectLocation, setInspectLocation] = useState<InspectionLocation | null>({
    latitudeDegrees: 0,
    longitudeDegrees: 0,
    heightKm: 0,
    depthKm: 5,
  })

  // Surface placement state
  const [placedEntities, setPlacedEntities] = useState<readonly ScopedPlanetaryEntityView[]>([])
  const [supportsPlacement, setSupportsPlacement] = useState(false)
  const [selectedEntityId, setSelectedEntityId] = useState('')
  const [draftKind, setDraftKind] = useState<MvpFixtureKind>('tankCompany')
  const [draftHeading, setDraftHeading] = useState('0')
  const [draftDepth, setDraftDepth] = useState('80')
  const [draftLabel, setDraftLabel] = useState('')
  const [validation, setValidation] = useState<PlanetaryPlacementEvaluation | null>(null)
  const [validating, setValidating] = useState(false)
  const [placementBusy, setPlacementBusy] = useState(false)
  const [placementMessage, setPlacementMessage] = useState<string | null>(null)
  const [placementError, setPlacementError] = useState<string | null>(null)

  const selectedArchetype = mvpFixtureKinds.find((k) => k.kind === draftKind) ?? mvpFixtureKinds[0]

  const endpoint = useMemo(
    () =>
      buildScopedGeographyEndpoint(
        {
          systemId: system.systemId,
          sectorX: system.sectorHint.x,
          sectorY: system.sectorHint.y,
          sectorZ: system.sectorHint.z,
        },
        body.localId,
        mode,
        observerId,
      ),
    [system, body.localId, mode, observerId],
  )

  const staticTextureUrl =
    system.systemId === 'authored/sol'
      ? body.localId === 'planet-earth'
        ? earthTexture
        : body.localId === 'planet-mars'
          ? marsTexture
          : undefined
      : undefined

  const metadataResult = useGeographyMetadata(body.localId, instanceId, true, endpoint)
  const metadata = metadataResult?.value ?? null
  const terrain = useTerrainDisplay(
    body.localId,
    metadata,
    true,
    body.radiusKm,
    style,
    manualInterval,
    endpoint,
    {
      environmentClass: body.environmentClass,
      surfaceTemperatureK: body.estimatedSurfaceTemperatureK ?? body.equilibriumTemperatureK,
      hasStaticPhoto: Boolean(staticTextureUrl),
    },
  )
  const pointResult = useGeographyPoint(
    body.localId,
    instanceId,
    metadata?.version,
    inspectLocation,
    true,
    endpoint,
  )

  // Fetch placed entities on this body
  useEffect(() => {
    const controller = new AbortController()
    void shellApi
      .getPlanetaryEntities(mode, observerId, system.systemId, body.localId, system.sectorHint, controller.signal)
      .then((res) => {
        setPlacedEntities(res.entities)
        setSupportsPlacement(res.supportsPlacement)
      })
      .catch(() => {
        if (!controller.signal.aborted) {
          setPlacedEntities([])
          setSupportsPlacement(false)
        }
      })
    return () => controller.abort()
  }, [mode, observerId, system.systemId, system.sectorHint, body.localId, instanceId])

  // Live placement validation whenever coordinate, kind, heading, or depth changes
  const latDeg = inspectLocation?.latitudeDegrees ?? 0
  const lonDeg = inspectLocation?.longitudeDegrees ?? 0
  const parsedHeading = Number(draftHeading)
  const parsedDepth = Number(draftDepth)
  const canValidate =
    supportsPlacement &&
    Boolean(metadata?.hasTerrain) &&
    Number.isFinite(latDeg) &&
    Math.abs(latDeg) <= 90 &&
    Number.isFinite(lonDeg)

  useEffect(() => {
    if (!canValidate) return
    let cancelled = false
    const timer = window.setTimeout(() => {
      if (!cancelled) setValidating(true)
      void shellApi
        .validatePlanetaryPlacement(mode, observerId, {
          systemId: system.systemId,
          bodyId: body.localId,
          kind: draftKind,
          latitudeDegrees: latDeg,
          longitudeDegrees: lonDeg,
          headingDegrees: Number.isFinite(parsedHeading) ? parsedHeading : 0,
          depthMetres: selectedArchetype.allowDepth && Number.isFinite(parsedDepth) ? parsedDepth : undefined,
          sectorX: system.sectorHint.x,
          sectorY: system.sectorHint.y,
          sectorZ: system.sectorHint.z,
        })
        .then((res) => {
          if (!cancelled) {
            setValidation(res)
            setValidating(false)
          }
        })
        .catch(() => {
          if (!cancelled) {
            setValidation(null)
            setValidating(false)
          }
        })
    }, 140)
    return () => {
      cancelled = true
      window.clearTimeout(timer)
    }
  }, [
    canValidate,
    mode,
    observerId,
    system.systemId,
    system.sectorHint.x,
    system.sectorHint.y,
    system.sectorHint.z,
    body.localId,
    draftKind,
    latDeg,
    lonDeg,
    parsedHeading,
    parsedDepth,
    selectedArchetype.allowDepth,
    placedEntities.length,
  ])

  const activeValidation = canValidate ? validation : null

  const datum: MapDatum = useMemo(
    () => ({
      datumId: metadata?.verticalDatum ?? `${body.localId}-datum`,
      kind: body.hasSolidSurface ? 'SolidSurface' : 'AtmosphericPressureLevel',
      equatorialRadiusKm: Math.max(1, body.radiusKm),
      polarRadiusKm: Math.max(1, body.radiusKm),
    }),
    [body.hasSolidSurface, body.localId, body.radiusKm, metadata?.verticalDatum],
  )

  const mapEntities = useMemo(() => placedEntities.map(toMapEntity), [placedEntities])
  const selectedEntity = placedEntities.find((e) => e.id === selectedEntityId) ?? null

  const handlePoint = useCallback((coord: Coordinate) => {
    setSelectedEntityId('')
    setInspectLocation({ ...coord, heightKm: 0, depthKm: 5 })
  }, [])

  const handleSelectEntity = useCallback((id: string) => {
    setSelectedEntityId(id)
    const found = placedEntities.find((e) => e.id === id)
    if (found) {
      setInspectLocation({
        latitudeDegrees: found.latitudeDegrees,
        longitudeDegrees: found.longitudeDegrees,
        heightKm: found.heightKm,
        depthKm: 5,
      })
    }
  }, [placedEntities])

  const handleSelectKind = (kind: MvpFixtureKind) => {
    setDraftKind(kind)
    setPlacementError(null)
    setPlacementMessage(null)
    const meta = mvpFixtureKinds.find((k) => k.kind === kind)
    if (meta?.allowDepth) {
      setDraftDepth(String(meta.defaultDepthMetres))
    }
  }

  const handlePlace = async () => {
    if (!supportsPlacement || running || placementBusy || !activeValidation?.isValid) return
    setPlacementBusy(true)
    setPlacementError(null)
    setPlacementMessage(null)
    try {
      const res = await shellApi.placePlanetaryEntity(mode, observerId, {
        instanceId,
        revision,
        systemId: system.systemId,
        bodyId: body.localId,
        kind: draftKind,
        latitudeDegrees: latDeg,
        longitudeDegrees: lonDeg,
        headingDegrees: Number.isFinite(parsedHeading) ? parsedHeading : 0,
        depthMetres: selectedArchetype.allowDepth && Number.isFinite(parsedDepth) ? parsedDepth : undefined,
        label: draftLabel.trim() || undefined,
        sectorX: system.sectorHint.x,
        sectorY: system.sectorHint.y,
        sectorZ: system.sectorHint.z,
      })
      setPlacedEntities(res.entities)
      onRevisionBump?.(res.revision)
      if (res.editedEntityId) setSelectedEntityId(res.editedEntityId)
      setDraftLabel('')
      setPlacementMessage(`Placed ${selectedArchetype.label} at ${formatCoordinate({ latitudeDegrees: latDeg, longitudeDegrees: lonDeg })}.`)
    } catch (err) {
      setPlacementError(err instanceof Error ? err.message : 'Placement failed.')
    } finally {
      setPlacementBusy(false)
    }
  }

  const handleRemove = async (entityId: string) => {
    if (running || placementBusy) return
    setPlacementBusy(true)
    setPlacementError(null)
    setPlacementMessage(null)
    try {
      const res = await shellApi.removePlanetaryEntity(mode, observerId, {
        instanceId,
        revision,
        systemId: system.systemId,
        bodyId: body.localId,
        entityId,
        sectorX: system.sectorHint.x,
        sectorY: system.sectorHint.y,
        sectorZ: system.sectorHint.z,
      })
      setPlacedEntities(res.entities)
      onRevisionBump?.(res.revision)
      if (selectedEntityId === entityId) setSelectedEntityId('')
      setPlacementMessage('Removed placed entity.')
    } catch (err) {
      setPlacementError(err instanceof Error ? err.message : 'Removal failed.')
    } finally {
      setPlacementBusy(false)
    }
  }

  const MapView = view === '2d' ? PlanetMap2d : PlanetMap3d

  return (
    <div className="shell-card">
      <div className="shell-row">
        <div>
          <h3 style={{ margin: 0 }}>
            {body.name} · {body.environmentClass ?? body.kind}
          </h3>
          <span className="muted" style={{ fontSize: '0.8rem' }}>
            {system.displayName} · Radius {body.radiusKm.toFixed(1)} km ·{' '}
            {body.hasSolidSurface ? 'Solid surface' : '1 bar atmospheric pressure reference'}
          </span>
        </div>
        <div className="ms-segmented" role="group" aria-label="Surface projection">
          <button type="button" className={view === '2d' ? 'active' : ''} onClick={() => setView('2d')}>
            2D Surface
          </button>
          <button type="button" className={view === '3d' ? 'active' : ''} onClick={() => setView('3d')}>
            3D Globe
          </button>
        </div>
      </div>

      {metadataResult?.error && (
        <div className="shell-error" role="alert">
          {metadataResult.error} (Survey this world or switch to Developer Omniscient in Developer Tools to inspect.)
        </div>
      )}

      {metadata && (
        <GeographyControls
          metadata={metadata}
          style={style}
          onStyle={setStyle}
          manualInterval={manualInterval}
          onInterval={setManualInterval}
          intervalMetres={terrain.intervalMetres}
          minContour={terrain.minContour}
          loading={terrain.loading}
          error={terrain.error}
          retry={terrain.retry}
        />
      )}

      {metadata?.hasTerrain ? (
        <div style={{ position: 'relative', height: 420, borderRadius: 6, overflow: 'hidden', border: '1px solid #1e3548' }}>
          <MapBoundary key={view}>
            <Suspense fallback={<div className="ms-loading">Loading {view.toUpperCase()} planetary view…</div>}>
              <MapView
                datum={datum}
                textureUrl={staticTextureUrl}
                terrain={terrain.display}
                entities={mapEntities}
                selectedId={selectedEntityId}
                target={inspectLocation}
                choosingPoint={false}
                onSelect={handleSelectEntity}
                onPoint={handlePoint}
              />
            </Suspense>
          </MapBoundary>
        </div>
      ) : (
        <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
          {metadata
            ? 'No solid surface terrain for this body (atmospheric pressure-level world).'
            : 'Loading planetary geography metadata…'}
        </p>
      )}

      {supportsPlacement && metadata?.hasTerrain && (
        <section
          aria-label="Surface placement"
          style={{
            marginTop: '0.75rem',
            padding: '0.75rem',
            borderRadius: 6,
            border: '1px solid #21384b',
            background: '#0b1722',
            display: 'flex',
            flexDirection: 'column',
            gap: '0.6rem',
          }}
        >
          <div className="shell-row" style={{ alignItems: 'center' }}>
            <div>
              <strong style={{ fontSize: '0.92rem' }}>Surface Placement</strong>
              <span className="muted" style={{ fontSize: '0.76rem', marginLeft: '0.45rem' }}>
                Tap the map for finely pointed placement (zoom in to see 2D footprints)
              </span>
            </div>
            {running && (
              <span style={{ fontSize: '0.75rem', color: '#f0b86e' }}>Pause clock to place or remove</span>
            )}
          </div>

          <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.35rem' }} role="group" aria-label="Unit or facility archetype">
            {mvpFixtureKinds.map((item) => {
              const active = draftKind === item.kind
              const hex = `#${item.color.toString(16).padStart(6, '0')}`
              return (
                <button
                  key={item.kind}
                  type="button"
                  className={`shell-btn ${active ? 'primary' : ''}`}
                  style={{ fontSize: '0.78rem', padding: '0.32rem 0.58rem', display: 'inline-flex', alignItems: 'center', gap: '0.35rem' }}
                  onClick={() => handleSelectKind(item.kind)}
                >
                  <span style={{ width: 9, height: 9, borderRadius: 2, background: hex, display: 'inline-block' }} />
                  {item.label}
                </button>
              )
            })}
          </div>

          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(120px, 1fr))', gap: '0.45rem' }}>
            <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem', fontSize: '0.76rem', color: '#8fb1ca' }}>
              Latitude (°)
              <input
                className="shell-input"
                type="number"
                min={-90}
                max={90}
                step="any"
                value={Number.isFinite(latDeg) ? latDeg.toFixed(5) : '0'}
                onChange={(e) => {
                  const v = Number(e.target.value)
                  if (Number.isFinite(v)) setInspectLocation({ latitudeDegrees: Math.max(-90, Math.min(90, v)), longitudeDegrees: lonDeg, heightKm: 0, depthKm: 5 })
                }}
              />
            </label>
            <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem', fontSize: '0.76rem', color: '#8fb1ca' }}>
              Longitude (°)
              <input
                className="shell-input"
                type="number"
                step="any"
                value={Number.isFinite(lonDeg) ? lonDeg.toFixed(5) : '0'}
                onChange={(e) => {
                  const v = Number(e.target.value)
                  if (Number.isFinite(v)) setInspectLocation({ latitudeDegrees: latDeg, longitudeDegrees: v, heightKm: 0, depthKm: 5 })
                }}
              />
            </label>
            <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem', fontSize: '0.76rem', color: '#8fb1ca' }}>
              Heading (°)
              <input
                className="shell-input"
                type="number"
                min={0}
                max={360}
                step="any"
                value={draftHeading}
                onChange={(e) => setDraftHeading(e.target.value)}
              />
            </label>
            {selectedArchetype.allowDepth && (
              <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem', fontSize: '0.76rem', color: '#8fb1ca' }}>
                {draftKind === 'submarine' ? 'Submersion depth (m)' : 'Burial depth (m)'}
                <input
                  className="shell-input"
                  type="number"
                  min={selectedArchetype.minDepthMetres}
                  max={selectedArchetype.maxDepthMetres}
                  step="any"
                  value={draftDepth}
                  onChange={(e) => setDraftDepth(e.target.value)}
                />
              </label>
            )}
            <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem', fontSize: '0.76rem', color: '#8fb1ca' }}>
              Label (optional)
              <input
                className="shell-input"
                type="text"
                placeholder={selectedArchetype.label}
                value={draftLabel}
                onChange={(e) => setDraftLabel(e.target.value)}
              />
            </label>
          </div>

          {selectedArchetype.allowDepth && (
            <label style={{ display: 'flex', alignItems: 'center', gap: '0.6rem', fontSize: '0.75rem', color: '#8fb1ca' }}>
              <span>Depth slider</span>
              <input
                type="range"
                style={{ flex: 1 }}
                min={selectedArchetype.minDepthMetres}
                max={Math.min(selectedArchetype.maxDepthMetres, draftKind === 'submarine' ? 2000 : 1500)}
                step={10}
                value={Number.isFinite(parsedDepth) ? Math.min(draftKind === 'submarine' ? 2000 : 1500, Math.max(selectedArchetype.minDepthMetres, parsedDepth)) : selectedArchetype.defaultDepthMetres}
                onChange={(e) => setDraftDepth(e.target.value)}
              />
              <span>{Number.isFinite(parsedDepth) ? `${formatNumber(parsedDepth, 0)} m` : '—'}</span>
            </label>
          )}

          {activeValidation && (
            <div
              role="status"
              style={{
                padding: '0.45rem 0.65rem',
                borderRadius: 5,
                fontSize: '0.8rem',
                border: `1px solid ${activeValidation.isValid ? '#2a6f56' : '#7b3939'}`,
                background: activeValidation.isValid ? '#102920' : '#291518',
                color: activeValidation.isValid ? '#9ce6c7' : '#f4a8a8',
              }}
            >
              <strong>{activeValidation.isValid ? '✓ Eligible' : '✗ Blocked'}:</strong> {activeValidation.reason}
              {activeValidation.spatialRegion && (
                <span style={{ display: 'block', fontSize: '0.73rem', color: '#9ab9cf', marginTop: '0.2rem' }}>
                  Region: {formatNumber(activeValidation.spatialRegion.lengthMetres, 0)} × {formatNumber(activeValidation.spatialRegion.widthMetres, 0)} × {formatNumber(activeValidation.spatialRegion.heightMetres, 0)} m
                  {' · '}Vertical span {formatNumber(activeValidation.spatialRegion.bottomHeightKm * 1000, 0)} m to {formatNumber(activeValidation.spatialRegion.topHeightKm * 1000, 0)} m
                </span>
              )}
            </div>
          )}
          {!activeValidation && validating && (
            <p className="muted" style={{ margin: 0, fontSize: '0.76rem' }}>Validating placement site…</p>
          )}

          <div style={{ display: 'flex', alignItems: 'center', gap: '0.5rem', flexWrap: 'wrap' }}>
            <button
              type="button"
              className="shell-btn primary"
              disabled={running || placementBusy || !activeValidation?.isValid}
              onClick={() => void handlePlace()}
            >
              {placementBusy ? 'Placing…' : `Place ${selectedArchetype.label}`}
            </button>
            <span className="muted" style={{ fontSize: '0.75rem' }}>
              Requires: {selectedArchetype.domain}
            </span>
          </div>

          {placementMessage && <p style={{ margin: 0, fontSize: '0.78rem', color: '#87e4bd' }}>{placementMessage}</p>}
          {placementError && <p role="alert" style={{ margin: 0, fontSize: '0.78rem', color: '#f4a8a8' }}>{placementError}</p>}

          {placedEntities.length > 0 && (
            <div style={{ borderTop: '1px solid #1e3548', paddingTop: '0.55rem' }}>
              <strong style={{ fontSize: '0.82rem', display: 'block', marginBottom: '0.4rem' }}>
                Placed on {body.name} ({placedEntities.length})
              </strong>
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem' }}>
                {placedEntities.map((item) => {
                  const isSel = item.id === selectedEntityId
                  const meta = mvpFixtureKinds.find((k) => k.kind === item.kind)
                  const hex = meta ? `#${meta.color.toString(16).padStart(6, '0')}` : '#87e4bd'
                  return (
                    <div
                      key={item.id}
                      style={{
                        display: 'flex',
                        alignItems: 'center',
                        justifyContent: 'space-between',
                        gap: '0.5rem',
                        flexWrap: 'wrap',
                        padding: '0.4rem 0.55rem',
                        borderRadius: 5,
                        border: `1px solid ${isSel ? '#5e9ec7' : '#1b3042'}`,
                        background: isSel ? '#122638' : '#0e1c28',
                      }}
                    >
                      <button
                        type="button"
                        onClick={() => handleSelectEntity(item.id)}
                        style={{
                          background: 'none',
                          border: 'none',
                          color: 'inherit',
                          textAlign: 'left',
                          padding: 0,
                          cursor: 'pointer',
                          flex: 1,
                          minWidth: 160,
                        }}
                      >
                        <div style={{ display: 'flex', alignItems: 'center', gap: '0.35rem', fontSize: '0.82rem' }}>
                          <span style={{ width: 8, height: 8, borderRadius: 2, background: hex, display: 'inline-block' }} />
                          <strong>{item.label}</strong>
                          <span className="muted" style={{ fontSize: '0.74rem' }}>
                            ({meta?.label ?? item.kind})
                          </span>
                        </div>
                        <div className="muted" style={{ fontSize: '0.73rem', marginTop: '0.12rem' }}>
                          {formatCoordinate(item)}
                          {item.depthMetres > 0 && ` · Depth ${formatNumber(item.depthMetres, 0)} m`}
                          {` · ${formatNumber(item.dimensions.lengthMetres, 0)}×${formatNumber(item.dimensions.widthMetres, 0)}×${formatNumber(item.dimensions.heightMetres, 0)} m`}
                          {item.overlapping3dEntityIds.length > 0 && (
                            <span style={{ color: '#ff9b54' }}> · 3D overlap ({item.overlapping3dEntityIds.length})</span>
                          )}
                          {item.overlapping3dEntityIds.length === 0 && item.overlapping2dEntityIds.length > 0 && (
                            <span style={{ color: '#79c7f2' }}> · Shares 2D plot ({item.overlapping2dEntityIds.length})</span>
                          )}
                        </div>
                      </button>
                      <button
                        type="button"
                        className="shell-btn"
                        style={{ fontSize: '0.74rem', padding: '0.24rem 0.5rem' }}
                        disabled={running || placementBusy}
                        onClick={() => void handleRemove(item.id)}
                      >
                        Remove
                      </button>
                    </div>
                  )
                })}
              </div>
              {selectedEntity && (
                <dl className="inspector-facts" style={{ marginTop: '0.5rem' }}>
                  <div>
                    <dt>2D Footprint</dt>
                    <dd>{formatNumber(selectedEntity.spatialRegion.lengthMetres, 0)} × {formatNumber(selectedEntity.spatialRegion.widthMetres, 0)} m (hdg {formatNumber(selectedEntity.headingDegrees, 0)}°)</dd>
                  </div>
                  <div>
                    <dt>3D Vertical Band</dt>
                    <dd>{formatNumber(selectedEntity.spatialRegion.bottomHeightKm * 1000, 1)} m to {formatNumber(selectedEntity.spatialRegion.topHeightKm * 1000, 1)} m</dd>
                  </div>
                  <div>
                    <dt>2D / 3D Overlaps</dt>
                    <dd>{selectedEntity.overlapping2dEntityIds.length} 2D · {selectedEntity.overlapping3dEntityIds.length} 3D</dd>
                  </div>
                </dl>
              )}
            </div>
          )}
        </section>
      )}

      {pointResult?.value && (
        <GeographyPointDetails point={pointResult.value} pressureReference={!body.hasSolidSurface} />
      )}
    </div>
  )
}

export type ContextualWorkspacesProps = {
  readonly family: CampaignFamily
  readonly target: GlobalObjectRef
  readonly detailsUrl: string
  readonly systems: readonly MapStarSystemItem[]
  readonly activeSystem: MapSystemData | null
  readonly seededDefinition: ScopedSystemDefinitionWithFrame | null
  readonly seededInstanceId: string
  readonly seededRevision?: number
  readonly seededRunning?: boolean
  readonly onSeededRevisionBump?: (nextRevision: number) => void
  readonly observerMode: UniverseMode
  readonly observerId: string
  readonly legacy?: LegacyControlsBundle
  readonly onBackToMap: () => void
  readonly onFocusOnMap: (ref: GlobalObjectRef) => void
  readonly onOpenTarget: (ref: GlobalObjectRef) => void
}

export default function ContextualWorkspaces({
  family,
  target,
  detailsUrl,
  systems,
  activeSystem,
  seededDefinition,
  seededInstanceId,
  seededRevision = 0,
  seededRunning = false,
  onSeededRevisionBump,
  observerMode,
  observerId,
  legacy,
  onBackToMap,
  onFocusOnMap,
  onOpenTarget,
}: ContextualWorkspacesProps) {
  const headerBar = (title: string, eyebrow: string) => (
    <div className="shell-card">
      <div className="shell-row">
        <div>
          <span className="inspector-eyebrow">{eyebrow}</span>
          <h2 style={{ margin: '0.15rem 0 0', fontSize: '1.2rem' }}>{title}</h2>
        </div>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.4rem' }}>
          <button type="button" className="shell-btn" onClick={onBackToMap}>
            ← Back to Map
          </button>
          <button type="button" className="shell-btn" onClick={() => onFocusOnMap(target)}>
            Focus on Map
          </button>
          <a
            className="shell-btn"
            href={detailsUrl}
            target="_blank"
            rel="noopener noreferrer"
            style={{ textDecoration: 'none', display: 'inline-flex', alignItems: 'center' }}
          >
            Open in New Window ↗
          </a>
        </div>
      </div>
    </div>
  )

  // 1. Star System Workspace
  if (target.kind === 'system') {
    const sys = systems.find((s) => s.systemId === target.systemId)
    const def = seededDefinition?.systemId === target.systemId ? seededDefinition : null
    const objs = activeSystem?.systemId === target.systemId ? activeSystem.objects : []
    return (
      <div className="shell-page">
        {headerBar(sys?.displayName ?? def?.displayName ?? target.systemId, 'Star System Workspace')}
        <div className="shell-card">
          <dl className="inspector-facts">
            <div>
              <dt>Spectral Class</dt>
              <dd>{def?.spectralClass ?? sys?.spectralClass ?? '—'}</dd>
            </div>
            <div>
              <dt>Knowledge</dt>
              <dd>{def?.knowledgeLevel ?? sys?.knowledgeLevel ?? 'Unknown'}</dd>
            </div>
            {def?.stellarMassSolar != null && (
              <div>
                <dt>Stellar Mass</dt>
                <dd>{def.stellarMassSolar.toFixed(2)} M☉</dd>
              </div>
            )}
            {def?.stellarLuminositySolar != null && (
              <div>
                <dt>Luminosity</dt>
                <dd>{def.stellarLuminositySolar.toFixed(2)} L☉</dd>
              </div>
            )}
            {def?.stellarTemperatureK != null && (
              <div>
                <dt>Effective Temp</dt>
                <dd>{def.stellarTemperatureK.toFixed(0)} K</dd>
              </div>
            )}
            {def?.stellarAgeGyr != null && (
              <div>
                <dt>Age</dt>
                <dd>{def.stellarAgeGyr.toFixed(2)} Gyr</dd>
              </div>
            )}
          </dl>
        </div>

        <div className="shell-card">
          <h3 style={{ margin: 0 }}>Bodies &amp; Orbital Assets ({objs.length})</h3>
          {objs.length === 0 ? (
            <p className="muted" style={{ margin: 0 }}>
              Focus this system on the map to load its orbital bodies and telemetry.
            </p>
          ) : (
            <table className="shell-table">
              <thead>
                <tr>
                  <th>Name</th>
                  <th>Type</th>
                  <th>Radius</th>
                  <th>Orbit SMA</th>
                  <th>Actions</th>
                </tr>
              </thead>
              <tbody>
                {objs.map((obj) => (
                  <tr key={objectRefKey(obj.ref)}>
                    <td>{obj.name}</td>
                    <td>{obj.kind}</td>
                    <td>{obj.radiusKm > 0 ? `${obj.radiusKm.toLocaleString(undefined, { maximumFractionDigits: 1 })} km` : '—'}</td>
                    <td>
                      {obj.orbit
                        ? obj.orbit.semiMajorAxisKm >= KM_PER_AU * 0.1
                          ? `${(obj.orbit.semiMajorAxisKm / KM_PER_AU).toFixed(3)} AU`
                          : `${obj.orbit.semiMajorAxisKm.toLocaleString(undefined, { maximumFractionDigits: 0 })} km`
                        : '—'}
                    </td>
                    <td>
                      <div style={{ display: 'flex', gap: '0.35rem' }}>
                        <button type="button" className="nav-tree-focus" onClick={() => onFocusOnMap(obj.ref)}>
                          Map
                        </button>
                        <button type="button" className="nav-tree-focus" onClick={() => onOpenTarget(obj.ref)}>
                          Details
                        </button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      </div>
    )
  }

  // 2. Celestial Body Workspace (Legacy authored OR Seeded generated/authored)
  if (target.kind === 'body') {
    if (family === 'legacy') {
      return (
        <div className="shell-page">
          {headerBar(
            activeSystem?.objects.find((o) => o.localId === target.bodyId)?.name ?? target.bodyId,
            'Celestial Body Workspace',
          )}
          <Suspense fallback={<div className="shell-card">Loading planetary workspace…</div>}>
            <LegacyPlanetWorkspace bodyId={target.bodyId} />
          </Suspense>
        </div>
      )
    }

    const sys = systems.find((s) => s.systemId === target.systemId) ?? {
      systemId: target.systemId,
      displayName: seededDefinition?.displayName ?? target.systemId,
      sectorHint: target.sectorHint ?? { x: 0, y: 0, z: 0 },
    }
    const scopedBody = seededDefinition?.bodies.find((b) => b.localId === target.bodyId)
    return (
      <div className="shell-page">
        {headerBar(scopedBody?.name ?? target.bodyId, 'Celestial Body Workspace')}
        {scopedBody ? (
          <>
            <div className="shell-card">
              <dl className="inspector-facts">
                <div>
                  <dt>Kind</dt>
                  <dd>{scopedBody.kind}</dd>
                </div>
                <div>
                  <dt>Environment</dt>
                  <dd>{scopedBody.environmentClass ?? (scopedBody.isSurveyed ? 'Surveyed' : 'Unsurveyed')}</dd>
                </div>
                <div>
                  <dt>Radius</dt>
                  <dd>{scopedBody.radiusKm.toLocaleString(undefined, { maximumFractionDigits: 1 })} km</dd>
                </div>
                {scopedBody.massEarth != null && (
                  <div>
                    <dt>Mass</dt>
                    <dd>{scopedBody.massEarth.toFixed(3)} M⊕</dd>
                  </div>
                )}
                {scopedBody.equilibriumTemperatureK != null && (
                  <div>
                    <dt>Eq. Temp</dt>
                    <dd>{scopedBody.equilibriumTemperatureK.toFixed(0)} K</dd>
                  </div>
                )}
                {scopedBody.estimatedSurfaceTemperatureK != null && (
                  <div>
                    <dt>Surface Temp</dt>
                    <dd>{scopedBody.estimatedSurfaceTemperatureK.toFixed(0)} K</dd>
                  </div>
                )}
              </dl>
            </div>
            {scopedBody.kind.toLowerCase() !== 'star' && (
              <SeededBodyGeographyPanel
                system={sys}
                body={scopedBody}
                instanceId={seededInstanceId}
                revision={seededRevision}
                running={seededRunning}
                mode={observerMode}
                observerId={observerId}
                onRevisionBump={onSeededRevisionBump}
              />
            )}
          </>
        ) : (
          <div className="shell-card">
            <p className="muted" style={{ margin: 0 }}>
              Loading celestial body definition for {target.bodyId}…
            </p>
          </div>
        )}
      </div>
    )
  }

  // 3. Spacecraft Workspace (Legacy & Seeded)
  if (target.kind === 'spacecraft') {
    const obj = activeSystem?.objects.find((o) => o.localId === target.spacecraftId)
    const controlShip = legacy
      ? legacy.snapshot.world.objects.find((o) => o.id === target.spacecraftId && o.kind === 'spacecraft')
      : undefined
    return (
      <div className="shell-page">
        {headerBar(obj?.name ?? target.spacecraftId, 'Spacecraft Workspace')}
        {legacy && controlShip ? (
          <div className="shell-card">
            {legacy.plotting && (
              <CoursePanel
                inputs={legacy.plotting}
                objects={legacy.snapshot.world.objects}
                preview={legacy.preview}
                routes={legacy.routes}
                reachable={legacy.reachable}
                selectedLabel={
                  legacy.selectedRoute?.id === legacy.preview?.previewId ? legacy.selectedRoute?.label : undefined
                }
                onSelectRoute={legacy.onSelectRoute}
                error={legacy.courseError}
                loading={legacy.courseLoading}
                disabled={legacy.disabled}
                running={legacy.snapshot.running}
                onChange={legacy.onPlottingChange}
                onRecalculate={legacy.onRecalculate}
                onCancel={() => legacy.onPlottingChange(null)}
                onIssue={legacy.onCommitCourse}
              />
            )}
            <SpacecraftInspector
              ship={controlShip}
              snapshot={legacy.snapshot}
              online={legacy.online}
              pending={legacy.pending}
              plotting={Boolean(legacy.plotting)}
              onCommand={legacy.onCommand}
              onPlot={(arrivalKind) => {
                legacy.onSailPreview(null)
                legacy.onPlottingChange({ shipId: controlShip.id, destinationId: '', arrivalKind })
              }}
              sailPreview={legacy.sailPreview}
              onSailPreview={legacy.onSailPreview}
              sailPreviewEndpoint={legacy.sailPreviewEndpoint}
            />
          </div>
        ) : (
          <div className="shell-card">
            {obj ? (
              <dl className="inspector-facts">
                <div>
                  <dt>System</dt>
                  <dd>{activeSystem?.displayName ?? target.systemId ?? 'Interstellar'}</dd>
                </div>
                <div>
                  <dt>Position X / Y / Z</dt>
                  <dd>
                    {obj.positionKm.x.toFixed(1)}, {obj.positionKm.y.toFixed(1)}, {obj.positionKm.z.toFixed(1)} km
                  </dd>
                </div>
                {obj.velocityKmPerSecond && (
                  <div>
                    <dt>Velocity</dt>
                    <dd>
                      {Math.hypot(
                        obj.velocityKmPerSecond.x,
                        obj.velocityKmPerSecond.y,
                        obj.velocityKmPerSecond.z,
                      ).toFixed(3)}{' '}
                      km/s
                    </dd>
                  </div>
                )}
              </dl>
            ) : (
              <p className="muted" style={{ margin: 0 }}>
                Spacecraft telemetry is unavailable in the current scope. Focus its system on the map to load live controls.
              </p>
            )}
          </div>
        )}
      </div>
    )
  }

  // 4. Installation Workspace
  const inst =
    target.kind === 'installation'
      ? activeSystem?.objects.find((o) => o.localId === target.installationId)
      : undefined
  const parent = inst?.parentId ? activeSystem?.objects.find((o) => o.localId === inst.parentId) : undefined
  return (
    <div className="shell-page">
      {headerBar(inst?.name ?? objectRefKey(target), 'Installation Workspace')}
      <div className="shell-card">
        <dl className="inspector-facts">
          <div>
            <dt>System</dt>
            <dd>{activeSystem?.displayName ?? ('systemId' in target ? target.systemId : '—')}</dd>
          </div>
          <div>
            <dt>Parent Body</dt>
            <dd>{parent?.name ?? ('bodyId' in target ? (target.bodyId ?? 'Orbital') : '—')}</dd>
          </div>
          {inst && (
            <>
              <div>
                <dt>Position X / Y / Z</dt>
                <dd>
                  {inst.positionKm.x.toFixed(1)}, {inst.positionKm.y.toFixed(1)}, {inst.positionKm.z.toFixed(1)} km
                </dd>
              </div>
              {inst.orbit && (
                <div>
                  <dt>Orbit SMA</dt>
                  <dd>{inst.orbit.semiMajorAxisKm.toLocaleString(undefined, { maximumFractionDigits: 0 })} km</dd>
                </div>
              )}
            </>
          )}
        </dl>
        {parent && (
          <div>
            <button type="button" className="shell-btn" onClick={() => onOpenTarget(parent.ref)}>
              Inspect {parent.name}
            </button>
          </div>
        )}
        <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
          Facility production, docking queues, and population modules are not yet modeled in this milestone.
        </p>
      </div>
    </div>
  )
}
