import MapScaleBar from '../MapScaleBar'

export type MapAction = 'zoomIn' | 'zoomOut' | 'reset'

export function PlanetMapControls({ action, kilometresPerPixel, scaleReference }: {
  action: (action: MapAction) => void
  kilometresPerPixel: number
  scaleReference: string
}) {
  return (
    <div className="map-hud">
      <MapScaleBar kilometresPerPixel={kilometresPerPixel} reference={scaleReference} />
      <div className="camera-controls">
        <button type="button" aria-label="Zoom in" onClick={() => action('zoomIn')}>+</button>
        <button type="button" aria-label="Zoom out" onClick={() => action('zoomOut')}>−</button>
        <button type="button" onClick={() => action('reset')}>Reset view</button>
      </div>
    </div>
  )
}
