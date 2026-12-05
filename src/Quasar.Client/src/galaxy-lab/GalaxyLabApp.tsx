import { lazy, Suspense, useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import { formatTime } from '../lab'
import MapBoundary from '../MapBoundary'
import SiteNav from '../SiteNav'
import { GeographyControls, GeographyPointDetails } from '../planets/PlanetGeographyInspector'
import {
  useGeographyMetadata,
  useGeographyPoint,
  useTerrainDisplay,
  type InspectionLocation,
} from '../planets/planetGeography'
import type { Coordinate, MapDatum } from '../planets/planetary'
import type { TerrainStyle } from '../planets/terrainTiles'
import GalaxyMapCanvas from './GalaxyMapCanvas'
import {
  buildScopedGeographyEndpoint,
  filterVisibleSystems,
  formatSystemGlance,
  mapScopedSystemToLabObjects,
  universeApi,
  UniverseApiError,
  type GalaxySystemSummary,
  type ScopedBodyDefinition,
  type ScopedSystemDefinition,
  type ScopedSystemSnapshot,
  type StoredCampaignSummary,
  type SystemListFilter,
  type UniverseMode,
  type UniversePreset,
  type UniverseStatus,
} from './universeApi'
import '../planets/planets.css'
import './galaxyLab.css'

const SystemMap = lazy(() => import('../SystemMap'))
const SpaceMap = lazy(() => import('../SpaceMap'))
const PlanetMap2d = lazy(() => import('../planets/PlanetMap2d'))
const PlanetMap3d = lazy(() => import('../planets/PlanetMap3d'))

type WorkspaceTab = 'galaxy' | 'system' | 'planet'

function ScopedPlanetPanel({
  system,
  body,
  instanceId,
  mode,
  observerId,
  onBackToSystem,
}: {
  system: GalaxySystemSummary
  body: ScopedBodyDefinition
  instanceId: string
  mode: UniverseMode
  observerId: string
  onBackToSystem: () => void
}) {
  const [view, setView] = useState<'2d' | '3d'>('2d')
  const [style, setStyle] = useState<Omit<TerrainStyle, 'intervalMetres'>>({
    layer: 'elevation',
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

  const endpoint = useMemo(
    () => buildScopedGeographyEndpoint(system, body.localId, mode, observerId),
    [system, body.localId, mode, observerId],
  )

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
  )
  const pointResult = useGeographyPoint(body.localId, instanceId, metadata?.version, inspectLocation, true, endpoint)

  const datum: MapDatum = useMemo(
    () => ({
      datumId: metadata?.verticalDatum ?? `${body.localId}-datum`,
      kind: body.hasSolidSurface ? 'SolidSurface' : 'AtmosphericPressureLevel',
      equatorialRadiusKm: Math.max(1, body.radiusKm),
      polarRadiusKm: Math.max(1, body.radiusKm),
    }),
    [body.hasSolidSurface, body.localId, body.radiusKm, metadata?.verticalDatum],
  )

  const handlePoint = useCallback((coord: Coordinate) => {
    setInspectLocation({ ...coord, heightKm: 0, depthKm: 5 })
  }, [])

  const MapView = view === '2d' ? PlanetMap2d : PlanetMap3d

  return (
    <div className="galaxy-card">
      <div className="galaxy-map-toolbar">
        <div>
          <h2>
            {body.name} · {body.environmentClass ?? body.kind}
          </h2>
          <span className="muted">
            {system.displayName} · Radius {body.radiusKm.toFixed(1)} km ·{' '}
            {body.hasSolidSurface ? 'Solid surface' : '1 bar atmospheric pressure reference'}
          </span>
        </div>
        <div className="galaxy-form-row">
          <div className="segmented" role="group" aria-label="Planet map renderer">
            <button type="button" className={view === '2d' ? 'active' : ''} onClick={() => setView('2d')}>
              2D Map
            </button>
            <button type="button" className={view === '3d' ? 'active' : ''} onClick={() => setView('3d')}>
              3D Globe
            </button>
          </div>
          <button type="button" className="galaxy-btn" onClick={onBackToSystem}>
            Back to system
          </button>
        </div>
      </div>

      {metadataResult?.error && (
        <div className="galaxy-error" role="alert">
          {metadataResult.error} (Survey this body or switch to Developer Omniscient mode to inspect.)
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
        <div className="galaxy-viewport">
          <MapBoundary key={view}>
            <Suspense fallback={<p className="muted">Loading {view.toUpperCase()} planetary renderer…</p>}>
              <MapView
                datum={datum}
                terrain={terrain.display}
                entities={[]}
                selectedId=""
                target={inspectLocation}
                choosingPoint={true}
                onSelect={() => {}}
                onPoint={handlePoint}
              />
            </Suspense>
          </MapBoundary>
        </div>
      ) : (
        <p className="muted">
          {metadata
            ? 'No solid surface terrain for this body (atmospheric pressure-level world).'
            : 'Loading planetary geography metadata…'}
        </p>
      )}

      {pointResult?.value && (
        <GeographyPointDetails point={pointResult.value} pressureReference={!body.hasSolidSurface} />
      )}
    </div>
  )
}

export default function GalaxyLabApp() {
  const [status, setStatus] = useState<UniverseStatus | null>(null)
  const [presets, setPresets] = useState<UniversePreset[]>([])
  const [campaigns, setCampaigns] = useState<StoredCampaignSummary[]>([])
  const [mode, setMode] = useState<UniverseMode>('omniscient')
  const [observerId] = useState('civ-sol')
  const [tab, setTab] = useState<WorkspaceTab>('galaxy')
  const [systemView, setSystemView] = useState<'2d' | '3d'>('2d')

  const [displayName, setDisplayName] = useState('Seeded Frontier')
  const [presetId, setPresetId] = useState('dev-small')
  const [seedHex, setSeedHex] = useState('0123456789abcdef0123456789abcdef')
  const [saveLabel, setSaveLabel] = useState('Checkpoint')

  const [systems, setSystems] = useState<GalaxySystemSummary[]>([])
  const [systemFilter, setSystemFilter] = useState<SystemListFilter>('all')
  const [nextCursor, setNextCursor] = useState<string | null>(null)
  const [selectedSystem, setSelectedSystem] = useState<GalaxySystemSummary | null>(null)
  const [definition, setDefinition] = useState<ScopedSystemDefinition | null>(null)
  const [snapshot, setSnapshot] = useState<ScopedSystemSnapshot | null>(null)
  const [selectedObjectId, setSelectedObjectId] = useState('')
  const [selectedBody, setSelectedBody] = useState<ScopedBodyDefinition | null>(null)

  const [busy, setBusy] = useState(false)
  const [setupOpen, setSetupOpen] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)

  const galaxyRequestRef = useRef(0)
  const systemRequestRef = useRef(0)

  const refreshMeta = useCallback(async () => {
    try {
      const [nextStatus, nextPresets, nextCampaigns] = await Promise.all([
        universeApi.getStatus(),
        universeApi.getPresets(),
        universeApi.listCampaigns(),
      ])
      setStatus(nextStatus)
      setPresets(nextPresets)
      setCampaigns(nextCampaigns)
      if (!nextStatus.allowDeveloperOmniscient) setMode('civilization')
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to reach universe API.')
    }
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    void Promise.all([
      universeApi.getStatus(controller.signal),
      universeApi.getPresets(controller.signal),
      universeApi.listCampaigns(controller.signal),
    ]).then(
      ([nextStatus, nextPresets, nextCampaigns]) => {
        if (controller.signal.aborted) return
        setStatus(nextStatus)
        setPresets(nextPresets)
        setCampaigns(nextCampaigns)
        if (nextStatus.hasCampaign) setSetupOpen(false)
        if (!nextStatus.allowDeveloperOmniscient) setMode('civilization')
      },
      (err: unknown) => {
        if (controller.signal.aborted) return
        setError(err instanceof Error ? err.message : 'Unable to reach universe API.')
      },
    )
    return () => controller.abort()
  }, [])

  const loadGalaxy = useCallback(
    async (cursor: string | null, append: boolean, generationRadiusParsecs: number | null) => {
      const reqId = ++galaxyRequestRef.current
      const controller = new AbortController()
      try {
        const radius = Math.min(250, Math.max(10, (generationRadiusParsecs ?? 35) + 5))
        const page = await universeApi.queryGalaxy(mode, observerId, radius, 50, cursor, controller.signal, true)
        if (reqId !== galaxyRequestRef.current) return
        setSystems((prev) => (append ? [...prev, ...page.items] : page.items))
        setNextCursor(page.nextCursor)
        setError(null)
      } catch (err) {
        if (reqId !== galaxyRequestRef.current) return
        setError(err instanceof Error ? err.message : 'Failed to query galaxy.')
      }
    },
    [mode, observerId],
  )

  const hasCampaign = status?.hasCampaign ?? false
  const generationRadius = status?.generationRadiusParsecs ?? 35
  const statusInstanceId = status?.instanceId ?? ''
  const statusRevision = status?.revision ?? 0

  useEffect(() => {
    if (!hasCampaign) return
    const reqId = ++galaxyRequestRef.current
    const controller = new AbortController()
    const radius = Math.min(250, Math.max(10, generationRadius + 5))
    void universeApi.queryGalaxy(mode, observerId, radius, 50, null, controller.signal, true).then(
      (page) => {
        if (controller.signal.aborted || reqId !== galaxyRequestRef.current) return
        setSystems(page.items)
        setNextCursor(page.nextCursor)
        setError(null)
      },
      (err: unknown) => {
        if (controller.signal.aborted || reqId !== galaxyRequestRef.current) return
        setError(err instanceof Error ? err.message : 'Failed to query galaxy.')
      },
    )
    return () => controller.abort()
  }, [hasCampaign, statusInstanceId, statusRevision, generationRadius, mode, observerId])

  useEffect(() => {
    if (!selectedSystem || !hasCampaign) return
    const reqId = ++systemRequestRef.current
    const controller = new AbortController()
    void Promise.all([
      universeApi.getSystemDefinition(selectedSystem, mode, observerId, controller.signal),
      universeApi.getSystemSnapshot(selectedSystem, mode, observerId, controller.signal),
    ]).then(
      ([def, snap]) => {
        if (controller.signal.aborted || reqId !== systemRequestRef.current) return
        setDefinition(def)
        setSnapshot(snap)
        setSelectedObjectId((prev) =>
          snap.bodies.some((b) => b.localId === prev) ? prev : (def.primaryBodyId ?? snap.bodies[0]?.localId ?? ''),
        )
        setError(null)
      },
      (err: unknown) => {
        if (controller.signal.aborted || reqId !== systemRequestRef.current) return
        setDefinition(null)
        setSnapshot(null)
        setError(err instanceof Error ? err.message : 'System is unavailable for this observer.')
      },
    )
    return () => controller.abort()
  }, [selectedSystem, hasCampaign, statusInstanceId, statusRevision, mode, observerId])

  const handleCreate = async (event: FormEvent) => {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      const next = await universeApi.createCampaign(displayName, presetId, seedHex)
      setStatus(next)
      setSelectedSystem(null)
      setSelectedBody(null)
      setDefinition(null)
      setSnapshot(null)
      setTab('galaxy')
      setSetupOpen(false)
      setNotice(`Created seeded campaign "${displayName}" (${next.regionName}).`)
      const list = await universeApi.listCampaigns()
      setCampaigns(list)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to create campaign.')
    } finally {
      setBusy(false)
    }
  }

  const handleCommandError = useCallback(
    (err: unknown, fallback: string) => {
      const message = err instanceof Error ? err.message : fallback
      if (err instanceof UniverseApiError && err.status === 409) {
        setError(`${message} Session state refreshed; review before retrying.`)
        void refreshMeta()
      } else {
        setError(message)
      }
    },
    [refreshMeta],
  )

  const handleSave = async () => {
    if (!status?.hasCampaign) return
    setBusy(true)
    setError(null)
    try {
      const saved = await universeApi.saveCampaign(status.instanceId, status.revision, saveLabel || 'Checkpoint')
      setNotice(`Saved checkpoint #${saved.sequence} ("${saved.label}").`)
      await refreshMeta()
    } catch (err) {
      handleCommandError(err, 'Failed to save seeded campaign.')
    } finally {
      setBusy(false)
    }
  }

  const handleLoadCampaign = async (campaignId: string) => {
    if (!status) return
    setBusy(true)
    setError(null)
    try {
      const loaded = await universeApi.loadCampaign(status.instanceId, status.revision, campaignId)
      setStatus(loaded)
      setSelectedSystem(null)
      setSelectedBody(null)
      setTab('galaxy')
      setSetupOpen(false)
      setNotice(`Loaded campaign "${loaded.campaign?.displayName ?? campaignId}".`)
    } catch (err) {
      handleCommandError(err, 'Failed to load seeded campaign.')
    } finally {
      setBusy(false)
    }
  }

  const handleAdvance = async (deltaSeconds: number) => {
    if (!status?.hasCampaign) return
    setBusy(true)
    setError(null)
    try {
      const res = await universeApi.advanceClock(status.instanceId, status.revision, deltaSeconds)
      setStatus(res.status)
      setNotice(
        `Advanced shared clock (+${deltaSeconds}s) · probes: ${res.advance.contextProbes}, commits: ${res.advance.contextCommits}.`,
      )
    } catch (err) {
      handleCommandError(err, 'Clock advance failed.')
    } finally {
      setBusy(false)
    }
  }

  const handleActivate = async (system: GalaxySystemSummary) => {
    if (!status?.hasCampaign) return
    setBusy(true)
    setError(null)
    try {
      const next = await universeApi.activateSystem(status.instanceId, status.revision, system)
      setStatus(next)
      setNotice(`Activated ${system.displayName} with a scout vessel on the shared clock.`)
    } catch (err) {
      handleCommandError(err, 'Could not activate system.')
    } finally {
      setBusy(false)
    }
  }

  const handleSurveySystem = async (system: GalaxySystemSummary) => {
    if (!status?.hasCampaign) return
    setBusy(true)
    setError(null)
    try {
      const next = await universeApi.recordSurvey(status.instanceId, status.revision, observerId, system, 'surveyed')
      setStatus(next)
      setNotice(`Recorded full survey of ${system.displayName} for ${observerId}.`)
    } catch (err) {
      handleCommandError(err, 'Could not record survey.')
    } finally {
      setBusy(false)
    }
  }

  const filteredSystems = useMemo(
    () => filterVisibleSystems(systems, systemFilter),
    [systems, systemFilter],
  )
  const wetSystemCount = useMemo(
    () => systems.filter((s) => (s.wetWorldCount ?? 0) > 0).length,
    [systems],
  )
  const planetSystemCount = useMemo(
    () => systems.filter((s) => (s.planetCount ?? 0) > 0).length,
    [systems],
  )
  const activeSystemCount = useMemo(
    () => systems.filter((s) => s.isActive).length,
    [systems],
  )

  const systemObjects = useMemo(
    () => mapScopedSystemToLabObjects(definition, snapshot),
    [definition, snapshot],
  )

  const SystemRenderer = systemView === '2d' ? SystemMap : SpaceMap

  return (
    <div className="galaxy-app">
      <header className="galaxy-header">
        <div>
          <span className="brand">QUASAR</span>
          <span className="lab-tag"> / GALAXY LAB · UNIVERSE 0.1</span>
        </div>
        <SiteNav current="/galaxy-lab/" />
      </header>

      <section className="galaxy-bar" aria-label="Shared clock and observer mode">
        <div className="segmented" role="group" aria-label="Observer knowledge mode">
          <button
            type="button"
            className={mode === 'civilization' ? 'active' : ''}
            onClick={() => setMode('civilization')}
          >
            Minimal Civilization ({observerId})
          </button>
          <button
            type="button"
            className={mode === 'omniscient' ? 'active' : ''}
            disabled={!status?.allowDeveloperOmniscient}
            onClick={() => setMode('omniscient')}
          >
            Developer Omniscient
          </button>
        </div>

        <div className="segmented" role="group" aria-label="Workspace level">
          <button type="button" className={tab === 'galaxy' ? 'active' : ''} onClick={() => setTab('galaxy')}>
            Galaxy
          </button>
          <button
            type="button"
            className={tab === 'system' ? 'active' : ''}
            disabled={!selectedSystem}
            onClick={() => setTab('system')}
          >
            System
          </button>
          <button
            type="button"
            className={tab === 'planet' ? 'active' : ''}
            disabled={!selectedSystem || !selectedBody}
            onClick={() => setTab('planet')}
          >
            Planet
          </button>
        </div>

        {status?.hasCampaign && (
          <div className="galaxy-form-row">
            <strong>{formatTime(status.atTicks)}</strong>
            <button type="button" className="galaxy-btn" disabled={busy} onClick={() => void handleAdvance(3600)}>
              +1h
            </button>
            <button type="button" className="galaxy-btn" disabled={busy} onClick={() => void handleAdvance(86400)}>
              +1d
            </button>
            <button type="button" className="galaxy-btn" disabled={busy} onClick={() => void handleAdvance(604800)}>
              +7d
            </button>
            <button type="button" className="galaxy-btn" disabled={busy} onClick={() => void refreshMeta()}>
              Refresh
            </button>
          </div>
        )}

        {status?.hasCampaign && (
          <div className="galaxy-metrics">
            <span>Active contexts: {status.activeContextCount}</span>
            <span>Catalogues built: {status.cataloguesMaterialized}</span>
            <span>Preset: {status.regionName}</span>
          </div>
        )}
      </section>

      {error && (
        <div className="galaxy-error" role="alert">
          <span>{error}</span>
          <button type="button" className="galaxy-btn" onClick={() => void refreshMeta()}>
            Refresh state
          </button>
        </div>
      )}
      {notice && (
        <div className="galaxy-bar" role="status">
          <span>{notice}</span>
        </div>
      )}

      <div className="galaxy-grid">
        <aside className="galaxy-sidebar" aria-label="Seeded campaign controls">
          <div className="galaxy-card">
            <details
              className="galaxy-details"
              open={setupOpen}
              onToggle={(event) => setSetupOpen((event.currentTarget as HTMLDetailsElement).open)}
            >
              <summary>Seeded Campaign Setup &amp; Saves</summary>
              <div className="galaxy-details-body">
                <form onSubmit={(event) => void handleCreate(event)} className="galaxy-details-body">
                  <div className="galaxy-form-row">
                    <input
                      aria-label="Campaign name"
                      value={displayName}
                      onChange={(e) => setDisplayName(e.target.value)}
                      placeholder="Campaign name"
                      required
                    />
                    <select aria-label="Universe preset" value={presetId} onChange={(e) => setPresetId(e.target.value)}>
                      {(presets.length > 0
                        ? presets
                        : [{ id: 'dev-small', label: 'Dev Small', radiusParsecs: 6, sectorWidthParsecs: 2, densityPerCubicParsec: 0.085 }]
                      ).map((preset) => (
                        <option key={preset.id} value={preset.id}>
                          {preset.label}
                        </option>
                      ))}
                    </select>
                  </div>
                  <div className="galaxy-form-row">
                    <input
                      aria-label="32-character hex seed"
                      value={seedHex}
                      onChange={(e) => setSeedHex(e.target.value)}
                      placeholder="32 hex digits (optional)"
                    />
                    <button type="submit" className="galaxy-btn primary" disabled={busy}>
                      New Seeded Campaign
                    </button>
                  </div>
                </form>

                {status?.hasCampaign && (
                  <div className="galaxy-form-row">
                    <input
                      aria-label="Checkpoint label"
                      value={saveLabel}
                      onChange={(e) => setSaveLabel(e.target.value)}
                      placeholder="Checkpoint label"
                    />
                    <button type="button" className="galaxy-btn" disabled={busy} onClick={() => void handleSave()}>
                      Save
                    </button>
                  </div>
                )}

                {campaigns.length > 0 && (
                  <div>
                    <h3>Stored Seeded Campaigns</h3>
                    <ul className="galaxy-list" style={{ maxHeight: 150 }}>
                      {campaigns.map((item) => (
                        <li key={item.id}>
                          <button
                            type="button"
                            className={`galaxy-list-item ${status?.campaign?.id === item.id ? 'selected' : ''}`}
                            disabled={busy}
                            onClick={() => void handleLoadCampaign(item.id)}
                          >
                            <span>{item.displayName}</span>
                            <span className="badge">seq {item.headSequence}</span>
                          </button>
                        </li>
                      ))}
                    </ul>
                  </div>
                )}
              </div>
            </details>
          </div>

          {status?.hasCampaign && (
            <div className="galaxy-card">
              <h3>
                Visible Systems ({filteredSystems.length}
                {systemFilter !== 'all' ? ` / ${systems.length}` : ''})
              </h3>
              <div className="galaxy-filter-chips" role="group" aria-label="Filter visible systems">
                <button
                  type="button"
                  className={`galaxy-chip ${systemFilter === 'all' ? 'active' : ''}`}
                  onClick={() => setSystemFilter('all')}
                >
                  All ({systems.length})
                </button>
                <button
                  type="button"
                  className={`galaxy-chip ${systemFilter === 'wet' ? 'active' : ''}`}
                  onClick={() => setSystemFilter('wet')}
                >
                  Wet worlds ({wetSystemCount})
                </button>
                <button
                  type="button"
                  className={`galaxy-chip ${systemFilter === 'planets' ? 'active' : ''}`}
                  onClick={() => setSystemFilter('planets')}
                >
                  Has planets ({planetSystemCount})
                </button>
                <button
                  type="button"
                  className={`galaxy-chip ${systemFilter === 'active' ? 'active' : ''}`}
                  onClick={() => setSystemFilter('active')}
                >
                  Active ({activeSystemCount})
                </button>
              </div>
              <ul className="galaxy-list">
                {filteredSystems.map((sys) => {
                  const distanceLy =
                    sys.distanceLightYears ??
                    Math.hypot(sys.xParsecs, sys.yParsecs, sys.zParsecs) * 3.261563777
                  return (
                    <li key={sys.systemId}>
                      <button
                        type="button"
                        className={`galaxy-list-item galaxy-system-row ${selectedSystem?.systemId === sys.systemId ? 'selected' : ''}`}
                        onClick={() => {
                          setSelectedSystem(sys)
                          setSelectedBody(null)
                          setTab('system')
                        }}
                      >
                        <div className="galaxy-system-row-top">
                          <span className="galaxy-system-title">
                            <span>{sys.displayName}</span>
                            {sys.spectralClass && <span className="badge spectral">{sys.spectralClass}</span>}
                            <span className="muted">{distanceLy.toFixed(1)} ly</span>
                          </span>
                          <span className="galaxy-badges">
                            {sys.isActive && <span className="badge active-sim">active</span>}
                            <span className={`badge ${sys.knowledgeLevel === 'omniscient' ? 'omni' : ''}`}>
                              {sys.knowledgeLevel}
                            </span>
                          </span>
                        </div>
                        <div className="galaxy-system-row-meta">
                          <span className="muted">{formatSystemGlance(sys)}</span>
                          <span className="galaxy-badges">
                            {(sys.wetWorldCount ?? 0) > 0 && (
                              <span className="badge wet">{sys.wetWorldCount} wet</span>
                            )}
                            {(sys.rockyWorldCount ?? 0) > 0 && (
                              <span className="badge rocky">{sys.rockyWorldCount} rocky</span>
                            )}
                            {(sys.frozenWorldCount ?? 0) > 0 && (
                              <span className="badge frozen">{sys.frozenWorldCount} frozen</span>
                            )}
                            {(sys.giantWorldCount ?? 0) > 0 && (
                              <span className="badge giant">{sys.giantWorldCount} giant</span>
                            )}
                          </span>
                        </div>
                      </button>
                    </li>
                  )
                })}
                {filteredSystems.length === 0 && (
                  <li className="muted" style={{ padding: '0.5rem 0.25rem' }}>
                    No systems in the loaded page match this filter.
                  </li>
                )}
              </ul>
              {nextCursor && (
                <button
                  type="button"
                  className="galaxy-btn"
                  style={{ marginTop: '0.4rem', width: '100%' }}
                  onClick={() => void loadGalaxy(nextCursor, true, status.generationRadiusParsecs)}
                >
                  Load more systems
                </button>
              )}
            </div>
          )}
        </aside>

        <main className="galaxy-main">
          {!status?.hasCampaign && (
            <div className="galaxy-card">
              <h2>Welcome to Galaxy Lab</h2>
              <p className="muted">
                Create a seeded universe campaign or load an existing seeded campaign on the left to browse star
                systems in 3D galactic space, toggle Minimal Civilization vs. Developer Omniscient visibility, and
                inspect generated systems and planets in the existing 2D (PixiJS) and 3D (Babylon.js) workspaces.
              </p>
            </div>
          )}

          {status?.hasCampaign && tab === 'galaxy' && (
            <div className="galaxy-card">
              <h2>Galaxy Region Overview</h2>
              <GalaxyMapCanvas
                systems={filteredSystems}
                selectedSystemId={selectedSystem?.systemId ?? null}
                radiusParsecs={status.generationRadiusParsecs ?? 20}
                onSelect={(sys) => {
                  setSelectedSystem(sys)
                  setSelectedBody(null)
                  setTab('system')
                }}
              />
            </div>
          )}

          {status?.hasCampaign && tab === 'system' && selectedSystem && (
            <div className="galaxy-card">
              <div className="galaxy-map-toolbar">
                <div>
                  <h2>
                    {definition?.displayName ?? selectedSystem.displayName}{' '}
                    {definition?.spectralClass ? `· ${definition.spectralClass}` : ''}
                  </h2>
                  {definition && (
                    <span className="muted">
                      {definition.stellarMassSolar?.toFixed(2)} M☉ · {definition.stellarLuminositySolar?.toFixed(2)} L☉
                      · {definition.stellarTemperatureK?.toFixed(0)} K · {definition.stellarAgeGyr?.toFixed(2)} Gyr ·
                      View: {definition.knowledgeLevel}
                    </span>
                  )}
                </div>
                <div className="galaxy-form-row">
                  <div className="segmented" role="group" aria-label="System map renderer">
                    <button
                      type="button"
                      className={systemView === '2d' ? 'active' : ''}
                      onClick={() => setSystemView('2d')}
                    >
                      2D PixiJS
                    </button>
                    <button
                      type="button"
                      className={systemView === '3d' ? 'active' : ''}
                      onClick={() => setSystemView('3d')}
                    >
                      3D Babylon
                    </button>
                  </div>
                  {!definition?.isActive && (
                    <button
                      type="button"
                      className="galaxy-btn primary"
                      disabled={busy}
                      onClick={() => void handleActivate(selectedSystem)}
                    >
                      Activate on clock
                    </button>
                  )}
                  <button
                    type="button"
                    className="galaxy-btn"
                    disabled={busy}
                    onClick={() => void handleSurveySystem(selectedSystem)}
                  >
                    Survey for {observerId}
                  </button>
                </div>
              </div>

              {snapshot && (
                <div className="galaxy-viewport">
                  <MapBoundary key={systemView}>
                    <Suspense fallback={<p className="muted">Loading {systemView.toUpperCase()} system map…</p>}>
                      <SystemRenderer
                        courses={[]}
                        objects={systemObjects}
                        elapsedTicks={snapshot.atTicks}
                        advancing={false}
                        selectedId={selectedObjectId}
                        references={true}
                        onSelect={setSelectedObjectId}
                      />
                    </Suspense>
                  </MapBoundary>
                </div>
              )}

              {definition && (
                <div>
                  <h3>Bodies ({definition.bodies.length})</h3>
                  <ul className="galaxy-list" style={{ maxHeight: 240 }}>
                    {definition.bodies.map((body) => (
                      <li key={body.localId}>
                        <button
                          type="button"
                          className={`galaxy-list-item ${selectedObjectId === body.localId ? 'selected' : ''}`}
                          onClick={() => {
                            setSelectedObjectId(body.localId)
                            if (body.kind.toLowerCase() !== 'star') {
                              setSelectedBody(body)
                              setTab('planet')
                            }
                          }}
                        >
                          <span>
                            {body.name} · <span className="muted">{body.environmentClass ?? body.kind}</span>
                          </span>
                          <span className="galaxy-badges">
                            <span className="badge">{body.radiusKm.toFixed(0)} km</span>
                            {body.massEarth != null && <span className="badge">{body.massEarth.toFixed(2)} M⊕</span>}
                            {body.kind.toLowerCase() !== 'star' && <span className="badge">Inspect →</span>}
                          </span>
                        </button>
                      </li>
                    ))}
                  </ul>
                </div>
              )}
            </div>
          )}

          {status?.hasCampaign && tab === 'planet' && selectedSystem && selectedBody && (
            <ScopedPlanetPanel
              system={selectedSystem}
              body={selectedBody}
              instanceId={status.instanceId}
              mode={mode}
              observerId={observerId}
              onBackToSystem={() => setTab('system')}
            />
          )}
        </main>
      </div>
    </div>
  )
}
