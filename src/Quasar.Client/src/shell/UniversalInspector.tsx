import { useEffect, useRef } from 'react'
import CoursePanel from '../CoursePanel.tsx'
import SpacecraftInspector from '../SpacecraftInspector.tsx'
import CelestialInspector from '../planets/CelestialInspector.tsx'
import {
  buildPlanetArtSpec,
  describePlanetAtmosphere,
  formatRotationPeriod,
} from '../planets/planetArtModel.ts'
import ObjectPreviewCard, { type ObjectPreviewKind } from './ObjectPreviewCard.tsx'

function formatEnvironmentClass(value?: string | null): string {
  if (!value) return 'Unsurveyed'
  return value.replace(/([a-z])([A-Z])/g, '$1 $2').replace(/\s+Atmosphere$/i, '')
}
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
import type { BodyTerrestrialSummary, SystemTerrestrialSummary } from '../planets/planetary.ts'
import type { ScopedSystemDefinitionWithFrame } from './shellApi.ts'

function formatTerrestrialBreakdown(summary: BodyTerrestrialSummary | SystemTerrestrialSummary): string {
  if (summary.totalEntities === 0) return 'None'
  const parts: string[] = []
  if (summary.groundUnits > 0) parts.push(`${summary.groundUnits} ground`)
  if (summary.surfaceVessels > 0) parts.push(`${summary.surfaceVessels} naval`)
  if (summary.submarines > 0) parts.push(`${summary.submarines} sub`)
  if (summary.atmosphericCraft > 0) parts.push(`${summary.atmosphericCraft} air`)
  if (summary.facilities > 0) parts.push(`${summary.facilities} facility`)
  if (summary.activeOrders > 0) parts.push(`${summary.activeOrders} active`)
  return parts.join(' · ')
}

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
  readonly sailPreviewEndpoint?: { readonly url: string; readonly headers?: Record<string, string> }
}

export type UniversalInspectorProps = {
  readonly family: CampaignFamily
  readonly selectedRef: GlobalObjectRef | null
  readonly isTracked: boolean
  readonly systems: readonly MapStarSystemItem[]
  readonly activeSystem: MapSystemData | null
  readonly seededDefinition: ScopedSystemDefinitionWithFrame | null
  readonly terrestrialSummary?: SystemTerrestrialSummary | null
  readonly legacy?: LegacyControlsBundle
  readonly showAtmospheres?: boolean
  readonly onToggleAtmospheres?: () => void
  readonly onFocus: (ref: GlobalObjectRef) => void
  readonly onToggleTrack: (ref: GlobalObjectRef) => void
  readonly onOpenDetails: (ref: GlobalObjectRef) => void
  readonly onOpenOrders?: (ref: GlobalObjectRef, label?: string) => void
  readonly onCloseMobile?: () => void
}

export default function UniversalInspector({
  family,
  selectedRef,
  isTracked,
  systems,
  activeSystem,
  seededDefinition,
  terrestrialSummary,
  legacy,
  showAtmospheres = true,
  onToggleAtmospheres,
  onFocus,
  onToggleTrack,
  onOpenDetails,
  onOpenOrders,
  onCloseMobile,
}: UniversalInspectorProps) {
  const scrollRef = useRef<HTMLDivElement>(null)
  const key = selectedRef ? objectRefKey(selectedRef) : null

  useEffect(() => {
    if (scrollRef.current) scrollRef.current.scrollTop = 0
  }, [key])

  if (!selectedRef || !key) {
    return (
      <div ref={scrollRef} className="workbench-pane-scroll" aria-label="Selected object inspector">
        <p className="muted" style={{ margin: 0, fontSize: '0.84rem' }}>
          Select any star system, celestial body, spacecraft, or installation on the map or in the navigator to
          inspect it here.
        </p>
      </div>
    )
  }

  // Resolve system summary if a system is selected
  if (selectedRef.kind === 'system') {
    const sys = systems.find((s) => s.systemId === selectedRef.systemId)
    const def = seededDefinition?.systemId === selectedRef.systemId ? seededDefinition : null
    const sysName = sys?.displayName ?? def?.displayName ?? selectedRef.systemId
    const spectral = sys?.spectralClass ?? def?.spectralClass
    const distLy = sys?.distanceLightYears
    return (
      <div ref={scrollRef} className="workbench-pane-scroll" aria-label="Selected object inspector">
        <div className="inspector-header">
          <div className="shell-row">
            <span className="inspector-eyebrow">Star System</span>
            {onCloseMobile && (
              <button type="button" className="nav-tree-focus" onClick={onCloseMobile}>
                Close
              </button>
            )}
          </div>
          <h2>{sysName}</h2>
          <div className="inspector-actions">
            <button type="button" className="shell-btn primary" onClick={() => onFocus(selectedRef)}>
              Focus System
            </button>
            <button type="button" className="shell-btn" onClick={() => onOpenDetails(selectedRef)}>
              Open Details
            </button>
            {onOpenOrders && (
              <button type="button" className="shell-btn" onClick={() => onOpenOrders(selectedRef, sysName)}>
                Orders
              </button>
            )}
          </div>
        </div>

        <ObjectPreviewCard
          id={selectedRef.systemId}
          name={sysName}
          kind="system"
          spectralClass={spectral}
          subtitle={`${spectral ?? 'Star System'}${distLy != null ? ` · ${distLy.toFixed(1)} ly` : ''}`}
        />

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
          {(() => {
            const sysTerr =
              terrestrialSummary?.systemId === selectedRef.systemId
                ? terrestrialSummary
                : def?.terrestrialSummary ?? null
            const knowledge = (sys?.knowledgeLevel ?? def?.knowledgeLevel ?? '').toLowerCase()
            const isUnsurveyed = !sysTerr && knowledge !== 'surveyed' && knowledge !== 'visited'
            if (!sysTerr && !isUnsurveyed) return null
            return (
              <div>
                <dt>Terrestrial Forces</dt>
                <dd>{sysTerr ? formatTerrestrialBreakdown(sysTerr) : 'Unsurveyed'}</dd>
              </div>
            )
          })()}
        </dl>
      </div>
    )
  }

  // Resolve belt if selected
  if (selectedRef.kind === 'belt') {
    const belt = activeSystem?.belts.find((b) => b.id === selectedRef.beltId)
    const beltName = belt?.name ?? selectedRef.beltId
    return (
      <div ref={scrollRef} className="workbench-pane-scroll" aria-label="Selected object inspector">
        <div className="inspector-header">
          <span className="inspector-eyebrow">Small-Body Belt</span>
          <h2>{beltName}</h2>
          <div className="inspector-actions">
            <button type="button" className="shell-btn primary" onClick={() => onFocus(selectedRef)}>
              Focus
            </button>
          </div>
        </div>
        <ObjectPreviewCard
          id={selectedRef.beltId}
          name={beltName}
          kind="belt"
          subtitle={belt ? `${belt.kind} · ${(belt.innerRadiusKm / KM_PER_AU).toFixed(2)}–${(belt.outerRadiusKm / KM_PER_AU).toFixed(2)} AU` : 'Small-body belt'}
        />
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
  const controlWorld = legacy?.snapshot.world
  const controlObj: LabObject | undefined =
    controlWorld && obj
      ? controlWorld.objects.find((o) => o.id === obj.localId)
      : undefined
  const scopedBodyDef =
    family === 'seeded' && obj && seededDefinition?.systemId === activeSystem?.systemId
      ? seededDefinition?.bodies.find((b) => b.localId === obj.localId)
      : undefined

  const speedKmS = obj?.velocityKmPerSecond
    ? Math.hypot(obj.velocityKmPerSecond.x, obj.velocityKmPerSecond.y, obj.velocityKmPerSecond.z)
    : null

  const displayName =
    obj?.name ??
    (selectedRef.kind === 'body'
      ? selectedRef.bodyId
      : selectedRef.kind === 'spacecraft'
        ? selectedRef.spacecraftId
        : 'Selected Object')
  const previewKind: ObjectPreviewKind =
    obj?.kind === 'star' ||
    obj?.kind === 'planet' ||
    obj?.kind === 'moon' ||
    obj?.kind === 'spacecraft' ||
    obj?.kind === 'station'
      ? obj.kind
      : selectedRef.kind === 'spacecraft'
        ? 'spacecraft'
        : selectedRef.kind === 'installation'
          ? 'station'
          : 'small-body'
  const spacecraftDrive: 'torch' | 'sail' | 'electric' | 'generic' =
    controlObj?.solarSail || controlObj?.id === sailcraftId
      ? 'sail'
      : controlObj?.shipStatus?.electricDrive
        ? 'electric'
        : controlObj?.shipStatus?.propulsion
          ? 'torch'
          : 'generic'
  const previewSubtitle =
    previewKind === 'spacecraft'
      ? spacecraftDrive === 'sail'
        ? 'Solar sail vessel (placeholder schematic)'
        : spacecraftDrive === 'electric'
          ? 'Fission-electric vessel (placeholder schematic)'
          : spacecraftDrive === 'torch'
            ? 'Fusion torch vessel (placeholder schematic)'
            : 'Orbital spacecraft (placeholder schematic)'
      : previewKind === 'star'
        ? `${seededDefinition?.spectralClass ?? 'Primary star'}${obj && obj.radiusKm > 0 ? ` · ${obj.radiusKm.toLocaleString(undefined, { maximumFractionDigits: 0 })} km` : ''}`
        : scopedBodyDef
          ? `${formatEnvironmentClass(scopedBodyDef.environmentClass)} · ${scopedBodyDef.hasSolidSurface ? 'Solid surface' : 'Pressure level'}`
          : obj && obj.radiusKm > 0
            ? `Radius ${obj.radiusKm.toLocaleString(undefined, { maximumFractionDigits: 0 })} km`
            : undefined

  const atmosphereInfo =
    obj?.art && (obj.kind === 'planet' || obj.kind === 'moon' || obj.kind === 'small-body')
      ? describePlanetAtmosphere(obj.art)
      : null
  const rotationLabel =
    obj?.art && (obj.kind === 'planet' || obj.kind === 'moon' || obj.kind === 'small-body')
      ? (() => {
          const spec = buildPlanetArtSpec(obj.art)
          return formatRotationPeriod(spec.rotationPeriodHours, spec.tidallyLocked)
        })()
      : null

  return (
    <div ref={scrollRef} className="workbench-pane-scroll" aria-label="Selected object inspector">
      <div className="inspector-header">
        <div className="shell-row">
          <span className="inspector-eyebrow">{obj?.kind ?? selectedRef.kind}</span>
          {onCloseMobile && (
            <button type="button" className="nav-tree-focus" onClick={onCloseMobile}>
              Close
            </button>
          )}
        </div>
        <h2>{displayName}</h2>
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
          {onOpenOrders && (
            <button type="button" className="shell-btn" onClick={() => onOpenOrders(selectedRef, displayName)}>
              Orders
            </button>
          )}
          {atmosphereInfo?.hasAtmosphere && onToggleAtmospheres && (
            <button
              type="button"
              className={`shell-btn ${showAtmospheres ? 'primary' : ''}`}
              onClick={onToggleAtmospheres}
              title="Toggle procedural atmosphere clouds and haze across 2D, 3D, and preview"
            >
              Atmo: {showAtmospheres ? 'On' : 'Off'}
            </button>
          )}
        </div>
      </div>

      <ObjectPreviewCard
        id={obj?.localId ?? key}
        name={displayName}
        kind={previewKind}
        environmentClass={scopedBodyDef?.environmentClass}
        spectralClass={seededDefinition?.spectralClass}
        planetArt={obj?.art}
        includeAtmosphere={showAtmospheres}
        spacecraftDrive={spacecraftDrive}
        thrusting={Boolean(obj?.mapThrusting)}
        subtitle={previewSubtitle}
      />

      {/* Legacy spacecraft quick launch buttons when eligible */}
      {family === 'legacy' && legacy && controlWorld && (
        <>
          {controlWorld.canLaunchSailcraft && (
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
          {controlWorld.canLaunchSurveyor && (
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

      {/* Active course plotting panel (Legacy & Seeded) */}
      {legacy && legacy.plotting && controlWorld && (
        <CoursePanel
          inputs={legacy.plotting}
          objects={controlWorld.objects}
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

      {/* Full spacecraft inspector & controls (Legacy & Seeded) */}
      {legacy && controlObj?.kind === 'spacecraft' ? (
        <SpacecraftInspector
          key={`${legacy.snapshot.instanceId}:${activeSystem?.systemId ?? 'sys'}:${controlObj.id}`}
          ship={controlObj}
          snapshot={legacy.snapshot}
          online={legacy.online}
          pending={legacy.pending}
          plotting={Boolean(legacy.plotting)}
          onCommand={legacy.onCommand}
          onPlot={(arrivalKind) => {
            legacy.onSailPreview(null)
            legacy.onPlottingChange({ shipId: controlObj.id, destinationId: '', arrivalKind })
          }}
          sailPreview={legacy.sailPreview}
          onSailPreview={legacy.onSailPreview}
          sailPreviewEndpoint={legacy.sailPreviewEndpoint}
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
                <dd>{formatEnvironmentClass(scopedBodyDef.environmentClass)}</dd>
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
              {atmosphereInfo && (
                <div>
                  <dt>Atmosphere</dt>
                  <dd>
                    {atmosphereInfo.hasAtmosphere
                      ? `${atmosphereInfo.label} (${atmosphereInfo.pressureLabel})`
                      : atmosphereInfo.label}
                  </dd>
                </div>
              )}
              {atmosphereInfo?.composition && (
                <div>
                  <dt>Gases</dt>
                  <dd>{atmosphereInfo.composition}</dd>
                </div>
              )}
              {rotationLabel && (
                <div>
                  <dt>Rotation</dt>
                  <dd>{rotationLabel}</dd>
                </div>
              )}
              {scopedBodyDef.kind.toLowerCase() !== 'star' && (() => {
                const liveBodyTerr =
                  terrestrialSummary?.systemId === activeSystem?.systemId
                    ? terrestrialSummary?.byBody.find((b) => b.bodyId === scopedBodyDef.localId) ?? null
                    : null
                const bodyTerr = liveBodyTerr ?? scopedBodyDef.terrestrialSummary ?? null
                return (
                  <div>
                    <dt>Terrestrial Assets</dt>
                    <dd>
                      {scopedBodyDef.isSurveyed || bodyTerr
                        ? formatTerrestrialBreakdown(
                            bodyTerr ?? {
                              bodyId: scopedBodyDef.localId,
                              groundUnits: 0,
                              surfaceVessels: 0,
                              submarines: 0,
                              atmosphericCraft: 0,
                              facilities: 0,
                              activeOrders: 0,
                              totalEntities: 0,
                            },
                          )
                        : 'Unsurveyed'}
                    </dd>
                  </div>
                )
              })()}
            </dl>
          )}

          {!scopedBodyDef && (atmosphereInfo || rotationLabel) && (
            <dl className="inspector-facts">
              {atmosphereInfo && (
                <div>
                  <dt>Atmosphere</dt>
                  <dd>
                    {atmosphereInfo.hasAtmosphere
                      ? `${atmosphereInfo.label} (${atmosphereInfo.pressureLabel})`
                      : atmosphereInfo.label}
                  </dd>
                </div>
              )}
              {atmosphereInfo?.composition && (
                <div>
                  <dt>Gases</dt>
                  <dd>{atmosphereInfo.composition}</dd>
                </div>
              )}
              {rotationLabel && (
                <div>
                  <dt>Rotation</dt>
                  <dd>{rotationLabel}</dd>
                </div>
              )}
            </dl>
          )}

          {family === 'legacy' && legacy && controlObj && controlObj.kind !== 'station' && (
            <CelestialInspector
              key={`${legacy.snapshot.instanceId}:${controlObj.id}`}
              object={controlObj}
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
