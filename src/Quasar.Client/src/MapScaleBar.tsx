import { mapRuler } from './mapRuler'

export default function MapScaleBar({ kilometresPerPixel, reference }: {
  kilometresPerPixel: number
  reference?: string
}) {
  const ruler = mapRuler(kilometresPerPixel)
  if (!ruler) return null

  return (
    <div className="map-scale" role="group" aria-label="Map scale">
      <span>{ruler.label}{reference && ` ${reference}`}</span>
      <span className="map-scale-line" style={{ width: ruler.width }} aria-hidden="true" />
    </div>
  )
}
