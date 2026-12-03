import { useCallback, useId, useLayoutEffect, useRef, type KeyboardEvent, type PointerEvent } from 'react'
import { formatReadout } from './inspectorTelemetry'
import { formatTime, type Trajectory } from './lab'
import './spacecraft-timeline.css'

type Phase = { label: string; kind: 'plain' | 'powered' | 'brake'; start: bigint; end: bigint }
type Drag = { id: number; x: number; y: number; scroll: number; axis?: 'horizontal' | 'vertical' }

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

function phaseDuration(ticks: bigint) {
  const wholeSeconds = ticks / 10_000_000n
  const partial = (ticks % 10_000_000n).toString().padStart(7, '0').replace(/0+$/, '')
  const exact = partial ? `${wholeSeconds}.${partial}` : wholeSeconds.toString()
  const dateTime = `PT${exact}S`
  if (wholeSeconds < 60n) {
    return { dateTime, exact, text: formatReadout(Number(exact), 's', 2) }
  }

  const days = wholeSeconds / 86400n
  const hours = (wholeSeconds / 3600n) % 24n
  const minutes = (wholeSeconds / 60n) % 60n
  const seconds = wholeSeconds % 60n
  const units = [
    days > 0n ? `${days}d` : '',
    hours > 0n ? `${hours}h` : '',
    minutes > 0n ? `${minutes}m` : '',
    seconds > 0n ? `${seconds}s` : '',
  ]
  return { dateTime, exact, text: units.filter(Boolean).join(' ') }
}

function FlightPhaseRail({ phases, current, now }: { phases: Phase[]; current: Phase; now: bigint }) {
  const rail = useRef<HTMLDivElement>(null)
  const currentCard = useRef<HTMLLIElement>(null)
  const drag = useRef<Drag | null>(null)
  const keyboardExploring = useRef(false)
  const helpId = useId()

  const centerCurrent = useCallback((animate: boolean) => {
    const viewport = rail.current
    const card = currentCard.current
    if (!viewport || !card || drag.current || keyboardExploring.current) return
    const left = card.offsetLeft - (viewport.clientWidth - card.offsetWidth) / 2
    if (Math.abs(left - viewport.scrollLeft) < 1) return
    const behavior = animate && !matchMedia('(prefers-reduced-motion: reduce)').matches ? 'smooth' : 'auto'
    viewport.scrollTo({ left, behavior })
  }, [])

  useLayoutEffect(() => {
    centerCurrent(false)
  }, [centerCurrent, current.label, phases.length])

  useLayoutEffect(() => {
    const viewport = rail.current
    if (!viewport) return
    const resize = new ResizeObserver(() => centerCurrent(false))
    resize.observe(viewport)
    return () => resize.disconnect()
  }, [centerCurrent])

  function beginDrag(event: PointerEvent<HTMLDivElement>) {
    if (event.button !== 0 || !event.isPrimary || drag.current) return
    const viewport = event.currentTarget
    keyboardExploring.current = false
    // Cancel an earlier smooth return at its actual offset so the new gesture starts there.
    const scroll = viewport.scrollLeft
    viewport.scrollTo({ left: scroll, behavior: 'auto' })
    drag.current = { id: event.pointerId, x: event.clientX, y: event.clientY, scroll }
    viewport.setPointerCapture(event.pointerId)
  }

  function moveDrag(event: PointerEvent<HTMLDivElement>) {
    const gesture = drag.current
    if (gesture?.id !== event.pointerId) return
    const dx = event.clientX - gesture.x
    const dy = event.clientY - gesture.y
    if (!gesture.axis && Math.max(Math.abs(dx), Math.abs(dy)) > 6) {
      gesture.axis = Math.abs(dx) > Math.abs(dy) ? 'horizontal' : 'vertical'
    }
    if (gesture.axis === 'horizontal') event.currentTarget.scrollLeft = gesture.scroll - dx
  }

  function endDrag(event: PointerEvent<HTMLDivElement>) {
    if (drag.current?.id !== event.pointerId) return
    drag.current = null
    centerCurrent(true)
  }

  function handleKey(event: KeyboardEvent<HTMLDivElement>) {
    if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
      event.preventDefault()
      keyboardExploring.current = true
      const distance = currentCard.current?.offsetWidth ?? event.currentTarget.clientWidth
      event.currentTarget.scrollBy({ left: event.key === 'ArrowLeft' ? -distance : distance })
    } else if (event.key === 'Home' || event.key === 'Escape') {
      event.preventDefault()
      keyboardExploring.current = false
      centerCurrent(true)
    }
  }

  return (
    <>
      <div className="spacecraft-phase-rail" ref={rail} tabIndex={0} role="region"
        aria-label="Flight phases" aria-describedby={helpId}
        onPointerDown={beginDrag} onPointerMove={moveDrag}
        onPointerUp={endDrag} onPointerCancel={endDrag} onLostPointerCapture={endDrag}
        onKeyDown={handleKey} onBlur={() => {
          keyboardExploring.current = false
          centerCurrent(true)
        }}>
        <ol>
          {phases.map((phase) => {
            const isCurrent = phase === current
            const duration = phaseDuration(phase.end - phase.start)
            return (
              <li key={phase.label} className={`spacecraft-phase-card ${phase.kind}`}
                ref={isCurrent ? currentCard : undefined} aria-current={isCurrent ? 'step' : undefined}>
                <strong>{phase.label}</strong>
                <time dateTime={duration.dateTime} title={`${duration.exact} seconds`}>{duration.text}</time>
                {isCurrent && (
                  <progress aria-label={`${phase.label} progress`}
                    value={Number(now - phase.start) / Number(phase.end - phase.start)} max={1} />
                )}
              </li>
            )
          })}
        </ol>
      </div>
      <p className="spacecraft-phase-help" id={helpId}>Swipe or drag to explore<span className="spacecraft-phase-keyboard-help">. Use Left or Right to browse and Home or Escape to return to the current phase</span>.</p>
    </>
  )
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
  if (!current) return null
  const next = visiblePhases.find((phase) => phase.start > now)
  const percent = (duration: bigint) => Number(duration) / Number(end - start) * 100
  const reserve = trajectory.brakingMarginKg

  return (
    <section className="spacecraft-timeline" aria-label="Committed flight plan">
      <div className="spacecraft-timeline-heading">
        <strong>Flight plan</strong>
        <span className="spacecraft-phase-now">Now · {current.label} · {formatTime(now.toString())}</span>
      </div>
      <div className="spacecraft-timeline-track" aria-hidden="true">
        {visiblePhases.map((phase) => <span key={phase.label}
          className={`spacecraft-timeline-segment ${phase.kind}`}
          style={{ flexBasis: `${percent(phase.end - phase.start)}%` }} />)}
        {visiblePhases.filter((phase) => phase.kind !== 'plain' && percent(phase.end - phase.start) < 1)
          .map((phase) => <span key={phase.label} className={`spacecraft-timeline-burn-tick ${phase.kind}`}
            style={{ left: `${percent(phase.start - start)}%` }} />)}
        <span className="spacecraft-timeline-marker" style={{ left: `${percent(now - start)}%` }} />
      </div>
      <FlightPhaseRail phases={visiblePhases} current={current} now={now} />
      <p>Next · {next?.label ?? 'Arrival'} {formatTime((next?.start ?? end).toString())}</p>
      {typeof reserve === 'number' && Number.isFinite(reserve) && reserve >= 0 && (
        <p>Projected propellant at arrival · {formatReadout(reserve, 'kg', 2)}</p>
      )}
    </section>
  )
}
