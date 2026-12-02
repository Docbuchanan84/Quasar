import { formatTime, type Trajectory } from './lab'

type Phase = { label: string; kind: 'plain' | 'powered' | 'brake'; start: bigint; end: bigint }

function tick(value: string | null | undefined) {
  return value && /^\d+$/.test(value) ? BigInt(value) : null
}

function burnPhase(schedule: NonNullable<Trajectory['burnSchedule']>, phase: string, label: string, kind: Phase['kind']): Phase | null {
  const burn = schedule.find((entry) => entry.phase === phase)
  const start = tick(burn?.startTicks)
  if (!burn || start === null || !Number.isFinite(burn.durationSeconds) || burn.durationSeconds <= 0) return null
  const duration = Math.round(burn.durationSeconds * 10_000_000)
  if (!Number.isSafeInteger(duration)) return null
  return { label, kind, start, end: start + BigInt(duration) }
}

export default function SpacecraftTimeline({ trajectory, arrivalTicks, elapsedTicks }: {
  trajectory: Trajectory
  arrivalTicks: string
  elapsedTicks: string
}) {
  const schedule = trajectory.burnSchedule
  const start = tick(trajectory.departureTicks)
  const end = tick(trajectory.arrivalTicks)
  const now = tick(elapsedTicks)
  if (!schedule || schedule.length !== 2 || start === null || end === null || now === null
      || end <= start || end !== tick(arrivalTicks) || now < start || now >= end) return null

  const departure = burnPhase(schedule, 'Departure', 'Departure burn', 'powered')
  const braking = burnPhase(schedule, 'Braking', 'Braking burn', 'brake')
  if (!departure || !braking || departure.start < start || departure.end <= departure.start
      || braking.start < departure.end || braking.end <= braking.start || braking.end !== end) return null

  const phases: Phase[] = [
    { label: 'Initial coast', kind: 'plain', start, end: departure.start },
    departure,
    { label: 'Transfer coast', kind: 'plain', start: departure.end, end: braking.start },
    braking,
  ]
  const visiblePhases = phases.filter((phase) => phase.end > phase.start)
  const current = visiblePhases.find((phase) => now >= phase.start && now < phase.end)
  const next = [departure, braking].find((phase) => phase.start > now)
  const percent = (duration: bigint) => Number(duration) / Number(end - start) * 100
  const reserve = trajectory.brakingMarginKg

  return (
    <section className="spacecraft-timeline" aria-label="Committed flight plan">
      <p><strong>Flight plan</strong> · {current?.label}</p>
      <div className="spacecraft-timeline-track" aria-hidden="true">
        {visiblePhases.map((phase) => <span key={phase.label}
          className={`spacecraft-timeline-segment ${phase.kind}`}
          style={{ flexBasis: `${percent(phase.end - phase.start)}%` }} />)}
        {visiblePhases.filter((phase) => phase.kind !== 'plain' && percent(phase.end - phase.start) < 1)
          .map((phase) => <span key={phase.label} className={`spacecraft-timeline-burn-tick ${phase.kind}`}
            style={{ left: `${percent(phase.start - start)}%` }} />)}
        <span className="spacecraft-timeline-marker" style={{ left: `${percent(now - start)}%` }} />
      </div>
      <ul className="spacecraft-timeline-labels">
        {visiblePhases.map((phase) => <li key={phase.label} className={phase.kind}
          title={`${formatTime(phase.start.toString())} – ${formatTime(phase.end.toString())}`}>{phase.label}</li>)}
      </ul>
      <p>Next · {next?.label ?? 'Arrival'} {formatTime((next?.start ?? end).toString())}</p>
      {typeof reserve === 'number' && Number.isFinite(reserve) && reserve >= 0 && (
        <p>Projected propellant at arrival · {reserve.toLocaleString(undefined, { maximumFractionDigits: 2 })} kg</p>
      )}
    </section>
  )
}
