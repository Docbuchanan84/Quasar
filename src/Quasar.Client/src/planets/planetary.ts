import type { SessionVersion } from '../campaigns'
import type { LabObject, Position } from '../lab'
import type { ClockSnapshot } from '../SimulationClock'
import type { TerrainDisplay } from './planetGeography'

export const mvpFixtureKinds = [
  { kind: 'cargoRover', label: 'Cargo Rover', color: 0x38d9c0, domain: 'Land (15 t Cargo)', allowDepth: false, allowAltitude: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0, defaultAltitudeKm: 0, minAltitudeKm: 0, maxAltitudeKm: 0, defaultQuantity: 1 },
  { kind: 'cargoShip', label: 'Cargo Ship / Tanker', color: 0x2ec4b6, domain: 'Ocean / Sea (500 t Cargo)', allowDepth: false, allowAltitude: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0, defaultAltitudeKm: 0, minAltitudeKm: 0, maxAltitudeKm: 0, defaultQuantity: 1 },
  { kind: 'cargoAircraft', label: 'Cargo Aircraft', color: 0x64dfdf, domain: 'Atmosphere (25 t Cargo)', allowDepth: false, allowAltitude: true, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0, defaultAltitudeKm: 2.5, minAltitudeKm: 0.1, maxAltitudeKm: 24, defaultQuantity: 1 },
  { kind: 'tankCompany', label: 'Tank Company', color: 0xe5b85a, domain: 'Land', allowDepth: false, allowAltitude: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0, defaultAltitudeKm: 0, minAltitudeKm: 0, maxAltitudeKm: 0, defaultQuantity: 14 },
  { kind: 'navalShip', label: 'Naval Ship', color: 0x5ec6f2, domain: 'Ocean / Sea (eligible fluid)', allowDepth: false, allowAltitude: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0, defaultAltitudeKm: 0, minAltitudeKm: 0, maxAltitudeKm: 0, defaultQuantity: 1 },
  { kind: 'submarine', label: 'Submarine', color: 0x3a82c4, domain: 'Submerged (eligible fluid)', allowDepth: true, allowAltitude: false, defaultDepthMetres: 120, minDepthMetres: 20, maxDepthMetres: 6000, defaultAltitudeKm: 0, minAltitudeKm: 0, maxAltitudeKm: 0, defaultQuantity: 1 },
  { kind: 'atmosphericCraft', label: 'Atmospheric Craft', color: 0x7cd9ff, domain: 'Atmosphere (density-bound)', allowDepth: false, allowAltitude: true, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0, defaultAltitudeKm: 6, minAltitudeKm: 0.05, maxAltitudeKm: 45, defaultQuantity: 1 },
  { kind: 'surfaceFacility', label: 'Surface Facility', color: 0x6be2a8, domain: 'Land', allowDepth: false, allowAltitude: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0, defaultAltitudeKm: 0, minAltitudeKm: 0, maxAltitudeKm: 0, defaultQuantity: 1 },
  { kind: 'subterraneanFacility', label: 'Subterranean Facility', color: 0xc48bf2, domain: 'Underground (Land)', allowDepth: true, allowAltitude: false, defaultDepthMetres: 80, minDepthMetres: 10, maxDepthMetres: 10000, defaultAltitudeKm: 0, minAltitudeKm: 0, maxAltitudeKm: 0, defaultQuantity: 1 },
] as const

export const fixtureKinds = [
  ...mvpFixtureKinds,
  { kind: 'installation', label: 'Installation', color: 0x87e4bd, domain: 'Land', allowDepth: false, allowAltitude: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0, defaultAltitudeKm: 0, minAltitudeKm: 0, maxAltitudeKm: 0, defaultQuantity: 1 },
  { kind: 'groundVehicle', label: 'Ground vehicle', color: 0xefc46b, domain: 'Land', allowDepth: false, allowAltitude: false, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0, defaultAltitudeKm: 0, minAltitudeKm: 0, maxAltitudeKm: 0, defaultQuantity: 1 },
  { kind: 'atmosphericVehicle', label: 'Atmospheric vehicle', color: 0x9cbaff, domain: 'Atmosphere', allowDepth: false, allowAltitude: true, defaultDepthMetres: 0, minDepthMetres: 0, maxDepthMetres: 0, defaultAltitudeKm: 6, minAltitudeKm: 0.05, maxAltitudeKm: 45, defaultQuantity: 1 },
] as const

export type FixtureKind = typeof fixtureKinds[number]['kind']
export type MvpFixtureKind = typeof mvpFixtureKinds[number]['kind']
export type Coordinate = { latitudeDegrees: number; longitudeDegrees: number }

export type PlanetaryPlacementDomain =
  | 'LandSurface'
  | 'OceanSurface'
  | 'SubmergedLiquid'
  | 'SubterraneanLand'
  | 'Atmospheric'

export type PlanetaryPropulsionCategory =
  | 'Stationary'
  | 'TrackedArmor'
  | 'WheeledGround'
  | 'SurfaceDisplacement'
  | 'Submersible'
  | 'FixedWingAtmospheric'
  | 'HoverAtmospheric'

export type PlanetaryOperationalState =
  | 'Stationary'
  | 'Holding'
  | 'MovingDirect'
  | 'FollowingRoute'
  | 'Loitering'
  | 'Blocked'
  | 'EnvironmentalLimit'

export type PlanetaryRouteMode = 'Auto' | 'Manual'
export type PlanetaryLiquidName = 'water' | 'brine' | 'methane' | 'ethane'

export type PlanetaryMobilityProfile = {
  domain: PlanetaryPlacementDomain
  propulsion: PlanetaryPropulsionCategory
  maxSpeedMps: number
  cruiseSpeedMps: number
  creepSpeedMps: number
  minAirspeedMps: number
  accelerationMps2: number
  decelerationMps2: number
  turnRateDegPerSec: number
  maxSlopeDegrees: number
  minDraftMetres: number
  minDepthMetres: number
  maxDepthMetres: number
  verticalRateMps: number
  minAtmosphereDensityKgPerM3: number
  referenceAtmosphereDensityKgPerM3: number
  maxAltitudeKm: number
  minAglMetres: number
  canHover: boolean
  canCrossRivers: boolean
  eligibleLiquids: PlanetaryLiquidName[]
  profileName: string
}

export type PlanetaryNotificationPreferences = {
  interruptOnArrival: boolean
  interruptOnWaypoint: boolean
  interruptOnObstruction: boolean
  interruptOnVerticalComplete: boolean
  recordEvents: boolean
}

export type PlanetaryWaypoint = {
  id: string
  latitudeDegrees: number
  longitudeDegrees: number
  isUserWaypoint: boolean
  speedMps?: number | null
  depthMetres?: number | null
  altitudeKm?: number | null
}

export type PlanetaryRouteSegmentSummary = {
  fromIndex: number
  toIndex: number
  distanceKm: number
  effectiveSpeedMps: number
  durationSeconds: number
  isValid: boolean
  reason: string | null
  modifiers: string[]
}

export type PlanetaryRoutePlan = {
  isValid: boolean
  reason: string
  mode: PlanetaryRouteMode
  waypoints: PlanetaryWaypoint[]
  segments: PlanetaryRouteSegmentSummary[]
  totalDistanceKm: number
  totalDurationSeconds: number
  blockingLatitudeDegrees?: number | null
  blockingLongitudeDegrees?: number | null
  expandedNodes: number
  budgetExhausted: boolean
}

export type PlanetaryActiveRoute = {
  mode: PlanetaryRouteMode
  waypoints: PlanetaryWaypoint[]
  nextWaypointIndex: number
  segmentStartTicks: string
  segmentEndTicks: string
  segmentStartLocation: { latitudeRadians: number; longitudeRadians: number; heightKm: number }
  segmentStartSpeedMps: number
  segmentTargetSpeedMps: number
  segmentEffectiveSpeedMps: number
  segmentDistanceKm: number
  segmentHeadingRadians: number
  totalRemainingDistanceKm: number
  estimatedArrivalTicks: string
}

export type PlanetaryDirectOrder = {
  orderedHeadingRadians: number
  orderedSpeedMps: number
  anchorTicks: string
  anchorLocation: { latitudeRadians: number; longitudeRadians: number; heightKm: number }
  startSpeedMps: number
  effectiveSpeedMps: number
  validThroughTicks: string
  obstacleTicks?: string | null
  obstacleLocation?: { latitudeRadians: number; longitudeRadians: number; heightKm: number } | null
  obstacleReason?: string | null
}

export type PlanetaryVerticalTransition = {
  startTicks: string
  endTicks: string
  startValue: number
  targetValue: number
  isDepthMetres: boolean
}

export type PlanetaryMobilityModifier = {
  factor: string
  multiplier: number
  detail: string
}

export type PlanetaryMobilityEvaluation = {
  isTraversable: boolean
  effectiveMaxSpeedMps: number
  speedMultiplier: number
  traversalCostFactor: number
  surfaceElevationMetres: number | null
  liquidSurfaceMetres: number | null
  liquidDepthMetres: number | null
  groundClearanceMetres: number | null
  localGravityMps2: number | null
  localAtmosphereDensityKgPerM3: number | null
  effectiveMinAirspeedMps: number | null
  dynamicCeilingKm: number | null
  slopeDegrees: number | null
  waterCoverage: string
  liquid: string | null
  biomeId: string | null
  biomeName: string | null
  reason: string
  modifiers: PlanetaryMobilityModifier[]
}

export type TerrestrialTreeEntry = {
  id: string
  systemId: string
  bodyId: string
  kind: FixtureKind
  domain: PlanetaryPlacementDomain
  label: string
  quantity: number
  operationalState: PlanetaryOperationalState
  ownerId: string
  parentOrganizationId: string | null
}

export type BodyTerrestrialSummary = {
  bodyId: string
  groundUnits: number
  surfaceVessels: number
  submarines: number
  atmosphericCraft: number
  facilities: number
  activeOrders: number
  totalEntities: number
}

export type SystemTerrestrialSummary = {
  systemId: string
  groundUnits: number
  surfaceVessels: number
  submarines: number
  atmosphericCraft: number
  facilities: number
  activeOrders: number
  totalEntities: number
  byBody: BodyTerrestrialSummary[]
  entries: TerrestrialTreeEntry[]
}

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
  quantity?: number
  currentSpeedMps?: number
  orderedSpeedMps?: number
  orderedHeadingDegrees?: number | null
  targetDepthMetres?: number | null
  targetAltitudeKm?: number | null
  aglMetres?: number | null
  operationalState?: PlanetaryOperationalState
  statusReason?: string | null
  mobilityProfile?: PlanetaryMobilityProfile | null
  activeRoute?: PlanetaryActiveRoute | null
  directOrder?: PlanetaryDirectOrder | null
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
  focusCoordinate?: Coordinate
  choosingPoint: boolean
  draftWaypoints?: readonly PlanetaryWaypoint[]
  draftPreview?: PlanetaryRoutePlan | null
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
