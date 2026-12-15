using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Autonomy envelope controlling how an organization or mission acts on plans and exceptions.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CommandAutonomyMode>))]
public enum CommandAutonomyMode
{
    Manual = 0,
    Supervised = 1,
    Autonomous = 2,
}

/// <summary>Shared notification &amp; clock-interrupt policy for orders, missions, and operations.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OperationNotificationPolicy>))]
public enum OperationNotificationPolicy
{
    SilentLog = 0,
    Notify = 1,
    RequireDecision = 2,
    PauseClock = 3,
}

/// <summary>Lifecycle state shared across Operations, Missions, and Order Queues.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OperationLifecycleState>))]
public enum OperationLifecycleState
{
    Draft = 0,
    Scheduled = 1,
    Active = 2,
    Suspended = 3,
    Satisfied = 4,
    Completed = 5,
    Blocked = 6,
    Cancelled = 7,
}

/// <summary>Objective family for CMO-style delegated missions.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OperationMissionKind>))]
public enum OperationMissionKind
{
    LogisticsSupply = 0,
    IntermodalRelay = 1,
    IndustrialProduction = 2,
    FacilityConstruction = 3,
    ResourceSurvey = 4,
    PlanetaryPatrol = 5,
    OrbitalTransit = 6,
    SupportAndRescue = 7,
    OrbitalFreight = 8,
    SystemSurveySweep = 9,
}

/// <summary>Preferred orbital trajectory optimization profile for spacecraft orders.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CourseRoutePreference>))]
public enum CourseRoutePreference
{
    Fastest = 0,
    Efficient = 1,
    Direct = 2,
}

/// <summary>Execution fidelity gear for recurring missions (discrete entities vs analytical corridors).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MissionFidelityMode>))]
public enum MissionFidelityMode
{
    Discrete = 0,
    CorridorBatch = 1,
    AutoEscalate = 2,
}

/// <summary>Event-driven activation, dependency, or satisfaction trigger kind (no per-second polling).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OperationTriggerKind>))]
public enum OperationTriggerKind
{
    Immediate = 0,
    AtTime = 1,
    AfterMissionComplete = 2,
    AfterMissionSatisfied = 3,
    InventoryBelow = 4,
    InventoryAtLeast = 5,
    EntityIdle = 6,
    ManualApproval = 7,
}

/// <summary>Aurora-style context-sensitive order step action kind.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OrderStepActionKind>))]
public enum OrderStepActionKind
{
    MoveToCoordinates = 0,
    HaulCommodity = 1,
    WaitDuration = 2,
    LoadCargo = 3,
    UnloadCargo = 4,
    SurfaceToOrbitTransfer = 5,
    RunProductionBatch = 6,
    SurveyBody = 7,
    RefuelAndService = 8,
    HoldStandby = 9,
    OrbitalCourseTransit = 10,
    DockAtFacility = 11,
    UndockFromFacility = 12,
    StartResearchProject = 13,
}

/// <summary>Execution status of one step in an asset order queue.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OrderStepState>))]
public enum OrderStepState
{
    Pending = 0,
    InProgress = 1,
    Interrupted = 2,
    Completed = 3,
    Blocked = 4,
    Skipped = 5,
    Cancelled = 6,
}

/// <summary>Priority slot in the lossless 3-tier Interrupt Stack.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InterruptSlotKind>))]
public enum InterruptSlotKind
{
    BaseAssignment = 0,
    ActiveDiversion = 1,
    EmergencyOverride = 2,
}

/// <summary>Trigger metric evaluated with enter/exit hysteresis for conditional interrupt rules.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ConditionalRuleMetric>))]
public enum ConditionalRuleMetric
{
    OriginStockLowPercent = 0,
    DestinationStorageFullPercent = 1,
    DestinationStockLowKg = 2,
    CarrierBlocked = 3,
    PowerDeficitPercent = 4,
    DistressInSystem = 5,
    PropellantLowPercent = 6,
}

/// <summary>Cross-domain demand / assistance ticket kind.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ServiceRequestKind>))]
public enum ServiceRequestKind
{
    MaterialShortage = 0,
    PowerSupport = 1,
    LogisticsRecovery = 2,
    DistressAndTow = 3,
    MedicalEvacuation = 4,
    SalvageRecovery = 5,
    SurveyRequest = 6,
    ConstructionSupport = 7,
}

/// <summary>Lifecycle status of a cross-domain service request.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ServiceRequestState>))]
public enum ServiceRequestState
{
    Open = 0,
    Claimed = 1,
    InProgress = 2,
    Fulfilled = 3,
    Dismissed = 4,
}

/// <summary>Proposal action kind surfaced in the player's Command Inbox.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CommandProposalKind>))]
public enum CommandProposalKind
{
    DispatchHaul = 0,
    EscalateCorridor = 1,
    DeaggregateCorridor = 2,
    ClaimServiceRequest = 3,
    ActivateMission = 4,
    InterruptDiversion = 5,
    ResolveAssetConflict = 6,
}

/// <summary>Resolution status of a Command Inbox proposal.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CommandProposalState>))]
public enum CommandProposalState
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Expired = 3,
}

/// <summary>Declarative event/dependency condition attached to mission activation or satisfaction.</summary>
public sealed record OperationCondition(
    OperationTriggerKind Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReferenceId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CommodityId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ThresholdValue = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? TargetTicks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null);

/// <summary>One leg in a multi-domain intermodal relay chain (e.g., Land Rover -&gt; Spaceport Shuttle -&gt; Orbital Freighter).</summary>
public sealed record RelayLegState(
    int Sequence,
    string LegId,
    string Label,
    TransportDomain Domain,
    string FromLocationId,
    string ToLocationId,
    string CommodityId,
    double EstimatedThroughputKgPerDay,
    double BufferStockKg,
    string Status,
    bool IsBottleneck,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BoundOrderRef = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StatusMessage = null);

/// <summary>Hysteresis-gated conditional interrupt rule attached to an asset queue or mission.</summary>
public sealed record ConditionalInterruptRule(
    string RuleId,
    string Name,
    ConditionalRuleMetric Metric,
    double EnterThreshold,
    double ExitThreshold,
    int CooldownSeconds,
    OrderStepActionKind DiversionAction,
    string? DiversionTargetId = null,
    string? CommodityId = null,
    bool Enabled = true,
    bool CurrentlyTriggered = false,
    long? LastTriggeredTicks = null);

/// <summary>Saved execution anchor allowing lossless resumption after an interrupt diversion completes.</summary>
public sealed record InterruptReturnAnchor(
    int ResumeStepIndex,
    string Reason,
    InterruptSlotKind Slot,
    long InterruptedAtTicks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ReturnLatitudeDegrees = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ReturnLongitudeDegrees = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActiveDiversionStepId = null);

/// <summary>Projected Aurora-style future state for one step in an asset order queue.</summary>
public sealed record OrderStepShadowProjection(
    string StepId,
    long ProjectedStartTicks,
    long ProjectedEndTicks,
    double ProjectedDurationSeconds,
    string ProjectedLocationLabel,
    double ProjectedCargoMassKg,
    bool Feasible,
    string ForecastSummary,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Warning = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProjectedBodyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProjectedDockedFacilityId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ProjectedPropellantKg = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ProjectedPropellantCapacityKg = null);

/// <summary>Single step in an Aurora-style asset order sequence.</summary>
public sealed record QueuedOrderStep(
    string StepId,
    OrderStepActionKind Action,
    string Label,
    string SystemId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BodyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OriginFacilityId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DestinationFacilityId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CommodityId = null,
    double QuantityKg = 0.0,
    int WaitDurationSeconds = 0,
    int DelayBeforeStartSeconds = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RecipeId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? TargetLatitudeDegrees = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? TargetLongitudeDegrees = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ArrivalKind = null,
    OrderStepState State = OrderStepState.Pending,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BoundDomainRef = null,
    long? StartedAtTicks = null,
    long? CompletesAtTicks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StatusMessage = null,
    CourseRoutePreference RoutePreference = CourseRoutePreference.Fastest,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TechId = null);

/// <summary>Asset-level Aurora order queue with repeat cycles, lossless interrupt stack, and conditional rules.</summary>
public sealed record AssetOrderQueue(
    string QueueId,
    string OwnerId,
    string AssetId,
    string AssetName,
    string AssetKind,
    string SystemId,
    string? BodyId,
    string? ParentMissionId,
    string OrganizationName,
    OperationLifecycleState State,
    bool RepeatQueue,
    int CompletedCycles,
    int ActiveStepIndex,
    OperationNotificationPolicy NotificationPolicy,
    ImmutableArray<QueuedOrderStep> Steps,
    ImmutableArray<ConditionalInterruptRule> ConditionalRules,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InterruptReturnAnchor? ActiveInterrupt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] QueuedOrderStep? ActiveDiversionStep = null,
    long CreatedAtTicks = 0,
    long LastUpdatedTicks = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StatusMessage = null);

/// <summary>CMO-style objective-driven Mission coordinating assets, relay legs, fidelity, and autonomy.</summary>
public sealed record OperationMission(
    string MissionId,
    string? OperationId,
    string OwnerId,
    string Name,
    string Summary,
    OperationMissionKind Kind,
    string OrganizationName,
    string CommanderName,
    string SystemId,
    string? BodyId,
    string? OriginFacilityId,
    string? DestinationFacilityId,
    string? CommodityId,
    double TargetMassKg,
    double MinStockThresholdKg,
    double TargetStockKg,
    int Priority,
    CommandAutonomyMode AutonomyMode,
    MissionFidelityMode FidelityMode,
    OperationNotificationPolicy NotificationPolicy,
    OperationLifecycleState State,
    bool AllowPoolDispatch,
    bool ReleaseExcessOnSatisfied,
    OperationCondition ActivationCondition,
    OperationCondition? SatisfactionCondition,
    ImmutableArray<string> DependsOnMissionIds,
    ImmutableArray<string> AssignedAssetIds,
    ImmutableArray<string> BoundOrderRefs,
    ImmutableArray<RelayLegState> RelayLegs,
    double DeliveredMassKg = 0.0,
    double ProgressFraction = 0.0,
    long CreatedAtTicks = 0,
    long? ActivatedAtTicks = null,
    long? EstimatedCompletionTicks = null,
    long? CompletedAtTicks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StatusMessage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RecipeId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BoundCorridorServiceId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BoundResupplyPolicyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OrbitalDestinationBodyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OrbitalDestinationFacilityId = null,
    CourseRoutePreference RoutePreference = CourseRoutePreference.Fastest);

/// <summary>Top-level CMO Operations Planner campaign coordinating multiple dependent missions.</summary>
public sealed record CampaignOperation(
    string OperationId,
    string OwnerId,
    string Name,
    string Description,
    string OrganizationName,
    string CommanderName,
    string SystemId,
    string? BodyId,
    int Priority,
    CommandAutonomyMode AutonomyMode,
    OperationNotificationPolicy NotificationPolicy,
    OperationLifecycleState State,
    ImmutableArray<string> MissionIds,
    long CreatedAtTicks,
    long? PlannedStartTicks = null,
    long? EstimatedCompletionTicks = null,
    long? CompletedAtTicks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StatusMessage = null);

/// <summary>Cross-domain demand or emergency ticket emitted by systems or filed manually by the player.</summary>
public sealed record ServiceRequest(
    string RequestId,
    string OwnerId,
    ServiceRequestKind Kind,
    ServiceRequestState State,
    string Title,
    string Details,
    string SystemId,
    string? BodyId,
    string? SourceEntityId,
    string? CommodityId,
    double QuantityKg,
    int Priority,
    bool IsDerived,
    long CreatedAtTicks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ClaimedByMissionId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OrganizationName = null);

/// <summary>Actionable dispatch recommendation surfaced in the player's Command Inbox (especially mobile-friendly).</summary>
public sealed record CommandProposal(
    string ProposalId,
    string OwnerId,
    CommandProposalKind Kind,
    CommandProposalState State,
    string Title,
    string Rationale,
    string OrganizationName,
    string CommanderName,
    string SystemId,
    string? BodyId,
    string? MissionId,
    string? TargetEntityId,
    string? OriginFacilityId,
    string? DestinationFacilityId,
    string? CommodityId,
    double QuantityKg,
    long CreatedAtTicks,
    long? DecidedAtTicks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DecisionNote = null);

/// <summary>Reusable parameterized Mission/SOP template applicable across Luna, Mars, Europa, or generated worlds.</summary>
public sealed record MissionTemplate(
    string TemplateId,
    string Name,
    string Category,
    string Description,
    OperationMissionKind MissionKind,
    string DefaultOrganization,
    CommandAutonomyMode DefaultAutonomy,
    MissionFidelityMode DefaultFidelity,
    OperationNotificationPolicy DefaultNotification,
    int DefaultPriority,
    double DefaultMinStockKg,
    double DefaultTargetStockKg,
    double DefaultTargetMassKg,
    bool IsBuiltIn,
    ImmutableArray<string> RequiredParameters,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DefaultCommodityId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DefaultRecipeId = null);

/// <summary>Causal audit trail entry recording dispatches, interruptions, resumptions, approvals, and completions.</summary>
public sealed record OperationHistoryEntry(
    string EntryId,
    long AtTicks,
    string SystemId,
    string? BodyId,
    string Category,
    string Title,
    string Detail,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RelatedId = null);

/// <summary>One hop in a multi-hop causal root-cause blocker explanation.</summary>
public sealed record CausalBlockerHop(
    int Depth,
    string EntityKind,
    string EntityId,
    string EntityLabel,
    string SystemId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BodyId,
    string ReasonCode,
    string Explanation,
    long? EstimatedClearTicks = null);

/// <summary>Root-cause chain showing why a mission, order, or facility is currently blocked or degraded.</summary>
public sealed record CausalBlockerChain(
    string ChainId,
    string SubjectKind,
    string SubjectId,
    string SubjectLabel,
    string Severity,
    string Summary,
    ImmutableArray<CausalBlockerHop> Hops);

/// <summary>Timeline item projected during a non-mutating Operation Dry-Run Forecast.</summary>
public sealed record DryRunTimelineBar(
    string ItemId,
    string ParentId,
    string Kind,
    string Label,
    string OrganizationName,
    string State,
    long StartTicks,
    long EndTicks,
    bool HasConflict,
    ImmutableArray<string> DependsOnIds,
    ImmutableArray<string> AssetIds,
    string Summary);

/// <summary>Resource or asset overlap warning identified before launching an operation.</summary>
public sealed record DryRunConflictWarning(
    string ConflictId,
    string Severity,
    string Kind,
    string SubjectId,
    string SubjectLabel,
    string Explanation,
    ImmutableArray<string> ConflictingItemIds);

/// <summary>Complete non-mutating pre-commit forecast for an Operation or civilization schedule.</summary>
public sealed record OperationDryRunReport(
    long EvaluatedAtTicks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OperationId,
    string Title,
    long ProjectedCompletionTicks,
    double ProjectedDurationHours,
    int ConflictCount,
    int BottleneckCount,
    ImmutableArray<DryRunTimelineBar> TimelineBars,
    ImmutableArray<DryRunConflictWarning> Warnings,
    string ExecutiveSummary);

/// <summary>Unified register row representing either an Operation/Mission/Queue or a live native domain order.</summary>
public sealed record UnifiedRegisterEntry(
    string EntryId,
    string Tier,
    string DomainKind,
    string Title,
    string OrganizationName,
    string State,
    string SystemId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BodyId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EntityId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EntityLabel,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ParentId,
    int Priority,
    double ProgressFraction,
    long? StartedAtTicks,
    long? EstimatedEndTicks,
    string StatusSummary,
    bool IsBlocked,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BlockerChainId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FidelityMode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AutonomyMode = null);

/// <summary>Persistable Operations &amp; Orders state slice attached to <see cref="EconomyStateDelta"/>.</summary>
public sealed record OperationsStateDelta(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<CampaignOperation> Operations = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<OperationMission> Missions = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<AssetOrderQueue> OrderQueues = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<ServiceRequest> ManualServiceRequests = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<CommandProposal> CommandProposals = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<MissionTemplate> CustomTemplates = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<OperationHistoryEntry> History = default)
{
    [JsonIgnore]
    public bool IsEmpty =>
        Operations.IsDefaultOrEmpty
        && Missions.IsDefaultOrEmpty
        && OrderQueues.IsDefaultOrEmpty
        && ManualServiceRequests.IsDefaultOrEmpty
        && CommandProposals.IsDefaultOrEmpty
        && CustomTemplates.IsDefaultOrEmpty
        && History.IsDefaultOrEmpty;
}
