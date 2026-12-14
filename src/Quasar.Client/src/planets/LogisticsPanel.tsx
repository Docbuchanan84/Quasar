import { useEffect, useMemo, useState } from 'react'
import { formatNumber } from './planetary'
import type { UniverseMode } from '../galaxy-lab/universeApi'
import {
  shellApi,
  type BodyFacilitiesView,
  type BodyLogisticsView,
  type EconomyCommodityView,
} from '../shell/shellApi'

type LogisticsTab = 'carriers' | 'infrastructure' | 'automation' | 'orbital'

export default function LogisticsPanel({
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
  materials,
  selectedEntityId,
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
  readonly materials: readonly EconomyCommodityView[]
  readonly selectedEntityId: string
  readonly onRevisionBump?: (nextRevision: number) => void
  readonly onOpenOrders?: (entityId?: string, label?: string) => void
}) {
  const [tab, setTab] = useState<LogisticsTab>(isOrbitalStation ? 'orbital' : 'carriers')
  const [logistics, setLogistics] = useState<BodyLogisticsView | null>(null)
  const [bodyFacilities, setBodyFacilities] = useState<BodyFacilitiesView | null>(null)
  const [fetchedMaterials, setFetchedMaterials] = useState<readonly EconomyCommodityView[]>([])
  const loadedMaterials = materials.length > 0 ? materials : fetchedMaterials

  const [carrierId, setCarrierId] = useState('')
  const [originId, setOriginId] = useState('')
  const [destId, setDestId] = useState('')
  const [commodityId, setCommodityId] = useState('titanium-ilmenite')
  const [targetMassKg, setTargetMassKg] = useState('12000')
  const [repeat, setRepeat] = useState(true)
  const [infraKind, setInfraKind] = useState<'GradedRoad' | 'PowerConduit' | 'Pipeline' | 'Conveyor'>('GradedRoad')
  const [corridorDomain, setCorridorDomain] = useState<'LandSurface' | 'OceanSurface' | 'Atmospheric'>('LandSurface')
  const [corridorVehicles, setCorridorVehicles] = useState('4')
  const [resupplyMinKg, setResupplyMinKg] = useState('4000')
  const [resupplyTargetKg, setResupplyTargetKg] = useState('15000')
  const [orbitalBodyId, setOrbitalBodyId] = useState('station-staryard')
  const [stoMassKg, setStoMassKg] = useState('5000')
  const [stoIsAscent, setStoIsAscent] = useState(!isOrbitalStation)
  const [shipIdInput, setShipIdInput] = useState('ship-freighter')
  const [shipCargoMassKg, setShipCargoMassKg] = useState('10000')

  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    if (materials.length > 0) return
    const controller = new AbortController()
    void shellApi
      .getEconomyMaterials(controller.signal)
      .then((list) => {
        if (!controller.signal.aborted) setFetchedMaterials(list)
      })
      .catch(() => {})
    return () => controller.abort()
  }, [materials.length])

  useEffect(() => {
    if (!instanceId) return
    const controller = new AbortController()
    void Promise.all([
      shellApi.getBodyLogistics(mode, observerId, systemId, bodyId, sectorHint, controller.signal),
      shellApi.getBodyFacilities(mode, observerId, systemId, bodyId, sectorHint, controller.signal),
    ])
      .then(([logRes, facRes]) => {
        if (!controller.signal.aborted) {
          setLogistics(logRes)
          setBodyFacilities(facRes)
        }
      })
      .catch(() => {
        if (!controller.signal.aborted) setLogistics(null)
      })
    return () => controller.abort()
  }, [mode, observerId, systemId, sectorHint, bodyId, instanceId, revision, atTicks])

  const carriers = useMemo(() => logistics?.carriers ?? [], [logistics?.carriers])
  const facilities = useMemo(() => bodyFacilities?.facilities ?? [], [bodyFacilities?.facilities])

  const activeCarrierId = carriers.some((c) => c.entityId === selectedEntityId)
    ? selectedEntityId
    : carriers.some((c) => c.entityId === carrierId)
      ? carrierId
      : (carriers[0]?.entityId ?? '')

  const activeOriginId = facilities.some((f) => f.facilityId === originId)
    ? originId
    : (facilities[0]?.facilityId ?? '')

  const activeDestId = facilities.some((f) => f.facilityId === destId && f.facilityId !== activeOriginId)
    ? destId
    : (facilities.find((f) => f.facilityId !== activeOriginId)?.facilityId ?? '')

  const facilityName = (id: string) => facilities.find((f) => f.facilityId === id)?.name ?? id
  const carrierName = (id: string) => carriers.find((c) => c.entityId === id)?.label ?? id

  async function runAction(action: () => Promise<{ logistics: BodyLogisticsView; revision: number }>, successMsg: string) {
    setBusy(true)
    setError(null)
    setMessage(null)
    try {
      const res = await action()
      setLogistics(res.logistics)
      onRevisionBump?.(res.revision)
      setMessage(successMsg)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Logistics action failed.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div
      style={{
        display: 'grid',
        gap: '0.6rem',
        padding: '0.7rem',
        borderRadius: 6,
        border: '1px solid #1e3548',
        background: 'rgba(9, 20, 31, 0.78)',
      }}
      data-testid="logistics-panel"
    >
      <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.4rem' }}>
        <div>
          <span className="inspector-eyebrow">{isOrbitalStation ? 'Orbital Logistics & Docking' : 'Multi-Domain Logistics & Infrastructure'}</span>
          <h4 style={{ margin: '0.1rem 0 0', fontSize: '0.95rem' }}>{bodyName} Logistics Network</h4>
        </div>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.3rem' }}>
          {onOpenOrders && (
            <button
              type="button"
              className="shell-btn primary"
              onClick={() => onOpenOrders(activeCarrierId || undefined, activeCarrierId ? carrierName(activeCarrierId) : bodyName)}
            >
              Manage in Ops →
            </button>
          )}
          {!isOrbitalStation && (
            <>
              <button type="button" className="shell-btn" onClick={() => setTab('carriers')} aria-pressed={tab === 'carriers'}>
                Carriers ({carriers.length})
              </button>
              <button type="button" className="shell-btn" onClick={() => setTab('infrastructure')} aria-pressed={tab === 'infrastructure'}>
                Links ({logistics?.infrastructureLinks.length ?? 0})
              </button>
              <button type="button" className="shell-btn" onClick={() => setTab('automation')} aria-pressed={tab === 'automation'}>
                Auto ({(logistics?.resupplyPolicies.length ?? 0) + (logistics?.corridorServices.length ?? 0)})
              </button>
            </>
          )}
          <button type="button" className="shell-btn" onClick={() => setTab('orbital')} aria-pressed={tab === 'orbital'}>
            Spaceport &amp; Orbit ({logistics?.surfaceToOrbitTransfers.length ?? 0})
          </button>
        </div>
      </div>

      {error && (
        <div className="shell-error" role="alert" style={{ fontSize: '0.8rem' }}>
          {error}
        </div>
      )}
      {message && (
        <div style={{ fontSize: '0.8rem', color: '#7be0b4' }} role="status">
          {message}
        </div>
      )}

      {/* TAB 1: Multi-Domain Planetary Carriers (Land, Sea, Air) */}
      {tab === 'carriers' && !isOrbitalStation && (
        <div style={{ display: 'grid', gap: '0.5rem' }}>
          {carriers.length > 0 && facilities.length >= 2 ? (
            <div style={{ display: 'grid', gap: '0.45rem', padding: '0.5rem', borderRadius: 4, border: '1px solid #1a3346' }}>
              <span className="inspector-eyebrow">Assign Conserved Haul (Land / Sea / Air)</span>
              <div style={{ display: 'grid', gap: '0.4rem', gridTemplateColumns: 'repeat(auto-fit, minmax(140px, 1fr))' }}>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Carrier</span>
                  <select className="shell-select" value={activeCarrierId} onChange={(e) => setCarrierId(e.target.value)} disabled={busy}>
                    {carriers.map((c) => (
                      <option key={c.entityId} value={c.entityId}>
                        {c.label} [{c.domain}] ({formatNumber(c.storedMassKg / 1000, 1)} / {formatNumber(c.maxMassKg / 1000, 0)} t)
                      </option>
                    ))}
                  </select>
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Origin</span>
                  <select className="shell-select" value={activeOriginId} onChange={(e) => setOriginId(e.target.value)} disabled={busy}>
                    {facilities.map((f) => (
                      <option key={f.facilityId} value={f.facilityId}>{f.name}</option>
                    ))}
                  </select>
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Destination</span>
                  <select className="shell-select" value={activeDestId} onChange={(e) => setDestId(e.target.value)} disabled={busy}>
                    {facilities.filter((f) => f.facilityId !== activeOriginId).map((f) => (
                      <option key={f.facilityId} value={f.facilityId}>{f.name}</option>
                    ))}
                  </select>
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Commodity</span>
                  <select className="shell-select" value={commodityId} onChange={(e) => setCommodityId(e.target.value)} disabled={busy}>
                    {loadedMaterials.map((m) => (
                      <option key={m.id} value={m.id}>{m.name}</option>
                    ))}
                  </select>
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Target Load (kg)</span>
                  <input className="shell-input" type="number" min={100} max={500000} step={500} value={targetMassKg} onChange={(e) => setTargetMassKg(e.target.value)} disabled={busy} />
                </label>
              </div>
              <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.5rem' }}>
                <label style={{ display: 'inline-flex', alignItems: 'center', gap: '0.3rem', fontSize: '0.78rem' }}>
                  <input type="checkbox" checked={repeat} onChange={(e) => setRepeat(e.target.checked)} disabled={busy} />
                  Repeat shuttle loop (reuses cached route)
                </label>
                <button
                  type="button"
                  className="shell-btn shell-btn-primary"
                  disabled={busy || running || !activeCarrierId || !activeOriginId || !activeDestId}
                  onClick={() =>
                    void runAction(
                      () =>
                        shellApi.assignHaulOrder(mode, observerId, {
                          instanceId,
                          revision,
                          systemId,
                          bodyId,
                          carrierEntityId: activeCarrierId,
                          originFacilityId: activeOriginId,
                          destinationFacilityId: activeDestId,
                          commodityId,
                          targetMassKg: Number(targetMassKg) || 5000,
                          repeat,
                          sectorX: sectorHint.x,
                          sectorY: sectorHint.y,
                          sectorZ: sectorHint.z,
                        }),
                      'Haul order dispatched.',
                    )
                  }
                >
                  Dispatch Haul
                </button>
              </div>
            </div>
          ) : (
            <p className="muted" style={{ margin: 0, fontSize: '0.8rem' }}>
              Place a Cargo Rover, Cargo Ship, or Cargo Aircraft and initialize at least two facilities to dispatch hauls.
            </p>
          )}

          {logistics && logistics.transportOrders.length > 0 && (
            <div style={{ display: 'grid', gap: '0.3rem' }}>
              <span className="inspector-eyebrow">Active &amp; Recent Transport Orders</span>
              {logistics.transportOrders.map((o) => (
                <div key={o.orderId} style={{ display: 'grid', gap: '0.2rem', padding: '0.4rem 0.5rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.7)', fontSize: '0.78rem' }}>
                  <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.3rem' }}>
                    <strong>
                      {carrierName(o.carrierEntityId)} [{o.domain}]: {facilityName(o.originFacilityId)} → {facilityName(o.destinationFacilityId)}
                    </strong>
                    <span className="shell-pill">{o.state}</span>
                  </div>
                  <div className="muted" style={{ display: 'flex', flexWrap: 'wrap', gap: '0.6rem', justifyContent: 'space-between' }}>
                    <span>
                      {o.commodityId} · onboard {formatNumber(o.loadedMassKg / 1000, 2)} t · delivered {formatNumber(o.totalDeliveredKg / 1000, 2)} t ({o.tripsCompleted} trips)
                    </span>
                    {o.state !== 'Delivered' && o.state !== 'Cancelled' && (
                      <button
                        type="button"
                        className="shell-btn"
                        disabled={busy || running}
                        onClick={() =>
                          void runAction(
                            () =>
                              shellApi.cancelHaulOrder(mode, observerId, {
                                instanceId,
                                revision,
                                systemId,
                                bodyId,
                                orderId: o.orderId,
                                sectorX: sectorHint.x,
                                sectorY: sectorHint.y,
                                sectorZ: sectorHint.z,
                              }),
                            'Order cancelled.',
                          )
                        }
                      >
                        Cancel
                      </button>
                    )}
                  </div>
                  {o.statusMessage && <div className="muted">{o.statusMessage}</div>}
                </div>
              ))}
            </div>
          )}
        </div>
      )}

      {/* TAB 2: Surface Infrastructure (Roads, Power Conduits, Pipelines, Conveyors) */}
      {tab === 'infrastructure' && !isOrbitalStation && (
        <div style={{ display: 'grid', gap: '0.5rem' }}>
          {facilities.length >= 2 && (
            <div style={{ display: 'grid', gap: '0.4rem', padding: '0.5rem', borderRadius: 4, border: '1px solid #1a3346' }}>
              <span className="inspector-eyebrow">Build Infrastructure Link (Consumes Real BOM)</span>
              <div style={{ display: 'grid', gap: '0.4rem', gridTemplateColumns: 'repeat(auto-fit, minmax(140px, 1fr))' }}>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Kind</span>
                  <select
                    className="shell-select"
                    value={infraKind}
                    onChange={(e) => setInfraKind(e.target.value as 'GradedRoad' | 'PowerConduit' | 'Pipeline' | 'Conveyor')}
                    disabled={busy}
                  >
                    <option value="GradedRoad">Graded Road (1.35× Speed)</option>
                    <option value="PowerConduit">Power Conduit (500 kW Grid)</option>
                    <option value="Pipeline">Fluid/Gas Pipeline (20 kg/s)</option>
                    <option value="Conveyor">Bulk Solid Conveyor (30 kg/s)</option>
                  </select>
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>From</span>
                  <select className="shell-select" value={activeOriginId} onChange={(e) => setOriginId(e.target.value)} disabled={busy}>
                    {facilities.map((f) => <option key={f.facilityId} value={f.facilityId}>{f.name}</option>)}
                  </select>
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>To</span>
                  <select className="shell-select" value={activeDestId} onChange={(e) => setDestId(e.target.value)} disabled={busy}>
                    {facilities.filter((f) => f.facilityId !== activeOriginId).map((f) => <option key={f.facilityId} value={f.facilityId}>{f.name}</option>)}
                  </select>
                </label>
                {(infraKind === 'Pipeline' || infraKind === 'Conveyor') && (
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                    <span>Stream Commodity</span>
                    <select className="shell-select" value={commodityId} onChange={(e) => setCommodityId(e.target.value)} disabled={busy}>
                      {loadedMaterials.map((m) => <option key={m.id} value={m.id}>{m.name}</option>)}
                    </select>
                  </label>
                )}
              </div>
              <button
                type="button"
                className="shell-btn shell-btn-primary"
                disabled={busy || running || !activeOriginId || !activeDestId}
                onClick={() =>
                  void runAction(
                    () =>
                      shellApi.buildInfrastructure(mode, observerId, {
                        instanceId,
                        revision,
                        systemId,
                        bodyId,
                        kind: infraKind,
                        fromFacilityId: activeOriginId,
                        toFacilityId: activeDestId,
                        commodityId: infraKind === 'Pipeline' || infraKind === 'Conveyor' ? commodityId : undefined,
                        sectorX: sectorHint.x,
                        sectorY: sectorHint.y,
                        sectorZ: sectorHint.z,
                      }),
                    `Constructed ${infraKind}.`,
                  )
                }
              >
                Construct {infraKind}
              </button>
            </div>
          )}

          {logistics && logistics.infrastructureLinks.length > 0 && (
            <div style={{ display: 'grid', gap: '0.25rem' }}>
              {logistics.infrastructureLinks.map((link) => (
                <div key={link.linkId} className="muted" style={{ fontSize: '0.78rem', padding: '0.35rem 0.5rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.55)' }}>
                  <strong>{link.kind}</strong>: {facilityName(link.fromFacilityId)} → {facilityName(link.toFacilityId)} ({formatNumber(link.lengthKm, 1)} km
                  {link.kind === 'PowerConduit' ? ` · ${formatNumber(link.powerTransferCapacityKw, 0)} kW` : ''}
                  {link.kind === 'GradedRoad' ? ` · ${link.speedBonusFactor.toFixed(2)}× speed` : ''}
                  {(link.kind === 'Pipeline' || link.kind === 'Conveyor')
                    ? ` · ${link.commodityId} @ ${link.throughputKgPerSecond ?? 0} kg/s · moved ${formatNumber((link.totalTransferredKg ?? 0) / 1000, 2)} t`
                    : ''}
                  )
                </div>
              ))}
            </div>
          )}
        </div>
      )}

      {/* TAB 3: Demand-Driven Resupply & Scheduled Corridor Services */}
      {tab === 'automation' && !isOrbitalStation && (
        <div style={{ display: 'grid', gap: '0.6rem' }}>
          {facilities.length >= 2 && (
            <>
              <div style={{ display: 'grid', gap: '0.4rem', padding: '0.5rem', borderRadius: 4, border: '1px solid #1a3346' }}>
                <span className="inspector-eyebrow">Demand-Driven Auto-Resupply Rule</span>
                <div style={{ display: 'grid', gap: '0.4rem', gridTemplateColumns: 'repeat(auto-fit, minmax(130px, 1fr))' }}>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                    <span>Source</span>
                    <select className="shell-select" value={activeOriginId} onChange={(e) => setOriginId(e.target.value)} disabled={busy}>
                      {facilities.map((f) => <option key={f.facilityId} value={f.facilityId}>{f.name}</option>)}
                    </select>
                  </label>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                    <span>Destination</span>
                    <select className="shell-select" value={activeDestId} onChange={(e) => setDestId(e.target.value)} disabled={busy}>
                      {facilities.filter((f) => f.facilityId !== activeOriginId).map((f) => <option key={f.facilityId} value={f.facilityId}>{f.name}</option>)}
                    </select>
                  </label>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                    <span>Commodity</span>
                    <select className="shell-select" value={commodityId} onChange={(e) => setCommodityId(e.target.value)} disabled={busy}>
                      {loadedMaterials.map((m) => <option key={m.id} value={m.id}>{m.name}</option>)}
                    </select>
                  </label>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                    <span>Min Stock (kg)</span>
                    <input className="shell-input" type="number" value={resupplyMinKg} onChange={(e) => setResupplyMinKg(e.target.value)} disabled={busy} />
                  </label>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                    <span>Target Stock (kg)</span>
                    <input className="shell-input" type="number" value={resupplyTargetKg} onChange={(e) => setResupplyTargetKg(e.target.value)} disabled={busy} />
                  </label>
                </div>
                <button
                  type="button"
                  className="shell-btn"
                  disabled={busy || running || !activeOriginId || !activeDestId}
                  onClick={() =>
                    void runAction(
                      () =>
                        shellApi.setResupplyPolicy(mode, observerId, {
                          instanceId,
                          revision,
                          systemId,
                          bodyId,
                          sourceFacilityId: activeOriginId,
                          destinationFacilityId: activeDestId,
                          commodityId,
                          minStockKg: Number(resupplyMinKg) || 2000,
                          targetStockKg: Number(resupplyTargetKg) || 12000,
                          domain: corridorDomain,
                          sectorX: sectorHint.x,
                          sectorY: sectorHint.y,
                          sectorZ: sectorHint.z,
                        }),
                      'Automated resupply rule added.',
                    )
                  }
                >
                  Add Resupply Rule
                </button>
              </div>

              <div style={{ display: 'grid', gap: '0.4rem', padding: '0.5rem', borderRadius: 4, border: '1px solid #1a3346' }}>
                <span className="inspector-eyebrow">Scheduled Corridor Service (Analytical Fleet Scaling)</span>
                <div style={{ display: 'grid', gap: '0.4rem', gridTemplateColumns: 'repeat(auto-fit, minmax(130px, 1fr))' }}>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                    <span>Domain</span>
                    <select className="shell-select" value={corridorDomain} onChange={(e) => setCorridorDomain(e.target.value as 'LandSurface' | 'OceanSurface' | 'Atmospheric')} disabled={busy}>
                      <option value="LandSurface">Land (Cargo Rovers)</option>
                      <option value="OceanSurface">Sea (Cargo Ships — needs Seaports)</option>
                      <option value="Atmospheric">Air (Cargo Aircraft — needs Airfields)</option>
                    </select>
                  </label>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                    <span>Fleet Size</span>
                    <input className="shell-input" type="number" min={1} max={100} value={corridorVehicles} onChange={(e) => setCorridorVehicles(e.target.value)} disabled={busy} />
                  </label>
                </div>
                <button
                  type="button"
                  className="shell-btn shell-btn-primary"
                  disabled={busy || running || !activeOriginId || !activeDestId}
                  onClick={() =>
                    void runAction(
                      () =>
                        shellApi.createCorridorService(mode, observerId, {
                          instanceId,
                          revision,
                          systemId,
                          bodyId,
                          domain: corridorDomain,
                          originFacilityId: activeOriginId,
                          destinationFacilityId: activeDestId,
                          commodityId,
                          vehicleCount: Math.max(1, Number(corridorVehicles) || 4),
                          sectorX: sectorHint.x,
                          sectorY: sectorHint.y,
                          sectorZ: sectorHint.z,
                        }),
                      'Scheduled corridor service started.',
                    )
                  }
                >
                  Launch Corridor Service
                </button>
              </div>
            </>
          )}

          {logistics && logistics.corridorServices.length > 0 && (
            <div style={{ display: 'grid', gap: '0.3rem' }}>
              <span className="inspector-eyebrow">Scheduled Corridor Services</span>
              {logistics.corridorServices.map((c) => (
                <div key={c.serviceId} className="shell-row" style={{ flexWrap: 'wrap', gap: '0.4rem', padding: '0.35rem 0.5rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.7)', fontSize: '0.78rem' }}>
                  <span>
                    <strong>{c.vehicleCount}× {c.domain}</strong>: {facilityName(c.originFacilityId)} → {facilityName(c.destinationFacilityId)} ({c.commodityId} · delivered {formatNumber(c.totalDeliveredKg / 1000, 1)} t)
                  </span>
                  <div style={{ display: 'flex', gap: '0.3rem' }}>
                    <button
                      type="button"
                      className="shell-btn"
                      disabled={busy || running}
                      onClick={() =>
                        void runAction(
                          () =>
                            shellApi.toggleCorridorService(mode, observerId, {
                              instanceId,
                              revision,
                              systemId,
                              bodyId,
                              serviceId: c.serviceId,
                              active: !c.active,
                              sectorX: sectorHint.x,
                              sectorY: sectorHint.y,
                              sectorZ: sectorHint.z,
                            }),
                          c.active ? 'Corridor paused.' : 'Corridor resumed.',
                        )
                      }
                    >
                      {c.active ? 'Pause' : 'Resume'}
                    </button>
                    <button
                      type="button"
                      className="shell-btn"
                      disabled={busy || running}
                      onClick={() =>
                        void runAction(
                          () =>
                            shellApi.removeCorridorService(mode, observerId, {
                              instanceId,
                              revision,
                              systemId,
                              bodyId,
                              serviceId: c.serviceId,
                              sectorX: sectorHint.x,
                              sectorY: sectorHint.y,
                              sectorZ: sectorHint.z,
                            }),
                          'Corridor removed.',
                        )
                      }
                    >
                      Remove
                    </button>
                  </div>
                </div>
              ))}
            </div>
          )}

          {logistics && logistics.resupplyPolicies.length > 0 && (
            <div style={{ display: 'grid', gap: '0.3rem' }}>
              <span className="inspector-eyebrow">Resupply Policies</span>
              {logistics.resupplyPolicies.map((p) => (
                <div key={p.policyId} className="shell-row" style={{ flexWrap: 'wrap', gap: '0.4rem', padding: '0.35rem 0.5rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.55)', fontSize: '0.78rem' }}>
                  <span>
                    {facilityName(p.sourceFacilityId)} → {facilityName(p.destinationFacilityId)} · {p.commodityId} (min {formatNumber(p.minStockKg / 1000, 1)} t / target {formatNumber(p.targetStockKg / 1000, 1)} t)
                  </span>
                  <button
                    type="button"
                    className="shell-btn"
                    disabled={busy || running}
                    onClick={() =>
                      void runAction(
                        () =>
                          shellApi.removeResupplyPolicy(mode, observerId, {
                            instanceId,
                            revision,
                            systemId,
                            bodyId,
                            policyId: p.policyId,
                            sectorX: sectorHint.x,
                            sectorY: sectorHint.y,
                            sectorZ: sectorHint.z,
                          }),
                        'Resupply rule removed.',
                      )
                    }
                  >
                    Remove
                  </button>
                </div>
              ))}
            </div>
          )}
        </div>
      )}

      {/* TAB 4: Spaceport Surface-to-Orbit Shuttle Transfers & Orbital Dock Cargo/Refuel */}
      {tab === 'orbital' && (
        <div style={{ display: 'grid', gap: '0.6rem' }}>
          {!isOrbitalStation && facilities.length > 0 && (
            <div style={{ display: 'grid', gap: '0.4rem', padding: '0.5rem', borderRadius: 4, border: '1px solid #1a3346' }}>
              <span className="inspector-eyebrow">Surface-to-Orbit Shuttle Transfer (Requires Spaceport Pad &amp; Orbital Dock)</span>
              <div style={{ display: 'grid', gap: '0.4rem', gridTemplateColumns: 'repeat(auto-fit, minmax(135px, 1fr))' }}>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Spaceport Facility</span>
                  <select className="shell-select" value={activeOriginId} onChange={(e) => setOriginId(e.target.value)} disabled={busy}>
                    {facilities.map((f) => <option key={f.facilityId} value={f.facilityId}>{f.name}</option>)}
                  </select>
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Orbital Station</span>
                  <input className="shell-input" value={orbitalBodyId} onChange={(e) => setOrbitalBodyId(e.target.value)} disabled={busy} />
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Direction</span>
                  <select className="shell-select" value={stoIsAscent ? 'ascent' : 'descent'} onChange={(e) => setStoIsAscent(e.target.value === 'ascent')} disabled={busy}>
                    <option value="ascent">Ascent (Surface → Orbit)</option>
                    <option value="descent">Descent (Orbit → Surface)</option>
                  </select>
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Commodity</span>
                  <select className="shell-select" value={commodityId} onChange={(e) => setCommodityId(e.target.value)} disabled={busy}>
                    {loadedMaterials.map((m) => <option key={m.id} value={m.id}>{m.name}</option>)}
                  </select>
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Payload (kg)</span>
                  <input className="shell-input" type="number" min={100} max={35000} step={500} value={stoMassKg} onChange={(e) => setStoMassKg(e.target.value)} disabled={busy} />
                </label>
              </div>
              <button
                type="button"
                className="shell-btn shell-btn-primary"
                disabled={busy || running || !activeOriginId}
                onClick={() =>
                  void runAction(
                    () =>
                      shellApi.launchSurfaceToOrbit(mode, observerId, {
                        instanceId,
                        revision,
                        systemId,
                        surfaceBodyId: bodyId,
                        surfaceFacilityId: activeOriginId,
                        orbitalBodyId,
                        orbitalFacilityId: `${systemId}/${orbitalBodyId}`,
                        isAscent: stoIsAscent,
                        commodityId,
                        massKg: Number(stoMassKg) || 2000,
                        sectorX: sectorHint.x,
                        sectorY: sectorHint.y,
                        sectorZ: sectorHint.z,
                      }),
                    'Shuttle transfer launched.',
                  )
                }
              >
                Launch Shuttle Transfer
              </button>
            </div>
          )}

          {isOrbitalStation && (
            <div style={{ display: 'grid', gap: '0.4rem', padding: '0.5rem', borderRadius: 4, border: '1px solid #1a3346' }}>
              <span className="inspector-eyebrow">Orbital Docking Bay — Freighter Cargo &amp; Propellant Manifold</span>
              <div style={{ display: 'grid', gap: '0.4rem', gridTemplateColumns: 'repeat(auto-fit, minmax(135px, 1fr))' }}>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Spacecraft ID</span>
                  <input className="shell-input" value={shipIdInput} onChange={(e) => setShipIdInput(e.target.value)} disabled={busy} />
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Commodity</span>
                  <select className="shell-select" value={commodityId} onChange={(e) => setCommodityId(e.target.value)} disabled={busy}>
                    {loadedMaterials.map((m) => <option key={m.id} value={m.id}>{m.name}</option>)}
                  </select>
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Mass (kg)</span>
                  <input className="shell-input" type="number" min={100} max={200000} step={1000} value={shipCargoMassKg} onChange={(e) => setShipCargoMassKg(e.target.value)} disabled={busy} />
                </label>
              </div>
              <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.35rem' }}>
                <button
                  type="button"
                  className="shell-btn"
                  disabled={busy || running}
                  onClick={() =>
                    void runAction(
                      () =>
                        shellApi.dockSpacecraft(mode, observerId, {
                          instanceId,
                          revision,
                          systemId,
                          bodyId,
                          shipId: shipIdInput,
                          orbitalFacilityId: `${systemId}/${bodyId}`,
                          sectorX: sectorHint.x,
                          sectorY: sectorHint.y,
                          sectorZ: sectorHint.z,
                        }),
                      `Docked ${shipIdInput}.`,
                    )
                  }
                >
                  Dock Ship
                </button>
                <button
                  type="button"
                  className="shell-btn shell-btn-primary"
                  disabled={busy || running}
                  onClick={() =>
                    void runAction(
                      () =>
                        shellApi.transferSpacecraftCargo(mode, observerId, {
                          instanceId,
                          revision,
                          systemId,
                          bodyId,
                          shipId: shipIdInput,
                          commodityId,
                          massKg: Number(shipCargoMassKg) || 5000,
                          loadOntoShip: true,
                          sectorX: sectorHint.x,
                          sectorY: sectorHint.y,
                          sectorZ: sectorHint.z,
                        }),
                      `Loaded ${shipCargoMassKg} kg onto ${shipIdInput} (Δv updated).`,
                    )
                  }
                >
                  Load Cargo → Ship
                </button>
                <button
                  type="button"
                  className="shell-btn"
                  disabled={busy || running}
                  onClick={() =>
                    void runAction(
                      () =>
                        shellApi.transferSpacecraftCargo(mode, observerId, {
                          instanceId,
                          revision,
                          systemId,
                          bodyId,
                          shipId: shipIdInput,
                          commodityId,
                          massKg: Number(shipCargoMassKg) || 5000,
                          loadOntoShip: false,
                          sectorX: sectorHint.x,
                          sectorY: sectorHint.y,
                          sectorZ: sectorHint.z,
                        }),
                      `Unloaded ${shipCargoMassKg} kg to dock.`,
                    )
                  }
                >
                  Unload → Dock
                </button>
                <button
                  type="button"
                  className="shell-btn"
                  disabled={busy || running}
                  onClick={() =>
                    void runAction(
                      () =>
                        shellApi.refuelSpacecraftFromDock(mode, observerId, {
                          instanceId,
                          revision,
                          systemId,
                          bodyId,
                          shipId: shipIdInput,
                          sectorX: sectorHint.x,
                          sectorY: sectorHint.y,
                          sectorZ: sectorHint.z,
                        }),
                      `Refuelled ${shipIdInput} from dock tanks.`,
                    )
                  }
                >
                  Refuel from Tank
                </button>
              </div>
            </div>
          )}

          {logistics && logistics.surfaceToOrbitTransfers.length > 0 && (
            <div style={{ display: 'grid', gap: '0.25rem' }}>
              <span className="inspector-eyebrow">Surface-to-Orbit Transfers</span>
              {logistics.surfaceToOrbitTransfers.map((t) => (
                <div key={t.transferId} className="muted" style={{ fontSize: '0.78rem', padding: '0.35rem 0.5rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.7)' }}>
                  <strong>{t.isAscent ? 'Ascent' : 'Descent'}</strong> [{t.state}] · {formatNumber(t.massKg / 1000, 2)} t {t.commodityId} · Δv {formatNumber(t.requiredDeltaVMps, 0)} m/s · fuel {formatNumber(t.propellantConsumedKg / 1000, 2)} t — {t.statusMessage}
                </div>
              ))}
            </div>
          )}

          {logistics && logistics.spacecraftCargo.length > 0 && (
            <div style={{ display: 'grid', gap: '0.25rem' }}>
              <span className="inspector-eyebrow">System Freighter Holds</span>
              {logistics.spacecraftCargo.map((sc) => (
                <div key={sc.shipId} className="muted" style={{ fontSize: '0.78rem', padding: '0.35rem 0.5rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.55)' }}>
                  <strong>{sc.shipId}</strong> · {sc.dockedFacilityId ? `Docked at ${sc.dockedFacilityId}` : 'Undocked'} ·{' '}
                  {(sc.cargoHold.stocks ?? []).length > 0
                    ? (sc.cargoHold.stocks ?? []).map((s) => `${s.commodityId}: ${formatNumber(s.storedKg / 1000, 2)} t`).join(', ')
                    : 'Empty hold'}
                </div>
              ))}
            </div>
          )}
        </div>
      )}
    </div>
  )
}
