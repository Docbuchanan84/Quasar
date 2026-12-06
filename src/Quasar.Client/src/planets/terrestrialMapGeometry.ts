import type { Coordinate, PlanetaryEntity, PlanetaryOperationalState } from './planetary.ts'
import { wrapLongitude } from './planetProjection.ts'

const DEG_TO_RAD = Math.PI / 180
const RAD_TO_DEG = 180 / Math.PI

function toUnitVector(point: Coordinate): [number, number, number] {
  const lat = point.latitudeDegrees * DEG_TO_RAD
  const lon = point.longitudeDegrees * DEG_TO_RAD
  const cosLat = Math.cos(lat)
  return [cosLat * Math.cos(lon), cosLat * Math.sin(lon), Math.sin(lat)]
}

function fromUnitVector(x: number, y: number, z: number): Coordinate {
  const len = Math.hypot(x, y, z) || 1
  const nx = x / len
  const ny = y / len
  const nz = Math.max(-1, Math.min(1, z / len))
  return {
    latitudeDegrees: Math.asin(nz) * RAD_TO_DEG,
    longitudeDegrees: wrapLongitude(Math.atan2(ny, nx) * RAD_TO_DEG),
  }
}

/**
 * Samples points along the shortest great-circle arc between two coordinates.
 * Works cleanly across poles and the ±180° antimeridian.
 */
export function sampleGreatCircleArc(from: Coordinate, to: Coordinate, maxStepDegrees = 4): Coordinate[] {
  const [ax, ay, az] = toUnitVector(from)
  const [bx, by, bz] = toUnitVector(to)
  const dot = Math.max(-1, Math.min(1, ax * bx + ay * by + az * bz))
  const omega = Math.acos(dot)
  const arcDeg = omega * RAD_TO_DEG
  if (arcDeg < 1e-4) return [from, to]

  const steps = Math.max(1, Math.min(64, Math.ceil(arcDeg / Math.max(0.5, maxStepDegrees))))
  const sinOmega = Math.sin(omega)
  const out: Coordinate[] = [from]
  for (let i = 1; i < steps; i++) {
    const t = i / steps
    if (sinOmega < 1e-6) {
      out.push(fromUnitVector(ax + (bx - ax) * t, ay + (by - ay) * t, az + (bz - az) * t))
    } else {
      const s0 = Math.sin((1 - t) * omega) / sinOmega
      const s1 = Math.sin(t * omega) / sinOmega
      out.push(fromUnitVector(s0 * ax + s1 * bx, s0 * ay + s1 * by, s0 * az + s1 * bz))
    }
  }
  out.push(to)
  return out
}

/**
 * Splits a sampled coordinate sequence into continuous segments that do not jump across the ±180° seam,
 * suitable for 2D equirectangular rendering.
 */
export function splitAntimeridianPolyline(points: readonly Coordinate[]): Coordinate[][] {
  if (points.length === 0) return []
  const chunks: Coordinate[][] = []
  let current: Coordinate[] = [{ latitudeDegrees: points[0].latitudeDegrees, longitudeDegrees: wrapLongitude(points[0].longitudeDegrees) }]

  for (let i = 1; i < points.length; i++) {
    const prev = current[current.length - 1]
    const next: Coordinate = {
      latitudeDegrees: points[i].latitudeDegrees,
      longitudeDegrees: wrapLongitude(points[i].longitudeDegrees),
    }
    const dLon = next.longitudeDegrees - prev.longitudeDegrees
    if (Math.abs(dLon) > 180) {
      const crossingSign = dLon > 0 ? -180 : 180
      const distToEdge = Math.abs(crossingSign - prev.longitudeDegrees)
      const wrappedSpan = 360 - Math.abs(dLon)
      const t = wrappedSpan > 1e-6 ? distToEdge / wrappedSpan : 0.5
      const crossLat = prev.latitudeDegrees + (next.latitudeDegrees - prev.latitudeDegrees) * t
      current.push({ latitudeDegrees: crossLat, longitudeDegrees: crossingSign })
      chunks.push(current)
      current = [{ latitudeDegrees: crossLat, longitudeDegrees: -crossingSign }, next]
    } else {
      current.push(next)
    }
  }

  if (current.length > 0) chunks.push(current)
  return chunks
}

/**
 * Computes a great-circle destination coordinate given start, initial bearing (degrees clockwise from north),
 * distance (km), and body radius (km).
 */
export function destinationCoordinate(
  start: Coordinate,
  bearingDegrees: number,
  distanceKm: number,
  bodyRadiusKm: number,
): Coordinate {
  if (distanceKm <= 0 || bodyRadiusKm <= 0) return start
  const lat1 = start.latitudeDegrees * DEG_TO_RAD
  const lon1 = start.longitudeDegrees * DEG_TO_RAD
  const brng = bearingDegrees * DEG_TO_RAD
  const angular = distanceKm / bodyRadiusKm
  const sinLat1 = Math.sin(lat1)
  const cosLat1 = Math.cos(lat1)
  const sinAng = Math.sin(angular)
  const cosAng = Math.cos(angular)

  const lat2 = Math.asin(Math.max(-1, Math.min(1, sinLat1 * cosAng + cosLat1 * sinAng * Math.cos(brng))))
  const lon2 = lon1 + Math.atan2(Math.sin(brng) * sinAng * cosLat1, cosAng - sinLat1 * Math.sin(lat2))
  return {
    latitudeDegrees: lat2 * RAD_TO_DEG,
    longitudeDegrees: wrapLongitude(lon2 * RAD_TO_DEG),
  }
}

export function formatEntityTag(entity: PlanetaryEntity): string {
  const parts: string[] = []
  if (entity.label) parts.push(entity.label)
  if ((entity.quantity ?? 1) > 1) parts.push(`×${entity.quantity}`)
  if (entity.kind === 'submarine' || entity.kind === 'subterraneanFacility') {
    if ((entity.depthMetres ?? 0) > 0) parts.push(`-${Math.round(entity.depthMetres!)}m`)
  } else if (entity.kind === 'atmosphericCraft' || entity.kind === 'atmosphericVehicle') {
    if (Number.isFinite(entity.heightKm) && entity.heightKm > 0) parts.push(`${entity.heightKm.toFixed(1)}km`)
  }
  const speed = entity.currentSpeedMps ?? 0
  if (speed > 0.25) {
    parts.push(`${(speed * 3.6).toFixed(0)}km/h`)
  }
  const state = entity.operationalState
  if (state === 'Blocked' || state === 'EnvironmentalLimit') parts.push('HALT')
  else if (state === 'Loitering') parts.push('LOITER')
  return parts.join(' · ')
}

export function operationalStateLabel(state?: PlanetaryOperationalState): string {
  switch (state) {
    case 'MovingDirect': return 'Direct Course'
    case 'FollowingRoute': return 'On Route'
    case 'Loitering': return 'Loitering'
    case 'Holding': return 'Holding'
    case 'Blocked': return 'Obstructed'
    case 'EnvironmentalLimit': return 'Env. Limit'
    case 'Stationary':
    default:
      return 'Stationary'
  }
}
