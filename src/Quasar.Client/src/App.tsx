import { lazy, Suspense, useCallback, useMemo, useState } from 'react'
import { courseColor, formatTime, isCourseDestination, sailcraftId, surveyorId, type Snapshot, type SailPreview } from './lab'
import CampaignPanel from './CampaignPanel'
import ArrivalNotifications from './ArrivalNotifications'
import SiteNav from './SiteNav'
import { useLabSession } from './useLabSession'
import MapBoundary from './MapBoundary'
import CoursePanel from './CoursePanel'
import SpacecraftInspector from './SpacecraftInspector'
import SystemObjectTree from './SystemObjectTree'
import { useCoursePreview, type PlotInputs } from './useCoursePreview'
import { useReachableDestinations } from './useReachableDestinations'
import { useFlightPath } from './useFlightPath'
import type { CourseLayer } from './lab'

const SystemMap = lazy(() => import('./SystemMap'))
const SpaceMap = lazy(() => import('./SpaceMap'))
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

function App() {
  const [selectedId, setSelectedId] = useState('ship-pathfinder')
  const [view, setView] = useState<'2d' | '3d'>('2d')
  const [references, setReferences] = useState(true)
  const [showFlightPath, setShowFlightPath] = useState(true)
  const [plotting, setPlotting] = useState<PlotInputs | null>(null)
  const [sailDraft, setSailDraft] = useState<SailPreview | null>(null)
  const onInstanceChange = useCallback((next: Snapshot | null) => {
    setPlotting(null)
    setSailDraft(null)
    if (next) {
      setSelectedId((id) =>
        next.world.objects.some((object) => object.id === id)
          ? id
          : (next.world.objects.find((object) => object.kind === 'spacecraft')?.id ??
            next.world.objects[0]?.id ??
            ''),
      )
    }
  }, [])
  const {
    snapshot, status, online, pending, notice, campaignMessage, refresh,
    command, campaignAction,
  } = useLabSession(onInstanceChange)

  const world = snapshot?.world,
    selected = world?.objects.find((o) => o.id === selectedId)
  const disabled = !online || pending || !snapshot
  const course = useCoursePreview(snapshot, plotting, online)
  const reachable = useReachableDestinations(snapshot, plotting, online)
  const committedTrajectory = world?.trajectory
  const sailPreview = sailDraft && snapshot && sailDraft.instanceId === snapshot.instanceId
    && sailDraft.revision === snapshot.revision && !snapshot.running && selectedId === sailcraftId
    ? sailDraft : null
  const selectedShip = selected?.kind === 'spacecraft' ? selected : undefined
  const flightPath = useFlightPath(snapshot, selectedShip, showFlightPath && online && !sailPreview)
  const [selectedRoute, setSelectedRoute] = useState<{ id: string; label: string } | null>(null)
  const fastest = course.routes?.fastest ?? null
  const lowestCost = course.routes?.lowestManeuverCost ?? null
  const tuned = course.routes?.tuned ?? null
  const direct = course.routes?.mostDirect ?? null
  const preview = [fastest, lowestCost, tuned, direct].find((route) => route?.previewId === selectedRoute?.id)
    ?? tuned ?? fastest
  const courses = useMemo<CourseLayer[]>(
    () => [
      ...(committedTrajectory && !(selectedShip?.id === 'ship-pathfinder' && flightPath.layer)
        ? [{ kind: 'committed' as const, trajectory: committedTrajectory }]
        : []),
      ...(preview
        ? [{ kind: 'preview' as const, trajectory: preview.trajectory }]
        : []),
      ...(sailPreview?.coast ? [{ kind: 'sail-coast' as const, trajectory: sailPreview.coast }] : []),
      ...(sailPreview?.trim ? [{ kind: 'sail-trim' as const, trajectory: sailPreview.trim }] : []),
      ...(flightPath.layer ? [flightPath.layer] : []),
    ],
    [committedTrajectory, flightPath.layer, preview, sailPreview, selectedShip?.id],
  )
  const selectObject = (id: string) => {
    setSelectedId(id)
    if (id !== sailcraftId) setSailDraft(null)
    if (plotting && id !== plotting.shipId && world?.objects.some((object) => object.id === id && object.kind === 'spacecraft'))
      setPlotting(null)
    if (
      plotting &&
      world?.objects.some((o) => o.id === id && isCourseDestination(o))
    )
      setPlotting({ ...plotting, destinationId: id })
  }
  const MapView = view === '2d' ? SystemMap : SpaceMap
  const campaignControls = (
    <>
      <header className="masthead">
        <div>
          <span className="brand">QUASAR</span>
          <span className="lab-tag"> / SYSTEM LAB 002</span>
        </div>
        <span
          className={`connection ${online ? 'connected' : ''}`}
          role="status"
        >
          {online ? 'HOST CONNECTED' : 'CONNECTING / OFFLINE'}
        </span>
      </header>
      <SiteNav current="/" />
      <CampaignPanel
        status={status}
        online={online}
        pending={pending}
        message={campaignMessage}
        onAction={campaignAction}
      />
      <ArrivalNotifications />
      {(notice || !online) && (
        <div className="notice" role="alert">
          {notice || 'Waiting for the authoritative host. Orders are disabled.'}
          <button onClick={() => void refresh()}>Refresh state</button>
        </div>
      )}
    </>
  )

  if (!world || !snapshot) return <main>{campaignControls}</main>
  const flightNotice = snapshot.interrupt ?? snapshot.flightNotice
  return (
    <main>
      {campaignControls}
      <section className="time-console" aria-label="Simulation time controls">
        <div className="clock">
          <span className="eyebrow">SIMULATION ELAPSED</span>
          <strong>{formatTime(world?.elapsedTicks ?? 0)}</strong>
          <span className="run-status">
            {snapshot?.stopReason ?? 'Contacting host…'}
          </span>
        </div>
        <div className="time-inputs">
          <label>
            Advance interval
            <select
              aria-label="Advance interval"
              value={snapshot?.realTime ? 'real-time' : (snapshot?.durationSeconds ?? 3600)}
              disabled={disabled || snapshot?.running}
              onChange={(e) => {
                const realTime = e.target.value === 'real-time'
                void command('configure', {
                  durationSeconds: realTime ? 1 : Number(e.target.value),
                  mode: snapshot?.mode,
                  realTime,
                })
              }}
            >
              {durations.map(([value, label]) => (
                <option key={value} value={value}>
                  {label}
                </option>
              ))}
            </select>
          </label>
          <label>
            Processing mode
            <select
              aria-label="Processing mode"
              value={snapshot?.mode ?? 'once'}
              disabled={disabled || snapshot?.running}
              onChange={(e) =>
                void command('configure', {
                  mode: e.target.value,
                  durationSeconds: snapshot?.durationSeconds,
                  realTime: snapshot?.realTime,
                })
              }
            >
              <option value="once">Once</option>
              <option value="continuous">Continuous</option>
            </select>
          </label>
          <button
            className={snapshot?.running ? 'stop-button' : 'primary'}
            disabled={disabled}
            onClick={() => void command(snapshot?.running ? 'stop' : 'play')}
          >
            {pending ? 'Sending…' : snapshot?.running ? '■ Stop' : '▶ Play'}
          </button>
        </div>
      </section>
      <div role="status" aria-atomic="true">
        {flightNotice && (
          <div className="notice">
            <span>
              <strong>{snapshot.interrupt ? 'Paused at' : 'At'} {formatTime(flightNotice.atTicks)}</strong>
              {' · '}{flightNotice.message}
            </span>
          </div>
        )}
      </div>
      <div className="workspace">
        <section className="map-panel" aria-label="System display">
          <div className="panel-heading">
            <h1>
              HELIOS <span>TEST SYSTEM</span>
            </h1>
            <div className="view-switch" aria-label="Map view">
              <button
                aria-pressed={view === '2d'}
                onClick={() => setView('2d')}
              >
                2D
              </button>
              <button
                aria-pressed={view === '3d'}
                onClick={() => setView('3d')}
              >
                3D
              </button>
            </div>
          </div>
          <div className="map-viewport">
            <MapBoundary key={`${view}:${snapshot.instanceId}`}>
              <Suspense
                fallback={
                  <p className="loading">
                    Loading {view.toUpperCase()} display…
                  </p>
                }
              >
                <MapView
                  elapsedTicks={world.elapsedTicks}
                  advancing={online && snapshot.running && snapshot.mode === 'continuous'}
                  objects={world.objects}
                  courses={courses}
                  selectedId={selectedId}
                  references={references}
                  onSelect={selectObject}
                />
              </Suspense>
            </MapBoundary>
          </div>
          <div className="map-footer">
            <label>
              <input
                type="checkbox"
                checked={references}
                onChange={(e) => setReferences(e.target.checked)}
              />{' '}
              Reference guides
            </label>
            <label>
              <input type="checkbox" checked={showFlightPath} onChange={(event) => {
                setShowFlightPath(event.target.checked)
                if (event.target.checked) flightPath.refresh()
              }} />{' '}
              Flight path
            </label>
            <span>
              {view === '2d'
                ? 'XY projection · labels show Z'
                : 'XYZ space · drag to rotate'}
            </span>
          </div>
          <p className="course-legend">
            <span>━━ Committed</span> · <span>┄┄ Preview</span> · □ Departure ·
            ◇ Course endpoint / future destination
          </p>
          {showFlightPath && selectedShip && !sailPreview && (
            <p className="map-note" data-testid="flight-path-status">
              {flightPath.endTicks ? (
                <><span style={{ color: courseColor(flightPath.layer?.followsOrder ? 'committed' : 'forecast') }}>━━ {selectedShip.name} flight forecast</span>
                  {' · Through '}{formatTime(flightPath.endTicks)}{' · ○ Gravity handoff'}</>
              ) : flightPath.unavailable ? 'Flight forecast unavailable'
                : flightPath.loading ? 'Updating flight forecast…' : null}
            </p>
          )}
          <p className="map-note">
            Symbols enlarged for readability · {world.referenceEpoch ? `Orbital epoch ${world.referenceEpoch}` : 'Legacy reference guides'}
          </p>
          <SystemObjectTree
            key={snapshot.instanceId}
            objects={world.objects}
            selectedId={selectedId}
            onSelect={selectObject}
          />
        </section>
        <aside className="inspector">
          {world.canLaunchSailcraft && (
            <section className="details-body">
              <button disabled={disabled || snapshot.running} onClick={() => {
                void command('launch-sailcraft').then((launched) => { if (launched) selectObject(sailcraftId) })
              }}>Launch Sundiver sail trial</button>
            </section>
          )}
          {world.canLaunchSurveyor && (
            <section className="details-body">
              <button disabled={disabled || snapshot.running} onClick={() => {
                void command('launch-surveyor').then((launched) => { if (launched) selectObject(surveyorId) })
              }}>Launch Surveyor</button>
            </section>
          )}
          {plotting && world && (
            <CoursePanel
              inputs={plotting}
              objects={world.objects}
              preview={preview}
              routes={course.routes}
              reachable={reachable}
              selectedLabel={selectedRoute?.id === preview?.previewId ? selectedRoute?.label : undefined}
              onSelectRoute={(id, label) => setSelectedRoute({ id, label })}
              error={course.error}
              loading={course.loading}
              disabled={disabled}
              running={snapshot?.running ?? false}
              onChange={setPlotting}
              onRecalculate={() => {
                course.recalculate()
                reachable.recalculate()
              }}
              onCancel={() => setPlotting(null)}
              onIssue={() => {
                if (!preview) return
                void command('commit-course', {
                  previewId: preview.previewId,
                  shipId: preview.shipId,
                }).then((issued) => { if (issued) setPlotting(null) })
              }}
            />
          )}

          {selectedShip ? (
            <SpacecraftInspector
              key={snapshot.instanceId + selectedShip.id}
              ship={selectedShip}
              snapshot={snapshot}
              online={online}
              pending={pending}
              plotting={!!plotting}
              onCommand={command}
              onPlot={(arrivalKind) => {
                setSailDraft(null)
                setPlotting({ shipId: selectedShip.id, destinationId: '', arrivalKind })
              }}
              sailPreview={sailPreview}
              onSailPreview={setSailDraft}
            />
          ) : <details open>
            <summary>Object inspection & orders</summary>
            {selected && world && (
              <div className="details-body">
                <p className="eyebrow">{selected.kind.toUpperCase()}</p>
                <h2>{selected.name}</h2>
                <p className="object-id">{selected.id}</p>
                {selected.parentId && <p className="muted">Orbits {world.objects.find((o) => o.id === selected.parentId)?.name}</p>}
                {!!selected.radiusKm && <p className="muted">Reference radius {selected.radiusKm.toLocaleString()} km</p>}
                <dl>
                  {(['x', 'y', 'z'] as const).map((axis) => (
                    <div key={axis}>
                      <dt>{axis.toUpperCase()}</dt>
                      <dd data-testid={`position-${axis}`}>
                        {selected.position[axis].toLocaleString(undefined, {
                          maximumFractionDigits: 3,
                        })}{' '}
                        <small>km</small>
                      </dd>
                    </div>
                  ))}
                </dl>
                {selected.kind === 'planet' ? (
                  <>
                    <div
                      className="surface-inset"
                      role="img"
                      aria-label="Illustrative planetary terrain with a coordinate grid and sample tactical overlays"
                    >
                      <span className="surface-marker">◇</span>
                      <span className="surface-caption">
                        SURFACE STUDY / {selected.name.toUpperCase()}
                      </span>
                    </div>
                    <p className="muted">
                      Representative terrain and overlays only. No simulated
                      geography or infrastructure.
                    </p>
                  </>
                ) : (
                  <p className="muted">
                    {selected.kind === 'star' ? 'System reference origin and gravitational primary.' : selected.kind === 'station' ? 'Fictional orbital installation.' : 'Natural orbital body.'}
                  </p>
                )}
              </div>
            )}
          </details>}
        </aside>
      </div>
      <details className="history" open>
        <summary>
          Event history <span>{world.events.length} records</span>
        </summary>
        <ol>
          {world.events
            .slice()
            .reverse()
            .map((event) => (
              <li key={event.sequence}>
                <time>{formatTime(event.atTicks)}</time>
                <span className={`event-kind ${event.kind}`}>{event.arrivalLabel ?? (event.kind === 'arrival' ? 'Legacy body-center arrival' : event.kind)}</span>
                <span>{event.message}</span>
              </li>
            ))}
        </ol>
      </details>
      <footer>
        Continuous play runs on the host, even with the browser closed.
        An arrival or Stop pauses Continuous play.
      </footer>
    </main>
  )
}
export default App
