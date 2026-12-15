import { lazy, Suspense, useCallback, useEffect, useId, useMemo, useRef, useState, type ReactNode } from 'react'
import MapBoundary from '../MapBoundary.tsx'
import PlanetActionIcon from '../planets/PlanetActionIcon.tsx'
import { GeographyLayerControl, GeographyPointDetails, GeographySettings } from '../planets/PlanetGeographyInspector.tsx'
import {
  useGeographyMetadata,
  useGeographyPoint,
  useTerrainDisplay,
  type InspectionLocation,
} from '../planets/planetGeography.ts'
import {
  type Coordinate,
  type MapDatum,
  type PlanetaryEntity,
  type PlanetaryMobilityProfile,
  type PlanetaryRouteMode,
  type PlanetaryRoutePlan,
  type PlanetaryWaypoint,
} from '../planets/planetary.ts'
import TerrestrialOpsPanel from '../planets/TerrestrialOpsPanel.tsx'
import ResourceEconomyPanel from '../planets/ResourceEconomyPanel.tsx'
import FacilityIndustryPanel from '../planets/FacilityIndustryPanel.tsx'
import LogisticsPanel from '../planets/LogisticsPanel.tsx'
import SettlementPopulationPanel from '../planets/SettlementPopulationPanel.tsx'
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
  type BodyResourcesView,
  type EconomyCommodityView,
  type ScopedPlanetaryEntityView,
  type ScopedSystemDefinitionWithFrame,
} from '../shell/shellApi.ts'
import type { LegacyControlsBundle } from '../shell/UniversalInspector.tsx'
import SpacecraftInspector from '../SpacecraftInspector.tsx'
import CoursePanel from '../CoursePanel.tsx'
import type { OperationsScopeFilter } from '../operations/OperationsWorkspace.tsx'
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
    speedKmPerSecond: (item.currentSpeedMps ?? 0) / 1000,
    bodyFixedState: {
      positionKm: item.spatialRegion.bodyFixedCenterKm,
      velocityKmPerSecond: { x: 0, y: 0, z: 0 },
    },
    spatialRegion: item.spatialRegion,
    overlapping2dEntityIds: [...item.overlapping2dEntityIds],
    overlapping3dEntityIds: [...item.overlapping3dEntityIds],
    quantity: item.quantity,
    currentSpeedMps: item.currentSpeedMps,
    orderedSpeedMps: item.orderedSpeedMps,
    orderedHeadingDegrees: item.orderedHeadingDegrees,
    targetDepthMetres: item.targetDepthMetres,
    targetAltitudeKm: item.targetAltitudeKm,
    aglMetres: item.aglMetres,
    operationalState: item.operationalState,
    statusReason: item.statusReason,
    mobilityProfile: item.mobilityProfile,
    activeRoute: item.activeRoute,
    directOrder: item.directOrder,
    movement: null,
  }
}

function SeededBodyGeographyPanel({
  system,
  body,
  instanceId,
  revision,
  atTicks,
  running,
  mode,
  observerId,
  initialSelectedEntityId,
  onRevisionBump,
  onOpenOrdersScope,
  navigation,
}: {
  readonly system: Pick<MapStarSystemItem, 'systemId' | 'displayName' | 'sectorHint'>
  readonly body: ScopedBodyDefinition
  readonly instanceId: string
  readonly revision: number
  readonly atTicks?: string
  readonly running: boolean
  readonly mode: UniverseMode
  readonly observerId: string
  readonly initialSelectedEntityId?: string
  readonly onRevisionBump?: (nextRevision: number) => void
  readonly onOpenOrdersScope?: (scope?: OperationsScopeFilter) => void
  readonly navigation: ReactNode
}) {
  const [view, setView] = useState<'2d' | '3d'>('2d')
  const [mapMenu, setMapMenu] = useState<'layers' | 'settings' | null>(null)
  const [focusCoordinate, setFocusCoordinate] = useState<Coordinate>()
  const viewport = useRef<HTMLDivElement>(null)
  const menuId = useId()
  const menuButton = useRef<HTMLButtonElement>(null)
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

  // Terrestrial entities & CMO operational plotting state
  const [placedEntities, setPlacedEntities] = useState<readonly ScopedPlanetaryEntityView[]>([])
  const [mobilityPresets, setMobilityPresets] = useState<readonly PlanetaryMobilityProfile[]>([])
  const [supportsPlacement, setSupportsPlacement] = useState(false)
  const [selectedEntityId, setSelectedEntityId] = useState(initialSelectedEntityId ?? '')
  const [lastInitialEntityId, setLastInitialEntityId] = useState(initialSelectedEntityId)
  if (initialSelectedEntityId !== lastInitialEntityId) {
    setLastInitialEntityId(initialSelectedEntityId)
    if (initialSelectedEntityId) setSelectedEntityId(initialSelectedEntityId)
  }
  const [plottingMode, setPlottingMode] = useState<'none' | 'direct' | 'course'>('none')
  const [routeMode, setRouteMode] = useState<PlanetaryRouteMode>('Auto')
  const [draftWaypoints, setDraftWaypoints] = useState<PlanetaryWaypoint[]>([])
  const [draftPreview, setDraftPreview] = useState<PlanetaryRoutePlan | null>(null)
  const [resourceResult, setResourceResult] = useState<BodyResourcesView | null>(null)
  const bodyResources = resourceResult?.mode === mode
    && resourceResult.observerId === (mode === 'omniscient' ? 'developer-omniscient' : observerId)
    && resourceResult.instanceId === instanceId
    ? resourceResult
    : null
  const [economyMaterials, setEconomyMaterials] = useState<readonly EconomyCommodityView[]>([])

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
  const resourceEndpoint = useMemo(() => ({
    ...endpoint,
    cacheScope: `${endpoint.cacheScope}:${instanceId}:survey${bodyResources?.surveyRevision ?? 0}`,
  }), [endpoint, instanceId, bodyResources?.surveyRevision])

  const metadataResult = useGeographyMetadata(body.localId, instanceId, true, endpoint)
  const metadata = metadataResult?.value ?? null
  const isDeterministicFallback = Boolean(
    metadata?.source && /fallback|supplemented|generated/i.test(metadata.source),
  )
  // Only drape real photographic Earth/Mars maps when the matching scientific survey pack is active;
  // when deterministic fallback terrain is active, render terrain-aligned procedural imagery so coastlines match 1:1.
  const staticTextureUrl =
    system.systemId === 'authored/sol' && metadata?.hasTerrain && !isDeterministicFallback
      ? body.localId === 'planet-earth'
        ? earthTexture
        : body.localId === 'planet-mars'
          ? marsTexture
          : undefined
      : undefined
  const terrain = useTerrainDisplay(
    body.localId,
    metadata,
    true,
    body.radiusKm,
    style,
    manualInterval,
    resourceEndpoint,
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
    resourceEndpoint,
  )

  // Fetch & live-refresh terrestrial entities whenever body, revision, or campaign clock changes
  useEffect(() => {
    const controller = new AbortController()
    void shellApi
      .getPlanetaryEntities(mode, observerId, system.systemId, body.localId, system.sectorHint, controller.signal)
      .then((res) => {
        setPlacedEntities(res.entities)
        setSupportsPlacement(res.supportsPlacement)
        if (res.mobilityPresets && res.mobilityPresets.length > 0) {
          setMobilityPresets(res.mobilityPresets)
        }
      })
      .catch(() => {
        if (!controller.signal.aborted) {
          setPlacedEntities([])
          setSupportsPlacement(false)
        }
      })
    return () => controller.abort()
  }, [mode, observerId, system.systemId, system.sectorHint, body.localId, instanceId, revision, atTicks])

  // Fetch economy commodity catalog once per workspace mount.
  useEffect(() => {
    const controller = new AbortController()
    void shellApi
      .getEconomyMaterials(controller.signal)
      .then((list) => {
        if (!controller.signal.aborted) setEconomyMaterials(list)
      })
      .catch(() => {})
    return () => controller.abort()
  }, [])

  // Fetch observer-gated body resources, surveys, and analytically projected extraction sites.
  useEffect(() => {
    const controller = new AbortController()
    void shellApi
      .getBodyResources(
        mode,
        observerId,
        system.systemId,
        body.localId,
        system.sectorHint,
        inspectLocation,
        controller.signal,
      )
      .then((res) => {
        if (!controller.signal.aborted) setResourceResult(res)
      })
      .catch(() => {
        if (!controller.signal.aborted) setResourceResult(null)
      })
    return () => controller.abort()
  }, [
    mode,
    observerId,
    system.systemId,
    system.sectorHint,
    body.localId,
    instanceId,
    revision,
    atTicks,
    inspectLocation,
  ])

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

  const handlePoint = useCallback(
    (coord: Coordinate) => {
      if (plottingMode === 'course' && selectedEntityId) {
        const nextWp: PlanetaryWaypoint = {
          id: `wp-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`,
          latitudeDegrees: coord.latitudeDegrees,
          longitudeDegrees: coord.longitudeDegrees,
          isUserWaypoint: true,
        }
        setDraftWaypoints((prev) => [...prev, nextWp])
        return
      }
      setSelectedEntityId('')
      setPlottingMode('none')
      setDraftWaypoints([])
      setDraftPreview(null)
      setInspectLocation({ ...coord, heightKm: 0, depthKm: 5 })
    },
    [plottingMode, selectedEntityId],
  )

  const handleSelectEntity = useCallback(
    (id: string) => {
      setSelectedEntityId(id)
      setDraftWaypoints([])
      setDraftPreview(null)
      if (!id) setPlottingMode('none')
      const found = placedEntities.find((e) => e.id === id)
      if (found) {
        setInspectLocation({
          latitudeDegrees: found.latitudeDegrees,
          longitudeDegrees: found.longitudeDegrees,
          heightKm: found.heightKm,
          depthKm: 5,
        })
      }
    },
    [placedEntities],
  )

  const MapView = view === '2d' ? PlanetMap2d : PlanetMap3d
  const canRenderMap = Boolean(metadata?.hasTerrain || (!body.hasSolidSurface && supportsPlacement))
  const bodyClass = (body.environmentClass ?? body.kind).replace(/([a-z])([A-Z])/g, '$1 $2')

  return (
    <div className="seeded-planet-workspace">
      <section aria-label="Planetary map" onKeyDown={(event) => {
        if (event.key === 'Escape' && mapMenu) {
          event.stopPropagation()
          setMapMenu(null)
          menuButton.current?.focus()
        }
      }}>
        <div className="planet-map-toolbar">
          <div className="planet-map-identity">
            <h3>{body.name}</h3>
            <span className="muted">{bodyClass}</span>
          </div>
          <div className="planet-map-tools">
            <div className="ms-segmented" role="group" aria-label="Surface projection">
              <button type="button" aria-pressed={view === '2d'} onClick={() => {
                if (view !== '2d') setFocusCoordinate(undefined)
                setView('2d')
              }}>2D</button>
              <button type="button" aria-pressed={view === '3d'} onClick={() => {
                if (view !== '3d') setFocusCoordinate(undefined)
                setView('3d')
              }}>3D</button>
            </div>
            {metadata?.hasTerrain && (['layers', 'settings'] as const).map((menu) => {
              const name = menu === 'layers' ? 'Map layers' : 'Map settings'
              return (
                <button type="button" key={menu} className="planet-icon-button"
                  ref={mapMenu === menu ? menuButton : undefined}
                  aria-label={name} title={name}
                  aria-expanded={mapMenu === menu} aria-controls={mapMenu === menu ? menuId : undefined}
                  onClick={() => setMapMenu(mapMenu === menu ? null : menu)}>
                  <PlanetActionIcon name={menu} />
                </button>
              )
            })}
          </div>
        </div>

        {metadataResult?.error && (
          <div className="shell-error" role="alert">
            {metadataResult.error} (Survey this world or switch to Developer Omniscient in Developer Tools to inspect.)
          </div>
        )}

        {canRenderMap ? (
          <div className="planet-map-frame" ref={viewport}>
            {mapMenu && metadata?.hasTerrain && (
              <div className="geography-controls planet-map-menu" id={menuId} role="group"
                aria-label={mapMenu === 'layers' ? 'Map layer selection' : 'Terrain settings'}>
                {mapMenu === 'layers'
                  ? <GeographyLayerControl layer={style.layer} onLayer={(layer) => setStyle({ ...style, layer })} />
                  : <GeographySettings style={style} onStyle={setStyle} manualInterval={manualInterval}
                      onInterval={setManualInterval} intervalMetres={terrain.intervalMetres} minContour={terrain.minContour} />}
              </div>
            )}
            <MapBoundary key={view}>
              <Suspense fallback={<div className="ms-loading">Loading {view.toUpperCase()} planetary view…</div>}>
                <MapView
                  datum={datum}
                  textureUrl={staticTextureUrl}
                  terrain={terrain.display}
                  entities={mapEntities}
                  selectedId={selectedEntityId}
                  target={inspectLocation}
                  focusCoordinate={focusCoordinate}
                  choosingPoint={plottingMode === 'course'}
                  draftWaypoints={draftWaypoints}
                  draftPreview={draftPreview}
                  onSelect={handleSelectEntity}
                  onPoint={handlePoint}
                />
              </Suspense>
            </MapBoundary>
          </div>
        ) : (
          <p className="muted" data-testid="geography-unavailable-status">
            {metadata
              ? (metadata.status ?? 'No solid surface terrain for this body.')
              : 'Loading planetary geography metadata…'}
          </p>
        )}
        {terrain.error && <p className="planet-map-error" role="status">
          {terrain.error} <button type="button" onClick={terrain.retry}>Try again</button>
        </p>}
      </section>
      <nav className="planet-workspace-nav" aria-label="Body workspace navigation">{navigation}</nav>

      {supportsPlacement && canRenderMap && (
        <TerrestrialOpsPanel
          systemId={system.systemId}
          sectorHint={system.sectorHint}
          bodyId={body.localId}
          bodyName={body.name}
          hasSolidSurface={body.hasSolidSurface}
          instanceId={instanceId}
          revision={revision}
          running={running}
          mode={mode}
          observerId={observerId}
          entities={placedEntities}
          mobilityPresets={mobilityPresets}
          selectedEntityId={selectedEntityId}
          inspectLocation={inspectLocation ?? { latitudeDegrees: 0, longitudeDegrees: 0 }}
          plottingMode={plottingMode}
          draftWaypoints={draftWaypoints}
          draftPreview={draftPreview}
          routeMode={routeMode}
          onSelectEntity={handleSelectEntity}
          onLocateEntity={(entity) => {
            setFocusCoordinate({ latitudeDegrees: entity.latitudeDegrees, longitudeDegrees: entity.longitudeDegrees })
            viewport.current?.scrollIntoView({ block: 'nearest' })
          }}
          onInspectCoordinateChange={(coord) => setInspectLocation({ ...coord, heightKm: 0, depthKm: 5 })}
          onPlottingModeChange={setPlottingMode}
          onRouteModeChange={setRouteMode}
          onDraftWaypointsChange={setDraftWaypoints}
          onDraftPreviewChange={setDraftPreview}
          onEntitiesUpdated={(nextEntities, nextRev) => {
            setPlacedEntities(nextEntities)
            onRevisionBump?.(nextRev)
          }}
          onOpenOrders={
            onOpenOrdersScope
              ? (entityId, label) => onOpenOrdersScope({ systemId: system.systemId, bodyId: body.localId, entityId, label })
              : undefined
          }
        />
      )}

      {canRenderMap && (
        <ResourceEconomyPanel
          key={`${mode}:${observerId}`}
          systemId={system.systemId}
          sectorHint={system.sectorHint}
          bodyId={body.localId}
          bodyName={body.name}
          instanceId={instanceId}
          revision={revision}
          running={running}
          mode={mode}
          observerId={observerId}
          resources={bodyResources}
          materials={economyMaterials}
          entities={placedEntities}
          selectedEntityId={selectedEntityId}
          inspectLocation={inspectLocation}
          onSelectLocation={(coord) => setInspectLocation({ ...coord, heightKm: 0, depthKm: 5 })}
          onResourcesUpdated={(nextRes, nextRev) => {
            setResourceResult(nextRes)
            onRevisionBump?.(nextRev)
          }}
        />
      )}

      {canRenderMap && (
        <FacilityIndustryPanel
          systemId={system.systemId}
          sectorHint={system.sectorHint}
          bodyId={body.localId}
          bodyName={body.name}
          instanceId={instanceId}
          revision={revision}
          atTicks={atTicks}
          running={running}
          mode={mode}
          observerId={observerId}
          entities={placedEntities}
          selectedEntityId={selectedEntityId}
          onRevisionBump={onRevisionBump}
          onOpenOrders={
            onOpenOrdersScope
              ? (facilityId, label) => onOpenOrdersScope({ systemId: system.systemId, bodyId: body.localId, entityId: facilityId, label })
              : undefined
          }
        />
      )}

      {canRenderMap && body.hasSolidSurface && (
        <LogisticsPanel
          systemId={system.systemId}
          sectorHint={system.sectorHint}
          bodyId={body.localId}
          bodyName={body.name}
          instanceId={instanceId}
          revision={revision}
          atTicks={atTicks}
          running={running}
          mode={mode}
          observerId={observerId}
          materials={economyMaterials}
          selectedEntityId={selectedEntityId}
          onRevisionBump={onRevisionBump}
          onOpenOrders={
            onOpenOrdersScope
              ? (entityId, label) => onOpenOrdersScope({ systemId: system.systemId, bodyId: body.localId, entityId, label })
              : undefined
          }
        />
      )}

      {canRenderMap && body.hasSolidSurface && (
        <SettlementPopulationPanel
          systemId={system.systemId}
          sectorHint={system.sectorHint}
          bodyId={body.localId}
          bodyName={body.name}
          instanceId={instanceId}
          revision={revision}
          atTicks={atTicks}
          running={running}
          mode={mode}
          observerId={observerId}
          onRevisionBump={onRevisionBump}
        />
      )}

      {pointResult?.value && (
        <GeographyPointDetails key={`${mode}:${observerId}`} point={pointResult.value} pressureReference={!body.hasSolidSurface} />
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
  readonly seededAtTicks?: string
  readonly seededRunning?: boolean
  readonly onSeededRevisionBump?: (nextRevision: number) => void
  readonly observerMode: UniverseMode
  readonly observerId: string
  readonly legacy?: LegacyControlsBundle
  readonly onBackToMap: () => void
  readonly onFocusOnMap: (ref: GlobalObjectRef) => void
  readonly onOpenTarget: (ref: GlobalObjectRef) => void
  readonly onOpenOrdersScope?: (scope?: OperationsScopeFilter) => void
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
  seededAtTicks,
  seededRunning = false,
  onSeededRevisionBump,
  observerMode,
  observerId,
  legacy,
  onBackToMap,
  onFocusOnMap,
  onOpenTarget,
  onOpenOrdersScope,
}: ContextualWorkspacesProps) {
  const openCurrentTargetOrders = () => {
    if (!onOpenOrdersScope) return
    if (target.kind === 'spacecraft') {
      onOpenOrdersScope({ systemId: target.systemId ?? undefined, entityId: target.spacecraftId, label: target.spacecraftId })
    } else if (target.kind === 'installation') {
      onOpenOrdersScope({ systemId: target.systemId, bodyId: target.bodyId ?? undefined, entityId: target.installationId, label: target.installationId })
    } else if (target.kind === 'body') {
      onOpenOrdersScope({ systemId: target.systemId, bodyId: target.bodyId, label: target.bodyId })
    } else if (target.kind === 'system') {
      onOpenOrdersScope({ systemId: target.systemId, label: target.systemId })
    }
  }
  const workspaceActions = (
    <>
      <button type="button" className="shell-btn" onClick={onBackToMap}>
        ← Back to Map
      </button>
      {onOpenOrdersScope && family === 'seeded' && (
        <button type="button" className="shell-btn primary" onClick={openCurrentTargetOrders}>
          Orders &amp; Ops →
        </button>
      )}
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
    </>
  )
  const headerBar = (title: string, eyebrow: string) => (
    <div className="shell-card">
      <div className="shell-row">
        <div>
          <span className="inspector-eyebrow">{eyebrow}</span>
          <h2 style={{ margin: '0.15rem 0 0', fontSize: '1.2rem' }}>{title}</h2>
        </div>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.4rem' }}>
          {workspaceActions}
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
            {def?.terrestrialSummary && (
              <div>
                <dt>Terrestrial Assets</dt>
                <dd>
                  {def.terrestrialSummary.totalEntities === 0
                    ? 'None deployed'
                    : `${def.terrestrialSummary.totalEntities} total (${def.terrestrialSummary.groundUnits} gnd · ${def.terrestrialSummary.surfaceVessels} nav · ${def.terrestrialSummary.submarines} sub · ${def.terrestrialSummary.atmosphericCraft} air · ${def.terrestrialSummary.facilities} fac)`}
                </dd>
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

  // 2. Celestial Body Workspace (Legacy authored OR Seeded generated/authored; also handles deep-linked terrestrial units/installations)
  const terrestrialBodyTarget =
    target.kind === 'body'
      ? { systemId: target.systemId, bodyId: target.bodyId, sectorHint: target.sectorHint, entityId: undefined as string | undefined }
      : target.kind === 'surface-vehicle'
        ? { systemId: target.systemId, bodyId: target.bodyId, sectorHint: target.sectorHint, entityId: target.vehicleId }
        : target.kind === 'installation' && family === 'seeded' && target.bodyId
          ? { systemId: target.systemId, bodyId: target.bodyId, sectorHint: target.sectorHint, entityId: target.installationId }
          : null

  if (terrestrialBodyTarget) {
    if (family === 'legacy') {
      return (
        <div className="shell-page">
          {headerBar(
            activeSystem?.objects.find((o) => o.localId === terrestrialBodyTarget.bodyId)?.name ?? terrestrialBodyTarget.bodyId,
            'Celestial Body Workspace',
          )}
          <Suspense fallback={<div className="shell-card">Loading planetary workspace…</div>}>
            <LegacyPlanetWorkspace bodyId={terrestrialBodyTarget.bodyId} />
          </Suspense>
        </div>
      )
    }

    const sys = systems.find((s) => s.systemId === terrestrialBodyTarget.systemId) ?? {
      systemId: terrestrialBodyTarget.systemId,
      displayName: seededDefinition?.displayName ?? terrestrialBodyTarget.systemId,
      sectorHint: terrestrialBodyTarget.sectorHint ?? { x: 0, y: 0, z: 0 },
    }
    const scopedBody = seededDefinition?.bodies.find((b) => b.localId === terrestrialBodyTarget.bodyId)
    return (
      <div className="shell-page">
        {(!scopedBody || scopedBody.kind.toLowerCase() === 'star')
          && headerBar(scopedBody?.name ?? terrestrialBodyTarget.bodyId, 'Celestial Body Workspace')}
        {scopedBody ? (
          <>
            {scopedBody.kind.toLowerCase() !== 'star' && (
              <SeededBodyGeographyPanel
                key={`${seededInstanceId}:${sys.systemId}:${scopedBody.localId}`}
                system={sys}
                body={scopedBody}
                instanceId={seededInstanceId}
                revision={seededRevision}
                atTicks={seededAtTicks}
                running={seededRunning}
                mode={observerMode}
                observerId={observerId}
                initialSelectedEntityId={terrestrialBodyTarget.entityId}
                onRevisionBump={onSeededRevisionBump}
                onOpenOrdersScope={onOpenOrdersScope}
                navigation={workspaceActions}
              />
            )}
            <div className="shell-card">
              <dl className="inspector-facts">
                <div>
                  <dt>Kind</dt>
                  <dd>{scopedBody.kind}</dd>
                </div>
                <div>
                  <dt>System</dt>
                  <dd>{sys.displayName}</dd>
                </div>
                <div>
                  <dt>Environment</dt>
                  <dd>{scopedBody.environmentClass ?? (scopedBody.isSurveyed ? 'Surveyed' : 'Unsurveyed')}</dd>
                </div>
                <div>
                  <dt>Surface</dt>
                  <dd>{scopedBody.hasSolidSurface ? 'Solid surface'
                    : scopedBody.surfaceParityTier === 'PressureLevelAtmosphere' ? '1 bar atmospheric pressure reference'
                      : scopedBody.surfaceParityTier === 'SmallBodyAnchor' ? 'Small/irregular body (orbital & micro-gravity anchor)'
                        : scopedBody.kind === 'Star' ? 'Stellar photosphere' : 'Non-surface orbital reference'}</dd>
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
          </>
        ) : (
          <div className="shell-card">
            <p className="muted" style={{ margin: 0 }}>
              Loading celestial body definition for {terrestrialBodyTarget.bodyId}…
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
        {family === 'seeded' && target.kind === 'installation' && seededInstanceId ? (
          <>
            <FacilityIndustryPanel
              systemId={target.systemId}
              sectorHint={target.sectorHint ?? { x: 0, y: 0, z: 0 }}
              bodyId={target.installationId}
              bodyName={inst?.name ?? target.installationId}
              isOrbitalStation
              instanceId={seededInstanceId}
              revision={seededRevision}
              atTicks={seededAtTicks}
              running={seededRunning}
              mode={observerMode}
              observerId={observerId}
              onRevisionBump={onSeededRevisionBump}
              onOpenOrders={
                onOpenOrdersScope
                  ? (facilityId, label) => onOpenOrdersScope({ systemId: target.systemId, bodyId: target.installationId, entityId: facilityId, label })
                  : undefined
              }
            />
            <LogisticsPanel
              systemId={target.systemId}
              sectorHint={target.sectorHint ?? { x: 0, y: 0, z: 0 }}
              bodyId={target.installationId}
              bodyName={inst?.name ?? target.installationId}
              isOrbitalStation
              instanceId={seededInstanceId}
              revision={seededRevision}
              atTicks={seededAtTicks}
              running={seededRunning}
              mode={observerMode}
              observerId={observerId}
              materials={[]}
              selectedEntityId=""
              onRevisionBump={onSeededRevisionBump}
              onOpenOrders={
                onOpenOrdersScope
                  ? (entityId, label) => onOpenOrdersScope({ systemId: target.systemId, bodyId: target.installationId, entityId, label })
                  : undefined
              }
            />
            <SettlementPopulationPanel
              systemId={target.systemId}
              sectorHint={target.sectorHint ?? { x: 0, y: 0, z: 0 }}
              bodyId={target.installationId}
              bodyName={inst?.name ?? target.installationId}
              instanceId={seededInstanceId}
              revision={seededRevision}
              atTicks={seededAtTicks}
              running={seededRunning}
              mode={observerMode}
              observerId={observerId}
              onRevisionBump={onSeededRevisionBump}
            />
          </>
        ) : (
          <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
            Switch to a Seeded campaign to commission and manage orbital industrial facilities.
          </p>
        )}
      </div>
    </div>
  )
}
