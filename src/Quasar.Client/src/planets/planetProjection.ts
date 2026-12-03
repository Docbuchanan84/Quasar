import type { Position } from '../lab'
import type { Coordinate } from './planetary'

const toRadians = Math.PI / 180
const zero = (value: number) => Object.is(value, -0) ? 0 : value

export function wrapLongitude(longitudeDegrees: number) {
  const reduced = longitudeDegrees % 360
  return zero(reduced < -180 ? reduced + 360 : reduced >= 180 ? reduced - 360 : reduced)
}

// North-up equirectangular coordinates in units of a full 360° map width.
export function projectCoordinate(point: Coordinate) {
  return { x: wrapLongitude(point.longitudeDegrees) / 360, y: -point.latitudeDegrees / 360 }
}

export function unprojectCoordinate(x: number, y: number): Coordinate | null {
  if (Math.abs(y) > 0.25) return null
  const latitudeDegrees = zero(-y * 360)
  return { latitudeDegrees, longitudeDegrees: Math.abs(latitudeDegrees) === 90 ? 0 : wrapLongitude(x * 360) }
}

// Globe positions are display coordinates scaled by the equatorial radius.
export function globePoint(point: Coordinate, polarRatio: number, scaledHeight = 0): Position {
  const latitude = point.latitudeDegrees * toRadians
  const longitude = point.longitudeDegrees * toRadians
  const z = Math.sin(latitude)
  const radius = Math.cos(latitude)
  const x = radius * Math.cos(longitude)
  const y = radius * Math.sin(longitude)
  const polarSquared = polarRatio * polarRatio
  const normalScale = 1 / Math.sqrt(radius * radius + polarSquared * z * z)
  return {
    x: x * (normalScale + scaledHeight),
    y: y * (normalScale + scaledHeight),
    z: z * (normalScale * polarSquared + scaledHeight),
  }
}

export function globeCoordinate(point: Position, polarRatio: number): Coordinate {
  const horizontal = Math.hypot(point.x, point.y)
  return {
    latitudeDegrees: zero(Math.atan2(point.z, polarRatio * polarRatio * horizontal) / toRadians),
    longitudeDegrees: horizontal < 1e-14 ? 0 : wrapLongitude(Math.atan2(point.y, point.x) / toRadians),
  }
}

// Transform just the ray's Z axis to intersect a unit sphere, then sample
// the original ray. A mesh pick would resolve points on flat tessellation faces.
export function globeRayHit(origin: Position, direction: Position, polarRatio: number) {
  const originZ = origin.z / polarRatio
  const directionZ = direction.z / polarRatio
  const a = direction.x ** 2 + direction.y ** 2 + directionZ ** 2
  const b = origin.x * direction.x + origin.y * direction.y + originZ * directionZ
  const c = origin.x ** 2 + origin.y ** 2 + originZ ** 2 - 1
  const discriminant = b * b - a * c
  if (a === 0 || discriminant < 0) return null
  const root = Math.sqrt(discriminant)
  const near = (-b - root) / a
  const distance = near >= 0 ? near : (-b + root) / a
  if (distance < 0) return null
  return {
    distance,
    point: {
      x: origin.x + distance * direction.x,
      y: origin.y + distance * direction.y,
      z: origin.z + distance * direction.z,
    },
  }
}
