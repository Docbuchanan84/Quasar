import { useEffect, useState } from 'react'
import { formatNumber } from './planetary'
import type { UniverseMode } from '../galaxy-lab/universeApi'
import { shellApi, type BodyPopulationView } from '../shell/shellApi'

export default function SettlementPopulationPanel({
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
  readonly onRevisionBump?: (nextRevision: number) => void
}) {
  const [pop, setPop] = useState<BodyPopulationView | null>(null)
  const [originFacId, setOriginFacId] = useState('')
  const [destBodyId, setDestBodyId] = useState('station-staryard')
  const [destFacId, setDestFacId] = useState(`${systemId}/station-staryard`)
  const [skillTier, setSkillTier] = useState<'General' | 'Technician' | 'Engineer'>('General')
  const [count, setCount] = useState('4')
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    if (!instanceId) return
    const controller = new AbortController()
    void shellApi
      .getBodyPopulation(mode, observerId, systemId, bodyId, sectorHint, controller.signal)
      .then((res) => {
        if (!controller.signal.aborted) setPop(res)
      })
      .catch(() => {
        if (!controller.signal.aborted) setPop(null)
      })
    return () => controller.abort()
  }, [mode, observerId, systemId, sectorHint, bodyId, instanceId, revision, atTicks])

  const populatedSettlements = (pop?.settlements ?? []).filter((s) => s.totalPopulation > 0 || s.bedCapacity > 0)
  const activeOriginFac = populatedSettlements.some((s) => s.facilityId === originFacId)
    ? originFacId
    : (populatedSettlements.find((s) => s.totalPopulation > 0)?.facilityId ?? populatedSettlements[0]?.facilityId ?? '')

  async function handlePriority(facilityId: string, priority: number) {
    setBusy(true)
    setError(null)
    setMessage(null)
    try {
      const res = await shellApi.setWorkforcePriority(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        facilityId,
        priority,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      setPop(res.population)
      onRevisionBump?.(res.revision)
      setMessage(`Updated facility workforce priority to P${priority}.`)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to update priority.')
    } finally {
      setBusy(false)
    }
  }

  async function handleRelocate() {
    if (!activeOriginFac || !destFacId) return
    setBusy(true)
    setError(null)
    setMessage(null)
    try {
      const res = await shellApi.relocatePopulation(mode, observerId, {
        instanceId,
        revision,
        systemId,
        originBodyId: bodyId,
        originFacilityId: activeOriginFac,
        destinationBodyId: destBodyId,
        destinationFacilityId: destFacId,
        skillTier,
        count: Math.max(1, Number(count) || 2),
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      setPop(res.population)
      onRevisionBump?.(res.revision)
      setMessage(res.passengerTransfer?.statusMessage ?? 'Crew relocation departed.')
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to relocate crew.')
    } finally {
      setBusy(false)
    }
  }

  if (!pop || (pop.settlements.length === 0 && pop.workforceAllocations.length === 0 && pop.passengerTransfers.length === 0)) {
    return null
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
      data-testid="settlement-population-panel"
    >
      <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.4rem' }}>
        <div>
          <span className="inspector-eyebrow">Settlement &amp; Workforce</span>
          <h4 style={{ margin: '0.1rem 0 0', fontSize: '0.95rem' }}>
            {bodyName} Population ({pop.totalPopulation.toLocaleString()} inhabitants)
          </h4>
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

      {populatedSettlements.length > 0 && (
        <div style={{ display: 'grid', gap: '0.4rem' }}>
          <span className="inspector-eyebrow">Habitats &amp; Life Support</span>
          {populatedSettlements.map((s) => (
            <div key={s.facilityId} style={{ display: 'grid', gap: '0.25rem', padding: '0.45rem 0.55rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.7)', fontSize: '0.78rem' }}>
              <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.35rem' }}>
                <strong>{s.facilityName}</strong>
                <span className="shell-pill">{s.primaryIssue}</span>
              </div>
              <div className="muted" style={{ display: 'flex', flexWrap: 'wrap', gap: '0.65rem' }}>
                <span>Beds: {s.totalPopulation} / {s.bedCapacity}</span>
                <span>Crew: {s.generalCount} Gen · {s.technicianCount} Tech · {s.engineerCount} Eng</span>
                <span>Services: {Math.round(s.serviceSatisfaction * 100)}%</span>
                <span>Eff: {Math.round(s.effectiveWorkforceEfficiency * 100)}% ({formatNumber(s.effectiveLaborOutput, 1)} labor)</span>
              </div>
              <div className="muted" style={{ display: 'flex', flexWrap: 'wrap', gap: '0.65rem' }}>
                <span>Env: {s.environmentMode === 'BreathableOpen' ? 'Breathable Open-Air' : 'Pressurized Closed-Loop'}</span>
                {s.waterDaysOfSupply != null && <span>Water: {formatNumber(s.waterDaysOfSupply, 1)} d</span>}
                {s.oxygenDaysOfSupply != null && <span>O₂: {formatNumber(s.oxygenDaysOfSupply, 1)} d</span>}
                {s.consumablesDaysOfSupply != null && <span>Consumables: {formatNumber(s.consumablesDaysOfSupply, 1)} d</span>}
              </div>
            </div>
          ))}
        </div>
      )}

      {pop.workforceAllocations.length > 0 && (
        <div style={{ display: 'grid', gap: '0.3rem' }}>
          <span className="inspector-eyebrow">Facility Workforce Allocation (Non-Double-Booked)</span>
          {pop.workforceAllocations.map((a) => (
            <div key={a.facilityId} className="shell-row" style={{ flexWrap: 'wrap', gap: '0.4rem', padding: '0.35rem 0.5rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.55)', fontSize: '0.78rem' }}>
              <span>
                <strong>{a.facilityName}</strong> · {formatNumber(a.laborAllocated, 1)} / {formatNumber(a.laborDemanded, 1)} labor ({Math.round(a.allocationRatio * 100)}%)
                {!a.usesPopulationCohorts ? ' [seed]' : ''}
              </span>
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: '0.25rem' }}>
                <span>Priority</span>
                <select
                  className="shell-select"
                  value={a.priority}
                  disabled={busy || running}
                  onChange={(e) => void handlePriority(a.facilityId, Number(e.target.value))}
                >
                  {[1, 2, 3, 4, 5, 6, 7, 8, 9, 10].map((p) => (
                    <option key={p} value={p}>P{p}</option>
                  ))}
                </select>
              </label>
            </div>
          ))}
        </div>
      )}

      {populatedSettlements.some((s) => s.totalPopulation > 0) && (
        <div style={{ display: 'grid', gap: '0.4rem', padding: '0.5rem', borderRadius: 4, border: '1px solid #1a3346' }}>
          <span className="inspector-eyebrow">Relocate Crew Cohort</span>
          <div style={{ display: 'grid', gap: '0.4rem', gridTemplateColumns: 'repeat(auto-fit, minmax(130px, 1fr))' }}>
            <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
              <span>Origin Habitat</span>
              <select className="shell-select" value={activeOriginFac} onChange={(e) => setOriginFacId(e.target.value)} disabled={busy}>
                {populatedSettlements.filter((s) => s.totalPopulation > 0).map((s) => (
                  <option key={s.facilityId} value={s.facilityId}>{s.facilityName}</option>
                ))}
              </select>
            </label>
            <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
              <span>Dest Body ID</span>
              <input className="shell-input" value={destBodyId} onChange={(e) => setDestBodyId(e.target.value)} disabled={busy} />
            </label>
            <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
              <span>Dest Facility ID</span>
              <input className="shell-input" value={destFacId} onChange={(e) => setDestFacId(e.target.value)} disabled={busy} />
            </label>
            <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
              <span>Skill</span>
              <select className="shell-select" value={skillTier} onChange={(e) => setSkillTier(e.target.value as 'General' | 'Technician' | 'Engineer')} disabled={busy}>
                <option value="General">General</option>
                <option value="Technician">Technician</option>
                <option value="Engineer">Engineer</option>
              </select>
            </label>
            <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
              <span>Headcount</span>
              <input className="shell-input" type="number" min={1} max={100} value={count} onChange={(e) => setCount(e.target.value)} disabled={busy} />
            </label>
          </div>
          <button
            type="button"
            className="shell-btn shell-btn-primary"
            disabled={busy || running || !activeOriginFac}
            onClick={() => void handleRelocate()}
          >
            Embark Crew Transfer
          </button>
        </div>
      )}

      {pop.passengerTransfers.length > 0 && (
        <div style={{ display: 'grid', gap: '0.25rem' }}>
          <span className="inspector-eyebrow">Passenger Transfers</span>
          {pop.passengerTransfers.map((t) => (
            <div key={t.transferId} className="muted" style={{ fontSize: '0.78rem', padding: '0.35rem 0.5rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.55)' }}>
              <strong>[{t.state}]</strong> {t.count} {t.skillTier} · {t.originBodyId} → {t.destinationBodyId} — {t.statusMessage}
            </div>
          ))}
        </div>
      )}
    </div>
  )
}
