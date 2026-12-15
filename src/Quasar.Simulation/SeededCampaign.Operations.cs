using System.Collections.Immutable;

namespace Quasar.Simulation;

/// <summary>Selectable entity/facility/commodity picker data for the Operations &amp; Orders UI.</summary>
public sealed record OperationsAssetOption(
    string AssetId,
    string Name,
    string Kind,
    string SystemId,
    string? BodyId,
    string State,
    bool IsCargoCarrier);

public sealed record OperationsFacilityOption(
    string FacilityId,
    string Name,
    string SystemId,
    string BodyId,
    string EnvironmentKind,
    double PowerGeneratedKw,
    double PowerDemandedKw,
    string PrimaryBottleneck);

public sealed record OperationsCommodityOption(string Id, string Name, string Tier);

public sealed record OperationsRecipeOption(string RecipeId, string Name, string RequiredCapability);

public sealed record OperationsBodyOption(
    string SystemId,
    string BodyId,
    string DisplayName,
    string Kind,
    string SurveyLevel,
    bool HasFacilities);

public sealed record OperationsTechOption(
    string TechId,
    string Name,
    bool Unlocked,
    bool PrereqsMet);

public sealed record OperationsCatalogSnapshot(
    ImmutableArray<string> ActiveSystemIds,
    ImmutableArray<OperationsFacilityOption> Facilities,
    ImmutableArray<OperationsAssetOption> Assets,
    ImmutableArray<OperationsCommodityOption> Commodities,
    ImmutableArray<OperationsRecipeOption> Recipes,
    ImmutableArray<OperationsBodyOption> Bodies,
    ImmutableArray<OperationsTechOption> Technologies);

/// <summary>Snapshot of all Operations, Missions, Order Queues, Inbox Proposals, Service Requests, Templates, and live native orders.</summary>
public sealed record OperationsWorkspaceSnapshot(
    long AtTicks,
    ImmutableArray<CampaignOperation> Operations,
    ImmutableArray<OperationMission> Missions,
    ImmutableArray<AssetOrderQueue> OrderQueues,
    ImmutableArray<ServiceRequest> ServiceRequests,
    ImmutableArray<CommandProposal> CommandInbox,
    ImmutableArray<MissionTemplate> Templates,
    ImmutableArray<OperationHistoryEntry> History,
    ImmutableArray<CausalBlockerChain> BlockerChains,
    ImmutableArray<UnifiedRegisterEntry> RegisterEntries,
    OperationDryRunReport GlobalForecast,
    OperationsCatalogSnapshot Catalog);

public sealed partial class SeededCampaign
{
    public const string EventOperationActivated = "ops-operation-activated";
    public const string EventOperationCompleted = "ops-operation-completed";
    public const string EventMissionActivated = "ops-mission-activated";
    public const string EventMissionSatisfied = "ops-mission-satisfied";
    public const string EventMissionCompleted = "ops-mission-completed";
    public const string EventQueueInterrupted = "ops-queue-interrupted";
    public const string EventQueueResumed = "ops-queue-resumed";
    public const string EventQueueCycleCompleted = "ops-queue-cycle-completed";
    public const string EventCommandProposalCreated = "ops-proposal-created";

    private const int MaxOperationHistoryEntries = 120;
    private const long OperationsReevalWindowTicks = TimeSpan.TicksPerHour;

    private readonly Dictionary<string, CampaignOperation> operations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OperationMission> operationMissions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AssetOrderQueue> assetOrderQueues = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ServiceRequest> manualServiceRequests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandProposal> commandProposals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MissionTemplate> customTemplates = new(StringComparer.Ordinal);
    private readonly List<OperationHistoryEntry> operationHistory = [];
    private long nextOperationsSeq = 1;

    private void ClearOperationsStateLocked()
    {
        operations.Clear();
        operationMissions.Clear();
        assetOrderQueues.Clear();
        manualServiceRequests.Clear();
        commandProposals.Clear();
        customTemplates.Clear();
        operationHistory.Clear();
        nextOperationsSeq = 1;
    }

    private void RestoreOperationsLocked(OperationsStateDelta? delta)
    {
        ClearOperationsStateLocked();
        if (delta is null || delta.IsEmpty)
            return;

        int maxSeq = 0;
        void ObserveId(string? id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return;
            var dash = id.LastIndexOf('-');
            if (dash >= 0 && dash + 1 < id.Length && int.TryParse(id[(dash + 1)..], out var num) && num > maxSeq)
                maxSeq = num;
        }

        if (!delta.Operations.IsDefaultOrEmpty)
        {
            foreach (var op in delta.Operations)
            {
                if (op is null || string.IsNullOrWhiteSpace(op.OperationId))
                    continue;
                operations[op.OperationId] = op;
                ObserveId(op.OperationId);
            }
        }

        if (!delta.Missions.IsDefaultOrEmpty)
        {
            foreach (var m in delta.Missions)
            {
                if (m is null || string.IsNullOrWhiteSpace(m.MissionId))
                    continue;
                operationMissions[m.MissionId] = m;
                ObserveId(m.MissionId);
            }
        }

        if (!delta.OrderQueues.IsDefaultOrEmpty)
        {
            foreach (var q in delta.OrderQueues)
            {
                if (q is null || string.IsNullOrWhiteSpace(q.QueueId))
                    continue;
                assetOrderQueues[q.QueueId] = q;
                ObserveId(q.QueueId);
                if (!q.Steps.IsDefaultOrEmpty)
                {
                    foreach (var s in q.Steps)
                        ObserveId(s.StepId);
                }
                if (!q.ConditionalRules.IsDefaultOrEmpty)
                {
                    foreach (var rule in q.ConditionalRules)
                        ObserveId(rule.RuleId);
                }
                ObserveId(q.ActiveDiversionStep?.StepId);
            }
        }

        if (!delta.ManualServiceRequests.IsDefaultOrEmpty)
        {
            foreach (var r in delta.ManualServiceRequests)
            {
                if (r is null || string.IsNullOrWhiteSpace(r.RequestId))
                    continue;
                manualServiceRequests[r.RequestId] = r;
                ObserveId(r.RequestId);
            }
        }

        if (!delta.CommandProposals.IsDefaultOrEmpty)
        {
            foreach (var p in delta.CommandProposals)
            {
                if (p is null || string.IsNullOrWhiteSpace(p.ProposalId))
                    continue;
                commandProposals[p.ProposalId] = p;
                ObserveId(p.ProposalId);
            }
        }

        if (!delta.CustomTemplates.IsDefaultOrEmpty)
        {
            foreach (var t in delta.CustomTemplates)
            {
                if (t is null || string.IsNullOrWhiteSpace(t.TemplateId))
                    continue;
                customTemplates[t.TemplateId] = t;
                ObserveId(t.TemplateId);
            }
        }

        if (!delta.History.IsDefaultOrEmpty)
        {
            operationHistory.AddRange(delta.History.TakeLast(MaxOperationHistoryEntries));
            foreach (var h in operationHistory)
                ObserveId(h.EntryId);
        }

        var countFloor = operations.Count + operationMissions.Count + assetOrderQueues.Count
            + manualServiceRequests.Count + commandProposals.Count + customTemplates.Count + operationHistory.Count;
        nextOperationsSeq = Math.Max(maxSeq, countFloor) + 1;
    }

    private OperationsStateDelta? ExportOperationsLocked()
    {
        var delta = new OperationsStateDelta(
            Operations: operations.Count == 0
                ? default
                : [.. operations.Values.OrderBy(o => o.Priority).ThenBy(o => o.OperationId, StringComparer.Ordinal)],
            Missions: operationMissions.Count == 0
                ? default
                : [.. operationMissions.Values.OrderBy(m => m.Priority).ThenBy(m => m.MissionId, StringComparer.Ordinal)],
            OrderQueues: assetOrderQueues.Count == 0
                ? default
                : [.. assetOrderQueues.Values.OrderBy(q => q.SystemId, StringComparer.Ordinal).ThenBy(q => q.QueueId, StringComparer.Ordinal)],
            ManualServiceRequests: manualServiceRequests.Count == 0
                ? default
                : [.. manualServiceRequests.Values.OrderBy(r => r.Priority).ThenBy(r => r.RequestId, StringComparer.Ordinal)],
            CommandProposals: commandProposals.Count == 0
                ? default
                : [.. commandProposals.Values.OrderByDescending(p => p.CreatedAtTicks).ThenBy(p => p.ProposalId, StringComparer.Ordinal)],
            CustomTemplates: customTemplates.Count == 0
                ? default
                : [.. customTemplates.Values.OrderBy(t => t.Name, StringComparer.Ordinal)],
            History: operationHistory.Count == 0
                ? default
                : [.. operationHistory.TakeLast(MaxOperationHistoryEntries)]);
        return delta.IsEmpty ? null : delta;
    }

    private void ScheduleAllOperationsBoundariesLocked()
    {
        foreach (var q in assetOrderQueues.Values)
            ScheduleOrderQueueBoundaryLocked(q);

        foreach (var m in operationMissions.Values)
            ScheduleMissionBoundaryLocked(m);
    }

    private void ScheduleOrderQueueBoundaryLocked(AssetOrderQueue queue)
    {
        if (queue.State is not (OperationLifecycleState.Active or OperationLifecycleState.Scheduled))
        {
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.OperationsCheck, $"queue:{queue.QueueId}", null);
            return;
        }

        long? wake = null;
        if (queue.ActiveDiversionStep is { CompletesAtTicks: { } divEnd })
        {
            wake = divEnd;
        }
        else if (queue.ActiveStepIndex >= 0 && queue.ActiveStepIndex < queue.Steps.Length)
        {
            var step = queue.Steps[queue.ActiveStepIndex];
            if (step.CompletesAtTicks is { } stepEnd)
                wake = stepEnd;
            else if (step.State == OrderStepState.Pending)
                wake = checked(simulation.AtTicks + Math.Max(TimeSpan.TicksPerSecond, step.DelayBeforeStartSeconds * TimeSpan.TicksPerSecond));
        }

        ScheduleBoundaryLocked(ScheduledBoundaryDomain.OperationsCheck, $"queue:{queue.QueueId}", wake);
    }

    private void ScheduleMissionBoundaryLocked(OperationMission mission)
    {
        long? wake = null;
        if (mission.State == OperationLifecycleState.Scheduled && mission.ActivationCondition.Kind == OperationTriggerKind.AtTime
            && mission.ActivationCondition.TargetTicks is { } targetTicks)
        {
            wake = Math.Max(simulation.AtTicks, targetTicks);
        }
        else if (mission.State == OperationLifecycleState.Active && mission.Kind == OperationMissionKind.IntermodalRelay)
        {
            wake = checked(simulation.AtTicks + OperationsReevalWindowTicks);
        }

        ScheduleBoundaryLocked(ScheduledBoundaryDomain.OperationsCheck, $"mission:{mission.MissionId}", wake);
    }

    private void AppendOperationHistoryLocked(
        string systemId,
        string? bodyId,
        string category,
        string title,
        string detail,
        string? relatedId = null)
    {
        var entry = new OperationHistoryEntry(
            EntryId: FormattableString.Invariant($"oph-{nextOperationsSeq++:000000}"),
            AtTicks: simulation.AtTicks,
            SystemId: systemId,
            BodyId: bodyId,
            Category: category,
            Title: title,
            Detail: detail,
            RelatedId: relatedId);
        operationHistory.Add(entry);
        if (operationHistory.Count > MaxOperationHistoryEntries)
            operationHistory.RemoveRange(0, operationHistory.Count - MaxOperationHistoryEntries);
    }

    // =========================================================================
    // Operations CRUD & Lifecycle
    // =========================================================================

    public CampaignOperation CreateOperation(
        string ownerId,
        string name,
        string description,
        string organizationName,
        string commanderName,
        string systemId,
        string? bodyId = null,
        int priority = 3,
        CommandAutonomyMode autonomyMode = CommandAutonomyMode.Supervised,
        OperationNotificationPolicy notificationPolicy = OperationNotificationPolicy.Notify,
        bool activateImmediately = true)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Operation name is required.");
        if (string.IsNullOrWhiteSpace(systemId))
            throw new ArgumentException("System ID is required.");

        lock (gate)
        {
            var id = FormattableString.Invariant($"op-{nextOperationsSeq++:000000}");
            var now = simulation.AtTicks;
            var op = new CampaignOperation(
                OperationId: id,
                OwnerId: string.IsNullOrWhiteSpace(ownerId) ? "civ-sol" : ownerId.Trim(),
                Name: name.Trim(),
                Description: string.IsNullOrWhiteSpace(description) ? "Coordinated multi-mission campaign operation." : description.Trim(),
                OrganizationName: string.IsNullOrWhiteSpace(organizationName) ? "Central Operations Command" : organizationName.Trim(),
                CommanderName: string.IsNullOrWhiteSpace(commanderName) ? "Operations Director" : commanderName.Trim(),
                SystemId: systemId.Trim(),
                BodyId: string.IsNullOrWhiteSpace(bodyId) ? null : bodyId.Trim(),
                Priority: Math.Clamp(priority, 1, 9),
                AutonomyMode: autonomyMode,
                NotificationPolicy: notificationPolicy,
                State: activateImmediately ? OperationLifecycleState.Active : OperationLifecycleState.Draft,
                MissionIds: [],
                CreatedAtTicks: now,
                PlannedStartTicks: now,
                StatusMessage: activateImmediately ? "Active and coordinating assigned missions." : "Drafted in Operations Planner.");
            operations[id] = op;
            AppendOperationHistoryLocked(op.SystemId, op.BodyId, "Operation", $"Created {op.Name}",
                $"Established under {op.OrganizationName} ({op.AutonomyMode} autonomy).", op.OperationId);
            return op;
        }
    }

    public CampaignOperation SetOperationState(string operationId, OperationLifecycleState nextState, PlanetarySurveyPacks? surveyPacks = null)
    {
        List<string> toActivate = [];
        CampaignOperation updated;
        lock (gate)
        {
            if (!operations.TryGetValue(operationId, out var op))
                throw new KeyNotFoundException($"Operation '{operationId}' was not found.");

            var now = simulation.AtTicks;
            updated = op with
            {
                State = nextState,
                CompletedAtTicks = nextState is OperationLifecycleState.Completed or OperationLifecycleState.Cancelled ? now : op.CompletedAtTicks,
                StatusMessage = nextState switch
                {
                    OperationLifecycleState.Active => "Active across assigned subordinate missions.",
                    OperationLifecycleState.Suspended => "Suspended by operator; subordinate assignments preserved.",
                    OperationLifecycleState.Completed => "Operation marked complete.",
                    OperationLifecycleState.Cancelled => "Operation cancelled.",
                    _ => $"State changed to {nextState}.",
                },
            };
            operations[operationId] = updated;

            foreach (var mid in updated.MissionIds)
            {
                if (!operationMissions.TryGetValue(mid, out var mission))
                    continue;
                if (nextState == OperationLifecycleState.Active && mission.State is OperationLifecycleState.Draft or OperationLifecycleState.Suspended)
                {
                    toActivate.Add(mid);
                }
                else if (nextState is OperationLifecycleState.Suspended or OperationLifecycleState.Cancelled
                    && mission.State is OperationLifecycleState.Active or OperationLifecycleState.Scheduled)
                {
                    operationMissions[mid] = mission with
                    {
                        State = nextState,
                        StatusMessage = $"Parent operation '{updated.Name}' {nextState.ToString().ToLowerInvariant()}.",
                    };
                    ScheduleMissionBoundaryLocked(operationMissions[mid]);
                }
            }

            AppendOperationHistoryLocked(updated.SystemId, updated.BodyId, "Operation", $"{updated.Name} -> {nextState}",
                updated.StatusMessage ?? string.Empty, updated.OperationId);
        }

        foreach (var mid in toActivate)
            EvaluateAndBindMission(mid, surveyPacks);

        lock (gate)
            return operations[operationId];
    }

    public bool DeleteOperation(string operationId)
    {
        lock (gate)
        {
            if (!operations.Remove(operationId, out var removed))
                return false;
            foreach (var mid in removed.MissionIds)
            {
                if (operationMissions.TryGetValue(mid, out var m))
                    operationMissions[mid] = m with { OperationId = null };
            }
            AppendOperationHistoryLocked(removed.SystemId, removed.BodyId, "Operation", $"Removed {removed.Name}",
                "Operation deleted; subordinate missions detached.", operationId);
            return true;
        }
    }

    // =========================================================================
    // Missions CRUD, Domain Binding, Relay Chains & Fidelity Escalator
    // =========================================================================

    public OperationMission CreateMission(
        string ownerId,
        string name,
        string summary,
        OperationMissionKind kind,
        string systemId,
        string? bodyId = null,
        string? operationId = null,
        string? organizationName = null,
        string? commanderName = null,
        string? originFacilityId = null,
        string? destinationFacilityId = null,
        string? commodityId = null,
        double targetMassKg = 10_000,
        double minStockThresholdKg = 3_000,
        double targetStockKg = 12_000,
        int priority = 4,
        CommandAutonomyMode autonomyMode = CommandAutonomyMode.Supervised,
        MissionFidelityMode fidelityMode = MissionFidelityMode.Discrete,
        OperationNotificationPolicy notificationPolicy = OperationNotificationPolicy.Notify,
        bool allowPoolDispatch = true,
        bool releaseExcessOnSatisfied = true,
        OperationCondition? activationCondition = null,
        OperationCondition? satisfactionCondition = null,
        IEnumerable<string>? dependsOnMissionIds = null,
        IEnumerable<string>? assignedAssetIds = null,
        string? recipeId = null,
        string? orbitalDestinationBodyId = null,
        string? orbitalDestinationFacilityId = null,
        PlanetarySurveyPacks? surveyPacks = null,
        CourseRoutePreference routePreference = CourseRoutePreference.Fastest)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Mission name is required.");
        if (string.IsNullOrWhiteSpace(systemId))
            throw new ArgumentException("System ID is required.");

        var deps = dependsOnMissionIds is null
            ? ImmutableArray<string>.Empty
            : [.. dependsOnMissionIds.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.Ordinal)];
        var assets = assignedAssetIds is null
            ? ImmutableArray<string>.Empty
            : [.. assignedAssetIds.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.Ordinal)];

        var cond = activationCondition ?? (deps.Length > 0
            ? new OperationCondition(OperationTriggerKind.AfterMissionComplete, deps[0], Description: $"Wait for {deps[0]} to complete.")
            : new OperationCondition(OperationTriggerKind.Immediate, Description: "Activate immediately."));

        string missionId;
        lock (gate)
        {
            if (!string.IsNullOrWhiteSpace(operationId) && !operations.ContainsKey(operationId))
                throw new KeyNotFoundException($"Operation '{operationId}' was not found.");

            missionId = FormattableString.Invariant($"msn-{nextOperationsSeq++:000000}");
            var now = simulation.AtTicks;
            var initialState = cond.Kind == OperationTriggerKind.Immediate && deps.IsDefaultOrEmpty
                ? OperationLifecycleState.Active
                : OperationLifecycleState.Scheduled;

            var estDurationHours = kind switch
            {
                OperationMissionKind.ResourceSurvey => 24.0,
                OperationMissionKind.IntermodalRelay => 18.0,
                OperationMissionKind.FacilityConstruction => 48.0,
                OperationMissionKind.IndustrialProduction => 36.0,
                _ => 12.0,
            };

            var mission = new OperationMission(
                MissionId: missionId,
                OperationId: string.IsNullOrWhiteSpace(operationId) ? null : operationId.Trim(),
                OwnerId: string.IsNullOrWhiteSpace(ownerId) ? "civ-sol" : ownerId.Trim(),
                Name: name.Trim(),
                Summary: string.IsNullOrWhiteSpace(summary) ? $"{kind} mission in {bodyId ?? systemId}." : summary.Trim(),
                Kind: kind,
                OrganizationName: string.IsNullOrWhiteSpace(organizationName) ? "Civilian Operations Command" : organizationName.Trim(),
                CommanderName: string.IsNullOrWhiteSpace(commanderName) ? "Mission Coordinator" : commanderName.Trim(),
                SystemId: systemId.Trim(),
                BodyId: string.IsNullOrWhiteSpace(bodyId) ? null : bodyId.Trim(),
                OriginFacilityId: string.IsNullOrWhiteSpace(originFacilityId) ? null : originFacilityId.Trim(),
                DestinationFacilityId: string.IsNullOrWhiteSpace(destinationFacilityId) ? null : destinationFacilityId.Trim(),
                CommodityId: string.IsNullOrWhiteSpace(commodityId) ? null : commodityId.Trim(),
                TargetMassKg: Math.Max(0.0, targetMassKg),
                MinStockThresholdKg: Math.Max(0.0, minStockThresholdKg),
                TargetStockKg: Math.Max(minStockThresholdKg + 1.0, targetStockKg),
                Priority: Math.Clamp(priority, 1, 9),
                AutonomyMode: autonomyMode,
                FidelityMode: fidelityMode,
                NotificationPolicy: notificationPolicy,
                State: initialState,
                AllowPoolDispatch: allowPoolDispatch,
                ReleaseExcessOnSatisfied: releaseExcessOnSatisfied,
                ActivationCondition: cond,
                SatisfactionCondition: satisfactionCondition,
                DependsOnMissionIds: deps,
                AssignedAssetIds: assets,
                BoundOrderRefs: [],
                RelayLegs: [],
                CreatedAtTicks: now,
                ActivatedAtTicks: initialState == OperationLifecycleState.Active ? now : null,
                EstimatedCompletionTicks: checked(now + (long)(estDurationHours * TimeSpan.TicksPerHour)),
                StatusMessage: initialState == OperationLifecycleState.Active
                    ? "Active; evaluating eligible assets and bindings."
                    : $"Scheduled ({cond.Description ?? cond.Kind.ToString()}).",
                RecipeId: string.IsNullOrWhiteSpace(recipeId) ? null : recipeId.Trim(),
                OrbitalDestinationBodyId: string.IsNullOrWhiteSpace(orbitalDestinationBodyId) ? null : orbitalDestinationBodyId.Trim(),
                OrbitalDestinationFacilityId: string.IsNullOrWhiteSpace(orbitalDestinationFacilityId) ? null : orbitalDestinationFacilityId.Trim(),
                RoutePreference: routePreference);

            operationMissions[missionId] = mission;

            if (mission.OperationId is { } opId && operations.TryGetValue(opId, out var op))
            {
                operations[opId] = op with { MissionIds = op.MissionIds.Add(missionId) };
            }

            AppendOperationHistoryLocked(mission.SystemId, mission.BodyId, "Mission", $"Created {mission.Name}",
                $"{mission.Kind} ({mission.AutonomyMode} / {mission.FidelityMode}) under {mission.OrganizationName}.", missionId);
            ScheduleMissionBoundaryLocked(mission);
        }

        EvaluateAndBindMission(missionId, surveyPacks);

        lock (gate)
            return operationMissions[missionId];
    }

    public OperationMission UpdateMissionControl(
        string missionId,
        OperationLifecycleState? state = null,
        CommandAutonomyMode? autonomyMode = null,
        MissionFidelityMode? fidelityMode = null,
        OperationNotificationPolicy? notificationPolicy = null,
        int? priority = null,
        int corridorVehicleCount = 2,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        bool fidelityChanged = false;
        MissionFidelityMode targetFidelity;
        OperationMission current;

        lock (gate)
        {
            if (!operationMissions.TryGetValue(missionId, out current!))
                throw new KeyNotFoundException($"Mission '{missionId}' was not found.");

            targetFidelity = fidelityMode ?? current.FidelityMode;
            fidelityChanged = fidelityMode.HasValue && fidelityMode.Value != current.FidelityMode;

            var nextState = state ?? current.State;
            var now = simulation.AtTicks;
            var updated = current with
            {
                State = nextState,
                AutonomyMode = autonomyMode ?? current.AutonomyMode,
                FidelityMode = targetFidelity,
                NotificationPolicy = notificationPolicy ?? current.NotificationPolicy,
                Priority = priority.HasValue ? Math.Clamp(priority.Value, 1, 9) : current.Priority,
                ActivatedAtTicks = nextState == OperationLifecycleState.Active && current.ActivatedAtTicks is null ? now : current.ActivatedAtTicks,
                CompletedAtTicks = nextState is OperationLifecycleState.Completed or OperationLifecycleState.Cancelled ? now : current.CompletedAtTicks,
                StatusMessage = nextState switch
                {
                    OperationLifecycleState.Suspended => "Mission suspended; bound corridor paused if present.",
                    OperationLifecycleState.Satisfied => current.ReleaseExcessOnSatisfied
                        ? "Objective satisfied; excess pool carriers released while standing watch continues."
                        : "Objective satisfied.",
                    OperationLifecycleState.Completed => "Mission completed.",
                    OperationLifecycleState.Cancelled => "Mission cancelled.",
                    _ => current.StatusMessage,
                },
            };
            operationMissions[missionId] = updated;

            // Pause bound corridor if suspended/cancelled
            if (nextState is OperationLifecycleState.Suspended or OperationLifecycleState.Cancelled
                && updated.BoundCorridorServiceId is { } cid
                && corridorServices.ContainsKey(cid))
            {
                var svc = corridorServices[cid];
                corridorServices[cid] = svc with { Active = false, NextDeliveryTicks = null, StatusMessage = $"Paused by mission {updated.Name}." };
                ScheduleCorridorServiceLocked(corridorServices[cid]);
            }

            AppendOperationHistoryLocked(updated.SystemId, updated.BodyId, "Mission", $"Updated {updated.Name}",
                $"State={updated.State}, Autonomy={updated.AutonomyMode}, Fidelity={updated.FidelityMode}.", missionId);
            ScheduleMissionBoundaryLocked(updated);
            current = updated;
        }

        if (fidelityChanged)
            ApplyMissionFidelityChange(missionId, targetFidelity, Math.Clamp(corridorVehicleCount, 1, 50), surveyPacks);

        if (current.State == OperationLifecycleState.Active)
            EvaluateAndBindMission(missionId, surveyPacks);

        lock (gate)
            return operationMissions[missionId];
    }

    public bool DeleteMission(string missionId)
    {
        lock (gate)
        {
            if (!operationMissions.Remove(missionId, out var removed))
                return false;
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.OperationsCheck, $"mission:{missionId}", null);
            if (removed.OperationId is { } opId && operations.TryGetValue(opId, out var op))
            {
                operations[opId] = op with { MissionIds = op.MissionIds.Remove(missionId) };
            }
            if (removed.BoundResupplyPolicyId is { } pid)
            {
                resupplyPolicies.Remove(pid);
                ScheduleBoundaryLocked(ScheduledBoundaryDomain.ResupplyCheck, pid, null);
            }
            AppendOperationHistoryLocked(removed.SystemId, removed.BodyId, "Mission", $"Removed {removed.Name}",
                "Mission removed from operations register.", missionId);
            return true;
        }
    }

    private void ApplyMissionFidelityChange(string missionId, MissionFidelityMode targetFidelity, int vehicleCount, PlanetarySurveyPacks? surveyPacks)
    {
        OperationMission? mission;
        lock (gate)
        {
            if (!operationMissions.TryGetValue(missionId, out mission))
                return;
        }

        if (mission.BodyId is null || mission.OriginFacilityId is null || mission.DestinationFacilityId is null || mission.CommodityId is null)
            return;

        if (targetFidelity == MissionFidelityMode.CorridorBatch)
        {
            // Escalate discrete mission to analytical ScheduledCorridorService!
            if (mission.BoundCorridorServiceId is { } existingCid)
            {
                try
                {
                    SetCorridorServiceActive(existingCid, true);
                    lock (gate)
                    {
                        if (operationMissions.TryGetValue(missionId, out var m))
                        {
                            operationMissions[missionId] = m with
                            {
                                StatusMessage = $"Escalated to Corridor Batch ({existingCid}, analytical O(1) scheduling).",
                            };
                            AppendOperationHistoryLocked(m.SystemId, m.BodyId, "Fidelity", $"Escalated {m.Name} -> Corridor Batch",
                                $"Resumed analytical corridor {existingCid} (57× scheduling efficiency).", missionId);
                        }
                    }
                    return;
                }
                catch
                {
                    // Fall through to create a fresh corridor.
                }
            }

            try
            {
                var summary = ResolveSummary(SystemId.Parse(mission.SystemId));
                var svc = CreateScheduledCorridorService(
                    mission.OwnerId,
                    summary,
                    mission.BodyId,
                    TransportDomain.LandSurface,
                    mission.OriginFacilityId,
                    mission.DestinationFacilityId,
                    mission.CommodityId,
                    vehicleCount,
                    surveyPacks);

                lock (gate)
                {
                    if (operationMissions.TryGetValue(missionId, out var m))
                    {
                        var refs = m.BoundOrderRefs.Contains($"corridor:{svc.ServiceId}")
                            ? m.BoundOrderRefs
                            : m.BoundOrderRefs.Add($"corridor:{svc.ServiceId}");
                        operationMissions[missionId] = m with
                        {
                            FidelityMode = MissionFidelityMode.CorridorBatch,
                            BoundCorridorServiceId = svc.ServiceId,
                            BoundOrderRefs = refs,
                            StatusMessage = $"Corridor Batch active ({svc.VehicleCount} vehicles, {svc.RoundTripSeconds / 60.0:F0} min cycle).",
                        };
                        AppendOperationHistoryLocked(m.SystemId, m.BodyId, "Fidelity", $"Escalated {m.Name} -> Corridor Batch",
                            $"Activated analytical corridor {svc.ServiceId} ({svc.VehicleCount} vehicles) for {svc.CommodityId}.", missionId);
                    }
                }
            }
            catch (Exception ex)
            {
                lock (gate)
                {
                    if (operationMissions.TryGetValue(missionId, out var m))
                    {
                        operationMissions[missionId] = m with
                        {
                            FidelityMode = MissionFidelityMode.Discrete,
                            StatusMessage = $"Corridor escalation unavailable: {ex.Message}",
                        };
                    }
                }
            }
        }
        else if (targetFidelity == MissionFidelityMode.Discrete && mission.BoundCorridorServiceId is { } cid)
        {
            // De-aggregate corridor back to discrete carriers!
            try
            {
                SetCorridorServiceActive(cid, false);
            }
            catch
            {
                // Ignore if already removed
            }

            lock (gate)
            {
                if (operationMissions.TryGetValue(missionId, out var m))
                {
                    operationMissions[missionId] = m with
                    {
                        FidelityMode = MissionFidelityMode.Discrete,
                        StatusMessage = $"De-aggregated from corridor {cid} back to discrete entity execution.",
                    };
                    AppendOperationHistoryLocked(m.SystemId, m.BodyId, "Fidelity", $"De-aggregated {m.Name} -> Discrete",
                        $"Paused analytical corridor {cid}; restored discrete vehicle dispatch.", missionId);
                }
            }
        }
    }

    private void EvaluateAndBindMission(string missionId, PlanetarySurveyPacks? surveyPacks)
    {
        OperationMission mission;
        lock (gate)
        {
            if (!operationMissions.TryGetValue(missionId, out mission!))
                return;

            // Check dependency satisfaction first for Scheduled missions.
            if (mission.State == OperationLifecycleState.Scheduled)
            {
                var depsMet = true;
                foreach (var depId in mission.DependsOnMissionIds)
                {
                    if (!operationMissions.TryGetValue(depId, out var dep))
                        continue;
                    var ok = mission.ActivationCondition.Kind == OperationTriggerKind.AfterMissionSatisfied
                        ? dep.State is OperationLifecycleState.Satisfied or OperationLifecycleState.Completed
                        : dep.State == OperationLifecycleState.Completed;
                    if (!ok)
                    {
                        depsMet = false;
                        break;
                    }
                }

                var condMet = mission.ActivationCondition.Kind switch
                {
                    OperationTriggerKind.AtTime => mission.ActivationCondition.TargetTicks is null || simulation.AtTicks >= mission.ActivationCondition.TargetTicks.Value,
                    OperationTriggerKind.InventoryBelow => CheckInventoryTriggerLocked(mission.DestinationFacilityId, mission.CommodityId, mission.MinStockThresholdKg, below: true),
                    OperationTriggerKind.InventoryAtLeast => CheckInventoryTriggerLocked(mission.OriginFacilityId, mission.CommodityId, mission.ActivationCondition.ThresholdValue ?? 1000.0, below: false),
                    OperationTriggerKind.ManualApproval => false,
                    _ => true,
                };

                if (!depsMet || !condMet)
                {
                    ScheduleMissionBoundaryLocked(mission);
                    return;
                }

                if (mission.AutonomyMode == CommandAutonomyMode.Manual)
                {
                    EnsureProposalLocked(
                        mission.OwnerId,
                        CommandProposalKind.ActivateMission,
                        $"Activate {mission.Name}",
                        $"Dependencies and activation conditions are satisfied; awaiting Manual commander approval.",
                        mission.OrganizationName,
                        mission.CommanderName,
                        mission.SystemId,
                        mission.BodyId,
                        mission.MissionId,
                        mission.DestinationFacilityId,
                        mission.OriginFacilityId,
                        mission.DestinationFacilityId,
                        mission.CommodityId,
                        mission.TargetMassKg);
                    return;
                }

                mission = mission with
                {
                    State = OperationLifecycleState.Active,
                    ActivatedAtTicks = simulation.AtTicks,
                    StatusMessage = "Activation conditions met; mission now active.",
                };
                operationMissions[missionId] = mission;
                AppendOperationHistoryLocked(mission.SystemId, mission.BodyId, "Mission", $"Activated {mission.Name}",
                    "Dependencies and trigger conditions satisfied.", missionId);
            }

            if (mission.State != OperationLifecycleState.Active)
                return;
        }

        // Perform domain-specific live binding outside the lock.
        switch (mission.Kind)
        {
            case OperationMissionKind.LogisticsSupply:
                BindLogisticsSupplyMission(mission, surveyPacks);
                break;
            case OperationMissionKind.IntermodalRelay:
                BindIntermodalRelayMission(mission, surveyPacks);
                break;
            case OperationMissionKind.IndustrialProduction:
                BindIndustrialProductionMission(mission);
                break;
            case OperationMissionKind.ResourceSurvey:
                BindResourceSurveyMission(mission, surveyPacks);
                break;
            case OperationMissionKind.FacilityConstruction:
                EvaluateFacilityConstructionMission(mission);
                break;
            case OperationMissionKind.SupportAndRescue:
                EvaluateSupportMission(mission);
                break;
            case OperationMissionKind.SystemSurveySweep:
                BindSystemSurveySweepMission(mission, surveyPacks);
                break;
            case OperationMissionKind.OrbitalFreight:
                BindOrbitalFreightMission(mission, surveyPacks);
                break;
        }
    }

    private bool CheckInventoryTriggerLocked(string? facilityId, string? commodityId, double thresholdKg, bool below)
    {
        if (string.IsNullOrWhiteSpace(facilityId) || string.IsNullOrWhiteSpace(commodityId))
            return true;
        if (!economicFacilities.TryGetValue(facilityId, out var fac))
            return false;
        var stock = fac.Inventory.StoredKg(commodityId);
        return below ? stock < thresholdKg : stock >= thresholdKg;
    }

    private void BindLogisticsSupplyMission(OperationMission mission, PlanetarySurveyPacks? surveyPacks)
    {
        if (string.IsNullOrWhiteSpace(mission.BodyId)
            || string.IsNullOrWhiteSpace(mission.OriginFacilityId)
            || string.IsNullOrWhiteSpace(mission.DestinationFacilityId)
            || string.IsNullOrWhiteSpace(mission.CommodityId))
            return;

        if (mission.FidelityMode == MissionFidelityMode.CorridorBatch)
        {
            if (mission.BoundCorridorServiceId is null)
                ApplyMissionFidelityChange(mission.MissionId, MissionFidelityMode.CorridorBatch, 2, surveyPacks);
            return;
        }

        // Manual mode submits a Command Inbox dispatch proposal instead of silently taking a rover!
        if (mission.AutonomyMode == CommandAutonomyMode.Manual)
        {
            lock (gate)
            {
                var carrier = FindEligibleCarrierForMissionLocked(mission);
                EnsureProposalLocked(
                    mission.OwnerId,
                    CommandProposalKind.DispatchHaul,
                    $"Dispatch {mission.CommodityId} haul for {mission.Name}",
                    carrier is not null
                        ? $"Proposes assigning {carrier.Label} to haul {mission.TargetMassKg / 1000.0:F1} t from {FacilityNameLocked(mission.OriginFacilityId)} to {FacilityNameLocked(mission.DestinationFacilityId)}."
                        : $"Destination below target stock; awaiting carrier availability or manual authorization.",
                    mission.OrganizationName,
                    mission.CommanderName,
                    mission.SystemId,
                    mission.BodyId,
                    mission.MissionId,
                    carrier?.Id,
                    mission.OriginFacilityId,
                    mission.DestinationFacilityId,
                    mission.CommodityId,
                    mission.TargetMassKg);
            }
            return;
        }

        // Supervised / Autonomous: attach a live ResupplyPolicy if not already bound!
        if (mission.BoundResupplyPolicyId is null)
        {
            try
            {
                var summary = ResolveSummary(SystemId.Parse(mission.SystemId));
                var preferred = mission.AssignedAssetIds.IsDefaultOrEmpty ? null : mission.AssignedAssetIds[0];
                var policy = ConfigureResupplyPolicy(
                    mission.OwnerId,
                    summary,
                    mission.BodyId,
                    mission.OriginFacilityId,
                    mission.DestinationFacilityId,
                    mission.CommodityId,
                    mission.MinStockThresholdKg,
                    mission.TargetStockKg,
                    TransportDomain.LandSurface,
                    preferred,
                    enabled: true,
                    surveyPacks);

                lock (gate)
                {
                    if (operationMissions.TryGetValue(mission.MissionId, out var latest))
                    {
                        var refs = latest.BoundOrderRefs.Add($"resupply:{policy.PolicyId}");
                        operationMissions[mission.MissionId] = latest with
                        {
                            BoundResupplyPolicyId = policy.PolicyId,
                            BoundOrderRefs = refs,
                            StatusMessage = $"Standing resupply active ({policy.PolicyId}); maintaining ≥ {policy.MinStockKg / 1000.0:F1} t target {policy.TargetStockKg / 1000.0:F1} t.",
                        };
                    }
                }
            }
            catch (Exception ex)
            {
                lock (gate)
                {
                    if (operationMissions.TryGetValue(mission.MissionId, out var latest))
                        operationMissions[mission.MissionId] = latest with { StatusMessage = $"Awaiting logistics prerequisites: {ex.Message}" };
                }
            }
        }

        // Check satisfaction & suggest AutoEscalate if multiple deliveries completed!
        lock (gate)
        {
            if (!operationMissions.TryGetValue(mission.MissionId, out var latest))
                return;
            if (economicFacilities.TryGetValue(mission.DestinationFacilityId, out var dest))
            {
                var stock = dest.Inventory.StoredKg(mission.CommodityId);
                var progress = latest.TargetStockKg > 1e-3 ? Math.Clamp(stock / latest.TargetStockKg, 0.0, 1.0) : 1.0;
                var nextState = stock >= latest.TargetStockKg && latest.SatisfactionCondition is not null
                    ? OperationLifecycleState.Satisfied
                    : latest.State;
                operationMissions[mission.MissionId] = latest with
                {
                    ProgressFraction = progress,
                    DeliveredMassKg = stock,
                    State = nextState,
                    StatusMessage = nextState == OperationLifecycleState.Satisfied
                        ? $"Target buffer satisfied ({stock / 1000.0:F1} t); excess carriers released."
                        : $"Buffer {stock / 1000.0:F1} / {latest.TargetStockKg / 1000.0:F1} t ({progress * 100:F0}%).",
                };

                // Suggest corridor escalation in Supervised/AutoEscalate mode once route is active.
                if (latest.FidelityMode == MissionFidelityMode.AutoEscalate && latest.BoundCorridorServiceId is null)
                {
                    EnsureProposalLocked(
                        latest.OwnerId,
                        CommandProposalKind.EscalateCorridor,
                        $"Escalate '{latest.Name}' to Scheduled Corridor",
                        "Route is established; upgrading to Scheduled Corridor reduces simulation scheduling cost by ~57× while conserving mass.",
                        latest.OrganizationName,
                        latest.CommanderName,
                        latest.SystemId,
                        latest.BodyId,
                        latest.MissionId,
                        latest.DestinationFacilityId,
                        latest.OriginFacilityId,
                        latest.DestinationFacilityId,
                        latest.CommodityId,
                        latest.TargetMassKg);
                }
            }
        }
    }

    private void BindIntermodalRelayMission(OperationMission mission, PlanetarySurveyPacks? surveyPacks)
    {
        if (string.IsNullOrWhiteSpace(mission.BodyId) || string.IsNullOrWhiteSpace(mission.CommodityId))
            return;

        // Build live multi-domain relay legs:
        // Leg 1: Surface Origin -> Spaceport Pad (LandSurface)
        // Leg 2: Spaceport Pad -> Orbital Dock (OrbitalSpace via SurfaceToOrbitTransfer)
        // Optional Leg 3: Orbital Dock -> Target/Distribution (OrbitalSpace)
        var legs = ImmutableArray.CreateBuilder<RelayLegState>();
        lock (gate)
        {
            var originId = mission.OriginFacilityId ?? string.Empty;
            var spaceportId = mission.DestinationFacilityId ?? string.Empty;
            var orbitalId = mission.OrbitalDestinationFacilityId ?? string.Empty;

            var originStock = !string.IsNullOrWhiteSpace(originId) && economicFacilities.TryGetValue(originId, out var oFac)
                ? oFac.Inventory.StoredKg(mission.CommodityId)
                : 0.0;
            var padStock = !string.IsNullOrWhiteSpace(spaceportId) && economicFacilities.TryGetValue(spaceportId, out var pFac)
                ? pFac.Inventory.StoredKg(mission.CommodityId)
                : 0.0;
            var orbitStock = !string.IsNullOrWhiteSpace(orbitalId) && economicFacilities.TryGetValue(orbitalId, out var orbFac)
                ? orbFac.Inventory.StoredKg(mission.CommodityId)
                : 0.0;

            var hasSurfaceOrder = transportOrders.Values.FirstOrDefault(o =>
                string.Equals(o.OriginFacilityId, originId, StringComparison.Ordinal)
                && string.Equals(o.DestinationFacilityId, spaceportId, StringComparison.Ordinal)
                && string.Equals(o.CommodityId, mission.CommodityId, StringComparison.Ordinal)
                && o.State is not (TransportOrderState.Delivered or TransportOrderState.Cancelled));
            var hasCorridor = corridorServices.Values.FirstOrDefault(c =>
                c.Active
                && string.Equals(c.OriginFacilityId, originId, StringComparison.Ordinal)
                && string.Equals(c.DestinationFacilityId, spaceportId, StringComparison.Ordinal)
                && string.Equals(c.CommodityId, mission.CommodityId, StringComparison.Ordinal));
            var hasSto = surfaceToOrbitTransfers.Values.FirstOrDefault(t =>
                string.Equals(t.SurfaceFacilityId, spaceportId, StringComparison.Ordinal)
                && string.Equals(t.OrbitalFacilityId, orbitalId, StringComparison.Ordinal)
                && string.Equals(t.CommodityId, mission.CommodityId, StringComparison.Ordinal)
                && t.State == SurfaceToOrbitTransferState.InTransit);

            var leg1Rate = hasCorridor is not null
                ? hasCorridor.VehicleCount * hasCorridor.CapacityPerVehicleKg * (86_400.0 / Math.Max(60.0, hasCorridor.RoundTripSeconds + hasCorridor.TransferSeconds))
                : hasSurfaceOrder is not null ? 24_000.0 : (originStock > 100 ? 12_000.0 : 0.0);
            var leg2Rate = hasSto is not null ? 45_000.0 : (padStock >= 500 ? 18_000.0 : 0.0);

            var leg1Bottleneck = leg1Rate <= leg2Rate;
            var leg2Bottleneck = !leg1Bottleneck;

            if (!string.IsNullOrWhiteSpace(originId) && !string.IsNullOrWhiteSpace(spaceportId))
            {
                legs.Add(new RelayLegState(
                    Sequence: 1,
                    LegId: $"{mission.MissionId}-leg-1",
                    Label: $"Surface Haul: {FacilityNameLocked(originId)} -> {FacilityNameLocked(spaceportId)}",
                    Domain: TransportDomain.LandSurface,
                    FromLocationId: originId,
                    ToLocationId: spaceportId,
                    CommodityId: mission.CommodityId,
                    EstimatedThroughputKgPerDay: Math.Round(leg1Rate, 1),
                    BufferStockKg: Math.Round(originStock, 1),
                    Status: hasCorridor is not null ? "Corridor Active" : hasSurfaceOrder is not null ? hasSurfaceOrder.State.ToString() : originStock > 100 ? "Ready" : "Origin Low",
                    IsBottleneck: leg1Bottleneck,
                    BoundOrderRef: hasCorridor is not null ? $"corridor:{hasCorridor.ServiceId}" : hasSurfaceOrder is not null ? $"transport:{hasSurfaceOrder.OrderId}" : null,
                    StatusMessage: leg1Bottleneck ? "Primary throughput bottleneck on surface feeder leg." : "Feeding spaceport pad buffer."));
            }

            if (!string.IsNullOrWhiteSpace(spaceportId) && !string.IsNullOrWhiteSpace(orbitalId))
            {
                legs.Add(new RelayLegState(
                    Sequence: 2,
                    LegId: $"{mission.MissionId}-leg-2",
                    Label: $"Ascent Shuttle: {FacilityNameLocked(spaceportId)} -> {FacilityNameLocked(orbitalId)}",
                    Domain: TransportDomain.OrbitalSpace,
                    FromLocationId: spaceportId,
                    ToLocationId: orbitalId,
                    CommodityId: mission.CommodityId,
                    EstimatedThroughputKgPerDay: Math.Round(leg2Rate, 1),
                    BufferStockKg: Math.Round(padStock, 1),
                    Status: hasSto is not null ? "In Transit" : padStock >= 500 ? "Pad Staged" : "Awaiting Surface Feed",
                    IsBottleneck: leg2Bottleneck,
                    BoundOrderRef: hasSto is not null ? $"sto:{hasSto.TransferId}" : null,
                    StatusMessage: leg2Bottleneck ? "Bottleneck: waiting on pad staging or ascent window." : $"Orbital dock holding {orbitStock / 1000.0:F1} t."));
            }

            if (operationMissions.TryGetValue(mission.MissionId, out var latest))
            {
                var progress = latest.TargetStockKg > 1e-3 ? Math.Clamp(orbitStock / latest.TargetStockKg, 0.0, 1.0) : 0.0;
                var bottleneckLeg = legs.FirstOrDefault(l => l.IsBottleneck);
                operationMissions[mission.MissionId] = latest with
                {
                    RelayLegs = legs.ToImmutable(),
                    DeliveredMassKg = orbitStock,
                    ProgressFraction = progress,
                    StatusMessage = bottleneckLeg is not null
                        ? $"Intermodal relay ({legs.Count} legs); bottleneck: {bottleneckLeg.Label}."
                        : $"Intermodal relay active ({legs.Count} legs).",
                };
                ScheduleMissionBoundaryLocked(operationMissions[mission.MissionId]);
            }
        }

        // Also ensure surface leg has a resupply policy when autonomous/supervised.
        if (mission.AutonomyMode != CommandAutonomyMode.Manual
            && mission.BoundResupplyPolicyId is null
            && !string.IsNullOrWhiteSpace(mission.OriginFacilityId)
            && !string.IsNullOrWhiteSpace(mission.DestinationFacilityId))
        {
            BindLogisticsSupplyMission(mission, surveyPacks);
        }

        // Auto-launch Surface-to-Orbit ascent leg when pad buffer is staged and no shuttle is already in flight!
        if (mission.AutonomyMode != CommandAutonomyMode.Manual
            && !string.IsNullOrWhiteSpace(mission.DestinationFacilityId)
            && !string.IsNullOrWhiteSpace(mission.OrbitalDestinationFacilityId))
        {
            double launchKg = 0.0;
            string? surfBody = null;
            string? orbBody = null;
            lock (gate)
            {
                if (economicFacilities.TryGetValue(mission.DestinationFacilityId, out var padFac)
                    && economicFacilities.TryGetValue(mission.OrbitalDestinationFacilityId, out var orbFac)
                    && FacilityHasOperationalCapability(padFac, ProductionCatalog.CapSpaceportPad)
                    && !surfaceToOrbitTransfers.Values.Any(t =>
                        string.Equals(t.SurfaceFacilityId, padFac.FacilityId, StringComparison.Ordinal)
                        && string.Equals(t.OrbitalFacilityId, orbFac.FacilityId, StringComparison.Ordinal)
                        && string.Equals(t.CommodityId, mission.CommodityId, StringComparison.Ordinal)
                        && t.State == SurfaceToOrbitTransferState.InTransit))
                {
                    var padAvail = padFac.Inventory.AvailableKg(mission.CommodityId);
                    if (padAvail >= 1_000.0)
                    {
                        launchKg = Math.Min(padAvail, Math.Max(1_000.0, mission.TargetMassKg));
                        surfBody = padFac.BodyId;
                        orbBody = orbFac.BodyId;
                    }
                }
            }

            if (launchKg > 0 && surfBody is not null && orbBody is not null)
            {
                try
                {
                    var summary = ResolveSummary(SystemId.Parse(mission.SystemId));
                    var transfer = LaunchSurfaceToOrbitTransfer(
                        mission.OwnerId,
                        summary,
                        surfBody,
                        mission.DestinationFacilityId,
                        orbBody,
                        mission.OrbitalDestinationFacilityId,
                        isAscent: true,
                        mission.CommodityId,
                        launchKg,
                        surveyPacks);
                    lock (gate)
                    {
                        if (operationMissions.TryGetValue(mission.MissionId, out var latest))
                        {
                            operationMissions[mission.MissionId] = latest with
                            {
                                BoundOrderRefs = latest.BoundOrderRefs.Add($"sto:{transfer.TransferId}"),
                                StatusMessage = $"Ascent shuttle {transfer.TransferId} launched ({transfer.MassKg / 1000.0:F1} t {transfer.CommodityId}).",
                            };
                        }
                    }
                }
                catch
                {
                    // Insufficient pad propellant or capacity — bottleneck leg already surfaces why.
                }
            }
        }
    }

    private void BindIndustrialProductionMission(OperationMission mission)
    {
        if (string.IsNullOrWhiteSpace(mission.DestinationFacilityId) || string.IsNullOrWhiteSpace(mission.RecipeId))
            return;

        try
        {
            var fac = UpsertProductionOrder(
                mission.DestinationFacilityId,
                mission.RecipeId,
                Math.Clamp(mission.Priority, 1, 9),
                ProductionOrderMode.Continuous,
                targetBatches: null,
                enabled: true);

            lock (gate)
            {
                if (operationMissions.TryGetValue(mission.MissionId, out var latest))
                {
                    var matching = fac.Orders.FirstOrDefault(o => string.Equals(o.RecipeId, mission.RecipeId, StringComparison.Ordinal));
                    var refs = matching is not null && !latest.BoundOrderRefs.Contains($"prod:{matching.OrderId}")
                        ? latest.BoundOrderRefs.Add($"prod:{matching.OrderId}")
                        : latest.BoundOrderRefs;
                    var flow = EconomicSimulationEngine.SolveFlow(fac);
                    var eval = matching is not null ? flow.Orders.FirstOrDefault(o => o.OrderId == matching.OrderId) : null;
                    operationMissions[mission.MissionId] = latest with
                    {
                        BoundOrderRefs = refs,
                        State = eval is { Bottleneck: not ProductionBottleneck.None } ? OperationLifecycleState.Blocked : OperationLifecycleState.Active,
                        StatusMessage = eval?.StatusMessage ?? $"Production order bound on {fac.Name}.",
                    };
                }
            }
        }
        catch (Exception ex)
        {
            lock (gate)
            {
                if (operationMissions.TryGetValue(mission.MissionId, out var latest))
                    operationMissions[mission.MissionId] = latest with { State = OperationLifecycleState.Blocked, StatusMessage = ex.Message };
            }
        }
    }

    private void BindResourceSurveyMission(OperationMission mission, PlanetarySurveyPacks? surveyPacks)
    {
        if (string.IsNullOrWhiteSpace(mission.BodyId))
            return;

        lock (gate)
        {
            var alreadyScanning = activeSurveyOrders.Values.Any(o =>
                string.Equals(o.SystemId, mission.SystemId, StringComparison.Ordinal)
                && string.Equals(o.BodyId, mission.BodyId, StringComparison.Ordinal));
            if (alreadyScanning)
                return;
        }

        try
        {
            var summary = ResolveSummary(SystemId.Parse(mission.SystemId));
            var order = StartResourceSurvey(mission.OwnerId, summary, mission.BodyId, ResourceSurveyOrderKind.OrbitalDetailedScan,
                surveyPacks: surveyPacks);
            lock (gate)
            {
                if (operationMissions.TryGetValue(mission.MissionId, out var latest))
                {
                    operationMissions[mission.MissionId] = latest with
                    {
                        BoundOrderRefs = latest.BoundOrderRefs.Add($"survey:{order.OrderId}"),
                        EstimatedCompletionTicks = order.CompletesAtTicks,
                        StatusMessage = $"Orbital detailed survey active ({order.OrderId}).",
                    };
                }
            }
        }
        catch (Exception ex)
        {
            lock (gate)
            {
                if (operationMissions.TryGetValue(mission.MissionId, out var latest))
                    operationMissions[mission.MissionId] = latest with { StatusMessage = ex.Message };
            }
        }
    }

    private void EvaluateFacilityConstructionMission(OperationMission mission)
    {
        if (string.IsNullOrWhiteSpace(mission.DestinationFacilityId))
            return;

        lock (gate)
        {
            if (!operationMissions.TryGetValue(mission.MissionId, out var latest))
                return;
            if (!economicFacilities.TryGetValue(mission.DestinationFacilityId, out var fac))
                return;
            var flow = EconomicSimulationEngine.SolveFlow(fac);
            if (flow.ActiveConstruction is { } active)
            {
                operationMissions[mission.MissionId] = latest with
                {
                    ProgressFraction = active.WorkFraction,
                    State = active.Bottleneck == ProductionBottleneck.None ? OperationLifecycleState.Active : OperationLifecycleState.Blocked,
                    StatusMessage = active.StatusMessage,
                };
            }
            else if (fac.ConstructionQueue.IsDefaultOrEmpty)
            {
                operationMissions[mission.MissionId] = latest with
                {
                    ProgressFraction = 1.0,
                    State = OperationLifecycleState.Satisfied,
                    StatusMessage = $"All construction projects complete on {fac.Name}.",
                };
            }
        }
    }

    private void EvaluateSupportMission(OperationMission mission)
    {
        lock (gate)
        {
            if (!operationMissions.TryGetValue(mission.MissionId, out var latest))
                return;
            var openTicket = manualServiceRequests.Values
                .Where(r => r.State == ServiceRequestState.Open
                    && string.Equals(r.SystemId, latest.SystemId, StringComparison.Ordinal)
                    && (latest.BodyId is null || string.Equals(r.BodyId, latest.BodyId, StringComparison.Ordinal)))
                .OrderBy(r => r.Priority)
                .FirstOrDefault();

            if (openTicket is not null && latest.AutonomyMode == CommandAutonomyMode.Manual)
            {
                EnsureProposalLocked(
                    latest.OwnerId,
                    CommandProposalKind.ClaimServiceRequest,
                    $"Respond to '{openTicket.Title}'",
                    $"Standing response mission '{latest.Name}' can claim ticket {openTicket.RequestId} ({openTicket.Kind}).",
                    latest.OrganizationName,
                    latest.CommanderName,
                    latest.SystemId,
                    openTicket.BodyId ?? latest.BodyId,
                    latest.MissionId,
                    openTicket.RequestId,
                    latest.OriginFacilityId,
                    openTicket.SourceEntityId,
                    openTicket.CommodityId,
                    openTicket.QuantityKg);
            }
        }
    }

    private ScopedPlanetaryEntityRecord? FindEligibleCarrierForMissionLocked(OperationMission mission)
    {
        if (mission.BodyId is null)
            return null;
        var bodyKey = BodyScopeKey(mission.SystemId, mission.BodyId);
        if (!planetaryEntitiesByBody.TryGetValue(bodyKey, out var bodyMap))
            return null;

        foreach (var assigned in mission.AssignedAssetIds)
        {
            if (bodyMap.TryGetValue(assigned, out var ent) && IsIdleEligibleCarrierLocked(ent, TransportDomain.LandSurface))
                return ent;
        }
        if (!mission.AllowPoolDispatch)
            return null;
        return bodyMap.Values
            .Where(e => IsIdleEligibleCarrierLocked(e, TransportDomain.LandSurface))
            .OrderBy(e => e.Id, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    // =========================================================================
    // Aurora-Style Asset Order Queues, Shadow State Preview & Interrupt Stack
    // =========================================================================

    public AssetOrderQueue CreateOrderQueue(
        string ownerId,
        string assetId,
        string systemId,
        string? bodyId,
        string? parentMissionId,
        string? organizationName,
        bool repeatQueue,
        OperationNotificationPolicy notificationPolicy,
        IEnumerable<QueuedOrderStep> steps,
        IEnumerable<ConditionalInterruptRule>? rules = null,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        if (string.IsNullOrWhiteSpace(assetId))
            throw new ArgumentException("Asset ID is required.");

        string queueId;
        lock (gate)
        {
            var (assetName, assetKind, resolvedBody) = ResolveAssetMetadataLocked(systemId, bodyId, assetId);
            queueId = FormattableString.Invariant($"q-{nextOperationsSeq++:000000}");
            var now = simulation.AtTicks;
            var normalizedSteps = NormalizeSteps(steps, systemId, resolvedBody);
            var normalizedRules = rules is null
                ? ImmutableArray<ConditionalInterruptRule>.Empty
                : [.. rules.Select((r, idx) => string.IsNullOrWhiteSpace(r.RuleId)
                    ? r with { RuleId = FormattableString.Invariant($"rule-{nextOperationsSeq++:000000}") }
                    : r)];

            var queue = new AssetOrderQueue(
                QueueId: queueId,
                OwnerId: string.IsNullOrWhiteSpace(ownerId) ? "civ-sol" : ownerId.Trim(),
                AssetId: assetId.Trim(),
                AssetName: assetName,
                AssetKind: assetKind,
                SystemId: systemId.Trim(),
                BodyId: resolvedBody,
                ParentMissionId: string.IsNullOrWhiteSpace(parentMissionId) ? null : parentMissionId.Trim(),
                OrganizationName: string.IsNullOrWhiteSpace(organizationName) ? "Direct Command" : organizationName.Trim(),
                State: normalizedSteps.Length > 0 ? OperationLifecycleState.Active : OperationLifecycleState.Draft,
                RepeatQueue: repeatQueue,
                CompletedCycles: 0,
                ActiveStepIndex: 0,
                NotificationPolicy: notificationPolicy,
                Steps: normalizedSteps,
                ConditionalRules: normalizedRules,
                CreatedAtTicks: now,
                LastUpdatedTicks: now,
                StatusMessage: normalizedSteps.Length > 0 ? $"Queued {normalizedSteps.Length} step(s)." : "Empty order queue.");

            assetOrderQueues[queueId] = queue;
            AppendOperationHistoryLocked(queue.SystemId, queue.BodyId, "OrderQueue", $"Queued orders for {queue.AssetName}",
                $"{queue.Steps.Length} step(s), Repeat={queue.RepeatQueue}.", queueId);
            ScheduleOrderQueueBoundaryLocked(queue);
        }

        StartActiveQueueStep(queueId, surveyPacks);

        lock (gate)
            return assetOrderQueues[queueId];
    }

    public AssetOrderQueue AppendQueueStep(string queueId, QueuedOrderStep step, PlanetarySurveyPacks? surveyPacks = null)
    {
        bool shouldStart = false;
        lock (gate)
        {
            if (!assetOrderQueues.TryGetValue(queueId, out var q))
                throw new KeyNotFoundException($"Order queue '{queueId}' was not found.");

            var normalized = step with
            {
                StepId = string.IsNullOrWhiteSpace(step.StepId)
                    ? FormattableString.Invariant($"stp-{nextOperationsSeq++:000000}")
                    : step.StepId,
                SystemId = string.IsNullOrWhiteSpace(step.SystemId) ? q.SystemId : step.SystemId,
                BodyId = string.IsNullOrWhiteSpace(step.BodyId) ? q.BodyId : step.BodyId,
                State = OrderStepState.Pending,
            };
            var nextSteps = q.Steps.Add(normalized);
            var reactivate = q.State is OperationLifecycleState.Draft or OperationLifecycleState.Completed;
            var nextIdx = reactivate ? nextSteps.Length - 1 : q.ActiveStepIndex;
            var updated = q with
            {
                Steps = nextSteps,
                State = reactivate ? OperationLifecycleState.Active : q.State,
                ActiveStepIndex = nextIdx,
                LastUpdatedTicks = simulation.AtTicks,
                StatusMessage = $"Appended '{normalized.Label}' ({nextSteps.Length} steps total).",
            };
            assetOrderQueues[queueId] = updated;
            ScheduleOrderQueueBoundaryLocked(updated);
            shouldStart = updated.State == OperationLifecycleState.Active && updated.ActiveInterrupt is null
                && updated.ActiveStepIndex < updated.Steps.Length && updated.Steps[updated.ActiveStepIndex].State == OrderStepState.Pending;
        }

        if (shouldStart)
            StartActiveQueueStep(queueId, surveyPacks);

        lock (gate)
            return assetOrderQueues[queueId];
    }

    public AssetOrderQueue RemoveQueueStep(string queueId, string stepId)
    {
        lock (gate)
        {
            if (!assetOrderQueues.TryGetValue(queueId, out var q))
                throw new KeyNotFoundException($"Order queue '{queueId}' was not found.");
            var idx = -1;
            for (var i = 0; i < q.Steps.Length; i++)
            {
                if (string.Equals(q.Steps[i].StepId, stepId, StringComparison.Ordinal))
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0)
                return q;
            var nextSteps = q.Steps.RemoveAt(idx);
            var nextIdx = nextSteps.Length == 0 ? 0 : Math.Clamp(q.ActiveStepIndex, 0, nextSteps.Length - 1);
            var updated = q with
            {
                Steps = nextSteps,
                ActiveStepIndex = nextIdx,
                State = nextSteps.Length == 0 ? OperationLifecycleState.Draft : q.State,
                LastUpdatedTicks = simulation.AtTicks,
            };
            assetOrderQueues[queueId] = updated;
            ScheduleOrderQueueBoundaryLocked(updated);
            return updated;
        }
    }

    public AssetOrderQueue ReorderQueueStep(string queueId, string stepId, int delta)
    {
        lock (gate)
        {
            if (!assetOrderQueues.TryGetValue(queueId, out var q))
                throw new KeyNotFoundException($"Order queue '{queueId}' was not found.");
            var idx = -1;
            for (var i = 0; i < q.Steps.Length; i++)
            {
                if (string.Equals(q.Steps[i].StepId, stepId, StringComparison.Ordinal))
                {
                    idx = i;
                    break;
                }
            }
            var target = idx + delta;
            if (idx < 0 || target < 0 || target >= q.Steps.Length || idx == target)
                return q;
            var item = q.Steps[idx];
            var nextSteps = q.Steps.RemoveAt(idx).Insert(target, item);
            var updated = q with { Steps = nextSteps, LastUpdatedTicks = simulation.AtTicks };
            assetOrderQueues[queueId] = updated;
            ScheduleOrderQueueBoundaryLocked(updated);
            return updated;
        }
    }

    public AssetOrderQueue UpdateOrderQueueSettings(
        string queueId,
        bool? repeatQueue = null,
        OperationLifecycleState? state = null,
        OperationNotificationPolicy? notificationPolicy = null)
    {
        lock (gate)
        {
            if (!assetOrderQueues.TryGetValue(queueId, out var q))
                throw new KeyNotFoundException($"Order queue '{queueId}' was not found.");
            var updated = q with
            {
                RepeatQueue = repeatQueue ?? q.RepeatQueue,
                State = state ?? q.State,
                NotificationPolicy = notificationPolicy ?? q.NotificationPolicy,
                LastUpdatedTicks = simulation.AtTicks,
            };
            assetOrderQueues[queueId] = updated;
            ScheduleOrderQueueBoundaryLocked(updated);
            return updated;
        }
    }

    public AssetOrderQueue AddConditionalRuleToQueue(string queueId, ConditionalInterruptRule rule)
    {
        lock (gate)
        {
            if (!assetOrderQueues.TryGetValue(queueId, out var q))
                throw new KeyNotFoundException($"Order queue '{queueId}' was not found.");
            var normalized = rule with
            {
                RuleId = string.IsNullOrWhiteSpace(rule.RuleId)
                    ? FormattableString.Invariant($"rule-{nextOperationsSeq++:000000}")
                    : rule.RuleId,
                CooldownSeconds = Math.Max(60, rule.CooldownSeconds),
            };
            var updated = q with
            {
                ConditionalRules = q.ConditionalRules.Add(normalized),
                LastUpdatedTicks = simulation.AtTicks,
            };
            assetOrderQueues[queueId] = updated;
            AppendOperationHistoryLocked(q.SystemId, q.BodyId, "Rule", $"Added conditional rule on {q.AssetName}",
                $"{normalized.Name}: enter {normalized.EnterThreshold}, exit {normalized.ExitThreshold} (cooldown {normalized.CooldownSeconds}s).", queueId);
            return updated;
        }
    }

    public AssetOrderQueue RemoveConditionalRuleFromQueue(string queueId, string ruleId)
    {
        lock (gate)
        {
            if (!assetOrderQueues.TryGetValue(queueId, out var q))
                throw new KeyNotFoundException($"Order queue '{queueId}' was not found.");
            var next = q.ConditionalRules.Where(r => !string.Equals(r.RuleId, ruleId, StringComparison.Ordinal)).ToImmutableArray();
            var updated = q with { ConditionalRules = next, LastUpdatedTicks = simulation.AtTicks };
            assetOrderQueues[queueId] = updated;
            return updated;
        }
    }

    /// <summary>
    /// Pushes a lossless diversion onto the 3-slot Interrupt Stack, preserving the active step and return anchor.
    /// </summary>
    public AssetOrderQueue PushInterruptDiversion(
        string queueId,
        string reason,
        InterruptSlotKind slot,
        OrderStepActionKind diversionAction,
        string? destinationFacilityId = null,
        string? commodityId = null,
        double quantityKg = 0.0,
        int waitDurationSeconds = 1_800)
    {
        lock (gate)
        {
            if (!assetOrderQueues.TryGetValue(queueId, out var q))
                throw new KeyNotFoundException($"Order queue '{queueId}' was not found.");

            var now = simulation.AtTicks;
            double? retLat = null;
            double? retLon = null;
            if (planetaryEntities.TryGetValue(q.AssetId, out var ent))
            {
                retLat = double.RadiansToDegrees(ent.Location.LatitudeRadians);
                retLon = double.RadiansToDegrees(ent.Location.LongitudeRadians);
            }

            var divStepId = FormattableString.Invariant($"div-{nextOperationsSeq++:000000}");
            var durationSec = Math.Max(300, waitDurationSeconds);
            var divStep = new QueuedOrderStep(
                StepId: divStepId,
                Action: diversionAction,
                Label: $"Diversion ({slot}): {reason}",
                SystemId: q.SystemId,
                BodyId: q.BodyId,
                DestinationFacilityId: destinationFacilityId,
                CommodityId: commodityId,
                QuantityKg: quantityKg,
                WaitDurationSeconds: durationSec,
                State: OrderStepState.InProgress,
                StartedAtTicks: now,
                CompletesAtTicks: checked(now + durationSec * TimeSpan.TicksPerSecond),
                StatusMessage: $"Executing lossless diversion; will resume step #{q.ActiveStepIndex + 1} upon completion.");

            var nextSteps = q.Steps;
            if (q.ActiveStepIndex >= 0 && q.ActiveStepIndex < nextSteps.Length)
            {
                nextSteps = nextSteps.SetItem(q.ActiveStepIndex, nextSteps[q.ActiveStepIndex] with
                {
                    State = OrderStepState.Interrupted,
                    StatusMessage = $"Paused by {slot}: {reason}",
                });
            }

            var anchor = new InterruptReturnAnchor(
                ResumeStepIndex: q.ActiveStepIndex,
                Reason: reason,
                Slot: slot,
                InterruptedAtTicks: now,
                ReturnLatitudeDegrees: retLat,
                ReturnLongitudeDegrees: retLon,
                ActiveDiversionStepId: divStepId);

            var updated = q with
            {
                Steps = nextSteps,
                ActiveInterrupt = anchor,
                ActiveDiversionStep = divStep,
                State = OperationLifecycleState.Active,
                LastUpdatedTicks = now,
                StatusMessage = $"Interrupted ({slot}): {reason}. Original step #{q.ActiveStepIndex + 1} preserved.",
            };
            assetOrderQueues[queueId] = updated;
            ScheduleOrderQueueBoundaryLocked(updated);
            AppendOperationHistoryLocked(q.SystemId, q.BodyId, "Interrupt", $"Interrupted {q.AssetName}",
                $"{slot}: {reason}. Preserved step #{q.ActiveStepIndex + 1} return anchor.", queueId);
            return updated;
        }
    }

    /// <summary>Pops the Interrupt Stack and seamlessly resumes the preserved step at its return anchor.</summary>
    public AssetOrderQueue ResumeFromInterruptDiversion(string queueId, PlanetarySurveyPacks? surveyPacks = null)
    {
        lock (gate)
        {
            if (!assetOrderQueues.TryGetValue(queueId, out var q))
                throw new KeyNotFoundException($"Order queue '{queueId}' was not found.");
            if (q.ActiveInterrupt is null)
                return q;

            var resumeIdx = Math.Clamp(q.ActiveInterrupt.ResumeStepIndex, 0, Math.Max(0, q.Steps.Length - 1));
            var nextSteps = q.Steps;
            if (resumeIdx < nextSteps.Length)
            {
                nextSteps = nextSteps.SetItem(resumeIdx, nextSteps[resumeIdx] with
                {
                    State = OrderStepState.Pending,
                    StatusMessage = "Resumed from interrupt return anchor.",
                });
            }

            var updated = q with
            {
                Steps = nextSteps,
                ActiveStepIndex = resumeIdx,
                ActiveInterrupt = null,
                ActiveDiversionStep = null,
                LastUpdatedTicks = simulation.AtTicks,
                StatusMessage = $"Diversion cleared; resumed base assignment at step #{resumeIdx + 1}.",
            };
            assetOrderQueues[queueId] = updated;
            ScheduleOrderQueueBoundaryLocked(updated);
            AppendOperationHistoryLocked(q.SystemId, q.BodyId, "Interrupt", $"Resumed {q.AssetName}",
                $"Cleared diversion '{q.ActiveInterrupt.Reason}' and resumed step #{resumeIdx + 1}.", queueId);
        }

        StartActiveQueueStep(queueId, surveyPacks);

        lock (gate)
            return assetOrderQueues[queueId];
    }

    public bool DeleteOrderQueue(string queueId)
    {
        lock (gate)
        {
            if (!assetOrderQueues.Remove(queueId, out var removed))
                return false;
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.OperationsCheck, $"queue:{queueId}", null);
            AppendOperationHistoryLocked(removed.SystemId, removed.BodyId, "OrderQueue", $"Deleted queue for {removed.AssetName}",
                "Order queue removed.", queueId);
            return true;
        }
    }

    /// <summary>
    /// Aurora-style Future-State ("Shadow State") preview across an ordered sequence of steps before committing.
    /// Tracks projected location, cargo hold mass, ETAs, and downstream feasibility warnings.
    /// </summary>
    public ImmutableArray<OrderStepShadowProjection> PreviewOrderQueueShadowState(
        string systemId,
        string? bodyId,
        string assetId,
        IReadOnlyList<QueuedOrderStep> steps)
    {
        lock (gate)
            return PreviewOrderQueueShadowStateLocked(systemId, bodyId, assetId, steps);
    }

    private ImmutableArray<OrderStepShadowProjection> PreviewOrderQueueShadowStateLocked(
        string systemId,
        string? bodyId,
        string assetId,
        IReadOnlyList<QueuedOrderStep> steps)
    {
        var cursorTicks = simulation.AtTicks;
        var currentLocation = bodyId ?? systemId;
        string? projectedBodyId = bodyId;
        string? projectedDockedFacId = null;
        double projectedCargoKg = 0.0;
        double maxHoldKg = 15_000.0;
        double? projectedPropKg = null;
        double? projectedPropCapKg = null;

        if (planetaryEntities.TryGetValue(assetId, out var ent))
        {
            currentLocation = $"{ent.BodyId} ({double.RadiansToDegrees(ent.Location.LatitudeRadians):F1}°, {double.RadiansToDegrees(ent.Location.LongitudeRadians):F1}°)";
            projectedBodyId = ent.BodyId;
            if (ent.CargoHold is not null)
                projectedCargoKg = ent.CargoHold.Stocks.Sum(s => s.StoredKg);
            if (CargoHoldSpec.TryForPlanetaryEntity(ent.Kind) is { } holdSpec)
                maxHoldKg = holdSpec.MaxMassKg;
        }
        else if (economicFacilities.TryGetValue(assetId, out var fac))
        {
            currentLocation = fac.Name;
            projectedBodyId = fac.BodyId;
            maxHoldKg = 120_000.0;
        }
        else
        {
            // Check live spacecraft telemetry & cargo hold for orbital shadow-state!
            if (spacecraftCargo.TryGetValue(assetId, out var shipCargo))
            {
                projectedDockedFacId = shipCargo.DockedFacilityId;
                projectedCargoKg = shipCargo.CargoHold.Stocks.Sum(s => s.StoredKg);
                maxHoldKg = Math.Max(1.0, shipCargo.CargoHold.Capacities.Sum(c => c.MaxMassKg));
                if (!string.IsNullOrWhiteSpace(projectedDockedFacId))
                    currentLocation = FacilityNameLocked(projectedDockedFacId);
            }
            else if (assetId.Contains("freighter", StringComparison.OrdinalIgnoreCase)
                || assetId.Contains("shuttle", StringComparison.OrdinalIgnoreCase))
            {
                maxHoldKg = CargoHoldSpec.OrbitalFreighterDefault.MaxMassKg;
            }

            foreach (var sys in simulation.ActiveSystemIds)
            {
                var tel = simulation.CaptureSystemSpacecraftTelemetry(sys)
                    .FirstOrDefault(t => string.Equals(t.Id, assetId, StringComparison.Ordinal));
                if (tel?.ShipStatus?.Propulsion is { } p)
                {
                    projectedPropKg = p.AvailablePropellantKg;
                    projectedPropCapKg = Math.Max(p.AvailablePropellantKg, 20_000.0);
                    break;
                }
            }
        }

        var results = ImmutableArray.CreateBuilder<OrderStepShadowProjection>(steps.Count);
        foreach (var step in steps)
        {
            cursorTicks = checked(cursorTicks + Math.Max(0, step.DelayBeforeStartSeconds) * TimeSpan.TicksPerSecond);
            var startTicks = cursorTicks;
            double durationSec;
            bool feasible = true;
            string? warning = null;
            string summary;

            switch (step.Action)
            {
                case OrderStepActionKind.WaitDuration:
                case OrderStepActionKind.HoldStandby:
                    durationSec = Math.Max(60, step.WaitDurationSeconds > 0 ? step.WaitDurationSeconds : 1800);
                    summary = $"Hold at {currentLocation} for {durationSec / 60.0:F0} min.";
                    break;

                case OrderStepActionKind.OrbitalCourseTransit:
                    projectedDockedFacId = null; // Auto-undocks on departure
                    var destBody = step.BodyId ?? step.DestinationFacilityId ?? "destination";
                    projectedBodyId = destBody;
                    currentLocation = $"Orbit of {destBody}";
                    durationSec = step.RoutePreference switch
                    {
                        CourseRoutePreference.Efficient => 96 * 3_600,
                        CourseRoutePreference.Direct => 36 * 3_600,
                        _ => 24 * 3_600,
                    };
                    if (projectedPropKg.HasValue)
                    {
                        var estBurn = step.RoutePreference == CourseRoutePreference.Fastest ? 4_500.0 : 1_800.0;
                        if (projectedPropKg.Value < estBurn * 0.5)
                            warning = $"Low projected propellant ({projectedPropKg.Value:F0} kg); queue a Dock -> Refuel stopover first.";
                        projectedPropKg = Math.Max(0.0, projectedPropKg.Value - estBurn);
                    }
                    summary = $"{step.RoutePreference} orbital course to {destBody} ({step.ArrivalKind ?? "approach"}).";
                    break;

                case OrderStepActionKind.DockAtFacility:
                    durationSec = 600;
                    var dockId = step.DestinationFacilityId;
                    projectedDockedFacId = dockId;
                    currentLocation = dockId is not null ? FacilityNameLocked(dockId) : "Orbital Dock";
                    summary = $"Dock at {currentLocation} (unlocks Refuel & Orbital Cargo for subsequent steps).";
                    break;

                case OrderStepActionKind.UndockFromFacility:
                    durationSec = 300;
                    projectedDockedFacId = null;
                    summary = "Undock into free orbital flight.";
                    break;

                case OrderStepActionKind.HaulCommodity:
                    durationSec = 5_400;
                    var destName = step.DestinationFacilityId is not null ? FacilityNameLocked(step.DestinationFacilityId) : (step.BodyId ?? currentLocation);
                    var origName = step.OriginFacilityId is not null ? FacilityNameLocked(step.OriginFacilityId) : currentLocation;
                    if (step.QuantityKg > maxHoldKg)
                        warning = $"Requested {step.QuantityKg / 1000.0:F1} t exceeds single-trip hold ({maxHoldKg / 1000.0:F1} t).";
                    if (step.OriginFacilityId is not null && step.CommodityId is not null
                        && economicFacilities.TryGetValue(step.OriginFacilityId, out var origFac)
                        && origFac.Inventory.AvailableKg(step.CommodityId) < Math.Min(step.QuantityKg, 100.0))
                    {
                        warning = $"Origin '{origFac.Name}' currently holds {origFac.Inventory.AvailableKg(step.CommodityId) / 1000.0:F1} t {step.CommodityId}.";
                    }
                    currentLocation = destName;
                    projectedCargoKg = 0.0;
                    summary = $"Haul {Math.Min(step.QuantityKg, maxHoldKg) / 1000.0:F1} t {step.CommodityId ?? "cargo"} from {origName} -> {destName}.";
                    break;

                case OrderStepActionKind.LoadCargo:
                    durationSec = Math.Max(120, step.QuantityKg / 15.0);
                    if (projectedCargoKg + step.QuantityKg > maxHoldKg)
                    {
                        feasible = false;
                        warning = $"Projected cargo {(projectedCargoKg + step.QuantityKg) / 1000.0:F1} t exceeds capacity {maxHoldKg / 1000.0:F1} t.";
                    }
                    projectedCargoKg = Math.Min(maxHoldKg, projectedCargoKg + Math.Max(0, step.QuantityKg));
                    summary = $"Load {step.QuantityKg / 1000.0:F1} t {step.CommodityId ?? "cargo"}; projected aboard: {projectedCargoKg / 1000.0:F1} t.";
                    break;

                case OrderStepActionKind.UnloadCargo:
                    durationSec = Math.Max(120, Math.Max(step.QuantityKg, projectedCargoKg) / 15.0);
                    if (projectedCargoKg <= 1e-3 && step.QuantityKg > 0)
                        warning = "Shadow state predicts hold will already be empty at this step.";
                    projectedCargoKg = Math.Max(0.0, projectedCargoKg - (step.QuantityKg > 0 ? step.QuantityKg : projectedCargoKg));
                    summary = $"Unload at {currentLocation}; projected remaining aboard: {projectedCargoKg / 1000.0:F1} t.";
                    break;

                case OrderStepActionKind.MoveToCoordinates:
                    durationSec = 3_600;
                    if (!string.IsNullOrWhiteSpace(step.DestinationFacilityId))
                        currentLocation = FacilityNameLocked(step.DestinationFacilityId);
                    else if (step.TargetLatitudeDegrees.HasValue && step.TargetLongitudeDegrees.HasValue)
                        currentLocation = $"{step.BodyId ?? bodyId} ({step.TargetLatitudeDegrees:F1}°, {step.TargetLongitudeDegrees:F1}°)";
                    summary = $"Transit to {currentLocation} carrying {projectedCargoKg / 1000.0:F1} t.";
                    break;

                case OrderStepActionKind.SurfaceToOrbitTransfer:
                    durationSec = 2_400;
                    currentLocation = step.DestinationFacilityId is not null ? FacilityNameLocked(step.DestinationFacilityId) : "Orbital Dock";
                    summary = $"Spaceport transfer {step.QuantityKg / 1000.0:F1} t {step.CommodityId ?? "cargo"} -> {currentLocation}.";
                    break;

                case OrderStepActionKind.SurveyBody:
                    durationSec = 24 * 3_600;
                    var surveyTarget = step.BodyId ?? projectedBodyId ?? systemId;
                    summary = $"24h Orbital Detailed Resource Survey of {surveyTarget}.";
                    break;

                case OrderStepActionKind.RunProductionBatch:
                    durationSec = 3_600 * Math.Max(1.0, step.QuantityKg > 0 ? step.QuantityKg : 4.0);
                    summary = $"Produce {Math.Max(1.0, step.QuantityKg > 0 ? step.QuantityKg : 4.0):F0} batch(es) of '{step.RecipeId ?? "recipe"}' at {currentLocation}.";
                    break;

                case OrderStepActionKind.StartResearchProject:
                    durationSec = 24 * 3_600;
                    summary = $"Start research on '{step.TechId ?? "technology"}' at {currentLocation}.";
                    break;

                case OrderStepActionKind.RefuelAndService:
                    durationSec = 900;
                    if (projectedPropCapKg.HasValue)
                        projectedPropKg = projectedPropCapKg.Value;
                    summary = projectedDockedFacId is not null
                        ? $"Refuel reaction mass from {FacilityNameLocked(projectedDockedFacId)} (tank restored to 100%)."
                        : $"Service & standby check at {currentLocation}.";
                    break;

                default:
                    durationSec = 3_600;
                    summary = $"Execute {step.Action} at {currentLocation}.";
                    break;
            }

            var endTicks = checked(startTicks + (long)(durationSec * TimeSpan.TicksPerSecond));
            cursorTicks = endTicks;
            results.Add(new OrderStepShadowProjection(
                StepId: string.IsNullOrWhiteSpace(step.StepId) ? $"preview-{results.Count + 1}" : step.StepId,
                ProjectedStartTicks: startTicks,
                ProjectedEndTicks: endTicks,
                ProjectedDurationSeconds: durationSec,
                ProjectedLocationLabel: currentLocation,
                ProjectedCargoMassKg: Math.Round(projectedCargoKg, 1),
                Feasible: feasible,
                ForecastSummary: summary,
                Warning: warning,
                ProjectedBodyId: projectedBodyId,
                ProjectedDockedFacilityId: projectedDockedFacId,
                ProjectedPropellantKg: projectedPropKg is { } pVal ? Math.Round(pVal, 1) : null,
                ProjectedPropellantCapacityKg: projectedPropCapKg is { } pCap ? Math.Round(pCap, 1) : null));
        }
        return results.ToImmutable();
    }

    private void StartActiveQueueStep(string queueId, PlanetarySurveyPacks? surveyPacks)
    {
        AssetOrderQueue queue;
        QueuedOrderStep step;
        lock (gate)
        {
            if (!assetOrderQueues.TryGetValue(queueId, out queue!))
                return;
            if (queue.State != OperationLifecycleState.Active || queue.ActiveInterrupt is not null)
                return;
            if (queue.ActiveStepIndex < 0 || queue.ActiveStepIndex >= queue.Steps.Length)
                return;
            step = queue.Steps[queue.ActiveStepIndex];
            if (step.State != OrderStepState.Pending)
                return;
        }

        var now = simulation.AtTicks;
        string? boundRef = null;
        long? completesAt = null;
        string statusMsg = $"Executing {step.Label}.";

        if (step.Action == OrderStepActionKind.HaulCommodity
            && !string.IsNullOrWhiteSpace(step.BodyId)
            && !string.IsNullOrWhiteSpace(step.OriginFacilityId)
            && !string.IsNullOrWhiteSpace(step.DestinationFacilityId)
            && !string.IsNullOrWhiteSpace(step.CommodityId))
        {
            try
            {
                var summary = ResolveSummary(SystemId.Parse(step.SystemId));
                var haul = AssignPlanetaryHaulOrder(
                    queue.OwnerId,
                    summary,
                    step.BodyId,
                    queue.AssetId,
                    step.OriginFacilityId,
                    step.DestinationFacilityId,
                    step.CommodityId,
                    Math.Max(100.0, step.QuantityKg),
                    repeat: false,
                    surveyPacks);
                boundRef = $"transport:{haul.OrderId}";
                completesAt = haul.ActionCompletesAtTicks ?? checked(now + 2 * TimeSpan.TicksPerHour);
                statusMsg = $"Haul {haul.OrderId} in progress ({haul.State}).";
            }
            catch (Exception ex)
            {
                boundRef = "retry:transport";
                completesAt = checked(now + TimeSpan.TicksPerHour);
                statusMsg = $"Waiting to dispatch haul: {ex.Message}";
            }
        }
        else if (step.Action == OrderStepActionKind.SurveyBody && !string.IsNullOrWhiteSpace(step.BodyId))
        {
            try
            {
                var summary = ResolveSummary(SystemId.Parse(step.SystemId));
                var survey = StartResourceSurvey(queue.OwnerId, summary, step.BodyId, ResourceSurveyOrderKind.OrbitalDetailedScan, surveyPacks: surveyPacks);
                boundRef = $"survey:{survey.OrderId}";
                completesAt = survey.CompletesAtTicks;
                statusMsg = $"Survey {survey.OrderId} active.";
            }
            catch (Exception ex)
            {
                boundRef = "retry:survey";
                completesAt = checked(now + TimeSpan.TicksPerHour);
                statusMsg = $"Survey deferred: {ex.Message}";
            }
        }
        else if (step.Action == OrderStepActionKind.RunProductionBatch
            && !string.IsNullOrWhiteSpace(step.DestinationFacilityId ?? queue.AssetId)
            && !string.IsNullOrWhiteSpace(step.RecipeId))
        {
            try
            {
                var targetFac = !string.IsNullOrWhiteSpace(step.DestinationFacilityId) ? step.DestinationFacilityId : queue.AssetId;
                var batches = Math.Max(1.0, step.QuantityKg > 0 ? step.QuantityKg : 4.0);
                var updatedFac = UpsertProductionOrder(targetFac, step.RecipeId, 4, ProductionOrderMode.FixedBatches, batches, true);
                var createdOrder = updatedFac.Orders.LastOrDefault(o => string.Equals(o.RecipeId, step.RecipeId, StringComparison.Ordinal));
                boundRef = createdOrder is not null ? $"prod:{targetFac}:{createdOrder.OrderId}" : "retry:prod";
                completesAt = checked(now + (long)(batches * TimeSpan.TicksPerHour));
                statusMsg = $"Queued {batches:F0} batch(es) of {step.RecipeId} on {updatedFac.Name}.";
            }
            catch (Exception ex)
            {
                boundRef = "retry:prod";
                completesAt = checked(now + TimeSpan.TicksPerHour);
                statusMsg = $"Production deferred: {ex.Message}";
            }
        }
        else if (step.Action == OrderStepActionKind.OrbitalCourseTransit)
        {
            (boundRef, completesAt, statusMsg) = TryExecuteOrbitalCourseStep(queue, step);
        }
        else if (step.Action == OrderStepActionKind.DockAtFacility)
        {
            (boundRef, completesAt, statusMsg) = TryExecuteDockStep(queue, step);
        }
        else if (step.Action == OrderStepActionKind.UndockFromFacility)
        {
            (boundRef, completesAt, statusMsg) = TryExecuteUndockStep(queue);
        }
        else if (step.Action == OrderStepActionKind.StartResearchProject)
        {
            (boundRef, completesAt, statusMsg) = TryExecuteStartResearchStep(queue, step);
        }
        else if (step.Action == OrderStepActionKind.RefuelAndService
            && string.Equals(queue.AssetKind, "Spacecraft", StringComparison.OrdinalIgnoreCase))
        {
            (boundRef, completesAt, statusMsg) = TryExecuteSpacecraftRefuelStep(queue, step);
        }
        else if (step.Action == OrderStepActionKind.MoveToCoordinates)
        {
            (boundRef, completesAt, statusMsg) = TryExecutePlanetaryMoveStep(queue, step, surveyPacks);
        }
        else if (step.Action == OrderStepActionKind.SurfaceToOrbitTransfer)
        {
            (boundRef, completesAt, statusMsg) = TryExecuteSurfaceToOrbitStep(queue, step, surveyPacks);
        }
        else if (step.Action == OrderStepActionKind.LoadCargo)
        {
            (boundRef, completesAt, statusMsg) = TryExecuteDirectCargoStep(queue, step, isLoad: true);
        }
        else if (step.Action == OrderStepActionKind.UnloadCargo)
        {
            (boundRef, completesAt, statusMsg) = TryExecuteDirectCargoStep(queue, step, isLoad: false);
        }
        else
        {
            var durSec = step.WaitDurationSeconds > 0 ? step.WaitDurationSeconds : 1_800;
            completesAt = checked(now + durSec * TimeSpan.TicksPerSecond);
            statusMsg = $"Executing {step.Action} ({durSec / 60.0:F0} min).";
        }

        lock (gate)
        {
            if (!assetOrderQueues.TryGetValue(queueId, out var latest) || latest.ActiveStepIndex >= latest.Steps.Length)
                return;
            var isDeferredRetry = boundRef is not null && boundRef.StartsWith("retry:", StringComparison.Ordinal);
            var updatedStep = latest.Steps[latest.ActiveStepIndex] with
            {
                State = isDeferredRetry ? OrderStepState.Blocked : OrderStepState.InProgress,
                BoundDomainRef = boundRef ?? latest.Steps[latest.ActiveStepIndex].BoundDomainRef,
                StartedAtTicks = now,
                CompletesAtTicks = completesAt,
                StatusMessage = statusMsg,
            };
            var updatedQueue = latest with
            {
                Steps = latest.Steps.SetItem(latest.ActiveStepIndex, updatedStep),
                LastUpdatedTicks = now,
                StatusMessage = statusMsg,
            };
            assetOrderQueues[queueId] = updatedQueue;
            ScheduleOrderQueueBoundaryLocked(updatedQueue);
        }
    }

    // =========================================================================
    // Event-Driven Scheduler Callback (No Per-Second Polling)
    // =========================================================================

    private void AdvanceOperationsAt(
        long atTicks,
        HashSet<string> dueOperationKeys,
        PlanetarySurveyPacks? surveyPacks,
        Dictionary<string, PlanetaryGeography.PlanetaryWorld> worldCache,
        List<TerrestrialEventSpec> pendingEvents)
    {
        _ = worldCache;
        var queuesToStart = new List<string>();
        var missionsToEval = new List<string>();

        lock (gate)
        {
            // 1. Advance order queues whose diversion, step, or bound haul completed.
            foreach (var q in assetOrderQueues.Values.OrderBy(x => x.QueueId, StringComparer.Ordinal).ToList())
            {
                if (q.State != OperationLifecycleState.Active)
                    continue;

                var updated = q;

                // Evaluate active diversion completion first.
                if (updated.ActiveDiversionStep is { CompletesAtTicks: { } divEnd } && atTicks >= divEnd)
                {
                    var resumeIdx = updated.ActiveInterrupt is not null
                        ? Math.Clamp(updated.ActiveInterrupt.ResumeStepIndex, 0, Math.Max(0, updated.Steps.Length - 1))
                        : updated.ActiveStepIndex;
                    var nextSteps = updated.Steps;
                    if (resumeIdx < nextSteps.Length)
                        nextSteps = nextSteps.SetItem(resumeIdx, nextSteps[resumeIdx] with { State = OrderStepState.Pending, StatusMessage = "Resumed after diversion." });

                    updated = updated with
                    {
                        Steps = nextSteps,
                        ActiveStepIndex = resumeIdx,
                        ActiveInterrupt = null,
                        ActiveDiversionStep = null,
                        LastUpdatedTicks = atTicks,
                        StatusMessage = $"Diversion completed; resumed step #{resumeIdx + 1}.",
                    };
                    assetOrderQueues[q.QueueId] = updated;
                    AppendOperationHistoryLocked(updated.SystemId, updated.BodyId, "Interrupt", $"Resumed {updated.AssetName}",
                        $"Diversion finished; restored base assignment step #{resumeIdx + 1}.", q.QueueId);
                    pendingEvents.Add(new(updated.SystemId, updated.BodyId ?? string.Empty, updated.AssetId, atTicks, EventQueueResumed,
                        $"Diversion completed for {updated.AssetName}; resumed step #{resumeIdx + 1}.",
                        ShouldInterrupt: updated.NotificationPolicy == OperationNotificationPolicy.PauseClock));
                    queuesToStart.Add(q.QueueId);
                    ScheduleOrderQueueBoundaryLocked(updated);
                    continue;
                }

                // Evaluate hysteresis-gated conditional rules when not already diverted.
                if (updated.ActiveInterrupt is null && !updated.ConditionalRules.IsDefaultOrEmpty)
                {
                    var triggeredRule = EvaluateConditionalRulesLocked(updated, atTicks);
                    if (assetOrderQueues.TryGetValue(q.QueueId, out var postRuleQueue))
                        updated = updated with { ConditionalRules = postRuleQueue.ConditionalRules };
                    if (triggeredRule is not null)
                    {
                        var anchor = new InterruptReturnAnchor(updated.ActiveStepIndex, $"Rule '{triggeredRule.Name}' triggered.", InterruptSlotKind.ActiveDiversion, atTicks);
                        var divStep = new QueuedOrderStep(
                            FormattableString.Invariant($"div-{nextOperationsSeq++:000000}"),
                            triggeredRule.DiversionAction,
                            $"Auto-Diversion: {triggeredRule.Name}",
                            updated.SystemId,
                            updated.BodyId,
                            DestinationFacilityId: triggeredRule.DiversionTargetId,
                            CommodityId: triggeredRule.CommodityId,
                            WaitDurationSeconds: 1_800,
                            State: OrderStepState.InProgress,
                            StartedAtTicks: atTicks,
                            CompletesAtTicks: checked(atTicks + 1_800L * TimeSpan.TicksPerSecond),
                            StatusMessage: $"Hysteresis rule triggered; returning to step #{updated.ActiveStepIndex + 1} afterward.");
                        var nextSteps = updated.Steps;
                        if (updated.ActiveStepIndex < nextSteps.Length)
                            nextSteps = nextSteps.SetItem(updated.ActiveStepIndex, nextSteps[updated.ActiveStepIndex] with { State = OrderStepState.Interrupted });

                        updated = updated with
                        {
                            Steps = nextSteps,
                            ActiveInterrupt = anchor,
                            ActiveDiversionStep = divStep,
                            LastUpdatedTicks = atTicks,
                            StatusMessage = $"Diverted by conditional rule '{triggeredRule.Name}'.",
                        };
                        assetOrderQueues[q.QueueId] = updated;
                        AppendOperationHistoryLocked(updated.SystemId, updated.BodyId, "Interrupt", $"Rule triggered on {updated.AssetName}",
                            $"'{triggeredRule.Name}' diverted queue without erasing pending orders.", q.QueueId);
                        pendingEvents.Add(new(updated.SystemId, updated.BodyId ?? string.Empty, updated.AssetId, atTicks, EventQueueInterrupted,
                            $"Conditional rule '{triggeredRule.Name}' diverted {updated.AssetName}.",
                            ShouldInterrupt: updated.NotificationPolicy == OperationNotificationPolicy.PauseClock));
                        ScheduleOrderQueueBoundaryLocked(updated);
                        continue;
                    }
                }

                // Evaluate active step completion (or deferred-action retry).
                if (updated.ActiveStepIndex >= 0 && updated.ActiveStepIndex < updated.Steps.Length)
                {
                    var step = updated.Steps[updated.ActiveStepIndex];
                    if (step.State == OrderStepState.Blocked
                        || (step.BoundDomainRef is { } retryRef && retryRef.StartsWith("retry:", StringComparison.Ordinal)))
                    {
                        if (step.CompletesAtTicks is null || atTicks >= step.CompletesAtTicks.Value)
                        {
                            var retrySteps = updated.Steps.SetItem(updated.ActiveStepIndex, step with
                            {
                                State = OrderStepState.Pending,
                                BoundDomainRef = null,
                                CompletesAtTicks = null,
                                StatusMessage = "Retrying deferred action.",
                            });
                            updated = updated with
                            {
                                Steps = retrySteps,
                                LastUpdatedTicks = atTicks,
                                StatusMessage = $"Retrying step #{updated.ActiveStepIndex + 1}: {step.Label}.",
                            };
                            assetOrderQueues[q.QueueId] = updated;
                            queuesToStart.Add(q.QueueId);
                            ScheduleOrderQueueBoundaryLocked(updated);
                        }
                        continue;
                    }
                    var stepDone = false;
                    if (step.BoundDomainRef is { } bref && bref.StartsWith("transport:", StringComparison.Ordinal))
                    {
                        var oid = bref["transport:".Length..];
                        stepDone = !transportOrders.TryGetValue(oid, out var haul)
                            || haul.State is TransportOrderState.Delivered or TransportOrderState.Cancelled;
                    }
                    else if (step.BoundDomainRef is { } sref && sref.StartsWith("survey:", StringComparison.Ordinal))
                    {
                        var sid = sref["survey:".Length..];
                        stepDone = !activeSurveyOrders.ContainsKey(sid);
                    }
                    else if (step.BoundDomainRef is { } stoRef && stoRef.StartsWith("sto:", StringComparison.Ordinal))
                    {
                        var tid = stoRef["sto:".Length..];
                        stepDone = !surfaceToOrbitTransfers.TryGetValue(tid, out var tr)
                            || tr.State is SurfaceToOrbitTransferState.Delivered or SurfaceToOrbitTransferState.Cancelled;
                    }
                    else if (step.BoundDomainRef is { } moveRef && moveRef.StartsWith("move:", StringComparison.Ordinal))
                    {
                        var eid = moveRef["move:".Length..];
                        stepDone = !planetaryEntities.TryGetValue(eid, out var moved)
                            || moved.OperationalState is PlanetaryOperationalState.Holding or PlanetaryOperationalState.Stationary or PlanetaryOperationalState.Loitering;
                    }
                    else if (step.BoundDomainRef is { } courseRef && courseRef.StartsWith("course:", StringComparison.Ordinal))
                    {
                        stepDone = step.CompletesAtTicks is { } cEnd && atTicks >= cEnd;
                    }
                    else if (step.BoundDomainRef is { } prodRef && prodRef.StartsWith("prod:", StringComparison.Ordinal))
                    {
                        var parts = prodRef.Split(':');
                        if (parts.Length >= 3 && economicFacilities.TryGetValue(parts[1], out var pFac))
                        {
                            var po = pFac.Orders.FirstOrDefault(o => string.Equals(o.OrderId, parts[2], StringComparison.Ordinal));
                            stepDone = po is null || (po.Mode == ProductionOrderMode.FixedBatches && (po.RemainingBatches ?? 0.0) <= 1e-6);
                        }
                        else
                        {
                            stepDone = true;
                        }
                    }
                    else if (step.BoundDomainRef is { } resRef && resRef.StartsWith("research:", StringComparison.Ordinal))
                    {
                        var rid = resRef["research:".Length..];
                        stepDone = !researchOrders.TryGetValue(rid, out var ro) || ro.Completed;
                    }
                    else if (step.CompletesAtTicks is { } endTicks && atTicks >= endTicks)
                    {
                        stepDone = true;
                    }

                    if (stepDone)
                    {
                        var nextSteps = updated.Steps.SetItem(updated.ActiveStepIndex, step with
                        {
                            State = OrderStepState.Completed,
                            CompletesAtTicks = atTicks,
                            StatusMessage = "Step completed.",
                        });
                        var nextIdx = updated.ActiveStepIndex + 1;
                        if (nextIdx >= nextSteps.Length)
                        {
                            if (updated.RepeatQueue && nextSteps.Length > 0)
                            {
                                var resetSteps = nextSteps.Select(s => s with
                                {
                                    State = OrderStepState.Pending,
                                    BoundDomainRef = null,
                                    StartedAtTicks = null,
                                    CompletesAtTicks = null,
                                    StatusMessage = "Queued for next cycle.",
                                }).ToImmutableArray();
                                updated = updated with
                                {
                                    Steps = resetSteps,
                                    ActiveStepIndex = 0,
                                    CompletedCycles = updated.CompletedCycles + 1,
                                    LastUpdatedTicks = atTicks,
                                    StatusMessage = $"Completed cycle #{updated.CompletedCycles + 1}; cycling queue.",
                                };
                                queuesToStart.Add(q.QueueId);
                                pendingEvents.Add(new(updated.SystemId, updated.BodyId ?? string.Empty, updated.AssetId, atTicks, EventQueueCycleCompleted,
                                    $"Order queue completed cycle #{updated.CompletedCycles} for {updated.AssetName}.",
                                    ShouldInterrupt: false));
                            }
                            else
                            {
                                updated = updated with
                                {
                                    Steps = nextSteps,
                                    State = OperationLifecycleState.Completed,
                                    CompletedCycles = updated.CompletedCycles + 1,
                                    LastUpdatedTicks = atTicks,
                                    StatusMessage = "All queued order steps completed.",
                                };
                                pendingEvents.Add(new(updated.SystemId, updated.BodyId ?? string.Empty, updated.AssetId, atTicks, EventQueueCycleCompleted,
                                    $"All queued order steps completed for {updated.AssetName}.",
                                    ShouldInterrupt: updated.NotificationPolicy == OperationNotificationPolicy.PauseClock));
                            }
                        }
                        else
                        {
                            updated = updated with
                            {
                                Steps = nextSteps,
                                ActiveStepIndex = nextIdx,
                                LastUpdatedTicks = atTicks,
                                StatusMessage = $"Advancing to step #{nextIdx + 1}: {nextSteps[nextIdx].Label}.",
                            };
                            queuesToStart.Add(q.QueueId);
                        }
                        assetOrderQueues[q.QueueId] = updated;
                        ScheduleOrderQueueBoundaryLocked(updated);
                    }
                    else if (dueOperationKeys.Contains($"queue:{q.QueueId}") && step.State == OrderStepState.Pending)
                    {
                        queuesToStart.Add(q.QueueId);
                    }
                }
            }

            // 2. Collect missions to evaluate (scheduled activations, relay leg refreshes, satisfaction checks).
            foreach (var m in operationMissions.Values.OrderBy(x => x.Priority).ThenBy(x => x.MissionId, StringComparer.Ordinal))
            {
                if (m.State is OperationLifecycleState.Active or OperationLifecycleState.Scheduled)
                    missionsToEval.Add(m.MissionId);
            }
        }

        foreach (var qid in queuesToStart)
            StartActiveQueueStep(qid, surveyPacks);

        foreach (var mid in missionsToEval)
            EvaluateAndBindMission(mid, surveyPacks);

        // 3. Reconcile parent Operation progress & completion.
        lock (gate)
        {
            foreach (var op in operations.Values.ToList())
            {
                if (op.State != OperationLifecycleState.Active || op.MissionIds.IsDefaultOrEmpty)
                    continue;
                var children = op.MissionIds
                    .Where(operationMissions.ContainsKey)
                    .Select(id => operationMissions[id])
                    .ToList();
                if (children.Count == 0)
                    continue;

                if (children.All(m => m.State is OperationLifecycleState.Completed or OperationLifecycleState.Satisfied))
                {
                    var allDone = children.All(m => m.State == OperationLifecycleState.Completed);
                    var nextOpState = allDone ? OperationLifecycleState.Completed : OperationLifecycleState.Satisfied;
                    operations[op.OperationId] = op with
                    {
                        State = nextOpState,
                        CompletedAtTicks = allDone ? atTicks : op.CompletedAtTicks,
                        StatusMessage = allDone ? "All subordinate missions completed." : "All mission objectives currently satisfied.",
                    };
                    AppendOperationHistoryLocked(op.SystemId, op.BodyId, "Operation", $"{op.Name} -> {nextOpState}",
                        operations[op.OperationId].StatusMessage ?? string.Empty, op.OperationId);
                    pendingEvents.Add(new(op.SystemId, op.BodyId ?? string.Empty, op.OperationId, atTicks, EventOperationCompleted,
                        $"Operation '{op.Name}' reached {nextOpState}.",
                        ShouldInterrupt: op.NotificationPolicy == OperationNotificationPolicy.PauseClock));
                }
            }
        }
    }

    private ConditionalInterruptRule? EvaluateConditionalRulesLocked(AssetOrderQueue queue, long atTicks)
    {
        for (var i = 0; i < queue.ConditionalRules.Length; i++)
        {
            var rule = queue.ConditionalRules[i];
            if (!rule.Enabled)
                continue;

            var metricValue = EvaluateRuleMetricLocked(queue, rule);
            if (rule.CurrentlyTriggered)
            {
                // Hysteresis exit check before rule can re-arm.
                var exited = rule.Metric == ConditionalRuleMetric.DestinationStorageFullPercent
                    ? metricValue <= rule.ExitThreshold
                    : metricValue >= rule.ExitThreshold;
                if (exited)
                {
                    var updatedRules = queue.ConditionalRules.SetItem(i, rule with { CurrentlyTriggered = false });
                    assetOrderQueues[queue.QueueId] = queue with { ConditionalRules = updatedRules };
                }
                continue;
            }

            if (rule.LastTriggeredTicks is { } last && (atTicks - last) < rule.CooldownSeconds * TimeSpan.TicksPerSecond)
                continue;

            var entered = rule.Metric switch
            {
                ConditionalRuleMetric.DestinationStorageFullPercent => metricValue >= rule.EnterThreshold,
                ConditionalRuleMetric.CarrierBlocked => metricValue >= 1.0,
                ConditionalRuleMetric.DistressInSystem => metricValue >= 1.0,
                _ => metricValue <= rule.EnterThreshold,
            };

            if (entered)
            {
                var updatedRules = queue.ConditionalRules.SetItem(i, rule with { CurrentlyTriggered = true, LastTriggeredTicks = atTicks });
                assetOrderQueues[queue.QueueId] = queue with { ConditionalRules = updatedRules };
                return rule;
            }
        }
        return null;
    }

    private double EvaluateRuleMetricLocked(AssetOrderQueue queue, ConditionalInterruptRule rule)
    {
        return rule.Metric switch
        {
            ConditionalRuleMetric.CarrierBlocked => transportOrders.Values.Any(o =>
                string.Equals(o.CarrierEntityId, queue.AssetId, StringComparison.Ordinal) && o.State == TransportOrderState.Blocked) ? 1.0 : 0.0,
            ConditionalRuleMetric.DistressInSystem => manualServiceRequests.Values.Any(r =>
                r.State == ServiceRequestState.Open && string.Equals(r.SystemId, queue.SystemId, StringComparison.Ordinal)
                && r.Kind is ServiceRequestKind.DistressAndTow or ServiceRequestKind.MedicalEvacuation) ? 1.0 : 0.0,
            ConditionalRuleMetric.DestinationStockLowKg when rule.DiversionTargetId is { } fid && rule.CommodityId is { } cid
                && economicFacilities.TryGetValue(fid, out var fac) => fac.Inventory.StoredKg(cid),
            ConditionalRuleMetric.OriginStockLowPercent when rule.DiversionTargetId is { } fid && rule.CommodityId is { } cid
                && economicFacilities.TryGetValue(fid, out var fac) => Math.Min(100.0, fac.Inventory.StoredKg(cid) / 200.0),
            ConditionalRuleMetric.DestinationStorageFullPercent when rule.DiversionTargetId is { } fid
                && economicFacilities.TryGetValue(fid, out var fac) => ComputeMaxStorageFillPercent(fac),
            ConditionalRuleMetric.PropellantLowPercent => EvaluateSpacecraftPropellantPercentLocked(queue.SystemId, queue.AssetId),
            _ => 50.0,
        };
    }

    private double EvaluateSpacecraftPropellantPercentLocked(string systemId, string shipId)
    {
        SystemId sysId;
        try
        {
            sysId = SystemId.Parse(systemId);
        }
        catch
        {
            return 100.0;
        }
        if (!simulation.ContainsContext(sysId))
            return 100.0;
        return simulation.MutateSystem(sysId, (_, movement) =>
        {
            if (!movement.ContainsSpacecraft(shipId))
                return 100.0;
            var prop = movement.PropulsionOf(shipId);
            if (prop is null || prop.Tank.CapacityKg <= 1e-3)
                return 100.0;
            return Math.Clamp((prop.Tank.QuantityKg / prop.Tank.CapacityKg) * 100.0, 0.0, 100.0);
        });
    }

    private static double ComputeMaxStorageFillPercent(EconomicFacility fac)
    {
        var usages = fac.Inventory.AllPoolUsages();
        double maxPct = 0.0;
        foreach (var u in usages)
        {
            if (u.MaxMassKg > 1e-3)
                maxPct = Math.Max(maxPct, (u.UsedMassKg / u.MaxMassKg) * 100.0);
        }
        return maxPct;
    }

    // =========================================================================
    // Service Requests (Demand Ledger) & Command Inbox
    // =========================================================================

    public ServiceRequest CreateManualServiceRequest(
        string ownerId,
        ServiceRequestKind kind,
        string title,
        string details,
        string systemId,
        string? bodyId = null,
        string? sourceEntityId = null,
        string? commodityId = null,
        double quantityKg = 0.0,
        int priority = 2,
        string? organizationName = null)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Service request title is required.");

        lock (gate)
        {
            var id = FormattableString.Invariant($"req-{nextOperationsSeq++:000000}");
            var req = new ServiceRequest(
                RequestId: id,
                OwnerId: string.IsNullOrWhiteSpace(ownerId) ? "civ-sol" : ownerId.Trim(),
                Kind: kind,
                State: ServiceRequestState.Open,
                Title: title.Trim(),
                Details: string.IsNullOrWhiteSpace(details) ? $"{kind} assistance requested." : details.Trim(),
                SystemId: systemId.Trim(),
                BodyId: string.IsNullOrWhiteSpace(bodyId) ? null : bodyId.Trim(),
                SourceEntityId: string.IsNullOrWhiteSpace(sourceEntityId) ? null : sourceEntityId.Trim(),
                CommodityId: string.IsNullOrWhiteSpace(commodityId) ? null : commodityId.Trim(),
                QuantityKg: Math.Max(0.0, quantityKg),
                Priority: Math.Clamp(priority, 1, 9),
                IsDerived: false,
                CreatedAtTicks: simulation.AtTicks,
                OrganizationName: string.IsNullOrWhiteSpace(organizationName) ? "Civil Dispatch" : organizationName.Trim());
            manualServiceRequests[id] = req;
            AppendOperationHistoryLocked(req.SystemId, req.BodyId, "Request", $"Filed {req.Title}",
                $"{req.Kind} priority P{req.Priority}.", id);

            // Notify any standing SupportAndRescue mission in this system!
            foreach (var m in operationMissions.Values.Where(m => m.State == OperationLifecycleState.Active && m.Kind == OperationMissionKind.SupportAndRescue && string.Equals(m.SystemId, req.SystemId, StringComparison.Ordinal)))
            {
                EnsureProposalLocked(
                    req.OwnerId,
                    CommandProposalKind.ClaimServiceRequest,
                    $"Assign {m.Name} to '{req.Title}'",
                    $"New {req.Kind} ticket matches standing support coverage ({m.OrganizationName}).",
                    m.OrganizationName,
                    m.CommanderName,
                    req.SystemId,
                    req.BodyId,
                    m.MissionId,
                    req.RequestId,
                    m.OriginFacilityId,
                    req.SourceEntityId,
                    req.CommodityId,
                    req.QuantityKg);
            }
            return req;
        }
    }

    public ServiceRequest ClaimOrUpdateServiceRequest(string requestId, ServiceRequestState nextState, string? missionId = null)
    {
        lock (gate)
        {
            if (manualServiceRequests.TryGetValue(requestId, out var existing))
            {
                var updated = existing with
                {
                    State = nextState,
                    ClaimedByMissionId = !string.IsNullOrWhiteSpace(missionId) ? missionId.Trim() : existing.ClaimedByMissionId,
                };
                manualServiceRequests[requestId] = updated;
                AppendOperationHistoryLocked(updated.SystemId, updated.BodyId, "Request", $"{updated.Title} -> {nextState}",
                    missionId is not null ? $"Claimed by mission {missionId}." : $"Updated to {nextState}.", requestId);
                return updated;
            }

            // Promoting a derived request into a tracked claimed record so status persists!
            var derived = BuildDerivedServiceRequestsLocked(observerId: "civ-sol", isOmniscient: true)
                .FirstOrDefault(r => string.Equals(r.RequestId, requestId, StringComparison.Ordinal))
                ?? throw new KeyNotFoundException($"Service request '{requestId}' was not found.");

            var persisted = derived with
            {
                State = nextState,
                IsDerived = false,
                ClaimedByMissionId = string.IsNullOrWhiteSpace(missionId) ? null : missionId.Trim(),
            };
            manualServiceRequests[requestId] = persisted;
            return persisted;
        }
    }

    public CommandProposal DecideCommandProposal(string proposalId, bool approve, string? note = null, PlanetarySurveyPacks? surveyPacks = null)
    {
        CommandProposal proposal;
        lock (gate)
        {
            if (!commandProposals.TryGetValue(proposalId, out proposal!))
                throw new KeyNotFoundException($"Command proposal '{proposalId}' was not found.");
            if (proposal.State != CommandProposalState.Pending)
                return proposal;

            proposal = proposal with
            {
                State = approve ? CommandProposalState.Approved : CommandProposalState.Rejected,
                DecidedAtTicks = simulation.AtTicks,
                DecisionNote = string.IsNullOrWhiteSpace(note) ? (approve ? "Approved by commander." : "Rejected by commander.") : note.Trim(),
            };
            commandProposals[proposalId] = proposal;
            AppendOperationHistoryLocked(proposal.SystemId, proposal.BodyId, "Inbox",
                $"{(approve ? "Approved" : "Rejected")}: {proposal.Title}", proposal.DecisionNote ?? string.Empty, proposalId);
        }

        if (!approve)
            return proposal;

        // Execute the approved real action!
        switch (proposal.Kind)
        {
            case CommandProposalKind.DispatchHaul
                when !string.IsNullOrWhiteSpace(proposal.BodyId)
                && !string.IsNullOrWhiteSpace(proposal.TargetEntityId)
                && !string.IsNullOrWhiteSpace(proposal.OriginFacilityId)
                && !string.IsNullOrWhiteSpace(proposal.DestinationFacilityId)
                && !string.IsNullOrWhiteSpace(proposal.CommodityId):
                try
                {
                    var summary = ResolveSummary(SystemId.Parse(proposal.SystemId));
                    var order = AssignPlanetaryHaulOrder(
                        proposal.OwnerId,
                        summary,
                        proposal.BodyId,
                        proposal.TargetEntityId,
                        proposal.OriginFacilityId,
                        proposal.DestinationFacilityId,
                        proposal.CommodityId,
                        Math.Max(500.0, proposal.QuantityKg),
                        repeat: false,
                        surveyPacks);
                    lock (gate)
                    {
                        if (proposal.MissionId is { } mid && operationMissions.TryGetValue(mid, out var m))
                        {
                            operationMissions[mid] = m with
                            {
                                BoundOrderRefs = m.BoundOrderRefs.Add($"transport:{order.OrderId}"),
                                StatusMessage = $"Approved dispatch {order.OrderId} ({order.State}).",
                            };
                        }
                    }
                }
                catch (Exception ex)
                {
                    lock (gate)
                    {
                        commandProposals[proposalId] = proposal with { DecisionNote = $"Approved; dispatch deferred: {ex.Message}" };
                    }
                }
                break;

            case CommandProposalKind.EscalateCorridor when proposal.MissionId is { } escMid:
                UpdateMissionControl(escMid, fidelityMode: MissionFidelityMode.CorridorBatch, corridorVehicleCount: 2, surveyPacks: surveyPacks);
                break;

            case CommandProposalKind.DeaggregateCorridor when proposal.MissionId is { } degMid:
                UpdateMissionControl(degMid, fidelityMode: MissionFidelityMode.Discrete, surveyPacks: surveyPacks);
                break;

            case CommandProposalKind.ActivateMission when proposal.MissionId is { } actMid:
                UpdateMissionControl(actMid, state: OperationLifecycleState.Active, autonomyMode: CommandAutonomyMode.Supervised, surveyPacks: surveyPacks);
                break;

            case CommandProposalKind.ClaimServiceRequest when proposal.TargetEntityId is { } reqId:
                try
                {
                    ClaimOrUpdateServiceRequest(reqId, ServiceRequestState.InProgress, proposal.MissionId);
                }
                catch
                {
                    // Request may already have cleared
                }
                break;
        }

        lock (gate)
            return commandProposals[proposalId];
    }

    private void EnsureProposalLocked(
        string ownerId,
        CommandProposalKind kind,
        string title,
        string rationale,
        string organizationName,
        string commanderName,
        string systemId,
        string? bodyId,
        string? missionId,
        string? targetEntityId,
        string? originFacilityId,
        string? destinationFacilityId,
        string? commodityId,
        double quantityKg)
    {
        var duplicate = commandProposals.Values.Any(p =>
            p.State == CommandProposalState.Pending
            && p.Kind == kind
            && string.Equals(p.MissionId, missionId, StringComparison.Ordinal)
            && string.Equals(p.TargetEntityId, targetEntityId, StringComparison.Ordinal));
        if (duplicate)
            return;

        var id = FormattableString.Invariant($"prop-{nextOperationsSeq++:000000}");
        commandProposals[id] = new CommandProposal(
            ProposalId: id,
            OwnerId: ownerId,
            Kind: kind,
            State: CommandProposalState.Pending,
            Title: title,
            Rationale: rationale,
            OrganizationName: organizationName,
            CommanderName: commanderName,
            SystemId: systemId,
            BodyId: bodyId,
            MissionId: missionId,
            TargetEntityId: targetEntityId,
            OriginFacilityId: originFacilityId,
            DestinationFacilityId: destinationFacilityId,
            CommodityId: commodityId,
            QuantityKg: quantityKg,
            CreatedAtTicks: simulation.AtTicks);
    }

    // =========================================================================
    // Reusable Parameterized Templates
    // =========================================================================

    public MissionTemplate SaveMissionAsTemplate(string missionId, string templateName, string? category = null)
    {
        if (string.IsNullOrWhiteSpace(templateName))
            throw new ArgumentException("Template name is required.");

        lock (gate)
        {
            if (!operationMissions.TryGetValue(missionId, out var m))
                throw new KeyNotFoundException($"Mission '{missionId}' was not found.");

            var id = FormattableString.Invariant($"tpl-custom-{nextOperationsSeq++:000000}");
            var tpl = new MissionTemplate(
                TemplateId: id,
                Name: templateName.Trim(),
                Category: string.IsNullOrWhiteSpace(category) ? "Custom SOP" : category.Trim(),
                Description: m.Summary,
                MissionKind: m.Kind,
                DefaultOrganization: m.OrganizationName,
                DefaultAutonomy: m.AutonomyMode,
                DefaultFidelity: m.FidelityMode,
                DefaultNotification: m.NotificationPolicy,
                DefaultPriority: m.Priority,
                DefaultMinStockKg: m.MinStockThresholdKg,
                DefaultTargetStockKg: m.TargetStockKg,
                DefaultTargetMassKg: m.TargetMassKg,
                IsBuiltIn: false,
                RequiredParameters: ["bodyId"],
                DefaultCommodityId: m.CommodityId,
                DefaultRecipeId: m.RecipeId);
            customTemplates[id] = tpl;
            AppendOperationHistoryLocked(m.SystemId, m.BodyId, "Template", $"Saved SOP template '{tpl.Name}'",
                $"Captured from mission '{m.Name}'.", id);
            return tpl;
        }
    }

    public OperationMission InstantiateTemplate(
        string ownerId,
        string templateId,
        string? customName,
        string systemId,
        string? bodyId,
        string? operationId,
        string? originFacilityId,
        string? destinationFacilityId,
        string? orbitalDestinationFacilityId,
        string? commodityId,
        string? recipeId,
        CommandAutonomyMode? autonomyOverride = null,
        MissionFidelityMode? fidelityOverride = null,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        MissionTemplate? tpl;
        lock (gate)
        {
            if (!customTemplates.TryGetValue(templateId, out tpl)
                && !OperationsTemplates.TryGetBuiltIn(templateId, out tpl))
            {
                throw new KeyNotFoundException($"Template '{templateId}' was not found.");
            }
        }

        return CreateMission(
            ownerId: ownerId,
            name: string.IsNullOrWhiteSpace(customName) ? $"{tpl.Name} ({bodyId ?? systemId})" : customName.Trim(),
            summary: tpl.Description,
            kind: tpl.MissionKind,
            systemId: systemId,
            bodyId: bodyId,
            operationId: operationId,
            organizationName: tpl.DefaultOrganization,
            commanderName: $"{tpl.DefaultOrganization} Lead",
            originFacilityId: originFacilityId,
            destinationFacilityId: destinationFacilityId,
            commodityId: commodityId ?? tpl.DefaultCommodityId,
            targetMassKg: tpl.DefaultTargetMassKg,
            minStockThresholdKg: tpl.DefaultMinStockKg,
            targetStockKg: tpl.DefaultTargetStockKg,
            priority: tpl.DefaultPriority,
            autonomyMode: autonomyOverride ?? tpl.DefaultAutonomy,
            fidelityMode: fidelityOverride ?? tpl.DefaultFidelity,
            notificationPolicy: tpl.DefaultNotification,
            recipeId: recipeId ?? tpl.DefaultRecipeId,
            orbitalDestinationFacilityId: orbitalDestinationFacilityId,
            surveyPacks: surveyPacks);
    }

    // =========================================================================
    // Causal Root-Cause Blocker Chains & Operation Dry-Run Forecast
    // =========================================================================

    public OperationDryRunReport RunOperationDryRun(string? operationId = null, string observerId = "civ-sol", bool isOmniscient = false)
    {
        lock (gate)
            return RunOperationDryRunLocked(operationId, observerId, isOmniscient);
    }

    private OperationDryRunReport RunOperationDryRunLocked(string? operationId, string observerId, bool isOmniscient)
    {
        var now = simulation.AtTicks;
        var targetMissions = operationMissions.Values
            .Where(m => (isOmniscient || string.Equals(m.OwnerId, observerId, StringComparison.Ordinal))
                && m.State is not (OperationLifecycleState.Cancelled or OperationLifecycleState.Completed)
                && (operationId is null || string.Equals(m.OperationId, operationId, StringComparison.Ordinal)))
            .OrderBy(m => m.Priority)
            .ThenBy(m => m.MissionId, StringComparer.Ordinal)
            .ToList();

        var bars = new List<DryRunTimelineBar>();
        var warnings = new List<DryRunConflictWarning>();
        var computedEndByMission = new Dictionary<string, long>(StringComparer.Ordinal);
        var assetIntervals = new Dictionary<string, List<(string ItemId, string Label, long Start, long End)>>(StringComparer.Ordinal);

        // Pass 1: Project mission start/end along dependency chains.
        foreach (var m in targetMissions)
        {
            var start = m.ActivatedAtTicks ?? now;
            if (m.ActivationCondition.Kind == OperationTriggerKind.AtTime && m.ActivationCondition.TargetTicks is { } t && t > start)
                start = t;

            foreach (var depId in m.DependsOnMissionIds)
            {
                if (computedEndByMission.TryGetValue(depId, out var depEnd) && depEnd > start)
                    start = depEnd;
                else if (operationMissions.TryGetValue(depId, out var depM) && depM.EstimatedCompletionTicks is { } est && est > start)
                    start = est;
            }

            var durationTicks = m.EstimatedCompletionTicks is { } existingEst && existingEst > start
                ? existingEst - start
                : (m.Kind switch
                {
                    OperationMissionKind.FacilityConstruction => 36L,
                    OperationMissionKind.ResourceSurvey => 24L,
                    OperationMissionKind.IntermodalRelay => 18L,
                    _ => 12L,
                }) * TimeSpan.TicksPerHour;

            var end = checked(start + Math.Max(TimeSpan.TicksPerHour, durationTicks));
            computedEndByMission[m.MissionId] = end;

            var claimedAssets = m.AssignedAssetIds.IsDefaultOrEmpty ? ImmutableArray<string>.Empty : m.AssignedAssetIds;
            foreach (var aid in claimedAssets)
            {
                if (!assetIntervals.TryGetValue(aid, out var list))
                    assetIntervals[aid] = list = [];
                list.Add((m.MissionId, m.Name, start, end));
            }

            // Check destination facility flow bottleneck via EconomicSimulationEngine.SolveFlow!
            if (m.DestinationFacilityId is { } fid && economicFacilities.TryGetValue(fid, out var fac))
            {
                var flow = EconomicSimulationEngine.SolveFlow(fac);
                if (flow.PrimaryBottleneck != ProductionBottleneck.None)
                {
                    warnings.Add(new DryRunConflictWarning(
                        ConflictId: $"warn-fac-{m.MissionId}",
                        Severity: flow.PrimaryBottleneck is ProductionBottleneck.PowerInsufficient or ProductionBottleneck.LifeSupportShortage ? "Critical" : "Warning",
                        Kind: "FacilityBottleneck",
                        SubjectId: fid,
                        SubjectLabel: fac.Name,
                        Explanation: $"Target facility '{fac.Name}' is projected to face {flow.PrimaryBottleneck} (power {flow.PowerGeneratedKw:F0}/{flow.PowerDemandedKw:F0} kW).",
                        ConflictingItemIds: [m.MissionId]));
                }
            }

            bars.Add(new DryRunTimelineBar(
                ItemId: m.MissionId,
                ParentId: m.OperationId ?? "standalone",
                Kind: $"Mission ({m.Kind})",
                Label: m.Name,
                OrganizationName: m.OrganizationName,
                State: m.State.ToString(),
                StartTicks: start,
                EndTicks: end,
                HasConflict: false,
                DependsOnIds: m.DependsOnMissionIds,
                AssetIds: claimedAssets,
                Summary: m.StatusMessage ?? m.Summary));
        }

        // Include active order queues in timeline & conflict detection!
        foreach (var q in assetOrderQueues.Values
            .Where(q => (isOmniscient || string.Equals(q.OwnerId, observerId, StringComparison.Ordinal))
                && q.State is OperationLifecycleState.Active or OperationLifecycleState.Scheduled))
        {
            var shadow = PreviewOrderQueueShadowState(q.SystemId, q.BodyId, q.AssetId, q.Steps);
            var start = shadow.Length > 0 ? shadow[0].ProjectedStartTicks : now;
            var end = shadow.Length > 0 ? shadow[^1].ProjectedEndTicks : checked(now + 2 * TimeSpan.TicksPerHour);
            if (!assetIntervals.TryGetValue(q.AssetId, out var list))
                assetIntervals[q.AssetId] = list = [];
            list.Add((q.QueueId, $"{q.AssetName} Queue", start, end));

            bars.Add(new DryRunTimelineBar(
                ItemId: q.QueueId,
                ParentId: q.ParentMissionId ?? "queues",
                Kind: "OrderQueue",
                Label: $"{q.AssetName} ({q.Steps.Length} steps)",
                OrganizationName: q.OrganizationName,
                State: q.ActiveInterrupt is not null ? "Diverted" : q.State.ToString(),
                StartTicks: start,
                EndTicks: end,
                HasConflict: false,
                DependsOnIds: [],
                AssetIds: [q.AssetId],
                Summary: q.StatusMessage ?? "Queued asset orders."));
        }

        // Pass 2: Detect overlapping asset claims across missions & queues!
        var conflictItemIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (assetId, intervals) in assetIntervals)
        {
            if (intervals.Count < 2)
                continue;
            intervals.Sort((a, b) => a.Start.CompareTo(b.Start));
            for (var i = 0; i < intervals.Count - 1; i++)
            {
                var a = intervals[i];
                var b = intervals[i + 1];
                if (b.Start < a.End)
                {
                    conflictItemIds.Add(a.ItemId);
                    conflictItemIds.Add(b.ItemId);
                    var (assetName, _, _) = ResolveAssetMetadataLocked("authored/sol", null, assetId);
                    warnings.Add(new DryRunConflictWarning(
                        ConflictId: $"conflict-{assetId}-{i}",
                        Severity: "Critical",
                        Kind: "AssetDoubleBooked",
                        SubjectId: assetId,
                        SubjectLabel: assetName,
                        Explanation: $"Asset '{assetName}' is simultaneously claimed by '{a.Label}' and '{b.Label}'. Resolve priority or enable pool dispatch.",
                        ConflictingItemIds: [a.ItemId, b.ItemId]));
                }
            }
        }

        var finalBars = bars
            .Select(b => conflictItemIds.Contains(b.ItemId) ? b with { HasConflict = true } : b)
            .OrderBy(b => b.StartTicks)
            .ThenBy(b => b.ItemId, StringComparer.Ordinal)
            .ToImmutableArray();

        var maxEnd = finalBars.IsDefaultOrEmpty ? now : finalBars.Max(b => b.EndTicks);
        var durationHours = Math.Max(0.0, (maxEnd - now) / (double)TimeSpan.TicksPerHour);
        var conflictCount = warnings.Count(w => w.Kind == "AssetDoubleBooked");
        var bottleneckCount = warnings.Count(w => w.Kind != "AssetDoubleBooked");
        var opTitle = operationId is not null && operations.TryGetValue(operationId, out var opRec)
            ? opRec.Name
            : "Civilization Operations Schedule";

        var execSummary = finalBars.Length == 0
            ? "No active or scheduled missions/queues in scope. Create a mission or deploy a template to run a forecast."
            : conflictCount > 0
                ? $"Projected span {durationHours:F1} h across {finalBars.Length} items — {conflictCount} asset scheduling conflict(s) and {bottleneckCount} bottleneck warning(s) detected."
                : bottleneckCount > 0
                    ? $"Projected span {durationHours:F1} h across {finalBars.Length} items — no asset conflicts; {bottleneckCount} facility bottleneck warning(s)."
                    : $"Projected span {durationHours:F1} h across {finalBars.Length} items — schedule clear with zero conflicts.";

        return new OperationDryRunReport(
            EvaluatedAtTicks: now,
            OperationId: operationId,
            Title: opTitle,
            ProjectedCompletionTicks: maxEnd,
            ProjectedDurationHours: Math.Round(durationHours, 1),
            ConflictCount: conflictCount,
            BottleneckCount: bottleneckCount,
            TimelineBars: finalBars,
            Warnings: [.. warnings],
            ExecutiveSummary: execSummary);
    }

    private ImmutableArray<CausalBlockerChain> BuildCausalBlockerChainsLocked(string observerId, bool isOmniscient)
    {
        var chains = ImmutableArray.CreateBuilder<CausalBlockerChain>();

        // 1. Stalled economic facilities -> trace missing input or power -> upstream haul or grid!
        foreach (var fac in economicFacilities.Values
            .Where(f => isOmniscient || string.Equals(f.OwnerId, observerId, StringComparison.Ordinal))
            .OrderBy(f => f.FacilityId, StringComparer.Ordinal))
        {
            var flow = EconomicSimulationEngine.SolveFlow(fac);
            if (flow.PrimaryBottleneck == ProductionBottleneck.None)
                continue;

            var hops = ImmutableArray.CreateBuilder<CausalBlockerHop>();
            hops.Add(new CausalBlockerHop(
                Depth: 0,
                EntityKind: "facility",
                EntityId: fac.FacilityId,
                EntityLabel: fac.Name,
                SystemId: fac.SystemId,
                BodyId: fac.BodyId,
                ReasonCode: flow.PrimaryBottleneck.ToString(),
                Explanation: flow.PrimaryBottleneck switch
                {
                    ProductionBottleneck.PowerInsufficient => $"Power demand {flow.PowerDemandedKw:F0} kW exceeds generation {flow.PowerGeneratedKw:F0} kW.",
                    ProductionBottleneck.InsufficientInput => "One or more production recipes lack input feedstock in local storage.",
                    ProductionBottleneck.AwaitingMaterials => flow.ActiveConstruction?.StatusMessage ?? "Construction awaiting BOM delivery.",
                    ProductionBottleneck.OutputStorageFull => "Output storage pool reached capacity; haul off output or expand warehouse.",
                    _ => $"Degraded by {flow.PrimaryBottleneck} (throughput {flow.OverallThroughputFactor * 100:F0}%).",
                }));

            // Hop 2: Check incoming transport orders serving this facility!
            var blockedHaul = transportOrders.Values.FirstOrDefault(o =>
                string.Equals(o.DestinationFacilityId, fac.FacilityId, StringComparison.Ordinal)
                && o.State == TransportOrderState.Blocked);
            if (blockedHaul is not null)
            {
                hops.Add(new CausalBlockerHop(
                    Depth: 1,
                    EntityKind: "transport",
                    EntityId: blockedHaul.OrderId,
                    EntityLabel: $"Haul {blockedHaul.CommodityId} ({blockedHaul.OrderId})",
                    SystemId: blockedHaul.SystemId,
                    BodyId: blockedHaul.BodyId,
                    ReasonCode: "TransportBlocked",
                    Explanation: blockedHaul.StatusMessage ?? "Assigned carrier is blocked awaiting stock or route clearance."));

                // Hop 3: Inspect origin facility!
                if (economicFacilities.TryGetValue(blockedHaul.OriginFacilityId, out var originFac))
                {
                    var originFlow = EconomicSimulationEngine.SolveFlow(originFac);
                    hops.Add(new CausalBlockerHop(
                        Depth: 2,
                        EntityKind: "facility",
                        EntityId: originFac.FacilityId,
                        EntityLabel: originFac.Name,
                        SystemId: originFac.SystemId,
                        BodyId: originFac.BodyId,
                        ReasonCode: originFlow.PrimaryBottleneck == ProductionBottleneck.None ? "LowOriginStock" : originFlow.PrimaryBottleneck.ToString(),
                        Explanation: originFlow.PrimaryBottleneck == ProductionBottleneck.None
                            ? $"Origin '{originFac.Name}' holds {originFac.Inventory.AvailableKg(blockedHaul.CommodityId) / 1000.0:F1} t {blockedHaul.CommodityId}."
                            : $"Root cause: Origin '{originFac.Name}' limited by {originFlow.PrimaryBottleneck}."));
                }
            }
            else if (flow.PrimaryBottleneck is ProductionBottleneck.InsufficientInput or ProductionBottleneck.AwaitingMaterials)
            {
                var incoming = transportOrders.Values.FirstOrDefault(o =>
                    string.Equals(o.DestinationFacilityId, fac.FacilityId, StringComparison.Ordinal)
                    && o.State is TransportOrderState.InTransit or TransportOrderState.Loading or TransportOrderState.MovingToOrigin);
                if (incoming is not null)
                {
                    hops.Add(new CausalBlockerHop(
                        Depth: 1,
                        EntityKind: "transport",
                        EntityId: incoming.OrderId,
                        EntityLabel: $"Inbound {incoming.CommodityId} ({incoming.OrderId})",
                        SystemId: incoming.SystemId,
                        BodyId: incoming.BodyId,
                        ReasonCode: incoming.State.ToString(),
                        Explanation: $"Supply carrier currently {incoming.State} with {incoming.TargetMassKg / 1000.0:F1} t.",
                        EstimatedClearTicks: incoming.ActionCompletesAtTicks));
                }
                else
                {
                    hops.Add(new CausalBlockerHop(
                        Depth: 1,
                        EntityKind: "mission",
                        EntityId: fac.FacilityId,
                        EntityLabel: "No Active Resupply Mission",
                        SystemId: fac.SystemId,
                        BodyId: fac.BodyId,
                        ReasonCode: "MissingLogisticsCoverage",
                        Explanation: "No active haul or resupply mission is currently feeding this facility. Create a Logistics Supply mission."));
                }
            }

            chains.Add(new CausalBlockerChain(
                ChainId: $"blk-fac-{fac.FacilityId}",
                SubjectKind: "facility",
                SubjectId: fac.FacilityId,
                SubjectLabel: fac.Name,
                Severity: flow.PrimaryBottleneck is ProductionBottleneck.PowerInsufficient or ProductionBottleneck.LifeSupportShortage ? "Critical" : "Warning",
                Summary: $"{fac.Name}: {flow.PrimaryBottleneck} ({hops.Count} causal hop{(hops.Count == 1 ? "" : "s")})",
                Hops: hops.ToImmutable()));
        }

        // 2. Diverted or blocked order queues!
        foreach (var q in assetOrderQueues.Values
            .Where(q => (isOmniscient || string.Equals(q.OwnerId, observerId, StringComparison.Ordinal))
                && (q.ActiveInterrupt is not null || q.State == OperationLifecycleState.Blocked)))
        {
            var hops = ImmutableArray.CreateBuilder<CausalBlockerHop>();
            hops.Add(new CausalBlockerHop(
                Depth: 0,
                EntityKind: "queue",
                EntityId: q.QueueId,
                EntityLabel: $"{q.AssetName} Queue",
                SystemId: q.SystemId,
                BodyId: q.BodyId,
                ReasonCode: q.ActiveInterrupt is not null ? $"Diverted ({q.ActiveInterrupt.Slot})" : "Blocked",
                Explanation: q.ActiveInterrupt is not null
                    ? $"Base step #{q.ActiveInterrupt.ResumeStepIndex + 1} paused by diversion: {q.ActiveInterrupt.Reason}."
                    : q.StatusMessage ?? "Order queue blocked.",
                EstimatedClearTicks: q.ActiveDiversionStep?.CompletesAtTicks));
            chains.Add(new CausalBlockerChain(
                ChainId: $"blk-q-{q.QueueId}",
                SubjectKind: "queue",
                SubjectId: q.QueueId,
                SubjectLabel: $"{q.AssetName} Queue",
                Severity: q.ActiveInterrupt?.Slot == InterruptSlotKind.EmergencyOverride ? "Critical" : "Warning",
                Summary: q.StatusMessage ?? "Queue diverted or blocked.",
                Hops: hops.ToImmutable()));
        }

        return chains.ToImmutable();
    }

    private ImmutableArray<ServiceRequest> BuildDerivedServiceRequestsLocked(string observerId, bool isOmniscient)
    {
        var list = ImmutableArray.CreateBuilder<ServiceRequest>();

        foreach (var fac in economicFacilities.Values
            .Where(f => isOmniscient || string.Equals(f.OwnerId, observerId, StringComparison.Ordinal))
            .OrderBy(f => f.FacilityId, StringComparer.Ordinal))
        {
            var flow = EconomicSimulationEngine.SolveFlow(fac);
            if (flow.PrimaryBottleneck == ProductionBottleneck.PowerInsufficient)
            {
                var reqId = $"drv-pwr-{fac.FacilityId}";
                if (!manualServiceRequests.ContainsKey(reqId))
                {
                    list.Add(new ServiceRequest(
                        RequestId: reqId,
                        OwnerId: fac.OwnerId,
                        Kind: ServiceRequestKind.PowerSupport,
                        State: ServiceRequestState.Open,
                        Title: $"Power Deficit at {fac.Name}",
                        Details: $"Demanding {flow.PowerDemandedKw:F0} kW with {flow.PowerGeneratedKw:F0} kW available. Expand solar/fission array or connect PowerConduit.",
                        SystemId: fac.SystemId,
                        BodyId: fac.BodyId,
                        SourceEntityId: fac.FacilityId,
                        CommodityId: null,
                        QuantityKg: 0,
                        Priority: 2,
                        IsDerived: true,
                        CreatedAtTicks: simulation.AtTicks,
                        OrganizationName: "Grid Engineering"));
                }
            }
            else if (flow.PrimaryBottleneck is ProductionBottleneck.InsufficientInput or ProductionBottleneck.AwaitingMaterials)
            {
                var reqId = $"drv-mat-{fac.FacilityId}";
                if (!manualServiceRequests.ContainsKey(reqId))
                {
                    list.Add(new ServiceRequest(
                        RequestId: reqId,
                        OwnerId: fac.OwnerId,
                        Kind: flow.PrimaryBottleneck == ProductionBottleneck.AwaitingMaterials ? ServiceRequestKind.ConstructionSupport : ServiceRequestKind.MaterialShortage,
                        State: ServiceRequestState.Open,
                        Title: $"Supply Needed at {fac.Name}",
                        Details: flow.ActiveConstruction?.StatusMessage ?? "Production recipes stalled awaiting raw feedstock delivery.",
                        SystemId: fac.SystemId,
                        BodyId: fac.BodyId,
                        SourceEntityId: fac.FacilityId,
                        CommodityId: null,
                        QuantityKg: 4_000,
                        Priority: 3,
                        IsDerived: true,
                        CreatedAtTicks: simulation.AtTicks,
                        OrganizationName: "Industrial Operations"));
                }
            }
        }

        foreach (var ord in transportOrders.Values
            .Where(o => (isOmniscient || string.Equals(o.OwnerId, observerId, StringComparison.Ordinal)) && o.State == TransportOrderState.Blocked))
        {
            var reqId = $"drv-haul-{ord.OrderId}";
            if (!manualServiceRequests.ContainsKey(reqId))
            {
                list.Add(new ServiceRequest(
                    RequestId: reqId,
                    OwnerId: ord.OwnerId,
                    Kind: ServiceRequestKind.LogisticsRecovery,
                    State: ServiceRequestState.Open,
                    Title: $"Blocked Haul ({ord.CommodityId}) on {ord.BodyId}",
                    Details: ord.StatusMessage ?? $"Transport order {ord.OrderId} is blocked.",
                    SystemId: ord.SystemId,
                    BodyId: ord.BodyId,
                    SourceEntityId: ord.CarrierEntityId,
                    CommodityId: ord.CommodityId,
                    QuantityKg: ord.TargetMassKg,
                    Priority: 2,
                    IsDerived: true,
                    CreatedAtTicks: simulation.AtTicks,
                    OrganizationName: "Regional Transport"));
            }
        }

        return list.ToImmutable();
    }

    // =========================================================================
    // Unified Civilization Workspace Snapshot
    // =========================================================================

    public OperationsWorkspaceSnapshot GetOperationsWorkspace(string observerId, bool isOmniscient)
    {
        lock (gate)
        {
            var now = simulation.AtTicks;
            var ops = operations.Values
                .Where(o => isOmniscient || string.Equals(o.OwnerId, observerId, StringComparison.Ordinal))
                .OrderBy(o => o.Priority).ThenBy(o => o.OperationId, StringComparer.Ordinal)
                .ToImmutableArray();

            var msns = operationMissions.Values
                .Where(m => isOmniscient || string.Equals(m.OwnerId, observerId, StringComparison.Ordinal))
                .OrderBy(m => m.Priority).ThenBy(m => m.MissionId, StringComparer.Ordinal)
                .ToImmutableArray();

            var queues = assetOrderQueues.Values
                .Where(q => isOmniscient || string.Equals(q.OwnerId, observerId, StringComparison.Ordinal))
                .OrderBy(q => q.SystemId, StringComparer.Ordinal).ThenBy(q => q.QueueId, StringComparer.Ordinal)
                .ToImmutableArray();

            var derivedReqs = BuildDerivedServiceRequestsLocked(observerId, isOmniscient);
            var manualReqs = manualServiceRequests.Values
                .Where(r => isOmniscient || string.Equals(r.OwnerId, observerId, StringComparison.Ordinal));
            var allReqs = manualReqs.Concat(derivedReqs)
                .OrderBy(r => r.State == ServiceRequestState.Open ? 0 : 1)
                .ThenBy(r => r.Priority)
                .ThenByDescending(r => r.CreatedAtTicks)
                .ToImmutableArray();

            var inbox = commandProposals.Values
                .Where(p => isOmniscient || string.Equals(p.OwnerId, observerId, StringComparison.Ordinal))
                .OrderBy(p => p.State == CommandProposalState.Pending ? 0 : 1)
                .ThenByDescending(p => p.CreatedAtTicks)
                .ToImmutableArray();

            var templates = OperationsTemplates.BuiltIn
                .Concat(customTemplates.Values.OrderBy(t => t.Name, StringComparer.Ordinal))
                .ToImmutableArray();

            var blockers = BuildCausalBlockerChainsLocked(observerId, isOmniscient);
            var blockerBySubject = blockers.ToDictionary(b => b.SubjectId, b => b.ChainId, StringComparer.Ordinal);
            var register = BuildUnifiedRegisterLocked(observerId, isOmniscient, ops, msns, queues, blockerBySubject);
            var forecast = RunOperationDryRunLocked(null, observerId, isOmniscient);
            var catalog = BuildOperationsCatalogLocked(observerId, isOmniscient);

            return new OperationsWorkspaceSnapshot(
                AtTicks: now,
                Operations: ops,
                Missions: msns,
                OrderQueues: queues,
                ServiceRequests: allReqs,
                CommandInbox: inbox,
                Templates: templates,
                History: [.. operationHistory.AsEnumerable().Reverse().Take(80)],
                BlockerChains: blockers,
                RegisterEntries: register,
                GlobalForecast: forecast,
                Catalog: catalog);
        }
    }

    private OperationsCatalogSnapshot BuildOperationsCatalogLocked(string observerId, bool isOmniscient)
    {
        var facOptions = economicFacilities.Values
            .Where(f => isOmniscient || string.Equals(f.OwnerId, observerId, StringComparison.Ordinal))
            .OrderBy(f => f.SystemId, StringComparer.Ordinal)
            .ThenBy(f => f.BodyId, StringComparer.Ordinal)
            .ThenBy(f => f.Name, StringComparer.Ordinal)
            .Select(f =>
            {
                var flow = EconomicSimulationEngine.SolveFlow(f);
                return new OperationsFacilityOption(
                    f.FacilityId,
                    f.Name,
                    f.SystemId,
                    f.BodyId,
                    f.EnvironmentKind.ToString(),
                    Math.Round(flow.PowerGeneratedKw, 1),
                    Math.Round(flow.PowerDemandedKw, 1),
                    flow.PrimaryBottleneck.ToString());
            })
            .ToImmutableArray();

        var assetOptions = ImmutableArray.CreateBuilder<OperationsAssetOption>();
        foreach (var e in planetaryEntities.Values
            .Where(e => isOmniscient || string.Equals(e.EffectiveOwnerId, observerId, StringComparison.Ordinal))
            .OrderBy(e => e.SystemId, StringComparer.Ordinal)
            .ThenBy(e => e.BodyId, StringComparer.Ordinal)
            .ThenBy(e => e.Label, StringComparer.Ordinal))
        {
            assetOptions.Add(new OperationsAssetOption(
                e.Id,
                e.Label,
                e.Kind.ToString(),
                e.SystemId,
                e.BodyId,
                e.OperationalState.ToString(),
                CargoHoldSpec.IsPlanetaryCargoCarrier(e.Kind)));
        }

        var seenAssetIds = new HashSet<string>(assetOptions.Select(a => a.AssetId), StringComparer.Ordinal);
        foreach (var fac in facOptions)
        {
            if (seenAssetIds.Add(fac.FacilityId))
            {
                assetOptions.Add(new OperationsAssetOption(
                    fac.FacilityId,
                    fac.Name,
                    $"Facility ({fac.EnvironmentKind})",
                    fac.SystemId,
                    fac.BodyId,
                    fac.PrimaryBottleneck == "None" ? "Operational" : fac.PrimaryBottleneck,
                    false));
            }
        }

        foreach (var sysId in simulation.ActiveSystemIds)
        {
            foreach (var shipId in simulation.SpacecraftIds(sysId))
            {
                var shipName = simulation.SpacecraftDisplayName(sysId, shipId);
                var isCargoShip = spacecraftCargo.ContainsKey(shipId)
                    || shipId.Contains("freighter", StringComparison.OrdinalIgnoreCase)
                    || shipId.Contains("shuttle", StringComparison.OrdinalIgnoreCase)
                    || shipName.Contains("Clipper", StringComparison.OrdinalIgnoreCase)
                    || shipName.Contains("Freighter", StringComparison.OrdinalIgnoreCase);
                assetOptions.Add(new OperationsAssetOption(
                    shipId,
                    shipName,
                    "Spacecraft",
                    sysId.Value,
                    null,
                    "InSpace",
                    isCargoShip));
            }
        }

        var commodities = EconomyMaterials.All
            .Select(c => new OperationsCommodityOption(c.Id, c.Name, c.Tier.ToString()))
            .ToImmutableArray();

        var recipes = ProductionCatalog.Recipes
            .Select(r => new OperationsRecipeOption(r.RecipeId, r.Name, r.RequiredCapability))
            .ToImmutableArray();

        var bodyOptions = ImmutableArray.CreateBuilder<OperationsBodyOption>();
        var surveyState = GetOrCreateSurveyLocked(observerId);
        var bodiesWithFacs = economicFacilities.Values
            .Select(f => $"{f.SystemId}/{f.BodyId}")
            .ToHashSet(StringComparer.Ordinal);
        foreach (var sysId in simulation.ActiveSystemIds.OrderBy(s => s.Value, StringComparer.Ordinal))
        {
            if (!simulation.TryGetDefinition(sysId, out var def) || def is null)
                continue;
            foreach (var body in def.Catalogue.Bodies.Values
                .Where(b => b.Kind != CelestialBodyKind.Star)
                .OrderBy(b => b.Kind == CelestialBodyKind.Station ? 1 : 0)
                .ThenBy(b => b.Name, StringComparer.Ordinal))
            {
                var key = $"{sysId.Value}/{body.Id}";
                var lvl = surveyState.BodyLevels.TryGetValue(key, out var l) ? l.ToString() : "None";
                bodyOptions.Add(new OperationsBodyOption(
                    sysId.Value,
                    body.Id,
                    body.Name,
                    body.Kind.ToString(),
                    lvl,
                    bodiesWithFacs.Contains(key)));
            }
        }

        var unlocked = GetOrCreateUnlockedTechSetLocked(observerId);
        var techOptions = TechnologyCatalog.Nodes
            .Select(t => new OperationsTechOption(
                t.TechId,
                t.Name,
                unlocked.Contains(t.TechId),
                t.PrerequisiteTechIds.All(p => unlocked.Contains(p))))
            .ToImmutableArray();

        return new OperationsCatalogSnapshot(
            ActiveSystemIds: [.. simulation.ActiveSystemIds.Select(s => s.Value).OrderBy(s => s, StringComparer.Ordinal)],
            Facilities: facOptions,
            Assets: assetOptions.ToImmutable(),
            Commodities: commodities,
            Recipes: recipes,
            Bodies: bodyOptions.ToImmutable(),
            Technologies: techOptions);
    }

    private ImmutableArray<UnifiedRegisterEntry> BuildUnifiedRegisterLocked(
        string observerId,
        bool isOmniscient,
        ImmutableArray<CampaignOperation> ops,
        ImmutableArray<OperationMission> msns,
        ImmutableArray<AssetOrderQueue> queues,
        Dictionary<string, string> blockerBySubject)
    {
        var rows = ImmutableArray.CreateBuilder<UnifiedRegisterEntry>();

        foreach (var op in ops)
        {
            var children = op.MissionIds.Where(operationMissions.ContainsKey).Select(id => operationMissions[id]).ToList();
            var avgProg = children.Count > 0 ? children.Average(c => c.ProgressFraction) : 0.0;
            var anyBlocked = children.Any(c => c.State == OperationLifecycleState.Blocked);
            rows.Add(new UnifiedRegisterEntry(
                EntryId: op.OperationId,
                Tier: "Operation",
                DomainKind: "CampaignOperation",
                Title: op.Name,
                OrganizationName: op.OrganizationName,
                State: op.State.ToString(),
                SystemId: op.SystemId,
                BodyId: op.BodyId,
                EntityId: op.OperationId,
                EntityLabel: op.CommanderName,
                ParentId: null,
                Priority: op.Priority,
                ProgressFraction: avgProg,
                StartedAtTicks: op.PlannedStartTicks,
                EstimatedEndTicks: op.EstimatedCompletionTicks,
                StatusSummary: op.StatusMessage ?? $"{children.Count} subordinate mission(s).",
                IsBlocked: anyBlocked || op.State == OperationLifecycleState.Blocked,
                AutonomyMode: op.AutonomyMode.ToString()));
        }

        foreach (var m in msns)
        {
            string? blk = m.DestinationFacilityId is not null && blockerBySubject.TryGetValue(m.DestinationFacilityId, out var cid) ? cid : null;
            rows.Add(new UnifiedRegisterEntry(
                EntryId: m.MissionId,
                Tier: "Mission",
                DomainKind: m.Kind.ToString(),
                Title: m.Name,
                OrganizationName: m.OrganizationName,
                State: m.State.ToString(),
                SystemId: m.SystemId,
                BodyId: m.BodyId,
                EntityId: m.DestinationFacilityId ?? m.OriginFacilityId ?? m.MissionId,
                EntityLabel: m.DestinationFacilityId is not null ? FacilityNameLocked(m.DestinationFacilityId) : (m.BodyId ?? m.SystemId),
                ParentId: m.OperationId,
                Priority: m.Priority,
                ProgressFraction: m.ProgressFraction,
                StartedAtTicks: m.ActivatedAtTicks ?? m.CreatedAtTicks,
                EstimatedEndTicks: m.EstimatedCompletionTicks,
                StatusSummary: m.StatusMessage ?? m.Summary,
                IsBlocked: m.State == OperationLifecycleState.Blocked || blk is not null,
                BlockerChainId: blk,
                FidelityMode: m.FidelityMode.ToString(),
                AutonomyMode: m.AutonomyMode.ToString()));
        }

        foreach (var q in queues)
        {
            var done = q.Steps.Count(s => s.State == OrderStepState.Completed);
            var prog = q.Steps.Length > 0 ? (double)done / q.Steps.Length : 0.0;
            blockerBySubject.TryGetValue(q.QueueId, out var blk);
            rows.Add(new UnifiedRegisterEntry(
                EntryId: q.QueueId,
                Tier: "OrderQueue",
                DomainKind: q.AssetKind,
                Title: $"{q.AssetName} ({q.Steps.Length} steps{(q.RepeatQueue ? ", Repeat" : "")})",
                OrganizationName: q.OrganizationName,
                State: q.ActiveInterrupt is not null ? "Diverted" : q.State.ToString(),
                SystemId: q.SystemId,
                BodyId: q.BodyId,
                EntityId: q.AssetId,
                EntityLabel: q.AssetName,
                ParentId: q.ParentMissionId,
                Priority: 4,
                ProgressFraction: prog,
                StartedAtTicks: q.CreatedAtTicks,
                EstimatedEndTicks: q.ActiveDiversionStep?.CompletesAtTicks ?? (q.ActiveStepIndex < q.Steps.Length ? q.Steps[q.ActiveStepIndex].CompletesAtTicks : null),
                StatusSummary: q.StatusMessage ?? $"Step {q.ActiveStepIndex + 1}/{Math.Max(1, q.Steps.Length)}",
                IsBlocked: q.State == OperationLifecycleState.Blocked || q.ActiveInterrupt is not null,
                BlockerChainId: blk));
        }

        // Native live TransportOrders
        foreach (var ord in transportOrders.Values
            .Where(o => isOmniscient || string.Equals(o.OwnerId, observerId, StringComparison.Ordinal)))
        {
            var carrierName = planetaryEntities.TryGetValue(ord.CarrierEntityId, out var ce) ? ce.Label : ord.CarrierEntityId;
            rows.Add(new UnifiedRegisterEntry(
                EntryId: $"transport:{ord.OrderId}",
                Tier: "DirectOrder",
                DomainKind: $"Transport ({ord.Domain})",
                Title: $"Haul {ord.TargetMassKg / 1000.0:F1} t {ord.CommodityId} -> {FacilityNameLocked(ord.DestinationFacilityId)}",
                OrganizationName: "Logistics Dispatch",
                State: ord.State.ToString(),
                SystemId: ord.SystemId,
                BodyId: ord.BodyId,
                EntityId: ord.CarrierEntityId,
                EntityLabel: carrierName,
                ParentId: null,
                Priority: 5,
                ProgressFraction: ord.State == TransportOrderState.Delivered ? 1.0 : ord.State == TransportOrderState.InTransit ? 0.6 : 0.25,
                StartedAtTicks: ord.ActionStartedAtTicks,
                EstimatedEndTicks: ord.ActionCompletesAtTicks,
                StatusSummary: ord.StatusMessage ?? $"{ord.State} (trips: {ord.TripsCompleted}, delivered: {ord.TotalDeliveredKg / 1000.0:F1} t).",
                IsBlocked: ord.State == TransportOrderState.Blocked,
                FidelityMode: "Discrete"));
        }

        // Native live ScheduledCorridorServices
        foreach (var svc in corridorServices.Values
            .Where(c => isOmniscient || string.Equals(c.OwnerId, observerId, StringComparison.Ordinal)))
        {
            rows.Add(new UnifiedRegisterEntry(
                EntryId: $"corridor:{svc.ServiceId}",
                Tier: "StandingPolicy",
                DomainKind: $"Corridor ({svc.Domain})",
                Title: $"Corridor: {svc.VehicleCount}× {svc.CommodityId} ({FacilityNameLocked(svc.OriginFacilityId)} -> {FacilityNameLocked(svc.DestinationFacilityId)})",
                OrganizationName: "Corridor Operations",
                State: svc.Active ? "Active" : "Suspended",
                SystemId: svc.SystemId,
                BodyId: svc.BodyId,
                EntityId: svc.DestinationFacilityId,
                EntityLabel: FacilityNameLocked(svc.DestinationFacilityId),
                ParentId: null,
                Priority: 4,
                ProgressFraction: svc.Active ? 0.85 : 0.0,
                StartedAtTicks: svc.LastMaterializedTicks,
                EstimatedEndTicks: svc.NextDeliveryTicks,
                StatusSummary: svc.StatusMessage ?? $"{svc.TripsCompleted} cycles, {svc.TotalDeliveredKg / 1000.0:F1} t delivered.",
                IsBlocked: false,
                FidelityMode: "CorridorBatch"));
        }

        // Native live Surface-to-Orbit Transfers
        foreach (var tr in surfaceToOrbitTransfers.Values
            .Where(t => isOmniscient || string.Equals(t.OwnerId, observerId, StringComparison.Ordinal)))
        {
            rows.Add(new UnifiedRegisterEntry(
                EntryId: $"sto:{tr.TransferId}",
                Tier: "DirectOrder",
                DomainKind: tr.IsAscent ? "Ascent Shuttle" : "Descent Shuttle",
                Title: $"{(tr.IsAscent ? "Ascent" : "Descent")} {tr.MassKg / 1000.0:F1} t {tr.CommodityId} ({FacilityNameLocked(tr.SurfaceFacilityId)} ↔ {FacilityNameLocked(tr.OrbitalFacilityId)})",
                OrganizationName: "Spaceport Operations",
                State: tr.State.ToString(),
                SystemId: tr.SystemId,
                BodyId: tr.SurfaceBodyId,
                EntityId: tr.SurfaceFacilityId,
                EntityLabel: FacilityNameLocked(tr.SurfaceFacilityId),
                ParentId: null,
                Priority: 3,
                ProgressFraction: tr.State == SurfaceToOrbitTransferState.Delivered ? 1.0 : 0.5,
                StartedAtTicks: tr.LaunchedAtTicks,
                EstimatedEndTicks: tr.ArrivesAtTicks,
                StatusSummary: tr.StatusMessage ?? $"Δv {tr.RequiredDeltaVMps:F0} m/s, propellant {tr.PropellantConsumedKg:F0} kg.",
                IsBlocked: tr.State == SurfaceToOrbitTransferState.Blocked));
        }

        // Native live Facility Production & Construction Orders
        foreach (var fac in economicFacilities.Values
            .Where(f => isOmniscient || string.Equals(f.OwnerId, observerId, StringComparison.Ordinal)))
        {
            var flow = EconomicSimulationEngine.SolveFlow(fac);
            blockerBySubject.TryGetValue(fac.FacilityId, out var blk);

            foreach (var po in fac.Orders)
            {
                var eval = flow.Orders.FirstOrDefault(x => x.OrderId == po.OrderId);
                var blocked = eval is { Bottleneck: not ProductionBottleneck.None and not ProductionBottleneck.Disabled and not ProductionBottleneck.OrderCompleted };
                rows.Add(new UnifiedRegisterEntry(
                    EntryId: $"prod:{fac.FacilityId}:{po.OrderId}",
                    Tier: "DirectOrder",
                    DomainKind: "Production",
                    Title: $"{fac.Name}: {po.RecipeId} ({po.Mode})",
                    OrganizationName: "Industrial Production",
                    State: !po.Enabled ? "Suspended" : blocked ? "Blocked" : "Active",
                    SystemId: fac.SystemId,
                    BodyId: fac.BodyId,
                    EntityId: fac.FacilityId,
                    EntityLabel: fac.Name,
                    ParentId: null,
                    Priority: po.Priority,
                    ProgressFraction: eval?.Utilization ?? 0.0,
                    StartedAtTicks: fac.LastMaterializedTicks,
                    EstimatedEndTicks: flow.NextCausalTick,
                    StatusSummary: eval?.StatusMessage ?? $"Completed {po.CompletedBatches:F1} batches.",
                    IsBlocked: blocked,
                    BlockerChainId: blocked ? blk : null));
            }

            if (flow.ActiveConstruction is { } ac)
            {
                rows.Add(new UnifiedRegisterEntry(
                    EntryId: $"build:{fac.FacilityId}:{ac.ProjectId}",
                    Tier: "DirectOrder",
                    DomainKind: "Construction",
                    Title: $"{fac.Name}: Build {ac.BlueprintId}",
                    OrganizationName: "Civil Engineering",
                    State: ac.Bottleneck == ProductionBottleneck.None ? "Active" : "Blocked",
                    SystemId: fac.SystemId,
                    BodyId: fac.BodyId,
                    EntityId: fac.FacilityId,
                    EntityLabel: fac.Name,
                    ParentId: null,
                    Priority: 2,
                    ProgressFraction: ac.WorkFraction,
                    StartedAtTicks: fac.LastMaterializedTicks,
                    EstimatedEndTicks: flow.NextCausalTick,
                    StatusSummary: ac.StatusMessage,
                    IsBlocked: ac.Bottleneck != ProductionBottleneck.None,
                    BlockerChainId: ac.Bottleneck != ProductionBottleneck.None ? blk : null));
            }
        }

        // Native Resource Survey Orders
        foreach (var so in activeSurveyOrders.Values
            .Where(s => isOmniscient || string.Equals(s.ObserverId, observerId, StringComparison.Ordinal)))
        {
            var span = Math.Max(1L, so.CompletesAtTicks - so.StartedAtTicks);
            var prog = Math.Clamp((double)(simulation.AtTicks - so.StartedAtTicks) / span, 0.0, 1.0);
            rows.Add(new UnifiedRegisterEntry(
                EntryId: $"survey:{so.OrderId}",
                Tier: "DirectOrder",
                DomainKind: "ResourceSurvey",
                Title: $"{so.Kind} on {so.BodyId}",
                OrganizationName: "Geological Survey",
                State: "Active",
                SystemId: so.SystemId,
                BodyId: so.BodyId,
                EntityId: so.BodyId,
                EntityLabel: so.BodyId,
                ParentId: null,
                Priority: 4,
                ProgressFraction: prog,
                StartedAtTicks: so.StartedAtTicks,
                EstimatedEndTicks: so.CompletesAtTicks,
                StatusSummary: $"Completes at T+{(so.CompletesAtTicks - simulation.AtTicks) / (double)TimeSpan.TicksPerHour:F1} h.",
                IsBlocked: false));
        }

        // Native Research Orders
        foreach (var ro in researchOrders.Values
            .Where(r => isOmniscient || string.Equals(r.ObserverId, observerId, StringComparison.Ordinal)))
        {
            rows.Add(new UnifiedRegisterEntry(
                EntryId: $"research:{ro.OrderId}",
                Tier: "DirectOrder",
                DomainKind: "Research",
                Title: $"Research {ro.TechId}",
                OrganizationName: "Science Directorate",
                State: ro.Completed ? "Completed" : "Active",
                SystemId: ro.SystemId,
                BodyId: ro.BodyId,
                EntityId: ro.LabFacilityId,
                EntityLabel: FacilityNameLocked(ro.LabFacilityId),
                ParentId: null,
                Priority: 4,
                ProgressFraction: ro.RequiredPoints > 1e-3 ? Math.Clamp(ro.CompletedPoints / ro.RequiredPoints, 0.0, 1.0) : 0.0,
                StartedAtTicks: ro.LastMaterializedTicks,
                EstimatedEndTicks: ro.CompletesAtTicks,
                StatusSummary: ro.StatusMessage ?? $"{ro.CompletedPoints:F1} / {ro.RequiredPoints:F1} RP.",
                IsBlocked: false));
        }

        // Native Planetary Entity Movement Orders (not already idle)
        foreach (var ent in planetaryEntities.Values
            .Where(e => (isOmniscient || string.Equals(e.EffectiveOwnerId, observerId, StringComparison.Ordinal))
                && e.OperationalState is PlanetaryOperationalState.MovingDirect or PlanetaryOperationalState.FollowingRoute or PlanetaryOperationalState.Loitering or PlanetaryOperationalState.Blocked))
        {
            rows.Add(new UnifiedRegisterEntry(
                EntryId: $"move:{ent.Id}",
                Tier: "DirectOrder",
                DomainKind: $"Planetary ({ent.Kind})",
                Title: $"{ent.Label}: {ent.OperationalState}",
                OrganizationName: ent.ParentOrganizationId ?? "Surface Operations",
                State: ent.OperationalState == PlanetaryOperationalState.Blocked ? "Blocked" : "Active",
                SystemId: ent.SystemId,
                BodyId: ent.BodyId,
                EntityId: ent.Id,
                EntityLabel: ent.Label,
                ParentId: null,
                Priority: 5,
                ProgressFraction: 0.5,
                StartedAtTicks: ent.LastUpdatedTicks,
                EstimatedEndTicks: PlanetaryOperationsEngine.NextEventTick(ent),
                StatusSummary: ent.StatusReason ?? $"{ent.CurrentSpeedMps:F1} m/s.",
                IsBlocked: ent.OperationalState == PlanetaryOperationalState.Blocked));
        }

        // Native Spacecraft & Orbital Flight Plans
        AppendSpacecraftToRegisterLocked(rows);

        return [.. rows
            .OrderBy(r => r.Tier switch { "Operation" => 0, "Mission" => 1, "OrderQueue" => 2, "StandingPolicy" => 3, _ => 4 })
            .ThenBy(r => r.Priority)
            .ThenBy(r => r.Title, StringComparer.Ordinal)];
    }

    // =========================================================================
    // One-Click Luna Operations Demo Bootstrapper (Safe on Any Seeded Campaign)
    // =========================================================================

    public CampaignOperation BootstrapSampleLunaOperations(string ownerId, PlanetarySurveyPacks? surveyPacks = null)
    {
        var solId = GalacticSectorRegistry.AuthoredSol.Id.Value;
        const string lunaId = "moon-moon";

        // Discover real existing facilities & rovers on Luna (or any body in Sol).
        List<EconomicFacility> bodyFacs;
        List<ScopedPlanetaryEntityRecord> bodyCarriers;
        EconomicFacility? orbitalDock;
        string targetBody = lunaId;

        lock (gate)
        {
            bodyFacs = economicFacilities.Values
                .Where(f => string.Equals(f.SystemId, solId, StringComparison.Ordinal) && string.Equals(f.BodyId, lunaId, StringComparison.Ordinal))
                .OrderBy(f => f.FacilityId, StringComparer.Ordinal)
                .ToList();
            if (bodyFacs.Count == 0)
            {
                bodyFacs = economicFacilities.Values
                    .Where(f => string.Equals(f.SystemId, solId, StringComparison.Ordinal) && f.EnvironmentKind != FacilityEnvironmentKind.Orbital)
                    .OrderBy(f => f.BodyId, StringComparer.Ordinal)
                    .ThenBy(f => f.FacilityId, StringComparer.Ordinal)
                    .ToList();
                if (bodyFacs.Count > 0)
                    targetBody = bodyFacs[0].BodyId;
            }

            orbitalDock = economicFacilities.Values
                .FirstOrDefault(f => string.Equals(f.SystemId, solId, StringComparison.Ordinal) && f.EnvironmentKind == FacilityEnvironmentKind.Orbital);

            bodyCarriers = planetaryEntities.Values
                .Where(e => string.Equals(e.SystemId, solId, StringComparison.Ordinal)
                    && string.Equals(e.BodyId, targetBody, StringComparison.Ordinal)
                    && CargoHoldSpec.IsPlanetaryCargoCarrier(e.Kind))
                .OrderBy(e => e.Id, StringComparer.Ordinal)
                .ToList();
        }

        var originFacId = bodyFacs.Count > 0 ? bodyFacs[0].FacilityId : null;
        var destFacId = bodyFacs.Count > 1 ? bodyFacs[1].FacilityId : originFacId;
        var carrierId = bodyCarriers.Count > 0 ? bodyCarriers[0].Id : (originFacId ?? "moon-moon");

        // 1. Create Operation: Operation Artemis Industrial Expansion
        var op = CreateOperation(
            ownerId: ownerId,
            name: "Operation Artemis Industrial Expansion",
            description: "Multi-phase lunar industrialization coordinating volatile extraction, surface haulage, spaceport relay, and autonomous contingency response.",
            organizationName: "Luna Industrial Authority",
            commanderName: "Dir. Elena Vance",
            systemId: solId,
            bodyId: targetBody,
            priority: 2,
            autonomyMode: CommandAutonomyMode.Supervised,
            notificationPolicy: OperationNotificationPolicy.Notify,
            activateImmediately: true);

        // 2. Phase 1 Mission: Primary Logistics Supply Loop (Discrete, AutoEscalate eligible)
        var m1 = CreateMission(
            ownerId: ownerId,
            name: "Shackleton Ice Supply Loop",
            summary: "Maintain volatile buffer at processing complex using pooled lunar cargo rovers.",
            kind: OperationMissionKind.LogisticsSupply,
            systemId: solId,
            bodyId: targetBody,
            operationId: op.OperationId,
            organizationName: "Luna Surface Transport",
            commanderName: "Capt. Marcus Hale",
            originFacilityId: originFacId,
            destinationFacilityId: destFacId != originFacId ? destFacId : null,
            commodityId: EconomyMaterials.WaterIce,
            targetMassKg: 8_000,
            minStockThresholdKg: 3_000,
            targetStockKg: 12_000,
            priority: 2,
            autonomyMode: CommandAutonomyMode.Supervised,
            fidelityMode: MissionFidelityMode.AutoEscalate,
            notificationPolicy: OperationNotificationPolicy.Notify,
            allowPoolDispatch: true,
            releaseExcessOnSatisfied: true,
            assignedAssetIds: bodyCarriers.Count > 0 ? [bodyCarriers[0].Id] : null,
            surveyPacks: surveyPacks);

        // 3. Phase 2 Mission: Multi-Domain Intermodal Propellant Relay (depends on Phase 1)
        var m2 = CreateMission(
            ownerId: ownerId,
            name: "Luna-to-Orbit Propellant Relay",
            summary: "Multi-domain relay from lunar processing plant through spaceport pad up to orbital dock.",
            kind: OperationMissionKind.IntermodalRelay,
            systemId: solId,
            bodyId: targetBody,
            operationId: op.OperationId,
            organizationName: "Orbital Logistics Authority",
            commanderName: "Cmdr. Priya Nair",
            originFacilityId: originFacId,
            destinationFacilityId: destFacId,
            orbitalDestinationFacilityId: orbitalDock?.FacilityId,
            commodityId: EconomyMaterials.RefinedPropellant,
            targetMassKg: 6_000,
            minStockThresholdKg: 2_000,
            targetStockKg: 10_000,
            priority: 3,
            autonomyMode: CommandAutonomyMode.Supervised,
            fidelityMode: MissionFidelityMode.Discrete,
            notificationPolicy: OperationNotificationPolicy.Notify,
            activationCondition: new OperationCondition(OperationTriggerKind.AfterMissionSatisfied, m1.MissionId, Description: $"Activate once '{m1.Name}' reaches target buffer."),
            dependsOnMissionIds: [m1.MissionId],
            surveyPacks: surveyPacks);

        // 4. Phase 3 Mission: Standing Emergency & Logistics Recovery (Manual approval -> feeds Command Inbox!)
        _ = CreateMission(
            ownerId: ownerId,
            name: "Cislunar Emergency & Tow Watch",
            summary: "Standing search-and-rescue and logistics recovery watch covering lunar surface and cislunar traffic.",
            kind: OperationMissionKind.SupportAndRescue,
            systemId: solId,
            bodyId: targetBody,
            operationId: op.OperationId,
            organizationName: "Cislunar Safety Corps",
            commanderName: "Lt. Cmdr. Owen Park",
            priority: 1,
            autonomyMode: CommandAutonomyMode.Manual,
            fidelityMode: MissionFidelityMode.Discrete,
            notificationPolicy: OperationNotificationPolicy.RequireDecision,
            surveyPacks: surveyPacks);

        // 5. Aurora-style Repeating Order Queue with Hysteresis Conditional Interrupt Rule!
        var sampleSteps = new List<QueuedOrderStep>
        {
            new(
                StepId: "",
                Action: originFacId is not null && destFacId is not null && originFacId != destFacId ? OrderStepActionKind.HaulCommodity : OrderStepActionKind.LoadCargo,
                Label: "Collect Water Ice Load",
                SystemId: solId,
                BodyId: targetBody,
                OriginFacilityId: originFacId,
                DestinationFacilityId: destFacId,
                CommodityId: EconomyMaterials.WaterIce,
                QuantityKg: 6_000,
                WaitDurationSeconds: 1_800),
            new(
                StepId: "",
                Action: OrderStepActionKind.RefuelAndService,
                Label: "Thermal & Battery Inspection",
                SystemId: solId,
                BodyId: targetBody,
                DestinationFacilityId: destFacId ?? originFacId,
                WaitDurationSeconds: 1_200),
            new(
                StepId: "",
                Action: OrderStepActionKind.WaitDuration,
                Label: "Stage for Next Dispatch Window",
                SystemId: solId,
                BodyId: targetBody,
                WaitDurationSeconds: 1_800),
        };

        var sampleRule = new ConditionalInterruptRule(
            RuleId: "",
            Name: "Auto-Divert on Warehouse Full (>90%)",
            Metric: ConditionalRuleMetric.DestinationStorageFullPercent,
            EnterThreshold: 90.0,
            ExitThreshold: 70.0,
            CooldownSeconds: 3_600,
            DiversionAction: OrderStepActionKind.HoldStandby,
            DiversionTargetId: destFacId ?? originFacId,
            CommodityId: EconomyMaterials.WaterIce,
            Enabled: true);

        _ = CreateOrderQueue(
            ownerId: ownerId,
            assetId: carrierId,
            systemId: solId,
            bodyId: targetBody,
            parentMissionId: m1.MissionId,
            organizationName: "Luna Surface Transport",
            repeatQueue: true,
            notificationPolicy: OperationNotificationPolicy.Notify,
            steps: sampleSteps,
            rules: [sampleRule],
            surveyPacks: surveyPacks);

        // 6. File an actionable Distress/Logistics Ticket so Command Inbox lights up immediately!
        _ = CreateManualServiceRequest(
            ownerId: ownerId,
            kind: ServiceRequestKind.DistressAndTow,
            title: "Rover Coolant Leak — Sector 4 Ridge",
            details: "Utility hauler reports radiator pressure drop 18 km from base; requesting recovery tow or replacement dispatch.",
            systemId: solId,
            bodyId: targetBody,
            sourceEntityId: carrierId,
            commodityId: EconomyMaterials.MachineryParts,
            quantityKg: 500,
            priority: 1,
            organizationName: "Field Telemetry");

        // Ensure an inbox proposal exists for Corridor escalation too so player can test 1-tap approval!
        lock (gate)
        {
            if (originFacId is not null && destFacId is not null && originFacId != destFacId)
            {
                EnsureProposalLocked(
                    ownerId,
                    CommandProposalKind.EscalateCorridor,
                    $"Escalate '{m1.Name}' to Scheduled Corridor",
                    "Luna surface route is stable. Escalating to analytical Scheduled Corridor cuts simulation overhead ~57× while preserving mass conservation.",
                    m1.OrganizationName,
                    m1.CommanderName,
                    solId,
                    targetBody,
                    m1.MissionId,
                    destFacId,
                    originFacId,
                    destFacId,
                    EconomyMaterials.WaterIce,
                    8_000);
            }
            return operations[op.OperationId];
        }
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private ImmutableArray<QueuedOrderStep> NormalizeSteps(IEnumerable<QueuedOrderStep> steps, string systemId, string? bodyId)
    {
        var list = ImmutableArray.CreateBuilder<QueuedOrderStep>();
        foreach (var s in steps)
        {
            list.Add(s with
            {
                StepId = string.IsNullOrWhiteSpace(s.StepId)
                    ? FormattableString.Invariant($"stp-{nextOperationsSeq++:000000}")
                    : s.StepId,
                SystemId = string.IsNullOrWhiteSpace(s.SystemId) ? systemId : s.SystemId,
                BodyId = string.IsNullOrWhiteSpace(s.BodyId) ? bodyId : s.BodyId,
                Label = string.IsNullOrWhiteSpace(s.Label) ? s.Action.ToString() : s.Label.Trim(),
                State = OrderStepState.Pending,
            });
        }
        return list.ToImmutable();
    }

    private (string Name, string Kind, string? BodyId) ResolveAssetMetadataLocked(string systemId, string? bodyId, string assetId)
    {
        if (planetaryEntities.TryGetValue(assetId, out var pe))
            return (pe.Label, pe.Kind.ToString(), pe.BodyId);
        if (economicFacilities.TryGetValue(assetId, out var fac))
            return (fac.Name, $"Facility ({fac.EnvironmentKind})", fac.BodyId);
        foreach (var ctx in simulation.ActiveSystemIds)
        {
            var shipIds = simulation.SpacecraftIds(ctx);
            if (shipIds.Contains(assetId, StringComparer.Ordinal))
                return (simulation.SpacecraftDisplayName(ctx, assetId), "Spacecraft", bodyId);
        }
        return (assetId, "Asset", bodyId);
    }

    private string FacilityNameLocked(string? facilityId)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
            return "Unassigned";
        return economicFacilities.TryGetValue(facilityId, out var fac) ? fac.Name : facilityId;
    }
}
