import { useEffect, useMemo, useState } from 'react'
import { formatNumber } from './planetary'
import type { UniverseMode } from '../galaxy-lab/universeApi'
import {
  shellApi,
  type BodyFacilitiesView,
  type EconomyCatalogView,
  type FacilityView,
  type ScopedPlanetaryEntityView,
} from '../shell/shellApi'

type FacilityTab = 'overview' | 'inventory' | 'production' | 'construction'

export default function FacilityIndustryPanel({
  systemId,
  sectorHint,
  bodyId,
  bodyName,
  isOrbitalStation = false,
  instanceId,
  revision,
  atTicks,
  running,
  mode,
  observerId,
  entities = [],
  selectedEntityId = '',
  onRevisionBump,
  onOpenOrders,
}: {
  readonly systemId: string
  readonly sectorHint: { readonly x: number; readonly y: number; readonly z: number }
  readonly bodyId: string
  readonly bodyName: string
  readonly isOrbitalStation?: boolean
  readonly instanceId: string
  readonly revision: number
  readonly atTicks?: string
  readonly running: boolean
  readonly mode: UniverseMode
  readonly observerId: string
  readonly entities?: readonly ScopedPlanetaryEntityView[]
  readonly selectedEntityId?: string
  readonly onRevisionBump?: (nextRevision: number) => void
  readonly onOpenOrders?: (facilityId?: string, label?: string) => void
}) {
  const [catalog, setCatalog] = useState<EconomyCatalogView | null>(null)
  const [bodyFacilities, setBodyFacilities] = useState<BodyFacilitiesView | null>(null)
  const [selectedFacilityId, setSelectedFacilityId] = useState('')
  const [activeTab, setActiveTab] = useState<FacilityTab>('overview')
  const [recipeId, setRecipeId] = useState('reduce-ilmenite-titanium')
  const [priority, setPriority] = useState('5')
  const [orderMode, setOrderMode] = useState<'Continuous' | 'FixedBatches'>('Continuous')
  const [targetBatches, setTargetBatches] = useState('5')
  const [moduleBlueprintId, setModuleBlueprintId] = useState('ore-smelter-line')
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    void shellApi
      .getEconomyCatalog(controller.signal)
      .then((c) => {
        if (!controller.signal.aborted) setCatalog(c)
      })
      .catch(() => {})
    return () => controller.abort()
  }, [])

  useEffect(() => {
    if (!instanceId) return
    const controller = new AbortController()
    void shellApi
      .getBodyFacilities(mode, observerId, systemId, bodyId, sectorHint, controller.signal)
      .then((res) => {
        if (!controller.signal.aborted) setBodyFacilities(res)
      })
      .catch(() => {
        if (!controller.signal.aborted) setBodyFacilities(null)
      })
    return () => controller.abort()
  }, [mode, observerId, systemId, sectorHint, bodyId, instanceId, revision, atTicks])

  const facilities = useMemo(() => bodyFacilities?.facilities ?? [], [bodyFacilities?.facilities])
  const placedFacilityEntities = useMemo(
    () => entities.filter((e) => e.kind === 'surfaceFacility' || e.kind === 'subterraneanFacility'),
    [entities],
  )
  const uninitializedEntities = useMemo(
    () => placedFacilityEntities.filter((e) => !facilities.some((f) => f.facilityId === e.id)),
    [placedFacilityEntities, facilities],
  )

  const activeFacility: FacilityView | null = useMemo(() => {
    if (selectedEntityId) {
      const matchSelected = facilities.find((f) => f.facilityId === selectedEntityId)
      if (matchSelected) return matchSelected
    }
    if (selectedFacilityId) {
      const matchChosen = facilities.find((f) => f.facilityId === selectedFacilityId)
      if (matchChosen) return matchChosen
    }
    return facilities[0] ?? null
  }, [facilities, selectedEntityId, selectedFacilityId])

  async function handleInitialize(entityId?: string) {
    setBusy(true)
    setError(null)
    setMessage(null)
    try {
      const res = await shellApi.initializeFacility(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        entityId: entityId ?? null,
        starterModuleBlueprints: isOrbitalStation
          ? ['solar-power-array', 'bulk-storage-yard', 'parts-fabricator-line']
          : ['solar-power-array', 'bulk-storage-yard'],
        seedWorkforceCapacity: 24,
        startOperational: true,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      setBodyFacilities(res.bodyFacilities)
      if (res.facility) setSelectedFacilityId(res.facility.facilityId)
      onRevisionBump?.(res.revision)
      setMessage(`Initialized industrial complex '${res.facility?.name ?? bodyName}'.`)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to initialize facility.')
    } finally {
      setBusy(false)
    }
  }

  async function handleAddOrder() {
    if (!activeFacility) return
    setBusy(true)
    setError(null)
    setMessage(null)
    try {
      const res = await shellApi.setFacilityOrder(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        facilityId: activeFacility.facilityId,
        recipeId,
        priority: Number(priority) || 5,
        orderMode,
        targetBatches: orderMode === 'FixedBatches' ? Number(targetBatches) || 1 : null,
        enabled: true,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      setBodyFacilities(res.bodyFacilities)
      onRevisionBump?.(res.revision)
      setMessage(`Queued production order '${recipeId}'.`)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to queue production order.')
    } finally {
      setBusy(false)
    }
  }

  async function handleRemoveOrder(orderId: string) {
    if (!activeFacility) return
    setBusy(true)
    setError(null)
    try {
      const res = await shellApi.removeFacilityOrder(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        facilityId: activeFacility.facilityId,
        orderId,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      setBodyFacilities(res.bodyFacilities)
      onRevisionBump?.(res.revision)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to remove order.')
    } finally {
      setBusy(false)
    }
  }

  async function handleQueueModule() {
    if (!activeFacility) return
    setBusy(true)
    setError(null)
    setMessage(null)
    try {
      const res = await shellApi.queueFacilityModule(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        facilityId: activeFacility.facilityId,
        blueprintId: moduleBlueprintId,
        scale: 1,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      setBodyFacilities(res.bodyFacilities)
      onRevisionBump?.(res.revision)
      setMessage(`Queued construction project for '${moduleBlueprintId}'. Deliver required BOM materials to local inventory.`)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to queue module construction.')
    } finally {
      setBusy(false)
    }
  }

  const allowedBlueprints = useMemo(() => {
    if (!catalog || !activeFacility) return catalog?.moduleBlueprints ?? []
    return catalog.moduleBlueprints.filter((b) =>
      b.allowedEnvironments.some((e) => e.toLowerCase() === activeFacility.environmentKind.toLowerCase()),
    )
  }, [catalog, activeFacility])

  return (
    <details className="shell-card" open data-testid="facility-industry-panel" style={{ marginTop: '0.65rem' }}>
      <summary style={{ cursor: 'pointer', fontWeight: 600 }}>
        Industrial Facilities &amp; Production · {bodyName} ({facilities.length})
      </summary>

      <div style={{ display: 'flex', flexDirection: 'column', gap: '0.6rem', marginTop: '0.5rem' }}>
        {onOpenOrders && activeFacility && (
          <div style={{ display: 'flex', justifyContent: 'flex-end' }}>
            <button
              type="button"
              className="shell-btn primary"
              style={{ fontSize: '0.78rem' }}
              onClick={() => onOpenOrders(activeFacility.facilityId, activeFacility.name)}
            >
              Manage {activeFacility.name} in Ops →
            </button>
          </div>
        )}
        {isOrbitalStation && facilities.length === 0 && (
          <div style={{ display: 'flex', alignItems: 'center', gap: '0.5rem', flexWrap: 'wrap' }}>
            <span className="muted" style={{ fontSize: '0.82rem' }}>
              Commission this orbital station as a composable industrial complex (power, storage, fabrication):
            </span>
            <button type="button" className="shell-btn" disabled={busy || running} onClick={() => void handleInitialize()}>
              Commission Orbital Complex
            </button>
          </div>
        )}

        {!isOrbitalStation && uninitializedEntities.length > 0 && (
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.35rem', alignItems: 'center' }}>
            <span className="muted" style={{ fontSize: '0.8rem' }}>Activate industry on placed facility:</span>
            {uninitializedEntities.map((ent) => (
              <button
                key={ent.id}
                type="button"
                className="shell-btn"
                disabled={busy || running}
                onClick={() => void handleInitialize(ent.id)}
              >
                + Initialize {ent.label || ent.id}
              </button>
            ))}
          </div>
        )}

        {!isOrbitalStation && facilities.length === 0 && uninitializedEntities.length === 0 && (
          <p className="muted" style={{ margin: 0, fontSize: '0.8rem' }}>
            Place a Surface Facility or Subterranean Facility above, then initialize it here to manage inventories, recipes, and construction.
          </p>
        )}

        {message && <p style={{ margin: 0, fontSize: '0.8rem', color: '#7ee0b8' }}>{message}</p>}
        {error && <div className="shell-error" role="alert">{error}</div>}

        {activeFacility && (
          <>
            {facilities.length > 1 && (
              <label style={{ display: 'flex', alignItems: 'center', gap: '0.4rem', fontSize: '0.82rem' }}>
                Active Facility
                <select value={activeFacility.facilityId} onChange={(e) => setSelectedFacilityId(e.target.value)}>
                  {facilities.map((f) => (
                    <option key={f.facilityId} value={f.facilityId}>
                      {f.name} ({f.environmentKind})
                    </option>
                  ))}
                </select>
              </label>
            )}

            <div className="ms-segmented" role="tablist" aria-label="Facility sections">
              {(['overview', 'inventory', 'production', 'construction'] as const).map((tab) => (
                <button
                  key={tab}
                  type="button"
                  role="tab"
                  aria-selected={activeTab === tab}
                  className={activeTab === tab ? 'active' : ''}
                  onClick={() => setActiveTab(tab)}
                >
                  {tab === 'overview'
                    ? 'Overview'
                    : tab === 'inventory'
                      ? `Inventory (${activeFacility.stocks.length})`
                      : tab === 'production'
                        ? `Production (${activeFacility.orders.length})`
                        : `Build (${activeFacility.constructionQueue.length})`}
                </button>
              ))}
            </div>

            {activeTab === 'overview' && (
              <dl className="inspector-facts" style={{ margin: 0 }}>
                <div>
                  <dt>Status</dt>
                  <dd>{activeFacility.operationalState} · {activeFacility.environmentKind}</dd>
                </div>
                <div>
                  <dt>Throughput</dt>
                  <dd>{Math.round(activeFacility.overallThroughputFactor * 100)}%</dd>
                </div>
                <div>
                  <dt>Power Balance</dt>
                  <dd>{formatNumber(activeFacility.powerDemandedKw, 0)} / {formatNumber(activeFacility.powerGeneratedKw, 0)} kW</dd>
                </div>
                <div>
                  <dt>Workforce</dt>
                  <dd>{formatNumber(activeFacility.laborUsed, 1)} / {formatNumber(activeFacility.laborAvailable, 0)} crew</dd>
                </div>
                <div>
                  <dt>Bottleneck</dt>
                  <dd>{activeFacility.primaryBottleneck === 'None' ? 'None (nominal)' : activeFacility.primaryBottleneck}</dd>
                </div>
                <div>
                  <dt>Modules</dt>
                  <dd>{activeFacility.modules.filter((m) => m.state.toLowerCase() === 'operational').length} operational / {activeFacility.modules.length} total</dd>
                </div>
              </dl>
            )}

            {activeTab === 'inventory' && (
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem', fontSize: '0.8rem' }}>
                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: '0.35rem' }}>
                  {activeFacility.storagePools.map((pool) => {
                    const pct = pool.maxMassKg > 0 ? Math.min(100, (pool.usedMassKg / pool.maxMassKg) * 100) : 0
                    return (
                      <div key={pool.form} style={{ padding: '0.35rem 0.5rem', borderRadius: 4, border: '1px solid #21384d', background: 'rgba(15, 29, 41, 0.7)' }}>
                        <div style={{ fontWeight: 600 }}>{pool.form}</div>
                        <div className="muted">
                          {formatNumber(pool.usedMassKg, 0)} / {formatNumber(pool.maxMassKg, 0)} kg ({pct.toFixed(0)}%)
                        </div>
                        <div className="muted">
                          {formatNumber(pool.usedVolumeM3, 1)} / {formatNumber(pool.maxVolumeM3, 0)} m³
                        </div>
                      </div>
                    )
                  })}
                </div>
                {activeFacility.stocks.length === 0 ? (
                  <p className="muted" style={{ margin: 0 }}>Inventory is empty.</p>
                ) : (
                  <table className="shell-table">
                    <thead>
                      <tr>
                        <th>Commodity</th>
                        <th>Stored</th>
                        <th>Available</th>
                        <th>Reserved</th>
                      </tr>
                    </thead>
                    <tbody>
                      {activeFacility.stocks.map((s) => (
                        <tr key={s.commodityId}>
                          <td>{s.commodityId}</td>
                          <td>{formatNumber(s.storedKg, 1)} kg</td>
                          <td>{formatNumber(s.availableKg, 1)} kg</td>
                          <td>{formatNumber(s.reservedKg, 1)} kg</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                )}
              </div>
            )}

            {activeTab === 'production' && (
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem', fontSize: '0.8rem' }}>
                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: '0.4rem' }}>
                  <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
                    Recipe
                    <select value={recipeId} onChange={(e) => setRecipeId(e.target.value)}>
                      {(catalog?.recipes ?? []).map((r) => (
                        <option key={r.recipeId} value={r.recipeId}>{r.name}</option>
                      ))}
                    </select>
                  </label>
                  <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
                    Priority (1–9)
                    <input type="number" min={1} max={9} value={priority} onChange={(e) => setPriority(e.target.value)} />
                  </label>
                  <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
                    Mode
                    <select value={orderMode} onChange={(e) => setOrderMode(e.target.value as 'Continuous' | 'FixedBatches')}>
                      <option value="Continuous">Continuous</option>
                      <option value="FixedBatches">Fixed batches</option>
                    </select>
                  </label>
                  {orderMode === 'FixedBatches' && (
                    <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
                      Batches
                      <input type="number" min={1} value={targetBatches} onChange={(e) => setTargetBatches(e.target.value)} />
                    </label>
                  )}
                  <div style={{ display: 'flex', alignItems: 'flex-end' }}>
                    <button type="button" className="shell-btn" disabled={busy || running} onClick={() => void handleAddOrder()}>
                      + Add Order
                    </button>
                  </div>
                </div>

                {activeFacility.evaluatedOrders.length === 0 ? (
                  <p className="muted" style={{ margin: 0 }}>No active production orders.</p>
                ) : (
                  activeFacility.evaluatedOrders.map((eo) => (
                    <div
                      key={eo.orderId}
                      style={{
                        display: 'flex',
                        justifyContent: 'space-between',
                        alignItems: 'center',
                        gap: '0.5rem',
                        padding: '0.35rem 0.5rem',
                        borderRadius: 4,
                        border: '1px solid #21384d',
                        background: 'rgba(15, 29, 41, 0.72)',
                      }}
                    >
                      <div>
                        <strong>{eo.recipeId}</strong> · {Math.round(eo.utilization * 100)}% ({formatNumber(eo.batchesPerHour, 2)}/hr)
                        <div className="muted">{eo.statusMessage}</div>
                      </div>
                      <button type="button" className="shell-btn" disabled={busy || running} onClick={() => void handleRemoveOrder(eo.orderId)}>
                        Remove
                      </button>
                    </div>
                  ))
                )}
              </div>
            )}

            {activeTab === 'construction' && (
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem', fontSize: '0.8rem' }}>
                <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.4rem', alignItems: 'flex-end' }}>
                  <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem', flex: '1 1 200px' }}>
                    Queue Module Expansion
                    <select value={moduleBlueprintId} onChange={(e) => setModuleBlueprintId(e.target.value)}>
                      {allowedBlueprints.map((bp) => (
                        <option key={bp.blueprintId} value={bp.blueprintId}>
                          {bp.name} ({bp.constructionWorkHours} wh)
                        </option>
                      ))}
                    </select>
                  </label>
                  <button type="button" className="shell-btn" disabled={busy || running} onClick={() => void handleQueueModule()}>
                    Queue Construction
                  </button>
                </div>

                {activeFacility.activeConstruction && (
                  <div style={{ padding: '0.4rem 0.55rem', borderRadius: 4, border: '1px solid #2a4860', background: 'rgba(18, 36, 52, 0.78)' }}>
                    <strong>Active Build: {activeFacility.activeConstruction.blueprintId}</strong>
                    <div className="muted">
                      Materials {Math.round(activeFacility.activeConstruction.materialFraction * 100)}% · Work{' '}
                      {Math.round(activeFacility.activeConstruction.workFraction * 100)}% ·{' '}
                      {activeFacility.activeConstruction.statusMessage}
                    </div>
                  </div>
                )}

                {activeFacility.constructionQueue.length === 0 && (
                  <p className="muted" style={{ margin: 0 }}>No pending construction projects.</p>
                )}
              </div>
            )}
          </>
        )}
      </div>
    </details>
  )
}
