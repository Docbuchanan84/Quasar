import { useEffect, useId, useRef, useState } from 'react'
import { formatTime, sailcraftId, type ArrivalKind, type LabObject, type SailPreview, type SailStatus, type ShipStatus, type Snapshot } from './lab'
import SailPanel from './SailPanel'
import SpacecraftTimeline from './SpacecraftTimeline'
import './spacecraft-inspector.css'

const astronomicalUnitKm = 149_597_870.7
const pathfinderId = 'ship-pathfinder'

type Command = (operation: string, fields?: Record<string, unknown>) => Promise<boolean>
type Readout = [label: string, value: string]
type Propulsion = NonNullable<ShipStatus['propulsion']>

function formatValue(value: number, unit: string, digits = 17) {
  if (!Number.isFinite(value)) return 'Unavailable'
  return `${value.toLocaleString(undefined, { maximumSignificantDigits: digits })} ${unit}`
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
    `${name} ${formatValue(mass, 'kg')} (${fraction.toLocaleString(undefined, { style: 'percent', maximumFractionDigits: 2 })})`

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

function sailReadouts(sail: SailStatus, objectName: (id: string) => string): Readout[] {
  const rows: Readout[] = [
    ['Gravity primary', objectName(sail.primaryBodyId)],
    ['Distance from Sun', formatValue(sail.solarDistanceAu, 'AU', 5)],
    ['Ship mass', formatValue(sail.massKg, 'kg')],
    ['Sail area', formatValue(sail.areaSquareMeters, 'm²')],
    ['Face-on sunlight acceleration', formatValue(sail.faceOnAccelerationMPerSecond2 * 1000, 'mm/s²', 5)],
  ]
  if (sail.angleDegrees != null) rows.push(['Current sail angle', formatValue(sail.angleDegrees, '°')])
  if (sail.trimEndTicks) rows.push(['Automatic feather', formatTime(sail.trimEndTicks)])
  return rows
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

export default function SpacecraftInspector({ ship, snapshot, online, pending, plotting, onCommand, onPlot, sailPreview, onSailPreview }: {
  ship: LabObject
  snapshot: Snapshot
  online: boolean
  pending: boolean
  plotting: boolean
  onCommand: Command
  onPlot: (arrival: ArrivalKind) => void
  sailPreview: SailPreview | null
  onSailPreview: (preview: SailPreview | null) => void
}) {
  const [open, setOpen] = useState(true)
  const reasonId = useId()
  const { world, running } = snapshot
  const isPathfinder = ship.id === pathfinderId
  const sail = ship.id === sailcraftId ? world.solarSail : undefined
  const powered = ship.shipStatus ?? (isPathfinder ? world.ship : undefined)
  const propulsion = powered?.propulsion
  const electric = powered?.electricDrive
  const resource = electric ? 'Argon' : 'Propellant'
  const accelerationLabel = electric ? 'Initial full-power acceleration' : 'Initial thrust acceleration'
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
  const distance = hasCourse && powered ? powered.remainingDistanceKm : null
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
  const telemetry: Readout[] = speed === undefined ? [] : [['Speed', formatValue(speed, 'km/s', 6)]]
  if (sail) {
    telemetry.push(...sailReadouts(sail, findName))
  } else {
    if (distance !== null && Number.isFinite(distance) && distance >= 0) {
      telemetry.push(['Distance to arrival', formatValue(distance / astronomicalUnitKm, 'AU', 5)])
    }
    if (propulsion) {
      telemetry.push(
        ['Theoretical impulsive delta-v', formatValue(propulsion.theoreticalDeltaVMPerSecond / 1000, 'km/s', 5)],
        [`Available ${resource.toLowerCase()}`, formatValue(propulsion.availablePropellantKg, 'kg', 6)],
        [accelerationLabel, formatValue(propulsion.initialAccelerationMPerSecond2, 'm/s²', 5)],
      )
    }
  }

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
        {isPathfinder && navigation?.hasCourse && arrivalTicks && world.trajectory && (
          <SpacecraftTimeline trajectory={world.trajectory} arrivalTicks={arrivalTicks} elapsedTicks={world.elapsedTicks} />
        )}
        {propulsion && <MassBar propulsion={propulsion} resource={resource} />}

        {(powered || sail) && (
          <details className="spacecraft-section">
            <summary>Propulsion</summary>
            <div className="spacecraft-section-body">
              {propulsion ? <Readouts rows={[
                ...(electric ? [
                  ['Electrical power to thruster', formatValue(electric.electricalPowerMw, 'MW')],
                  ['Thrust at full power', formatValue(electric.thrustN, 'N')],
                  ['Exhaust speed', formatValue(electric.exhaustVelocityMPerSecond / 1000, 'km/s')],
                ] satisfies Readout[] : []),
                ['Dry mass', formatValue(propulsion.dryMassKg, 'kg')],
                ['Wet mass', formatValue(propulsion.wetMassKg, 'kg')],
                [`Available ${resource.toLowerCase()}`, formatValue(propulsion.availablePropellantKg, 'kg')],
                ['Rated mass flow', formatValue(propulsion.ratedMassFlowKgPerSecond, 'kg/s')],
                [accelerationLabel, formatValue(propulsion.initialAccelerationMPerSecond2, 'm/s²')],
                ['Theoretical impulsive delta-v', formatValue(propulsion.theoreticalDeltaVMPerSecond / 1000, 'km/s')],
              ]} /> : sail ? <>
                <Readouts rows={[
                  ['Face-on sunlight acceleration', formatValue(sail.faceOnAccelerationMPerSecond2 * 1000, 'mm/s²')],
                  ['Sail area', formatValue(sail.areaSquareMeters, 'm²')],
                ]} />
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
              {(['x', 'y', 'z'] as const).map((axis) => (
                <div key={axis}><dt>{axis.toUpperCase()}</dt>
                  <dd data-testid={`position-${axis}`}>{formatValue(ship.position[axis], 'km')}</dd></div>
              ))}
              {speed !== undefined && <div><dt>Speed</dt><dd>{formatValue(speed, 'km/s')}</dd></div>}
              {distance !== null && <div><dt>Distance to arrival</dt><dd>{formatValue(distance, 'km')}</dd></div>}
              {sail && <div><dt>Distance from Sun</dt><dd>{formatValue(sail.solarDistanceAu, 'AU')}</dd></div>}
            </dl>
          </div>
        </details>

        {sail && sail.status !== 'Underway' && open && (
          <SailPanel key={plotting ? 'plotting' : 'manual'} ship={sail} shipId={ship.id}
            disabledReason={manualSailReason} onCommand={onCommand} preview={sailPreview} onPreview={onSailPreview} />
        )}
        {powered && propulsion && <ManualEngine shipId={ship.id} powered={{ ...powered, propulsion }}
          disabledReason={blocked} plotting={plotting} onCommand={onCommand} />}
        {(propulsion || isPathfinder) && (
          <details className="spacecraft-section">
            <summary>Developer tools</summary>
            <div className="spacecraft-section-body order-buttons">
              {propulsion && <button disabled={!!developerReason}
                onClick={() => void onCommand('debug-refuel', { shipId: ship.id })}>Debug refuel</button>}
              {isPathfinder && <>
                <button disabled={!!developerReason}
                  onClick={() => void onCommand('fit-exploration-torch')}>Fit exploration torch and refuel</button>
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
