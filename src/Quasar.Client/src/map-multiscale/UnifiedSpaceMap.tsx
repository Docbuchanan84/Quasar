import { lazy, Suspense, useCallback, useEffect, useMemo, useState } from 'react'
import MapBoundary from '../MapBoundary.tsx'
import {
  applyTrackedAnchor,
  findMatchingZoomPreset,
  focusObjectCamera,
  formatLocationAndScale,
  getZoomPresets,
  resetCameraForScope,
  setCameraViewSpan,
  zoomCameraCentered,
  type ZoomPreset,
  type ZoomPresetGroup,
} from './cameraActions.ts'
import type { MapStarSystemItem, MapSystemData } from './mapDataTypes.ts'
import { formatMultiscaleRuler } from './scaleAndLod.ts'
import {
  objectRefKey,
  type GlobalObjectRef,
  type MapOverlayFlags,
  type MultiscaleCameraState,
} from './types.ts'
import './multiscaleMap.css'

const MultiscaleMap2d = lazy(() => import('./MultiscaleMap2d.tsx'))
const MultiscaleMap3d = lazy(() => import('./MultiscaleMap3d.tsx'))

type AmbiguousMenuState = {
  readonly candidates: readonly { readonly ref: GlobalObjectRef; readonly label: string }[]
  readonly screenX: number
  readonly screenY: number
}

export type UnifiedSpaceMapProps = {
  readonly camera: MultiscaleCameraState
  readonly interstellarUnit?: 'ly' | 'pc'
  readonly systems: readonly MapStarSystemItem[]
  readonly activeSystem: MapSystemData | null
  readonly selectedRef: GlobalObjectRef | null
  readonly loadingScope?: boolean
  readonly onCameraChange: (next: MultiscaleCameraState) => void
  readonly onSelect: (ref: GlobalObjectRef) => void
}

export default function UnifiedSpaceMap({
  camera,
  interstellarUnit = 'ly',
  systems,
  activeSystem,
  selectedRef,
  loadingScope = false,
  onCameraChange,
  onSelect,
}: UnifiedSpaceMapProps) {
  const [viewport, setViewport] = useState({ width: 960, height: 600 })
  const [overlaysOpen, setOverlaysOpen] = useState(false)
  const [ambiguous, setAmbiguous] = useState<AmbiguousMenuState | null>(null)

  // Keep tracked object centered as authoritative snapshots advance.
  useEffect(() => {
    const next = applyTrackedAnchor(camera, activeSystem)
    if (next !== camera) onCameraChange(next)
  }, [camera, activeSystem, onCameraChange])

  const handleViewportResize = useCallback((width: number, height: number) => {
    setViewport((prev) => (prev.width === width && prev.height === height ? prev : { width, height }))
  }, [])

  const handleSelect = useCallback(
    (ref: GlobalObjectRef) => {
      setAmbiguous(null)
      onSelect(ref)
    },
    [onSelect],
  )

  const handleAmbiguousPick = useCallback(
    (candidates: readonly { readonly ref: GlobalObjectRef; readonly label: string }[], screenX: number, screenY: number) => {
      setAmbiguous({ candidates, screenX, screenY })
    },
    [],
  )

  const ruler = useMemo(
    () => formatMultiscaleRuler(camera.kmPerCssPixel, { interstellarUnit }),
    [camera.kmPerCssPixel, interstellarUnit],
  )

  const locationMeta = useMemo(
    () =>
      formatLocationAndScale(
        camera,
        activeSystem,
        systems,
        Math.min(viewport.width, viewport.height),
        interstellarUnit,
      ),
    [camera, activeSystem, systems, viewport, interstellarUnit],
  )

  const zoomPresets = useMemo(
    () =>
      getZoomPresets({
        includeGalactic: !camera.lockToSingleSystem,
        interstellarUnit,
      }),
    [camera.lockToSingleSystem, interstellarUnit],
  )

  const zoomPresetGroups = useMemo(() => {
    const groups = new Map<ZoomPresetGroup, ZoomPreset[]>()
    for (const preset of zoomPresets) {
      const bucket = groups.get(preset.group)
      if (bucket) bucket.push(preset)
      else groups.set(preset.group, [preset])
    }
    return [...groups.entries()]
  }, [zoomPresets])

  const currentViewSpanKm = camera.kmPerCssPixel * Math.max(240, Math.min(viewport.width, viewport.height))
  const activeZoomPresetId = findMatchingZoomPreset(currentViewSpanKm, zoomPresets)?.id ?? ''

  const toggleOverlay = (key: keyof MapOverlayFlags) => {
    onCameraChange({
      ...camera,
      overlays: { ...camera.overlays, [key]: !camera.overlays[key] },
    })
  }

  const isTrackingSelected =
    selectedRef !== null &&
    camera.trackedRef !== null &&
    objectRefKey(selectedRef) === objectRefKey(camera.trackedRef)

  const Renderer = camera.rendererMode === '2d' ? MultiscaleMap2d : MultiscaleMap3d

  return (
    <div className="multiscale-map-shell">
      <div className="multiscale-top-hud">
        <div className="multiscale-location-pill" aria-live="polite">
          <strong>{locationMeta.location}</strong>
          <span className="ms-sep">·</span>
          <span>{locationMeta.bandLabel}</span>
          {camera.trackedRef && <span className="ms-track-badge">Tracking</span>}
          {loadingScope && <span className="ms-loading-dot">Loading…</span>}
        </div>

        <div className="multiscale-top-controls">
          {!camera.lockToSingleSystem && camera.anchor.kind === 'system' && (
            <button
              type="button"
              className="ms-btn"
              onClick={() =>
                onCameraChange(
                  focusObjectCamera(
                    camera,
                    { kind: 'region', regionId: 'local-region' },
                    systems,
                    activeSystem,
                    viewport.width,
                    viewport.height,
                    false,
                  ),
                )
              }
            >
              Galaxy View
            </button>
          )}
          <div className="ms-segmented" role="group" aria-label="Map projection mode">
            <button
              type="button"
              className={camera.rendererMode === '2d' ? 'active' : ''}
              onClick={() => onCameraChange({ ...camera, rendererMode: '2d' })}
            >
              2D
            </button>
            <button
              type="button"
              className={camera.rendererMode === '3d' ? 'active' : ''}
              onClick={() => onCameraChange({ ...camera, rendererMode: '3d' })}
            >
              3D
            </button>
          </div>
          <div className="ms-overlay-wrap">
            <button
              type="button"
              className={`ms-btn ${overlaysOpen ? 'active' : ''}`}
              aria-expanded={overlaysOpen}
              onClick={() => setOverlaysOpen((v) => !v)}
            >
              Overlays
            </button>
            {overlaysOpen && (
              <div className="ms-popover" role="group" aria-label="Map overlays">
                {(
                  [
                    ['orbits', 'Orbits'],
                    ['labels', 'Labels'],
                    ['courses', 'Trajectories'],
                    ['belts', 'Belts'],
                    ['atmospheres', 'Atmospheres'],
                    ['grid', 'Reference Grid'],
                  ] as const
                ).map(([key, label]) => (
                  <label key={key} className="ms-check">
                    <input
                      type="checkbox"
                      checked={camera.overlays[key]}
                      onChange={() => toggleOverlay(key)}
                    />
                    <span>{label}</span>
                  </label>
                ))}
              </div>
            )}
          </div>
        </div>
      </div>

      <MapBoundary key={camera.rendererMode}>
        <Suspense fallback={<div className="ms-loading">Initializing {camera.rendererMode.toUpperCase()} map…</div>}>
          <Renderer
            camera={camera}
            interstellarUnit={interstellarUnit}
            systems={systems}
            activeSystem={activeSystem}
            selectedRef={selectedRef}
            onCameraChange={onCameraChange}
            onSelect={handleSelect}
            onAmbiguousPick={handleAmbiguousPick}
            onViewportResize={handleViewportResize}
          />
        </Suspense>
      </MapBoundary>

      {ambiguous && (
        <div
          className="ms-pick-popover"
          role="dialog"
          aria-label="Select overlapping object"
          style={{
            left: Math.max(8, Math.min(viewport.width - 210, ambiguous.screenX + 12)),
            top: Math.max(48, Math.min(viewport.height - 180, ambiguous.screenY - 12)),
          }}
        >
          <div className="ms-pick-header">
            <span>Select object ({ambiguous.candidates.length})</span>
            <button type="button" className="ms-pick-close" onClick={() => setAmbiguous(null)} aria-label="Close picker">
              ×
            </button>
          </div>
          <ul>
            {ambiguous.candidates.map((cand) => (
              <li key={objectRefKey(cand.ref)}>
                <button
                  type="button"
                  onClick={() => handleSelect(cand.ref)}
                >
                  <span>{cand.label}</span>
                  <span className="ms-pick-kind">{cand.ref.kind}</span>
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}

      <div className="multiscale-bottom-hud">
        {ruler && (
          <div className="ms-scale-bar" role="group" aria-label="Map scale">
            <span>
              {ruler.label}
              {camera.rendererMode === '3d' ? ' at focus depth' : ''}
            </span>
            <span className="ms-scale-line" style={{ width: ruler.widthPx }} aria-hidden="true" />
          </div>
        )}

        <div className="ms-camera-bar" role="group" aria-label="Map camera controls">
          <div className="ms-zoom-controls" role="group" aria-label="Zoom controls">
            <button
              type="button"
              className="ms-btn ms-btn-zoom"
              aria-label="Zoom in"
              onClick={() =>
                onCameraChange(
                  zoomCameraCentered(camera, 0.55, viewport.width, viewport.height, systems, activeSystem),
                )
              }
            >
              +
            </button>
            <button
              type="button"
              className="ms-btn ms-btn-zoom"
              aria-label="Zoom out"
              onClick={() =>
                onCameraChange(
                  zoomCameraCentered(camera, 1.8, viewport.width, viewport.height, systems, activeSystem),
                )
              }
            >
              −
            </button>
            <select
              className="ms-zoom-select"
              aria-label="Preset zoom level"
              value={activeZoomPresetId}
              onChange={(event) => {
                const preset = zoomPresets.find((item) => item.id === event.target.value)
                if (!preset) return
                onCameraChange(
                  setCameraViewSpan(
                    camera,
                    preset.spanKm,
                    viewport.width,
                    viewport.height,
                    systems,
                    activeSystem,
                  ),
                )
              }}
            >
              <option value="" disabled>
                Zoom preset…
              </option>
              {zoomPresetGroups.map(([groupLabel, items]) => (
                <optgroup key={groupLabel} label={groupLabel}>
                  {items.map((preset) => (
                    <option key={preset.id} value={preset.id}>
                      {preset.label}
                    </option>
                  ))}
                </optgroup>
              ))}
            </select>
          </div>

          <div className="ms-camera-actions" role="group" aria-label="Camera target controls">
            <button
              type="button"
              className="ms-btn ms-btn-action"
              disabled={!selectedRef}
              onClick={() =>
                selectedRef &&
                onCameraChange(
                  focusObjectCamera(camera, selectedRef, systems, activeSystem, viewport.width, viewport.height, false),
                )
              }
            >
              Focus
            </button>
            <button
              type="button"
              className={`ms-btn ms-btn-action ms-btn-track ${isTrackingSelected ? 'active' : ''}`}
              aria-pressed={isTrackingSelected}
              disabled={!selectedRef}
              onClick={() => {
                if (!selectedRef) return
                if (isTrackingSelected) {
                  onCameraChange({ ...camera, trackedRef: null })
                } else {
                  onCameraChange(
                    focusObjectCamera(camera, selectedRef, systems, activeSystem, viewport.width, viewport.height, true),
                  )
                }
              }}
            >
              {isTrackingSelected ? 'Tracking' : 'Track'}
            </button>
            <button
              type="button"
              className="ms-btn ms-btn-action"
              onClick={() =>
                onCameraChange(
                  resetCameraForScope(camera, activeSystem, systems, viewport.width, viewport.height),
                )
              }
            >
              Reset
            </button>
          </div>
        </div>
      </div>
    </div>
  )
}
