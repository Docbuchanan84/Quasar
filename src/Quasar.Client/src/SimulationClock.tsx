import { formatTime, type Snapshot } from './lab'

const durations = [
  ['real-time', 'Real time'],
  [1, '1 second'],
  [5, '5 seconds'],
  [30, '30 seconds'],
  [60, '1 minute'],
  [3600, '1 hour'],
  [86400, '1 day'],
  [432000, '5 days'],
  [1296000, '15 days'],
  [2592000, '30 days'],
] as const

export type ClockSnapshot = Pick<Snapshot, 'running' | 'stopReason' | 'durationSeconds' | 'mode' | 'realTime' | 'interrupt' | 'flightNotice'>

export default function SimulationClock({ clock, elapsedTicks, disabled, pending, command }: {
  clock: ClockSnapshot
  elapsedTicks: string
  disabled: boolean
  pending: boolean
  command: (operation: string, fields?: Record<string, unknown>) => Promise<boolean>
}) {
  const flightNotice = clock.interrupt ?? clock.flightNotice
  return (
    <>
      <section className="time-console" aria-label="Simulation time controls">
        <div className="clock">
          <span className="eyebrow">SIMULATION ELAPSED</span>
          <strong>{formatTime(elapsedTicks)}</strong>
          <span className="run-status">{clock.stopReason}</span>
        </div>
        <div className="time-inputs">
          <label>
            Advance interval
            <select
              aria-label="Advance interval"
              value={clock.realTime ? 'real-time' : clock.durationSeconds}
              disabled={disabled || clock.running}
              onChange={(event) => {
                const realTime = event.target.value === 'real-time'
                void command('configure', {
                  durationSeconds: realTime ? 1 : Number(event.target.value),
                  mode: clock.mode,
                  realTime,
                })
              }}
            >
              {durations.map(([value, label]) => <option key={value} value={value}>{label}</option>)}
            </select>
          </label>
          <label>
            Processing mode
            <select
              aria-label="Processing mode"
              value={clock.mode}
              disabled={disabled || clock.running}
              onChange={(event) => void command('configure', {
                mode: event.target.value,
                durationSeconds: clock.durationSeconds,
                realTime: clock.realTime,
              })}
            >
              <option value="once">Once</option>
              <option value="continuous">Continuous</option>
            </select>
          </label>
          <button className={clock.running ? 'stop-button' : 'primary'} disabled={disabled}
            onClick={() => void command(clock.running ? 'stop' : 'play')}>
            {pending ? 'Sending…' : clock.running ? '■ Stop' : '▶ Play'}
          </button>
        </div>
      </section>
      <div role="status" aria-atomic="true">
        {flightNotice && (
          <div className="notice">
            <span>
              <strong>{clock.interrupt ? 'Paused at' : 'At'} {formatTime(flightNotice.atTicks)}</strong>
              {' · '}{flightNotice.message}
            </span>
          </div>
        )}
      </div>
    </>
  )
}
