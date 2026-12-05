import { useEffect, useId, useRef, useState } from 'react'
import { formatTime, sailcraftId, type ArrivalKind, type LabObject, type SailPreview, type SailStatus, type ShipStatus, type Snapshot } from './lab'
import SailPanel from './SailPanel'
import SpacecraftTimeline from './SpacecraftTimeline'
import { formatArrivalDistance, formatExactReadout, formatMassFraction, formatReadout } from './inspectorTelemetry'
import './spacecraft-inspector.css'

const pathfinderId = 'ship-pathfinder'

type Command = (operation: string, fields?: Record<string, unknown>) => Promise<boolean>
type Readout = [label: string, value: string]
type NumericReadout = [label: string, value: number, unit: string, decimals: number, display?: [scale: number, unit: string]]
type Propulsion = NonNullable<ShipStatus['propulsion']>

function readableReadout([label, value, unit, decimals, display]: NumericReadout): Readout {
  return [label, display ? formatReadout(value * display[0], display[1], decimals) : formatReadout(value, unit, decimals)]
}

function exactReadouts(metrics: NumericReadout[]): Readout[] {
  return metrics
    .filter(([, value, , decimals, display]) => Number.isFinite(value) && (display || Number(value.toFixed(decimals)) !== value))
    .map(([label, value, unit]) => [label, formatExactReadout(value, unit)])
}

function Readouts({ rows, telemetry = false }: { rows: Readout[]; telemetry?: boolean }) {
  return (
    <dl className={telemetry ? 'spacecraft-telemetry' : 'spacecraft-readouts'}>
      {rows.map(([label, value]) => (
        <div key={label}><dt>{label}</dt><dd>{value}</dd></div>
      ))}
    </dl>
  )
}

function MassBar({ propulsion, resource }: { propulsion: Propulsion; resource: string }) {
  const { dryMassKg, wetMassKg, availablePropellantKg } = propulsion
  if (![dryMassKg, wetMassKg, availablePropellantKg].every(Number.isFinite)
      || dryMassKg <= 0 || wetMassKg < dryMassKg || availablePropellantKg < 0 || availablePropellantKg > wetMassKg
      || Math.abs((dryMassKg + availablePropellantKg) - wetMassKg) > 8 * Number.EPSILON * wetMassKg) return null

  const dryFraction = dryMassKg / wetMassKg
  const propellantFraction = availablePropellantKg / wetMassKg
  const label = (name: string, mass: number, fraction: number) =>
    `${name} ${formatReadout(mass, 'kg', 2)} (${formatMassFraction(fraction)})`

  return (
    <section className="spacecraft-mass" aria-label="Dry mass and remaining propellant">
      <p><strong>Mass &amp; propellant</strong></p>
      <div className="spacecraft-mass-bar" aria-hidden="true">
        <span style={{ flexBasis: `${dryFraction * 100}%` }} />
        <span style={{ flexBasis: `${propellantFraction * 100}%` }} />
      </div>
      <div className="spacecraft-mass-labels">
        <span>{label('Dry mass', dryMassKg, dryFraction)}</span>
        <span>{label(resource, availablePropellantKg, propellantFraction)}</span>
      </div>
    </section>
  )
}

function ManualEngine({ shipId, powered, disabledReason, plotting, onCommand }: {
  shipId: string
  powered: ShipStatus & { propulsion: Propulsion }
  disabledReason: string
  plotting: boolean
  onCommand: Command
}) {
  const [direction, setDirection] = useState('prograde')
  const [seconds, setSeconds] = useState('30')
  const section = useRef<HTMLDetailsElement>(null)
  const active = !!powered.burnEndTicks
  useEffect(() => {
    if (active && section.current) section.current.open = true
  }, [active])

  const reason = disabledReason || (active ? ''
    : plotting ? 'Close the course planner before igniting.'
    : powered.status !== 'Coasting' ? 'The ship must be coasting freely to ignite.'
    : powered.propulsion.availablePropellantKg <= 0 ? 'No propellant is available.'
    : '')

  return (
    <details ref={section} className="spacecraft-section">
      <summary>Manual engine burn</summary>
      <div className="spacecraft-section-body">
        {powered.burnEndTicks ? (
          <div className="order-buttons">
            <p>Scheduled cutoff at {formatTime(powered.burnEndTicks)}.</p>
            <button disabled={!!reason} onClick={() => void onCommand('cut-thrust', { shipId })}>Cut thrust</button>
            <p className="muted">Stop pauses time. Cut thrust ends the burn while paused.</p>
          </div>
        ) : (
          <form className="order-buttons" onSubmit={(event) => {
            event.preventDefault()
            if (reason) return
            void onCommand('start-burn', { shipId, burnDirection: direction, burnSeconds: Number(seconds) })
          }}>
            <label>Burn direction
              <select value={direction} onChange={(event) => setDirection(event.target.value)}>
                <option value="prograde">Prograde</option>
                <option value="retrograde">Retrograde</option>
              </select>
            </label>
            <label>Burn duration (seconds)
              <input type="number" min="1" max="3600" step="1" required
                value={seconds} onChange={(event) => setSeconds(event.target.value)} />
            </label>
            <button disabled={!!reason}>Ignite engine</button>
            <p className="muted">Direction is fixed at ignition. Thrust stops when time or propellant runs out.</p>
          </form>
        )}
        {reason && <p className="spacecraft-guard">{reason}</p>}
      </div>
    </details>
  )
}

function sailMetrics(sail: SailStatus) {
  const solarDistance: NumericReadout = ['Distance from Sun', sail.solarDistanceAu, 'AU', 3]
  const equipment: NumericReadout[] = [
    ['Ship mass', sail.massKg, 'kg', 2],
    ['Sail area', sail.areaSquareMeters, 'm²', 1],
    ['Face-on sunlight acceleration', sail.faceOnAccelerationMPerSecond2, 'm/s²', 3, [1_000, 'mm/s²']],
  ]
  const trim: NumericReadout[] = sail.angleDegrees == null ? [] : [['Current sail angle', sail.angleDegrees, '°', 2]]
  return { solarDistance, equipment, trim }
}

function rocketMetrics(propulsion: Propulsion, electric: ShipStatus['electricDrive'], resource: string) {
  const propellant: NumericReadout = [`Available ${resource.toLowerCase()}`, propulsion.availablePropellantKg, 'kg', 2]
  const acceleration: NumericReadout = [
    electric ? 'Initial full-power acceleration' : 'Initial thrust acceleration',
    propulsion.initialAccelerationMPerSecond2, 'm/s²', 3,
  ]
  const deltaV: NumericReadout = [
    'Theoretical impulsive delta-v', propulsion.theoreticalDeltaVMPerSecond, 'm/s', 2, [0.001, 'km/s'],
  ]
  const electrical: NumericReadout[] = electric ? [
    ['Electrical power to thruster', electric.electricalPowerMw, 'MW', 2],
    ['Thrust at full power', electric.thrustN, 'N', 1],
    ['Exhaust speed', electric.exhaustVelocityMPerSecond, 'm/s', 2, [0.001, 'km/s']],
  ] : []
  const equipment: NumericReadout[] = [
    ...electrical,
    ['Dry mass', propulsion.dryMassKg, 'kg', 2],
    ['Wet mass', propulsion.wetMassKg, 'kg', 2],
    propellant,
    ['Rated mass flow', propulsion.ratedMassFlowKgPerSecond, 'kg/s', 3, electric ? [1_000, 'g/s'] : undefined],
    acceleration,
    deltaV,
  ]
  return { summary: [deltaV, propellant, acceleration], equipment }
}

function arrivalLabel(kind: string | null | undefined) {
  switch (kind) {
    case 'approach': return 'Approach'
    case 'orbit': return 'Orbital insertion'
    case 'flyby': return 'Flyby'
    case 'body-center': return 'Legacy body-center arrival'
    default: return 'Arrival condition unavailable'
  }
}

export default function SpacecraftInspector({ ship, snapshot, online, pending, plotting, onCommand, onPlot, sailPreview, onSailPreview, sailPreviewEndpoint }: {
  ship: LabObject
  snapshot: Snapshot
  online: boolean
  pending: boolean
  plotting: boolean
  onCommand: Command
  onPlot: (arrival: ArrivalKind) => void
  sailPreview: SailPreview | null
  onSailPreview: (preview: SailPreview | null) => void
  sailPreviewEndpoint?: { readonly url: string; readonly headers?: Record<string, string> }
}) {
  const [open, setOpen] = useState(true)
  const reasonId = useId()
  const { world, running } = snapshot
  const isPathfinder = ship.id === pathfinderId
  const sail = ship.solarSail ?? (ship.id === sailcraftId ? world.solarSail : undefined)
  const powered = ship.shipStatus ?? (isPathfinder ? world.ship : undefined)
  const propulsion = powered?.propulsion
  const electric = powered?.electricDrive
  const resource = electric ? 'Argon' : 'Propellant'
  const rocket = propulsion ? rocketMetrics(propulsion, electric, resource) : null
  const sailing = sail ? sailMetrics(sail) : null
  const navigation = ship.navigation
  const findName = (id: string) => world.objects.find((object) => object.id === id)?.name ?? id
  const propulsionLabel = sail ? 'Solar sail' : electric ? 'Fission-electric' : propulsion ? 'Rocket propulsion' : 'Propulsion unavailable'
  const status = sail?.status === 'Coasting' ? 'Coasting · sail feathered'
    : powered?.status === 'Arrived' ? 'Legacy body-center arrival'
    : sail?.status ?? powered?.status ?? 'Status unavailable'

  const destinationId = sail?.destinationId ?? powered?.destinationId
  const arrivalTicks = sail?.arrivalTicks ?? powered?.arrivalTicks
  const hasCourse = navigation?.hasCourse ?? !!destinationId
  const arrival = sail ? 'flyby' : powered?.arrivalKind ?? (isPathfinder && !navigation && hasCourse ? 'body-center' : null)
  const remainingDistance = powered?.remainingDistanceKm
  const distance = hasCourse && remainingDistance !== undefined && Number.isFinite(remainingDistance) && remainingDistance >= 0
    ? remainingDistance : null
  const blocked = !online ? 'Waiting for the game host.' : pending ? 'An order is in progress.'
    : running ? 'Stop time processing to issue this order.' : ''
  const plotReason = blocked || (plotting ? 'A course is already being plotted.'
    : navigation?.canPlot === false
      ? sail?.status === 'Underway' ? 'Cancel the committed flyby before plotting.'
        : sail?.status === 'Sailing' ? 'Feather the sail before plotting.'
        : powered?.burnEndTicks ? 'Cut thrust before plotting.'
        : 'Course plotting is unavailable in the current flight state.'
      : !navigation && !isPathfinder ? 'Navigation data unavailable.' : '')
  const firstArrival = navigation ? navigation.arrivalKinds[0] : isPathfinder ? 'approach' : undefined
  const developerReason = blocked || (powered?.status !== 'Coasting' ? 'The ship must be coasting freely.' : '')
  const manualSailReason = blocked || (plotting ? 'Close the course planner to use the manual sail.' : '')
  const speed = sail?.speedKmPerSecond ?? powered?.speedKmPerSecond
  const speedMetrics: NumericReadout[] = speed === undefined ? [] : [['Speed', speed, 'km/s', 3]]
  const coordinateMetrics = (['x', 'y', 'z'] as const).map((axis) => ({
    axis,
    readout: [`${axis.toUpperCase()} coordinate`, ship.position[axis], 'km', 3] satisfies NumericReadout,
  }))
  const distanceMetric: NumericReadout | null = distance === null ? null : ['Distance to arrival', distance, 'km', 3]
  const telemetry = speedMetrics.map(readableReadout)
  if (sail && sailing) {
    telemetry.push(
      ['Gravity primary', findName(sail.primaryBodyId)],
      readableReadout(sailing.solarDistance),
      ...sailing.equipment.map(readableReadout),
      ...sailing.trim.map(readableReadout),
    )
    if (sail.trimEndTicks) telemetry.push(['Automatic feather', formatTime(sail.trimEndTicks)])
  } else {
    if (distance !== null) telemetry.push(['Distance to arrival', formatArrivalDistance(distance)])
    if (rocket) telemetry.push(...rocket.summary.map(readableReadout))
  }

  const exactTelemetry = exactReadouts([
    ...coordinateMetrics.map(({ readout }) => readout),
    ...speedMetrics,
    ...(distanceMetric ? [distanceMetric] : []),
    ...(sailing ? [sailing.solarDistance, ...sailing.equipment, ...sailing.trim] : []),
    ...(rocket?.equipment ?? []),
  ])

  return (
    <details className="spacecraft-inspector" open={open} onToggle={(event) => {
      const next = event.currentTarget.open
      setOpen(next)
      if (!next && sail) onSailPreview(null)
    }}>
      <summary className="spacecraft-heading">
        <span className="spacecraft-identity">
          <span className="spacecraft-name">{ship.name}</span>
          <span className="spacecraft-kind">{propulsionLabel}</span>
        </span>
        <span className={`spacecraft-status${hasCourse ? ' is-committed' : ''}`}>{status}</span>
      </summary>
      <div className="spacecraft-body">
        <section className="spacecraft-mission" aria-label="Mission">
          <p className="eyebrow">Mission</p>
          <strong>{hasCourse ? (destinationId ? findName(destinationId) : 'Committed course details unavailable')
            : navigation || sail || powered ? 'No committed course' : 'Course data unavailable'}</strong>
          {hasCourse && destinationId && <p>{arrivalLabel(arrival)}{arrivalTicks && <> · Planned arrival {formatTime(arrivalTicks)}</>}</p>}
        </section>

        <div className="order-buttons spacecraft-orders">
          <button className={navigation ? 'primary' : undefined} disabled={!!plotReason || !firstArrival}
            aria-describedby={plotReason ? reasonId : undefined}
            onClick={() => { if (firstArrival) onPlot(firstArrival) }}>Plot Course</button>
          {navigation?.hasCourse && <button disabled={!!blocked} aria-describedby={blocked ? reasonId : undefined}
            onClick={() => void onCommand('cancel-travel', { shipId: ship.id })}>Cancel committed course</button>}
        </div>
        {plotReason && <p id={reasonId} className="spacecraft-guard">{plotReason}</p>}

        {telemetry.length > 0 && <Readouts rows={telemetry} telemetry />}
        {ship.flightPlan && (
          <SpacecraftTimeline plan={ship.flightPlan} elapsedTicks={world.elapsedTicks} />
        )}
        {propulsion && <MassBar propulsion={propulsion} resource={resource} />}

        {(powered || sail) && (
          <details className="spacecraft-section">
            <summary>Propulsion</summary>
            <div className="spacecraft-section-body">
              {rocket ? <Readouts rows={rocket.equipment.map(readableReadout)} /> : sailing ? <>
                <Readouts rows={sailing.equipment.map(readableReadout)} />
                <p className="muted">Sunlight supplies thrust without propellant. Positive tilt adds orbital speed.
                  Negative tilt sheds it. Thrust falls with distance from the Sun.</p>
              </> : <p className="muted">Propulsion not modeled</p>}
              {isPathfinder && <a className="torch-designer-link" href="/torch-designer/">Open Torch Designer</a>}
            </div>
          </details>
        )}

        <details className="spacecraft-section">
          <summary>Navigation &amp; coordinates</summary>
          <div className="spacecraft-section-body">
            <dl className="spacecraft-readouts">
              <div><dt>Object ID</dt><dd>{ship.id}</dd></div>
              {coordinateMetrics.map(({ axis, readout }) => (
                <div key={axis}><dt>{axis.toUpperCase()}</dt>
                  <dd data-testid={`position-${axis}`}>{readableReadout(readout)[1]}</dd></div>
              ))}
              {distanceMetric && <div><dt>{distanceMetric[0]}</dt><dd>{readableReadout(distanceMetric)[1]}</dd></div>}
            </dl>
            {exactTelemetry.length > 0 && (
              <details className="spacecraft-section">
                <summary>Exact telemetry</summary>
                <div className="spacecraft-section-body"><Readouts rows={exactTelemetry} /></div>
              </details>
            )}
          </div>
        </details>

        {sail && sail.status !== 'Underway' && open && (
          <SailPanel key={plotting ? 'plotting' : 'manual'} ship={sail} shipId={ship.id}
            disabledReason={manualSailReason} onCommand={onCommand} preview={sailPreview} onPreview={onSailPreview}
            sailPreviewEndpoint={sailPreviewEndpoint} />
        )}
        {powered && propulsion && <ManualEngine shipId={ship.id} powered={{ ...powered, propulsion }}
          disabledReason={blocked} plotting={plotting} onCommand={onCommand} />}
        {(propulsion || isPathfinder) && (
          <details className="spacecraft-section">
            <summary>Developer tools</summary>
            <div className="spacecraft-section-body order-buttons">
              {propulsion && <button disabled={!!developerReason}
                onClick={() => void onCommand('debug-refuel', { shipId: ship.id })}>Debug refuel</button>}
              {(isPathfinder || (propulsion && !electric)) && <>
                <button disabled={!!developerReason}
                  onClick={() => void onCommand('fit-exploration-torch', { shipId: ship.id })}>Fit exploration torch and refuel</button>
                <p className="muted">Test refit. 300 kN thrust, 1,000 km/s exhaust velocity, and 20,000 kg of reaction mass.</p>
              </>}
              {developerReason && <p className="spacecraft-guard">{developerReason}</p>}
            </div>
          </details>
        )}
      </div>
    </details>
  )
}
