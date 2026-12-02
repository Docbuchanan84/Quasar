import type { CourseLayer } from './lab'

type Point = { x: number; y: number }
type VisibleSegment = { from: Point; to: Point; distance: number; length: number }

export const previewPattern = { length: 9, gap: 6, speed: 9 }
export const committedPattern = { length: 12, gap: 72, speed: 28 }
export const committedHighlight = '#d7fff0'

export function courseStrokeKind(course: CourseLayer) {
  return course.followsOrder ? 'committed' : course.kind
}

export function projectedDashCount(pathPixels: number, period: number) {
  const count = Math.max(1, Math.round(pathPixels / period))
  // A dash needs room to resolve in the shader's single-precision, normalized path coordinate.
  return count <= 2 ** 20 ? count : null
}

export function visibleCourseSegments(points: Point[], width: number, height: number): VisibleSegment[] {
  const segments: VisibleSegment[] = []
  const margin = 6
  let distance = 0
  for (let i = 1; i < points.length; i++) {
    const from = points[i - 1], to = points[i]
    const dx = to.x - from.x, dy = to.y - from.y
    const length = Math.hypot(dx, dy)
    if (!length) continue
    const [left, right] = clipAxis(from.x, dx, width)
    const [top, bottom] = clipAxis(from.y, dy, height)
    const enter = Math.max(0, left, top), exit = Math.min(1, right, bottom)
    // Skip offscreen geometry before stepping through dashes at deep zoom.
    // Keep the phase measured from departure so panning never restarts the pattern.
    if (enter < exit) segments.push({
      from: { x: from.x + enter * dx, y: from.y + enter * dy },
      to: { x: from.x + exit * dx, y: from.y + exit * dy },
      distance: distance + enter * length,
      length: (exit - enter) * length,
    })
    distance += length
  }
  return segments

  function clipAxis(start: number, delta: number, limit: number) {
    if (!delta) return start >= -margin && start <= limit + margin
      ? [-Infinity, Infinity] : [Infinity, -Infinity]
    const low = (-margin - start) / delta, high = (limit + margin - start) / delta
    return delta > 0 ? [low, high] : [high, low]
  }
}

export function courseDashPaths(segments: VisibleSegment[], length: number, gap: number, offset: number): Point[][] {
  const paths: Point[][] = []
  const period = length + gap
  let previousEnd = -Infinity
  for (const segment of segments) {
    const end = segment.distance + segment.length
    const firstDash = Math.floor((segment.distance - offset) / period) * period + offset
    for (let dash = firstDash; dash < end; dash += period) {
      const start = Math.max(segment.distance, dash)
      const stop = Math.min(end, dash + length)
      if (start >= stop) continue
      // A dash that crosses an authoritative sample stays joined through it.
      if (!paths.length || Math.abs(start - previousEnd) > 1e-6) paths.push([at(start)])
      paths.at(-1)!.push(at(stop))
      previousEnd = stop
    }

    function at(distance: number): Point {
      const fraction = (distance - segment.distance) / segment.length
      return {
        x: segment.from.x + fraction * (segment.to.x - segment.from.x),
        y: segment.from.y + fraction * (segment.to.y - segment.from.y),
      }
    }
  }
  return paths
}
