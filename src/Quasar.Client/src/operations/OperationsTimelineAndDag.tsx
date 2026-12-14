import { useMemo, useState } from 'react'
import type {
  OperationDryRunReport,
  OperationMission,
} from './operationsApi.ts'

const TICKS_PER_HOUR = 36_000_000_000

function formatRelHours(ticks: number, originTicks: number): string {
  const hrs = (ticks - originTicks) / TICKS_PER_HOUR
  if (Math.abs(hrs) >= 48) return `T+${(hrs / 24).toFixed(1)}d`
  return `T+${hrs.toFixed(1)}h`
}

export type TimelineViewProps = {
  readonly report: OperationDryRunReport
  readonly onSelectItem: (itemId: string) => void
  readonly onRefreshDryRun: () => void
  readonly busy: boolean
}

export function OperationsTimelineView({
  report,
  onSelectItem,
  onRefreshDryRun,
  busy,
}: TimelineViewProps) {
  const [zoomHours, setZoomHours] = useState<number>(48)

  const origin = report.evaluatedAtTicks
  const naturalSpanHours = Math.max(6, report.projectedDurationHours * 1.1)
  const displaySpanHours = Math.max(6, Math.min(240, zoomHours > 0 ? zoomHours : naturalSpanHours))
  const spanTicks = displaySpanHours * TICKS_PER_HOUR

  const tickMarks = useMemo(() => {
    const marks: { pct: number; label: string }[] = []
    const steps = 4
    for (let i = 0; i <= steps; i++) {
      const h = (displaySpanHours * i) / steps
      marks.push({
        pct: (i / steps) * 100,
        label: h >= 48 ? `+${(h / 24).toFixed(1)}d` : `+${h.toFixed(0)}h`,
      })
    }
    return marks
  }, [displaySpanHours])

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '0.6rem' }}>
      <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.4rem' }}>
        <div>
          <strong style={{ fontSize: '0.92rem' }}>{report.title}</strong>
          <div className="muted" style={{ fontSize: '0.78rem' }}>
            {report.executiveSummary}
          </div>
        </div>
        <div style={{ display: 'flex', gap: '0.35rem', alignItems: 'center', flexWrap: 'wrap' }}>
          <label className="muted" style={{ fontSize: '0.74rem' }}>
            Horizon:
          </label>
          <select
            className="ops-select"
            style={{ width: 'auto', minHeight: '32px' }}
            value={zoomHours}
            onChange={(e) => setZoomHours(Number(e.target.value))}
          >
            <option value={12}>12 hours</option>
            <option value={24}>24 hours</option>
            <option value={48}>48 hours</option>
            <option value={96}>4 days</option>
            <option value={168}>7 days</option>
          </select>
          <button type="button" className="shell-btn" disabled={busy} onClick={onRefreshDryRun}>
            Re-run Dry Forecast
          </button>
        </div>
      </div>

      {report.warnings.length > 0 && (
        <div style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem' }}>
          {report.warnings.map((w) => (
            <div
              key={w.conflictId}
              className="ops-blocker-chain"
              style={{
                borderColor: w.severity === 'Critical' ? '#a03b4b' : '#967028',
                background: w.severity === 'Critical' ? '#251218' : '#231b0d',
              }}
            >
              <div className="ops-row-head">
                <strong style={{ fontSize: '0.82rem' }}>
                  {w.kind === 'AssetDoubleBooked' ? '⚠ Asset Conflict' : '⚠ Bottleneck Forecast'}:{' '}
                  {w.subjectLabel}
                </strong>
                <span className={`ops-tag ${w.severity === 'Critical' ? 'critical' : 'warn'}`}>
                  {w.severity}
                </span>
              </div>
              <div style={{ fontSize: '0.78rem', color: '#d7e6f2' }}>{w.explanation}</div>
            </div>
          ))}
        </div>
      )}

      <div className="ops-gantt-wrap">
        <div className="ops-gantt-row" style={{ borderBottom: '1px solid #2c4a62' }}>
          <div className="muted" style={{ fontSize: '0.72rem', textTransform: 'uppercase' }}>
            Mission / Queue
          </div>
          <div style={{ position: 'relative', height: '18px' }}>
            {tickMarks.map((m) => (
              <span
                key={m.label}
                className="muted"
                style={{
                  position: 'absolute',
                  left: `${m.pct}%`,
                  transform: m.pct === 100 ? 'translateX(-100%)' : m.pct === 0 ? 'none' : 'translateX(-50%)',
                  fontSize: '0.68rem',
                }}
              >
                {m.label}
              </span>
            ))}
          </div>
        </div>

        {report.timelineBars.length === 0 ? (
          <p className="muted" style={{ fontSize: '0.82rem', margin: '0.6rem 0 0' }}>
            No scheduled missions or order queues yet. Deploy a template or click &ldquo;Deploy Sample Luna
            Operation&rdquo; to populate the timeline.
          </p>
        ) : (
          report.timelineBars.map((bar) => {
            const leftPct = Math.max(0, Math.min(96, ((bar.startTicks - origin) / spanTicks) * 100))
            const rawWidthPct = ((bar.endTicks - bar.startTicks) / spanTicks) * 100
            const widthPct = Math.max(4, Math.min(100 - leftPct, rawWidthPct))
            return (
              <div key={bar.itemId} className="ops-gantt-row">
                <div style={{ minWidth: 0 }}>
                  <div
                    style={{
                      fontSize: '0.8rem',
                      fontWeight: 600,
                      whiteSpace: 'nowrap',
                      overflow: 'hidden',
                      textOverflow: 'ellipsis',
                    }}
                    title={bar.label}
                  >
                    {bar.label}
                  </div>
                  <div className="muted" style={{ fontSize: '0.69rem' }}>
                    {bar.organizationName} · {bar.state}
                  </div>
                </div>
                <div className="ops-gantt-track">
                  <div
                    role="button"
                    tabIndex={0}
                    className={`ops-gantt-bar${bar.hasConflict ? ' conflict' : ''}`}
                    style={{ left: `${leftPct}%`, width: `${widthPct}%` }}
                    title={`${bar.label}: ${formatRelHours(bar.startTicks, origin)} → ${formatRelHours(bar.endTicks, origin)}\n${bar.summary}`}
                    onClick={() => onSelectItem(bar.itemId)}
                    onKeyDown={(e) => {
                      if (e.key === 'Enter' || e.key === ' ') onSelectItem(bar.itemId)
                    }}
                  >
                    {bar.hasConflict ? '⚠ ' : ''}
                    {formatRelHours(bar.startTicks, origin)}→{formatRelHours(bar.endTicks, origin)}
                  </div>
                </div>
              </div>
            )
          })
        )}
      </div>
    </div>
  )
}

export type DagAndRelayViewProps = {
  readonly missions: readonly OperationMission[]
  readonly selectedMissionId: string | null
  readonly onSelectMission: (missionId: string) => void
}

export function OperationsDagAndRelayView({
  missions,
  selectedMissionId,
  onSelectMission,
}: DagAndRelayViewProps) {
  // Compute topological depth columns for a clean left-to-right SVG dependency DAG
  const layout = useMemo(() => {
    const byId = new Map(missions.map((m) => [m.missionId, m]))
    const depthCache = new Map<string, number>()

    const getDepth = (id: string, stack = new Set<string>()): number => {
      if (depthCache.has(id)) return depthCache.get(id)!
      if (stack.has(id)) return 0
      stack.add(id)
      const m = byId.get(id)
      let d = 0
      if (m) {
        for (const dep of m.dependsOnMissionIds) {
          if (byId.has(dep)) d = Math.max(d, getDepth(dep, stack) + 1)
        }
      }
      depthCache.set(id, d)
      return d
    }

    const cols = new Map<number, OperationMission[]>()
    for (const m of missions) {
      const d = getDepth(m.missionId)
      const list = cols.get(d) ?? []
      list.push(m)
      cols.set(d, list)
    }

    const nodeW = 205
    const nodeH = 74
    const colGap = 62
    const rowGap = 24
    const nodes: {
      mission: OperationMission
      x: number
      y: number
    }[] = []
    const pos = new Map<string, { x: number; y: number }>()

    const sortedCols = [...cols.keys()].sort((a, b) => a - b)
    let maxRows = 1
    for (const colIdx of sortedCols) {
      const colItems = cols.get(colIdx) ?? []
      maxRows = Math.max(maxRows, colItems.length)
      colItems.forEach((m, rowIdx) => {
        const x = 18 + colIdx * (nodeW + colGap)
        const y = 18 + rowIdx * (nodeH + rowGap)
        nodes.push({ mission: m, x, y })
        pos.set(m.missionId, { x, y })
      })
    }

    const edges: { fromX: number; fromY: number; toX: number; toY: number; label: string; key: string }[] = []
    for (const m of missions) {
      const to = pos.get(m.missionId)
      if (!to) continue
      for (const depId of m.dependsOnMissionIds) {
        const from = pos.get(depId)
        if (!from) continue
        edges.push({
          key: `${depId}->${m.missionId}`,
          fromX: from.x + nodeW,
          fromY: from.y + nodeH / 2,
          toX: to.x,
          toY: to.y + nodeH / 2,
          label: m.activationCondition.kind,
        })
      }
    }

    const width = Math.max(520, 36 + Math.max(1, sortedCols.length) * (nodeW + colGap))
    const height = Math.max(180, 36 + maxRows * (nodeH + rowGap))
    return { nodes, edges, width, height, nodeW, nodeH }
  }, [missions])

  const relayMissions = useMemo(
    () => missions.filter((m) => m.kind === 'IntermodalRelay' || m.relayLegs.length > 0),
    [missions],
  )

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '0.8rem' }}>
      <div>
        <div className="ops-pane-title" style={{ marginBottom: '0.35rem' }}>
          Operations Dependency Graph (CMO Phase Triggers)
        </div>
        {missions.length === 0 ? (
          <p className="muted" style={{ fontSize: '0.82rem', margin: 0 }}>
            No missions in scope yet. Create missions with dependencies to visualize their execution graph.
          </p>
        ) : (
          <div style={{ overflowX: 'auto', border: '1px solid #1e3548', borderRadius: '5px', background: '#07111a' }}>
            <svg width={layout.width} height={layout.height} role="img" aria-label="Mission dependency graph">
              <defs>
                <marker id="ops-arrow" markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto">
                  <path d="M0,0 L8,4 L0,8 Z" fill="#69e2f4" />
                </marker>
              </defs>
              {layout.edges.map((e) => {
                const midX = (e.fromX + e.toX) / 2
                return (
                  <g key={e.key}>
                    <path
                      d={`M ${e.fromX} ${e.fromY} C ${midX} ${e.fromY}, ${midX} ${e.toY}, ${e.toX} ${e.toY}`}
                      fill="none"
                      stroke="#4da9cb"
                      strokeWidth={2}
                      markerEnd="url(#ops-arrow)"
                    />
                    <text x={midX} y={(e.fromY + e.toY) / 2 - 6} fill="#93bed8" fontSize="10" textAnchor="middle">
                      {e.label}
                    </text>
                  </g>
                )
              })}
              {layout.nodes.map(({ mission, x, y }) => {
                const isSelected = mission.missionId === selectedMissionId
                const stroke =
                  mission.state === 'Blocked'
                    ? '#ff7b8a'
                    : mission.state === 'Active'
                      ? '#6ee7b7'
                      : mission.state === 'Satisfied' || mission.state === 'Completed'
                        ? '#69e2f4'
                        : '#f4bf5b'
                return (
                  <g
                    key={mission.missionId}
                    transform={`translate(${x}, ${y})`}
                    style={{ cursor: 'pointer' }}
                    onClick={() => onSelectMission(mission.missionId)}
                  >
                    <rect
                      width={layout.nodeW}
                      height={layout.nodeH}
                      rx={6}
                      fill={isSelected ? '#153951' : '#0d1e2d'}
                      stroke={isSelected ? '#69e2f4' : stroke}
                      strokeWidth={isSelected ? 2.2 : 1.4}
                    />
                    <text x={10} y={20} fill="#eff7fd" fontSize="12" fontWeight="600">
                      {mission.name.length > 26 ? `${mission.name.slice(0, 25)}…` : mission.name}
                    </text>
                    <text x={10} y={38} fill="#96b7cf" fontSize="10">
                      {mission.kind} · {mission.fidelityMode}
                    </text>
                    <text x={10} y={55} fill={stroke} fontSize="10" fontWeight="600">
                      {mission.state} · {Math.round(mission.progressFraction * 100)}% · {mission.autonomyMode}
                    </text>
                  </g>
                )
              })}
            </svg>
          </div>
        )}
      </div>

      <div>
        <div className="ops-pane-title" style={{ marginBottom: '0.35rem' }}>
          Multi-Domain Intermodal Relay Chains (Bottleneck Leg Analysis)
        </div>
        {relayMissions.length === 0 ? (
          <p className="muted" style={{ fontSize: '0.82rem', margin: 0 }}>
            No Intermodal Relay missions configured yet. Deploy the &ldquo;Surface-to-Orbit Propellant Relay&rdquo;
            template to coordinate Land → Spaceport → Orbital legs under one mission.
          </p>
        ) : (
          <div style={{ display: 'flex', flexDirection: 'column', gap: '0.6rem' }}>
            {relayMissions.map((m) => (
              <div
                key={m.missionId}
                className="shell-card"
                style={{ padding: '0.6rem 0.7rem', display: 'flex', flexDirection: 'column', gap: '0.45rem' }}
              >
                <div className="ops-row-head">
                  <strong>{m.name}</strong>
                  <div style={{ display: 'flex', gap: '0.3rem' }}>
                    <span className="ops-tag">{m.commodityId ?? 'Multi-Cargo'}</span>
                    <span className={`ops-tag ${m.state === 'Active' ? 'active' : 'scheduled'}`}>{m.state}</span>
                  </div>
                </div>
                {m.relayLegs.length === 0 ? (
                  <div className="muted" style={{ fontSize: '0.78rem' }}>
                    Relay legs will populate once origin, spaceport, and orbital dock facilities are bound.
                  </div>
                ) : (
                  <div className="ops-relay-pipeline">
                    {m.relayLegs.map((leg) => (
                      <div
                        key={leg.legId}
                        className={`ops-relay-leg${leg.isBottleneck ? ' bottleneck' : ''}`}
                      >
                        <div className="ops-row-head">
                          <span style={{ fontSize: '0.76rem', fontWeight: 700 }}>
                            Leg {leg.sequence} · {leg.domain}
                          </span>
                          {leg.isBottleneck && <span className="ops-tag warn">Bottleneck</span>}
                        </div>
                        <div style={{ fontSize: '0.8rem', color: '#e6f3fc' }}>{leg.label}</div>
                        <div className="muted" style={{ fontSize: '0.73rem' }}>
                          Est. {(leg.estimatedThroughputKgPerDay / 1000).toFixed(1)} t/day · Buffer{' '}
                          {(leg.bufferStockKg / 1000).toFixed(1)} t
                        </div>
                        <div style={{ fontSize: '0.72rem', color: leg.isBottleneck ? '#ffd57a' : '#8ed1f0' }}>
                          {leg.status}: {leg.statusMessage}
                        </div>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  )
}
