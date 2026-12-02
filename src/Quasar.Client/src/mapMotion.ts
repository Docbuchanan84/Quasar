import type { LabObject, Position } from './lab'

const maxSampleGapMs = 750
const maxOrbitSweepRadians = 0.5

type MotionTrack = { from: Position; to: Position; displayed: Position }
const zero = { x: 0, y: 0, z: 0 }

const distance = (a: Position, b: Position) => Math.hypot(a.x - b.x, a.y - b.y, a.z - b.z)

function motionReference(object: LabObject, objects: Map<string, LabObject>) {
  if (object.parentId) return objects.get(object.parentId)
  if (object.kind !== 'spacecraft') return undefined
  // Spacecraft have no parent in the map catalogue. A nearby body can still
  // reveal a wide local sweep that would be small in heliocentric coordinates.
  let closest: LabObject | undefined
  let range = Infinity
  for (const body of objects.values()) {
    if (body.kind === 'spacecraft' || body.kind === 'station') continue
    const separation = distance(object.position, body.position)
    if (separation >= range) continue
    range = separation
    closest = body
  }
  return closest
}

// A long chord can cut across an orbit or conceal a full revolution. Use the
// endpoints and relative speeds to skip those steps, and skip changes of primary.
function canInterpolate(
  from: LabObject,
  to: LabObject,
  oldObjects: Map<string, LabObject>,
  newObjects: Map<string, LabObject>,
  seconds: number,
) {
  const oldParent = motionReference(from, oldObjects)
  const newParent = motionReference(to, newObjects)
  if (!oldParent && !newParent) return !from.parentId && !to.parentId
  if (!oldParent || !newParent || oldParent.id !== newParent.id) return false

  const radius = Math.min(
    distance(from.position, oldParent.position),
    distance(to.position, newParent.position),
  )
  const chord = Math.hypot(
    to.position.x - newParent.position.x - (from.position.x - oldParent.position.x),
    to.position.y - newParent.position.y - (from.position.y - oldParent.position.y),
    to.position.z - newParent.position.z - (from.position.z - oldParent.position.z),
  )
  const speed = (object: LabObject, parent: LabObject) =>
    object.velocityKmPerSecond
      ? distance(object.velocityKmPerSecond, parent.velocityKmPerSecond ?? zero)
      : 0
  return Math.max(chord, Math.max(speed(from, oldParent), speed(to, newParent)) * seconds)
    <= radius * maxOrbitSweepRadians
}

/** A display-only blend between confirmed world positions. */
export class MapMotion {
  private objects: LabObject[] | undefined
  private ticks = ''
  private enabled = false
  private receivedAt = 0
  private duration = 0
  private tracks = new Map<string, MotionTrack>()
  private needsPaint = false

  get moving() {
    return this.tracks.size > 0
  }

  sync(objects: LabObject[], elapsedTicks: string, animate: boolean, now: number) {
    // Wait for a fresh snapshot after visibility or the connection returns.
    if (objects === this.objects && elapsedTicks === this.ticks && (animate || !this.enabled)) return
    const previous = this.objects
    const oldTicks = this.ticks
    const gap = now - this.receivedAt
    const canBlend = animate && this.enabled && previous && gap <= maxSampleGapMs
    this.objects = objects
    this.ticks = elapsedTicks
    this.enabled = animate
    this.receivedAt = now
    if (!canBlend || elapsedTicks === oldTicks) {
      this.needsPaint ||= this.moving
      this.tracks.clear()
      return
    }
    const seconds = Number(BigInt(elapsedTicks) - BigInt(oldTicks)) / 10_000_000
    if (seconds <= 0) {
      this.needsPaint ||= this.moving
      this.tracks.clear()
      return
    }

    this.sample(gap)
    const oldObjects = new Map(previous.map((object) => [object.id, object]))
    const newObjects = new Map(objects.map((object) => [object.id, object]))
    const tracks = new Map<string, MotionTrack>()
    for (const object of objects) {
      const old = oldObjects.get(object.id)
      if (!old) continue
      const from = this.position(old)
      const to = object.position
      if (from.x === to.x && from.y === to.y && from.z === to.z) continue
      if (canInterpolate(old, object, oldObjects, newObjects, seconds))
        tracks.set(object.id, { from, to, displayed: { ...from } })
    }
    this.tracks = tracks
    this.duration = Math.min(500, Math.max(125, gap))
  }

  position(object: LabObject): Position {
    return this.tracks.get(object.id)?.displayed ?? object.position
  }

  step(now: number) {
    const changed = this.needsPaint || this.moving
    this.needsPaint = false
    if (this.moving) this.sample(now - this.receivedAt)
    return changed
  }

  private sample(elapsedMs: number) {
    if (elapsedMs >= this.duration) {
      this.tracks.clear()
      return
    }
    const fraction = Math.max(0, elapsedMs / this.duration)
    for (const { from, to, displayed } of this.tracks.values()) {
      displayed.x = from.x + (to.x - from.x) * fraction
      displayed.y = from.y + (to.y - from.y) * fraction
      displayed.z = from.z + (to.z - from.z) * fraction
    }
  }
}
