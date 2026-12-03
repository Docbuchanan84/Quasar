import { useCallback, useId, useLayoutEffect, useRef, type CSSProperties, type KeyboardEvent, type PointerEvent } from 'react'
import { formatReadout } from './inspectorTelemetry'
import { courseColor, formatTime, type CommittedFlightPlan } from './lab'
import './spacecraft-timeline.css'

const trimStyle = { '--timeline-trim-color': courseColor('sail-trim') } as CSSProperties

type PhasePresentation = { label: string; tone: 'plain' | 'powered' | 'brake' | 'trim' }
type Phase = PhasePresentation & { start: bigint; end: bigint; angle?: number }
type Drag = {
  id: number
  x: number
  y: number
  scroll: number
  startScale: number
  endScale: number
  axis?: 'horizontal' | 'vertical'
}

function tick(value: string | null | undefined) {
  return typeof value === 'string' && /^\d{1,19}$/.test(value) ? BigInt(value) : null
}

function phasePresentation(kind: string, isSailPlan: boolean): PhasePresentation | null {
  switch (kind) {
    case 'initial-coast': return { label: 'Initial coast', tone: 'plain' }
    case 'departure-burn': return { label: 'Departure burn', tone: 'powered' }
    case 'coast': return { label: isSailPlan ? 'Feathered coast' : 'Transfer coast', tone: 'plain' }
    case 'braking-burn': return { label: 'Braking burn', tone: 'brake' }
    case 'sail-trim': return { label: 'Sail trim', tone: 'trim' }
    default: return null
  }
}

function readPhases(plan: CommittedFlightPlan, start: bigint, arrival: bigint, isSailPlan: boolean) {
  if (!Array.isArray(plan.phases)) return null
  let expectedStart = start
  const phases: Phase[] = []
  for (const phase of plan.phases) {
    if (!phase) return null
    const phaseStart = tick(phase.startTicks)
    const phaseEnd = tick(phase.endTicks)
    const presentation = phasePresentation(phase.kind, isSailPlan)
    // The host supplies exact successive intervals, including unpowered gaps.
    if (!presentation || phaseStart !== expectedStart || phaseEnd === null || phaseEnd <= phaseStart
        || phaseEnd > arrival) return null
    const angle = presentation.tone === 'trim' && Number.isFinite(phase.angleDegrees) ? phase.angleDegrees : undefined
    phases.push({ ...presentation, start: phaseStart, end: phaseEnd, angle })
    expectedStart = phaseEnd
  }
  return expectedStart === arrival ? phases : null
}

function arrivalEvent(kind: string) {
  switch (kind) {
    case 'approach': return 'Approach'
    case 'orbit': return 'Orbital insertion'
    case 'flyby': return 'Flyby'
    case 'body-center': return 'Legacy body-center arrival'
    default: return 'Arrival'
  }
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
  const activeIndex = phases.indexOf(current)
  const canExplore = phases.length > 1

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
  }, [centerCurrent, current.start, current.end, activeIndex, phases.length])

  useLayoutEffect(() => {
    const viewport = rail.current
    if (!viewport) return
    const resize = new ResizeObserver(() => centerCurrent(false))
    resize.observe(viewport)
    return () => resize.disconnect()
  }, [centerCurrent])

  function beginDrag(event: PointerEvent<HTMLDivElement>) {
    if (!canExplore || event.button !== 0 || !event.isPrimary || drag.current) return
    const viewport = event.currentTarget
    keyboardExploring.current = false
    // Cancel an earlier smooth return at its actual offset so the new gesture starts there.
    const scroll = viewport.scrollLeft
    viewport.scrollTo({ left: scroll, behavior: 'auto' })
    // Pointer capture lets the finger explore up to either edge of the browser.
    // Long plans fit the remaining scroll distance into that one gesture.
    const end = Math.max(0, viewport.scrollWidth - viewport.clientWidth)
    const towardStart = Math.max(1, window.innerWidth - event.clientX - 8)
    const towardEnd = Math.max(1, event.clientX - 8)
    drag.current = {
      id: event.pointerId, x: event.clientX, y: event.clientY, scroll,
      startScale: Math.max(1, scroll / towardStart),
      endScale: Math.max(1, (end - scroll) / towardEnd),
    }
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
    if (gesture.axis === 'horizontal') {
      const scale = dx > 0 ? gesture.startScale : gesture.endScale
      event.currentTarget.scrollLeft = gesture.scroll - dx * scale
    }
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
      <div className="spacecraft-phase-rail" ref={rail} tabIndex={canExplore ? 0 : undefined} role="region"
        aria-label="Flight phases" aria-describedby={canExplore ? helpId : undefined}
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
              <li key={phase.start.toString()} className={`spacecraft-phase-card ${phase.tone}`}
                ref={isCurrent ? currentCard : undefined} aria-current={isCurrent ? 'step' : undefined}>
                <strong>{phase.label}</strong>
                <span className="spacecraft-phase-timing">
                  <time dateTime={duration.dateTime} title={`${duration.exact} seconds`}>{duration.text}</time>
                  {phase.angle !== undefined && <span>{formatReadout(phase.angle, '°', 2, 'exceptZero')}</span>}
                </span>
                {isCurrent && (
                  <progress aria-label={`${phase.label} progress`}
                    value={Number(now - phase.start) / Number(phase.end - phase.start)} max={1} />
                )}
              </li>
            )
          })}
        </ol>
      </div>
      {canExplore && <p className="spacecraft-phase-help" id={helpId}>Swipe or drag to explore<span className="spacecraft-phase-keyboard-help">. Use Left or Right to browse and Home or Escape to return to the current phase</span>.</p>}
    </>
  )
}

export default function SpacecraftTimeline({ plan, elapsedTicks }: {
  plan: CommittedFlightPlan
  elapsedTicks: string
}) {
  const start = tick(plan.startTicks)
  const end = tick(plan.arrivalTicks)
  const now = tick(elapsedTicks)
  if (start === null || end === null || now === null || end <= start || now < start || now >= end) return null

  const isSailPlan = plan.arrivalKind === 'flyby'
  const phases = readPhases(plan, start, end, isSailPlan)
  const current = phases?.find((phase) => now >= phase.start && now < phase.end)
  if (!phases || !current) return null
  const next = phases.find((phase) => phase.start > now)
  const percent = (duration: bigint) => Number(duration) / Number(end - start) * 100
  const reserve = plan.propellantAtArrivalKg

  return (
    <section className="spacecraft-timeline" style={trimStyle} aria-label="Committed flight plan">
      <div className="spacecraft-timeline-heading">
        <strong>Flight plan</strong>
        <span className="spacecraft-phase-now">Now · {current.label} · {formatTime(now.toString())}</span>
      </div>
      <div className="spacecraft-timeline-track" aria-hidden="true">
        {phases.map((phase) => <span key={phase.start.toString()}
          className={`spacecraft-timeline-segment ${phase.tone}`}
          style={{ flexBasis: `${percent(phase.end - phase.start)}%` }} />)}
        {phases.filter((phase) => phase.tone !== 'plain' && percent(phase.end - phase.start) < 1)
          .map((phase) => <span key={`tick-${phase.start}`} className={`spacecraft-timeline-burn-tick ${phase.tone}`}
            style={{ left: `${percent(phase.start - start)}%` }} />)}
        <span className="spacecraft-timeline-marker" style={{ left: `${percent(now - start)}%` }} />
      </div>
      <FlightPhaseRail phases={phases} current={current} now={now} />
      <p>Next · {next?.label ?? arrivalEvent(plan.arrivalKind)} {formatTime((next?.start ?? end).toString())}</p>
      {!isSailPlan && typeof reserve === 'number' && Number.isFinite(reserve) && reserve >= 0 && (
        <p>Projected propellant at arrival · {formatReadout(reserve, 'kg', 2)}</p>
      )}
    </section>
  )
}
