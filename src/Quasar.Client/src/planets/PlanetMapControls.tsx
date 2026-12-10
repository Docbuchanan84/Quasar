import MapScaleBar from '../MapScaleBar'
import PlanetActionIcon from './PlanetActionIcon'

export type MapAction = 'zoomIn' | 'zoomOut' | 'reset'

export function PlanetMapControls({ action, kilometresPerPixel }: {
  action: (action: MapAction) => void
  kilometresPerPixel: number
}) {
  return (
    <div className="map-hud">
      <MapScaleBar kilometresPerPixel={kilometresPerPixel} />
      <div className="camera-controls planet-camera-controls">
        <button type="button" aria-label="Zoom in" onClick={() => action('zoomIn')}>+</button>
        <button type="button" aria-label="Zoom out" onClick={() => action('zoomOut')}>−</button>
        <button type="button" aria-label="Reset view" title="Reset view" onClick={() => action('reset')}>
          <PlanetActionIcon name="reset" />
        </button>
      </div>
    </div>
  )
}
