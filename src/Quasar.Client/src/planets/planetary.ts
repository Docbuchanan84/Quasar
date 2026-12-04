import type { SessionVersion } from '../campaigns'
import type { LabObject, Position } from '../lab'
import type { ClockSnapshot } from '../SimulationClock'
import type { TerrainDisplay } from './planetGeography'

export const fixtureKinds = [
  { kind: 'installation', label: 'Installation', color: 0x87e4bd },
  { kind: 'groundVehicle', label: 'Ground vehicle', color: 0xefc46b },
  { kind: 'atmosphericVehicle', label: 'Atmospheric vehicle', color: 0x9cbaff },
] as const

export type FixtureKind = typeof fixtureKinds[number]['kind']
export type Coordinate = { latitudeDegrees: number; longitudeDegrees: number }

export type PlanetaryEntity = Coordinate & {
  id: string
  kind: FixtureKind
  heightKm: number
  terrainRelative?: boolean
  headingDegrees: number
  dimensions: { lengthMetres: number; widthMetres: number; heightMetres: number }
  speedKmPerSecond: number
  bodyFixedState: { positionKm: Position; velocityKmPerSecond: Position }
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
