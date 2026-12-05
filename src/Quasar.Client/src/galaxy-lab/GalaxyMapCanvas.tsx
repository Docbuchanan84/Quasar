import { useState } from 'react'
import type { GalaxySystemSummary } from './universeApi'

type ProjectionPlane = 'xy' | 'xz'

export default function GalaxyMapCanvas({
  systems,
  selectedSystemId,
  radiusParsecs,
  onSelect,
}: {
  systems: GalaxySystemSummary[]
  selectedSystemId: string | null
  radiusParsecs: number
  onSelect: (system: GalaxySystemSummary) => void
}) {
  const [plane, setPlane] = useState<ProjectionPlane>('xy')
  const scale = Math.max(1, radiusParsecs)
  const size = 420
  const half = size / 2
  const pad = 28

  const project = (system: GalaxySystemSummary) => {
    const a = system.xParsecs
    const b = plane === 'xy' ? system.yParsecs : system.zParsecs
    const depth = plane === 'xy' ? system.zParsecs : system.yParsecs
    const px = half + (a / scale) * (half - pad)
    const py = half - (b / scale) * (half - pad)
    const depthFactor = Math.max(0.45, Math.min(1.35, 1 + depth / (scale * 2.2)))
    return { px, py, depthFactor }
  }

  return (
    <div className="galaxy-map-shell">
      <div className="galaxy-map-toolbar">
        <span className="muted">3D Galactic Region (Sol origin · ±{scale.toFixed(1)} pc)</span>
        <div className="segmented" role="group" aria-label="Galactic projection plane">
          <button
            type="button"
            className={plane === 'xy' ? 'active' : ''}
            onClick={() => setPlane('xy')}
          >
            Top (X–Y)
          </button>
          <button
            type="button"
            className={plane === 'xz' ? 'active' : ''}
            onClick={() => setPlane('xz')}
          >
            Edge (X–Z)
          </button>
        </div>
      </div>

      <svg
        className="galaxy-svg"
        viewBox={`0 0 ${size} ${size}`}
        role="img"
        aria-label={`Galaxy map showing ${systems.length} systems in ${plane.toUpperCase()} plane`}
      >
        <circle cx={half} cy={half} r={half - pad} className="galaxy-ring" />
        <circle cx={half} cy={half} r={(half - pad) * 0.5} className="galaxy-ring subtle" />
        <line x1={pad} y1={half} x2={size - pad} y2={half} className="galaxy-axis" />
        <line x1={half} y1={pad} x2={half} y2={size - pad} className="galaxy-axis" />

        {systems.map((system) => {
          const { px, py, depthFactor } = project(system)
          const selected = system.systemId === selectedSystemId
          const r = (system.isAuthored ? 6 : 4.2) * depthFactor
          return (
            <g
              key={system.systemId}
              className="galaxy-node"
              tabIndex={0}
              role="button"
              aria-label={`${system.displayName} (${system.xParsecs.toFixed(1)}, ${system.yParsecs.toFixed(1)}, ${system.zParsecs.toFixed(1)} pc)`}
              onClick={() => onSelect(system)}
              onKeyDown={(event) => {
                if (event.key === 'Enter' || event.key === ' ') {
                  event.preventDefault()
                  onSelect(system)
                }
              }}
            >
              {(system.wetWorldCount ?? 0) > 0 && (
                <circle cx={px} cy={py} r={r + 2.6} className="galaxy-wet-ring" />
              )}
              {system.isActive && <circle cx={px} cy={py} r={r + 5} className="galaxy-active-ring" />}
              {selected && <circle cx={px} cy={py} r={r + 8.5} className="galaxy-selected-ring" />}
              <circle
                cx={px}
                cy={py}
                r={r}
                className={system.isAuthored ? 'galaxy-star sol' : 'galaxy-star'}
              />
              {(system.isAuthored || selected || systems.length <= 24) && (
                <text x={px + r + 5} y={py + 4} className="galaxy-label">
                  {system.displayName}
                </text>
              )}
            </g>
          )
        })}
      </svg>
    </div>
  )
}
