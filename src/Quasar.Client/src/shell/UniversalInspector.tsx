import CoursePanel from '../CoursePanel.tsx'
import SpacecraftInspector from '../SpacecraftInspector.tsx'
import CelestialInspector from '../planets/CelestialInspector.tsx'
import {
  sailcraftId,
  surveyorId,
  type AutomaticCoursePreview,
  type CoursePreview,
  type LabObject,
  type SailPreview,
  type Snapshot,
} from '../lab.ts'
import type { PlotInputs } from '../useCoursePreview.ts'
import type { useReachableDestinations } from '../useReachableDestinations.ts'
import type { MapStarSystemItem, MapSystemData } from '../map-multiscale/mapDataTypes.ts'
import { KM_PER_AU } from '../map-multiscale/precision.ts'
import {
  objectRefKey,
  type CampaignFamily,
  type GlobalObjectRef,
} from '../map-multiscale/types.ts'
import type { ScopedSystemDefinitionWithFrame } from './shellApi.ts'

export type LegacyControlsBundle = {
  readonly snapshot: Snapshot
  readonly online: boolean
  readonly pending: boolean
  readonly disabled: boolean
  readonly plotting: PlotInputs | null
  readonly preview: CoursePreview | null
  readonly routes: AutomaticCoursePreview | null
  readonly reachable: ReturnType<typeof useReachableDestinations>
  readonly selectedRoute: { readonly id: string; readonly label: string } | null
  readonly courseError: string
  readonly courseLoading: boolean
  readonly sailPreview: SailPreview | null
  readonly onSelectRoute: (id: string, label: string) => void
  readonly onPlottingChange: (next: PlotInputs | null) => void
  readonly onRecalculate: () => void
  readonly onCommitCourse: () => void
  readonly onCommand: (operation: string, fields?: Record<string, unknown>) => Promise<boolean>
  readonly onSailPreview: (next: SailPreview | null) => void
  readonly onLaunchSelect: (localId: string) => void
}

export type UniversalInspectorProps = {
  readonly family: CampaignFamily
  readonly selectedRef: GlobalObjectRef | null
  readonly isTracked: boolean
  readonly systems: readonly MapStarSystemItem[]
  readonly activeSystem: MapSystemData | null
  readonly seededDefinition: ScopedSystemDefinitionWithFrame | null
  readonly legacy?: LegacyControlsBundle
  readonly onFocus: (ref: GlobalObjectRef) => void
  readonly onToggleTrack: (ref: GlobalObjectRef) => void
  readonly onOpenDetails: (ref: GlobalObjectRef) => void
  readonly onCloseMobile?: () => void
}

export default function UniversalInspector({
  family,
  selectedRef,
  isTracked,
  systems,
  activeSystem,
  seededDefinition,
  legacy,
  onFocus,
  onToggleTrack,
  onOpenDetails,
  onCloseMobile,
}: UniversalInspectorProps) {
  if (!selectedRef) {
    return (
      <div className="workbench-pane-scroll" aria-label="Selected object inspector">
        <p className="muted" style={{ margin: 0, fontSize: '0.84rem' }}>
          Select any star system, celestial body, spacecraft, or installation on the map or in the navigator to
          inspect it here.
        </p>
      </div>
    )
  }

  const key = objectRefKey(selectedRef)

  // Resolve system summary if a system is selected
  if (selectedRef.kind === 'system') {
    const sys = systems.find((s) => s.systemId === selectedRef.systemId)
    const def = seededDefinition?.systemId === selectedRef.systemId ? seededDefinition : null
    return (
      <div className="workbench-pane-scroll" aria-label="Selected object inspector">
        <div className="inspector-header">
          <div className="shell-row">
            <span className="inspector-eyebrow">Star System</span>
            {onCloseMobile && (
              <button type="button" className="nav-tree-focus" onClick={onCloseMobile}>
                Close
              </button>
            )}
          </div>
          <h2>{sys?.displayName ?? def?.displayName ?? selectedRef.systemId}</h2>
          <div className="inspector-actions">
            <button type="button" className="shell-btn primary" onClick={() => onFocus(selectedRef)}>
              Focus System
            </button>
            <button type="button" className="shell-btn" onClick={() => onOpenDetails(selectedRef)}>
              Open Details
            </button>
          </div>
        </div>

        <dl className="inspector-facts">
          <div>
            <dt>Knowledge</dt>
            <dd>{sys?.knowledgeLevel ?? def?.knowledgeLevel ?? 'Unknown'}</dd>
          </div>
          <div>
            <dt>Spectral</dt>
            <dd>{sys?.spectralClass ?? def?.spectralClass ?? '—'}</dd>
          </div>
          <div>
            <dt>Distance</dt>
            <dd>
              {sys?.distanceLightYears != null ? `${sys.distanceLightYears.toFixed(2)} ly` : '0.00 ly'}
            </dd>
          </div>
          <div>
            <dt>Simulation</dt>
            <dd>{sys?.isActive ?? def?.isActive ? 'Active' : 'Dormant'}</dd>
          </div>
          {sys?.planetCount != null && (
            <div>
              <dt>Planets</dt>
              <dd>{sys.planetCount}</dd>
            </div>
          )}
          {sys?.wetWorldCount != null && (
            <div>
              <dt>Wet Worlds</dt>
              <dd>{sys.wetWorldCount}</dd>
            </div>
          )}
        </dl>
      </div>
    )
  }

  // Resolve belt if selected
  if (selectedRef.kind === 'belt') {
    const belt = activeSystem?.belts.find((b) => b.id === selectedRef.beltId)
    return (
      <div className="workbench-pane-scroll" aria-label="Selected object inspector">
        <div className="inspector-header">
          <span className="inspector-eyebrow">Small-Body Belt</span>
          <h2>{belt?.name ?? selectedRef.beltId}</h2>
          <div className="inspector-actions">
            <button type="button" className="shell-btn primary" onClick={() => onFocus(selectedRef)}>
              Focus
            </button>
          </div>
        </div>
        {belt && (
          <dl className="inspector-facts">
            <div>
              <dt>Kind</dt>
              <dd>{belt.kind}</dd>
            </div>
            <div>
              <dt>Radial Span</dt>
              <dd>
                {(belt.innerRadiusKm / KM_PER_AU).toFixed(2)}–{(belt.outerRadiusKm / KM_PER_AU).toFixed(2)} AU
              </dd>
            </div>
          </dl>
        )}
      </div>
    )
  }

  // Resolve system-local object (body, spacecraft, installation)
  const obj = activeSystem?.objects.find((o) => objectRefKey(o.ref) === key)
  const legacyWorld = legacy?.snapshot.world
  const legacyObj: LabObject | undefined =
    family === 'legacy' && legacyWorld && obj
      ? legacyWorld.objects.find((o) => o.id === obj.localId)
      : undefined
  const scopedBodyDef =
    family === 'seeded' && obj && seededDefinition?.systemId === activeSystem?.systemId
      ? seededDefinition?.bodies.find((b) => b.localId === obj.localId)
      : undefined

  const speedKmS = obj?.velocityKmPerSecond
    ? Math.hypot(obj.velocityKmPerSecond.x, obj.velocityKmPerSecond.y, obj.velocityKmPerSecond.z)
    : null

  return (
    <div className="workbench-pane-scroll" aria-label="Selected object inspector">
      <div className="inspector-header">
        <div className="shell-row">
          <span className="inspector-eyebrow">{obj?.kind ?? selectedRef.kind}</span>
          {onCloseMobile && (
            <button type="button" className="nav-tree-focus" onClick={onCloseMobile}>
              Close
            </button>
          )}
        </div>
        <h2>{obj?.name ?? (selectedRef.kind === 'body' ? selectedRef.bodyId : selectedRef.kind === 'spacecraft' ? selectedRef.spacecraftId : 'Selected Object')}</h2>
        <div className="inspector-actions">
          <button type="button" className="shell-btn" onClick={() => onFocus(selectedRef)}>
            Focus
          </button>
          <button
            type="button"
            className={`shell-btn ${isTracked ? 'primary' : ''}`}
            onClick={() => onToggleTrack(selectedRef)}
          >
            {isTracked ? 'Tracking' : 'Track'}
          </button>
          <button type="button" className="shell-btn primary" onClick={() => onOpenDetails(selectedRef)}>
            Open Details
          </button>
        </div>
      </div>

      {/* Legacy spacecraft quick launch buttons when eligible */}
      {family === 'legacy' && legacy && legacyWorld && (
        <>
          {legacyWorld.canLaunchSailcraft && (
            <button
              type="button"
              className="shell-btn"
              disabled={legacy.disabled || legacy.snapshot.running}
              onClick={() => {
                void legacy.onCommand('launch-sailcraft').then((ok) => {
                  if (ok) legacy.onLaunchSelect(sailcraftId)
                })
              }}
            >
              Launch Sundiver Sail Trial
            </button>
          )}
          {legacyWorld.canLaunchSurveyor && (
            <button
              type="button"
              className="shell-btn"
              disabled={legacy.disabled || legacy.snapshot.running}
              onClick={() => {
                void legacy.onCommand('launch-surveyor').then((ok) => {
                  if (ok) legacy.onLaunchSelect(surveyorId)
                })
              }}
            >
              Launch Surveyor Fission-Electric
            </button>
          )}
        </>
      )}

      {/* Legacy active course plotting panel */}
      {family === 'legacy' && legacy && legacy.plotting && legacyWorld && (
        <CoursePanel
          inputs={legacy.plotting}
          objects={legacyWorld.objects}
          preview={legacy.preview}
          routes={legacy.routes}
          reachable={legacy.reachable}
          selectedLabel={legacy.selectedRoute?.id === legacy.preview?.previewId ? legacy.selectedRoute?.label : undefined}
          onSelectRoute={legacy.onSelectRoute}
          error={legacy.courseError}
          loading={legacy.courseLoading}
          disabled={legacy.disabled}
          running={legacy.snapshot.running}
          onChange={legacy.onPlottingChange}
          onRecalculate={legacy.onRecalculate}
          onCancel={() => legacy.onPlottingChange(null)}
          onIssue={legacy.onCommitCourse}
        />
      )}

      {/* Full legacy spacecraft inspector & controls */}
      {family === 'legacy' && legacy && legacyObj?.kind === 'spacecraft' ? (
        <SpacecraftInspector
          key={`${legacy.snapshot.instanceId}:${legacyObj.id}`}
          ship={legacyObj}
          snapshot={legacy.snapshot}
          online={legacy.online}
          pending={legacy.pending}
          plotting={Boolean(legacy.plotting)}
          onCommand={legacy.onCommand}
          onPlot={(arrivalKind) => {
            legacy.onSailPreview(null)
            legacy.onPlottingChange({ shipId: legacyObj.id, destinationId: '', arrivalKind })
          }}
          sailPreview={legacy.sailPreview}
          onSailPreview={legacy.onSailPreview}
        />
      ) : (
        <>
          {obj && (
            <dl className="inspector-facts">
              <div>
                <dt>X</dt>
                <dd>{obj.positionKm.x.toLocaleString(undefined, { maximumFractionDigits: 1 })} km</dd>
              </div>
              <div>
                <dt>Y</dt>
                <dd>{obj.positionKm.y.toLocaleString(undefined, { maximumFractionDigits: 1 })} km</dd>
              </div>
              <div>
                <dt>Z</dt>
                <dd>{obj.positionKm.z.toLocaleString(undefined, { maximumFractionDigits: 1 })} km</dd>
              </div>
              {speedKmS != null && (
                <div>
                  <dt>Speed</dt>
                  <dd>{speedKmS.toFixed(2)} km/s</dd>
                </div>
              )}
              {obj.radiusKm > 0 && (
                <div>
                  <dt>Radius</dt>
                  <dd>{obj.radiusKm.toLocaleString(undefined, { maximumFractionDigits: 1 })} km</dd>
                </div>
              )}
              {obj.orbit && (
                <div>
                  <dt>Orbit SMA</dt>
                  <dd>
                    {obj.orbit.semiMajorAxisKm >= KM_PER_AU * 0.1
                      ? `${(obj.orbit.semiMajorAxisKm / KM_PER_AU).toFixed(3)} AU`
                      : `${obj.orbit.semiMajorAxisKm.toLocaleString(undefined, { maximumFractionDigits: 0 })} km`}
                  </dd>
                </div>
              )}
            </dl>
          )}

          {scopedBodyDef && (
            <dl className="inspector-facts">
              <div>
                <dt>Environment</dt>
                <dd>{scopedBodyDef.environmentClass ?? (scopedBodyDef.isSurveyed ? 'Surveyed' : 'Unsurveyed')}</dd>
              </div>
              <div>
                <dt>Surface</dt>
                <dd>{scopedBodyDef.hasSolidSurface ? 'Solid surface' : 'Pressure level'}</dd>
              </div>
              {scopedBodyDef.massEarth != null && (
                <div>
                  <dt>Mass</dt>
                  <dd>{scopedBodyDef.massEarth.toFixed(3)} M⊕</dd>
                </div>
              )}
              {scopedBodyDef.estimatedSurfaceTemperatureK != null && (
                <div>
                  <dt>Surface Temp</dt>
                  <dd>{scopedBodyDef.estimatedSurfaceTemperatureK.toFixed(0)} K</dd>
                </div>
              )}
            </dl>
          )}

          {family === 'seeded' && obj?.kind === 'spacecraft' && (
            <p className="muted" style={{ margin: 0, fontSize: '0.8rem' }}>
              Active orbital telemetry from the seeded simulation clock. Player-issued flight orders for multi-system
              campaigns are planned for a future gameplay milestone.
            </p>
          )}

          {family === 'legacy' && legacy && legacyObj && legacyObj.kind !== 'station' && (
            <CelestialInspector
              key={`${legacy.snapshot.instanceId}:${legacyObj.id}`}
              object={legacyObj}
              instanceId={legacy.snapshot.instanceId}
              online={legacy.online}
            />
          )}

          {obj?.kind === 'station' && (
            <p className="muted" style={{ margin: 0, fontSize: '0.8rem' }}>
              Orbital installation in {activeSystem?.displayName ?? 'this system'}. Open Details for orbital facts and
              parent-body links.
            </p>
          )}
        </>
      )}
    </div>
  )
}
