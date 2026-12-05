import { useEffect, useRef, useState } from 'react'
import { type SailFlyby, type SailPreview, type SailStatus } from './lab'
import { formatReadout } from './inspectorTelemetry'

function Encounters({ label, flybys }: { label: string; flybys: SailFlyby[] }) {
  return (
    <div>
      <strong>{label}</strong>
      {flybys.length === 0 && <p>No flyby in this preview.</p>}
      {flybys.map((flyby, index) => {
        const altitude = flyby.closestAltitudeKm
        const speedChange = flyby.solarSpeedChangeKmPerSecond
        return (
          <p key={`${flyby.bodyId}-${index}`}>
            {flyby.bodyName} · {Math.round(Math.abs(altitude) * 1_000) < 1_000 ? formatReadout(altitude * 1000, 'm', 0)
              : formatReadout(altitude, 'km', 1)} closest altitude
            {speedChange !== null && (
              <> · {formatReadout(speedChange, 'km/s', 2, 'exceptZero')} solar-relative speed change</>
            )}
          </p>
        )
      })}
    </div>
  )
}

export default function SailPanel({ ship, shipId, disabledReason, preview, onPreview, onCommand, sailPreviewEndpoint }: {
  ship: SailStatus
  shipId: string
  disabledReason: string
  preview: SailPreview | null
  onPreview: (preview: SailPreview | null) => void
  onCommand: (operation: string, fields: Record<string, unknown>) => Promise<boolean>
  sailPreviewEndpoint?: { readonly url: string; readonly headers?: Record<string, string> }
}) {
  const [angle, setAngle] = useState('35')
  const [duration, setDuration] = useState('86400')
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(false)
  const request = useRef<AbortController | null>(null)
  const section = useRef<HTMLDetailsElement>(null)
  const active = !!ship.trimEndTicks
  const disabled = !!disabledReason
  useEffect(() => {
    if (active && section.current) section.current.open = true
  }, [active])
  useEffect(() => () => request.current?.abort(), [])

  function clearPreview() {
    onPreview(null)
    setError('')
  }

  async function calculate(withTrim: boolean) {
    if (disabled || loading) return
    clearPreview()
    const controller = new AbortController()
    request.current?.abort()
    request.current = controller
    setLoading(true)
    const params = withTrim ? new URLSearchParams({ angleDegrees: angle, durationSeconds: duration }) : new URLSearchParams()
    const baseUrl = sailPreviewEndpoint?.url ?? '/api/lab/sail-preview'
    const separator = baseUrl.includes('?') ? '&' : '?'
    const qs = params.toString()
    const url = qs ? `${baseUrl}${separator}${qs}` : baseUrl
    try {
      const response = await fetch(url, {
        headers: sailPreviewEndpoint?.headers,
        signal: AbortSignal.any([controller.signal, AbortSignal.timeout(5000)]),
        cache: 'no-store',
      })
      const result = await response.json()
      if (controller.signal.aborted || !section.current?.open) return
      if (response.ok) onPreview(result)
      else setError(result.error ?? 'Could not preview sail flight.')
    } catch {
      if (!controller.signal.aborted) setError('Could not preview sail flight.')
    } finally {
      if (!controller.signal.aborted) setLoading(false)
    }
  }

  return (
    <details ref={section} className="spacecraft-section" onToggle={(event) => {
      if (!event.currentTarget.open) {
        request.current?.abort()
        setLoading(false)
        clearPreview()
      }
    }}>
      <summary>Manual sail controls</summary>
      <div className="spacecraft-section-body">
        {active ? (
          <button disabled={disabled} onClick={() => void onCommand('feather-sail', { shipId })}>
            Feather sail now
          </button>
        ) : (
          <form className="burn-form" onSubmit={(event) => { event.preventDefault(); void calculate(true) }}>
            <label>
              Sail angle (°)
              <input type="number" min="-80" max="80" step="any" required value={angle}
                disabled={disabled || loading} onChange={(event) => { setAngle(event.target.value); clearPreview() }} />
            </label>
            <label>
              Sail trim duration
              <select value={duration} disabled={disabled || loading}
                onChange={(event) => { setDuration(event.target.value); clearPreview() }}>
                <option value="3600">1 hour</option>
                <option value="21600">6 hours</option>
                <option value="86400">1 day</option>
                <option value="172800">2 days</option>
                <option value="432000">5 days</option>
                <option value="1296000">15 days</option>
                <option value="2592000">30 days</option>
              </select>
            </label>
            <button type="submit" disabled={disabled || loading}>Compare trim with coast</button>
            <button type="button" disabled={disabled || loading} onClick={() => void calculate(false)}>Preview coast</button>
            <p className="muted">Feather before a gravity handoff. Previews follow the coast for seven days after the trim.</p>
          </form>
        )}
        {disabledReason && <p className="spacecraft-guard">{disabledReason}</p>}
        {loading && <p role="status">Predicting sail flight…</p>}
        {error && <p role="alert">{error}</p>}
        {preview && (
          <div className="ship-state">
            {preview.coastWarning
              ? <p role="status">{preview.coastWarning}</p>
              : <Encounters label="Coast (blue)" flybys={preview.coastFlybys} />}
            {preview.trim && <Encounters label="Trim then coast (pink)" flybys={preview.trimFlybys} />}
            {preview.previewId && (
              <button className="primary" disabled={disabled} onClick={() => {
                void onCommand('start-sail-trim', { shipId, previewId: preview.previewId })
                onPreview(null)
              }}>Confirm sail trim</button>
            )}
          </div>
        )}
      </div>
    </details>
  )
}
