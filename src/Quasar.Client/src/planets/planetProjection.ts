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

export const MAP_2D_MAX_ZOOM = 2048

export type Map2dFrame = {
  width: number
  height: number
  fillSize: number
  minZoom: number
  size: number
  x: number
  y: number
  maxPanY: number
  minCopy: number
  maxCopy: number
}

// Default zoom = 1 fills the viewport height (size = height * 2); horizontal copies wrap seamlessly.
// Zooming below 1 shrinks down to minZoom so the user can view the full 360° width with letterbox bars.
export function computeMap2dMinZoom(width: number, height: number): number {
  const safeWidth = Math.max(1, width)
  const fillSize = Math.max(1, height * 2)
  const fitWidthZoom = safeWidth / fillSize
  return Math.max(0.1, Math.min(0.72, fitWidthZoom))
}

function map2dPanLimit(height: number, size: number, minimumPanLimit: number) {
  return Math.max(minimumPanLimit, (size / 2 - height) / (2 * size))
}

export function clampMap2dPanY(panY: number, height: number, size: number, minimumPanLimit = 0): number {
  const limit = map2dPanLimit(height, size, minimumPanLimit)
  return Math.max(-limit, Math.min(limit, panY))
}

export function computeMap2dFrame(
  width: number,
  height: number,
  zoom: number,
  panX: number,
  panY: number,
  minimumPanLimit = 0,
): Map2dFrame {
  const safeWidth = Math.max(1, width)
  const safeHeight = Math.max(1, height)
  const fillSize = Math.max(1, safeHeight * 2)
  const minZoom = computeMap2dMinZoom(safeWidth, safeHeight)
  const clampedZoom = Math.max(minZoom, Math.min(MAP_2D_MAX_ZOOM, zoom))
  const size = fillSize * clampedZoom
  const wrappedPanX = wrapLongitude(panX * 360) / 360
  const clampedPanY = clampMap2dPanY(panY, safeHeight, size, minimumPanLimit)
  const x = safeWidth / 2 + wrappedPanX * size
  const y = safeHeight / 2 + clampedPanY * size
  const maxPanY = map2dPanLimit(safeHeight, size, minimumPanLimit)
  // Horizontal wrap copies whose [left, right] = [x + (k - 0.5) * size, x + (k + 0.5) * size] intersect [0, safeWidth].
  const minCopy = Math.floor(-x / size - 0.5)
  const maxCopy = Math.ceil((safeWidth - x) / size + 0.5)
  return {
    width: safeWidth,
    height: safeHeight,
    fillSize,
    minZoom,
    size,
    x,
    y,
    maxPanY,
    minCopy,
    maxCopy,
  }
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
