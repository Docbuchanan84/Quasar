import type { CourseLayer, LabObject } from '../lab.ts'
import type { PlanetArtInput } from '../planets/planetArtModel.ts'
import type {
  GlobalObjectRef,
  MultiscaleCameraState,
  SectorAddress,
  SystemFrameBasis,
  Vec3,
} from './types.ts'

export type MapOrbitElements = {
  readonly semiMajorAxisKm: number
  readonly eccentricity: number
  readonly inclinationRadians: number
  readonly longitudeOfAscendingNodeRadians: number
  readonly argumentOfPeriapsisRadians: number
}

export type MapStarSystemItem = {
  readonly systemId: string
  readonly displayName: string
  readonly sectorHint: SectorAddress
  readonly anchorParsecs: Vec3
  readonly isAuthored: boolean
  readonly isActive: boolean
  readonly knowledgeLevel: string
  readonly spectralClass?: string | null
  readonly distanceLightYears?: number
  readonly planetCount?: number | null
  readonly wetWorldCount?: number | null
  readonly spacecraftCount?: number
  readonly terrestrialCount?: number
}

export type MapSystemObject = {
  readonly ref: GlobalObjectRef
  readonly localId: string
  readonly name: string
  readonly kind: 'star' | 'planet' | 'moon' | 'small-body' | 'station' | 'spacecraft'
  readonly parentId: string | null
  readonly positionKm: Vec3
  readonly velocityKmPerSecond: Vec3 | null
  readonly radiusKm: number
  readonly orbit: MapOrbitElements | null
  readonly mapHeading?: Vec3 | null
  readonly mapThrusting?: boolean
  readonly art?: PlanetArtInput
  readonly terrestrialCount?: number
  readonly activeTerrestrialOrders?: number
}

export type MapBeltItem = {
  readonly ref: GlobalObjectRef
  readonly id: string
  readonly name: string
  readonly kind: string
  readonly innerRadiusKm: number
  readonly outerRadiusKm: number
}

export type MapSystemData = {
  readonly systemId: string
  readonly displayName: string
  readonly primaryBodyId: string | null
  readonly frame: SystemFrameBasis
  readonly objects: readonly MapSystemObject[]
  readonly belts: readonly MapBeltItem[]
  readonly courses: readonly CourseLayer[]
  readonly elapsedTicks: string
  readonly advancing: boolean
  readonly knowledgeLevel: string
  readonly isActive: boolean
}

export type MapRendererProps = {
  readonly camera: MultiscaleCameraState
  readonly interstellarUnit: 'ly' | 'pc'
  readonly systems: readonly MapStarSystemItem[]
  readonly activeSystem: MapSystemData | null
  readonly selectedRef: GlobalObjectRef | null
  readonly onCameraChange: (next: MultiscaleCameraState) => void
  readonly onSelect: (ref: GlobalObjectRef) => void
  readonly onAmbiguousPick: (
    candidates: readonly { readonly ref: GlobalObjectRef; readonly label: string }[],
    screenX: number,
    screenY: number,
  ) => void
  readonly onViewportResize?: (widthCssPx: number, heightCssPx: number) => void
}

export function spectralColor(spectralClass?: string | null, isAuthored?: boolean): string {
  if (isAuthored) return '#efc46b'
  const c = spectralClass?.trim().toUpperCase().charAt(0)
  switch (c) {
    case 'O':
      return '#9bbcff'
    case 'B':
      return '#b3ccff'
    case 'A':
      return '#dde8ff'
    case 'F':
      return '#f6f2dc'
    case 'G':
      return '#efc46b'
    case 'K':
      return '#f0a66b'
    case 'M':
      return '#e5745b'
    default:
      return '#c8d9e8'
  }
}

const knownPlanetColors = new Map<string, string>([
  ['planet-mercury', '#aaa5a0'],
  ['planet-venus', '#f3e6bf'],
  ['planet-earth', '#5d9df0'],
  ['planet-mars', '#e17b5e'],
  ['planet-jupiter', '#cba183'],
  ['planet-saturn', '#dfc898'],
  ['planet-uranus', '#9ed5d3'],
  ['planet-neptune', '#8ababf'],
])

export function mapObjectColor(obj: Pick<MapSystemObject, 'localId' | 'kind'>): string {
  if (obj.kind === 'star') return '#efc46b'
  if (obj.kind === 'planet') return knownPlanetColors.get(obj.localId) ?? '#7ab6d5'
  if (obj.kind === 'station') return '#e99dcd'
  if (obj.kind === 'spacecraft') return '#87e4bd'
  return '#b6bccf'
}

export function mapObjectPriority(kind: MapSystemObject['kind']): number {
  switch (kind) {
    case 'spacecraft':
      return 4
    case 'station':
      return 3
    case 'planet':
    case 'moon':
    case 'small-body':
      return 2
    case 'star':
      return 1
  }
}

export function toBodyLodInput(obj: MapSystemObject) {
  return {
    id: obj.localId,
    kind: obj.kind,
    parentId: obj.parentId,
    radiusKm: obj.radiusKm,
    semiMajorAxisKm: obj.orbit?.semiMajorAxisKm ?? null,
  }
}

export function toLabObjectShim(obj: MapSystemObject): LabObject {
  return {
    id: obj.localId,
    name: obj.name,
    kind: obj.kind,
    position: obj.positionKm,
    velocityKmPerSecond: obj.velocityKmPerSecond,
    parentId: obj.parentId,
    radiusKm: obj.radiusKm,
    orbit: obj.orbit,
    mapHeading: obj.mapHeading,
    mapThrusting: obj.mapThrusting,
  }
}

type OrbitBasis = {
  readonly a: number
  readonly e: number
  readonly bScale: number
  readonly p: Vec3
  readonly q: Vec3
}

function buildOrbitBasis(orbit: MapOrbitElements): OrbitBasis {
  const {
    semiMajorAxisKm: a,
    eccentricity: e,
    inclinationRadians: i,
    longitudeOfAscendingNodeRadians: node,
    argumentOfPeriapsisRadians: peri,
  } = orbit
  const cosNode = Math.cos(node)
  const sinNode = Math.sin(node)
  const cosPeri = Math.cos(peri)
  const sinPeri = Math.sin(peri)
  const cosI = Math.cos(i)
  const sinI = Math.sin(i)
  const bScale = Math.sqrt(Math.max(0, 1 - e * e))
  return {
    a,
    e,
    bScale,
    p: {
      x: cosNode * cosPeri - sinNode * sinPeri * cosI,
      y: sinNode * cosPeri + cosNode * sinPeri * cosI,
      z: sinPeri * sinI,
    },
    q: {
      x: -cosNode * sinPeri - sinNode * cosPeri * cosI,
      y: -sinNode * sinPeri + cosNode * cosPeri * cosI,
      z: cosPeri * sinI,
    },
  }
}

function evaluateOrbitPoint(basis: OrbitBasis, eccentricAnomaly: number): Vec3 {
  const x = basis.a * (Math.cos(eccentricAnomaly) - basis.e)
  const y = basis.a * basis.bScale * Math.sin(eccentricAnomaly)
  return {
    x: basis.p.x * x + basis.q.x * y,
    y: basis.p.y * x + basis.q.y * y,
    z: basis.p.z * x + basis.q.z * y,
  }
}

export function sampleOrbitKm(orbit: MapOrbitElements, segments = 128): Vec3[] {
  const basis = buildOrbitBasis(orbit)
  const pts: Vec3[] = []
  for (let n = 0; n <= segments; n++) {
    pts.push(evaluateOrbitPoint(basis, (n / segments) * Math.PI * 2))
  }
  return pts
}

export type AdaptiveOrbitSample = {
  readonly mode: 'full' | 'arc'
  readonly points: Vec3[]
  readonly visible: boolean
  readonly segments: number
}

/**
 * Samples a Keplerian orbit in parent-relative kilometres with guaranteed sub-pixel chord accuracy
 * across all zoom regimes (galaxy overview down to meter-scale LEO):
 * - Moderate screen radius (`a / kmPerCssPixel <= 600`): closed full ellipse with adaptive segment count
 *   (`96..360`) keeping screen sagitta `< 0.25 px`.
 * - Deep zoom into a large orbit (`a / kmPerCssPixel > 600`): samples a high-precision 160-vertex arc
 *   only across the visible eccentric-anomaly window near `focusKm`, eliminating the 45,000+ km chord
 *   sagitta that a fixed full-ellipse polyline produces on 1 AU+ orbits.
 */
export function sampleOrbitAdaptiveKm(
  orbit: MapOrbitElements,
  parentPosKm: Vec3,
  focusKm: Vec3,
  viewRadiusKm: number,
  kmPerCssPixel: number,
  forceArc = false,
): AdaptiveOrbitSample {
  const safeKmPerPx = Math.max(1e-9, kmPerCssPixel)
  const radiusPx = orbit.semiMajorAxisKm / safeKmPerPx

  if (!forceArc && radiusPx <= 600) {
    // Sagitta in pixels is ~ radiusPx * pi^2 / (2 * N^2). Keep <= 0.25 px -> N >= pi * sqrt(radiusPx / 0.5).
    const rawN = Math.ceil(Math.PI * Math.sqrt(Math.max(1, radiusPx) / 0.5))
    const segments = Math.max(96, Math.min(360, Math.ceil(rawN / 32) * 32))
    return {
      mode: 'full',
      points: sampleOrbitKm(orbit, segments),
      visible: true,
      segments,
    }
  }

  const basis = buildOrbitBasis(orbit)
  const relX = focusKm.x - parentPosKm.x
  const relY = focusKm.y - parentPosKm.y
  const relZ = focusKm.z - parentPosKm.z

  // Project camera focus into the orbital plane (p, q) and normal n = p x q
  const rx = relX * basis.p.x + relY * basis.p.y + relZ * basis.p.z
  const ry = relX * basis.q.x + relY * basis.q.y + relZ * basis.q.z
  const nx = basis.p.y * basis.q.z - basis.p.z * basis.q.y
  const ny = basis.p.z * basis.q.x - basis.p.x * basis.q.z
  const nz = basis.p.x * basis.q.y - basis.p.y * basis.q.x
  const rz = relX * nx + relY * ny + relZ * nz

  const cullDist = Math.max(1, viewRadiusKm * 2.6)
  if (Math.abs(rz) > cullDist) {
    return { mode: 'arc', points: [], visible: false, segments: 0 }
  }

  // Initial eccentric anomaly + 3 damped Newton iterations for exact closest point on eccentric ellipses
  let E = Math.atan2(ry / Math.max(1, basis.a * basis.bScale), rx / Math.max(1, basis.a) + basis.e)
  for (let iter = 0; iter < 3; iter++) {
    const cosE = Math.cos(E)
    const sinE = Math.sin(E)
    const dx = basis.a * (cosE - basis.e) - rx
    const dy = basis.a * basis.bScale * sinE - ry
    const d1x = -basis.a * sinE
    const d1y = basis.a * basis.bScale * cosE
    const d2x = -basis.a * cosE
    const d2y = -basis.a * basis.bScale * sinE
    const grad = dx * d1x + dy * d1y
    const hess = d1x * d1x + d1y * d1y + dx * d2x + dy * d2y
    if (hess > 1e-6) {
      const step = Math.max(-0.5, Math.min(0.5, grad / hess))
      E -= step
      if (Math.abs(step) < 1e-10) break
    }
  }

  const closestX = basis.a * (Math.cos(E) - basis.e)
  const closestY = basis.a * basis.bScale * Math.sin(E)
  const distToOrbitKm = Math.hypot(closestX - rx, closestY - ry, rz)
  if (distToOrbitKm > cullDist) {
    return { mode: 'arc', points: [], visible: false, segments: 0 }
  }

  const arcSpeedKmPerRad = basis.a * Math.hypot(Math.sin(E), basis.bScale * Math.cos(E))
  const halfSpan = Math.min(Math.PI, Math.max(1e-8, (viewRadiusKm * 2.2) / Math.max(1, arcSpeedKmPerRad)))
  const segments = 160
  const points: Vec3[] = []
  for (let n = 0; n <= segments; n++) {
    const anomaly = E - halfSpan + (2 * halfSpan * n) / segments
    points.push(evaluateOrbitPoint(basis, anomaly))
  }
  return { mode: 'arc', points, visible: true, segments }
}

export function buildRefForLocalObject(
  systemId: string,
  localId: string,
  kind: string,
  parentId: string | null,
  sectorHint?: SectorAddress,
): GlobalObjectRef {
  const k = kind.toLowerCase()
  if (k === 'spacecraft') {
    return { kind: 'spacecraft', systemId, spacecraftId: localId }
  }
  if (k === 'station' || k === 'installation') {
    return { kind: 'installation', systemId, bodyId: parentId, installationId: localId }
  }
  const bodyKind =
    k === 'star' ? 'star' : k === 'planet' ? 'planet' : k === 'moon' ? 'moon' : 'small-body'
  return { kind: 'body', systemId, bodyId: localId, bodyKind, sectorHint }
}
