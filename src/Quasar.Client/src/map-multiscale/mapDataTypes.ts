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

export function sampleOrbitKm(orbit: MapOrbitElements, segments = 128): Vec3[] {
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

  const pts: Vec3[] = []
  for (let n = 0; n <= segments; n++) {
    const anomaly = (n / segments) * Math.PI * 2
    const x = a * (Math.cos(anomaly) - e)
    const y = a * bScale * Math.sin(anomaly)
    const u = x * cosPeri - y * sinPeri
    const v = x * sinPeri + y * cosPeri
    pts.push({
      x: u * cosNode - v * cosI * sinNode,
      y: u * sinNode + v * cosI * cosNode,
      z: v * sinI,
    })
  }
  return pts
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
