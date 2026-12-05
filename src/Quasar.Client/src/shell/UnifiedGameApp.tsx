import { lazy, Suspense, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import ArrivalNotifications from '../ArrivalNotifications.tsx'
import SimulationClock from '../SimulationClock.tsx'
import {
  formatTime,
  isCourseDestination,
  sailcraftId,
  type CourseLayer,
  type SailPreview,
  type Snapshot,
} from '../lab.ts'
import { useLabSession } from '../useLabSession.ts'
import { useCoursePreview, type PlotInputs } from '../useCoursePreview.ts'
import { useReachableDestinations } from '../useReachableDestinations.ts'
import { useFlightPath } from '../useFlightPath.ts'
import {
  universeApi,
  UniverseApiError,
  type GalaxySystemSummary,
  type ScopedSystemSnapshot,
  type UniverseMode,
  type UniverseStatus,
} from '../galaxy-lab/universeApi.ts'
import {
  createInitialCamera,
  focusObjectCamera,
} from '../map-multiscale/cameraActions.ts'
import {
  buildRefForLocalObject,
  type MapBeltItem,
  type MapStarSystemItem,
  type MapSystemData,
  type MapSystemObject,
} from '../map-multiscale/mapDataTypes.ts'
import {
  IDENTITY_FRAME_BASIS,
  KM_PER_AU,
  createSolFrameBasis,
} from '../map-multiscale/precision.ts'
import {
  sameObjectRef,
  type CampaignFamily,
  type GlobalObjectRef,
  type MultiscaleCameraState,
} from '../map-multiscale/types.ts'
import UnifiedSpaceMap from '../map-multiscale/UnifiedSpaceMap.tsx'
import ContextualWorkspaces from '../workspaces/ContextualWorkspaces.tsx'
import EngineeringWorkspace from '../engineering/EngineeringWorkspace.tsx'
import DeveloperToolsView from './DeveloperToolsView.tsx'
import MainMenu from './MainMenu.tsx'
import ObjectNavigator from './ObjectNavigator.tsx'
import UniversalInspector, { type LegacyControlsBundle } from './UniversalInspector.tsx'
import {
  buildRouteUrl,
  parseRouteUrl,
  type AppRoute,
  type EngineeringTab,
} from './routing.ts'
import {
  frameFromScopedDefinition,
  shellApi,
  type ScopedCampaignEventView,
  type ScopedSystemDefinitionWithFrame,
  type ShellStateView,
} from './shellApi.ts'
import './shell.css'

const LegacyPlanetWorkspace = lazy(() => import('../planets/PlanetWorkspace.tsx'))

const UNIT_STORAGE_KEY = 'quasar.ui.interstellarUnit'

function loadUnitPreference(): 'ly' | 'pc' {
  try {
    return localStorage.getItem(UNIT_STORAGE_KEY) === 'pc' ? 'pc' : 'ly'
  } catch {
    return 'ly'
  }
}

function legacySystemMeta(snapshot: Snapshot | null): { systemId: string; displayName: string; primaryBodyId: string | null } {
  const objects = snapshot?.world.objects ?? []
  const star = objects.find((o) => o.kind === 'star')
  if (star?.id === 'star-helios') {
    return { systemId: 'authored/helios', displayName: 'Helios', primaryBodyId: star.id }
  }
  if (star?.id === 'star-sun') {
    return { systemId: 'authored/sol', displayName: 'Sol', primaryBodyId: star.id }
  }
  return {
    systemId: 'authored/legacy-custom',
    displayName: star?.name ?? 'Local System',
    primaryBodyId: star?.id ?? null,
  }
}

export default function UnifiedGameApp() {
  const [route, setRoute] = useState<AppRoute>(() => parseRouteUrl(location.pathname, location.search))
  const [shellState, setShellState] = useState<ShellStateView | null>(null)
  const [shellLoading, setShellLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [bannerError, setBannerError] = useState<string | null>(null)
  const [bannerNotice, setBannerNotice] = useState<string | null>(null)
  const [interstellarUnit, setInterstellarUnit] = useState<'ly' | 'pc'>(loadUnitPreference)

  // Campaign menus & modals
  const [campaignMenuOpen, setCampaignMenuOpen] = useState(false)
  const [returnPromptOpen, setReturnPromptOpen] = useState(false)
  const [saveLabel, setSaveLabel] = useState('Checkpoint')
  const [mobileDrawer, setMobileDrawer] = useState<'none' | 'objects' | 'inspector'>('none')
  const inspectorPaneRef = useRef<HTMLDivElement>(null)

  // Shared selection & multiscale camera
  const [selectedRef, setSelectedRef] = useState<GlobalObjectRef | null>(null)
  const [camera, setCamera] = useState<MultiscaleCameraState>(() =>
    createInitialCamera({ lockToSingleSystem: false }),
  )

  // Seeded universe state & authority-isolated caches
  const [observerMode, setObserverMode] = useState<UniverseMode>('civilization')
  const [observerId] = useState('civ-sol')
  const [seededStatus, setSeededStatus] = useState<UniverseStatus | null>(null)
  const [seededSystems, setSeededSystems] = useState<GalaxySystemSummary[]>([])
  const [seededDefinition, setSeededDefinition] = useState<ScopedSystemDefinitionWithFrame | null>(null)
  const [seededSnapshot, setSeededSnapshot] = useState<ScopedSystemSnapshot | null>(null)
  const [seededEvents, setSeededEvents] = useState<readonly ScopedCampaignEventView[]>([])
  const [loadingScope, setLoadingScope] = useState(false)
  const galaxyReqRef = useRef(0)
  const systemReqRef = useRef(0)

  // Legacy session state (reuses existing authoritative hook)
  const [plotting, setPlotting] = useState<PlotInputs | null>(null)
  const [sailDraft, setSailDraft] = useState<SailPreview | null>(null)
  const [selectedRoute, setSelectedRoute] = useState<{ id: string; label: string } | null>(null)
  const activeFamilyRef = useRef<CampaignFamily | null>(null)

  const onLegacyInstanceChange = useCallback((next: Snapshot | null) => {
    setPlotting(null)
    setSailDraft(null)
    if (next && activeFamilyRef.current === 'legacy') {
      const meta = legacySystemMeta(next)
      const defaultObj =
        next.world.objects.find((o) => o.kind === 'spacecraft') ?? next.world.objects[0]
      if (defaultObj) {
        setSelectedRef((prev) =>
          prev ?? buildRefForLocalObject(meta.systemId, defaultObj.id, defaultObj.kind, defaultObj.parentId),
        )
      }
    }
  }, [])

  const {
    snapshot: legacySnapshot,
    status: legacyStatus,
    online: legacyOnline,
    pending: legacyPending,
    notice: legacyNotice,
    refresh: refreshLegacy,
    command: legacyCommand,
    campaignAction: legacyCampaignAction,
  } = useLabSession(onLegacyInstanceChange)

  // Browser popstate sync
  useEffect(() => {
    const onPopState = () => {
      setRoute(parseRouteUrl(location.pathname, location.search))
    }
    window.addEventListener('popstate', onPopState)
    return () => window.removeEventListener('popstate', onPopState)
  }, [])

  const navigate = useCallback((next: AppRoute, replace = false) => {
    const url = buildRouteUrl(next)
    if (replace) history.replaceState(null, '', url)
    else history.pushState(null, '', url)
    setRoute(next)
    setCampaignMenuOpen(false)
    setReturnPromptOpen(false)
  }, [])

  const updateUnit = useCallback((unit: 'ly' | 'pc') => {
    setInterstellarUnit(unit)
    try {
      localStorage.setItem(UNIT_STORAGE_KEY, unit)
    } catch {
      // ignore storage unavailability
    }
  }, [])

  // Fetch host shell state + seeded status
  const refreshShell = useCallback(async () => {
    try {
      const [nextShell, nextSeeded] = await Promise.all([
        shellApi.getState(),
        universeApi.getStatus().catch(() => null),
      ])
      setShellState(nextShell)
      if (nextSeeded) {
        setSeededStatus(nextSeeded)
        if (!nextSeeded.allowDeveloperOmniscient) setObserverMode('civilization')
      }
      setBannerError(null)
    } catch (err) {
      setBannerError(err instanceof Error ? err.message : 'Unable to reach Quasar host.')
    } finally {
      setShellLoading(false)
    }
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    void Promise.all([
      shellApi.getState(controller.signal),
      universeApi.getStatus(controller.signal).catch(() => null),
    ]).then(
      ([nextShell, nextSeeded]) => {
        if (controller.signal.aborted) return
        setShellState(nextShell)
        if (nextSeeded) {
          setSeededStatus(nextSeeded)
          if (!nextSeeded.allowDeveloperOmniscient) setObserverMode('civilization')
        }
        setBannerError(null)
        setShellLoading(false)
      },
      (err: unknown) => {
        if (controller.signal.aborted) return
        setBannerError(err instanceof Error ? err.message : 'Unable to reach Quasar host.')
        setShellLoading(false)
      },
    )
    return () => controller.abort()
  }, [])

  const activeFamily: CampaignFamily | null =
    route.view === 'campaign-map' || route.view === 'campaign-details' || route.view === 'campaign-events'
      ? route.family
      : route.view === 'campaign-engineering' || route.view === 'tools'
        ? route.family
        : null

  useEffect(() => {
    activeFamilyRef.current = activeFamily
  }, [activeFamily])

  const activeCampaignId: string | null =
    route.view === 'campaign-map' || route.view === 'campaign-details' || route.view === 'campaign-events'
      ? route.campaignId
      : route.view === 'campaign-engineering' || route.view === 'tools'
        ? route.campaignId
        : null

  // Sync camera lock mode & initial selection when entering a campaign route via microtask
  useEffect(() => {
    let active = true
    queueMicrotask(() => {
      if (!active) return
      if (route.view === 'campaign-map') {
        if (route.family === 'legacy') {
          const meta = legacySystemMeta(legacySnapshot)
          setCamera((prev) =>
            prev.lockToSingleSystem && prev.anchor.kind === 'system'
              ? prev
              : createInitialCamera({ lockToSingleSystem: true, systemId: meta.systemId }),
          )
          if (route.legacySelectId && legacySnapshot) {
            const match = legacySnapshot.world.objects.find((o) => o.id === route.legacySelectId)
            if (match) {
              setSelectedRef(buildRefForLocalObject(meta.systemId, match.id, match.kind, match.parentId))
            }
          } else if (route.initialSelect) {
            setSelectedRef(route.initialSelect)
          }
        } else {
          setCamera((prev) =>
            !prev.lockToSingleSystem ? prev : createInitialCamera({ lockToSingleSystem: false }),
          )
          if (route.initialSelect) {
            setSelectedRef(route.initialSelect)
          }
        }
      } else if (route.view === 'campaign-details') {
        setSelectedRef(route.target)
      }
    })
    return () => {
      active = false
    }
  }, [route, legacySnapshot])

  // Authority change handler: immediately abort in-flight queries and purge cached data!
  const handleObserverModeChange = useCallback((nextMode: UniverseMode) => {
    galaxyReqRef.current++
    systemReqRef.current++
    setObserverMode(nextMode)
    setSeededSystems([])
    setSeededDefinition(null)
    setSeededSnapshot(null)
    setSeededEvents([])
    setSelectedRef(null)
    setCamera((prev) =>
      prev.lockToSingleSystem ? prev : createInitialCamera({ lockToSingleSystem: false }),
    )
    setBannerNotice(
      nextMode === 'omniscient'
        ? 'Developer Omniscient view active. Client caches refreshed.'
        : 'Minimal Civilization view active. Omniscient caches purged.',
    )
  }, [])

  // Load seeded galaxy systems whenever seeded campaign or observer authority changes
  const seededHasCampaign = seededStatus?.hasCampaign ?? false
  const seededInstanceId = seededStatus?.instanceId ?? ''
  const seededRevision = seededStatus?.revision ?? 0
  const seededGenRadius = seededStatus?.generationRadiusParsecs ?? 35

  useEffect(() => {
    if (!seededHasCampaign) return
    if (activeFamily !== 'seeded' && route.view !== 'tools') return

    const reqId = ++galaxyReqRef.current
    const controller = new AbortController()
    const radius = Math.min(250, Math.max(10, seededGenRadius + 5))
    // Keep initial summary fetches bounded; large 100-ly presets use lightweight metadata first.
    const includeSummary = radius <= 20
    queueMicrotask(() => {
      if (!controller.signal.aborted && reqId === galaxyReqRef.current) setLoadingScope(true)
    })
    void universeApi
      .queryGalaxy(observerMode, observerId, radius, 200, null, controller.signal, includeSummary)
      .then(
        (page) => {
          if (controller.signal.aborted || reqId !== galaxyReqRef.current) return
          setSeededSystems(page.items)
          setLoadingScope(false)
        },
        (err: unknown) => {
          if (controller.signal.aborted || reqId !== galaxyReqRef.current) return
          setLoadingScope(false)
          setBannerError(err instanceof Error ? err.message : 'Unable to query star region.')
        },
      )
    return () => controller.abort()
  }, [seededHasCampaign, seededInstanceId, seededRevision, seededGenRadius, observerMode, observerId, activeFamily, route.view])

  // Determine which seeded system definition/snapshot is needed (read-only — never activates contexts!)
  const targetSeededSystemId = useMemo(() => {
    if (activeFamily !== 'seeded') return null
    if (route.view === 'campaign-details' && 'systemId' in route.target && route.target.systemId) {
      return route.target.systemId
    }
    if (camera.anchor.kind === 'system') return camera.anchor.systemId
    if (selectedRef && 'systemId' in selectedRef && selectedRef.systemId) return selectedRef.systemId
    return null
  }, [activeFamily, route, camera.anchor, selectedRef])

  useEffect(() => {
    if (!seededHasCampaign || !targetSeededSystemId) return
    const sysSummary = seededSystems.find((s) => s.systemId === targetSeededSystemId)
    const sector = sysSummary
      ? { sectorX: sysSummary.sectorX, sectorY: sysSummary.sectorY, sectorZ: sysSummary.sectorZ }
      : camera.anchor.kind === 'system' && camera.anchor.systemId === targetSeededSystemId && camera.anchor.sectorHint
        ? {
            sectorX: camera.anchor.sectorHint.x,
            sectorY: camera.anchor.sectorHint.y,
            sectorZ: camera.anchor.sectorHint.z,
          }
        : { sectorX: 0, sectorY: 0, sectorZ: 0 }

    const reqId = ++systemReqRef.current
    const controller = new AbortController()
    queueMicrotask(() => {
      if (!controller.signal.aborted && reqId === systemReqRef.current) setLoadingScope(true)
    })
    const targetParam = { systemId: targetSeededSystemId, ...sector }

    void Promise.all([
      universeApi.getSystemDefinition(targetParam, observerMode, observerId, controller.signal),
      universeApi.getSystemSnapshot(targetParam, observerMode, observerId, controller.signal),
    ]).then(
      ([def, snap]) => {
        if (controller.signal.aborted || reqId !== systemReqRef.current) return
        setSeededDefinition(def as ScopedSystemDefinitionWithFrame)
        setSeededSnapshot(snap)
        setLoadingScope(false)
      },
      (err: unknown) => {
        if (controller.signal.aborted || reqId !== systemReqRef.current) return
        setSeededDefinition(null)
        setSeededSnapshot(null)
        setLoadingScope(false)
        if (err instanceof UniverseApiError && err.status === 404) {
          // System is not visible under current authority -> fall back to galactic view cleanly.
          setCamera((prev) =>
            prev.lockToSingleSystem ? prev : createInitialCamera({ lockToSingleSystem: false }),
          )
        } else {
          setBannerError(err instanceof Error ? err.message : 'Unable to inspect system.')
        }
      },
    )
    return () => controller.abort()
  }, [
    seededHasCampaign,
    seededInstanceId,
    seededRevision,
    targetSeededSystemId,
    seededSystems,
    camera.anchor,
    observerMode,
    observerId,
  ])

  // Load seeded event history when viewing Event History tab
  useEffect(() => {
    if (route.view !== 'campaign-events' || route.family !== 'seeded' || !seededHasCampaign) return
    const controller = new AbortController()
    void shellApi.getSeededEvents(observerMode, observerId, 100, controller.signal).then(
      (page) => {
        if (!controller.signal.aborted) setSeededEvents(page.items)
      },
      () => {
        if (!controller.signal.aborted) setSeededEvents([])
      },
    )
    return () => controller.abort()
  }, [route, seededHasCampaign, seededInstanceId, seededRevision, observerMode, observerId])

  // Legacy course preview / flight path hooks
  const legacySelectedLocalId =
    activeFamily === 'legacy' && selectedRef && 'systemId' in selectedRef
      ? selectedRef.kind === 'body'
        ? selectedRef.bodyId
        : selectedRef.kind === 'spacecraft'
          ? selectedRef.spacecraftId
          : selectedRef.kind === 'installation'
            ? selectedRef.installationId
            : ''
      : ''

  const legacySelectedShip = legacySnapshot?.world.objects.find(
    (o) => o.id === legacySelectedLocalId && o.kind === 'spacecraft',
  )
  const course = useCoursePreview(legacySnapshot, plotting, legacyOnline)
  const reachable = useReachableDestinations(legacySnapshot, plotting, legacyOnline)
  const sailPreview =
    sailDraft &&
    legacySnapshot &&
    sailDraft.instanceId === legacySnapshot.instanceId &&
    sailDraft.revision === legacySnapshot.revision &&
    !legacySnapshot.running &&
    legacySelectedLocalId === sailcraftId
      ? sailDraft
      : null
  const flightPath = useFlightPath(legacySnapshot, legacySelectedShip, legacyOnline && !sailPreview)

  const fastest = course.routes?.fastest ?? null
  const lowestCost = course.routes?.lowestManeuverCost ?? null
  const tuned = course.routes?.tuned ?? null
  const direct = course.routes?.mostDirect ?? null
  const preview =
    [fastest, lowestCost, tuned, direct].find((r) => r?.previewId === selectedRoute?.id) ?? tuned ?? fastest

  const legacyCourses = useMemo<CourseLayer[]>(() => {
    const committed = legacySnapshot?.world.trajectory
    return [
      ...(committed && !(legacySelectedShip?.id === 'ship-pathfinder' && flightPath.layer)
        ? [{ kind: 'committed' as const, trajectory: committed }]
        : []),
      ...(preview ? [{ kind: 'preview' as const, trajectory: preview.trajectory }] : []),
      ...(sailPreview?.coast ? [{ kind: 'sail-coast' as const, trajectory: sailPreview.coast }] : []),
      ...(sailPreview?.trim ? [{ kind: 'sail-trim' as const, trajectory: sailPreview.trim }] : []),
      ...(flightPath.layer ? [flightPath.layer] : []),
    ]
  }, [legacySnapshot?.world.trajectory, legacySelectedShip?.id, flightPath.layer, preview, sailPreview])

  // Normalize active system data for the unified multiscale map engine
  const mapSystems = useMemo<MapStarSystemItem[]>(() => {
    if (activeFamily !== 'seeded') return []
    return seededSystems.map((s) => ({
      systemId: s.systemId,
      displayName: s.displayName,
      sectorHint: { x: s.sectorX, y: s.sectorY, z: s.sectorZ },
      anchorParsecs: { x: s.xParsecs, y: s.yParsecs, z: s.zParsecs },
      isAuthored: s.isAuthored,
      isActive: s.isActive,
      knowledgeLevel: s.knowledgeLevel,
      spectralClass: s.spectralClass,
      distanceLightYears: s.distanceLightYears,
      planetCount: s.planetCount,
      wetWorldCount: s.wetWorldCount,
    }))
  }, [activeFamily, seededSystems])

  const activeSystemData = useMemo<MapSystemData | null>(() => {
    if (activeFamily === 'legacy' && legacySnapshot) {
      const meta = legacySystemMeta(legacySnapshot)
      const objects: MapSystemObject[] = legacySnapshot.world.objects.map((o) => {
        const k = o.kind.toLowerCase()
        const kind: MapSystemObject['kind'] =
          k === 'star' || k === 'planet' || k === 'moon' || k === 'station' || k === 'spacecraft'
            ? k
            : 'small-body'
        return {
          ref: buildRefForLocalObject(meta.systemId, o.id, kind, o.parentId),
          localId: o.id,
          name: o.name,
          kind,
          parentId: o.parentId,
          positionKm: o.position,
          velocityKmPerSecond: o.velocityKmPerSecond,
          radiusKm: o.radiusKm ?? 0,
          orbit: o.orbit ?? null,
          mapHeading: o.mapHeading,
          mapThrusting: o.mapThrusting,
        }
      })
      return {
        systemId: meta.systemId,
        displayName: meta.displayName,
        primaryBodyId: meta.primaryBodyId,
        frame: meta.systemId === 'authored/sol' ? createSolFrameBasis() : IDENTITY_FRAME_BASIS,
        objects,
        belts: [],
        courses: legacyCourses,
        elapsedTicks: legacySnapshot.world.elapsedTicks,
        advancing: legacyOnline && legacySnapshot.running && legacySnapshot.mode === 'continuous',
        knowledgeLevel: 'surveyed',
        isActive: true,
      }
    }

    if (activeFamily === 'seeded' && seededDefinition && seededSnapshot && seededDefinition.systemId === seededSnapshot.systemId) {
      const defById = new Map(seededDefinition.bodies.map((b) => [b.localId, b]))
      const sectorHint = { x: seededDefinition.sectorX, y: seededDefinition.sectorY, z: seededDefinition.sectorZ }
      const objects: MapSystemObject[] = seededSnapshot.bodies.map((b) => {
        const def = defById.get(b.localId)
        const k = b.kind.toLowerCase()
        const kind: MapSystemObject['kind'] =
          k === 'star' || k === 'planet' || k === 'moon' ? k : 'small-body'
        return {
          ref: buildRefForLocalObject(seededDefinition.systemId, b.localId, kind, b.parentId, sectorHint),
          localId: b.localId,
          name: b.name,
          kind,
          parentId: b.parentId,
          positionKm: { x: b.xKm, y: b.yKm, z: b.zKm },
          velocityKmPerSecond: { x: b.vxKmPerSecond, y: b.vyKmPerSecond, z: b.vzKmPerSecond },
          radiusKm: b.radiusKm,
          orbit:
            def?.semiMajorAxisKm != null && def.eccentricity != null
              ? {
                  semiMajorAxisKm: def.semiMajorAxisKm,
                  eccentricity: def.eccentricity,
                  inclinationRadians: ((def.inclinationDegrees ?? 0) * Math.PI) / 180,
                  longitudeOfAscendingNodeRadians: ((def.longitudeOfAscendingNodeDegrees ?? 0) * Math.PI) / 180,
                  argumentOfPeriapsisRadians: ((def.argumentOfPeriapsisDegrees ?? 0) * Math.PI) / 180,
                }
              : null,
        }
      })

      for (const ship of seededSnapshot.spacecraft) {
        objects.push({
          ref: { kind: 'spacecraft', systemId: seededDefinition.systemId, spacecraftId: ship.id },
          localId: ship.id,
          name: ship.id,
          kind: 'spacecraft',
          parentId: seededDefinition.primaryBodyId,
          positionKm: { x: ship.xKm, y: ship.yKm, z: ship.zKm },
          velocityKmPerSecond: { x: ship.vxKmPerSecond, y: ship.vyKmPerSecond, z: ship.vzKmPerSecond },
          radiusKm: 0,
          orbit: null,
        })
      }

      const belts: MapBeltItem[] = seededDefinition.belts.map((belt) => ({
        ref: { kind: 'belt', systemId: seededDefinition.systemId, beltId: belt.id, sectorHint },
        id: belt.id,
        name: belt.name,
        kind: belt.kind,
        innerRadiusKm: belt.innerRadiusAu * KM_PER_AU,
        outerRadiusKm: belt.outerRadiusAu * KM_PER_AU,
      }))

      return {
        systemId: seededDefinition.systemId,
        displayName: seededDefinition.displayName,
        primaryBodyId: seededDefinition.primaryBodyId,
        frame: frameFromScopedDefinition(seededDefinition),
        objects,
        belts,
        courses: [],
        elapsedTicks: seededSnapshot.atTicks,
        advancing: false,
        knowledgeLevel: seededDefinition.knowledgeLevel,
        isActive: seededDefinition.isActive,
      }
    }

    return null
  }, [activeFamily, legacySnapshot, legacyCourses, legacyOnline, seededDefinition, seededSnapshot])

  // Selection handler (NEVER moves camera; supports mobile auto-reveal + legacy destination picking when plotting)
  const handleSelectObject = useCallback(
    (ref: GlobalObjectRef) => {
      setSelectedRef(ref)
      if (activeFamily === 'legacy' && legacySnapshot) {
        const localId =
          ref.kind === 'body'
            ? ref.bodyId
            : ref.kind === 'spacecraft'
              ? ref.spacecraftId
              : ref.kind === 'installation'
                ? ref.installationId
                : null
        if (localId && localId !== sailcraftId) setSailDraft(null)
        if (localId && plotting) {
          const targetObj = legacySnapshot.world.objects.find((o) => o.id === localId)
          if (targetObj && localId !== plotting.shipId && targetObj.kind === 'spacecraft') {
            setPlotting(null)
          } else if (targetObj && isCourseDestination(targetObj)) {
            setPlotting({ ...plotting, destinationId: localId })
          }
        }
      }
      if (window.innerWidth <= 960) {
        setMobileDrawer('inspector')
        requestAnimationFrame(() => {
          inspectorPaneRef.current?.scrollIntoView({ behavior: 'smooth', block: 'nearest' })
        })
      }
    },
    [activeFamily, legacySnapshot, plotting],
  )

  const handleFocusObject = useCallback(
    (ref: GlobalObjectRef) => {
      setCamera((prev) =>
        focusObjectCamera(prev, ref, mapSystems, activeSystemData, window.innerWidth, window.innerHeight, false),
      )
    },
    [mapSystems, activeSystemData],
  )

  const handleToggleTrack = useCallback(
    (ref: GlobalObjectRef) => {
      setCamera((prev) => {
        if (sameObjectRef(prev.trackedRef, ref)) {
          return { ...prev, trackedRef: null }
        }
        return focusObjectCamera(prev, ref, mapSystems, activeSystemData, window.innerWidth, window.innerHeight, true)
      })
    },
    [mapSystems, activeSystemData],
  )

  // Main Menu actions
  const handleContinue = async () => {
    const target = shellState?.continueTarget
    if (!target?.available || !target.family || !target.campaignId) return
    setBusy(true)
    setBannerError(null)
    try {
      if (target.mode === 'attach-active') {
        await shellApi.setForeground(target.family, target.campaignId)
        navigate({ view: 'campaign-map', family: target.family, campaignId: target.campaignId })
      } else if (target.family === 'seeded' && shellState) {
        const loaded = await universeApi.loadCampaign(
          shellState.seeded.instanceId,
          shellState.seeded.revision,
          target.campaignId,
        )
        setSeededStatus(loaded)
        await refreshShell()
        navigate({ view: 'campaign-map', family: 'seeded', campaignId: target.campaignId })
      } else if (target.family === 'legacy') {
        const expectedInst = legacyStatus?.instanceId ?? shellState?.legacy.instanceId ?? ''
        const ok = await legacyCampaignAction({ route: 'continue', campaignId: target.campaignId }, expectedInst)
        if (ok) {
          await refreshShell()
          navigate({ view: 'campaign-map', family: 'legacy', campaignId: target.campaignId })
        }
      }
    } catch (err) {
      setBannerError(err instanceof Error ? err.message : 'Unable to continue campaign.')
    } finally {
      setBusy(false)
    }
  }

  const handleCreateSeeded = async (name: string, presetId: string, seedHex: string) => {
    setBusy(true)
    setBannerError(null)
    try {
      const created = await universeApi.createCampaign(name, presetId, seedHex || undefined)
      setSeededStatus(created)
      setSelectedRef(null)
      setCamera(createInitialCamera({ lockToSingleSystem: false }))
      await refreshShell()
      if (created.campaign) {
        navigate({ view: 'campaign-map', family: 'seeded', campaignId: created.campaign.id })
      }
    } catch (err) {
      setBannerError(err instanceof Error ? err.message : 'Unable to create seeded campaign.')
    } finally {
      setBusy(false)
    }
  }

  const handleCreateLegacy = async (name: string) => {
    setBusy(true)
    setBannerError(null)
    try {
      const expectedInst = legacyStatus?.instanceId ?? shellState?.legacy.instanceId ?? ''
      const ok = await legacyCampaignAction({ route: 'new', displayName: name }, expectedInst)
      if (ok) {
        await refreshShell()
        const nextShell = await shellApi.getState()
        setShellState(nextShell)
        const id = nextShell.legacy.campaign?.id ?? 'active'
        setCamera(createInitialCamera({ lockToSingleSystem: true, systemId: 'authored/sol' }))
        navigate({ view: 'campaign-map', family: 'legacy', campaignId: id })
      }
    } catch (err) {
      setBannerError(err instanceof Error ? err.message : 'Unable to create Solar System campaign.')
    } finally {
      setBusy(false)
    }
  }

  const handleLoadCampaign = async (family: CampaignFamily, campaignId: string) => {
    setBusy(true)
    setBannerError(null)
    setSelectedRef(null)
    try {
      if (family === 'seeded') {
        if (shellState?.seeded.hasCampaign && shellState.seeded.campaign?.id === campaignId) {
          await shellApi.setForeground('seeded', campaignId)
          navigate({ view: 'campaign-map', family: 'seeded', campaignId })
        } else if (shellState) {
          const loaded = await universeApi.loadCampaign(
            shellState.seeded.instanceId,
            shellState.seeded.revision,
            campaignId,
          )
          setSeededStatus(loaded)
          await refreshShell()
          navigate({ view: 'campaign-map', family: 'seeded', campaignId })
        }
      } else {
        if (shellState?.legacy.hasCampaign && shellState.legacy.campaign?.id === campaignId) {
          await shellApi.setForeground('legacy', campaignId)
          navigate({ view: 'campaign-map', family: 'legacy', campaignId })
        } else {
          const expectedInst = legacyStatus?.instanceId ?? shellState?.legacy.instanceId ?? ''
          const ok = await legacyCampaignAction({ route: 'continue', campaignId }, expectedInst)
          if (ok) {
            await refreshShell()
            navigate({ view: 'campaign-map', family: 'legacy', campaignId })
          }
        }
      }
    } catch (err) {
      setBannerError(err instanceof Error ? err.message : 'Unable to load campaign.')
    } finally {
      setBusy(false)
    }
  }

  const handleSaveCampaign = async () => {
    if (!activeFamily) return
    setBusy(true)
    setBannerError(null)
    try {
      const label = saveLabel.trim() || 'Checkpoint'
      if (activeFamily === 'seeded' && seededStatus?.hasCampaign) {
        const saved = await universeApi.saveCampaign(seededStatus.instanceId, seededStatus.revision, label)
        setBannerNotice(`Saved checkpoint #${saved.sequence} ("${saved.label}").`)
        await refreshShell()
      } else if (activeFamily === 'legacy') {
        const expectedInst = legacyStatus?.instanceId ?? shellState?.legacy.instanceId ?? ''
        const ok = await legacyCampaignAction({ route: 'save-named', label }, expectedInst)
        if (ok) {
          setBannerNotice(`Saved "${label}".`)
          await refreshShell()
        }
      }
    } catch (err) {
      setBannerError(err instanceof Error ? err.message : 'Save failed.')
    } finally {
      setBusy(false)
    }
  }

  const handleSeededAdvance = async (deltaSeconds: number) => {
    if (!seededStatus?.hasCampaign) return
    setBusy(true)
    setBannerError(null)
    try {
      const res = await universeApi.advanceClock(seededStatus.instanceId, seededStatus.revision, deltaSeconds)
      setSeededStatus(res.status)
      setBannerNotice(`Advanced campaign clock (+${deltaSeconds}s).`)
    } catch (err) {
      setBannerError(err instanceof Error ? err.message : 'Clock advance failed.')
      await refreshShell()
    } finally {
      setBusy(false)
    }
  }

  const requestReturnToMenu = () => {
    setCampaignMenuOpen(false)
    if (activeFamily === 'legacy' && legacySnapshot?.running) {
      setReturnPromptOpen(true)
    } else {
      navigate({ view: 'menu' })
      void refreshShell()
    }
  }

  // Legacy controls bundle for Inspector & Spacecraft Workspace
  const legacyControlsBundle: LegacyControlsBundle | undefined =
    activeFamily === 'legacy' && legacySnapshot
      ? {
          snapshot: legacySnapshot,
          online: legacyOnline,
          pending: legacyPending,
          disabled: !legacyOnline || legacyPending,
          plotting,
          preview,
          routes: course.routes,
          reachable,
          selectedRoute,
          courseError: course.error ?? '',
          courseLoading: course.loading,
          sailPreview,
          onSelectRoute: (id, label) => setSelectedRoute({ id, label }),
          onPlottingChange: setPlotting,
          onRecalculate: () => {
            course.recalculate()
            reachable.recalculate()
          },
          onCommitCourse: () => {
            if (!preview) return
            void legacyCommand('commit-course', {
              previewId: preview.previewId,
              shipId: preview.shipId,
            }).then((issued) => {
              if (issued) setPlotting(null)
            })
          },
          onCommand: legacyCommand,
          onSailPreview: setSailDraft,
          onLaunchSelect: (localId) => {
            const meta = legacySystemMeta(legacySnapshot)
            handleSelectObject({ kind: 'spacecraft', systemId: meta.systemId, spacecraftId: localId })
          },
        }
      : undefined

  // Legacy /?body=<id> direct route compatibility
  if (route.view === 'legacy-body') {
    return (
      <div className="quasar-shell">
        <div className="campaign-topbar">
          <div className="campaign-identity">
            <span className="campaign-brand">QUASAR</span>
            <span className="campaign-title">Planetary Workspace</span>
          </div>
          <button
            type="button"
            className="shell-btn"
            onClick={() =>
              navigate({
                view: 'campaign-map',
                family: 'legacy',
                campaignId: shellState?.legacy.campaign?.id ?? 'active',
                legacySelectId: route.bodyId,
              })
            }
          >
            ← Back to Map
          </button>
        </div>
        <div className="shell-page">
          <Suspense fallback={<div className="shell-card">Loading planetary workspace…</div>}>
            <LegacyPlanetWorkspace bodyId={route.bodyId} />
          </Suspense>
        </div>
      </div>
    )
  }

  // Main Menu
  if (route.view === 'menu') {
    return (
      <div className="quasar-shell">
        <MainMenu
          shellState={shellState}
          loading={shellLoading}
          busy={busy}
          error={bannerError}
          interstellarUnit={interstellarUnit}
          onInterstellarUnitChange={updateUnit}
          onContinue={() => void handleContinue()}
          onCreateSeeded={(name, preset, seed) => void handleCreateSeeded(name, preset, seed)}
          onCreateLegacy={(name) => void handleCreateLegacy(name)}
          onLoadCampaign={(fam, id) => void handleLoadCampaign(fam, id)}
          onOpenTools={() =>
            navigate({
              view: 'tools',
              family: shellState?.foreground.family ?? null,
              campaignId: shellState?.foreground.campaignId ?? null,
            })
          }
          onRefresh={() => void refreshShell()}
        />
      </div>
    )
  }

  // Developer Tools route
  if (route.view === 'tools') {
    return (
      <div className="quasar-shell">
        <DeveloperToolsView
          family={route.family}
          seededStatus={seededStatus}
          seededSystems={seededSystems}
          observerMode={observerMode}
          observerId={observerId}
          busy={busy}
          legacyCanRefuel={Boolean(
            legacySnapshot && !legacySnapshot.running && legacySelectedShip,
          )}
          onObserverModeChange={handleObserverModeChange}
          onActivateSystem={(sys) => {
            if (!seededStatus?.hasCampaign) return
            setBusy(true)
            void universeApi
              .activateSystem(seededStatus.instanceId, seededStatus.revision, sys)
              .then((next) => {
                setSeededStatus(next)
                setBannerNotice(`Activated ${sys.displayName} with a test scout.`)
              })
              .catch((err: unknown) => setBannerError(err instanceof Error ? err.message : 'Activation failed.'))
              .finally(() => setBusy(false))
          }}
          onDeactivateSystem={(systemId) => {
            if (!seededStatus?.hasCampaign) return
            setBusy(true)
            void universeApi
              .deactivateSystem(seededStatus.instanceId, seededStatus.revision, systemId)
              .then((next) => {
                setSeededStatus(next)
                setBannerNotice(`Deactivated ${systemId}.`)
              })
              .catch((err: unknown) => setBannerError(err instanceof Error ? err.message : 'Deactivation failed.'))
              .finally(() => setBusy(false))
          }}
          onRecordSurvey={(sys, level) => {
            if (!seededStatus?.hasCampaign) return
            setBusy(true)
            void universeApi
              .recordSurvey(seededStatus.instanceId, seededStatus.revision, observerId, sys, level)
              .then((next) => {
                setSeededStatus(next)
                setBannerNotice(`Recorded ${level} knowledge for ${sys.displayName}.`)
              })
              .catch((err: unknown) => setBannerError(err instanceof Error ? err.message : 'Survey failed.'))
              .finally(() => setBusy(false))
          }}
          onLegacyRefuel={() => {
            if (!legacySelectedShip) return
            void legacyCommand('debug-refuel', { shipId: legacySelectedShip.id })
          }}
          onBack={() =>
            route.family && route.campaignId
              ? navigate({ view: 'campaign-map', family: route.family, campaignId: route.campaignId })
              : navigate({ view: 'menu' })
          }
        />
      </div>
    )
  }

  // Active Campaign Shell (Map / Details / Engineering / Event History)
  const campaignName =
    activeFamily === 'seeded'
      ? (seededStatus?.campaign?.displayName ?? 'Seeded Universe')
      : (shellState?.legacy.campaign?.displayName ?? 'Solar System')

  const isLegacyRunning = activeFamily === 'legacy' && Boolean(legacySnapshot?.running)
  const isTrackedSelected =
    selectedRef !== null && sameObjectRef(selectedRef, camera.trackedRef)

  const goMap = () => {
    if (activeFamily && activeCampaignId) {
      navigate({ view: 'campaign-map', family: activeFamily, campaignId: activeCampaignId })
    } else {
      navigate({ view: 'menu' })
    }
  }

  const goEngineering = (tab: EngineeringTab = 'components') => {
    navigate({
      view: 'campaign-engineering',
      family: activeFamily,
      campaignId: activeCampaignId,
      tab,
    })
  }

  const goEvents = () => {
    if (activeFamily && activeCampaignId) {
      navigate({ view: 'campaign-events', family: activeFamily, campaignId: activeCampaignId })
    }
  }

  const openDetails = (ref: GlobalObjectRef) => {
    if (!activeFamily || !activeCampaignId) return
    navigate({ view: 'campaign-details', family: activeFamily, campaignId: activeCampaignId, target: ref })
  }

  return (
    <div className="quasar-shell">
      <header className="campaign-topbar">
        <div className="campaign-identity">
          <span className="campaign-brand">QUASAR</span>
          <span className="campaign-title">{campaignName}</span>
          {activeFamily && (
            <span className={`shell-badge ${activeFamily}`}>
              {activeFamily === 'seeded' ? 'Seeded' : 'Legacy Sol'}
            </span>
          )}
          {observerMode === 'omniscient' && activeFamily === 'seeded' && (
            <span className="shell-badge dev">Omniscient</span>
          )}
          {isLegacyRunning && <span className="shell-badge running">Running</span>}
        </div>

        <nav className="campaign-nav-tabs" aria-label="Campaign views">
          <button
            type="button"
            className={route.view === 'campaign-map' ? 'active' : ''}
            onClick={goMap}
          >
            Map
          </button>
          <button
            type="button"
            className={route.view === 'campaign-engineering' ? 'active' : ''}
            onClick={() => goEngineering('components')}
          >
            Engineering
          </button>
          <button
            type="button"
            className={route.view === 'campaign-events' ? 'active' : ''}
            disabled={!activeFamily || !activeCampaignId}
            onClick={goEvents}
          >
            Event History
          </button>
        </nav>

        <div className="campaign-clock-strip">
          {activeFamily === 'seeded' && seededStatus?.hasCampaign && (
            <>
              <span className="shell-clock-time">{formatTime(seededStatus.atTicks)}</span>
              <button type="button" className="shell-btn" disabled={busy} onClick={() => void handleSeededAdvance(3600)}>
                +1h
              </button>
              <button type="button" className="shell-btn" disabled={busy} onClick={() => void handleSeededAdvance(86400)}>
                +1d
              </button>
              <button type="button" className="shell-btn" disabled={busy} onClick={() => void handleSeededAdvance(604800)}>
                +7d
              </button>
            </>
          )}
          {activeFamily === 'legacy' && legacySnapshot && (
            <>
              <span className="shell-clock-time">{formatTime(legacySnapshot.world.elapsedTicks)}</span>
              {legacySnapshot.running && (
                <button
                  type="button"
                  className="shell-btn danger"
                  onClick={() => void legacyCommand('stop')}
                >
                  Stop
                </button>
              )}
            </>
          )}
          <button
            type="button"
            className="shell-btn"
            aria-haspopup="dialog"
            onClick={() => setCampaignMenuOpen(true)}
          >
            Menu
          </button>
        </div>
      </header>

      {/* Full legacy clock control bar on Map & Events views */}
      {activeFamily === 'legacy' && legacySnapshot && (route.view === 'campaign-map' || route.view === 'campaign-events') && (
        <div style={{ padding: '0.35rem 0.65rem 0' }}>
          <SimulationClock
            clock={legacySnapshot}
            elapsedTicks={legacySnapshot.world.elapsedTicks}
            disabled={!legacyOnline || legacyPending}
            pending={legacyPending}
            command={legacyCommand}
          />
        </div>
      )}

      {(bannerError || (activeFamily === 'legacy' && (legacyNotice || !legacyOnline))) && (
        <div style={{ padding: '0.4rem 0.65rem 0' }}>
          <div className="shell-error" role="alert">
            <span>{bannerError ?? legacyNotice ?? 'Waiting for authoritative host.'}</span>
            <div style={{ display: 'flex', gap: '0.35rem' }}>
              <button
                type="button"
                className="shell-btn"
                onClick={() => {
                  setBannerError(null)
                  void refreshShell()
                  void refreshLegacy()
                }}
              >
                Refresh
              </button>
            </div>
          </div>
        </div>
      )}

      {bannerNotice && (
        <div style={{ padding: '0.4rem 0.65rem 0' }}>
          <div className="shell-notice" role="status">
            <span>{bannerNotice}</span>
            <button type="button" className="nav-tree-focus" onClick={() => setBannerNotice(null)}>
              Dismiss
            </button>
          </div>
        </div>
      )}

      {/* Active Route Body */}
      {route.view === 'campaign-map' && activeFamily && (
        <main className="map-workbench">
          <div className="mobile-drawer-bar">
            <button
              type="button"
              className={`shell-btn ${mobileDrawer === 'objects' ? 'primary' : ''}`}
              onClick={() => setMobileDrawer((d) => (d === 'objects' ? 'none' : 'objects'))}
            >
              Objects
            </button>
            <button
              type="button"
              className={`shell-btn ${mobileDrawer === 'inspector' ? 'primary' : ''}`}
              onClick={() => setMobileDrawer((d) => (d === 'inspector' ? 'none' : 'inspector'))}
            >
              Inspector
            </button>
          </div>

          <aside
            className="workbench-pane navigator-pane"
            style={
              typeof window !== 'undefined' && window.innerWidth <= 960 && mobileDrawer !== 'objects'
                ? { display: 'none' }
                : undefined
            }
          >
            <ObjectNavigator
              family={activeFamily}
              systems={mapSystems}
              activeSystem={activeSystemData}
              selectedRef={selectedRef}
              onSelect={handleSelectObject}
              onFocus={handleFocusObject}
              onExpandSystem={(sys) => {
                setSelectedRef({ kind: 'system', systemId: sys.systemId, sectorHint: sys.sectorHint })
              }}
            />
          </aside>

          <section className="workbench-map-col" aria-label="Unified multiscale map">
            <UnifiedSpaceMap
              camera={camera}
              interstellarUnit={interstellarUnit}
              systems={mapSystems}
              activeSystem={activeSystemData}
              selectedRef={selectedRef}
              loadingScope={loadingScope}
              onCameraChange={setCamera}
              onSelect={handleSelectObject}
            />
          </section>

          <aside
            ref={inspectorPaneRef}
            className="workbench-pane inspector-pane"
            style={
              typeof window !== 'undefined' && window.innerWidth <= 960 && mobileDrawer !== 'inspector'
                ? { display: 'none' }
                : undefined
            }
          >
            <UniversalInspector
              family={activeFamily}
              selectedRef={selectedRef}
              isTracked={isTrackedSelected}
              systems={mapSystems}
              activeSystem={activeSystemData}
              seededDefinition={seededDefinition}
              legacy={legacyControlsBundle}
              onFocus={handleFocusObject}
              onToggleTrack={handleToggleTrack}
              onOpenDetails={openDetails}
              onCloseMobile={
                typeof window !== 'undefined' && window.innerWidth <= 960
                  ? () => setMobileDrawer('none')
                  : undefined
              }
            />
          </aside>
        </main>
      )}

      {route.view === 'campaign-details' && activeFamily && activeCampaignId && (
        <ContextualWorkspaces
          family={activeFamily}
          target={route.target}
          detailsUrl={buildRouteUrl(route)}
          systems={mapSystems}
          activeSystem={activeSystemData}
          seededDefinition={seededDefinition}
          seededInstanceId={seededInstanceId}
          observerMode={observerMode}
          observerId={observerId}
          legacy={legacyControlsBundle}
          onBackToMap={goMap}
          onFocusOnMap={(ref) => {
            handleSelectObject(ref)
            handleFocusObject(ref)
            goMap()
          }}
          onOpenTarget={openDetails}
        />
      )}

      {route.view === 'campaign-engineering' && (
        <EngineeringWorkspace
          family={activeFamily}
          activeTab={route.tab}
          activeSystem={activeSystemData}
          legacyShips={legacySnapshot?.world.objects.filter((o) => o.kind === 'spacecraft') ?? []}
          onTabChange={(tab) => goEngineering(tab)}
          onBackToMap={activeFamily && activeCampaignId ? goMap : undefined}
        />
      )}

      {route.view === 'campaign-events' && activeFamily && (
        <div className="shell-page">
          <div className="shell-card">
            <div className="shell-row">
              <div>
                <span className="inspector-eyebrow">Campaign Timeline</span>
                <h2 style={{ margin: '0.15rem 0 0', fontSize: '1.2rem' }}>Event History</h2>
              </div>
              <button type="button" className="shell-btn" onClick={goMap}>
                ← Back to Map
              </button>
            </div>
            {activeFamily === 'legacy' && legacySnapshot ? (
              <ol style={{ margin: 0, paddingLeft: '1.25rem', display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
                {legacySnapshot.world.events
                  .slice()
                  .reverse()
                  .map((ev) => (
                    <li key={ev.sequence} style={{ fontSize: '0.84rem' }}>
                      <code>{formatTime(ev.atTicks)}</code> ·{' '}
                      <span className="shell-badge">{ev.arrivalLabel ?? ev.kind}</span> {ev.message}
                    </li>
                  ))}
              </ol>
            ) : seededEvents.length > 0 ? (
              <ol style={{ margin: 0, paddingLeft: '1.25rem', display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
                {seededEvents.map((ev) => (
                  <li key={ev.sequence} style={{ fontSize: '0.84rem' }}>
                    <code>{formatTime(ev.atTicks)}</code> · <span className="shell-badge">{ev.kind}</span>{' '}
                    {ev.message}
                  </li>
                ))}
              </ol>
            ) : (
              <p className="muted" style={{ margin: 0, fontSize: '0.84rem' }}>
                No visible campaign events recorded yet for this observer scope.
              </p>
            )}
          </div>
        </div>
      )}

      {/* Mobile bottom navigation bar */}
      <nav className="mobile-bottom-nav" aria-label="Mobile campaign navigation">
        <button type="button" className={route.view === 'campaign-map' ? 'active' : ''} onClick={goMap}>
          Map
        </button>
        <button
          type="button"
          className={route.view === 'campaign-engineering' ? 'active' : ''}
          onClick={() => goEngineering('components')}
        >
          Engineering
        </button>
        <button
          type="button"
          className={route.view === 'campaign-events' ? 'active' : ''}
          onClick={goEvents}
        >
          Events
        </button>
        <button type="button" onClick={() => setCampaignMenuOpen(true)}>
          Menu
        </button>
      </nav>

      {/* Campaign Menu modal */}
      {campaignMenuOpen && (
        <div className="shell-modal-backdrop" role="dialog" aria-modal="true" aria-label="Campaign menu">
          <div className="shell-modal">
            <div className="shell-row">
              <h2 style={{ margin: 0, fontSize: '1.05rem' }}>Campaign Menu</h2>
              <button type="button" className="shell-btn" onClick={() => setCampaignMenuOpen(false)}>
                Resume
              </button>
            </div>

            {activeFamily && (
              <div style={{ display: 'flex', gap: '0.4rem' }}>
                <input
                  className="shell-input"
                  aria-label="Save checkpoint label"
                  value={saveLabel}
                  onChange={(e) => setSaveLabel(e.target.value)}
                  placeholder="Checkpoint label"
                />
                <button
                  type="button"
                  className="shell-btn primary"
                  disabled={busy}
                  onClick={() => void handleSaveCampaign()}
                >
                  Save
                </button>
              </div>
            )}

            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.4rem' }}>
              <span style={{ fontSize: '0.78rem', color: '#8fb1ca' }}>Interstellar distance unit</span>
              <div className="nav-chips">
                <button
                  type="button"
                  className={`nav-chip ${interstellarUnit === 'ly' ? 'active' : ''}`}
                  onClick={() => updateUnit('ly')}
                >
                  Light-years (ly)
                </button>
                <button
                  type="button"
                  className={`nav-chip ${interstellarUnit === 'pc' ? 'active' : ''}`}
                  onClick={() => updateUnit('pc')}
                >
                  Parsecs (pc)
                </button>
              </div>
            </div>

            <ArrivalNotifications />

            <button
              type="button"
              className="shell-btn"
              onClick={() =>
                navigate({ view: 'tools', family: activeFamily, campaignId: activeCampaignId })
              }
            >
              Developer Tools
            </button>

            <button type="button" className="shell-btn danger" onClick={requestReturnToMenu}>
              Return to Main Menu
            </button>
          </div>
        </div>
      )}

      {/* Explicit Pause vs Keep Running modal when leaving a running Legacy campaign */}
      {returnPromptOpen && (
        <div className="shell-modal-backdrop" role="dialog" aria-modal="true" aria-label="Return to main menu">
          <div className="shell-modal">
            <h2 style={{ margin: 0, fontSize: '1.05rem' }}>Campaign Clock Is Running</h2>
            <p className="muted" style={{ margin: 0, fontSize: '0.84rem' }}>
              Continuous simulation is advancing on the host. Would you like to pause before returning to the Main
              Menu, or keep the host advancing in the background?
            </p>
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
              <button
                type="button"
                className="shell-btn primary"
                onClick={() => {
                  void legacyCommand('stop').then(() => {
                    navigate({ view: 'menu' })
                    void refreshShell()
                  })
                }}
              >
                Pause Clock &amp; Return to Main Menu
              </button>
              <button
                type="button"
                className="shell-btn"
                onClick={() => {
                  navigate({ view: 'menu' })
                  void refreshShell()
                }}
              >
                Keep Host Running &amp; Return to Main Menu
              </button>
              <button type="button" className="shell-btn" onClick={() => setReturnPromptOpen(false)}>
                Cancel
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  )
}
