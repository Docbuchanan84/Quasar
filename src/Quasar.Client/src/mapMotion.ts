import type { LabObject, Position } from './lab'

const maxSampleGapMs = 750
const maxOrbitSweepRadians = 0.5

type MotionTrack = { from: Position; to: Position; displayed: Position; parent: Position }
const zero = { x: 0, y: 0, z: 0 }

const distance = (a: Position, b: Position) => Math.hypot(a.x - b.x, a.y - b.y, a.z - b.z)
const offset = (a: Position, b: Position): Position => ({ x: a.x - b.x, y: a.y - b.y, z: a.z - b.z })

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
  const chord = distance(offset(to.position, newParent.position), offset(from.position, oldParent.position))
  const speed = (object: LabObject, parent: LabObject) =>
    object.velocityKmPerSecond
      ? distance(object.velocityKmPerSecond, parent.velocityKmPerSecond ?? zero)
      : 0
  return Math.max(chord, Math.max(speed(from, oldParent), speed(to, newParent)) * seconds)
    <= radius * maxOrbitSweepRadians
}

/** A display-only blend between confirmed world positions and simulation clock ticks. */
export class MapMotion {
  private objects: LabObject[] | undefined
  private ticks = ''
  private fromTicksBig: bigint | null = null
  private toTicksBig: bigint | null = null
  private displayedTicksStr = '0'
  private blendDeltaTicksNum = 0
  private blendFraction = 1
  private enabled = false
  private receivedAt = 0
  private duration = 0
  private tracks = new Map<string, MotionTrack>()
  private needsPaint = false

  get moving() {
    return this.tracks.size > 0
  }

  get timeAdvancing() {
    return this.fromTicksBig !== null && this.toTicksBig !== null
  }

  displayedTicks(): string {
    return this.displayedTicksStr || this.ticks || '0'
  }

  timeBlendState(): {
    readonly blending: boolean
    readonly fromTicks: string
    readonly toTicks: string
    readonly deltaTicks: number
    readonly fraction: number
  } {
    if (this.fromTicksBig === null || this.toTicksBig === null) {
      const current = this.ticks || '0'
      return { blending: false, fromTicks: current, toTicks: current, deltaTicks: 0, fraction: 1 }
    }
    return {
      blending: true,
      fromTicks: this.fromTicksBig.toString(),
      toTicks: this.toTicksBig.toString(),
      deltaTicks: this.blendDeltaTicksNum,
      fraction: this.blendFraction,
    }
  }

  sync(objects: LabObject[], elapsedTicks: string, animate: boolean, now: number) {
    // Wait for a fresh snapshot after visibility or the connection returns.
    if (objects === this.objects && elapsedTicks === this.ticks && (animate || !this.enabled)) return
    const previous = this.objects
    const oldTicks = this.ticks
    const gap = now - this.receivedAt
    const canBlend = animate && this.enabled && previous && gap <= maxSampleGapMs
    this.objects = objects
    this.enabled = animate
    this.receivedAt = now
    if (!canBlend || elapsedTicks === oldTicks) {
      this.needsPaint ||= this.moving || this.timeAdvancing
      this.ticks = elapsedTicks
      this.tracks.clear()
      this.fromTicksBig = null
      this.toTicksBig = null
      this.displayedTicksStr = elapsedTicks
      this.blendDeltaTicksNum = 0
      this.blendFraction = 1
      return
    }
    const prevBig = BigInt(oldTicks || '0')
    const nextBig = BigInt(elapsedTicks || '0')
    const deltaBig = nextBig - prevBig
    const seconds = Number(deltaBig) / 10_000_000
    if (seconds <= 0) {
      this.needsPaint ||= this.moving || this.timeAdvancing
      this.ticks = elapsedTicks
      this.tracks.clear()
      this.fromTicksBig = null
      this.toTicksBig = null
      this.displayedTicksStr = elapsedTicks
      this.blendDeltaTicksNum = 0
      this.blendFraction = 1
      return
    }

    // Advance any in-flight previous blend to `now` while `this.ticks` still holds `oldTicks`.
    this.sample(gap)
    this.ticks = elapsedTicks
    const startTick = this.displayedTicksStr ? BigInt(this.displayedTicksStr) : prevBig
    this.fromTicksBig = startTick >= 0n && startTick <= nextBig ? startTick : prevBig
    this.toTicksBig = nextBig
    this.blendDeltaTicksNum = Number(this.toTicksBig - this.fromTicksBig)
    this.blendFraction = 0
    this.displayedTicksStr = this.fromTicksBig.toString()

    const oldObjects = new Map(previous.map((object) => [object.id, object]))
    const newObjects = new Map(objects.map((object) => [object.id, object]))
    const tracks = new Map<string, MotionTrack>()
    const visited = new Set<string>()
    const addTrack = (object: LabObject): MotionTrack | undefined => {
      if (visited.has(object.id)) return tracks.get(object.id)
      visited.add(object.id)
      const parent = object.parentId ? newObjects.get(object.parentId) : undefined
      const parentTrack = parent && addTrack(parent)
      const parentPosition = parentTrack?.displayed ?? parent?.position ?? zero
      const old = oldObjects.get(object.id)
      const to = parent ? offset(object.position, parent.position) : object.position
      let from = to
      if (old && canInterpolate(old, object, oldObjects, newObjects, seconds)) {
        const oldParent = parent && oldObjects.get(parent.id)
        from = oldParent ? offset(this.position(old), this.position(oldParent)) : this.position(old)
      }
      // A snapped local orbit still moves with its displayed parent.
      if (!parentTrack && from.x === to.x && from.y === to.y && from.z === to.z) return
      const displayed = {
        x: parentPosition.x + from.x,
        y: parentPosition.y + from.y,
        z: parentPosition.z + from.z,
      }
      const track = { from, to, displayed, parent: parentPosition }
      tracks.set(object.id, track)
      return track
    }
    for (const object of objects) addTrack(object)
    this.tracks = tracks
    this.duration = Math.min(500, Math.max(125, gap))
  }

  position(object: LabObject): Position {
    return this.tracks.get(object.id)?.displayed ?? object.position
  }

  step(now: number) {
    const active = this.moving || this.timeAdvancing
    const changed = this.needsPaint || active
    this.needsPaint = false
    if (active) this.sample(now - this.receivedAt)
    return changed
  }

  private sample(elapsedMs: number) {
    if (elapsedMs >= this.duration) {
      this.tracks.clear()
      this.fromTicksBig = null
      this.toTicksBig = null
      this.displayedTicksStr = this.ticks
      this.blendDeltaTicksNum = 0
      this.blendFraction = 1
      return
    }
    const fraction = Math.max(0, elapsedMs / this.duration)
    this.blendFraction = fraction
    if (this.fromTicksBig !== null && this.toTicksBig !== null) {
      const stepBig = BigInt(Math.round(this.blendDeltaTicksNum * fraction))
      this.displayedTicksStr = (this.fromTicksBig + stepBig).toString()
    }
    for (const { from, to, displayed, parent } of this.tracks.values()) {
      displayed.x = parent.x + from.x + (to.x - from.x) * fraction
      displayed.y = parent.y + from.y + (to.y - from.y) * fraction
      displayed.z = parent.z + from.z + (to.z - from.z) * fraction
    }
  }
}
