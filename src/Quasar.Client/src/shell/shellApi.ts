import type { Campaign, CheckpointList } from '../campaigns.ts'
import type {
  BodyTerrestrialSummary,
  FixtureKind,
  PlanetaryActiveRoute,
  PlanetaryDirectOrder,
  PlanetaryMobilityEvaluation,
  PlanetaryMobilityProfile,
  PlanetaryNotificationPreferences,
  PlanetaryOperationalState,
  PlanetaryPlacementEvaluation,
  PlanetaryRouteMode,
  PlanetaryRoutePlan,
  PlanetarySpatialRegion,
  PlanetaryVerticalTransition,
  PlanetaryWaypoint,
  SystemTerrestrialSummary,
  TerrestrialTreeEntry,
} from '../planets/planetary.ts'
import {
  observerHeaders,
  UniverseApiError,
  type GalaxyPage,
  type ScopedSystemDefinition,
  type UniverseMode,
} from '../galaxy-lab/universeApi.ts'
import type { CampaignFamily, SystemFrameBasis, Vec3 } from '../map-multiscale/types.ts'

export type ShellForegroundSelection = {
  readonly family: CampaignFamily | null
  readonly campaignId: string | null
}

export type ContinueTargetView = {
  readonly available: boolean
  readonly mode: 'attach-active' | 'load-checkpoint' | 'none'
  readonly family: CampaignFamily | null
  readonly campaignId: string | null
  readonly displayName: string | null
  readonly running: boolean
  readonly dirty: boolean
  readonly reason: string | null
}

export type StoredCampaignEntryView = {
  readonly family: CampaignFamily
  readonly id: string
  readonly displayName: string
  readonly createdUtc: string | null
  readonly updatedUtc: string | null
  readonly headSequence: number | null
  readonly error: string | null
  readonly latestCheckpointLabel?: string | null
  readonly checkpointCount?: number
}

export type LegacyFamilyShellView = {
  readonly hasCampaign: boolean
  readonly campaign: Campaign | null
  readonly instanceId: string
  readonly revision: number
  readonly running: boolean
  readonly dirty: boolean
  readonly atTicks: string | null
  readonly recoveryError: string | null
}

export type SeededFamilyShellView = {
  readonly hasCampaign: boolean
  readonly campaign: Campaign | null
  readonly instanceId: string
  readonly revision: number
  readonly dirty: boolean
  readonly atTicks: string
  readonly regionName: string | null
  readonly allowDeveloperOmniscient: boolean
  readonly running?: boolean
}

export type ShellStateView = {
  readonly foreground: ShellForegroundSelection
  readonly continueTarget: ContinueTargetView
  readonly legacy: LegacyFamilyShellView
  readonly seeded: SeededFamilyShellView
  readonly storedCampaigns: readonly StoredCampaignEntryView[]
}

export type ScopedCampaignEventView = {
  readonly sequence: number
  readonly atTicks: string
  readonly systemId: string
  readonly objectId: string
  readonly kind: string
  readonly message: string
}

export type ScopedEventsPageView = {
  readonly instanceId: string
  readonly mode: string
  readonly observerId: string
  readonly items: readonly ScopedCampaignEventView[]
}

export type ScopedSystemDefinitionWithFrame = ScopedSystemDefinition & {
  readonly frame?: {
    readonly anchorParsecs: Vec3
    readonly offsetKm: Vec3
    readonly xAxis: Vec3
    readonly yAxis: Vec3
    readonly zAxis: Vec3
    readonly epochTicks: string
  } | null
}

export type ScopedPlanetaryEntityView = {
  readonly id: string
  readonly kind: FixtureKind
  readonly label: string
  readonly latitudeDegrees: number
  readonly longitudeDegrees: number
  readonly heightKm: number
  readonly headingDegrees: number
  readonly depthMetres: number
  readonly dimensions: { readonly lengthMetres: number; readonly widthMetres: number; readonly heightMetres: number }
  readonly spatialRegion: PlanetarySpatialRegion
  readonly overlapping2dEntityIds: readonly string[]
  readonly overlapping3dEntityIds: readonly string[]
  readonly placedAtTicks: string
  readonly ownerId: string
  readonly parentOrganizationId?: string | null
  readonly quantity: number
  readonly currentSpeedMps: number
  readonly orderedSpeedMps: number
  readonly orderedHeadingDegrees?: number | null
  readonly targetDepthMetres?: number | null
  readonly targetAltitudeKm?: number | null
  readonly aglMetres?: number | null
  readonly operationalState: PlanetaryOperationalState
  readonly statusReason?: string | null
  readonly mobilityProfile?: PlanetaryMobilityProfile | null
  readonly activeRoute?: PlanetaryActiveRoute | null
  readonly directOrder?: PlanetaryDirectOrder | null
  readonly verticalTransition?: PlanetaryVerticalTransition | null
  readonly notifications?: PlanetaryNotificationPreferences | null
  readonly mobilitySnapshot?: PlanetaryMobilityEvaluation | null
}

export type ScopedPlanetaryEntitiesResponse = {
  readonly instanceId: string
  readonly revision: number
  readonly systemId: string
  readonly bodyId: string
  readonly supportsPlacement: boolean
  readonly entities: readonly ScopedPlanetaryEntityView[]
  readonly editedEntityId?: string | null
  readonly evaluation?: PlanetaryPlacementEvaluation | null
  readonly atTicks?: string
  readonly routePlan?: PlanetaryRoutePlan | null
  readonly mobilityPresets?: readonly PlanetaryMobilityProfile[]
}

export type ScopedSystemTerrestrialSummaryResponse = {
  readonly instanceId: string
  readonly revision: number
  readonly mode: string
  readonly observerId: string
  readonly summary: SystemTerrestrialSummary
}

export type CampaignAssetSpacecraftView = {
  readonly id: string
  readonly name: string
  readonly systemId: string
}

export type CampaignAssetBodyView = {
  readonly bodyId: string
  readonly bodyName: string
  readonly bodyKind: string
  readonly summary: BodyTerrestrialSummary
  readonly entries: readonly TerrestrialTreeEntry[]
}

export type CampaignAssetSystemView = {
  readonly systemId: string
  readonly displayName: string
  readonly sectorX: number
  readonly sectorY: number
  readonly sectorZ: number
  readonly xParsecs: number
  readonly yParsecs: number
  readonly zParsecs: number
  readonly spacecraftCount: number
  readonly terrestrialCount: number
  readonly activeTerrestrialOrders: number
  readonly spacecraft: readonly CampaignAssetSpacecraftView[]
  readonly bodies: readonly CampaignAssetBodyView[]
}

export type CampaignAssetsResponse = {
  readonly instanceId: string
  readonly revision: number
  readonly mode: string
  readonly observerId: string
  readonly totalSpacecraft: number
  readonly totalTerrestrial: number
  readonly systems: readonly CampaignAssetSystemView[]
}

async function readError(response: Response): Promise<string> {
  try {
    const body = (await response.json()) as { error?: string }
    if (body?.error) return body.error
  } catch {
    // ignore malformed error
  }
  return `Request failed with HTTP ${response.status}.`
}

async function getJson<T>(url: string, signal?: AbortSignal, headers?: Record<string, string>): Promise<T> {
  const response = await fetch(url, {
    signal,
    cache: 'no-store',
    headers: { Accept: 'application/json', ...(headers ?? {}) },
  })
  if (!response.ok) throw new UniverseApiError(await readError(response), response.status)
  return (await response.json()) as T
}

async function postJson<T>(url: string, body: unknown, headers?: Record<string, string>): Promise<T> {
  const response = await fetch(url, {
    method: 'POST',
    cache: 'no-store',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', ...(headers ?? {}) },
    body: JSON.stringify(body),
  })
  if (!response.ok) throw new UniverseApiError(await readError(response), response.status)
  return (await response.json()) as T
}

export type EconomyCommodityView = {
  readonly id: string
  readonly name: string
  readonly phase: 'Solid' | 'Liquid' | 'Gas'
  readonly storageForm: string
  readonly tier: string
  readonly densityKgPerCubicMetre: number
  readonly summary: string
}

export type ProjectedDepositView = {
  readonly depositId: string
  readonly name: string
  readonly commodityId: string
  readonly phase: 'Solid' | 'Liquid' | 'Gas'
  readonly centreLatitudeDegrees: number
  readonly centreLongitudeDegrees: number
  readonly radiusKm: number
  readonly topDepthKm: number | null
  readonly bottomDepthKm: number | null
  readonly gradeMassFraction: number | null
  readonly remainingReserveKg: number | null
  readonly initialReserveKg: number | null
  readonly requiresSubterranean: boolean | null
  readonly surveyTier: 'None' | 'CoarseOrbital' | 'DetailedOrbital' | 'Prospected'
  readonly confidence: number
  readonly evidence: string
  readonly qualification: string
}

export type EnvironmentalReservoirView = {
  readonly reservoirId: string
  readonly name: string
  readonly commodityId: string
  readonly phase: 'Solid' | 'Liquid' | 'Gas'
  readonly maxRateKgPerHourPerUnit: number
  readonly localDensityKgPerCubicMetre: number | null
  readonly partialPressurePa: number | null
  readonly localDepthKm: number | null
  readonly evidence: string
  readonly source: string
  readonly qualification: string
}

export type ResourceSurveyOrderView = {
  readonly orderId: string
  readonly observerId: string
  readonly systemId: string
  readonly bodyId: string
  readonly kind: 'OrbitalCoarseScan' | 'OrbitalDetailedScan' | 'SurfaceProspect'
  readonly latitudeDegrees: number | null
  readonly longitudeDegrees: number | null
  readonly targetDepositId: string | null
  readonly startedAtTicks: string
  readonly completesAtTicks: string
}

export type ExtractionSiteView = {
  readonly entityId: string
  readonly systemId: string
  readonly bodyId: string
  readonly ownerId: string
  readonly mode: 'SolidExcavation' | 'LiquidPumping' | 'GasCollection'
  readonly commodityId: string
  readonly targetDepositId: string | null
  readonly nominalRateKgPerHour: number
  readonly effectiveRateKgPerHour: number
  readonly storageCapacityKg: number
  readonly storedOutputKg: number
  readonly remainingDepositKg: number | null
  readonly enabled: boolean
  readonly bottleneck: string
  readonly statusMessage: string | null
  readonly nextCausalTick: string | null
}

export type BodyResourcesView = {
  readonly instanceId: string
  readonly revision: number
  readonly systemId: string
  readonly bodyId: string
  readonly mode: string
  readonly observerId: string
  readonly atTicks: string
  readonly bodySurveyLevel: 'None' | 'OrbitalCoarse' | 'OrbitalDetailed'
  readonly surveyRevision: number
  readonly deposits: readonly ProjectedDepositView[]
  readonly environmentalReservoirs: readonly EnvironmentalReservoirView[]
  readonly activeSurveyOrders: readonly ResourceSurveyOrderView[]
  readonly extractionSites: readonly ExtractionSiteView[]
}

export type EconomyMutationView = {
  readonly instanceId: string
  readonly revision: number
  readonly resources: BodyResourcesView
  readonly startedOrder?: ResourceSurveyOrderView | null
  readonly configuredSite?: ExtractionSiteView | null
}

export type EmpireEconomySummaryView = {
  readonly totalSystems: number
  readonly totalBodies: number
  readonly totalFacilities: number
  readonly totalExtractionSites: number
  readonly totalPopulation: number
  readonly totalPowerGeneratedKw: number
  readonly totalPowerDemandedKw: number
  readonly activeTransportOrders: number
  readonly activeCorridors: number
  readonly activeSpaceportTransfers: number
  readonly activeResearchOrders: number
  readonly bottleneckCount: number
  readonly unlockedTechCount: number
  readonly totalTechCount: number
}

export type CommodityBalanceEntryView = {
  readonly commodityId: string
  readonly commodityName: string
  readonly phase: string
  readonly totalStoredKg: number
  readonly netRateKgPerDay: number
  readonly daysOfSupply: number | null
  readonly status: 'Surplus' | 'Balanced' | 'Deficit' | 'Exhausted' | string
}

export type FacilitySummaryRowView = {
  readonly facilityId: string
  readonly name: string
  readonly environmentKind: string
  readonly operationalState: string
  readonly throughputFactor: number
  readonly powerGeneratedKw: number
  readonly powerDemandedKw: number
  readonly laborAvailable: number
  readonly laborUsed: number
  readonly population: number
  readonly primaryBottleneck: string
}

export type BodyEconomyEntryView = {
  readonly systemId: string
  readonly bodyId: string
  readonly isOrbital: boolean
  readonly facilityCount: number
  readonly extractionSiteCount: number
  readonly population: number
  readonly powerGeneratedKw: number
  readonly powerDemandedKw: number
  readonly bottleneckCount: number
  readonly primaryBottleneck: string
  readonly facilities: readonly FacilitySummaryRowView[]
}

export type EconomyAlertView = {
  readonly severity: 'Critical' | 'Warning' | 'Info' | string
  readonly systemId: string
  readonly bodyId: string
  readonly isOrbital: boolean
  readonly facilityId: string | null
  readonly facilityName: string
  readonly category: string
  readonly message: string
}

export type EconomyOverviewSnapshotView = {
  readonly atTicks: number
  readonly empire: EmpireEconomySummaryView
  readonly commodities: readonly CommodityBalanceEntryView[]
  readonly bodies: readonly BodyEconomyEntryView[]
  readonly alerts: readonly EconomyAlertView[]
}

export type EconomyOverviewView = {
  readonly instanceId: string
  readonly revision: number
  readonly mode: string
  readonly observerId: string
  readonly atTicks: string
  readonly summary: EconomyOverviewSnapshotView
}

export type CommodityQuantityView = {
  readonly commodityId: string
  readonly massKg: number
}

export type StoragePoolCapacityView = {
  readonly form: string
  readonly maxMassKg: number
  readonly maxVolumeM3: number
}

export type FacilityModuleBlueprintView = {
  readonly blueprintId: string
  readonly name: string
  readonly summary: string
  readonly capabilityTags: readonly string[]
  readonly allowedEnvironments: readonly string[]
  readonly powerGenerationKw: number
  readonly powerDemandKw: number
  readonly laborDemand: number
  readonly constructionWorkRatePerHour: number
  readonly addedStorage: readonly StoragePoolCapacityView[]
  readonly constructionBom: readonly CommodityQuantityView[]
  readonly constructionWorkHours: number
}

export type ProductionRecipeView = {
  readonly recipeId: string
  readonly name: string
  readonly requiredCapability: string
  readonly inputs: readonly CommodityQuantityView[]
  readonly outputs: readonly CommodityQuantityView[]
  readonly tailingsKg: number
  readonly baseDurationHours: number
  readonly powerDemandKw: number
  readonly laborDemand: number
  readonly requiredTechId?: string | null
}

export type EconomyCatalogView = {
  readonly materials: readonly EconomyCommodityView[]
  readonly moduleBlueprints: readonly FacilityModuleBlueprintView[]
  readonly recipes: readonly ProductionRecipeView[]
}

export type InstalledFacilityModuleView = {
  readonly moduleId: string
  readonly blueprintId: string
  readonly scale: number
  readonly enabled: boolean
  readonly state: string
}

export type ProductionOrderView = {
  readonly orderId: string
  readonly recipeId: string
  readonly priority: number
  readonly mode: string
  readonly remainingBatches: number | null
  readonly enabled: boolean
  readonly completedBatches: number
}

export type EvaluatedOrderStateView = {
  readonly orderId: string
  readonly recipeId: string
  readonly utilization: number
  readonly batchesPerHour: number
  readonly bottleneck: string
  readonly statusMessage: string
}

export type ConstructionProjectView = {
  readonly projectId: string
  readonly blueprintId: string
  readonly targetModuleId: string | null
  readonly completesFacility: boolean
  readonly requiredMaterials: readonly CommodityQuantityView[]
  readonly deliveredMaterials: readonly CommodityQuantityView[]
  readonly totalWorkHours: number
  readonly completedWorkHours: number
  readonly state: string
}

export type EvaluatedConstructionStateView = {
  readonly projectId: string
  readonly blueprintId: string
  readonly materialFraction: number
  readonly workFraction: number
  readonly workRatePerHour: number
  readonly bottleneck: string
  readonly statusMessage: string
}

export type StoragePoolUsageView = {
  readonly form: string
  readonly usedMassKg: number
  readonly maxMassKg: number
  readonly usedVolumeM3: number
  readonly maxVolumeM3: number
}

export type CommodityStockView = {
  readonly commodityId: string
  readonly storedKg: number
  readonly reservedKg: number
  readonly availableKg: number
}

export type FacilityView = {
  readonly facilityId: string
  readonly systemId: string
  readonly bodyId: string
  readonly ownerId: string
  readonly name: string
  readonly environmentKind: string
  readonly operationalState: string
  readonly seedWorkforceCapacity: number
  readonly lastMaterializedTicks: string
  readonly powerGeneratedKw: number
  readonly powerDemandedKw: number
  readonly laborAvailable: number
  readonly laborUsed: number
  readonly overallThroughputFactor: number
  readonly primaryBottleneck: string
  readonly nextCausalTick: string | null
  readonly modules: readonly InstalledFacilityModuleView[]
  readonly orders: readonly ProductionOrderView[]
  readonly evaluatedOrders: readonly EvaluatedOrderStateView[]
  readonly constructionQueue: readonly ConstructionProjectView[]
  readonly activeConstruction: EvaluatedConstructionStateView | null
  readonly storagePools: readonly StoragePoolUsageView[]
  readonly stocks: readonly CommodityStockView[]
}

export type BodyFacilitiesView = {
  readonly instanceId: string
  readonly revision: number
  readonly systemId: string
  readonly bodyId: string
  readonly atTicks: string
  readonly facilities: readonly FacilityView[]
}

export type FacilityMutationView = {
  readonly instanceId: string
  readonly revision: number
  readonly bodyFacilities: BodyFacilitiesView
  readonly facility?: FacilityView | null
}

export type CargoCarrierView = {
  readonly entityId: string
  readonly label: string
  readonly kind: string
  readonly domain: string
  readonly maxMassKg: number
  readonly storedMassKg: number
  readonly stocks: readonly CommodityStockView[]
}

export type TransportOrderView = {
  readonly orderId: string
  readonly ownerId: string
  readonly systemId: string
  readonly bodyId: string
  readonly domain: string
  readonly carrierEntityId: string
  readonly originFacilityId: string
  readonly destinationFacilityId: string
  readonly commodityId: string
  readonly targetMassKg: number
  readonly repeat: boolean
  readonly state: string
  readonly reservedMassKg: number
  readonly loadedMassKg: number
  readonly tripsCompleted: number
  readonly totalDeliveredKg: number
  readonly statusMessage: string | null
  readonly actionCompletesAtTicks: string | null
}

export type InfrastructureLinkView = {
  readonly linkId: string
  readonly systemId: string
  readonly bodyId: string
  readonly ownerId: string
  readonly kind: string
  readonly fromFacilityId: string
  readonly toFacilityId: string
  readonly fromLatitudeDegrees: number
  readonly fromLongitudeDegrees: number
  readonly toLatitudeDegrees: number
  readonly toLongitudeDegrees: number
  readonly lengthKm: number
  readonly speedBonusFactor: number
  readonly powerTransferCapacityKw: number
  readonly throughputKgPerSecond?: number
  readonly commodityId?: string | null
  readonly powerDemandKw?: number
  readonly totalTransferredKg?: number
}

export type SurfaceToOrbitTransferView = {
  readonly transferId: string
  readonly ownerId: string
  readonly systemId: string
  readonly surfaceBodyId: string
  readonly surfaceFacilityId: string
  readonly orbitalBodyId: string
  readonly orbitalFacilityId: string
  readonly isAscent: boolean
  readonly commodityId: string
  readonly massKg: number
  readonly requiredDeltaVMps: number
  readonly propellantConsumedKg: number
  readonly launchedAtTicks: string
  readonly arrivesAtTicks: string
  readonly state: string
  readonly statusMessage: string | null
}

export type SurfaceToOrbitEstimateView = {
  readonly isFeasible: boolean
  readonly reason: string
  readonly surfaceGravityMps2: number
  readonly surfacePressureBar: number
  readonly orbitalVelocityMps: number
  readonly requiredDeltaVMps: number
  readonly requiredPropellantKg: number
  readonly durationSeconds: number
  readonly maxPayloadKg: number
}

export type SpacecraftCargoView = {
  readonly shipId: string
  readonly systemId: string
  readonly ownerId: string
  readonly dockedFacilityId?: string | null
  readonly cargoHold: {
    readonly stocks?: readonly CommodityStockView[]
  }
}

export type ResupplyPolicyView = {
  readonly policyId: string
  readonly ownerId: string
  readonly systemId: string
  readonly bodyId: string
  readonly sourceFacilityId: string
  readonly destinationFacilityId: string
  readonly commodityId: string
  readonly minStockKg: number
  readonly targetStockKg: number
  readonly domain: string
  readonly preferredCarrierEntityId?: string | null
  readonly enabled: boolean
}

export type ScheduledCorridorServiceView = {
  readonly serviceId: string
  readonly ownerId: string
  readonly systemId: string
  readonly bodyId: string
  readonly domain: string
  readonly originFacilityId: string
  readonly destinationFacilityId: string
  readonly commodityId: string
  readonly vehicleCount: number
  readonly capacityPerVehicleKg: number
  readonly roundTripSeconds: number
  readonly transferSeconds: number
  readonly active: boolean
  readonly tripsCompleted: number
  readonly totalDeliveredKg: number
  readonly statusMessage: string | null
  readonly nextDeliveryTicks: string | null
}

export type BodyLogisticsView = {
  readonly instanceId: string
  readonly revision: number
  readonly systemId: string
  readonly bodyId: string
  readonly atTicks: string
  readonly carriers: readonly CargoCarrierView[]
  readonly transportOrders: readonly TransportOrderView[]
  readonly infrastructureLinks: readonly InfrastructureLinkView[]
  readonly surfaceToOrbitTransfers: readonly SurfaceToOrbitTransferView[]
  readonly spacecraftCargo: readonly SpacecraftCargoView[]
  readonly resupplyPolicies: readonly ResupplyPolicyView[]
  readonly corridorServices: readonly ScheduledCorridorServiceView[]
}

export type LogisticsMutationView = {
  readonly instanceId: string
  readonly revision: number
  readonly logistics: BodyLogisticsView
  readonly order?: TransportOrderView | null
  readonly link?: InfrastructureLinkView | null
  readonly surfaceToOrbit?: SurfaceToOrbitTransferView | null
  readonly spacecraftCargo?: SpacecraftCargoView | null
  readonly resupplyPolicy?: ResupplyPolicyView | null
  readonly corridorService?: ScheduledCorridorServiceView | null
  readonly transferredKg?: number
}

export type PopulationCohortView = {
  readonly cohortId: string
  readonly ownerId: string
  readonly systemId: string
  readonly bodyId: string
  readonly settlementFacilityId: string
  readonly count: number
  readonly skillTier: string
  readonly notes?: string | null
}

export type SettlementSupportStatusView = {
  readonly facilityId: string
  readonly facilityName: string
  readonly totalPopulation: number
  readonly generalCount: number
  readonly technicianCount: number
  readonly engineerCount: number
  readonly bedCapacity: number
  readonly servicesCapacity: number
  readonly environmentMode: string
  readonly waterConsumptionKgPerDay: number
  readonly oxygenConsumptionKgPerDay: number
  readonly consumablesConsumptionKgPerDay: number
  readonly waterDaysOfSupply: number | null
  readonly oxygenDaysOfSupply: number | null
  readonly consumablesDaysOfSupply: number | null
  readonly serviceSatisfaction: number
  readonly lifeSupportHealth: number
  readonly effectiveWorkforceEfficiency: number
  readonly effectiveLaborOutput: number
  readonly primaryIssue: string
  readonly bottleneckFlag: string
}

export type FacilityWorkforceAllocationView = {
  readonly facilityId: string
  readonly facilityName: string
  readonly priority: number
  readonly laborDemanded: number
  readonly laborAllocated: number
  readonly allocationRatio: number
  readonly usesPopulationCohorts: boolean
}

export type PassengerTransferView = {
  readonly transferId: string
  readonly ownerId: string
  readonly systemId: string
  readonly originBodyId: string
  readonly originFacilityId: string
  readonly destinationBodyId: string
  readonly destinationFacilityId: string
  readonly skillTier: string
  readonly count: number
  readonly departedAtTicks: string
  readonly arrivesAtTicks: string
  readonly state: string
  readonly statusMessage: string | null
}

export type BodyPopulationView = {
  readonly instanceId: string
  readonly revision: number
  readonly systemId: string
  readonly bodyId: string
  readonly atTicks: string
  readonly totalPopulation: number
  readonly cohorts: readonly PopulationCohortView[]
  readonly settlements: readonly SettlementSupportStatusView[]
  readonly workforceAllocations: readonly FacilityWorkforceAllocationView[]
  readonly passengerTransfers: readonly PassengerTransferView[]
}

export type PopulationMutationView = {
  readonly instanceId: string
  readonly revision: number
  readonly population: BodyPopulationView
  readonly passengerTransfer?: PassengerTransferView | null
}

export type TechnologyNodeView = {
  readonly techId: string
  readonly name: string
  readonly tier: number
  readonly researchPointsRequired: number
  readonly prerequisiteTechIds: readonly string[]
  readonly summary: string
  readonly unlocks: readonly string[]
}

export type ResearchOrderView = {
  readonly orderId: string
  readonly observerId: string
  readonly systemId: string
  readonly bodyId: string
  readonly labFacilityId: string
  readonly techId: string
  readonly requiredPoints: number
  readonly completedPoints: number
  readonly ratePointsPerHour: number
  readonly completed: boolean
  readonly statusMessage: string | null
  readonly completesAtTicks: string | null
}

export type EngineeringExplanationView = {
  readonly topic: string
  readonly whatItIs: string
  readonly whyItMatters: string
  readonly systemImpact: string
}

export type ComponentDesignView = {
  readonly designId: string
  readonly revision: number
  readonly family: string
  readonly ownerId: string
  readonly name: string
  readonly status: string
  readonly parameters: Record<string, number>
  readonly derivedMetrics: Record<string, number>
  readonly billOfMaterials: readonly { readonly commodityId: string; readonly massKg: number }[]
  readonly manufacturingWorkHours: number
  readonly requiredTechIds: readonly string[]
  readonly validationIssues: readonly string[]
  readonly explanations: readonly EngineeringExplanationView[]
}

export type AssemblyDesignView = {
  readonly assemblyId: string
  readonly revision: number
  readonly kind: string
  readonly ownerId: string
  readonly name: string
  readonly components: readonly { readonly slotName: string; readonly designId: string; readonly revision: number }[]
  readonly dryMassKg: number
  readonly payloadCapacityKg: number
  readonly powerBalanceKw: number
  readonly primaryPerformanceValue: number
  readonly primaryPerformanceUnit: string
  readonly totalBom: readonly { readonly commodityId: string; readonly massKg: number }[]
  readonly assemblyWorkHours: number
}

export type ManufacturedHardwareView = {
  readonly itemId: string
  readonly ownerId: string
  readonly systemId: string
  readonly bodyId: string
  readonly facilityId: string
  readonly designId: string
  readonly revision: number
  readonly family: string
  readonly designName: string
  readonly pinnedMetrics: Record<string, number>
  readonly installedOnId?: string | null
}

export type EngineeringStateView = {
  readonly instanceId: string
  readonly revision: number
  readonly atTicks: string
  readonly technologyGraph: readonly TechnologyNodeView[]
  readonly unlockedTechIds: readonly string[]
  readonly researchOrders: readonly ResearchOrderView[]
  readonly researchLabs: readonly { readonly facilityId: string; readonly name: string; readonly busy: boolean }[]
  readonly componentDesigns: readonly ComponentDesignView[]
  readonly assemblyDesigns: readonly AssemblyDesignView[]
  readonly manufacturedHardware: readonly ManufacturedHardwareView[]
}

export type EngineeringMutationView = {
  readonly instanceId: string
  readonly revision: number
  readonly state: EngineeringStateView
  readonly design?: ComponentDesignView | null
  readonly assembly?: AssemblyDesignView | null
  readonly hardware?: ManufacturedHardwareView | null
  readonly researchOrder?: ResearchOrderView | null
}

export const shellApi = {
  getState: (signal?: AbortSignal) => getJson<ShellStateView>('/api/shell/state', signal),
  listCheckpoints: (campaignId: string, signal?: AbortSignal) =>
    getJson<CheckpointList>(`/api/campaigns/${encodeURIComponent(campaignId)}/checkpoints`, signal),
  setForeground: (family: CampaignFamily, campaignId: string) =>
    postJson<ShellForegroundSelection>('/api/shell/foreground', { family, campaignId }),
  queryGalaxyBounds: (
    mode: UniverseMode,
    observerId: string,
    bounds: { minX: number; minY: number; minZ: number; maxX: number; maxY: number; maxZ: number },
    limit = 200,
    cursor?: string | null,
    includeSummary = false,
    signal?: AbortSignal,
  ) => {
    const qs = new URLSearchParams({
      mode,
      observerId,
      minX: String(bounds.minX),
      minY: String(bounds.minY),
      minZ: String(bounds.minZ),
      maxX: String(bounds.maxX),
      maxY: String(bounds.maxY),
      maxZ: String(bounds.maxZ),
      limit: String(limit),
      includeSummary: includeSummary ? 'true' : 'false',
    })
    if (cursor) qs.set('cursor', cursor)
    return getJson<GalaxyPage & { truncated?: boolean }>(`/api/universe/galaxy?${qs}`, signal, observerHeaders(mode))
  },
  queryNearestSystems: (
    mode: UniverseMode,
    observerId: string,
    center: Vec3,
    maxRadiusParsecs = 50,
    count = 10,
    includeSummary = false,
    signal?: AbortSignal,
  ) => {
    const qs = new URLSearchParams({
      mode,
      observerId,
      x: String(center.x),
      y: String(center.y),
      z: String(center.z),
      maxRadiusParsecs: String(maxRadiusParsecs),
      count: String(count),
      includeSummary: includeSummary ? 'true' : 'false',
    })
    return getJson<GalaxyPage>(`/api/universe/galaxy/nearest?${qs}`, signal, observerHeaders(mode))
  },
  getSeededEvents: (mode: UniverseMode, observerId: string, limit = 100, signal?: AbortSignal) => {
    const qs = new URLSearchParams({ mode, observerId, limit: String(limit) })
    return getJson<ScopedEventsPageView>(`/api/universe/events?${qs}`, signal, observerHeaders(mode))
  },
  getCampaignAssets: (mode: UniverseMode, observerId: string, signal?: AbortSignal) => {
    const qs = new URLSearchParams({ mode, observerId })
    return getJson<CampaignAssetsResponse>(`/api/universe/assets?${qs}`, signal, observerHeaders(mode))
  },
  getSystemTerrestrialSummary: (
    mode: UniverseMode,
    observerId: string,
    systemId: string,
    sector?: { readonly x: number; readonly y: number; readonly z: number },
    signal?: AbortSignal,
  ) => {
    const qs = new URLSearchParams({ systemId, mode, observerId })
    if (sector) {
      qs.set('sectorX', String(sector.x))
      qs.set('sectorY', String(sector.y))
      qs.set('sectorZ', String(sector.z))
    }
    return getJson<ScopedSystemTerrestrialSummaryResponse>(
      `/api/universe/system/planetary/summary?${qs}`,
      signal,
      observerHeaders(mode),
    )
  },
  getPlanetaryEntities: (
    mode: UniverseMode,
    observerId: string,
    systemId: string,
    bodyId: string,
    sector?: { readonly x: number; readonly y: number; readonly z: number },
    signal?: AbortSignal,
  ) => {
    const qs = new URLSearchParams({ systemId, bodyId, mode, observerId })
    if (sector) {
      qs.set('sectorX', String(sector.x))
      qs.set('sectorY', String(sector.y))
      qs.set('sectorZ', String(sector.z))
    }
    return getJson<ScopedPlanetaryEntitiesResponse>(
      `/api/universe/system/planetary/entities?${qs}`,
      signal,
      observerHeaders(mode),
    )
  },
  validatePlanetaryPlacement: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly systemId: string
      readonly bodyId: string
      readonly kind: FixtureKind
      readonly latitudeDegrees: number
      readonly longitudeDegrees: number
      readonly headingDegrees?: number
      readonly depthMetres?: number
      readonly altitudeKm?: number
      readonly mobilityProfile?: PlanetaryMobilityProfile
      readonly excludeEntityId?: string
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<PlanetaryPlacementEvaluation>(
      '/api/universe/system/planetary/validate',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  placePlanetaryEntity: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly kind: FixtureKind
      readonly latitudeDegrees: number
      readonly longitudeDegrees: number
      readonly headingDegrees?: number
      readonly depthMetres?: number
      readonly altitudeKm?: number
      readonly quantity?: number
      readonly label?: string
      readonly mobilityProfile?: PlanetaryMobilityProfile
      readonly parentOrganizationId?: string | null
      readonly notifications?: PlanetaryNotificationPreferences
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<ScopedPlanetaryEntitiesResponse>(
      '/api/universe/system/planetary/place',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  configurePlanetaryEntity: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly entityId: string
      readonly label?: string | null
      readonly quantity?: number
      readonly mobilityProfile?: PlanetaryMobilityProfile
      readonly parentOrganizationId?: string | null
      readonly notifications?: PlanetaryNotificationPreferences
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<ScopedPlanetaryEntitiesResponse>(
      '/api/universe/system/planetary/configure',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  previewPlanetaryRoute: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly systemId: string
      readonly bodyId: string
      readonly entityId: string
      readonly waypoints: readonly PlanetaryWaypoint[]
      readonly routeMode?: PlanetaryRouteMode
      readonly orderedSpeedMps?: number | null
      readonly targetDepthMetres?: number | null
      readonly targetAltitudeKm?: number | null
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<PlanetaryRoutePlan>(
      '/api/universe/system/planetary/route/preview',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  executePlanetaryOrder: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly entityId: string
      readonly operation: 'direct' | 'route' | 'update' | 'stop' | 'hold' | 'loiter' | 'cancel'
      readonly headingDegrees?: number | null
      readonly orderedSpeedMps?: number | null
      readonly targetDepthMetres?: number | null
      readonly targetAltitudeKm?: number | null
      readonly waypoints?: readonly PlanetaryWaypoint[]
      readonly routeMode?: PlanetaryRouteMode
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<ScopedPlanetaryEntitiesResponse>(
      '/api/universe/system/planetary/order',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  repositionPlanetaryEntity: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly entityId: string
      readonly latitudeDegrees: number
      readonly longitudeDegrees: number
      readonly headingDegrees?: number
      readonly depthMetres?: number
      readonly altitudeKm?: number
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<ScopedPlanetaryEntitiesResponse>(
      '/api/universe/system/planetary/reposition',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  removePlanetaryEntity: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly entityId: string
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<ScopedPlanetaryEntitiesResponse>(
      '/api/universe/system/planetary/remove',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  getEconomyMaterials: (signal?: AbortSignal) =>
    getJson<readonly EconomyCommodityView[]>('/api/universe/economy/materials', signal),
  getBodyResources: (
    mode: UniverseMode,
    observerId: string,
    systemId: string,
    bodyId: string,
    sectorHint?: { readonly x: number; readonly y: number; readonly z: number },
    location?: { readonly latitudeDegrees: number; readonly longitudeDegrees: number; readonly heightKm?: number } | null,
    signal?: AbortSignal,
  ) => {
    const params = new URLSearchParams({ systemId, bodyId, mode, observerId })
    if (sectorHint) {
      params.set('sectorX', String(sectorHint.x))
      params.set('sectorY', String(sectorHint.y))
      params.set('sectorZ', String(sectorHint.z))
    }
    if (location) {
      params.set('latitudeDegrees', String(location.latitudeDegrees))
      params.set('longitudeDegrees', String(location.longitudeDegrees))
      if (location.heightKm != null) params.set('heightKm', String(location.heightKm))
    }
    return getJson<BodyResourcesView>(`/api/universe/economy/resources?${params.toString()}`, signal, observerHeaders(mode))
  },
  startResourceSurvey: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly kind: 'OrbitalCoarseScan' | 'OrbitalDetailedScan' | 'SurfaceProspect'
      readonly latitudeDegrees?: number
      readonly longitudeDegrees?: number
      readonly targetDepositId?: string
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<EconomyMutationView>(
      '/api/universe/economy/survey/start',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  configureExtractor: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly entityId: string
      readonly modeKind: 'SolidExcavation' | 'LiquidPumping' | 'GasCollection'
      readonly commodityId: string
      readonly targetDepositId?: string | null
      readonly nominalRateKgPerHour: number
      readonly storageCapacityKg: number
      readonly enabled?: boolean
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<EconomyMutationView>(
      '/api/universe/economy/extractor/configure',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  getEconomyCatalog: (signal?: AbortSignal) =>
    getJson<EconomyCatalogView>('/api/universe/economy/catalog', signal),
  getBodyFacilities: (
    mode: UniverseMode,
    observerId: string,
    systemId: string,
    bodyId: string,
    sectorHint?: { readonly x: number; readonly y: number; readonly z: number },
    signal?: AbortSignal,
  ) => {
    const params = new URLSearchParams({ systemId, bodyId, mode, observerId })
    if (sectorHint) {
      params.set('sectorX', String(sectorHint.x))
      params.set('sectorY', String(sectorHint.y))
      params.set('sectorZ', String(sectorHint.z))
    }
    return getJson<BodyFacilitiesView>(`/api/universe/economy/facilities?${params.toString()}`, signal, observerHeaders(mode))
  },
  initializeFacility: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly entityId?: string | null
      readonly name?: string | null
      readonly starterModuleBlueprints?: readonly string[]
      readonly seedWorkforceCapacity?: number
      readonly startOperational?: boolean
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<FacilityMutationView>(
      '/api/universe/economy/facilities/initialize',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  queueFacilityModule: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly facilityId: string
      readonly blueprintId: string
      readonly scale?: number
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<FacilityMutationView>(
      '/api/universe/economy/facilities/module/queue',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  setFacilityOrder: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly facilityId: string
      readonly recipeId: string
      readonly priority?: number
      readonly orderMode?: 'Continuous' | 'FixedBatches'
      readonly targetBatches?: number | null
      readonly enabled?: boolean
      readonly existingOrderId?: string | null
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<FacilityMutationView>(
      '/api/universe/economy/facilities/order/set',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  removeFacilityOrder: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly facilityId: string
      readonly orderId: string
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<FacilityMutationView>(
      '/api/universe/economy/facilities/order/remove',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  getBodyLogistics: (
    mode: UniverseMode,
    observerId: string,
    systemId: string,
    bodyId: string,
    sectorHint?: { readonly x: number; readonly y: number; readonly z: number },
    signal?: AbortSignal,
  ) => {
    const params = new URLSearchParams({ systemId, bodyId, mode, observerId })
    if (sectorHint) {
      params.set('sectorX', String(sectorHint.x))
      params.set('sectorY', String(sectorHint.y))
      params.set('sectorZ', String(sectorHint.z))
    }
    return getJson<BodyLogisticsView>(`/api/universe/economy/logistics?${params.toString()}`, signal, observerHeaders(mode))
  },
  assignHaulOrder: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly carrierEntityId: string
      readonly originFacilityId: string
      readonly destinationFacilityId: string
      readonly commodityId: string
      readonly targetMassKg: number
      readonly repeat?: boolean
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/logistics/haul',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  cancelHaulOrder: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly orderId: string
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/logistics/cancel',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  buildInfrastructure: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly kind: 'GradedRoad' | 'PowerConduit' | 'Pipeline' | 'Conveyor'
      readonly fromFacilityId: string
      readonly toFacilityId: string
      readonly commodityId?: string
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/infrastructure/build',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  estimateSurfaceToOrbit: (
    mode: UniverseMode,
    observerId: string,
    systemId: string,
    surfaceBodyId: string,
    payloadMassKg: number,
    isAscent: boolean,
    sectorHint?: { readonly x: number; readonly y: number; readonly z: number } | null,
    signal?: AbortSignal,
  ) => {
    const qs = new URLSearchParams({
      systemId,
      surfaceBodyId,
      payloadMassKg: String(payloadMassKg),
      isAscent: String(isAscent),
      mode,
      observerId,
    })
    if (sectorHint) {
      qs.set('sectorX', String(sectorHint.x))
      qs.set('sectorY', String(sectorHint.y))
      qs.set('sectorZ', String(sectorHint.z))
    }
    return getJson<SurfaceToOrbitEstimateView>(`/api/universe/economy/spaceport/estimate?${qs}`, signal, observerHeaders(mode))
  },
  launchSurfaceToOrbit: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly surfaceBodyId: string
      readonly surfaceFacilityId: string
      readonly orbitalBodyId: string
      readonly orbitalFacilityId: string
      readonly isAscent: boolean
      readonly commodityId: string
      readonly massKg: number
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/spaceport/transfer',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  dockSpacecraft: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly shipId: string
      readonly orbitalFacilityId: string
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/spacecraft/dock',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  undockSpacecraft: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly shipId: string
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/spacecraft/undock',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  transferSpacecraftCargo: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly shipId: string
      readonly commodityId: string
      readonly massKg: number
      readonly loadOntoShip: boolean
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/spacecraft/cargo',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  refuelSpacecraftFromDock: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly shipId: string
      readonly requestedMassKg?: number
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/spacecraft/refuel',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  setResupplyPolicy: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly sourceFacilityId: string
      readonly destinationFacilityId: string
      readonly commodityId: string
      readonly minStockKg: number
      readonly targetStockKg: number
      readonly domain: string
      readonly preferredCarrierEntityId?: string | null
      readonly enabled?: boolean
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/resupply/set',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  removeResupplyPolicy: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly policyId: string
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/resupply/remove',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  createCorridorService: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly domain: string
      readonly originFacilityId: string
      readonly destinationFacilityId: string
      readonly commodityId: string
      readonly vehicleCount: number
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/corridor/create',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  toggleCorridorService: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly serviceId: string
      readonly active: boolean
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/corridor/toggle',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  removeCorridorService: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly serviceId: string
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<LogisticsMutationView>(
      '/api/universe/economy/corridor/remove',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  getBodyPopulation: (
    mode: UniverseMode,
    observerId: string,
    systemId: string,
    bodyId: string,
    sectorHint?: { readonly x: number; readonly y: number; readonly z: number } | null,
    signal?: AbortSignal,
  ) => {
    const qs = new URLSearchParams({ systemId, bodyId, mode, observerId })
    if (sectorHint) {
      qs.set('sectorX', String(sectorHint.x))
      qs.set('sectorY', String(sectorHint.y))
      qs.set('sectorZ', String(sectorHint.z))
    }
    return getJson<BodyPopulationView>(`/api/universe/economy/population?${qs}`, signal, observerHeaders(mode))
  },
  setWorkforcePriority: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly bodyId: string
      readonly facilityId: string
      readonly priority: number
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<PopulationMutationView>(
      '/api/universe/economy/population/priority',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  relocatePopulation: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly originBodyId: string
      readonly originFacilityId: string
      readonly destinationBodyId: string
      readonly destinationFacilityId: string
      readonly skillTier: 'General' | 'Technician' | 'Engineer'
      readonly count: number
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<PopulationMutationView>(
      '/api/universe/economy/population/relocate',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  getEngineeringState: (mode: UniverseMode, observerId: string, signal?: AbortSignal) => {
    const qs = new URLSearchParams({ mode, observerId })
    return getJson<EngineeringStateView>(`/api/universe/engineering/state?${qs}`, signal, observerHeaders(mode))
  },
  previewComponentDesign: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly family: string
      readonly name: string
      readonly parameters: Record<string, number>
    },
  ) =>
    postJson<ComponentDesignView>(
      '/api/universe/engineering/preview',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  saveComponentDesign: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly family: string
      readonly name: string
      readonly parameters: Record<string, number>
      readonly existingDesignId?: string | null
      readonly requireValidated?: boolean
    },
  ) =>
    postJson<EngineeringMutationView>(
      '/api/universe/engineering/design/save',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  saveAssemblyDesign: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly kind: string
      readonly name: string
      readonly components: readonly { readonly slotName: string; readonly designId: string; readonly revision: number }[]
    },
  ) =>
    postJson<EngineeringMutationView>(
      '/api/universe/engineering/assembly/save',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  manufactureComponentDesign: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly facilityId: string
      readonly designId: string
      readonly designRevision: number
    },
  ) =>
    postJson<EngineeringMutationView>(
      '/api/universe/engineering/manufacture',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  installManufacturedHardware: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly hardwareItemId: string
      readonly targetId: string
    },
  ) =>
    postJson<EngineeringMutationView>(
      '/api/universe/engineering/install',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  startTechnologyResearch: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly labFacilityId: string
      readonly techId: string
    },
  ) =>
    postJson<EngineeringMutationView>(
      '/api/universe/engineering/research/start',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  refitSeededTorch: (
    mode: UniverseMode,
    observerId: string,
    body: {
      readonly instanceId: string
      readonly revision: number
      readonly systemId: string
      readonly shipId: string
      readonly design: { readonly jetPowerGw: number; readonly exhaustSpeedKmPerSecond: number; readonly nozzleDiameterM: number }
      readonly sectorX?: number
      readonly sectorY?: number
      readonly sectorZ?: number
    },
  ) =>
    postJson<EngineeringMutationView>(
      '/api/universe/engineering/torch/refit',
      { ...body, mode, observerId },
      observerHeaders(mode),
    ),
  getEconomySummary: (mode: UniverseMode, observerId: string, signal?: AbortSignal) => {
    const params = new URLSearchParams({ mode, observerId })
    return getJson<EconomyOverviewView>(
      `/api/universe/economy/summary?${params.toString()}`,
      signal,
      observerHeaders(mode),
    )
  },
}

export function frameFromScopedDefinition(def: ScopedSystemDefinitionWithFrame): SystemFrameBasis {
  if (def.frame) {
    return {
      anchorParsecs: def.frame.anchorParsecs,
      offsetKm: def.frame.offsetKm,
      xAxis: def.frame.xAxis,
      yAxis: def.frame.yAxis,
      zAxis: def.frame.zAxis,
      epochTicks: def.frame.epochTicks,
    }
  }
  return {
    anchorParsecs: { x: def.xParsecs, y: def.yParsecs, z: def.zParsecs },
    offsetKm: { x: 0, y: 0, z: 0 },
    xAxis: { x: 1, y: 0, z: 0 },
    yAxis: { x: 0, y: 1, z: 0 },
    zAxis: { x: 0, y: 0, z: 1 },
  }
}
