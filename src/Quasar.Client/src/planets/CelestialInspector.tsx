import type { LabObject } from '../lab'
import { formatNumber, workspaceLink } from './planetary'
import { useBodyDefinition } from './useBodyDefinition'

const availabilityLabel = {
  known: 'Known',
  unknown: 'Unknown',
  unavailable: 'Unavailable',
  notApplicable: 'Not applicable',
}

export default function CelestialInspector({ object, instanceId, online }: {
  object: LabObject
  instanceId: string
  online: boolean
}) {
  const { definition, error, refresh } = useBodyDefinition(object.id, instanceId, online)
  if (!definition) return (
    <div className="celestial-details muted">
      <p>{error ?? (online ? 'Loading body properties…' : 'Connect to inspect body properties.')}</p>
      {error && <button onClick={refresh}>Refresh body</button>}
    </div>
  )

  const { orbit, facts, placement, shape } = definition
  const canPlace = Object.values(placement).some(Boolean)
  const canInspect = shape?.datumId && shape.equatorialRadiusKm && shape.polarRadiusKm
  return (
    <div className="celestial-details">
      {canInspect && (
        <a className="planet-link" href={workspaceLink(object.id)}>Open planetary workspace</a>
      )}
      {!canPlace && <p className="muted">Planetary placement unavailable for this body.</p>}
      <h3>Physical and environmental properties</h3>
      <dl>
        {facts.map((fact, index) => (
          <div key={`${fact.label}:${index}`}>
            <dt>{fact.label}</dt>
            <dd>
              {fact.value ?? availabilityLabel[fact.availability]}
              {(fact.source || fact.context) && (
                <small className="fact-source">
                  {fact.context && <span>{fact.context}</span>}
                  {fact.sourceUrl && fact.source
                    ? <a href={fact.sourceUrl} target="_blank" rel="noreferrer">{fact.source}</a>
                    : fact.source}
                </small>
              )}
            </dd>
          </div>
        ))}
      </dl>
      <h3>Orbit</h3>
      {orbit ? (
        <dl>
          <div><dt>Semi-major axis</dt><dd>{formatNumber(orbit.semiMajorAxisKm)} km</dd></div>
          <div><dt>Eccentricity</dt><dd>{formatNumber(orbit.eccentricity, 8)}</dd></div>
          <div><dt>Inclination</dt><dd>{formatNumber(orbit.inclinationRadians * 180 / Math.PI, 6)}°</dd></div>
          <div><dt>Orbital period</dt><dd>{orbit.periodSeconds === null ? 'Unavailable' : `${formatNumber(orbit.periodSeconds / 86400, 5)} days`}</dd></div>
        </dl>
      ) : <p className="muted">No orbital elements in this campaign.</p>}
    </div>
  )
}
