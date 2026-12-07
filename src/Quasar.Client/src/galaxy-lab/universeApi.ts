import type {
  CommittedFlightPlan,
  LabObject,
  Position,
  SailStatus,
  ShipStatus,
  Trajectory,
} from '../lab'
import type { GeographyEndpoint } from '../planets/planetGeography'
import type { BodyTerrestrialSummary, SystemTerrestrialSummary } from '../planets/planetary'

export type UniverseMode = 'civilization' | 'omniscient'

export type VesselClassOption = {
  id: string
  label: string
  summary: string
}

export type SpawnedVesselResult = {
  systemId: string
  shipId: string
  name: string
  vesselClass: string
  anchorBodyId: string
}

export type UniversePreset = {
  id: string
  label: string
  radiusParsecs: number
  sectorWidthParsecs: number
  densityPerCubicParsec: number
}

export type StoredCampaignSummary = {
  id: string
  displayName: string
  createdUtc: string
  updatedUtc: string
  headSequence: string
}

export type UniverseStatus = {
  instanceId: string
  revision: number
  hasCampaign: boolean
  campaign: StoredCampaignSummary | null
  lastCheckpoint: {
    id: string
    sequence: string
    kind: string
    label: string | null
    createdUtc: string
  } | null
  dirty: boolean
  seedHex: string | null
  regionName: string | null
  generationRadiusParsecs: number | null
  atTicks: string
  lastEventSequence: number
  activeContextCount: number
  loadedContextCount: number
  cataloguesMaterialized: number
  cachedCatalogueCount: number
  allowDeveloperOmniscient: boolean
  activeSystemIds: string[]
  running?: boolean
  stopReason?: string
  durationSeconds?: number
  mode?: 'once' | 'continuous'
  realTime?: boolean
  interrupt?: {
    sequence: number
    atTicks: string
    systemId: string
    objectId: string
    kind: string
    message: string
  } | null
  flightNotice?: {
    sequence: number
    atTicks: string
    systemId: string
    objectId: string
    kind: string
    message: string
  } | null
}

export type GalaxySystemSummary = {
  systemId: string
  displayName: string
  xParsecs: number
  yParsecs: number
  zParsecs: number
  sectorX: number
  sectorY: number
  sectorZ: number
  isAuthored: boolean
  isActive: boolean
  knowledgeLevel: string
  distanceLightYears?: number
  spectralClass?: string | null
  planetCount?: number | null
  moonCount?: number | null
  beltCount?: number | null
  wetWorldCount?: number | null
  frozenWorldCount?: number | null
  rockyWorldCount?: number | null
  giantWorldCount?: number | null
  spacecraftCount?: number
  terrestrialCount?: number
}

export type SystemListFilter = 'all' | 'wet' | 'planets' | 'active'

export function filterVisibleSystems(
  systems: GalaxySystemSummary[],
  filter: SystemListFilter,
): GalaxySystemSummary[] {
  if (filter === 'wet') return systems.filter((s) => (s.wetWorldCount ?? 0) > 0)
  if (filter === 'planets') return systems.filter((s) => (s.planetCount ?? 0) > 0)
  if (filter === 'active') return systems.filter((s) => s.isActive)
  return systems
}

export function formatSystemGlance(system: GalaxySystemSummary): string {
  if (system.planetCount == null) {
    return system.knowledgeLevel === 'detected' ? 'Star detected · unsurveyed' : 'Summary unavailable'
  }
  if (system.planetCount === 0) {
    return (system.beltCount ?? 0) > 0
      ? `No planets · ${system.beltCount} ${system.beltCount === 1 ? 'belt' : 'belts'}`
      : 'No planets'
  }
  const parts = [`${system.planetCount} ${system.planetCount === 1 ? 'planet' : 'planets'}`]
  if ((system.moonCount ?? 0) > 0) {
    parts.push(`${system.moonCount} ${system.moonCount === 1 ? 'moon' : 'moons'}`)
  }
  if ((system.beltCount ?? 0) > 0) {
    parts.push(`${system.beltCount} ${system.beltCount === 1 ? 'belt' : 'belts'}`)
  }
  return parts.join(' · ')
}

export type GalaxyPage = {
  instanceId: string
  mode: string
  observerId: string
  items: GalaxySystemSummary[]
  nextCursor: string | null
  returnedCount: number
  activeContextCount: number
}

export type ScopedBodyDefinition = {
  localId: string
  scopedId: string
  name: string
  kind: string
  parentId: string | null
  radiusKm: number
  gravitationalParameterKm3PerSecond2: number
  semiMajorAxisKm: number | null
  eccentricity: number | null
  inclinationDegrees: number | null
  longitudeOfAscendingNodeDegrees: number | null
  argumentOfPeriapsisDegrees: number | null
  environmentClass: string | null
  massEarth: number | null
  equilibriumTemperatureK: number | null
  estimatedSurfaceTemperatureK: number | null
  surfacePressurePa: number | null
  hasSolidSurface: boolean
  isSurveyed: boolean
  bondAlbedo?: number | null
  volatileFraction?: number | null
  coreMassFraction?: number | null
  obliquityDegrees?: number | null
  tidallyLocked?: boolean | null
  rotationPeriodHours?: number | null
  atmosphereCompositionSummary?: string | null
  terrestrialSummary?: BodyTerrestrialSummary | null
  surfaceParityTier?: string | null
}

export type ScopedBelt = {
  id: string
  name: string
  kind: string
  innerRadiusAu: number
  outerRadiusAu: number
  estimatedMassEarth: number
}

export type ScopedSystemDefinition = {
  instanceId: string
  systemId: string
  displayName: string
  mode: string
  observerId: string
  knowledgeLevel: string
  isAuthored: boolean
  isActive: boolean
  sectorX: number
  sectorY: number
  sectorZ: number
  xParsecs: number
  yParsecs: number
  zParsecs: number
  spectralClass: string | null
  stellarMassSolar: number | null
  stellarLuminositySolar: number | null
  stellarTemperatureK: number | null
  stellarAgeGyr: number | null
  primaryBodyId: string | null
  bodies: ScopedBodyDefinition[]
  belts: ScopedBelt[]
  terrestrialSummary?: SystemTerrestrialSummary | null
}

export type ScopedSystemSnapshot = {
  instanceId: string
  revision: number
  systemId: string
  mode: string
  observerId: string
  knowledgeLevel: string
  isActive: boolean
  atTicks: string
  bodies: {
    localId: string
    name: string
    kind: string
    parentId: string | null
    radiusKm: number
    xKm: number
    yKm: number
    zKm: number
    vxKmPerSecond: number
    vyKmPerSecond: number
    vzKmPerSecond: number
  }[]
  spacecraft: {
    id: string
    xKm: number
    yKm: number
    zKm: number
    vxKmPerSecond: number
    vyKmPerSecond: number
    vzKmPerSecond: number
    name?: string | null
    mapHeading?: Position | null
    mapThrusting?: boolean | null
    navigation?: LabObject['navigation']
    shipStatus?: ShipStatus | null
    solarSail?: SailStatus | null
    flightPlan?: CommittedFlightPlan | null
    trajectory?: Trajectory | null
    flightPathVersion?: string | null
  }[]
  flightPathVersions?: Record<string, string> | null
}

export function observerHeaders(mode: UniverseMode): Record<string, string> {
  return mode === 'omniscient' ? { 'X-Quasar-Developer-View': '1' } : {}
}

export function buildScopedGeographyEndpoint(
  system: Pick<GalaxySystemSummary, 'systemId' | 'sectorX' | 'sectorY' | 'sectorZ'>,
  bodyId: string,
  mode: UniverseMode,
  observerId: string,
  surveyRevision?: number,
): GeographyEndpoint {
  const queryParams: Record<string, string> = {
    systemId: system.systemId,
    bodyId,
    mode,
    observerId,
    sectorX: String(system.sectorX),
    sectorY: String(system.sectorY),
    sectorZ: String(system.sectorZ),
  }
  return {
    baseUrl: '/api/universe/system/geography',
    queryParams,
    headers: observerHeaders(mode),
    cacheScope: `${mode}:${observerId}:${system.systemId}:${bodyId}:sr${surveyRevision ?? 0}`,
  }
}

export function mapScopedSystemToLabObjects(
  definition: ScopedSystemDefinition | null,
  snapshot: ScopedSystemSnapshot | null,
): LabObject[] {
  if (!snapshot) return []
  const byId = new Map<string, ScopedBodyDefinition>()
  for (const body of definition?.bodies ?? []) byId.set(body.localId, body)

  const objects: LabObject[] = snapshot.bodies.map((body) => {
    const def = byId.get(body.localId)
    const kind = body.kind.toLowerCase()
    return {
      id: body.localId,
      name: body.name,
      kind,
      position: { x: body.xKm, y: body.yKm, z: body.zKm },
      velocityKmPerSecond: { x: body.vxKmPerSecond, y: body.vyKmPerSecond, z: body.vzKmPerSecond },
      parentId: body.parentId,
      radiusKm: body.radiusKm,
      orbit:
        def?.semiMajorAxisKm != null && def.eccentricity != null
          ? {
              semiMajorAxisKm: def.semiMajorAxisKm,
              eccentricity: def.eccentricity,
              inclinationRadians: ((def.inclinationDegrees ?? 0) * Math.PI) / 180,
              longitudeOfAscendingNodeRadians: ((def.longitudeOfAscendingNodeDegrees ?? 0) * Math.PI) / 180,
              argumentOfPeriapsisRadians: ((def.argumentOfPeriapsisDegrees ?? 0) * Math.PI) / 180,
            }
          : null,
    }
  })

  for (const ship of snapshot.spacecraft) {
    objects.push({
      id: ship.id,
      name: ship.name ?? ship.id,
      kind: 'spacecraft',
      position: { x: ship.xKm, y: ship.yKm, z: ship.zKm },
      velocityKmPerSecond: { x: ship.vxKmPerSecond, y: ship.vyKmPerSecond, z: ship.vzKmPerSecond },
      parentId: definition?.primaryBodyId ?? null,
      mapHeading: ship.mapHeading ?? null,
      mapThrusting: ship.mapThrusting ?? undefined,
      navigation: ship.navigation ?? undefined,
      shipStatus: ship.shipStatus ?? undefined,
      solarSail: ship.solarSail ?? undefined,
      flightPlan: ship.flightPlan ?? undefined,
    })
  }
  return objects
}

export class UniverseApiError extends Error {
  readonly status: number

  constructor(message: string, status: number) {
    super(message)
    this.name = 'UniverseApiError'
    this.status = status
  }
}

async function readError(response: Response): Promise<string> {
  try {
    const data = (await response.json()) as { error?: string }
    if (data?.error) return data.error
  } catch {
    // ignore malformed error body
  }
  return `Request failed with HTTP ${response.status}.`
}

async function getJson<T>(url: string, signal?: AbortSignal, headers?: Record<string, string>): Promise<T> {
  const response = await fetch(url, {
    signal,
    headers: { Accept: 'application/json', ...(headers ?? {}) },
  })
  if (!response.ok) throw new UniverseApiError(await readError(response), response.status)
  return (await response.json()) as T
}

async function postJson<T>(url: string, body: unknown): Promise<T> {
  const response = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify(body),
  })
  if (!response.ok) throw new UniverseApiError(await readError(response), response.status)
  return (await response.json()) as T
}

export const universeApi = {
  getStatus: (signal?: AbortSignal) => getJson<UniverseStatus>('/api/universe/status', signal),
  getPresets: (signal?: AbortSignal) => getJson<UniversePreset[]>('/api/universe/presets', signal),
  getVesselClasses: (signal?: AbortSignal) => getJson<VesselClassOption[]>('/api/universe/vessel-classes', signal),
  listCampaigns: (signal?: AbortSignal) => getJson<StoredCampaignSummary[]>('/api/universe/campaigns', signal),
  createCampaign: (displayName: string, presetId: string, seedHex?: string) =>
    postJson<UniverseStatus>('/api/universe/campaigns/new', {
      displayName,
      presetId,
      seedHex: seedHex?.trim() || undefined,
      activateSol: true,
    }),
  saveCampaign: (instanceId: string, revision: number, label: string) =>
    postJson<{ id: string; sequence: string; label: string }>('/api/universe/campaigns/save', {
      instanceId,
      revision,
      label,
    }),
  saveAsCampaign: (instanceId: string, revision: number, displayName: string) =>
    postJson<UniverseStatus>('/api/universe/campaigns/save-as', {
      instanceId,
      revision,
      displayName,
    }),
  loadCampaign: (instanceId: string, revision: number, campaignId: string, checkpointId?: string) =>
    postJson<UniverseStatus>('/api/universe/campaigns/load', {
      instanceId,
      revision,
      campaignId,
      ...(checkpointId ? { checkpointId } : {}),
    }),
  queryGalaxy: (
    mode: UniverseMode,
    observerId: string,
    radiusParsecs: number,
    limit: number,
    cursor?: string | null,
    signal?: AbortSignal,
    includeSummary = true,
  ) => {
    const qs = new URLSearchParams({
      mode,
      observerId,
      radiusParsecs: String(radiusParsecs),
      limit: String(limit),
      includeSummary: includeSummary ? 'true' : 'false',
    })
    if (cursor) qs.set('cursor', cursor)
    return getJson<GalaxyPage>(`/api/universe/galaxy?${qs}`, signal, observerHeaders(mode))
  },
  getSystemDefinition: (
    system: Pick<GalaxySystemSummary, 'systemId' | 'sectorX' | 'sectorY' | 'sectorZ'>,
    mode: UniverseMode,
    observerId: string,
    signal?: AbortSignal,
  ) => {
    const qs = new URLSearchParams({
      systemId: system.systemId,
      mode,
      observerId,
      sectorX: String(system.sectorX),
      sectorY: String(system.sectorY),
      sectorZ: String(system.sectorZ),
    })
    return getJson<ScopedSystemDefinition>(`/api/universe/system/definition?${qs}`, signal, observerHeaders(mode))
  },
  getSystemSnapshot: (
    system: Pick<GalaxySystemSummary, 'systemId' | 'sectorX' | 'sectorY' | 'sectorZ'>,
    mode: UniverseMode,
    observerId: string,
    signal?: AbortSignal,
  ) => {
    const qs = new URLSearchParams({
      systemId: system.systemId,
      mode,
      observerId,
      sectorX: String(system.sectorX),
      sectorY: String(system.sectorY),
      sectorZ: String(system.sectorZ),
    })
    return getJson<ScopedSystemSnapshot>(`/api/universe/system/snapshot?${qs}`, signal, observerHeaders(mode))
  },
  advanceClock: (instanceId: string, revision: number, deltaSeconds: number) =>
    postJson<{ status: UniverseStatus; advance: { atTicks: string; contextProbes: number; contextCommits: number } }>(
      '/api/universe/clock/advance',
      { instanceId, revision, deltaSeconds },
    ),
  clockCommand: (
    instanceId: string,
    revision: number,
    operation: string,
    fields?: { durationSeconds?: number; mode?: string; realTime?: boolean },
  ) =>
    postJson<UniverseStatus>('/api/universe/clock/command', {
      instanceId,
      revision,
      operation,
      ...(fields ?? {}),
    }),
  spawnVessel: (
    instanceId: string,
    revision: number,
    params: {
      systemId: string
      vesselClass: string
      anchorBodyId?: string
      displayName?: string
      observerId?: string
      sectorX?: number
      sectorY?: number
      sectorZ?: number
    },
  ) =>
    postJson<{ status: UniverseStatus; spawned: SpawnedVesselResult }>('/api/universe/spacecraft/spawn', {
      instanceId,
      revision,
      ...params,
    }),
  spacecraftCommand: (
    instanceId: string,
    revision: number,
    systemId: string,
    operation: string,
    fields?: Record<string, unknown>,
  ) =>
    postJson<UniverseStatus>('/api/universe/spacecraft/command', {
      instanceId,
      revision,
      systemId,
      operation,
      ...(fields ?? {}),
    }),
  activateSystem: (
    instanceId: string,
    revision: number,
    system: Pick<GalaxySystemSummary, 'systemId' | 'sectorX' | 'sectorY' | 'sectorZ'>,
  ) =>
    postJson<UniverseStatus>('/api/universe/system/activate', {
      instanceId,
      revision,
      systemId: system.systemId,
      targetScopeSystemId: system.systemId,
      sectorX: system.sectorX,
      sectorY: system.sectorY,
      sectorZ: system.sectorZ,
      includeScoutShip: true,
    }),
  deactivateSystem: (instanceId: string, revision: number, systemId: string) =>
    postJson<UniverseStatus>('/api/universe/system/deactivate', { instanceId, revision, systemId }),
  recordSurvey: (
    instanceId: string,
    revision: number,
    observerId: string,
    system: Pick<GalaxySystemSummary, 'systemId' | 'sectorX' | 'sectorY' | 'sectorZ'>,
    level: 'detected' | 'visited' | 'surveyed',
    localBodyId?: string,
  ) =>
    postJson<UniverseStatus>('/api/universe/knowledge/survey', {
      instanceId,
      revision,
      observerId,
      systemId: system.systemId,
      level,
      localBodyId,
      sectorX: system.sectorX,
      sectorY: system.sectorY,
      sectorZ: system.sectorZ,
    }),
}
