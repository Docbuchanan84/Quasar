import { useEffect, useMemo, useState } from 'react'
import {
  universeApi,
  type GalaxySystemSummary,
  type ScopedBodyDefinition,
  type UniverseMode,
  type UniverseStatus,
  type VesselClassOption,
} from '../galaxy-lab/universeApi.ts'
import type { CampaignFamily } from '../map-multiscale/types.ts'

const DEFAULT_VESSEL_CLASSES: readonly VesselClassOption[] = [
  {
    id: 'pathfinder',
    label: 'Pathfinder (Fusion Torch)',
    summary: '300 kN exploration torch · 1,000 km/s exhaust · 20,000 kg reaction mass',
  },
  {
    id: 'sundiver',
    label: 'Sundiver (Solar Sail)',
    summary: '12,000 m² reflective sail · propellantless sunlight thrust & flybys',
  },
  {
    id: 'surveyor',
    label: 'Surveyor (Fission-Electric)',
    summary: '10 MW fission-electric drive · 40 km/s exhaust · 6,000 kg argon',
  },
]

export type DeveloperToolsViewProps = {
  readonly family: CampaignFamily | null
  readonly seededStatus: UniverseStatus | null
  readonly seededSystems: readonly GalaxySystemSummary[]
  readonly observerMode: UniverseMode
  readonly observerId: string
  readonly busy: boolean
  readonly canRefuelSelected: boolean
  readonly selectedShipLabel: string | null
  readonly onObserverModeChange: (mode: UniverseMode) => void
  readonly onActivateSystem: (sys: GalaxySystemSummary) => void
  readonly onDeactivateSystem: (systemId: string) => void
  readonly onRecordSurvey: (sys: GalaxySystemSummary, level: 'detected' | 'visited' | 'surveyed') => void
  readonly onSpawnVessel: (params: {
    system: GalaxySystemSummary
    vesselClass: string
    anchorBodyId?: string
    displayName?: string
    jumpToMap: boolean
  }) => void
  readonly onRefuelSelected: () => void
  readonly onBack: () => void
}

export default function DeveloperToolsView({
  family,
  seededStatus,
  seededSystems,
  observerMode,
  observerId,
  busy,
  canRefuelSelected,
  selectedShipLabel,
  onObserverModeChange,
  onActivateSystem,
  onDeactivateSystem,
  onRecordSurvey,
  onSpawnVessel,
  onRefuelSelected,
  onBack,
}: DeveloperToolsViewProps) {
  const [vesselClasses, setVesselClasses] = useState<readonly VesselClassOption[]>(DEFAULT_VESSEL_CLASSES)
  const [selectedSystemId, setSelectedSystemId] = useState<string>('authored/sol')
  const [vesselClass, setVesselClass] = useState<string>('pathfinder')
  const [anchorBodyId, setAnchorBodyId] = useState<string>('')
  const [customName, setCustomName] = useState<string>('')
  const [anchorBodies, setAnchorBodies] = useState<readonly ScopedBodyDefinition[]>([])
  const [loadingBodies, setLoadingBodies] = useState(false)

  useEffect(() => {
    const controller = new AbortController()
    void universeApi.getVesselClasses(controller.signal).then(
      (list) => {
        if (!controller.signal.aborted && list.length > 0) setVesselClasses(list)
      },
      () => {
        // Keep built-in defaults if offline
      },
    )
    return () => controller.abort()
  }, [])

  const sortedSystems = useMemo(() => {
    return [...seededSystems].sort((a, b) => {
      if (a.systemId === 'authored/sol' && b.systemId !== 'authored/sol') return -1
      if (b.systemId === 'authored/sol' && a.systemId !== 'authored/sol') return 1
      if (a.isActive !== b.isActive) return a.isActive ? -1 : 1
      return (a.distanceLightYears ?? 0) - (b.distanceLightYears ?? 0)
    })
  }, [seededSystems])

  const effectiveSystem = useMemo(() => {
    return (
      sortedSystems.find((s) => s.systemId === selectedSystemId) ??
      sortedSystems[0] ??
      null
    )
  }, [sortedSystems, selectedSystemId])

  const effectiveSystemId = effectiveSystem?.systemId ?? ''
  const effectiveSectorX = effectiveSystem?.sectorX ?? 0
  const effectiveSectorY = effectiveSystem?.sectorY ?? 0
  const effectiveSectorZ = effectiveSystem?.sectorZ ?? 0
  const seededHasCampaign = Boolean(seededStatus?.hasCampaign)

  useEffect(() => {
    if (!seededHasCampaign || !effectiveSystemId) return
    const controller = new AbortController()
    queueMicrotask(() => {
      if (!controller.signal.aborted) {
        setLoadingBodies(true)
        setAnchorBodyId('')
      }
    })
    void universeApi
      .getSystemDefinition(
        {
          systemId: effectiveSystemId,
          sectorX: effectiveSectorX,
          sectorY: effectiveSectorY,
          sectorZ: effectiveSectorZ,
        },
        observerMode,
        observerId,
        controller.signal,
      )
      .then(
        (def) => {
          if (controller.signal.aborted) return
          const ordered = [...def.bodies].sort((a, b) => {
            const rank = (k: string) =>
              k.toLowerCase() === 'planet' ? 0 : k.toLowerCase() === 'moon' ? 1 : k.toLowerCase() === 'star' ? 2 : 3
            const diff = rank(a.kind) - rank(b.kind)
            return diff !== 0 ? diff : a.name.localeCompare(b.name)
          })
          setAnchorBodies(ordered)
          setLoadingBodies(false)
        },
        () => {
          if (!controller.signal.aborted) {
            setAnchorBodies([])
            setLoadingBodies(false)
          }
        },
      )
    return () => controller.abort()
  }, [
    seededHasCampaign,
    effectiveSystemId,
    effectiveSectorX,
    effectiveSectorY,
    effectiveSectorZ,
    observerMode,
    observerId,
  ])

  const selectedClassInfo = vesselClasses.find((c) => c.id === vesselClass) ?? vesselClasses[0]
  const seededRunning = Boolean(seededStatus?.running)
  const spawnDisabled = busy || !seededHasCampaign || !effectiveSystem || seededRunning

  return (
    <div className="shell-page">
      <div className="shell-card">
        <div className="shell-row">
          <div>
            <span className="shell-badge dev">Developer Tools · Separated from Player Operations</span>
            <h2 style={{ margin: '0.35rem 0 0', fontSize: '1.2rem' }}>Diagnostics, Visibility &amp; Test Controls</h2>
          </div>
          <button type="button" className="shell-btn" onClick={onBack}>
            ← Return
          </button>
        </div>
        <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
          Switching observer authority immediately aborts pending requests and purges client caches so omniscient
          data never leaks into civilization views.
        </p>
      </div>

      {/* Graph Studio V1 (Standalone Content Authoring) */}
      <div className="shell-card">
        <div className="shell-row">
          <div>
            <h3 style={{ margin: 0 }}>Quasar Graph Studio V1</h3>
            <p className="muted" style={{ margin: '0.25rem 0 0', fontSize: '0.82rem' }}>
              Standalone 3D/2D multilayer graph authoring environment for editing schemas, progression layers,
              shortcut references, and submitting technology packs. Runs isolated from live campaign saves.
            </p>
          </div>
          <a className="shell-btn primary" href="/graph-studio/" style={{ textDecoration: 'none' }}>
            Open Graph Studio →
          </a>
        </div>
      </div>

      {/* Spawn Test Vessel (Seeded Universe) */}
      <div className="shell-card">
        <h3 style={{ margin: 0 }}>Spawn Test Vessel</h3>
        {seededStatus?.hasCampaign ? (
          <>
            <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
              Instance a fully flyable Pathfinder, Sundiver, or Surveyor into any star system in your active Seeded
              save. Dormant systems activate automatically at the current campaign clock and become visible so you can
              plot courses, view flight paths, and run maneuvers immediately.
            </p>
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(210px, 1fr))', gap: '0.6rem' }}>
              <label style={{ display: 'flex', flexDirection: 'column', gap: '0.25rem', fontSize: '0.82rem' }}>
                <span>Star System</span>
                <select
                  className="shell-input"
                  value={effectiveSystemId}
                  disabled={busy || sortedSystems.length === 0}
                  onChange={(e) => setSelectedSystemId(e.target.value)}
                >
                  {sortedSystems.slice(0, 200).map((sys) => (
                    <option key={sys.systemId} value={sys.systemId}>
                      {sys.displayName}
                      {sys.isActive ? ' (Active)' : ''}
                      {sys.distanceLightYears != null && sys.distanceLightYears > 0
                        ? ` · ${sys.distanceLightYears.toFixed(1)} ly`
                        : ''}
                    </option>
                  ))}
                </select>
              </label>

              <label style={{ display: 'flex', flexDirection: 'column', gap: '0.25rem', fontSize: '0.82rem' }}>
                <span>Anchor Body</span>
                <select
                  className="shell-input"
                  value={anchorBodyId}
                  disabled={busy || loadingBodies || !effectiveSystem}
                  onChange={(e) => setAnchorBodyId(e.target.value)}
                >
                  <option value="">
                    {loadingBodies ? 'Loading bodies…' : 'Auto (Earth / first planet / primary star)'}
                  </option>
                  {anchorBodies.map((body) => (
                    <option key={body.localId} value={body.localId}>
                      {body.name} ({body.kind})
                    </option>
                  ))}
                </select>
              </label>

              <label style={{ display: 'flex', flexDirection: 'column', gap: '0.25rem', fontSize: '0.82rem' }}>
                <span>Vessel Class</span>
                <select
                  className="shell-input"
                  value={vesselClass}
                  disabled={busy}
                  onChange={(e) => setVesselClass(e.target.value)}
                >
                  {vesselClasses.map((vc) => (
                    <option key={vc.id} value={vc.id}>
                      {vc.label}
                    </option>
                  ))}
                </select>
              </label>

              <label style={{ display: 'flex', flexDirection: 'column', gap: '0.25rem', fontSize: '0.82rem' }}>
                <span>Vessel Name (optional)</span>
                <input
                  className="shell-input"
                  type="text"
                  maxLength={48}
                  value={customName}
                  disabled={busy}
                  placeholder="Default class name"
                  onChange={(e) => setCustomName(e.target.value)}
                />
              </label>
            </div>

            {selectedClassInfo && (
              <p className="muted" style={{ margin: 0, fontSize: '0.78rem' }}>
                <strong>{selectedClassInfo.label}:</strong> {selectedClassInfo.summary}
              </p>
            )}

            <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.5rem', alignItems: 'center' }}>
              <button
                type="button"
                className="shell-btn primary"
                disabled={spawnDisabled}
                onClick={() => {
                  if (!effectiveSystem) return
                  onSpawnVessel({
                    system: effectiveSystem,
                    vesselClass,
                    anchorBodyId: anchorBodyId || undefined,
                    displayName: customName.trim() || undefined,
                    jumpToMap: true,
                  })
                  setCustomName('')
                }}
              >
                Spawn &amp; Fly on Map
              </button>
              <button
                type="button"
                className="shell-btn"
                disabled={spawnDisabled}
                onClick={() => {
                  if (!effectiveSystem) return
                  onSpawnVessel({
                    system: effectiveSystem,
                    vesselClass,
                    anchorBodyId: anchorBodyId || undefined,
                    displayName: customName.trim() || undefined,
                    jumpToMap: false,
                  })
                  setCustomName('')
                }}
              >
                Spawn in System
              </button>
              {seededRunning && (
                <span className="muted" style={{ fontSize: '0.78rem' }}>
                  Stop the campaign clock before spawning vessels.
                </span>
              )}
              {observerMode === 'civilization' && sortedSystems.length <= 1 && (
                <span className="muted" style={{ fontSize: '0.78rem' }}>
                  Tip: Switch to Developer Omniscient below to pick any generated star system in the region.
                </span>
              )}
            </div>
          </>
        ) : (
          <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
            Create or load a Seeded Universe campaign from the Main Menu to spawn test vessels into any system.
          </p>
        )}
      </div>

      {/* Seeded Universe Diagnostics & Observer Mode */}
      <div className="shell-card">
        <h3 style={{ margin: 0 }}>Seeded Universe Diagnostics &amp; Observer Mode</h3>
        {seededStatus?.hasCampaign ? (
          <>
            <div className="shell-row">
              <div className="ms-segmented" role="group" aria-label="Observer knowledge mode">
                <button
                  type="button"
                  className={observerMode === 'civilization' ? 'active' : ''}
                  onClick={() => onObserverModeChange('civilization')}
                >
                  Minimal Civilization ({observerId})
                </button>
                <button
                  type="button"
                  className={observerMode === 'omniscient' ? 'active' : ''}
                  disabled={!seededStatus.allowDeveloperOmniscient}
                  onClick={() => onObserverModeChange('omniscient')}
                >
                  Developer Omniscient
                </button>
              </div>
              <span className="muted" style={{ fontSize: '0.8rem' }}>
                Seed: <code>{seededStatus.seedHex}</code> · Preset: <code>{seededStatus.regionName}</code>
              </span>
            </div>

            <dl className="inspector-facts">
              <div>
                <dt>Active Contexts</dt>
                <dd>{seededStatus.activeContextCount}</dd>
              </div>
              <div>
                <dt>Loaded Contexts</dt>
                <dd>{seededStatus.loadedContextCount}</dd>
              </div>
              <div>
                <dt>Catalogues Built</dt>
                <dd>{seededStatus.cataloguesMaterialized}</dd>
              </div>
              <div>
                <dt>Cached Catalogues</dt>
                <dd>{seededStatus.cachedCatalogueCount}</dd>
              </div>
            </dl>

            <h4 style={{ margin: '0.35rem 0 0', fontSize: '0.88rem' }}>
              System Context &amp; Survey Overrides (Showing up to 25 loaded systems)
            </h4>
            <table className="shell-table">
              <thead>
                <tr>
                  <th>System</th>
                  <th>Visibility</th>
                  <th>Sim Context</th>
                  <th>Developer Actions</th>
                </tr>
              </thead>
              <tbody>
                {sortedSystems.slice(0, 25).map((sys) => (
                  <tr key={sys.systemId}>
                    <td>{sys.displayName}</td>
                    <td>{sys.knowledgeLevel}</td>
                    <td>{sys.isActive ? 'Active' : 'Dormant'}</td>
                    <td>
                      <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.3rem' }}>
                        {!sys.isActive ? (
                          <button
                            type="button"
                            className="nav-tree-focus"
                            disabled={busy || seededRunning}
                            onClick={() => onActivateSystem(sys)}
                          >
                            Activate + Pathfinder
                          </button>
                        ) : (
                          <button
                            type="button"
                            className="nav-tree-focus"
                            disabled={busy || seededRunning}
                            onClick={() => onDeactivateSystem(sys.systemId)}
                          >
                            Deactivate
                          </button>
                        )}
                        <button
                          type="button"
                          className="nav-tree-focus"
                          disabled={busy}
                          onClick={() => onRecordSurvey(sys, 'detected')}
                        >
                          Detect
                        </button>
                        <button
                          type="button"
                          className="nav-tree-focus"
                          disabled={busy}
                          onClick={() => onRecordSurvey(sys, 'visited')}
                        >
                          Visit
                        </button>
                        <button
                          type="button"
                          className="nav-tree-focus"
                          disabled={busy}
                          onClick={() => onRecordSurvey(sys, 'surveyed')}
                        >
                          Survey
                        </button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </>
        ) : (
          <p className="muted" style={{ margin: 0 }}>
            No seeded universe campaign is currently loaded on the host. Create or load a seeded campaign from the
            Main Menu to inspect galaxy generation diagnostics.
          </p>
        )}
      </div>

      {/* Propellant Testing Controls (Seeded & Legacy) */}
      <div className="shell-card">
        <h3 style={{ margin: 0 }}>Propellant Testing Controls</h3>
        {family ? (
          <div className="shell-row">
            <span className="muted" style={{ fontSize: '0.82rem' }}>
              Refill the selected ship&apos;s installed propellant tank while the clock is paused
              {selectedShipLabel ? ` (${selectedShipLabel})` : ''}.
            </span>
            <button
              type="button"
              className="shell-btn"
              disabled={busy || !canRefuelSelected}
              onClick={onRefuelSelected}
            >
              Debug Refill Selected Ship
            </button>
          </div>
        ) : (
          <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
            Open a campaign and select a spacecraft to use propellant testing commands.
          </p>
        )}
      </div>
    </div>
  )
}
