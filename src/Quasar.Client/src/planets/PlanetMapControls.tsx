export type MapAction = 'zoomIn' | 'zoomOut' | 'reset'

export function PlanetMapControls({ action }: { action: (action: MapAction) => void }) {
  return (
    <div className="map-hud">
      <div className="camera-controls">
        <button type="button" aria-label="Zoom in" onClick={() => action('zoomIn')}>+</button>
        <button type="button" aria-label="Zoom out" onClick={() => action('zoomOut')}>−</button>
        <button type="button" onClick={() => action('reset')}>Reset view</button>
      </div>
    </div>
  )
}
