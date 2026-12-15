import PlanetActionIcon from './PlanetActionIcon'
import { useEffect, useMemo, useState } from 'react'
import type { UniverseMode } from '../galaxy-lab/universeApi.ts'
import { shellApi, type ScopedPlanetaryEntityView } from '../shell/shellApi.ts'
import {
  formatCoordinate,
  formatNumber,
  mvpFixtureKinds,
  type Coordinate,
  type MvpFixtureKind,
  type PlanetaryLiquidName,
  type PlanetaryMobilityProfile,
  type PlanetaryNotificationPreferences,
  type PlanetaryPlacementEvaluation,
  type PlanetaryRouteMode,
  type PlanetaryRoutePlan,
  type PlanetaryWaypoint,
} from './planetary.ts'
import { operationalStateLabel } from './terrestrialMapGeometry.ts'

const ALL_LIQUIDS: readonly PlanetaryLiquidName[] = ['water', 'brine', 'methane', 'ethane']

function formatDurationSeconds(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds <= 0) return '0 s'
  if (seconds < 90) return `${Math.round(seconds)} s`
  const mins = Math.floor(seconds / 60)
  if (mins < 90) return `${mins}m ${Math.round(seconds % 60)}s`
  const hours = Math.floor(mins / 60)
  if (hours < 48) return `${hours}h ${mins % 60}m`
  const days = Math.floor(hours / 24)
  return `${days}d ${hours % 24}h`
}

function formatSpeedReadout(mps: number, isNavalOrAir: boolean): string {
  if (!Number.isFinite(mps)) return '—'
  if (isNavalOrAir) {
    const knots = mps * 1.943844
    return `${mps.toFixed(1)} m/s (${knots.toFixed(1)} kt)`
  }
  return `${mps.toFixed(1)} m/s (${(mps * 3.6).toFixed(1)} km/h)`
}

export type TerrestrialOpsPanelProps = {
  readonly systemId: string
  readonly sectorHint: { readonly x: number; readonly y: number; readonly z: number }
  readonly bodyId: string
  readonly bodyName: string
  readonly hasSolidSurface: boolean
  readonly instanceId: string
  readonly revision: number
  readonly running: boolean
  readonly mode: UniverseMode
  readonly observerId: string
  readonly entities: readonly ScopedPlanetaryEntityView[]
  readonly mobilityPresets: readonly PlanetaryMobilityProfile[]
  readonly selectedEntityId: string
  readonly inspectLocation: Coordinate
  readonly plottingMode: 'none' | 'direct' | 'course'
  readonly draftWaypoints: readonly PlanetaryWaypoint[]
  readonly draftPreview: PlanetaryRoutePlan | null
  readonly routeMode: PlanetaryRouteMode
  readonly onSelectEntity: (id: string) => void
  readonly onLocateEntity: (entity: ScopedPlanetaryEntityView) => void
  readonly onInspectCoordinateChange: (coord: Coordinate) => void
  readonly onPlottingModeChange: (mode: 'none' | 'direct' | 'course') => void
  readonly onRouteModeChange: (mode: PlanetaryRouteMode) => void
  readonly onDraftWaypointsChange: (waypoints: PlanetaryWaypoint[]) => void
  readonly onDraftPreviewChange: (preview: PlanetaryRoutePlan | null) => void
  readonly onEntitiesUpdated: (entities: readonly ScopedPlanetaryEntityView[], nextRevision: number, editedId?: string | null) => void
  readonly onOpenOrders?: (entityId?: string, label?: string) => void
}

export default function TerrestrialOpsPanel({
  systemId,
  sectorHint,
  bodyId,
  bodyName,
  hasSolidSurface,
  instanceId,
  revision,
  running,
  mode,
  observerId,
  entities,
  mobilityPresets,
  selectedEntityId,
  inspectLocation,
  plottingMode,
  draftWaypoints,
  draftPreview,
  routeMode,
  onSelectEntity,
  onLocateEntity,
  onInspectCoordinateChange,
  onPlottingModeChange,
  onRouteModeChange,
  onDraftWaypointsChange,
  onDraftPreviewChange,
  onEntitiesUpdated,
  onOpenOrders,
}: TerrestrialOpsPanelProps) {
  const selectedEntity = useMemo(
    () => entities.find((e) => e.id === selectedEntityId) ?? null,
    [entities, selectedEntityId],
  )
  const selectedProfile = selectedEntity?.mobilityProfile ?? null
  const isMobileSelected = Boolean(selectedProfile && selectedProfile.propulsion !== 'Stationary' && selectedProfile.maxSpeedMps > 0)
  const isSubSelected = selectedEntity?.kind === 'submarine'
  const isAirSelected = selectedEntity?.kind === 'atmosphericCraft' || selectedEntity?.kind === 'atmosphericVehicle'
  const isNavalOrAirSelected = isSubSelected || isAirSelected || selectedEntity?.kind === 'navalShip'

  // Operational command inputs synced when selectedEntity changes
  const [directHeading, setDirectHeading] = useState('0')
  const [directSpeed, setDirectSpeed] = useState('12')
  const [directDepth, setDirectDepth] = useState('120')
  const [directAltKm, setDirectAltKm] = useState('6')
  const [opsBusy, setOpsBusy] = useState(false)
  const [opsNotice, setOpsNotice] = useState<string | null>(null)
  const [opsError, setOpsError] = useState<string | null>(null)
  const [previewBusy, setPreviewBusy] = useState(false)

  // Developer creation drawer state
  const [devOpen, setDevOpen] = useState(() => entities.length === 0)
  const [draftKind, setDraftKind] = useState<MvpFixtureKind>(() => (hasSolidSurface ? 'tankCompany' : 'atmosphericCraft'))
  const [draftPresetName, setDraftPresetName] = useState<string>('')
  const [draftHeading, setDraftHeading] = useState('0')
  const [draftDepth, setDraftDepth] = useState('120')
  const [draftAltKm, setDraftAltKm] = useState('6')
  const [draftQuantity, setDraftQuantity] = useState('14')
  const [draftLabel, setDraftLabel] = useState('')
  const [showAdvancedProfile, setShowAdvancedProfile] = useState(false)
  const [customProfile, setCustomProfile] = useState<PlanetaryMobilityProfile | null>(null)
  const [validation, setValidation] = useState<PlanetaryPlacementEvaluation | null>(null)
  const [validating, setValidating] = useState(false)

  // Unit config drawer state (for selected entity)
  const [editLabel, setEditLabel] = useState('')
  const [editQuantity, setEditQuantity] = useState('1')
  const [syncedEntityId, setSyncedEntityId] = useState('')

  const selectedArchetype = mvpFixtureKinds.find((k) => k.kind === draftKind) ?? mvpFixtureKinds[0]

  // Sync operational form defaults when switching selected unit (React render-phase prop sync, no effect cascade)
  if (selectedEntity && selectedEntity.id !== syncedEntityId) {
    setSyncedEntityId(selectedEntity.id)
    setDirectHeading(String(Math.round((selectedEntity.orderedHeadingDegrees ?? selectedEntity.headingDegrees) * 10) / 10))
    const defaultSpd = selectedEntity.orderedSpeedMps > 0
      ? selectedEntity.orderedSpeedMps
      : (selectedEntity.mobilityProfile?.cruiseSpeedMps ?? 12)
    setDirectSpeed(String(Math.round(defaultSpd * 10) / 10))
    setDirectDepth(String(Math.round(selectedEntity.targetDepthMetres ?? selectedEntity.depthMetres ?? 120)))
    setDirectAltKm(String(Math.round((selectedEntity.targetAltitudeKm ?? selectedEntity.heightKm ?? 6) * 100) / 100))
    setEditLabel(selectedEntity.label)
    setEditQuantity(String(selectedEntity.quantity ?? 1))
    setOpsError(null)
  } else if (!selectedEntity && syncedEntityId !== '') {
    setSyncedEntityId('')
  }

  // Desktop CMO shortcuts: F2 Direct Control, F3 Course Plotting, Escape closes plotting
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (!selectedEntity || !isMobileSelected) return
      const tag = (event.target as HTMLElement | null)?.tagName
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return
      if (event.key === 'F2') {
        event.preventDefault()
        onPlottingModeChange(plottingMode === 'direct' ? 'none' : 'direct')
      } else if (event.key === 'F3') {
        event.preventDefault()
        onPlottingModeChange(plottingMode === 'course' ? 'none' : 'course')
      } else if (event.key === 'Escape' && plottingMode !== 'none') {
        onPlottingModeChange('none')
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [selectedEntity, isMobileSelected, plottingMode, onPlottingModeChange])

  // Debounced server route preview whenever draftWaypoints or routeMode change
  useEffect(() => {
    if (!selectedEntity || !isMobileSelected || draftWaypoints.length === 0) {
      onDraftPreviewChange(null)
      return
    }
    let cancelled = false
    const timer = window.setTimeout(() => {
      if (!cancelled) setPreviewBusy(true)
      const parsedSpd = Number(directSpeed)
      const parsedDepth = Number(directDepth)
      const parsedAlt = Number(directAltKm)
      void shellApi
        .previewPlanetaryRoute(mode, observerId, {
          systemId,
          bodyId,
          entityId: selectedEntity.id,
          waypoints: draftWaypoints,
          routeMode,
          orderedSpeedMps: Number.isFinite(parsedSpd) && parsedSpd > 0 ? parsedSpd : undefined,
          targetDepthMetres: isSubSelected && Number.isFinite(parsedDepth) ? parsedDepth : undefined,
          targetAltitudeKm: isAirSelected && Number.isFinite(parsedAlt) ? parsedAlt : undefined,
          sectorX: sectorHint.x,
          sectorY: sectorHint.y,
          sectorZ: sectorHint.z,
        })
        .then((plan) => {
          if (!cancelled) {
            onDraftPreviewChange(plan)
            setPreviewBusy(false)
          }
        })
        .catch(() => {
          if (!cancelled) {
            onDraftPreviewChange(null)
            setPreviewBusy(false)
          }
        })
    }, 140)
    return () => {
      cancelled = true
      window.clearTimeout(timer)
    }
  }, [
    selectedEntity,
    isMobileSelected,
    draftWaypoints,
    routeMode,
    directSpeed,
    directDepth,
    directAltKm,
    isSubSelected,
    isAirSelected,
    mode,
    observerId,
    systemId,
    bodyId,
    sectorHint.x,
    sectorHint.y,
    sectorHint.z,
    onDraftPreviewChange,
  ])

  // Active mobility profile for developer placement
  const activeDraftProfile = useMemo<PlanetaryMobilityProfile | undefined>(() => {
    if (customProfile) return customProfile
    if (draftPresetName) {
      const found = mobilityPresets.find((p) => p.profileName === draftPresetName)
      if (found) return found
    }
    return undefined
  }, [customProfile, draftPresetName, mobilityPresets])

  // Live developer placement validation
  const latDeg = inspectLocation.latitudeDegrees
  const lonDeg = inspectLocation.longitudeDegrees
  const parsedDraftHeading = Number(draftHeading)
  const parsedDraftDepth = Number(draftDepth)
  const parsedDraftAltKm = Number(draftAltKm)

  useEffect(() => {
    if (!devOpen || !Number.isFinite(latDeg) || Math.abs(latDeg) > 90 || !Number.isFinite(lonDeg)) return
    let cancelled = false
    const timer = window.setTimeout(() => {
      if (!cancelled) setValidating(true)
      void shellApi
        .validatePlanetaryPlacement(mode, observerId, {
          systemId,
          bodyId,
          kind: draftKind,
          latitudeDegrees: latDeg,
          longitudeDegrees: lonDeg,
          headingDegrees: Number.isFinite(parsedDraftHeading) ? parsedDraftHeading : 0,
          depthMetres: selectedArchetype.allowDepth && Number.isFinite(parsedDraftDepth) ? parsedDraftDepth : undefined,
          altitudeKm: selectedArchetype.allowAltitude && Number.isFinite(parsedDraftAltKm) ? parsedDraftAltKm : undefined,
          mobilityProfile: activeDraftProfile,
          sectorX: sectorHint.x,
          sectorY: sectorHint.y,
          sectorZ: sectorHint.z,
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
    devOpen,
    mode,
    observerId,
    systemId,
    bodyId,
    sectorHint.x,
    sectorHint.y,
    sectorHint.z,
    draftKind,
    latDeg,
    lonDeg,
    parsedDraftHeading,
    parsedDraftDepth,
    parsedDraftAltKm,
    selectedArchetype.allowDepth,
    selectedArchetype.allowAltitude,
    activeDraftProfile,
    entities.length,
  ])

  const handleSelectDraftKind = (kind: MvpFixtureKind) => {
    setDraftKind(kind)
    setCustomProfile(null)
    setDraftPresetName('')
    setOpsError(null)
    setOpsNotice(null)
    const meta = mvpFixtureKinds.find((k) => k.kind === kind)
    if (meta) {
      setDraftQuantity(String(meta.defaultQuantity))
      if (meta.allowDepth) setDraftDepth(String(meta.defaultDepthMetres))
      if (meta.allowAltitude) setDraftAltKm(String(meta.defaultAltitudeKm))
    }
  }

  const applyPresetToDraft = (preset: PlanetaryMobilityProfile) => {
    setDraftPresetName(preset.profileName)
    setCustomProfile({ ...preset, eligibleLiquids: [...preset.eligibleLiquids] })
    if (preset.domain === 'Atmospheric') {
      setDraftAltKm(String(Math.min(preset.maxAltitudeKm * 0.4, Math.max(0.5, Number(draftAltKm) || 6))))
    }
  }

  const seedEditableProfile = (): PlanetaryMobilityProfile => {
    if (customProfile) return customProfile
    const domainForKind =
      draftKind === 'tankCompany' ? 'LandSurface'
        : draftKind === 'navalShip' ? 'OceanSurface'
          : draftKind === 'submarine' ? 'SubmergedLiquid'
            : draftKind === 'atmosphericCraft' ? 'Atmospheric'
              : draftKind === 'subterraneanFacility' ? 'SubterraneanLand'
                : 'LandSurface'
    const base = mobilityPresets.find((p) => p.profileName === draftPresetName)
      ?? mobilityPresets.find((p) => p.domain === domainForKind)
      ?? mobilityPresets[0]
    return base
      ? { ...base, eligibleLiquids: [...base.eligibleLiquids] }
      : {
          domain: domainForKind,
          propulsion: 'TrackedArmor',
          maxSpeedMps: 18,
          cruiseSpeedMps: 12,
          creepSpeedMps: 5,
          minAirspeedMps: 0,
          accelerationMps2: 1.4,
          decelerationMps2: 2.8,
          turnRateDegPerSec: 18,
          maxSlopeDegrees: 26,
          minDraftMetres: 0,
          minDepthMetres: 0,
          maxDepthMetres: 0,
          verticalRateMps: 0,
          minAtmosphereDensityKgPerM3: 0,
          referenceAtmosphereDensityKgPerM3: 0,
          maxAltitudeKm: 0,
          minAglMetres: 0,
          canHover: false,
          canCrossRivers: false,
          eligibleLiquids: [],
          profileName: 'Custom',
        }
  }

  const handlePlace = async () => {
    if (running || opsBusy || !validation?.isValid) return
    setOpsBusy(true)
    setOpsError(null)
    setOpsNotice(null)
    try {
      const qty = Math.max(1, Math.round(Number(draftQuantity) || selectedArchetype.defaultQuantity))
      const res = await shellApi.placePlanetaryEntity(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        kind: draftKind,
        latitudeDegrees: latDeg,
        longitudeDegrees: lonDeg,
        headingDegrees: Number.isFinite(parsedDraftHeading) ? parsedDraftHeading : 0,
        depthMetres: selectedArchetype.allowDepth && Number.isFinite(parsedDraftDepth) ? parsedDraftDepth : undefined,
        altitudeKm: selectedArchetype.allowAltitude && Number.isFinite(parsedDraftAltKm) ? parsedDraftAltKm : undefined,
        quantity: qty,
        label: draftLabel.trim() || undefined,
        mobilityProfile: activeDraftProfile,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      onEntitiesUpdated(res.entities, res.revision, res.editedEntityId)
      if (res.editedEntityId) onSelectEntity(res.editedEntityId)
      setDraftLabel('')
      setOpsNotice(`Placed ${selectedArchetype.label} at ${formatCoordinate(inspectLocation)}.`)
    } catch (err) {
      setOpsError(err instanceof Error ? err.message : 'Placement failed.')
    } finally {
      setOpsBusy(false)
    }
  }

  const runOrder = async (
    operation: 'direct' | 'route' | 'update' | 'stop' | 'hold' | 'loiter' | 'cancel',
    extra?: {
      headingDegrees?: number | null
      orderedSpeedMps?: number | null
      targetDepthMetres?: number | null
      targetAltitudeKm?: number | null
      waypoints?: readonly PlanetaryWaypoint[]
      routeMode?: PlanetaryRouteMode
    },
  ) => {
    if (!selectedEntity || running || opsBusy) return
    setOpsBusy(true)
    setOpsError(null)
    setOpsNotice(null)
    try {
      const res = await shellApi.executePlanetaryOrder(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        entityId: selectedEntity.id,
        operation,
        ...extra,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      onEntitiesUpdated(res.entities, res.revision, res.editedEntityId)
      if (operation === 'route') {
        onDraftWaypointsChange([])
        onDraftPreviewChange(null)
        onPlottingModeChange('none')
        setOpsNotice(`Committed ${extra?.routeMode ?? routeMode} route for ${selectedEntity.label}.`)
      } else if (operation === 'direct') {
        setOpsNotice(`Direct course set for ${selectedEntity.label}.`)
      } else if (operation === 'update') {
        setOpsNotice(`Updated speed/vertical orders for ${selectedEntity.label}.`)
      } else {
        setOpsNotice(`Issued ${operation.toUpperCase()} order to ${selectedEntity.label}.`)
      }
    } catch (err) {
      setOpsError(err instanceof Error ? err.message : 'Order failed.')
    } finally {
      setOpsBusy(false)
    }
  }

  const handleToggleNotification = async (patch: Partial<PlanetaryNotificationPreferences>) => {
    if (!selectedEntity || running || opsBusy) return
    const current: PlanetaryNotificationPreferences = selectedEntity.notifications ?? {
      interruptOnArrival: true,
      interruptOnWaypoint: false,
      interruptOnObstruction: true,
      interruptOnVerticalComplete: false,
      recordEvents: true,
    }
    setOpsBusy(true)
    setOpsError(null)
    try {
      const res = await shellApi.configurePlanetaryEntity(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        entityId: selectedEntity.id,
        notifications: { ...current, ...patch },
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      onEntitiesUpdated(res.entities, res.revision, res.editedEntityId)
    } catch (err) {
      setOpsError(err instanceof Error ? err.message : 'Failed to save notification preference.')
    } finally {
      setOpsBusy(false)
    }
  }

  const handleSaveUnitConfig = async () => {
    if (!selectedEntity || running || opsBusy) return
    setOpsBusy(true)
    setOpsError(null)
    try {
      const res = await shellApi.configurePlanetaryEntity(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        entityId: selectedEntity.id,
        label: editLabel.trim() || selectedEntity.label,
        quantity: Math.max(1, Math.round(Number(editQuantity) || selectedEntity.quantity || 1)),
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      onEntitiesUpdated(res.entities, res.revision, res.editedEntityId)
      setOpsNotice(`Updated ${selectedEntity.label}.`)
    } catch (err) {
      setOpsError(err instanceof Error ? err.message : 'Configuration update failed.')
    } finally {
      setOpsBusy(false)
    }
  }

  const handleRepositionSelected = async () => {
    if (!selectedEntity || running || opsBusy) return
    setOpsBusy(true)
    setOpsError(null)
    try {
      const res = await shellApi.repositionPlanetaryEntity(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        entityId: selectedEntity.id,
        latitudeDegrees: latDeg,
        longitudeDegrees: lonDeg,
        headingDegrees: Number(directHeading) || selectedEntity.headingDegrees,
        depthMetres: isSubSelected || selectedEntity.kind === 'subterraneanFacility' ? (Number(directDepth) || selectedEntity.depthMetres) : undefined,
        altitudeKm: isAirSelected ? (Number(directAltKm) || selectedEntity.heightKm) : undefined,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      onEntitiesUpdated(res.entities, res.revision, res.editedEntityId)
      setOpsNotice(`Developer repositioned ${selectedEntity.label} to ${formatCoordinate(inspectLocation)}.`)
    } catch (err) {
      setOpsError(err instanceof Error ? err.message : 'Reposition failed.')
    } finally {
      setOpsBusy(false)
    }
  }

  const handleRemove = async (entityId: string) => {
    if (running || opsBusy) return
    setOpsBusy(true)
    setOpsError(null)
    setOpsNotice(null)
    try {
      const res = await shellApi.removePlanetaryEntity(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        entityId,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      onEntitiesUpdated(res.entities, res.revision, null)
      if (selectedEntityId === entityId) {
        onSelectEntity('')
        onPlottingModeChange('none')
        onDraftWaypointsChange([])
        onDraftPreviewChange(null)
      }
      setOpsNotice('Removed entity.')
    } catch (err) {
      setOpsError(err instanceof Error ? err.message : 'Removal failed.')
    } finally {
      setOpsBusy(false)
    }
  }

  const airPresets = useMemo(
    () => mobilityPresets.filter((p) => p.domain === 'Atmospheric'),
    [mobilityPresets],
  )

  const stateClass =
    selectedEntity?.operationalState === 'MovingDirect' || selectedEntity?.operationalState === 'FollowingRoute'
      ? 'active'
      : selectedEntity?.operationalState === 'Blocked' || selectedEntity?.operationalState === 'EnvironmentalLimit'
        ? 'warn'
        : ''

  return (
    <div className="terrestrial-ops-shell">
      {running && (
        <div className="shell-notice" role="status" style={{ fontSize: '0.78rem' }}>
          Simulation clock is running — telemetry updates live. Pause clock to issue orders or place units.
        </div>
      )}
      {opsNotice && <p style={{ margin: 0, fontSize: '0.8rem', color: '#87e4bd' }}>{opsNotice}</p>}
      {opsError && <p role="alert" style={{ margin: 0, fontSize: '0.8rem', color: '#ff9d8f' }}>{opsError}</p>}

      {/* 1. Selected Unit CMO Operational Command Center */}
      {selectedEntity && (
        <section className="terrestrial-panel selected-ops" aria-label="Selected terrestrial unit operations">
          <div className="terrestrial-header">
            <div>
              <strong style={{ fontSize: '0.96rem' }}>
                {selectedEntity.label}
                {selectedEntity.quantity > 1 ? ` (×${selectedEntity.quantity})` : ''}
              </strong>
              <span className="muted" style={{ fontSize: '0.76rem', marginLeft: '0.45rem' }}>
                {selectedProfile?.profileName ?? selectedEntity.kind} · {formatCoordinate(selectedEntity)}
              </span>
            </div>
            <div style={{ display: 'flex', alignItems: 'center', gap: '0.35rem', flexWrap: 'wrap' }}>
              {onOpenOrders && (
                <button
                  type="button"
                  className="shell-btn primary"
                  style={{ padding: '0.24rem 0.55rem', fontSize: '0.74rem' }}
                  onClick={() => onOpenOrders(selectedEntity.id, selectedEntity.label)}
                >
                  Orders in Ops →
                </button>
              )}
              <span className={`terrestrial-state-pill ${stateClass}`}>
                {operationalStateLabel(selectedEntity.operationalState)}
              </span>
            </div>
          </div>

          {selectedEntity.statusReason && (
            <div style={{ fontSize: '0.78rem', color: stateClass === 'warn' ? '#ffb1a3' : '#9ec4dc' }}>
              {selectedEntity.statusReason}
            </div>
          )}

          <dl className="terrestrial-kpi-grid" style={{ margin: 0 }}>
            <div className="terrestrial-kpi">
              <dt>Speed / Ordered</dt>
              <dd>
                {formatSpeedReadout(selectedEntity.currentSpeedMps, isNavalOrAirSelected)}
                {isMobileSelected && selectedEntity.orderedSpeedMps !== selectedEntity.currentSpeedMps
                  ? ` → ${selectedEntity.orderedSpeedMps.toFixed(1)} m/s`
                  : ''}
              </dd>
            </div>
            <div className="terrestrial-kpi">
              <dt>Heading</dt>
              <dd>
                {formatNumber(selectedEntity.headingDegrees, 1)}°
                {selectedEntity.orderedHeadingDegrees != null && Math.abs(selectedEntity.orderedHeadingDegrees - selectedEntity.headingDegrees) > 0.5
                  ? ` → ${formatNumber(selectedEntity.orderedHeadingDegrees, 0)}°`
                  : ''}
              </dd>
            </div>
            <div className="terrestrial-kpi">
              <dt>{isSubSelected ? 'Depth' : isAirSelected ? 'Altitude / AGL' : 'Elevation'}</dt>
              <dd>
                {isSubSelected
                  ? `${formatNumber(selectedEntity.depthMetres, 0)} m${selectedEntity.targetDepthMetres != null ? ` → ${formatNumber(selectedEntity.targetDepthMetres, 0)} m` : ''}`
                  : isAirSelected
                    ? `${formatNumber(selectedEntity.heightKm, 2)} km${selectedEntity.aglMetres != null ? ` (${formatNumber(selectedEntity.aglMetres, 0)} m AGL)` : ''}`
                    : `${formatNumber(selectedEntity.heightKm * 1000, 0)} m`}
              </dd>
            </div>
            {selectedEntity.activeRoute && (
              <div className="terrestrial-kpi">
                <dt>Route Progress</dt>
                <dd>
                  WP {selectedEntity.activeRoute.nextWaypointIndex + 1}/{selectedEntity.activeRoute.waypoints.length} ·{' '}
                  {formatNumber(selectedEntity.activeRoute.totalRemainingDistanceKm, 1)} km
                </dd>
              </div>
            )}
            {selectedEntity.mobilitySnapshot && (
              <div className="terrestrial-kpi">
                <dt>Local Envelope</dt>
                <dd>
                  {selectedEntity.mobilitySnapshot.isTraversable
                    ? `Max ${formatNumber(selectedEntity.mobilitySnapshot.effectiveMaxSpeedMps, 1)} m/s (${Math.round(selectedEntity.mobilitySnapshot.speedMultiplier * 100)}%)`
                    : 'Blocked / Limit'}
                </dd>
              </div>
            )}
          </dl>

          {selectedEntity.mobilitySnapshot && (
            <div className="terrestrial-modifiers">
              {selectedEntity.mobilitySnapshot.biomeName && (
                <span className="terrestrial-mod-chip">Biome: {selectedEntity.mobilitySnapshot.biomeName}</span>
              )}
              {selectedEntity.mobilitySnapshot.slopeDegrees != null && (
                <span className="terrestrial-mod-chip">Slope: {selectedEntity.mobilitySnapshot.slopeDegrees.toFixed(1)}°</span>
              )}
              {selectedEntity.mobilitySnapshot.localGravityMps2 != null && (
                <span className="terrestrial-mod-chip">g: {selectedEntity.mobilitySnapshot.localGravityMps2.toFixed(2)} m/s²</span>
              )}
              {selectedEntity.mobilitySnapshot.liquid && selectedEntity.mobilitySnapshot.liquidDepthMetres != null && (
                <span className="terrestrial-mod-chip">
                  Fluid: {selectedEntity.mobilitySnapshot.liquid} ({formatNumber(selectedEntity.mobilitySnapshot.liquidDepthMetres, 0)} m deep)
                </span>
              )}
              {selectedEntity.mobilitySnapshot.localAtmosphereDensityKgPerM3 != null && isAirSelected && (
                <span className="terrestrial-mod-chip">
                  Atmo: {selectedEntity.mobilitySnapshot.localAtmosphereDensityKgPerM3.toFixed(3)} kg/m³
                  {selectedEntity.mobilitySnapshot.effectiveMinAirspeedMps != null ? ` · Stall ${selectedEntity.mobilitySnapshot.effectiveMinAirspeedMps.toFixed(0)} m/s` : ''}
                  {selectedEntity.mobilitySnapshot.dynamicCeilingKm != null ? ` · Ceil ${selectedEntity.mobilitySnapshot.dynamicCeilingKm.toFixed(1)} km` : ''}
                </span>
              )}
              {selectedEntity.mobilitySnapshot.modifiers.map((mod, idx) => (
                <span key={`${mod.factor}-${idx}`} className="terrestrial-mod-chip" title={mod.detail}>
                  {mod.factor}: {mod.multiplier.toFixed(2)}×
                </span>
              ))}
            </div>
          )}

          {/* CMO Primary Action Bar (F2 Direct / F3 Course / Hold-Loiter / Cancel) */}
          {isMobileSelected && selectedProfile && (
            <>
              <div className="terrestrial-action-bar" role="group" aria-label="Unit movement orders">
                <button
                  type="button"
                  className={`shell-btn ${plottingMode === 'direct' ? 'primary' : ''}`}
                  onClick={() => onPlottingModeChange(plottingMode === 'direct' ? 'none' : 'direct')}
                >
                  Direct Control (F2)
                </button>
                <button
                  type="button"
                  className={`shell-btn ${plottingMode === 'course' ? 'primary' : ''}`}
                  onClick={() => onPlottingModeChange(plottingMode === 'course' ? 'none' : 'course')}
                >
                  {plottingMode === 'course' ? 'Done Plotting (F3)' : 'Plot Course (F3)'}
                </button>
                <button
                  type="button"
                  className="shell-btn"
                  disabled={running || opsBusy}
                  onClick={() => void runOrder(isAirSelected && !selectedProfile.canHover ? 'loiter' : 'hold')}
                >
                  {isAirSelected && !selectedProfile.canHover ? 'Loiter Orbit' : 'Stop / Hold'}
                </button>
                {(selectedEntity.activeRoute || selectedEntity.directOrder) && (
                  <button
                    type="button"
                    className="shell-btn"
                    disabled={running || opsBusy}
                    onClick={() => void runOrder('cancel')}
                  >
                    Cancel Orders
                  </button>
                )}
              </div>

              {/* F2 Direct Speed / Heading / Vertical Panel */}
              {plottingMode === 'direct' && (
                <div style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem', borderTop: '1px solid #1f3c52', paddingTop: '0.5rem' }}>
                  <div className="terrestrial-action-bar" role="group" aria-label="Speed presets">
                    <button
                      type="button"
                      className="shell-btn"
                      onClick={() => setDirectSpeed(String(Math.round(selectedProfile.creepSpeedMps * 10) / 10))}
                    >
                      Creep ({selectedProfile.creepSpeedMps.toFixed(0)} m/s)
                    </button>
                    <button
                      type="button"
                      className="shell-btn"
                      onClick={() => setDirectSpeed(String(Math.round(selectedProfile.cruiseSpeedMps * 10) / 10))}
                    >
                      Cruise ({selectedProfile.cruiseSpeedMps.toFixed(0)} m/s)
                    </button>
                    <button
                      type="button"
                      className="shell-btn"
                      onClick={() => setDirectSpeed(String(Math.round(selectedProfile.maxSpeedMps * 10) / 10))}
                    >
                      Flank ({selectedProfile.maxSpeedMps.toFixed(0)} m/s)
                    </button>
                  </div>

                  <div className="terrestrial-control-grid">
                    <label className="terrestrial-field">
                      Ordered Speed (m/s)
                      <input
                        className="shell-input"
                        type="number"
                        min={selectedProfile.minAirspeedMps}
                        max={selectedProfile.maxSpeedMps}
                        step="any"
                        value={directSpeed}
                        onChange={(e) => setDirectSpeed(e.target.value)}
                      />
                    </label>
                    <label className="terrestrial-field">
                      Heading (0–360°)
                      <input
                        className="shell-input"
                        type="number"
                        min={0}
                        max={360}
                        step="any"
                        value={directHeading}
                        onChange={(e) => setDirectHeading(e.target.value)}
                      />
                    </label>
                    {isSubSelected && (
                      <label className="terrestrial-field">
                        Target Depth (m)
                        <input
                          className="shell-input"
                          type="number"
                          min={selectedProfile.minDepthMetres}
                          max={selectedProfile.maxDepthMetres}
                          step={5}
                          value={directDepth}
                          onChange={(e) => setDirectDepth(e.target.value)}
                        />
                      </label>
                    )}
                    {isAirSelected && (
                      <label className="terrestrial-field">
                        Target Altitude (km)
                        <input
                          className="shell-input"
                          type="number"
                          min={0.05}
                          max={Math.max(1, selectedProfile.maxAltitudeKm)}
                          step={0.25}
                          value={directAltKm}
                          onChange={(e) => setDirectAltKm(e.target.value)}
                        />
                      </label>
                    )}
                  </div>

                  <label style={{ display: 'flex', alignItems: 'center', gap: '0.55rem', fontSize: '0.75rem', color: '#8fb1ca' }}>
                    <span>Heading</span>
                    <input
                      type="range"
                      style={{ flex: 1 }}
                      min={0}
                      max={359}
                      step={1}
                      value={Math.max(0, Math.min(359, Math.round(Number(directHeading) || 0)))}
                      onChange={(e) => setDirectHeading(e.target.value)}
                    />
                    <span style={{ minWidth: 42, textAlign: 'right' }}>{Math.round(Number(directHeading) || 0)}°</span>
                  </label>

                  <div className="terrestrial-action-bar">
                    <button
                      type="button"
                      className="shell-btn primary"
                      disabled={running || opsBusy}
                      onClick={() =>
                        void runOrder('direct', {
                          headingDegrees: Number(directHeading) || 0,
                          orderedSpeedMps: Number(directSpeed) || selectedProfile.cruiseSpeedMps,
                          targetDepthMetres: isSubSelected ? Number(directDepth) : undefined,
                          targetAltitudeKm: isAirSelected ? Number(directAltKm) : undefined,
                        })
                      }
                    >
                      Set Direct Course
                    </button>
                    <button
                      type="button"
                      className="shell-btn"
                      disabled={running || opsBusy}
                      title="Update speed or depth/altitude while keeping an active route or loiter"
                      onClick={() =>
                        void runOrder('update', {
                          orderedSpeedMps: Number(directSpeed) || selectedProfile.cruiseSpeedMps,
                          targetDepthMetres: isSubSelected ? Number(directDepth) : undefined,
                          targetAltitudeKm: isAirSelected ? Number(directAltKm) : undefined,
                        })
                      }
                    >
                      Apply Speed / Vertical Mid-Course
                    </button>
                  </div>
                </div>
              )}

              {/* F3 Multi-Waypoint Course Plotting Panel */}
              {plottingMode === 'course' && (
                <div style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem', borderTop: '1px solid #1f3c52', paddingTop: '0.5rem' }}>
                  <div className="terrestrial-header">
                    <span style={{ fontSize: '0.8rem', color: '#9ce6c7' }}>
                      Tap or click the 2D/3D map to append waypoints ({draftWaypoints.length} user waypoints).
                    </span>
                    <div className="ms-segmented" role="group" aria-label="Routing mode">
                      <button
                        type="button"
                        className={routeMode === 'Auto' ? 'active' : ''}
                        onClick={() => onRouteModeChange('Auto')}
                      >
                        Auto Route
                      </button>
                      <button
                        type="button"
                        className={routeMode === 'Manual' ? 'active' : ''}
                        onClick={() => onRouteModeChange('Manual')}
                      >
                        Manual (Strict)
                      </button>
                    </div>
                  </div>

                  {draftWaypoints.length > 0 && (
                    <div className="terrestrial-waypoint-list">
                      {draftWaypoints.map((wp, idx) => (
                        <div key={wp.id} className="terrestrial-waypoint-row">
                          <strong>WP {idx + 1}</strong>
                          <span className="muted">{formatCoordinate(wp)}</span>
                          <label style={{ display: 'inline-flex', alignItems: 'center', gap: '0.25rem', fontSize: '0.73rem' }}>
                            Spd
                            <input
                              className="shell-input"
                              type="number"
                              style={{ width: 68, padding: '0.18rem 0.35rem', minHeight: 28 }}
                              placeholder={directSpeed}
                              value={wp.speedMps ?? ''}
                              onChange={(e) => {
                                const val = e.target.value === '' ? null : Number(e.target.value)
                                onDraftWaypointsChange(draftWaypoints.map((w, i) => (i === idx ? { ...w, speedMps: Number.isFinite(val as number) ? val : null } : w)))
                              }}
                            />
                          </label>
                          {isSubSelected && (
                            <label style={{ display: 'inline-flex', alignItems: 'center', gap: '0.25rem', fontSize: '0.73rem' }}>
                              Depth m
                              <input
                                className="shell-input"
                                type="number"
                                style={{ width: 68, padding: '0.18rem 0.35rem', minHeight: 28 }}
                                placeholder={directDepth}
                                value={wp.depthMetres ?? ''}
                                onChange={(e) => {
                                  const val = e.target.value === '' ? null : Number(e.target.value)
                                  onDraftWaypointsChange(draftWaypoints.map((w, i) => (i === idx ? { ...w, depthMetres: Number.isFinite(val as number) ? val : null } : w)))
                                }}
                              />
                            </label>
                          )}
                          {isAirSelected && (
                            <label style={{ display: 'inline-flex', alignItems: 'center', gap: '0.25rem', fontSize: '0.73rem' }}>
                              Alt km
                              <input
                                className="shell-input"
                                type="number"
                                style={{ width: 68, padding: '0.18rem 0.35rem', minHeight: 28 }}
                                placeholder={directAltKm}
                                value={wp.altitudeKm ?? ''}
                                onChange={(e) => {
                                  const val = e.target.value === '' ? null : Number(e.target.value)
                                  onDraftWaypointsChange(draftWaypoints.map((w, i) => (i === idx ? { ...w, altitudeKm: Number.isFinite(val as number) ? val : null } : w)))
                                }}
                              />
                            </label>
                          )}
                          <div style={{ marginLeft: 'auto', display: 'flex', gap: '0.25rem' }}>
                            <button
                              type="button"
                              className="shell-btn"
                              style={{ padding: '0.16rem 0.42rem', minHeight: 28 }}
                              disabled={idx === 0}
                              onClick={() => {
                                const next = [...draftWaypoints]
                                ;[next[idx - 1], next[idx]] = [next[idx], next[idx - 1]]
                                onDraftWaypointsChange(next)
                              }}
                            >
                              ↑
                            </button>
                            <button
                              type="button"
                              className="shell-btn"
                              style={{ padding: '0.16rem 0.42rem', minHeight: 28 }}
                              disabled={idx === draftWaypoints.length - 1}
                              onClick={() => {
                                const next = [...draftWaypoints]
                                ;[next[idx + 1], next[idx]] = [next[idx], next[idx + 1]]
                                onDraftWaypointsChange(next)
                              }}
                            >
                              ↓
                            </button>
                            <button
                              type="button"
                              className="shell-btn"
                              style={{ padding: '0.16rem 0.42rem', minHeight: 28 }}
                              onClick={() => onDraftWaypointsChange(draftWaypoints.filter((_, i) => i !== idx))}
                            >
                              ✕
                            </button>
                          </div>
                        </div>
                      ))}
                    </div>
                  )}

                  {previewBusy && <span className="muted" style={{ fontSize: '0.76rem' }}>Evaluating route against world terrain &amp; fluids…</span>}

                  {draftPreview && (
                    <div
                      role="status"
                      style={{
                        padding: '0.45rem 0.65rem',
                        borderRadius: 5,
                        fontSize: '0.79rem',
                        border: `1px solid ${draftPreview.isValid ? '#2a6f56' : '#7b3939'}`,
                        background: draftPreview.isValid ? '#102920' : '#291518',
                        color: draftPreview.isValid ? '#9ce6c7' : '#f4a8a8',
                      }}
                    >
                      <strong>{draftPreview.isValid ? '✓ Valid Route' : '✗ Route Blocked'}:</strong> {draftPreview.reason}
                      <div style={{ fontSize: '0.74rem', color: '#9ab9cf', marginTop: '0.2rem' }}>
                        Distance {formatNumber(draftPreview.totalDistanceKm, 1)} km · ETA {formatDurationSeconds(draftPreview.totalDurationSeconds)} ·{' '}
                        {draftPreview.waypoints.filter((w) => w.isUserWaypoint).length} user /{' '}
                        {draftPreview.waypoints.filter((w) => !w.isUserWaypoint).length} auto waypoints
                        {draftPreview.expandedNodes > 0 ? ` · ${draftPreview.expandedNodes} search nodes` : ''}
                      </div>
                    </div>
                  )}

                  <div className="terrestrial-action-bar">
                    <button
                      type="button"
                      className="shell-btn primary"
                      disabled={running || opsBusy || !draftPreview?.isValid || draftWaypoints.length === 0}
                      onClick={() =>
                        void runOrder('route', {
                          waypoints: draftWaypoints,
                          routeMode,
                          orderedSpeedMps: Number(directSpeed) || selectedProfile.cruiseSpeedMps,
                          targetDepthMetres: isSubSelected ? Number(directDepth) : undefined,
                          targetAltitudeKm: isAirSelected ? Number(directAltKm) : undefined,
                        })
                      }
                    >
                      Commit {routeMode} Route
                    </button>
                    <button
                      type="button"
                      className="shell-btn"
                      disabled={draftWaypoints.length === 0}
                      onClick={() => {
                        onDraftWaypointsChange([])
                        onDraftPreviewChange(null)
                      }}
                    >
                      Clear Waypoints
                    </button>
                  </div>
                </div>
              )}

              {/* Per-Unit Notification & Time Interrupt Toggles */}
              <div style={{ borderTop: '1px solid #1f3c52', paddingTop: '0.45rem' }}>
                <div style={{ fontSize: '0.74rem', color: '#85a4ba', marginBottom: '0.2rem' }}>
                  Time-Advance Interrupts &amp; Notices
                </div>
                <div className="terrestrial-notif-grid">
                  <label>
                    <input
                      type="checkbox"
                      disabled={running || opsBusy}
                      checked={selectedEntity.notifications?.interruptOnArrival ?? true}
                      onChange={(e) => void handleToggleNotification({ interruptOnArrival: e.target.checked })}
                    />
                    Arrival
                  </label>
                  <label>
                    <input
                      type="checkbox"
                      disabled={running || opsBusy}
                      checked={selectedEntity.notifications?.interruptOnWaypoint ?? false}
                      onChange={(e) => void handleToggleNotification({ interruptOnWaypoint: e.target.checked })}
                    />
                    Waypoint
                  </label>
                  <label>
                    <input
                      type="checkbox"
                      disabled={running || opsBusy}
                      checked={selectedEntity.notifications?.interruptOnObstruction ?? true}
                      onChange={(e) => void handleToggleNotification({ interruptOnObstruction: e.target.checked })}
                    />
                    Obstruction
                  </label>
                  <label>
                    <input
                      type="checkbox"
                      disabled={running || opsBusy}
                      checked={selectedEntity.notifications?.interruptOnVerticalComplete ?? false}
                      onChange={(e) => void handleToggleNotification({ interruptOnVerticalComplete: e.target.checked })}
                    />
                    Depth / Alt Reached
                  </label>
                </div>
              </div>
            </>
          )}

          {/* Unit Metadata & Developer Instant Reposition */}
          <details style={{ borderTop: '1px solid #1f3c52', paddingTop: '0.45rem' }}>
            <summary style={{ cursor: 'pointer', fontSize: '0.78rem', color: '#9ab9cf' }}>
              Unit Configuration &amp; Developer Reposition
            </summary>
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem', marginTop: '0.45rem' }}>
              <div className="terrestrial-control-grid">
                <label className="terrestrial-field">
                  Unit Label
                  <input className="shell-input" value={editLabel} onChange={(e) => setEditLabel(e.target.value)} />
                </label>
                <label className="terrestrial-field">
                  Aggregate Quantity
                  <input className="shell-input" type="number" min={1} max={10000} value={editQuantity} onChange={(e) => setEditQuantity(e.target.value)} />
                </label>
              </div>
              <div className="terrestrial-action-bar">
                <button type="button" className="shell-btn" disabled={running || opsBusy} onClick={() => void handleSaveUnitConfig()}>
                  Save Label / Quantity
                </button>
                <button
                  type="button"
                  className="shell-btn"
                  disabled={running || opsBusy}
                  onClick={() => void handleRepositionSelected()}
                >
                  Dev Teleport to Map Pin ({formatCoordinate(inspectLocation)})
                </button>
                <button
                  type="button"
                  className="shell-btn danger"
                  disabled={running || opsBusy}
                  onClick={() => void handleRemove(selectedEntity.id)}
                >
                  Delete Unit
                </button>
              </div>
            </div>
          </details>
        </section>
      )}

      {/* 2. Force Roster on This Body */}
      <section className="terrestrial-panel" aria-label="Terrestrial units on body">
        <div className="terrestrial-header">
          <strong style={{ fontSize: '0.88rem' }}>
            Units &amp; Facilities on {bodyName} ({entities.length})
          </strong>
          <button
            type="button"
            className={`shell-btn ${devOpen ? 'primary' : ''}`}
            style={{ fontSize: '0.76rem', padding: '0.26rem 0.55rem' }}
            onClick={() => setDevOpen((open) => !open)}
          >
            {devOpen ? 'Hide Dev Placement' : '+ Dev Spawn / Configure'}
          </button>
        </div>

        {entities.length === 0 ? (
          <p className="muted" style={{ margin: 0, fontSize: '0.8rem' }}>
            No terrestrial units or facilities deployed on {bodyName}. Use Dev Spawn below to create test forces across Land, Naval, Submarine, and Atmospheric domains.
          </p>
        ) : (
          <div style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem' }}>
            {entities.map((item) => {
              const isSel = item.id === selectedEntityId
              const meta = mvpFixtureKinds.find((k) => k.kind === item.kind)
              const hex = meta ? `#${meta.color.toString(16).padStart(6, '0')}` : '#87e4bd'
              const itemStateClass =
                item.operationalState === 'MovingDirect' || item.operationalState === 'FollowingRoute'
                  ? 'active'
                  : item.operationalState === 'Blocked' || item.operationalState === 'EnvironmentalLimit'
                    ? 'warn'
                    : ''
              return (
                <div key={item.id} className={`terrestrial-roster-row${isSel ? ' selected' : ''}`}>
                  <button type="button" className="terrestrial-roster-select" aria-pressed={isSel}
                    onClick={() => onSelectEntity(item.id)}>
                    <span className="terrestrial-roster-name">
                      <span className="terrestrial-roster-marker" style={{ background: hex }} aria-hidden="true" />
                      <strong>{item.label}</strong>
                      {item.quantity > 1 && <span className="muted">×{item.quantity}</span>}
                      <span className={`terrestrial-state-pill ${itemStateClass}`}>
                        {operationalStateLabel(item.operationalState)}
                      </span>
                    </span>
                    <div className="muted" style={{ fontSize: '0.73rem', marginTop: '0.14rem' }}>
                      {formatCoordinate(item)}
                      {item.currentSpeedMps > 0.1 && ` · ${formatNumber(item.currentSpeedMps, 1)} m/s`}
                      {item.depthMetres > 0 && ` · Depth ${formatNumber(item.depthMetres, 0)} m`}
                      {(item.kind === 'atmosphericCraft' || item.kind === 'atmosphericVehicle') && ` · Alt ${formatNumber(item.heightKm, 2)} km`}
                    </div>
                  </button>
                  <div className="terrestrial-roster-actions">
                    <button type="button" className="planet-icon-button" aria-label="Locate on map" title="Locate on map"
                      onClick={() => onLocateEntity(item)}>
                      <PlanetActionIcon name="locate" />
                    </button>
                    <button type="button" className="planet-icon-button remove" aria-label="Remove" title="Remove"
                      disabled={running || opsBusy} onClick={() => void handleRemove(item.id)}>
                      <PlanetActionIcon name="remove" />
                    </button>
                  </div>
                </div>
              )
            })}
          </div>
        )}
      </section>

      {/* 3. Developer Creation & Mobility Configuration Drawer */}
      {devOpen && (
        <section className="terrestrial-panel dev-drawer" aria-label="Developer unit and facility creation">
          <div className="terrestrial-header">
            <div>
              <strong style={{ fontSize: '0.9rem' }}>Developer Unit &amp; Facility Creation</strong>
              <span className="muted" style={{ fontSize: '0.75rem', marginLeft: '0.45rem' }}>
                Tap the map (when not plotting a course) to pick coordinates
              </span>
            </div>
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
                  onClick={() => handleSelectDraftKind(item.kind)}
                >
                  <span style={{ width: 9, height: 9, borderRadius: 2, background: hex, display: 'inline-block' }} />
                  {item.label}
                </button>
              )
            })}
          </div>

          {draftKind === 'atmosphericCraft' && airPresets.length > 0 && (
            <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.35rem', alignItems: 'center' }}>
              <span className="muted" style={{ fontSize: '0.75rem' }}>Airframe preset:</span>
              {airPresets.map((preset) => (
                <button
                  key={preset.profileName}
                  type="button"
                  className={`nav-chip ${(draftPresetName || airPresets[0].profileName) === preset.profileName ? 'active' : ''}`}
                  onClick={() => applyPresetToDraft(preset)}
                >
                  {preset.profileName}
                </button>
              ))}
            </div>
          )}

          <div className="terrestrial-control-grid">
            <label className="terrestrial-field">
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
                  if (Number.isFinite(v)) onInspectCoordinateChange({ latitudeDegrees: Math.max(-90, Math.min(90, v)), longitudeDegrees: lonDeg })
                }}
              />
            </label>
            <label className="terrestrial-field">
              Longitude (°)
              <input
                className="shell-input"
                type="number"
                step="any"
                value={Number.isFinite(lonDeg) ? lonDeg.toFixed(5) : '0'}
                onChange={(e) => {
                  const v = Number(e.target.value)
                  if (Number.isFinite(v)) onInspectCoordinateChange({ latitudeDegrees: latDeg, longitudeDegrees: v })
                }}
              />
            </label>
            <label className="terrestrial-field">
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
            <label className="terrestrial-field">
              Quantity
              <input
                className="shell-input"
                type="number"
                min={1}
                max={10000}
                value={draftQuantity}
                onChange={(e) => setDraftQuantity(e.target.value)}
              />
            </label>
            {selectedArchetype.allowDepth && (
              <label className="terrestrial-field">
                {draftKind === 'submarine' ? 'Submersion Depth (m)' : 'Burial Depth (m)'}
                <input
                  className="shell-input"
                  type="number"
                  min={selectedArchetype.minDepthMetres}
                  max={selectedArchetype.maxDepthMetres}
                  step={5}
                  value={draftDepth}
                  onChange={(e) => setDraftDepth(e.target.value)}
                />
              </label>
            )}
            {selectedArchetype.allowAltitude && (
              <label className="terrestrial-field">
                Datum Altitude (km)
                <input
                  className="shell-input"
                  type="number"
                  min={selectedArchetype.minAltitudeKm}
                  max={selectedArchetype.maxAltitudeKm}
                  step={0.25}
                  value={draftAltKm}
                  onChange={(e) => setDraftAltKm(e.target.value)}
                />
              </label>
            )}
            <label className="terrestrial-field">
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

          <details open={showAdvancedProfile} onToggle={(e) => setShowAdvancedProfile((e.target as HTMLDetailsElement).open)}>
            <summary style={{ cursor: 'pointer', fontSize: '0.76rem', color: '#8fb1ca' }}>
              Advanced Mobility Profile Override (for non-Earth worlds: cryo seas, thin atmo, high-slope)
            </summary>
            {showAdvancedProfile && (() => {
              const p = seedEditableProfile()
              const update = (patch: Partial<PlanetaryMobilityProfile>) => setCustomProfile({ ...p, ...patch })
              return (
                <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem', marginTop: '0.45rem' }}>
                  <div className="terrestrial-control-grid">
                    <label className="terrestrial-field">
                      Max Speed (m/s)
                      <input
                        className="shell-input"
                        type="number"
                        min={0}
                        step="any"
                        value={p.maxSpeedMps}
                        onChange={(e) => {
                          const v = Math.max(0, Number(e.target.value) || 0)
                          update({ maxSpeedMps: v, cruiseSpeedMps: Math.min(p.cruiseSpeedMps, v), creepSpeedMps: Math.min(p.creepSpeedMps, v), minAirspeedMps: Math.min(p.minAirspeedMps, v) })
                        }}
                      />
                    </label>
                    <label className="terrestrial-field">
                      Max Slope (°)
                      <input className="shell-input" type="number" min={0} max={85} value={p.maxSlopeDegrees} onChange={(e) => update({ maxSlopeDegrees: Math.max(0, Math.min(85, Number(e.target.value) || 0)) })} />
                    </label>
                    <label className="terrestrial-field">
                      Min Atmo Density (kg/m³)
                      <input className="shell-input" type="number" min={0} step={0.005} value={p.minAtmosphereDensityKgPerM3} onChange={(e) => update({ minAtmosphereDensityKgPerM3: Math.max(0, Number(e.target.value) || 0) })} />
                    </label>
                    <label className="terrestrial-field">
                      Max Depth (m)
                      <input className="shell-input" type="number" min={0} step={50} value={p.maxDepthMetres} onChange={(e) => update({ maxDepthMetres: Math.max(p.minDepthMetres, Number(e.target.value) || 0) })} />
                    </label>
                  </div>
                  <div className="terrestrial-notif-grid">
                    <label>
                      <input type="checkbox" checked={p.canHover} onChange={(e) => update({ canHover: e.target.checked, minAirspeedMps: e.target.checked ? 0 : p.minAirspeedMps })} />
                      Can Hover
                    </label>
                    <label>
                      <input type="checkbox" checked={p.canCrossRivers} onChange={(e) => update({ canCrossRivers: e.target.checked })} />
                      Amphibious / River Crossing
                    </label>
                    {ALL_LIQUIDS.map((liq) => (
                      <label key={liq}>
                        <input
                          type="checkbox"
                          checked={p.eligibleLiquids.includes(liq)}
                          onChange={(e) => {
                            const next = e.target.checked
                              ? [...p.eligibleLiquids, liq]
                              : p.eligibleLiquids.filter((x) => x !== liq)
                            update({ eligibleLiquids: next })
                          }}
                        />
                        Fluid: {liq}
                      </label>
                    ))}
                  </div>
                </div>
              )
            })()}
          </details>

          {validation && (
            <div
              role="status"
              style={{
                padding: '0.45rem 0.65rem',
                borderRadius: 5,
                fontSize: '0.8rem',
                border: `1px solid ${validation.isValid ? '#2a6f56' : '#7b3939'}`,
                background: validation.isValid ? '#102920' : '#291518',
                color: validation.isValid ? '#9ce6c7' : '#f4a8a8',
              }}
            >
              <strong>{validation.isValid ? '✓ Eligible' : '✗ Blocked'}:</strong> {validation.reason}
              {validation.spatialRegion && (
                <span style={{ display: 'block', fontSize: '0.73rem', color: '#9ab9cf', marginTop: '0.2rem' }}>
                  Region: {formatNumber(validation.spatialRegion.lengthMetres, 0)} × {formatNumber(validation.spatialRegion.widthMetres, 0)} × {formatNumber(validation.spatialRegion.heightMetres, 0)} m
                  {' · '}Vertical span {formatNumber(validation.spatialRegion.bottomHeightKm * 1000, 0)} m to {formatNumber(validation.spatialRegion.topHeightKm * 1000, 0)} m
                </span>
              )}
            </div>
          )}
          {!validation && validating && (
            <p className="muted" style={{ margin: 0, fontSize: '0.76rem' }}>Validating site against environment…</p>
          )}

          <div className="terrestrial-action-bar" style={{ alignItems: 'center' }}>
            <button
              type="button"
              className="shell-btn primary"
              disabled={running || opsBusy || !validation?.isValid}
              onClick={() => void handlePlace()}
            >
              {opsBusy ? 'Placing…' : `Place ${selectedArchetype.label}`}
            </button>
            <span className="muted" style={{ fontSize: '0.75rem' }}>
              Requires: {selectedArchetype.domain}
            </span>
          </div>
        </section>
      )}
    </div>
  )
}
