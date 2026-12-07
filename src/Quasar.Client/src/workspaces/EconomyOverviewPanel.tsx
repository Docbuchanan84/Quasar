import { useEffect, useMemo, useState } from 'react'
import type { UniverseMode } from '../galaxy-lab/universeApi.ts'
import type { CampaignFamily, GlobalObjectRef } from '../map-multiscale/types.ts'
import {
  shellApi,
  type BodyEconomyEntryView,
  type CommodityBalanceEntryView,
  type EconomyAlertView,
  type EconomyOverviewView,
} from '../shell/shellApi.ts'

export type EconomyOverviewPanelProps = {
  readonly family: CampaignFamily
  readonly seededInstanceId?: string
  readonly seededRevision?: number
  readonly seededAtTicks?: string
  readonly observerMode: UniverseMode
  readonly observerId: string
  readonly onOpenTarget: (ref: GlobalObjectRef) => void
  readonly onOpenEngineering: () => void
  readonly onBackToMap: () => void
}

function formatMass(kg: number): string {
  const abs = Math.abs(kg)
  if (abs >= 1_000_000) return `${(kg / 1_000_000).toFixed(2)} kt`
  if (abs >= 1_000) return `${(kg / 1_000).toFixed(1)} t`
  return `${kg.toFixed(0)} kg`
}

function formatSignedRate(kgPerDay: number): string {
  if (Math.abs(kgPerDay) < 0.05) return '0 kg/d'
  const sign = kgPerDay > 0 ? '+' : ''
  return `${sign}${formatMass(kgPerDay)}/d`
}

function formatPower(kw: number): string {
  if (Math.abs(kw) >= 1_000) return `${(kw / 1_000).toFixed(2)} MW`
  return `${kw.toFixed(0)} kW`
}

function formatBodyLabel(bodyId: string): string {
  return bodyId
    .replace(/^(planet|moon|station|dwarf|asteroid)-/, '')
    .split('-')
    .map((part) => (part.length > 0 ? part[0].toUpperCase() + part.slice(1) : part))
    .join(' ')
}

function severityColor(severity: string): string {
  if (severity === 'Critical') return '#ff7b8a'
  if (severity === 'Warning') return '#f4bf5b'
  return '#7cc4ff'
}

function statusBadgeStyle(status: string): { color: string; borderColor: string } {
  if (status === 'Exhausted') return { color: '#ff8a98', borderColor: 'rgba(255, 123, 138, 0.5)' }
  if (status === 'Deficit') return { color: '#f7c86b', borderColor: 'rgba(244, 191, 91, 0.5)' }
  if (status === 'Surplus') return { color: '#6ee7b7', borderColor: 'rgba(110, 231, 183, 0.45)' }
  return { color: '#9ab9d1', borderColor: 'rgba(154, 185, 209, 0.35)' }
}

type FilterTab = 'all' | 'alerts' | 'commodities' | 'bodies'

export default function EconomyOverviewPanel({
  family,
  seededInstanceId,
  seededRevision,
  seededAtTicks,
  observerMode,
  observerId,
  onOpenTarget,
  onOpenEngineering,
  onBackToMap,
}: EconomyOverviewPanelProps) {
  const [overview, setOverview] = useState<EconomyOverviewView | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [filterTab, setFilterTab] = useState<FilterTab>('all')
  const [commodityFilter, setCommodityFilter] = useState<'all' | 'deficits' | 'surplus'>('all')
  const [expandedBodyKey, setExpandedBodyKey] = useState<string | null>(null)

  useEffect(() => {
    if (family !== 'seeded' || !seededInstanceId) return
    const controller = new AbortController()
    void shellApi.getEconomySummary(observerMode, observerId, controller.signal).then(
      (res) => {
        if (!controller.signal.aborted) {
          setOverview(res)
          setError(null)
        }
      },
      (err: unknown) => {
        if (!controller.signal.aborted) {
          setError(err instanceof Error ? err.message : 'Unable to load economy overview.')
        }
      },
    )
    return () => controller.abort()
  }, [family, seededInstanceId, seededRevision, seededAtTicks, observerMode, observerId])

  const filteredCommodities = useMemo<readonly CommodityBalanceEntryView[]>(() => {
    const list = overview?.summary.commodities ?? []
    if (commodityFilter === 'deficits') {
      return list.filter((c) => c.status === 'Deficit' || c.status === 'Exhausted')
    }
    if (commodityFilter === 'surplus') {
      return list.filter((c) => c.status === 'Surplus')
    }
    return list
  }, [overview, commodityFilter])

  const jumpToBody = (systemId: string, bodyId: string) => {
    onOpenTarget({ kind: 'body', systemId, bodyId })
  }

  if (family !== 'seeded') {
    return (
      <div className="shell-page">
        <div className="shell-card">
          <div className="shell-row">
            <div>
              <span className="inspector-eyebrow">Economy Overview</span>
              <h2 style={{ margin: '0.15rem 0 0', fontSize: '1.15rem' }}>Seeded Campaign Required</h2>
            </div>
            <button type="button" className="shell-btn" onClick={onBackToMap}>
              ← Back to Map
            </button>
          </div>
          <p className="muted" style={{ margin: 0, fontSize: '0.84rem' }}>
            Multi-scale industrial, logistics, population, and resource management summaries are available in seeded
            campaigns (such as Sol Industrialization).
          </p>
        </div>
      </div>
    )
  }

  const empire = overview?.summary.empire
  const alerts: readonly EconomyAlertView[] = overview?.summary.alerts ?? []
  const bodies: readonly BodyEconomyEntryView[] = overview?.summary.bodies ?? []
  const powerMarginKw = empire ? empire.totalPowerGeneratedKw - empire.totalPowerDemandedKw : 0

  return (
    <div className="shell-page" style={{ display: 'flex', flexDirection: 'column', gap: '0.75rem' }}>
      {/* Header & Section Filter */}
      <div className="shell-card" style={{ display: 'flex', flexDirection: 'column', gap: '0.6rem' }}>
        <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.5rem' }}>
          <div>
            <span className="inspector-eyebrow">Multi-Scale Economy &amp; Logistics</span>
            <h2 style={{ margin: '0.15rem 0 0', fontSize: '1.2rem' }}>Empire Industrial Overview</h2>
          </div>
          <div style={{ display: 'flex', gap: '0.4rem', flexWrap: 'wrap' }}>
            <button type="button" className="shell-btn" onClick={onOpenEngineering}>
              Engineering &amp; Tech
            </button>
            <button type="button" className="shell-btn" onClick={onBackToMap}>
              ← Back to Map
            </button>
          </div>
        </div>

        {error && (
          <div className="shell-error" role="alert">
            <span>{error}</span>
          </div>
        )}

        {/* Empire KPI Strip */}
        {empire ? (
          <div
            style={{
              display: 'grid',
              gridTemplateColumns: 'repeat(auto-fit, minmax(135px, 1fr))',
              gap: '0.45rem',
            }}
          >
            <div className="shell-card" style={{ padding: '0.55rem 0.65rem' }}>
              <div className="muted" style={{ fontSize: '0.7rem', textTransform: 'uppercase' }}>
                Bodies / Facilities
              </div>
              <div style={{ fontSize: '1.05rem', fontWeight: 700, marginTop: '0.15rem' }}>
                {empire.totalBodies} · {empire.totalFacilities}
              </div>
              <div className="muted" style={{ fontSize: '0.7rem' }}>
                {empire.totalExtractionSites} extractors · {empire.totalSystems} sys
              </div>
            </div>

            <div className="shell-card" style={{ padding: '0.55rem 0.65rem' }}>
              <div className="muted" style={{ fontSize: '0.7rem', textTransform: 'uppercase' }}>
                Population
              </div>
              <div style={{ fontSize: '1.05rem', fontWeight: 700, marginTop: '0.15rem' }}>
                {empire.totalPopulation.toLocaleString()}
              </div>
              <div className="muted" style={{ fontSize: '0.7rem' }}>
                Staffed colonists &amp; crew
              </div>
            </div>

            <div className="shell-card" style={{ padding: '0.55rem 0.65rem' }}>
              <div className="muted" style={{ fontSize: '0.7rem', textTransform: 'uppercase' }}>
                Grid Power
              </div>
              <div
                style={{
                  fontSize: '1.05rem',
                  fontWeight: 700,
                  marginTop: '0.15rem',
                  color: powerMarginKw >= 0 ? '#6ee7b7' : '#ff8a98',
                }}
              >
                {formatPower(empire.totalPowerGeneratedKw)}
              </div>
              <div className="muted" style={{ fontSize: '0.7rem' }}>
                Demand {formatPower(empire.totalPowerDemandedKw)}
              </div>
            </div>

            <div className="shell-card" style={{ padding: '0.55rem 0.65rem' }}>
              <div className="muted" style={{ fontSize: '0.7rem', textTransform: 'uppercase' }}>
                Active Logistics
              </div>
              <div style={{ fontSize: '1.05rem', fontWeight: 700, marginTop: '0.15rem' }}>
                {empire.activeTransportOrders + empire.activeCorridors + empire.activeSpaceportTransfers}
              </div>
              <div className="muted" style={{ fontSize: '0.7rem' }}>
                {empire.activeTransportOrders} hauls · {empire.activeCorridors} corridors ·{' '}
                {empire.activeSpaceportTransfers} orbit
              </div>
            </div>

            <div className="shell-card" style={{ padding: '0.55rem 0.65rem' }}>
              <div className="muted" style={{ fontSize: '0.7rem', textTransform: 'uppercase' }}>
                Research &amp; Tech
              </div>
              <div style={{ fontSize: '1.05rem', fontWeight: 700, marginTop: '0.15rem' }}>
                {empire.unlockedTechCount}/{empire.totalTechCount}
              </div>
              <div className="muted" style={{ fontSize: '0.7rem' }}>
                {empire.activeResearchOrders} active projects
              </div>
            </div>

            <div className="shell-card" style={{ padding: '0.55rem 0.65rem' }}>
              <div className="muted" style={{ fontSize: '0.7rem', textTransform: 'uppercase' }}>
                Bottlenecks
              </div>
              <div
                style={{
                  fontSize: '1.05rem',
                  fontWeight: 700,
                  marginTop: '0.15rem',
                  color: empire.bottleneckCount > 0 ? '#f4bf5b' : '#6ee7b7',
                }}
              >
                {empire.bottleneckCount}
              </div>
              <div className="muted" style={{ fontSize: '0.7rem' }}>
                {alerts.length} active alerts
              </div>
            </div>
          </div>
        ) : (
          !error && (
            <p className="muted" style={{ margin: 0, fontSize: '0.84rem' }}>
              Loading sparse empire economy summary…
            </p>
          )
        )}

        {/* Section Filter Chips */}
        <div className="nav-chips" role="tablist" aria-label="Economy overview sections">
          {(
            [
              ['all', 'All Sections'],
              ['alerts', `Alerts (${alerts.length})`],
              ['commodities', `Commodities (${overview?.summary.commodities.length ?? 0})`],
              ['bodies', `Bodies (${bodies.length})`],
            ] as const
          ).map(([id, label]) => (
            <button
              key={id}
              type="button"
              role="tab"
              aria-selected={filterTab === id}
              className={`nav-chip ${filterTab === id ? 'active' : ''}`}
              onClick={() => setFilterTab(id)}
            >
              {label}
            </button>
          ))}
        </div>
      </div>

      {/* Bottleneck & Shortage Alerts */}
      {(filterTab === 'all' || filterTab === 'alerts') && (
        <section className="shell-card" style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
          <div className="shell-row">
            <h3 style={{ margin: 0, fontSize: '0.98rem' }}>Bottleneck &amp; Shortage Alerts</h3>
            <span className="muted" style={{ fontSize: '0.76rem' }}>
              {alerts.length === 0 ? 'All facilities nominal' : `${alerts.length} requiring attention`}
            </span>
          </div>
          {alerts.length === 0 ? (
            <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
              No active power, workforce, life-support, storage, or logistics bottlenecks detected.
            </p>
          ) : (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.4rem' }}>
              {alerts.map((alert, idx) => (
                <div
                  key={`${alert.systemId}-${alert.bodyId}-${alert.facilityId ?? idx}-${alert.category}`}
                  className="shell-row"
                  style={{
                    flexWrap: 'wrap',
                    gap: '0.45rem',
                    padding: '0.5rem 0.65rem',
                    borderRadius: '8px',
                    border: `1px solid ${severityColor(alert.severity)}44`,
                    background: 'rgba(14, 24, 38, 0.72)',
                  }}
                >
                  <div style={{ display: 'flex', flexDirection: 'column', gap: '0.15rem', flex: '1 1 220px' }}>
                    <div style={{ display: 'flex', gap: '0.4rem', alignItems: 'center', flexWrap: 'wrap' }}>
                      <span
                        className="shell-badge"
                        style={{ color: severityColor(alert.severity), borderColor: `${severityColor(alert.severity)}66` }}
                      >
                        {alert.severity}
                      </span>
                      <span className="shell-badge">{alert.category}</span>
                      <strong style={{ fontSize: '0.84rem' }}>{alert.facilityName}</strong>
                      <span className="muted" style={{ fontSize: '0.75rem' }}>
                        {formatBodyLabel(alert.bodyId)}
                      </span>
                    </div>
                    <span style={{ fontSize: '0.8rem', color: '#cde0ef' }}>{alert.message}</span>
                  </div>
                  <button
                    type="button"
                    className="shell-btn"
                    onClick={() => jumpToBody(alert.systemId, alert.bodyId)}
                  >
                    Inspect →
                  </button>
                </div>
              ))}
            </div>
          )}
        </section>
      )}

      {/* Commodity Balances */}
      {(filterTab === 'all' || filterTab === 'commodities') && (
        <section className="shell-card" style={{ display: 'flex', flexDirection: 'column', gap: '0.55rem' }}>
          <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.45rem' }}>
            <h3 style={{ margin: 0, fontSize: '0.98rem' }}>Commodity Balance Ledger</h3>
            <div className="nav-chips">
              {(
                [
                  ['all', 'All'],
                  ['deficits', 'Deficits'],
                  ['surplus', 'Surplus'],
                ] as const
              ).map(([id, label]) => (
                <button
                  key={id}
                  type="button"
                  className={`nav-chip ${commodityFilter === id ? 'active' : ''}`}
                  onClick={() => setCommodityFilter(id)}
                >
                  {label}
                </button>
              ))}
            </div>
          </div>

          {filteredCommodities.length === 0 ? (
            <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
              No commodities match the active filter yet.
            </p>
          ) : (
            <div style={{ overflowX: 'auto' }}>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.82rem' }}>
                <thead>
                  <tr style={{ textAlign: 'left', borderBottom: '1px solid rgba(120, 165, 200, 0.22)' }}>
                    <th style={{ padding: '0.4rem 0.5rem' }}>Commodity</th>
                    <th style={{ padding: '0.4rem 0.5rem' }}>Stored</th>
                    <th style={{ padding: '0.4rem 0.5rem' }}>Net Rate</th>
                    <th style={{ padding: '0.4rem 0.5rem' }}>Horizon</th>
                    <th style={{ padding: '0.4rem 0.5rem' }}>Status</th>
                  </tr>
                </thead>
                <tbody>
                  {filteredCommodities.map((c) => {
                    const style = statusBadgeStyle(c.status)
                    return (
                      <tr
                        key={c.commodityId}
                        style={{ borderBottom: '1px solid rgba(120, 165, 200, 0.12)' }}
                      >
                        <td style={{ padding: '0.42rem 0.5rem' }}>
                          <div style={{ fontWeight: 600 }}>{c.commodityName}</div>
                          <div className="muted" style={{ fontSize: '0.7rem' }}>
                            {c.phase} · <code>{c.commodityId}</code>
                          </div>
                        </td>
                        <td style={{ padding: '0.42rem 0.5rem', whiteSpace: 'nowrap' }}>
                          {formatMass(c.totalStoredKg)}
                        </td>
                        <td
                          style={{
                            padding: '0.42rem 0.5rem',
                            whiteSpace: 'nowrap',
                            color: c.netRateKgPerDay < -0.05 ? '#f7c86b' : c.netRateKgPerDay > 0.05 ? '#6ee7b7' : '#9ab9d1',
                          }}
                        >
                          {formatSignedRate(c.netRateKgPerDay)}
                        </td>
                        <td style={{ padding: '0.42rem 0.5rem', whiteSpace: 'nowrap' }}>
                          {c.daysOfSupply !== null ? `${c.daysOfSupply.toFixed(1)} d` : '—'}
                        </td>
                        <td style={{ padding: '0.42rem 0.5rem' }}>
                          <span className="shell-badge" style={style}>
                            {c.status}
                          </span>
                        </td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          )}
        </section>
      )}

      {/* Populated Bodies & Installations */}
      {(filterTab === 'all' || filterTab === 'bodies') && (
        <section className="shell-card" style={{ display: 'flex', flexDirection: 'column', gap: '0.55rem' }}>
          <div className="shell-row">
            <h3 style={{ margin: 0, fontSize: '0.98rem' }}>Populated Bodies &amp; Stations</h3>
            <span className="muted" style={{ fontSize: '0.76rem' }}>
              Tap a body to inspect facilities or jump to its workspace
            </span>
          </div>

          {bodies.length === 0 ? (
            <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
              No industrial facilities or extraction sites have been established yet. Open a body from the Map to
              bootstrap surface operations.
            </p>
          ) : (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
              {bodies.map((body) => {
                const bodyKey = `${body.systemId}/${body.bodyId}`
                const isExpanded = expandedBodyKey === bodyKey || bodies.length <= 3
                return (
                  <div
                    key={bodyKey}
                    style={{
                      border: '1px solid rgba(120, 165, 200, 0.22)',
                      borderRadius: '10px',
                      padding: '0.6rem 0.7rem',
                      background: 'rgba(10, 19, 31, 0.65)',
                      display: 'flex',
                      flexDirection: 'column',
                      gap: '0.45rem',
                    }}
                  >
                    <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.45rem' }}>
                      <div style={{ display: 'flex', flexDirection: 'column', gap: '0.15rem' }}>
                        <div style={{ display: 'flex', gap: '0.4rem', alignItems: 'center', flexWrap: 'wrap' }}>
                          <strong style={{ fontSize: '0.94rem' }}>{formatBodyLabel(body.bodyId)}</strong>
                          <span className="shell-badge">{body.isOrbital ? 'Orbital' : 'Surface'}</span>
                          {body.bottleneckCount > 0 && (
                            <span className="shell-badge" style={{ color: '#f4bf5b', borderColor: 'rgba(244,191,91,0.5)' }}>
                              {body.bottleneckCount} bottleneck{body.bottleneckCount === 1 ? '' : 's'}
                            </span>
                          )}
                        </div>
                        <span className="muted" style={{ fontSize: '0.76rem' }}>
                          {body.facilityCount} facilities · {body.extractionSiteCount} extractors ·{' '}
                          {body.population.toLocaleString()} pop · {formatPower(body.powerGeneratedKw)} /{' '}
                          {formatPower(body.powerDemandedKw)}
                        </span>
                      </div>

                      <div style={{ display: 'flex', gap: '0.35rem', flexWrap: 'wrap' }}>
                        {bodies.length > 3 && (
                          <button
                            type="button"
                            className="shell-btn"
                            onClick={() => setExpandedBodyKey(isExpanded ? null : bodyKey)}
                          >
                            {isExpanded ? 'Hide Facilities' : 'Facilities'}
                          </button>
                        )}
                        <button
                          type="button"
                          className="shell-btn primary"
                          onClick={() => jumpToBody(body.systemId, body.bodyId)}
                        >
                          Open Body →
                        </button>
                      </div>
                    </div>

                    {isExpanded && body.facilities.length > 0 && (
                      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))', gap: '0.4rem' }}>
                        {body.facilities.map((fac) => (
                          <div
                            key={fac.facilityId}
                            style={{
                              padding: '0.45rem 0.55rem',
                              borderRadius: '8px',
                              border: '1px solid rgba(120, 165, 200, 0.16)',
                              background: 'rgba(18, 30, 46, 0.65)',
                              fontSize: '0.78rem',
                              display: 'flex',
                              flexDirection: 'column',
                              gap: '0.18rem',
                            }}
                          >
                            <div className="shell-row" style={{ gap: '0.3rem' }}>
                              <strong>{fac.name}</strong>
                              <span className="muted">{Math.round(fac.throughputFactor * 100)}%</span>
                            </div>
                            <div className="muted" style={{ fontSize: '0.72rem' }}>
                              Power {formatPower(fac.powerGeneratedKw)} / {formatPower(fac.powerDemandedKw)} · Labor{' '}
                              {fac.laborUsed.toFixed(1)}/{fac.laborAvailable.toFixed(1)}
                              {fac.population > 0 ? ` · Pop ${fac.population}` : ''}
                            </div>
                            {fac.primaryBottleneck !== 'None' && (
                              <div style={{ fontSize: '0.72rem', color: '#f4bf5b' }}>
                                Bottleneck: {fac.primaryBottleneck}
                              </div>
                            )}
                          </div>
                        ))}
                      </div>
                    )}
                  </div>
                )
              })}
            </div>
          )}
        </section>
      )}
    </div>
  )
}
