import type { SessionVersion } from '../campaigns'
import type { LabObject, Position } from '../lab'
import type { ClockSnapshot } from '../SimulationClock'
import type { TerrainDisplay } from './planetGeography'

export const mvpFixtureKinds = [
  { kind: 'tankCompany', label: 'Tank Company', color: 0xe5b85a, domain: 'Land', allowDepth: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0 },
  { kind: 'navalShip', label: 'Naval Ship', color: 0x5ec6f2, domain: 'Ocean (eligible fluid)', allowDepth: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0 },
  { kind: 'submarine', label: 'Submarine', color: 0x3a82c4, domain: 'Submerged (Water/Brine)', allowDepth: true, defaultDepthMetres: 120, minDepthMetres: 20, maxDepthMetres: 6000 },
  { kind: 'surfaceFacility', label: 'Surface Facility', color: 0x6be2a8, domain: 'Land', allowDepth: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0 },
  { kind: 'subterraneanFacility', label: 'Subterranean Facility', color: 0xc48bf2, domain: 'Underground (Land)', allowDepth: true, defaultDepthMetres: 80, minDepthMetres: 10, maxDepthMetres: 10000 },
] as const

export const fixtureKinds = [
  ...mvpFixtureKinds,
  { kind: 'installation', label: 'Installation', color: 0x87e4bd, domain: 'Land', allowDepth: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0 },
  { kind: 'groundVehicle', label: 'Ground vehicle', color: 0xefc46b, domain: 'Land', allowDepth: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0 },
  { kind: 'atmosphericVehicle', label: 'Atmospheric vehicle', color: 0x9cbaff, domain: 'Atmosphere', allowDepth: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0 },
] as const

export type FixtureKind = typeof fixtureKinds[number]['kind']
export type MvpFixtureKind = typeof mvpFixtureKinds[number]['kind']
export type Coordinate = { latitudeDegrees: number; longitudeDegrees: number }

export type PlanetarySpatialRegion = {
  centerLatitudeDegrees: number
  centerLongitudeDegrees: number
  centerHeightKm: number
  headingDegrees: number
  lengthMetres: number
  widthMetres: number
  heightMetres: number
  bottomHeightKm: number
  topHeightKm: number
  footprintRadiusMetres: number
  minLatitudeDegrees: number
  maxLatitudeDegrees: number
  minLongitudeDegrees: number
  maxLongitudeDegrees: number
  bodyFixedCenterKm: Position
  boundingRadiusKm: number
}

export type PlanetaryPlacementEvaluation = {
  isValid: boolean
  reason: string
  kind: string
  domain: string
  depthMetres: number
  surfaceElevationMetres: number | null
  liquidSurfaceMetres: number | null
  liquidDepthMetres: number | null
  waterCoverage: string
  liquid: string | null
  biomeId: string | null
  biomeName: string | null
  spatialRegion: PlanetarySpatialRegion | null
  overlapping2dEntityIds: string[]
  overlapping3dEntityIds: string[]
}

export type PlanetaryEntity = Coordinate & {
  id: string
  kind: FixtureKind
  label?: string
  heightKm: number
  depthMetres?: number
  terrainRelative?: boolean
  headingDegrees: number
  dimensions: { lengthMetres: number; widthMetres: number; heightMetres: number }
  speedKmPerSecond: number
  bodyFixedState: { positionKm: Position; velocityKmPerSecond: Position }
  spatialRegion?: PlanetarySpatialRegion | null
  overlapping2dEntityIds?: string[]
  overlapping3dEntityIds?: string[]
  movement: {
    destinationLatitudeDegrees: number
    destinationLongitudeDegrees: number
    arrivalTicks: string
    referenceSpeedKmPerSecond: number
  } | null
}

export type PlanetarySnapshot = SessionVersion & ClockSnapshot & {
  bodyId: string
  elapsedTicks: string
  entities: PlanetaryEntity[]
  editedEntityId: string | null
}

export type BodyShape = {
  datumId: string | null
  kind: string
  equatorialRadiusKm: number | null
  polarRadiusKm: number | null
}

export type BodyDefinition = {
  instanceId: string
  bodyId: string
  name: string
  kind: string
  shape: BodyShape | null
  placement: Record<FixtureKind, boolean>
  orbit: (NonNullable<LabObject['orbit']> & {
    parentId: string | null
    periodSeconds: number | null
  }) | null
  facts: {
    label: string
    value: string | null
    availability: 'known' | 'unknown' | 'unavailable' | 'notApplicable'
    source: string | null
    sourceUrl: string | null
    context: string | null
  }[]
}

export type MapDatum = BodyShape & {
  datumId: string
  equatorialRadiusKm: number
  polarRadiusKm: number
}

export type PlanetMapProps = {
  datum: MapDatum
  textureUrl?: string
  terrain: TerrainDisplay
  entities: PlanetaryEntity[]
  selectedId: string
  target: Coordinate | null
  choosingPoint: boolean
  onSelect: (id: string) => void
  onPoint: (coordinate: Coordinate) => void
}

export const planetPath = (bodyId: string) => `/api/lab/planets/${encodeURIComponent(bodyId)}`
export const workspaceLink = (bodyId: string) => `/?body=${encodeURIComponent(bodyId)}`
export const systemLink = (bodyId: string) => `/?select=${encodeURIComponent(bodyId)}`

export const formatNumber = (value: number, digits = 3) =>
  value.toLocaleString(undefined, { maximumFractionDigits: digits })

export const formatCoordinate = (point: Coordinate) =>
  `${formatNumber(point.latitudeDegrees, 6)}°, ${formatNumber(point.longitudeDegrees, 6)}°`

export function activeMovement(entity: PlanetaryEntity, elapsedTicks: string) {
  return entity.movement && BigInt(entity.movement.arrivalTicks) > BigInt(elapsedTicks)
    ? entity.movement
    : null
}
