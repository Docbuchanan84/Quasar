import type { Position } from './lab'

export const shipPlumeBlue = '#39a7ff'

export function tacticalHeadingAngle(heading?: Position | null) {
  if (!heading) return null
  const { x, y, z } = heading
  const magnitude = Math.hypot(x, y, z)
  if (!Number.isFinite(magnitude) || Math.hypot(x, y) <= magnitude * 1e-6) return null
  // The unrotated sprite points up, corresponding to positive world Y.
  return Math.atan2(x, y)
}
