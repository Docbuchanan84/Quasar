import { lazy, Suspense, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import ArrivalNotifications from '../ArrivalNotifications.tsx'
import SimulationClock from '../SimulationClock.tsx'
import {
  formatTime,
  isCourseDestination,
  sailcraftId,
  type CourseLayer,
  type SailPreview,
  type ShipStatus,
  type Snapshot,
  type SpacecraftEndpointConfig,
} from '../lab.ts'
import { useLabSession } from '../useLabSession.ts'
import { useCoursePreview, type PlotInputs } from '../useCoursePreview.ts'
import { useReachableDestinations } from '../useReachableDestinations.ts'
import { useFlightPath } from '../useFlightPath.ts'
import {
  mapScopedSystemToLabObjects,
  observerHeaders,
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
import EconomyOverviewPanel from '../workspaces/EconomyOverviewPanel.tsx'
import OperationsWorkspace from '../operations/OperationsWorkspace.tsx'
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
import type { SystemTerrestrialSummary } from '../planets/planetary.ts'
import {
  frameFromScopedDefinition,
  shellApi,
  type CampaignAssetsResponse,
  type ScopedCampaignEventView,
  type ScopedSystemDefinitionWithFrame,
  type ShellStateView,
} from './shellApi.ts'
import './shell.css'

const LegacyPlanetWorkspace = lazy(() => import('../planets/PlanetWorkspace.tsx'))

const UNIT_STORAGE_KEY = 'quasar.ui.interstellarUnit'
const MAX_GALAXY_PAGES = 25

const DEFAULT_SHIP_STATUS: ShipStatus = {
  status: 'Coasting',
  speedKmPerSecond: 0,
  destinationId: null,
  arrivalTicks: null,
  remainingDistanceKm: 0,
}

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
  const [seededPending, setSeededPending] = useState(false)
  const [bannerError, setBannerError] = useState<string | null>(null)
  const [bannerNotice, setBannerNotice] = useState<string | null>(null)
  const [interstellarUnit, setInterstellarUnit] = useState<'ly' | 'pc'>(loadUnitPreference)

  // Campaign menus & modals
  const [campaignMenuOpen, setCampaignMenuOpen] = useState(false)
  const [returnPromptOpen, setReturnPromptOpen] = useState(false)
  const [saveLabel, setSaveLabel] = useState('Checkpoint')
  const [mobileObjectsOpen, setMobileObjectsOpen] = useState(false)
  const [mobileInspectorHidden, setMobileInspectorHidden] = useState(false)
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
  const [seededTerrestrialSummary, setSeededTerrestrialSummary] = useState<SystemTerrestrialSummary | null>(null)
  const [campaignAssets, setCampaignAssets] = useState<CampaignAssetsResponse | null>(null)
  const [seededEvents, setSeededEvents] = useState<readonly ScopedCampaignEventView[]>([])
  const [loadingScope, setLoadingScope] = useState(false)
  const galaxyReqRef = useRef(0)
  const defReqRef = useRef(0)
  const snapReqRef = useRef(0)
  const seededStatusRef = useRef<UniverseStatus | null>(null)
  useEffect(() => {
    seededStatusRef.current = seededStatus
  }, [seededStatus])

  // Course plotting & sail preview state (shared across Legacy and Seeded)
  const [plotting, setPlotting] = useState<PlotInputs | null>(null)
  const [sailDraft, setSailDraft] = useState<SailPreview | null>(null)
  const [selectedRoute, setSelectedRoute] = useState<{ id: string; label: string } | null>(null)
  const activeFamilyRef = useRef<CampaignFamily | null>(null)

  const onLegacyInstanceChange = useCallback((next: Snapshot | null) => {
    if (activeFamilyRef.current === 'legacy') {
      setPlotting(null)
      setSailDraft(null)
    }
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

  const { family: activeFamily, campaignId: activeCampaignId } =
    'family' in route ? route : { family: null, campaignId: null }

  useEffect(() => {
    activeFamilyRef.current = activeFamily
  }, [activeFamily])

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
    defReqRef.current++
    snapReqRef.current++
    setObserverMode(nextMode)
    setSeededSystems([])
    setSeededDefinition(null)
    setSeededSnapshot(null)
    setSeededTerrestrialSummary(null)
    setCampaignAssets(null)
    setSeededEvents([])
    setPlotting(null)
    setSailDraft(null)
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

  // Load seeded galaxy systems (paginating all pages in the background so large 100-ly starfields show every star)
  const seededHasCampaign = seededStatus?.hasCampaign ?? false
  const seededInstanceId = seededStatus?.instanceId ?? ''
  const seededRevision = seededStatus?.revision ?? 0
  const seededGenRadius = seededStatus?.generationRadiusParsecs ?? 35
  const seededActiveSystemsKey = (seededStatus?.activeSystemIds ?? []).join(',')

  useEffect(() => {
    if (!seededHasCampaign) return
    if (activeFamily !== 'seeded' && route.view !== 'tools') return

    const reqId = ++galaxyReqRef.current
    const controller = new AbortController()
    const radius = Math.min(250, Math.max(10, seededGenRadius + 5))
    // Keep summary fetches bounded; large 100-ly presets load lightweight metadata across all pages.
    const includeSummary = radius <= 20
    queueMicrotask(() => {
      if (!controller.signal.aborted && reqId === galaxyReqRef.current) setLoadingScope(true)
    })

    void (async () => {
      try {
        const accumulated: GalaxySystemSummary[] = []
        const seen = new Set<string>()
        let cursor: string | null = null
        for (let pageIndex = 0; pageIndex < MAX_GALAXY_PAGES; pageIndex++) {
          if (controller.signal.aborted || reqId !== galaxyReqRef.current) return
          const page = await universeApi.queryGalaxy(
            observerMode,
            observerId,
            radius,
            200,
            cursor,
            controller.signal,
            includeSummary,
          )
          if (controller.signal.aborted || reqId !== galaxyReqRef.current) return
          for (const item of page.items) {
            if (!seen.has(item.systemId)) {
              seen.add(item.systemId)
              accumulated.push(item)
            }
          }
          setSeededSystems([...accumulated])
          if (pageIndex === 0) setLoadingScope(false)
          if (!page.nextCursor) break
          cursor = page.nextCursor
        }
        if (!controller.signal.aborted && reqId === galaxyReqRef.current) {
          setLoadingScope(false)
        }
      } catch (err: unknown) {
        if (controller.signal.aborted || reqId !== galaxyReqRef.current) return
        setLoadingScope(false)
        setBannerError(err instanceof Error ? err.message : 'Unable to query star region.')
      }
    })()

    return () => controller.abort()
  }, [
    seededHasCampaign,
    seededInstanceId,
    seededActiveSystemsKey,
    seededGenRadius,
    observerMode,
    observerId,
    activeFamily,
    route.view,
  ])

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

  const targetSeededSector = useMemo(() => {
    if (!targetSeededSystemId) return { sectorX: 0, sectorY: 0, sectorZ: 0 }
    const sysSummary = seededSystems.find((s) => s.systemId === targetSeededSystemId)
    if (sysSummary) {
      return { sectorX: sysSummary.sectorX, sectorY: sysSummary.sectorY, sectorZ: sysSummary.sectorZ }
    }
    if (camera.anchor.kind === 'system' && camera.anchor.systemId === targetSeededSystemId && camera.anchor.sectorHint) {
      return {
        sectorX: camera.anchor.sectorHint.x,
        sectorY: camera.anchor.sectorHint.y,
        sectorZ: camera.anchor.sectorHint.z,
      }
    }
    return { sectorX: 0, sectorY: 0, sectorZ: 0 }
  }, [targetSeededSystemId, seededSystems, camera.anchor])

  // Fetch static system definition only when system, instance, authority, or active status changes
  useEffect(() => {
    if (!seededHasCampaign || !targetSeededSystemId) return

    const reqId = ++defReqRef.current
    const controller = new AbortController()
    queueMicrotask(() => {
      if (!controller.signal.aborted && reqId === defReqRef.current) setLoadingScope(true)
    })
    const targetParam = { systemId: targetSeededSystemId, ...targetSeededSector }

    void universeApi.getSystemDefinition(targetParam, observerMode, observerId, controller.signal).then(
      (def) => {
        if (controller.signal.aborted || reqId !== defReqRef.current) return
        setSeededDefinition(def as ScopedSystemDefinitionWithFrame)
        setLoadingScope(false)
      },
      (err: unknown) => {
        if (controller.signal.aborted || reqId !== defReqRef.current) return
        setSeededDefinition(null)
        setSeededSnapshot(null)
        setLoadingScope(false)
        if (err instanceof UniverseApiError && err.status === 404) {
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
    seededActiveSystemsKey,
    targetSeededSystemId,
    targetSeededSector,
    observerMode,
    observerId,
  ])

  // Fetch dynamic system snapshot whenever system, revision, or authority changes (no loading spinner flicker!)
  useEffect(() => {
    if (!seededHasCampaign || !targetSeededSystemId) return
    const reqId = ++snapReqRef.current
    const controller = new AbortController()
    const targetParam = { systemId: targetSeededSystemId, ...targetSeededSector }

    void universeApi.getSystemSnapshot(targetParam, observerMode, observerId, controller.signal).then(
      (snap) => {
        if (controller.signal.aborted || reqId !== snapReqRef.current) return
        setSeededSnapshot(snap)
      },
      (err: unknown) => {
        if (controller.signal.aborted || reqId !== snapReqRef.current) return
        if (err instanceof UniverseApiError && err.status === 404) {
          setSeededSnapshot(null)
        }
      },
    )
    return () => controller.abort()
  }, [
    seededHasCampaign,
    seededInstanceId,
    seededRevision,
    targetSeededSystemId,
    targetSeededSector,
    observerMode,
    observerId,
  ])

  // Fetch global observer-visible deployed asset directory (sparse — touches only populated systems!)
  useEffect(() => {
    if (!seededHasCampaign || activeFamily !== 'seeded') return
    const controller = new AbortController()
    void shellApi.getCampaignAssets(observerMode, observerId, controller.signal).then(
      (res) => {
        if (!controller.signal.aborted) setCampaignAssets(res)
      },
      () => {
        if (!controller.signal.aborted) setCampaignAssets(null)
      },
    )
    return () => controller.abort()
  }, [seededHasCampaign, activeFamily, seededInstanceId, seededRevision, observerMode, observerId])

  // Fetch lightweight terrestrial summary for object tree & info cards (no space-map coordinates leaked!)
  useEffect(() => {
    if (!seededHasCampaign || !targetSeededSystemId) return
    const controller = new AbortController()
    const sector = { x: targetSeededSector.sectorX, y: targetSeededSector.sectorY, z: targetSeededSector.sectorZ }
    void shellApi
      .getSystemTerrestrialSummary(observerMode, observerId, targetSeededSystemId, sector, controller.signal)
      .then(
        (res) => {
          if (!controller.signal.aborted) setSeededTerrestrialSummary(res.summary)
        },
        () => {
          if (!controller.signal.aborted) setSeededTerrestrialSummary(null)
        },
      )
    return () => controller.abort()
  }, [
    seededHasCampaign,
    seededInstanceId,
    seededRevision,
    targetSeededSystemId,
    targetSeededSector,
    observerMode,
    observerId,
  ])

  // Live poll while Seeded campaign clock is running on the host
  const seededRunning = Boolean(seededStatus?.running)
  useEffect(() => {
    if (!seededHasCampaign || !seededRunning) return
    if (activeFamily !== 'seeded') return

    let active = true
    let inFlight = false
    const poll = () => {
      if (!active || inFlight || document.hidden) return
      inFlight = true
      void universeApi
        .getStatus()
        .then((next) => {
          if (!active) return
          const prev = seededStatusRef.current
          if (!prev || prev.revision !== next.revision || prev.running !== next.running || prev.instanceId !== next.instanceId) {
            setSeededStatus(next)
          }
        })
        .catch(() => {
          // Transient poll failure; retry on next tick
        })
        .finally(() => {
          inFlight = false
        })
    }

    const timer = window.setInterval(poll, 300)
    const onVisible = () => {
      if (!document.hidden) poll()
    }
    document.addEventListener('visibilitychange', onVisible)
    return () => {
      active = false
      clearInterval(timer)
      document.removeEventListener('visibilitychange', onVisible)
    }
  }, [seededHasCampaign, seededRunning, activeFamily])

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

  // Active selected local ID (works for both Legacy and Seeded)
  const selectedLocalId =
    selectedRef && 'systemId' in selectedRef
      ? selectedRef.kind === 'body'
        ? selectedRef.bodyId
        : selectedRef.kind === 'spacecraft'
          ? selectedRef.spacecraftId
          : selectedRef.kind === 'installation'
            ? selectedRef.installationId
            : ''
      : ''

  // Build Snapshot-compatible control adapter for the active Seeded system
  const seededControlSnapshot = useMemo<Snapshot | null>(() => {
    if (activeFamily !== 'seeded' || !seededStatus?.hasCampaign || !seededDefinition || !seededSnapshot) return null
    if (seededDefinition.systemId !== seededSnapshot.systemId) return null

    const objects = mapScopedSystemToLabObjects(seededDefinition, seededSnapshot)
    const selectedShipDto =
      seededSnapshot.spacecraft.find((s) => s.id === selectedLocalId) ?? seededSnapshot.spacecraft[0]

    return {
      instanceId: seededStatus.instanceId,
      revision: seededStatus.revision,
      running: Boolean(seededStatus.running),
      stopReason: seededStatus.stopReason ?? 'Ready',
      durationSeconds: seededStatus.durationSeconds ?? 3600,
      mode: seededStatus.mode ?? 'once',
      realTime: Boolean(seededStatus.realTime),
      interrupt: seededStatus.interrupt ?? null,
      flightNotice: seededStatus.flightNotice ?? null,
      flightPathVersions: seededSnapshot.flightPathVersions ?? undefined,
      world: {
        trajectory: selectedShipDto?.trajectory ?? null,
        elapsedTicks: seededSnapshot.atTicks,
        objects,
        ship: selectedShipDto?.shipStatus ?? DEFAULT_SHIP_STATUS,
        events: [],
        solarSail: selectedShipDto?.solarSail ?? null,
        canLaunchSailcraft: false,
        canLaunchSurveyor: false,
      },
    }
  }, [activeFamily, seededStatus, seededDefinition, seededSnapshot, selectedLocalId])

  const seededSpacecraftEndpoint = useMemo<SpacecraftEndpointConfig | undefined>(() => {
    if (activeFamily !== 'seeded' || !seededDefinition) return undefined
    const extraQuery: Record<string, string> = {
      systemId: seededDefinition.systemId,
      mode: observerMode,
      observerId,
      sectorX: String(seededDefinition.sectorX),
      sectorY: String(seededDefinition.sectorY),
      sectorZ: String(seededDefinition.sectorZ),
    }
    const headers = observerHeaders(observerMode)
    const buildQuery = (shipId: string) =>
      new URLSearchParams({ ...extraQuery, shipId }).toString()
    return {
      coursePreviewUrl: '/api/universe/spacecraft/course-preview',
      courseAvailabilityUrl: '/api/universe/spacecraft/course-availability',
      flightPathUrl: (shipId) => `/api/universe/spacecraft/flight-path?${buildQuery(shipId)}`,
      sailPreviewUrl: (shipId) => `/api/universe/spacecraft/sail-preview?${buildQuery(shipId)}`,
      extraQuery,
      headers,
    }
  }, [activeFamily, seededDefinition, observerMode, observerId])

  const activeControlSnapshot =
    activeFamily === 'legacy'
      ? legacySnapshot
      : activeFamily === 'seeded'
        ? seededControlSnapshot
        : null
  const activeOnline = activeFamily === 'legacy' ? legacyOnline : Boolean(seededStatus?.hasCampaign)
  const activeEndpoint = activeFamily === 'seeded' ? seededSpacecraftEndpoint : undefined

  const activeSelectedShip = activeControlSnapshot?.world.objects.find(
    (o) => o.id === selectedLocalId && o.kind === 'spacecraft',
  )
  const isSelectedSailcraft = Boolean(
    activeSelectedShip && (activeSelectedShip.solarSail || activeSelectedShip.id === sailcraftId),
  )

  const course = useCoursePreview(activeControlSnapshot, plotting, activeOnline, activeEndpoint)
  const reachable = useReachableDestinations(activeControlSnapshot, plotting, activeOnline, activeEndpoint)
  const sailPreview =
    sailDraft &&
    activeControlSnapshot &&
    sailDraft.instanceId === activeControlSnapshot.instanceId &&
    sailDraft.revision === activeControlSnapshot.revision &&
    !activeControlSnapshot.running &&
    isSelectedSailcraft
      ? sailDraft
      : null
  const flightPath = useFlightPath(
    activeControlSnapshot,
    activeSelectedShip,
    activeOnline && !sailPreview,
    activeEndpoint,
  )

  const fastest = course.routes?.fastest ?? null
  const lowestCost = course.routes?.lowestManeuverCost ?? null
  const tuned = course.routes?.tuned ?? null
  const direct = course.routes?.mostDirect ?? null
  const preview =
    [fastest, lowestCost, tuned, direct].find((r) => r?.previewId === selectedRoute?.id) ?? tuned ?? fastest

  const activeCourses = useMemo<CourseLayer[]>(() => {
    const committed = activeControlSnapshot?.world.trajectory
    const hideCommittedUnderForecast =
      activeFamily === 'legacy'
        ? activeSelectedShip?.id === 'ship-pathfinder' && Boolean(flightPath.layer)
        : Boolean(activeSelectedShip && flightPath.layer)
    return [
      ...(committed && !hideCommittedUnderForecast
        ? [{ kind: 'committed' as const, trajectory: committed }]
        : []),
      ...(preview ? [{ kind: 'preview' as const, trajectory: preview.trajectory }] : []),
      ...(sailPreview?.coast ? [{ kind: 'sail-coast' as const, trajectory: sailPreview.coast }] : []),
      ...(sailPreview?.trim ? [{ kind: 'sail-trim' as const, trajectory: sailPreview.trim }] : []),
      ...(flightPath.layer ? [flightPath.layer] : []),
    ]
  }, [activeFamily, activeControlSnapshot?.world.trajectory, activeSelectedShip, flightPath.layer, preview, sailPreview])

  // Normalize active system data for the unified multiscale map engine
  const mapSystems = useMemo<MapStarSystemItem[]>(() => {
    if (activeFamily !== 'seeded') return []
    const assetsBySystem = new Map(
      (campaignAssets?.systems ?? []).map((sys) => [sys.systemId, sys]),
    )
    return seededSystems.map((s) => {
      const liveAssets = assetsBySystem.get(s.systemId)
      return {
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
        spacecraftCount: liveAssets ? liveAssets.spacecraftCount : (s.spacecraftCount ?? 0),
        terrestrialCount: liveAssets ? liveAssets.terrestrialCount : (s.terrestrialCount ?? 0),
      }
    })
  }, [activeFamily, seededSystems, campaignAssets])

  const activeSystemData = useMemo<MapSystemData | null>(() => {
    if (activeFamily === 'legacy' && legacySnapshot) {
      const meta = legacySystemMeta(legacySnapshot)
      const objects: MapSystemObject[] = legacySnapshot.world.objects.map((o) => {
        const k = o.kind.toLowerCase()
        const kind: MapSystemObject['kind'] =
          k === 'star' || k === 'planet' || k === 'moon' || k === 'station' || k === 'spacecraft'
            ? k
            : 'small-body'
        const isCelestial = kind === 'star' || kind === 'planet' || kind === 'moon' || kind === 'small-body'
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
          art: isCelestial
            ? {
                id: o.id,
                name: o.name,
                kind,
                systemId: meta.systemId,
                spectralClass: kind === 'star' ? 'G2V' : null,
                radiusKm: o.radiusKm ?? null,
              }
            : undefined,
        }
      })
      const legacyBelts: MapBeltItem[] =
        meta.systemId === 'authored/sol'
          ? [
              {
                ref: { kind: 'belt', systemId: 'authored/sol', beltId: 'belt-main' },
                id: 'belt-main',
                name: 'Main Asteroid Belt',
                kind: 'RockyBelt',
                innerRadiusKm: 2.1 * KM_PER_AU,
                outerRadiusKm: 3.3 * KM_PER_AU,
              },
              {
                ref: { kind: 'belt', systemId: 'authored/sol', beltId: 'belt-kuiper' },
                id: 'belt-kuiper',
                name: 'Kuiper Belt',
                kind: 'KuiperBelt',
                innerRadiusKm: 30.0 * KM_PER_AU,
                outerRadiusKm: 50.0 * KM_PER_AU,
              },
            ]
          : []
      return {
        systemId: meta.systemId,
        displayName: meta.displayName,
        primaryBodyId: meta.primaryBodyId,
        frame: meta.systemId === 'authored/sol' ? createSolFrameBasis() : IDENTITY_FRAME_BASIS,
        objects,
        belts: legacyBelts,
        courses: activeCourses,
        elapsedTicks: legacySnapshot.world.elapsedTicks,
        advancing: legacyOnline && legacySnapshot.running && legacySnapshot.mode === 'continuous',
        knowledgeLevel: 'surveyed',
        isActive: true,
      }
    }

    if (activeFamily === 'seeded' && seededDefinition && seededSnapshot && seededDefinition.systemId === seededSnapshot.systemId) {
      const defById = new Map(seededDefinition.bodies.map((b) => [b.localId, b]))
      const liveBodyTerrById = new Map(
        (seededTerrestrialSummary?.systemId === seededDefinition.systemId
          ? seededTerrestrialSummary.byBody
          : []
        ).map((b) => [b.bodyId, b]),
      )
      const sectorHint = { x: seededDefinition.sectorX, y: seededDefinition.sectorY, z: seededDefinition.sectorZ }
      const objects: MapSystemObject[] = seededSnapshot.bodies.map((b) => {
        const def = defById.get(b.localId)
        const liveBodyTerr = liveBodyTerrById.get(b.localId) ?? def?.terrestrialSummary ?? null
        const k = b.kind.toLowerCase()
        const kind: MapSystemObject['kind'] =
          k === 'star' || k === 'planet' || k === 'moon' || k === 'station' ? k : 'small-body'
        const isCelestial = kind === 'star' || kind === 'planet' || kind === 'moon' || kind === 'small-body'
        return {
          ref: buildRefForLocalObject(seededDefinition.systemId, b.localId, kind, b.parentId, sectorHint),
          localId: b.localId,
          name: b.name,
          kind,
          parentId: b.parentId,
          positionKm: { x: b.xKm, y: b.yKm, z: b.zKm },
          velocityKmPerSecond: { x: b.vxKmPerSecond, y: b.vyKmPerSecond, z: b.vzKmPerSecond },
          radiusKm: b.radiusKm,
          terrestrialCount: liveBodyTerr?.totalEntities ?? 0,
          activeTerrestrialOrders: liveBodyTerr?.activeOrders ?? 0,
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
          art: isCelestial
            ? {
                id: b.localId,
                name: b.name,
                kind,
                systemId: seededDefinition.systemId,
                environmentClass: def?.environmentClass ?? null,
                spectralClass: kind === 'star' ? seededDefinition.spectralClass : null,
                radiusKm: b.radiusKm,
                massEarth: def?.massEarth ?? null,
                equilibriumTemperatureK: def?.equilibriumTemperatureK ?? null,
                surfaceTemperatureK: def?.estimatedSurfaceTemperatureK ?? null,
                surfacePressurePa: def?.surfacePressurePa ?? null,
                bondAlbedo: def?.bondAlbedo ?? null,
                volatileFraction: def?.volatileFraction ?? null,
                coreMassFraction: def?.coreMassFraction ?? null,
                obliquityDegrees: def?.obliquityDegrees ?? null,
                tidallyLocked: def?.tidallyLocked ?? null,
                rotationPeriodHours: def?.rotationPeriodHours ?? null,
                atmosphereCompositionSummary: def?.atmosphereCompositionSummary ?? null,
                hasSolidSurface: def?.hasSolidSurface ?? null,
              }
            : undefined,
        }
      })

      for (const ship of seededSnapshot.spacecraft) {
        objects.push({
          ref: { kind: 'spacecraft', systemId: seededDefinition.systemId, spacecraftId: ship.id },
          localId: ship.id,
          name: ship.name ?? ship.id,
          kind: 'spacecraft',
          parentId: seededDefinition.primaryBodyId,
          positionKm: { x: ship.xKm, y: ship.yKm, z: ship.zKm },
          velocityKmPerSecond: { x: ship.vxKmPerSecond, y: ship.vyKmPerSecond, z: ship.vzKmPerSecond },
          radiusKm: 0,
          orbit: null,
          mapHeading: ship.mapHeading ?? null,
          mapThrusting: ship.mapThrusting ?? undefined,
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
        courses: activeCourses,
        elapsedTicks: seededSnapshot.atTicks,
        advancing: Boolean(seededStatus?.running && seededStatus?.mode === 'continuous'),
        knowledgeLevel: seededDefinition.knowledgeLevel,
        isActive: seededDefinition.isActive,
      }
    }

    return null
  }, [activeFamily, legacySnapshot, activeCourses, legacyOnline, seededDefinition, seededSnapshot, seededTerrestrialSummary, seededStatus?.running, seededStatus?.mode])

  // Selection handler (NEVER moves camera; supports mobile auto-reveal + destination picking when plotting in both Legacy & Seeded)
  const handleSelectObject = useCallback(
    (ref: GlobalObjectRef) => {
      setSelectedRef(ref)
      if (activeControlSnapshot) {
        const localId =
          ref.kind === 'body'
            ? ref.bodyId
            : ref.kind === 'spacecraft'
              ? ref.spacecraftId
              : ref.kind === 'installation'
                ? ref.installationId
                : null
        const targetObj = localId
          ? activeControlSnapshot.world.objects.find((o) => o.id === localId)
          : undefined
        if (localId && targetObj && !(targetObj.solarSail || targetObj.id === sailcraftId)) {
          setSailDraft(null)
        }
        if (localId && plotting && targetObj) {
          if (localId !== plotting.shipId && targetObj.kind === 'spacecraft') {
            setPlotting(null)
          } else if (isCourseDestination(targetObj)) {
            setPlotting({ ...plotting, destinationId: localId })
          }
        }
      }
      if (window.innerWidth <= 960) {
        setMobileInspectorHidden(false)
        requestAnimationFrame(() => {
          inspectorPaneRef.current?.scrollIntoView({ behavior: 'smooth', block: 'nearest' })
        })
      }
    },
    [activeControlSnapshot, plotting],
  )

  const handleFocusObject = useCallback(
    (ref: GlobalObjectRef) => {
      setCamera((prev) =>
        focusObjectCamera(prev, ref, mapSystems, activeSystemData, window.innerWidth, window.innerHeight, false),
      )
    },
    [mapSystems, activeSystemData],
  )

  const handleSelectAndFocusFromTree = useCallback(
    (ref: GlobalObjectRef) => {
      handleSelectObject(ref)
      const targetSysId = 'systemId' in ref ? ref.systemId : null
      const crossSystem =
        targetSysId !== null &&
        ref.kind !== 'system' &&
        activeSystemData?.systemId !== targetSysId
      const focusTarget: GlobalObjectRef = crossSystem
        ? {
            kind: 'system',
            systemId: targetSysId,
            sectorHint: 'sectorHint' in ref ? ref.sectorHint : mapSystems.find((s) => s.systemId === targetSysId)?.sectorHint,
          }
        : ref
      setCamera((prev) =>
        focusObjectCamera(prev, focusTarget, mapSystems, activeSystemData, window.innerWidth, window.innerHeight, false),
      )
      if (window.innerWidth <= 960) {
        setMobileObjectsOpen(false)
        setMobileInspectorHidden(false)
        window.scrollTo({ top: 0, behavior: 'smooth' })
      }
    },
    [handleSelectObject, mapSystems, activeSystemData],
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

  // Seeded authoritative clock & spacecraft command runners
  const seededClockCommand = useCallback(
    async (operation: string, fields?: Record<string, unknown>): Promise<boolean> => {
      const current = seededStatusRef.current
      if (!current?.hasCampaign) return false
      setSeededPending(true)
      setBannerError(null)
      try {
        const next = await universeApi.clockCommand(current.instanceId, current.revision, operation, {
          durationSeconds: typeof fields?.durationSeconds === 'number' ? fields.durationSeconds : undefined,
          mode: typeof fields?.mode === 'string' ? fields.mode : undefined,
          realTime: typeof fields?.realTime === 'boolean' ? fields.realTime : undefined,
        })
        setSeededStatus(next)
        if (operation === 'play') {
          setPlotting(null)
          setSailDraft(null)
        }
        return true
      } catch (err) {
        setBannerError(err instanceof Error ? err.message : 'Clock command failed.')
        void refreshShell()
        return false
      } finally {
        setSeededPending(false)
      }
    },
    [refreshShell],
  )

  const seededSpacecraftCommand = useCallback(
    async (operation: string, fields?: Record<string, unknown>): Promise<boolean> => {
      const current = seededStatusRef.current
      const systemId = seededDefinition?.systemId ?? targetSeededSystemId
      if (!current?.hasCampaign || !systemId) return false
      setSeededPending(true)
      setBannerError(null)
      try {
        const next = await universeApi.spacecraftCommand(
          current.instanceId,
          current.revision,
          systemId,
          operation,
          fields,
        )
        setSeededStatus(next)
        return true
      } catch (err) {
        setBannerError(err instanceof Error ? err.message : 'Spacecraft order failed.')
        void refreshShell()
        return false
      } finally {
        setSeededPending(false)
      }
    },
    [seededDefinition?.systemId, targetSeededSystemId, refreshShell],
  )

  // Main Menu actions
  const handleContinue = async () => {
    const target = shellState?.continueTarget
    if (!target?.available || !target.family || !target.campaignId) return
    setBusy(true)
    setBannerError(null)
    setPlotting(null)
    setSailDraft(null)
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
    setPlotting(null)
    setSailDraft(null)
    try {
      const created = await universeApi.createCampaign(name, presetId, seedHex || undefined)
      setSeededStatus(created)
      // Start focused on Sol with Pathfinder selected so flight controls are immediately ready (Galaxy View is one tap away!)
      setSelectedRef({ kind: 'spacecraft', systemId: 'authored/sol', spacecraftId: 'ship-pathfinder' })
      setCamera(createInitialCamera({ lockToSingleSystem: false, systemId: 'authored/sol' }))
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
    setPlotting(null)
    setSailDraft(null)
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

  const handleLoadCampaign = async (family: CampaignFamily, campaignId: string, checkpointId?: string) => {
    setBusy(true)
    setBannerError(null)
    setSelectedRef(null)
    setPlotting(null)
    setSailDraft(null)
    try {
      if (family === 'seeded') {
        if (!checkpointId && shellState?.seeded.hasCampaign && shellState.seeded.campaign?.id === campaignId) {
          await shellApi.setForeground('seeded', campaignId)
          navigate({ view: 'campaign-map', family: 'seeded', campaignId })
        } else if (shellState) {
          const loaded = await universeApi.loadCampaign(
            shellState.seeded.instanceId,
            shellState.seeded.revision,
            campaignId,
            checkpointId,
          )
          setSeededStatus(loaded)
          await refreshShell()
          navigate({ view: 'campaign-map', family: 'seeded', campaignId })
        }
      } else {
        if (!checkpointId && shellState?.legacy.hasCampaign && shellState.legacy.campaign?.id === campaignId) {
          await shellApi.setForeground('legacy', campaignId)
          navigate({ view: 'campaign-map', family: 'legacy', campaignId })
        } else {
          const expectedInst = legacyStatus?.instanceId ?? shellState?.legacy.instanceId ?? ''
          const ok = checkpointId
            ? await legacyCampaignAction({ route: 'load', campaignId, checkpointId }, expectedInst)
            : await legacyCampaignAction({ route: 'continue', campaignId }, expectedInst)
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
        setCampaignMenuOpen(false)
        await refreshShell()
      } else if (activeFamily === 'legacy') {
        const expectedInst = legacyStatus?.instanceId ?? shellState?.legacy.instanceId ?? ''
        const ok = await legacyCampaignAction({ route: 'save-named', label }, expectedInst)
        if (ok) {
          setBannerNotice(`Saved checkpoint "${label}".`)
          setCampaignMenuOpen(false)
          await refreshShell()
        }
      }
    } catch (err) {
      setBannerError(err instanceof Error ? err.message : 'Save failed.')
    } finally {
      setBusy(false)
    }
  }

  const handleSaveAsNewCampaign = async () => {
    if (!activeFamily) return
    setBusy(true)
    setBannerError(null)
    try {
      const displayName = saveLabel.trim() || `${campaignName} Copy`
      if (activeFamily === 'seeded' && seededStatus?.hasCampaign) {
        const created = await universeApi.saveAsCampaign(
          seededStatus.instanceId,
          seededStatus.revision,
          displayName,
        )
        setSeededStatus(created)
        setBannerNotice(`Saved new campaign "${created.campaign?.displayName ?? displayName}".`)
        setCampaignMenuOpen(false)
        await refreshShell()
        if (created.campaign) {
          navigate({ view: 'campaign-map', family: 'seeded', campaignId: created.campaign.id }, true)
        }
      } else if (activeFamily === 'legacy') {
        const expectedInst = legacyStatus?.instanceId ?? shellState?.legacy.instanceId ?? ''
        const ok = await legacyCampaignAction({ route: 'save-as', displayName }, expectedInst)
        if (ok) {
          const nextShell = await shellApi.getState()
          setShellState(nextShell)
          const newId = nextShell.legacy.campaign?.id
          setBannerNotice(`Saved new campaign "${displayName}".`)
          setCampaignMenuOpen(false)
          if (newId) {
            navigate({ view: 'campaign-map', family: 'legacy', campaignId: newId }, true)
          }
        }
      }
    } catch (err) {
      setBannerError(err instanceof Error ? err.message : 'Save As failed.')
    } finally {
      setBusy(false)
    }
  }

  const isActiveCampaignRunning =
    (activeFamily === 'legacy' && Boolean(legacySnapshot?.running)) ||
    (activeFamily === 'seeded' && Boolean(seededStatus?.running))

  const requestReturnToMenu = () => {
    setCampaignMenuOpen(false)
    if (isActiveCampaignRunning) {
      setReturnPromptOpen(true)
    } else {
      navigate({ view: 'menu' })
      void refreshShell()
    }
  }

  // Unified spacecraft controls bundle for Inspector & Spacecraft Workspace (works for BOTH Legacy and Seeded!)
  const activeCommandRunner = activeFamily === 'legacy' ? legacyCommand : seededSpacecraftCommand
  const activePending = activeFamily === 'legacy' ? legacyPending : seededPending
  const controlsBundle: LegacyControlsBundle | undefined = activeControlSnapshot
    ? {
        snapshot: activeControlSnapshot,
        online: activeOnline,
        pending: activePending,
        disabled: !activeOnline || activePending,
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
          void activeCommandRunner('commit-course', {
            previewId: preview.previewId,
            shipId: preview.shipId,
          }).then((issued) => {
            if (issued) setPlotting(null)
          })
        },
        onCommand: activeCommandRunner,
        onSailPreview: setSailDraft,
        onLaunchSelect: (localId) => {
          const sysId =
            activeFamily === 'legacy'
              ? legacySystemMeta(legacySnapshot).systemId
              : (seededDefinition?.systemId ?? 'authored/sol')
          handleSelectObject({ kind: 'spacecraft', systemId: sysId, spacecraftId: localId })
        },
        sailPreviewEndpoint:
          activeFamily === 'seeded' && activeEndpoint && activeSelectedShip
            ? {
                url: activeEndpoint.sailPreviewUrl(activeSelectedShip.id),
                headers: activeEndpoint.headers,
              }
            : undefined,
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
    const refuelShip = activeSelectedShip
    const canRefuelSelected = Boolean(
      refuelShip &&
        activeControlSnapshot &&
        !activeControlSnapshot.running &&
        refuelShip.shipStatus?.propulsion,
    )

    return (
      <div className="quasar-shell">
        <DeveloperToolsView
          family={route.family}
          seededStatus={seededStatus}
          seededSystems={seededSystems}
          observerMode={observerMode}
          observerId={observerId}
          busy={busy}
          canRefuelSelected={canRefuelSelected}
          selectedShipLabel={refuelShip?.name ?? null}
          onObserverModeChange={handleObserverModeChange}
          onActivateSystem={(sys) => {
            if (!seededStatus?.hasCampaign) return
            setBusy(true)
            void universeApi
              .activateSystem(seededStatus.instanceId, seededStatus.revision, sys)
              .then((next) => {
                setSeededStatus(next)
                setBannerNotice(`Activated ${sys.displayName} with Pathfinder.`)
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
          onSpawnVessel={({ system, vesselClass, anchorBodyId, displayName, jumpToMap }) => {
            const current = seededStatusRef.current
            if (!current?.hasCampaign) return
            setBusy(true)
            setBannerError(null)
            void universeApi
              .spawnVessel(current.instanceId, current.revision, {
                systemId: system.systemId,
                vesselClass,
                anchorBodyId,
                displayName,
                observerId,
                sectorX: system.sectorX,
                sectorY: system.sectorY,
                sectorZ: system.sectorZ,
              })
              .then(({ status, spawned }) => {
                setSeededStatus(status)
                setBannerNotice(`Deployed ${spawned.name} in ${system.displayName}.`)
                if (jumpToMap) {
                  const shipRef: GlobalObjectRef = {
                    kind: 'spacecraft',
                    systemId: spawned.systemId,
                    spacecraftId: spawned.shipId,
                  }
                  setSelectedRef(shipRef)
                  setCamera(createInitialCamera({ lockToSingleSystem: false, systemId: spawned.systemId }))
                  const targetCampId = status.campaign?.id ?? route.campaignId ?? 'active'
                  navigate({ view: 'campaign-map', family: 'seeded', campaignId: targetCampId, initialSelect: shipRef })
                }
              })
              .catch((err: unknown) => setBannerError(err instanceof Error ? err.message : 'Vessel spawn failed.'))
              .finally(() => setBusy(false))
          }}
          onRefuelSelected={() => {
            if (!refuelShip) return
            void activeCommandRunner('debug-refuel', { shipId: refuelShip.id })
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

  const goEconomy = () => {
    if (activeFamily && activeCampaignId) {
      navigate({ view: 'campaign-economy', family: activeFamily, campaignId: activeCampaignId })
    }
  }

  const goOperations = (filter?: {
    systemId?: string
    bodyId?: string
    entityId?: string
    label?: string
  }) => {
    if (activeFamily && activeCampaignId) {
      navigate({
        view: 'campaign-operations',
        family: activeFamily,
        campaignId: activeCampaignId,
        filterSystemId: filter?.systemId,
        filterBodyId: filter?.bodyId,
        filterEntityId: filter?.entityId,
        filterLabel: filter?.label,
      })
    }
  }

  const openOrdersForRef = (ref: GlobalObjectRef, label?: string) => {
    switch (ref.kind) {
      case 'system':
        goOperations({ systemId: ref.systemId, label })
        break
      case 'body':
        goOperations({ systemId: ref.systemId, bodyId: ref.bodyId, label })
        break
      case 'spacecraft':
        goOperations({ systemId: ref.systemId ?? undefined, entityId: ref.spacecraftId, label })
        break
      case 'installation':
        goOperations({
          systemId: ref.systemId,
          bodyId: ref.bodyId ?? undefined,
          entityId: ref.installationId,
          label,
        })
        break
      case 'surface-vehicle':
        goOperations({
          systemId: ref.systemId,
          bodyId: ref.bodyId,
          entityId: ref.vehicleId,
          label,
        })
        break
      default:
        goOperations()
        break
    }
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

  const seededClockSnapshot =
    activeFamily === 'seeded' && seededStatus?.hasCampaign
      ? {
          running: Boolean(seededStatus.running),
          stopReason: seededStatus.stopReason ?? 'Ready',
          durationSeconds: seededStatus.durationSeconds ?? 3600,
          mode: (seededStatus.mode ?? 'once') as 'once' | 'continuous',
          realTime: Boolean(seededStatus.realTime),
          interrupt: seededStatus.interrupt ?? null,
          flightNotice: seededStatus.flightNotice ?? null,
        }
      : null

  return (
    <div className={`quasar-shell${route.view === 'campaign-map' ? ' is-map-view' : ''}`}>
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
          {isActiveCampaignRunning && <span className="shell-badge running">Running</span>}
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
            className={route.view === 'campaign-operations' ? 'active' : ''}
            disabled={!activeFamily || !activeCampaignId}
            onClick={() => goOperations()}
          >
            Operations
          </button>
          <button
            type="button"
            className={route.view === 'campaign-economy' ? 'active' : ''}
            disabled={!activeFamily || !activeCampaignId}
            onClick={goEconomy}
          >
            Economy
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
              {seededStatus.running && (
                <button
                  type="button"
                  className="shell-btn danger"
                  onClick={() => void seededClockCommand('stop')}
                >
                  Stop
                </button>
              )}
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

      {/* Full SimulationClock control bar on Map, Details (including Planet Workspace), and Events views */}
      {activeFamily === 'legacy' &&
        legacySnapshot &&
        (route.view === 'campaign-map' || route.view === 'campaign-details' || route.view === 'campaign-events') && (
          <div className="shell-clock-wrap" style={{ padding: '0.3rem 0.55rem 0' }}>
            <SimulationClock
              clock={legacySnapshot}
              elapsedTicks={legacySnapshot.world.elapsedTicks}
              disabled={!legacyOnline || legacyPending}
              pending={legacyPending}
              command={legacyCommand}
            />
          </div>
        )}
      {activeFamily === 'seeded' &&
        seededClockSnapshot &&
        seededStatus?.hasCampaign &&
        (route.view === 'campaign-map' ||
          route.view === 'campaign-details' ||
          route.view === 'campaign-economy' ||
          route.view === 'campaign-operations' ||
          route.view === 'campaign-events') && (
          <div className="shell-clock-wrap" style={{ padding: '0.3rem 0.55rem 0' }}>
            <SimulationClock
              clock={seededClockSnapshot}
              elapsedTicks={seededStatus.atTicks}
              disabled={seededPending}
              pending={seededPending}
              command={seededClockCommand}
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
              className={`shell-btn ${mobileObjectsOpen ? 'primary' : ''}`}
              onClick={() => setMobileObjectsOpen((open) => !open)}
            >
              {mobileObjectsOpen ? 'Hide Objects' : 'Objects'}
            </button>
            <button
              type="button"
              className={`shell-btn ${!mobileInspectorHidden ? 'primary' : ''}`}
              onClick={() => setMobileInspectorHidden((hidden) => !hidden)}
            >
              {mobileInspectorHidden ? 'Show Inspector' : 'Hide Inspector'}
            </button>
          </div>

          <aside
            className="workbench-pane navigator-pane"
            style={
              typeof window !== 'undefined' && window.innerWidth <= 960 && !mobileObjectsOpen
                ? { display: 'none' }
                : undefined
            }
          >
            <ObjectNavigator
              family={activeFamily}
              systems={mapSystems}
              activeSystem={activeSystemData}
              terrestrialSummary={activeFamily === 'seeded' ? seededTerrestrialSummary : null}
              campaignAssets={activeFamily === 'seeded' ? campaignAssets : null}
              selectedRef={selectedRef}
              onSelectAndFocus={handleSelectAndFocusFromTree}
              onOpenDetails={openDetails}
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
              typeof window !== 'undefined' && window.innerWidth <= 960 && mobileInspectorHidden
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
              terrestrialSummary={activeFamily === 'seeded' ? seededTerrestrialSummary : null}
              legacy={controlsBundle}
              showAtmospheres={camera.overlays.atmospheres}
              onToggleAtmospheres={() =>
                setCamera((prev) => ({
                  ...prev,
                  overlays: { ...prev.overlays, atmospheres: !prev.overlays.atmospheres },
                }))
              }
              onFocus={handleFocusObject}
              onToggleTrack={handleToggleTrack}
              onOpenDetails={openDetails}
              onOpenOrders={activeFamily === 'seeded' ? openOrdersForRef : undefined}
              onCloseMobile={
                typeof window !== 'undefined' && window.innerWidth <= 960
                  ? () => setMobileInspectorHidden(true)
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
          seededRevision={seededStatus?.revision ?? 0}
          seededAtTicks={seededStatus?.atTicks}
          seededRunning={Boolean(seededStatus?.running)}
          onSeededRevisionBump={(nextRev) =>
            setSeededStatus((prev) => (prev ? { ...prev, revision: nextRev, dirty: true } : prev))
          }
          observerMode={observerMode}
          observerId={observerId}
          legacy={controlsBundle}
          onBackToMap={goMap}
          onFocusOnMap={(ref) => {
            handleSelectObject(ref)
            handleFocusObject(ref)
            goMap()
          }}
          onOpenTarget={openDetails}
          onOpenOrdersScope={
            activeFamily === 'seeded'
              ? (scope) =>
                  goOperations(
                    scope
                      ? {
                          systemId: scope.systemId ?? undefined,
                          bodyId: scope.bodyId ?? undefined,
                          entityId: scope.entityId ?? undefined,
                          label: scope.label ?? undefined,
                        }
                      : undefined,
                  )
              : undefined
          }
        />
      )}

      {route.view === 'campaign-engineering' && (
        <EngineeringWorkspace
          family={activeFamily}
          activeTab={route.tab}
          activeSystem={activeSystemData}
          legacyShips={activeControlSnapshot?.world.objects.filter((o) => o.kind === 'spacecraft') ?? []}
          seededInstanceId={seededInstanceId}
          seededRevision={seededStatus?.revision ?? 0}
          seededAtTicks={seededStatus?.atTicks}
          seededRunning={Boolean(seededStatus?.running)}
          observerMode={observerMode}
          observerId={observerId}
          onSeededRevisionBump={(nextRev) =>
            setSeededStatus((prev) => (prev ? { ...prev, revision: nextRev, dirty: true } : prev))
          }
          onTabChange={(tab) => goEngineering(tab)}
          onBackToMap={activeFamily && activeCampaignId ? goMap : undefined}
        />
      )}

      {route.view === 'campaign-economy' && activeFamily && (
        <EconomyOverviewPanel
          family={activeFamily}
          seededInstanceId={seededInstanceId}
          seededRevision={seededStatus?.revision ?? 0}
          seededAtTicks={seededStatus?.atTicks}
          observerMode={observerMode}
          observerId={observerId}
          onOpenTarget={openDetails}
          onOpenEngineering={() => goEngineering('components')}
          onBackToMap={goMap}
        />
      )}

      {route.view === 'campaign-operations' && activeFamily && (
        <OperationsWorkspace
          family={activeFamily}
          seededInstanceId={seededInstanceId}
          seededRevision={seededStatus?.revision ?? 0}
          seededAtTicks={seededStatus?.atTicks}
          seededRunning={Boolean(seededStatus?.running)}
          observerMode={observerMode}
          observerId={observerId}
          initialScope={
            route.filterSystemId || route.filterBodyId || route.filterEntityId
              ? {
                  systemId: route.filterSystemId ?? null,
                  bodyId: route.filterBodyId ?? null,
                  entityId: route.filterEntityId ?? null,
                  label: route.filterLabel ?? null,
                }
              : null
          }
          onRevisionAdvance={() => {
            void universeApi
              .getStatus()
              .then((st) => setSeededStatus(st))
              .catch(() => {})
          }}
          onOpenTarget={openDetails}
          onBackToMap={goMap}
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
          className={route.view === 'campaign-operations' ? 'active' : ''}
          onClick={() => goOperations()}
        >
          Ops
        </button>
        <button
          type="button"
          className={route.view === 'campaign-economy' ? 'active' : ''}
          onClick={goEconomy}
        >
          Economy
        </button>
        <button
          type="button"
          className={route.view === 'campaign-engineering' ? 'active' : ''}
          onClick={() => goEngineering('components')}
        >
          Eng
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
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
                <label style={{ display: 'flex', flexDirection: 'column', gap: '0.22rem', fontSize: '0.78rem', color: '#8fb1ca' }}>
                  Save name / checkpoint label
                  <input
                    className="shell-input"
                    aria-label="Save name or checkpoint label"
                    value={saveLabel}
                    onChange={(e) => setSaveLabel(e.target.value)}
                    placeholder="Enter save name…"
                  />
                </label>
                <div style={{ display: 'flex', gap: '0.4rem', flexWrap: 'wrap' }}>
                  <button
                    type="button"
                    className="shell-btn primary"
                    style={{ flex: 1 }}
                    disabled={busy}
                    onClick={() => void handleSaveCampaign()}
                  >
                    Save Checkpoint
                  </button>
                  <button
                    type="button"
                    className="shell-btn"
                    style={{ flex: 1 }}
                    disabled={busy || isActiveCampaignRunning}
                    title={
                      isActiveCampaignRunning
                        ? 'Stop time processing before saving as a new campaign'
                        : 'Create a separate stored campaign from the current simulation state'
                    }
                    onClick={() => void handleSaveAsNewCampaign()}
                  >
                    Save As New
                  </button>
                </div>
                <span className="muted" style={{ fontSize: '0.72rem', lineHeight: 1.35 }}>
                  Save Checkpoint adds a restore point to this campaign. Save As New creates a separate save in Load
                  Campaign.{isActiveCampaignRunning ? ' Pause time to use Save As New.' : ''}
                </span>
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

      {/* Explicit Pause vs Keep Running modal when leaving a running Legacy or Seeded campaign */}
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
                  const stopPromise =
                    activeFamily === 'seeded' ? seededClockCommand('stop') : legacyCommand('stop')
                  void stopPromise.then(() => {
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
