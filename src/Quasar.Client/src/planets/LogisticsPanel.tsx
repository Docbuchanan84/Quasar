import { useEffect, useMemo, useState } from 'react'
import { formatNumber } from './planetary'
import type { UniverseMode } from '../galaxy-lab/universeApi'
import {
  shellApi,
  type BodyFacilitiesView,
  type BodyLogisticsView,
  type EconomyCommodityView,
} from '../shell/shellApi'

export default function LogisticsPanel({
  systemId,
  sectorHint,
  bodyId,
  bodyName,
  instanceId,
  revision,
  atTicks,
  running,
  mode,
  observerId,
  materials,
  selectedEntityId,
  onRevisionBump,
}: {
  readonly systemId: string
  readonly sectorHint: { readonly x: number; readonly y: number; readonly z: number }
  readonly bodyId: string
  readonly bodyName: string
  readonly instanceId: string
  readonly revision: number
  readonly atTicks?: string
  readonly running: boolean
  readonly mode: UniverseMode
  readonly observerId: string
  readonly materials: readonly EconomyCommodityView[]
  readonly selectedEntityId: string
  readonly onRevisionBump?: (nextRevision: number) => void
}) {
  const [logistics, setLogistics] = useState<BodyLogisticsView | null>(null)
  const [bodyFacilities, setBodyFacilities] = useState<BodyFacilitiesView | null>(null)
  const [carrierId, setCarrierId] = useState('')
  const [originId, setOriginId] = useState('')
  const [destId, setDestId] = useState('')
  const [commodityId, setCommodityId] = useState('titanium-ilmenite')
  const [targetMassKg, setTargetMassKg] = useState('12000')
  const [repeat, setRepeat] = useState(true)
  const [infraKind, setInfraKind] = useState<'GradedRoad' | 'PowerConduit'>('GradedRoad')
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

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

  async function handleAssignHaul() {
    if (!activeCarrierId || !activeOriginId || !activeDestId) return
    setBusy(true)
    setError(null)
    setMessage(null)
    try {
      const res = await shellApi.assignHaulOrder(mode, observerId, {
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
      })
      setLogistics(res.logistics)
      onRevisionBump?.(res.revision)
      setMessage(res.order?.statusMessage ?? 'Haul order dispatched.')
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to assign haul order.')
    } finally {
      setBusy(false)
    }
  }

  async function handleCancelOrder(orderId: string) {
    setBusy(true)
    setError(null)
    try {
      const res = await shellApi.cancelHaulOrder(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        orderId,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      setLogistics(res.logistics)
      onRevisionBump?.(res.revision)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to cancel haul order.')
    } finally {
      setBusy(false)
    }
  }

  async function handleBuildInfra() {
    if (!activeOriginId || !activeDestId) return
    setBusy(true)
    setError(null)
    setMessage(null)
    try {
      const res = await shellApi.buildInfrastructure(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        kind: infraKind,
        fromFacilityId: activeOriginId,
        toFacilityId: activeDestId,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      setLogistics(res.logistics)
      onRevisionBump?.(res.revision)
      setMessage(
        infraKind === 'GradedRoad'
          ? `Graded road built (${res.link?.lengthKm ?? 0} km · 1.35× rover speed).`
          : `Power conduit built (${res.link?.lengthKm ?? 0} km · up to 500 kW grid share).`,
      )
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to construct infrastructure link.')
    } finally {
      setBusy(false)
    }
  }

  if (!logistics) return null

  const facilityName = (id: string) => facilities.find((f) => f.facilityId === id)?.name ?? id

  return (
    <details className="shell-card" open data-testid="logistics-panel" style={{ marginTop: '0.65rem' }}>
      <summary style={{ cursor: 'pointer', fontWeight: 600 }}>
        Surface Cargo Logistics &amp; Infrastructure · {bodyName} ({carriers.length} haulers · {logistics.transportOrders.length} orders)
      </summary>

      <div style={{ display: 'flex', flexDirection: 'column', gap: '0.6rem', marginTop: '0.5rem', fontSize: '0.8rem' }}>
        {message && <p style={{ margin: 0, color: '#7ee0b8' }}>{message}</p>}
        {error && <div className="shell-error" role="alert">{error}</div>}

        {carriers.length === 0 || facilities.length < 2 ? (
          <p className="muted" style={{ margin: 0 }}>
            Deploy at least one Cargo Rover and initialize two Industrial Facilities on {bodyName} to dispatch terrestrial cargo hauls (or launch the Sol Industrialization preset on Luna).
          </p>
        ) : (
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: '0.4rem' }}>
            <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
              Cargo Rover
              <select value={activeCarrierId} onChange={(e) => setCarrierId(e.target.value)}>
                {carriers.map((c) => (
                  <option key={c.entityId} value={c.entityId}>
                    {c.label} ({formatNumber(c.storedMassKg, 0)} / {formatNumber(c.maxMassKg, 0)} kg)
                  </option>
                ))}
              </select>
            </label>

            <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
              Origin Facility
              <select value={activeOriginId} onChange={(e) => setOriginId(e.target.value)}>
                {facilities.map((f) => (
                  <option key={f.facilityId} value={f.facilityId}>{f.name}</option>
                ))}
              </select>
            </label>

            <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
              Destination Facility
              <select value={activeDestId} onChange={(e) => setDestId(e.target.value)}>
                {facilities
                  .filter((f) => f.facilityId !== activeOriginId)
                  .map((f) => (
                    <option key={f.facilityId} value={f.facilityId}>{f.name}</option>
                  ))}
              </select>
            </label>

            <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
              Commodity
              <select value={commodityId} onChange={(e) => setCommodityId(e.target.value)}>
                {materials.map((m) => (
                  <option key={m.id} value={m.id}>{m.name}</option>
                ))}
              </select>
            </label>

            <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
              Load Target (kg)
              <input type="number" min={100} max={15000} value={targetMassKg} onChange={(e) => setTargetMassKg(e.target.value)} />
            </label>

            <label style={{ display: 'flex', alignItems: 'center', gap: '0.35rem', paddingTop: '1rem' }}>
              <input type="checkbox" checked={repeat} onChange={(e) => setRepeat(e.target.checked)} />
              Repeat loop
            </label>

            <div style={{ display: 'flex', alignItems: 'flex-end' }}>
              <button type="button" className="shell-btn" disabled={busy || running} onClick={() => void handleAssignHaul()}>
                Assign Haul
              </button>
            </div>
          </div>
        )}

        {logistics.transportOrders.length > 0 && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem' }}>
            <strong>Transport Orders ({logistics.transportOrders.length})</strong>
            {logistics.transportOrders.map((order) => (
              <div
                key={order.orderId}
                style={{
                  display: 'flex',
                  justifyContent: 'space-between',
                  alignItems: 'center',
                  gap: '0.5rem',
                  padding: '0.35rem 0.5rem',
                  borderRadius: 4,
                  border: '1px solid #21384d',
                  background: 'rgba(15, 29, 41, 0.75)',
                }}
              >
                <div>
                  <strong>{order.commodityId}</strong> · {facilityName(order.originFacilityId)} → {facilityName(order.destinationFacilityId)}
                  {order.repeat ? ' (Repeat)' : ''}
                  <div className="muted">
                    State: <strong>{order.state}</strong> · Onboard: {formatNumber(order.loadedMassKg, 0)} kg · Trips: {order.tripsCompleted} · Delivered:{' '}
                    {formatNumber(order.totalDeliveredKg, 0)} kg
                  </div>
                  {order.statusMessage && <div className="muted">{order.statusMessage}</div>}
                </div>
                {order.state !== 'Delivered' && order.state !== 'Cancelled' && (
                  <button type="button" className="shell-btn" disabled={busy || running} onClick={() => void handleCancelOrder(order.orderId)}>
                    Cancel
                  </button>
                )}
              </div>
            ))}
          </div>
        )}

        <div style={{ borderTop: '1px solid #1e3548', paddingTop: '0.5rem', display: 'flex', flexDirection: 'column', gap: '0.4rem' }}>
          <strong>Surface Infrastructure ({logistics.infrastructureLinks.length})</strong>
          {facilities.length >= 2 && (
            <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.4rem', alignItems: 'center' }}>
              <select value={infraKind} onChange={(e) => setInfraKind(e.target.value as 'GradedRoad' | 'PowerConduit')}>
                <option value="GradedRoad">Graded Road Corridor (ceramics · 1.35× speed)</option>
                <option value="PowerConduit">Local Power Conduit (frames + electronics · 500 kW, ≤25 km)</option>
              </select>
              <button type="button" className="shell-btn" disabled={busy || running} onClick={() => void handleBuildInfra()}>
                Build Between Origin &amp; Dest
              </button>
            </div>
          )}
          {logistics.infrastructureLinks.length > 0 && (
            <ul style={{ margin: 0, paddingLeft: '1.1rem' }}>
              {logistics.infrastructureLinks.map((link) => (
                <li key={link.linkId}>
                  <strong>{link.kind}</strong> · {facilityName(link.fromFacilityId)} ↔ {facilityName(link.toFacilityId)} ({link.lengthKm.toFixed(1)} km
                  {link.speedBonusFactor > 1 ? ` · ${link.speedBonusFactor.toFixed(2)}× speed` : ''}
                  {link.powerTransferCapacityKw > 0 ? ` · ${link.powerTransferCapacityKw.toFixed(0)} kW grid` : ''})
                </li>
              ))}
            </ul>
          )}
        </div>
      </div>
    </details>
  )
}
