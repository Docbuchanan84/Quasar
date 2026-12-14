import { observerHeaders, type UniverseMode } from '../galaxy-lab/universeApi.ts'

export type CommandAutonomyMode = 'Manual' | 'Supervised' | 'Autonomous'
export type OperationNotificationPolicy = 'SilentLog' | 'Notify' | 'RequireDecision' | 'PauseClock'
export type OperationLifecycleState =
  | 'Draft'
  | 'Scheduled'
  | 'Active'
  | 'Suspended'
  | 'Satisfied'
  | 'Completed'
  | 'Blocked'
  | 'Cancelled'
export type OperationMissionKind =
  | 'LogisticsSupply'
  | 'IntermodalRelay'
  | 'IndustrialProduction'
  | 'FacilityConstruction'
  | 'ResourceSurvey'
  | 'PlanetaryPatrol'
  | 'OrbitalTransit'
  | 'SupportAndRescue'
  | 'OrbitalFreight'
  | 'SystemSurveySweep'
export type CourseRoutePreference = 'Fastest' | 'Efficient' | 'Direct'
export type MissionFidelityMode = 'Discrete' | 'CorridorBatch' | 'AutoEscalate'
export type OrderStepActionKind =
  | 'MoveToCoordinates'
  | 'HaulCommodity'
  | 'WaitDuration'
  | 'LoadCargo'
  | 'UnloadCargo'
  | 'SurfaceToOrbitTransfer'
  | 'RunProductionBatch'
  | 'SurveyBody'
  | 'RefuelAndService'
  | 'HoldStandby'
  | 'OrbitalCourseTransit'
  | 'DockAtFacility'
  | 'UndockFromFacility'
  | 'StartResearchProject'
export type ConditionalRuleMetric =
  | 'OriginStockLowPercent'
  | 'DestinationStorageFullPercent'
  | 'DestinationStockLowKg'
  | 'CarrierBlocked'
  | 'PowerDeficitPercent'
  | 'DistressInSystem'
  | 'PropellantLowPercent'
export type ServiceRequestKind =
  | 'MaterialShortage'
  | 'PowerSupport'
  | 'LogisticsRecovery'
  | 'DistressAndTow'
  | 'MedicalEvacuation'
  | 'SalvageRecovery'
  | 'SurveyRequest'
  | 'ConstructionSupport'

export type OperationCondition = {
  readonly kind: string
  readonly referenceId?: string | null
  readonly commodityId?: string | null
  readonly thresholdValue?: number | null
  readonly targetTicks?: number | null
  readonly description?: string | null
}

export type RelayLegState = {
  readonly sequence: number
  readonly legId: string
  readonly label: string
  readonly domain: string
  readonly fromLocationId: string
  readonly toLocationId: string
  readonly commodityId: string
  readonly estimatedThroughputKgPerDay: number
  readonly bufferStockKg: number
  readonly status: string
  readonly isBottleneck: boolean
  readonly boundOrderRef?: string | null
  readonly statusMessage?: string | null
}

export type ConditionalInterruptRule = {
  readonly ruleId: string
  readonly name: string
  readonly metric: ConditionalRuleMetric
  readonly enterThreshold: number
  readonly exitThreshold: number
  readonly cooldownSeconds: number
  readonly diversionAction: OrderStepActionKind
  readonly diversionTargetId?: string | null
  readonly commodityId?: string | null
  readonly enabled: boolean
  readonly currentlyTriggered: boolean
  readonly lastTriggeredTicks?: number | null
}

export type InterruptReturnAnchor = {
  readonly resumeStepIndex: number
  readonly reason: string
  readonly slot: 'BaseAssignment' | 'ActiveDiversion' | 'EmergencyOverride'
  readonly interruptedAtTicks: number
  readonly returnLatitudeDegrees?: number | null
  readonly returnLongitudeDegrees?: number | null
  readonly activeDiversionStepId?: string | null
}

export type QueuedOrderStep = {
  readonly stepId: string
  readonly action: OrderStepActionKind
  readonly label: string
  readonly systemId: string
  readonly bodyId?: string | null
  readonly originFacilityId?: string | null
  readonly destinationFacilityId?: string | null
  readonly commodityId?: string | null
  readonly quantityKg: number
  readonly waitDurationSeconds: number
  readonly delayBeforeStartSeconds: number
  readonly recipeId?: string | null
  readonly targetLatitudeDegrees?: number | null
  readonly targetLongitudeDegrees?: number | null
  readonly arrivalKind?: string | null
  readonly state: string
  readonly boundDomainRef?: string | null
  readonly startedAtTicks?: number | null
  readonly completesAtTicks?: number | null
  readonly statusMessage?: string | null
  readonly routePreference?: CourseRoutePreference
  readonly techId?: string | null
}

export type OrderStepShadowProjection = {
  readonly stepId: string
  readonly projectedStartTicks: number
  readonly projectedEndTicks: number
  readonly projectedDurationSeconds: number
  readonly projectedLocationLabel: string
  readonly projectedCargoMassKg: number
  readonly feasible: boolean
  readonly forecastSummary: string
  readonly warning?: string | null
  readonly projectedBodyId?: string | null
  readonly projectedDockedFacilityId?: string | null
  readonly projectedPropellantKg?: number | null
  readonly projectedPropellantCapacityKg?: number | null
}

export type AssetOrderQueue = {
  readonly queueId: string
  readonly ownerId: string
  readonly assetId: string
  readonly assetName: string
  readonly assetKind: string
  readonly systemId: string
  readonly bodyId?: string | null
  readonly parentMissionId?: string | null
  readonly organizationName: string
  readonly state: OperationLifecycleState
  readonly repeatQueue: boolean
  readonly completedCycles: number
  readonly activeStepIndex: number
  readonly notificationPolicy: OperationNotificationPolicy
  readonly steps: readonly QueuedOrderStep[]
  readonly conditionalRules: readonly ConditionalInterruptRule[]
  readonly activeInterrupt?: InterruptReturnAnchor | null
  readonly activeDiversionStep?: QueuedOrderStep | null
  readonly createdAtTicks: number
  readonly lastUpdatedTicks: number
  readonly statusMessage?: string | null
}

export type OperationMission = {
  readonly missionId: string
  readonly operationId?: string | null
  readonly ownerId: string
  readonly name: string
  readonly summary: string
  readonly kind: OperationMissionKind
  readonly organizationName: string
  readonly commanderName: string
  readonly systemId: string
  readonly bodyId?: string | null
  readonly originFacilityId?: string | null
  readonly destinationFacilityId?: string | null
  readonly commodityId?: string | null
  readonly targetMassKg: number
  readonly minStockThresholdKg: number
  readonly targetStockKg: number
  readonly priority: number
  readonly autonomyMode: CommandAutonomyMode
  readonly fidelityMode: MissionFidelityMode
  readonly notificationPolicy: OperationNotificationPolicy
  readonly state: OperationLifecycleState
  readonly allowPoolDispatch: boolean
  readonly releaseExcessOnSatisfied: boolean
  readonly activationCondition: OperationCondition
  readonly satisfactionCondition?: OperationCondition | null
  readonly dependsOnMissionIds: readonly string[]
  readonly assignedAssetIds: readonly string[]
  readonly boundOrderRefs: readonly string[]
  readonly relayLegs: readonly RelayLegState[]
  readonly deliveredMassKg: number
  readonly progressFraction: number
  readonly createdAtTicks: number
  readonly activatedAtTicks?: number | null
  readonly estimatedCompletionTicks?: number | null
  readonly completedAtTicks?: number | null
  readonly statusMessage?: string | null
  readonly recipeId?: string | null
  readonly boundCorridorServiceId?: string | null
  readonly boundResupplyPolicyId?: string | null
  readonly orbitalDestinationBodyId?: string | null
  readonly orbitalDestinationFacilityId?: string | null
  readonly routePreference?: CourseRoutePreference
}

export type CampaignOperation = {
  readonly operationId: string
  readonly ownerId: string
  readonly name: string
  readonly description: string
  readonly organizationName: string
  readonly commanderName: string
  readonly systemId: string
  readonly bodyId?: string | null
  readonly priority: number
  readonly autonomyMode: CommandAutonomyMode
  readonly notificationPolicy: OperationNotificationPolicy
  readonly state: OperationLifecycleState
  readonly missionIds: readonly string[]
  readonly createdAtTicks: number
  readonly plannedStartTicks?: number | null
  readonly estimatedCompletionTicks?: number | null
  readonly completedAtTicks?: number | null
  readonly statusMessage?: string | null
}

export type ServiceRequest = {
  readonly requestId: string
  readonly ownerId: string
  readonly kind: ServiceRequestKind
  readonly state: 'Open' | 'Claimed' | 'InProgress' | 'Fulfilled' | 'Dismissed'
  readonly title: string
  readonly details: string
  readonly systemId: string
  readonly bodyId?: string | null
  readonly sourceEntityId?: string | null
  readonly commodityId?: string | null
  readonly quantityKg: number
  readonly priority: number
  readonly isDerived: boolean
  readonly createdAtTicks: number
  readonly claimedByMissionId?: string | null
  readonly organizationName?: string | null
}

export type CommandProposal = {
  readonly proposalId: string
  readonly ownerId: string
  readonly kind: string
  readonly state: 'Pending' | 'Approved' | 'Rejected' | 'Expired'
  readonly title: string
  readonly rationale: string
  readonly organizationName: string
  readonly commanderName: string
  readonly systemId: string
  readonly bodyId?: string | null
  readonly missionId?: string | null
  readonly targetEntityId?: string | null
  readonly originFacilityId?: string | null
  readonly destinationFacilityId?: string | null
  readonly commodityId?: string | null
  readonly quantityKg: number
  readonly createdAtTicks: number
  readonly decidedAtTicks?: number | null
  readonly decisionNote?: string | null
}

export type MissionTemplate = {
  readonly templateId: string
  readonly name: string
  readonly category: string
  readonly description: string
  readonly missionKind: OperationMissionKind
  readonly defaultOrganization: string
  readonly defaultAutonomy: CommandAutonomyMode
  readonly defaultFidelity: MissionFidelityMode
  readonly defaultNotification: OperationNotificationPolicy
  readonly defaultPriority: number
  readonly defaultMinStockKg: number
  readonly defaultTargetStockKg: number
  readonly defaultTargetMassKg: number
  readonly isBuiltIn: boolean
  readonly requiredParameters: readonly string[]
  readonly defaultCommodityId?: string | null
  readonly defaultRecipeId?: string | null
}

export type OperationHistoryEntry = {
  readonly entryId: string
  readonly atTicks: number
  readonly systemId: string
  readonly bodyId?: string | null
  readonly category: string
  readonly title: string
  readonly detail: string
  readonly relatedId?: string | null
}

export type CausalBlockerHop = {
  readonly depth: number
  readonly entityKind: string
  readonly entityId: string
  readonly entityLabel: string
  readonly systemId: string
  readonly bodyId?: string | null
  readonly reasonCode: string
  readonly explanation: string
  readonly estimatedClearTicks?: number | null
}

export type CausalBlockerChain = {
  readonly chainId: string
  readonly subjectKind: string
  readonly subjectId: string
  readonly subjectLabel: string
  readonly severity: string
  readonly summary: string
  readonly hops: readonly CausalBlockerHop[]
}

export type DryRunTimelineBar = {
  readonly itemId: string
  readonly parentId: string
  readonly kind: string
  readonly label: string
  readonly organizationName: string
  readonly state: string
  readonly startTicks: number
  readonly endTicks: number
  readonly hasConflict: boolean
  readonly dependsOnIds: readonly string[]
  readonly assetIds: readonly string[]
  readonly summary: string
}

export type DryRunConflictWarning = {
  readonly conflictId: string
  readonly severity: string
  readonly kind: string
  readonly subjectId: string
  readonly subjectLabel: string
  readonly explanation: string
  readonly conflictingItemIds: readonly string[]
}

export type OperationDryRunReport = {
  readonly evaluatedAtTicks: number
  readonly operationId?: string | null
  readonly title: string
  readonly projectedCompletionTicks: number
  readonly projectedDurationHours: number
  readonly conflictCount: number
  readonly bottleneckCount: number
  readonly timelineBars: readonly DryRunTimelineBar[]
  readonly warnings: readonly DryRunConflictWarning[]
  readonly executiveSummary: string
}

export type UnifiedRegisterEntry = {
  readonly entryId: string
  readonly tier: string
  readonly domainKind: string
  readonly title: string
  readonly organizationName: string
  readonly state: string
  readonly systemId: string
  readonly bodyId?: string | null
  readonly entityId?: string | null
  readonly entityLabel?: string | null
  readonly parentId?: string | null
  readonly priority: number
  readonly progressFraction: number
  readonly startedAtTicks?: number | null
  readonly estimatedEndTicks?: number | null
  readonly statusSummary: string
  readonly isBlocked: boolean
  readonly blockerChainId?: string | null
  readonly fidelityMode?: string | null
  readonly autonomyMode?: string | null
}

export type OperationsAssetOption = {
  readonly assetId: string
  readonly name: string
  readonly kind: string
  readonly systemId: string
  readonly bodyId?: string | null
  readonly state: string
  readonly isCargoCarrier: boolean
}

export type OperationsFacilityOption = {
  readonly facilityId: string
  readonly name: string
  readonly systemId: string
  readonly bodyId: string
  readonly environmentKind: string
  readonly powerGeneratedKw: number
  readonly powerDemandedKw: number
  readonly primaryBottleneck: string
}

export type OperationsBodyOption = {
  readonly systemId: string
  readonly bodyId: string
  readonly name: string
  readonly kind: string
  readonly surveyLevel: string
  readonly hasFacilities: boolean
}

export type OperationsTechOption = {
  readonly techId: string
  readonly name: string
  readonly branch: string
  readonly costPoints: number
  readonly researched: boolean
  readonly unlocked: boolean
}

export type OperationsCatalogSnapshot = {
  readonly activeSystemIds: readonly string[]
  readonly facilities: readonly OperationsFacilityOption[]
  readonly assets: readonly OperationsAssetOption[]
  readonly commodities: readonly { readonly id: string; readonly name: string; readonly tier: string }[]
  readonly recipes: readonly { readonly recipeId: string; readonly name: string; readonly requiredCapability: string }[]
  readonly bodies?: readonly OperationsBodyOption[]
  readonly technologies?: readonly OperationsTechOption[]
}

export type OperationsWorkspaceView = {
  readonly instanceId: string
  readonly revision: number
  readonly mode: string
  readonly observerId: string
  readonly atTicks: string
  readonly pendingInboxCount: number
  readonly openRequestsCount: number
  readonly activeOperationsCount: number
  readonly activeMissionsCount: number
  readonly activeQueuesCount: number
  readonly blockedCount: number
  readonly operations: readonly CampaignOperation[]
  readonly missions: readonly OperationMission[]
  readonly orderQueues: readonly AssetOrderQueue[]
  readonly serviceRequests: readonly ServiceRequest[]
  readonly commandInbox: readonly CommandProposal[]
  readonly templates: readonly MissionTemplate[]
  readonly history: readonly OperationHistoryEntry[]
  readonly blockerChains: readonly CausalBlockerChain[]
  readonly registerEntries: readonly UnifiedRegisterEntry[]
  readonly globalForecast: OperationDryRunReport
  readonly catalog: OperationsCatalogSnapshot
}

export type EntityCapabilityTag = {
  readonly tag: string
  readonly label: string
  readonly detail: string
}

export type ContextualOrderAction = {
  readonly action: OrderStepActionKind
  readonly label: string
  readonly description: string
  readonly requiredCapability: string
  readonly available: boolean
  readonly unavailableReason?: string | null
  readonly requiresOriginFacility: boolean
  readonly requiresDestinationFacility: boolean
  readonly requiresDestinationBody: boolean
  readonly requiresCommodity: boolean
  readonly requiresQuantity: boolean
  readonly requiresRecipe: boolean
  readonly requiresCoordinates: boolean
  readonly requiresDuration: boolean
  readonly requiresRoutePreference?: boolean
  readonly requiresTech?: boolean
  readonly allowedRecipeIds?: readonly string[]
  readonly allowedTechIds?: readonly string[]
  readonly suggestedDestinationIds?: readonly string[]
  readonly unlockedByShadowState?: boolean
}

export type EntityCapabilityProfile = {
  readonly assetId: string
  readonly assetName: string
  readonly assetKind: string
  readonly systemId: string
  readonly bodyId?: string | null
  readonly currentStatus: string
  readonly maxCargoMassKg: number
  readonly currentCargoMassKg: number
  readonly capabilities: readonly EntityCapabilityTag[]
  readonly contextualActions: readonly ContextualOrderAction[]
  readonly projectedLocationLabel?: string | null
  readonly projectedDockedFacilityId?: string | null
  readonly projectedPropellantKg?: number | null
  readonly projectedPropellantCapacityKg?: number | null
  readonly stepProjections?: readonly OrderStepShadowProjection[]
}

export type OperationsMutationView = {
  readonly instanceId: string
  readonly revision: number
  readonly workspace: OperationsWorkspaceView
  readonly message?: string | null
}

async function opsRequest<T>(url: string, init?: RequestInit): Promise<T> {
  const response = await fetch(url, init)
  const text = await response.text()
  const payload = text ? (JSON.parse(text) as Record<string, unknown>) : {}
  if (!response.ok) {
    const msg = typeof payload.error === 'string' ? payload.error : `Operations API failed (${response.status}).`
    throw new Error(msg)
  }
  return payload as T
}

function opsPost<T>(url: string, body: Record<string, unknown>, mode: UniverseMode): Promise<T> {
  return opsRequest<T>(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', ...observerHeaders(mode) },
    body: JSON.stringify(body),
  })
}

export const operationsApi = {
  getWorkspace(mode: UniverseMode, observerId: string, signal?: AbortSignal): Promise<OperationsWorkspaceView> {
    const qs = new URLSearchParams({ mode, observerId })
    return opsRequest<OperationsWorkspaceView>(`/api/universe/operations/workspace?${qs.toString()}`, {
      signal,
      headers: observerHeaders(mode),
    })
  },

  runDryRun(
    mode: UniverseMode,
    observerId: string,
    operationId?: string | null,
  ): Promise<OperationDryRunReport> {
    const qs = new URLSearchParams({ mode, observerId })
    if (operationId) qs.set('operationId', operationId)
    return opsRequest<OperationDryRunReport>(`/api/universe/operations/dry-run?${qs.toString()}`, {
      headers: observerHeaders(mode),
    })
  },

  getEntityCapabilities(
    mode: UniverseMode,
    observerId: string,
    assetId: string,
    targetId?: string | null,
    signal?: AbortSignal,
  ): Promise<EntityCapabilityProfile> {
    const qs = new URLSearchParams({ mode, observerId, assetId })
    if (targetId) qs.set('targetId', targetId)
    return opsRequest<EntityCapabilityProfile>(`/api/universe/operations/capabilities?${qs.toString()}`, {
      signal,
      headers: observerHeaders(mode),
    })
  },

  getEntityCapabilitiesWithShadow(
    mode: UniverseMode,
    observerId: string,
    assetId: string,
    steps: readonly Record<string, unknown>[],
    targetId?: string | null,
    signal?: AbortSignal,
  ): Promise<EntityCapabilityProfile> {
    return opsRequest<EntityCapabilityProfile>('/api/universe/operations/capabilities', {
      method: 'POST',
      signal,
      headers: { 'Content-Type': 'application/json', ...observerHeaders(mode) },
      body: JSON.stringify({
        mode,
        observerId,
        assetId,
        targetId: targetId ?? null,
        steps,
      }),
    })
  },

  previewQueueShadow(
    mode: UniverseMode,
    observerId: string,
    systemId: string,
    bodyId: string | null,
    assetId: string,
    steps: readonly Record<string, unknown>[],
  ): Promise<{ readonly projections: readonly OrderStepShadowProjection[] }> {
    return opsPost(
      '/api/universe/operations/queue/preview',
      { mode, observerId, systemId, bodyId, assetId, steps },
      mode,
    )
  },

  postOperation(mode: UniverseMode, body: Record<string, unknown>): Promise<OperationsMutationView> {
    return opsPost('/api/universe/operations/operation', { ...body, mode }, mode)
  },

  postMission(mode: UniverseMode, body: Record<string, unknown>): Promise<OperationsMutationView> {
    return opsPost('/api/universe/operations/mission', { ...body, mode }, mode)
  },

  postQueue(mode: UniverseMode, body: Record<string, unknown>): Promise<OperationsMutationView> {
    return opsPost('/api/universe/operations/queue', { ...body, mode }, mode)
  },

  decideInbox(mode: UniverseMode, body: Record<string, unknown>): Promise<OperationsMutationView> {
    return opsPost('/api/universe/operations/inbox/decide', { ...body, mode }, mode)
  },

  postServiceRequest(mode: UniverseMode, body: Record<string, unknown>): Promise<OperationsMutationView> {
    return opsPost('/api/universe/operations/request', { ...body, mode }, mode)
  },

  postTemplate(mode: UniverseMode, body: Record<string, unknown>): Promise<OperationsMutationView> {
    return opsPost('/api/universe/operations/template', { ...body, mode }, mode)
  },

  bootstrapDemo(
    mode: UniverseMode,
    observerId: string,
    instanceId: string,
    revision: number,
  ): Promise<OperationsMutationView> {
    return opsPost(
      '/api/universe/operations/bootstrap-demo',
      { instanceId, revision, mode, observerId },
      mode,
    )
  },
}
