using Quasar.Simulation;

namespace Quasar.Server;

internal static class UniverseOperationsEndpoints
{
    internal static void MapOperationsEndpoints(this RouteGroupBuilder api,
        Func<HttpContext, UniverseSession, string?, string?, UniverseObserver> authorize,
        Func<Func<IResult>, IResult> handle)
    {
        var ops = api.MapGroup("/operations");

        ops.MapGet("/workspace", (string? mode, string? observerId, HttpContext context, UniverseSession session) =>
            handle(() =>
            {
                var observer = authorize(context, session, mode, observerId);
                return Results.Ok(session.GetOperationsWorkspace(observer));
            }));

        ops.MapGet("/dry-run", (string? operationId, string? mode, string? observerId, HttpContext context, UniverseSession session) =>
            handle(() =>
            {
                var observer = authorize(context, session, mode, observerId);
                return Results.Ok(session.RunOperationsDryRun(observer, operationId));
            }));

        ops.MapGet("/capabilities", (string assetId, string? targetId, string? mode, string? observerId, HttpContext context, UniverseSession session) =>
            handle(() =>
            {
                var observer = authorize(context, session, mode, observerId);
                return Results.Ok(session.GetEntityCapabilities(observer, assetId, targetId));
            }));

        ops.MapPost("/capabilities", (CapabilitiesPreviewRequest request, HttpContext context, UniverseSession session) =>
            handle(() =>
            {
                var observer = authorize(context, session, request.Mode, request.ObserverId);
                var steps = (request.Steps ?? []).Select(ToQueuedStep).ToList();
                return Results.Ok(session.GetEntityCapabilities(observer, request.AssetId, request.TargetId, steps));
            }));

        ops.MapPost("/queue/preview", (PreviewOrderQueueRequest request, HttpContext context, UniverseSession session) =>
            handle(() =>
            {
                var observer = authorize(context, session, request.Mode, request.ObserverId);
                var steps = (request.Steps ?? []).Select(ToQueuedStep).ToList();
                var projections = session.PreviewOrderQueueShadow(observer, request.SystemId, request.BodyId, request.AssetId, steps);
                return Results.Ok(new { projections });
            }));

        ops.MapPost("/operation", (OperationActionRequest request, HttpContext context, UniverseSession session, PlanetarySurveyPacks surveyPacks) =>
            handle(() =>
            {
                var observer = authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.MutateOperations(request.Version, observer, (camp, owner) =>
                {
                    var op = (request.Action ?? "create").Trim().ToLowerInvariant();
                    switch (op)
                    {
                        case "create":
                            var created = camp.CreateOperation(
                                owner,
                                request.Name ?? "New Operation",
                                request.Description ?? string.Empty,
                                request.OrganizationName ?? "Central Operations Command",
                                request.CommanderName ?? "Operations Director",
                                request.SystemId ?? GalacticSectorRegistry.AuthoredSol.Id.Value,
                                request.BodyId,
                                request.Priority ?? 3,
                                ParseEnum(request.AutonomyMode, CommandAutonomyMode.Supervised),
                                ParseEnum(request.NotificationPolicy, OperationNotificationPolicy.Notify),
                                request.ActivateImmediately ?? true);
                            return $"Created operation '{created.Name}'.";

                        case "set-state":
                            if (string.IsNullOrWhiteSpace(request.OperationId))
                                throw new ArgumentException("operationId is required.");
                            var nextState = ParseEnum(request.State, OperationLifecycleState.Active);
                            var updated = camp.SetOperationState(request.OperationId, nextState, surveyPacks);
                            return $"Operation '{updated.Name}' -> {updated.State}.";

                        case "delete":
                            if (string.IsNullOrWhiteSpace(request.OperationId))
                                throw new ArgumentException("operationId is required.");
                            camp.DeleteOperation(request.OperationId);
                            return "Operation removed.";

                        default:
                            throw new ArgumentException($"Unsupported operation action '{request.Action}'.");
                    }
                }));
            }));

        ops.MapPost("/mission", (MissionActionRequest request, HttpContext context, UniverseSession session, PlanetarySurveyPacks surveyPacks) =>
            handle(() =>
            {
                var observer = authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.MutateOperations(request.Version, observer, (camp, owner) =>
                {
                    var act = (request.Action ?? "create").Trim().ToLowerInvariant();
                    switch (act)
                    {
                        case "create":
                            var kind = ParseEnum(request.Kind, OperationMissionKind.LogisticsSupply);
                            var actCond = !string.IsNullOrWhiteSpace(request.ActivationTriggerKind)
                                ? new OperationCondition(
                                    ParseEnum(request.ActivationTriggerKind, OperationTriggerKind.Immediate),
                                    request.ActivationReferenceId,
                                    request.CommodityId,
                                    request.ActivationThresholdValue,
                                    request.ActivationTargetTicks,
                                    request.ActivationDescription)
                                : null;
                            var satCond = !string.IsNullOrWhiteSpace(request.SatisfactionTriggerKind)
                                ? new OperationCondition(
                                    ParseEnum(request.SatisfactionTriggerKind, OperationTriggerKind.InventoryAtLeast),
                                    request.DestinationFacilityId,
                                    request.CommodityId,
                                    request.TargetStockKg ?? 10_000)
                                : null;
                            var m = camp.CreateMission(
                                ownerId: owner,
                                name: request.Name ?? "New Mission",
                                summary: request.Summary ?? string.Empty,
                                kind: kind,
                                systemId: request.SystemId ?? GalacticSectorRegistry.AuthoredSol.Id.Value,
                                bodyId: request.BodyId,
                                operationId: request.OperationId,
                                organizationName: request.OrganizationName,
                                commanderName: request.CommanderName,
                                originFacilityId: request.OriginFacilityId,
                                destinationFacilityId: request.DestinationFacilityId,
                                commodityId: request.CommodityId,
                                targetMassKg: request.TargetMassKg ?? 10_000,
                                minStockThresholdKg: request.MinStockThresholdKg ?? 3_000,
                                targetStockKg: request.TargetStockKg ?? 12_000,
                                priority: request.Priority ?? 4,
                                autonomyMode: ParseEnum(request.AutonomyMode, CommandAutonomyMode.Supervised),
                                fidelityMode: ParseEnum(request.FidelityMode, MissionFidelityMode.Discrete),
                                notificationPolicy: ParseEnum(request.NotificationPolicy, OperationNotificationPolicy.Notify),
                                allowPoolDispatch: request.AllowPoolDispatch ?? true,
                                releaseExcessOnSatisfied: request.ReleaseExcessOnSatisfied ?? true,
                                activationCondition: actCond,
                                satisfactionCondition: satCond,
                                dependsOnMissionIds: request.DependsOnMissionIds,
                                assignedAssetIds: request.AssignedAssetIds,
                                recipeId: request.RecipeId,
                                orbitalDestinationBodyId: request.OrbitalDestinationBodyId,
                                orbitalDestinationFacilityId: request.OrbitalDestinationFacilityId,
                                routePreference: ParseEnum(request.RoutePreference, CourseRoutePreference.Fastest),
                                surveyPacks: surveyPacks);
                            return $"Created mission '{m.Name}'.";

                        case "update":
                            if (string.IsNullOrWhiteSpace(request.MissionId))
                                throw new ArgumentException("missionId is required.");
                            var updated = camp.UpdateMissionControl(
                                request.MissionId,
                                state: string.IsNullOrWhiteSpace(request.State) ? null : ParseEnum(request.State, OperationLifecycleState.Active),
                                autonomyMode: string.IsNullOrWhiteSpace(request.AutonomyMode) ? null : ParseEnum(request.AutonomyMode, CommandAutonomyMode.Supervised),
                                fidelityMode: string.IsNullOrWhiteSpace(request.FidelityMode) ? null : ParseEnum(request.FidelityMode, MissionFidelityMode.Discrete),
                                notificationPolicy: string.IsNullOrWhiteSpace(request.NotificationPolicy) ? null : ParseEnum(request.NotificationPolicy, OperationNotificationPolicy.Notify),
                                priority: request.Priority,
                                corridorVehicleCount: request.CorridorVehicleCount ?? 2,
                                surveyPacks: surveyPacks);
                            return $"Updated mission '{updated.Name}' ({updated.State} / {updated.FidelityMode}).";

                        case "delete":
                            if (string.IsNullOrWhiteSpace(request.MissionId))
                                throw new ArgumentException("missionId is required.");
                            camp.DeleteMission(request.MissionId);
                            return "Mission removed.";

                        default:
                            throw new ArgumentException($"Unsupported mission action '{request.Action}'.");
                    }
                }));
            }));

        ops.MapPost("/queue", (QueueActionRequest request, HttpContext context, UniverseSession session, PlanetarySurveyPacks surveyPacks) =>
            handle(() =>
            {
                var observer = authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.MutateOperations(request.Version, observer, (camp, owner) =>
                {
                    var act = (request.Action ?? "create").Trim().ToLowerInvariant();
                    switch (act)
                    {
                        case "create":
                            if (string.IsNullOrWhiteSpace(request.AssetId))
                                throw new ArgumentException("assetId is required.");
                            var steps = (request.Steps ?? []).Select(ToQueuedStep).ToList();
                            var rules = (request.Rules ?? []).Select(ToConditionalRule).ToList();
                            var q = camp.CreateOrderQueue(
                                owner,
                                request.AssetId,
                                request.SystemId ?? GalacticSectorRegistry.AuthoredSol.Id.Value,
                                request.BodyId,
                                request.ParentMissionId,
                                request.OrganizationName,
                                request.RepeatQueue ?? false,
                                ParseEnum(request.NotificationPolicy, OperationNotificationPolicy.Notify),
                                steps,
                                rules,
                                surveyPacks);
                            return $"Created order queue for {q.AssetName}.";

                        case "append-step":
                            if (string.IsNullOrWhiteSpace(request.QueueId) || request.Step is null)
                                throw new ArgumentException("queueId and step are required.");
                            var appended = camp.AppendQueueStep(request.QueueId, ToQueuedStep(request.Step), surveyPacks);
                            return $"Appended step to {appended.AssetName}.";

                        case "remove-step":
                            if (string.IsNullOrWhiteSpace(request.QueueId) || string.IsNullOrWhiteSpace(request.StepId))
                                throw new ArgumentException("queueId and stepId are required.");
                            camp.RemoveQueueStep(request.QueueId, request.StepId);
                            return "Step removed.";

                        case "reorder-step":
                            if (string.IsNullOrWhiteSpace(request.QueueId) || string.IsNullOrWhiteSpace(request.StepId))
                                throw new ArgumentException("queueId and stepId are required.");
                            camp.ReorderQueueStep(request.QueueId, request.StepId, request.Delta ?? 0);
                            return "Queue step reordered.";

                        case "update":
                            if (string.IsNullOrWhiteSpace(request.QueueId))
                                throw new ArgumentException("queueId is required.");
                            camp.UpdateOrderQueueSettings(
                                request.QueueId,
                                request.RepeatQueue,
                                string.IsNullOrWhiteSpace(request.State) ? null : ParseEnum(request.State, OperationLifecycleState.Active),
                                string.IsNullOrWhiteSpace(request.NotificationPolicy) ? null : ParseEnum(request.NotificationPolicy, OperationNotificationPolicy.Notify));
                            return "Order queue updated.";

                        case "add-rule":
                            if (string.IsNullOrWhiteSpace(request.QueueId) || request.Rule is null)
                                throw new ArgumentException("queueId and rule are required.");
                            camp.AddConditionalRuleToQueue(request.QueueId, ToConditionalRule(request.Rule));
                            return "Conditional interrupt rule added.";

                        case "remove-rule":
                            if (string.IsNullOrWhiteSpace(request.QueueId) || string.IsNullOrWhiteSpace(request.RuleId))
                                throw new ArgumentException("queueId and ruleId are required.");
                            camp.RemoveConditionalRuleFromQueue(request.QueueId, request.RuleId);
                            return "Conditional rule removed.";

                        case "divert":
                            if (string.IsNullOrWhiteSpace(request.QueueId))
                                throw new ArgumentException("queueId is required.");
                            var diverted = camp.PushInterruptDiversion(
                                request.QueueId,
                                string.IsNullOrWhiteSpace(request.DiversionReason) ? "Operator maintenance diversion" : request.DiversionReason,
                                ParseEnum(request.InterruptSlot, InterruptSlotKind.ActiveDiversion),
                                ParseEnum(request.DiversionAction, OrderStepActionKind.RefuelAndService),
                                request.DestinationFacilityId,
                                request.CommodityId,
                                request.QuantityKg ?? 0,
                                request.WaitDurationSeconds ?? 1_800);
                            return $"Pushed lossless diversion on {diverted.AssetName}; base queue preserved.";

                        case "resume":
                            if (string.IsNullOrWhiteSpace(request.QueueId))
                                throw new ArgumentException("queueId is required.");
                            var resumed = camp.ResumeFromInterruptDiversion(request.QueueId, surveyPacks);
                            return $"Resumed {resumed.AssetName} from interrupt return anchor.";

                        case "delete":
                            if (string.IsNullOrWhiteSpace(request.QueueId))
                                throw new ArgumentException("queueId is required.");
                            camp.DeleteOrderQueue(request.QueueId);
                            return "Order queue deleted.";

                        default:
                            throw new ArgumentException($"Unsupported queue action '{request.Action}'.");
                    }
                }));
            }));

        ops.MapPost("/inbox/decide", (DecideProposalRequest request, HttpContext context, UniverseSession session, PlanetarySurveyPacks surveyPacks) =>
            handle(() =>
            {
                var observer = authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.MutateOperations(request.Version, observer, (camp, _) =>
                {
                    if (string.IsNullOrWhiteSpace(request.ProposalId))
                        throw new ArgumentException("proposalId is required.");
                    var decided = camp.DecideCommandProposal(request.ProposalId, request.Approve, request.Note, surveyPacks);
                    return $"{decided.State}: {decided.Title}";
                }));
            }));

        ops.MapPost("/request", (ServiceRequestActionRequest request, HttpContext context, UniverseSession session) =>
            handle(() =>
            {
                var observer = authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.MutateOperations(request.Version, observer, (camp, owner) =>
                {
                    var act = (request.Action ?? "create").Trim().ToLowerInvariant();
                    switch (act)
                    {
                        case "create":
                            var created = camp.CreateManualServiceRequest(
                                owner,
                                ParseEnum(request.Kind, ServiceRequestKind.DistressAndTow),
                                request.Title ?? "Assistance Requested",
                                request.Details ?? string.Empty,
                                request.SystemId ?? GalacticSectorRegistry.AuthoredSol.Id.Value,
                                request.BodyId,
                                request.SourceEntityId,
                                request.CommodityId,
                                request.QuantityKg ?? 0,
                                request.Priority ?? 2,
                                request.OrganizationName);
                            return $"Filed service request '{created.Title}'.";

                        case "claim":
                        case "update":
                            if (string.IsNullOrWhiteSpace(request.RequestId))
                                throw new ArgumentException("requestId is required.");
                            var next = ParseEnum(request.State, ServiceRequestState.Claimed);
                            var updated = camp.ClaimOrUpdateServiceRequest(request.RequestId, next, request.MissionId);
                            return $"Service request '{updated.Title}' -> {updated.State}.";

                        default:
                            throw new ArgumentException($"Unsupported service request action '{request.Action}'.");
                    }
                }));
            }));

        ops.MapPost("/template", (TemplateActionRequest request, HttpContext context, UniverseSession session, PlanetarySurveyPacks surveyPacks) =>
            handle(() =>
            {
                var observer = authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.MutateOperations(request.Version, observer, (camp, owner) =>
                {
                    var act = (request.Action ?? "instantiate").Trim().ToLowerInvariant();
                    switch (act)
                    {
                        case "save":
                            if (string.IsNullOrWhiteSpace(request.MissionId))
                                throw new ArgumentException("missionId is required.");
                            var saved = camp.SaveMissionAsTemplate(request.MissionId, request.Name ?? "Custom Mission SOP", request.Category);
                            return $"Saved reusable template '{saved.Name}'.";

                        case "instantiate":
                            if (string.IsNullOrWhiteSpace(request.TemplateId))
                                throw new ArgumentException("templateId is required.");
                            var m = camp.InstantiateTemplate(
                                owner,
                                request.TemplateId,
                                request.Name,
                                request.SystemId ?? GalacticSectorRegistry.AuthoredSol.Id.Value,
                                request.BodyId,
                                request.OperationId,
                                request.OriginFacilityId,
                                request.DestinationFacilityId,
                                request.OrbitalDestinationFacilityId,
                                request.CommodityId,
                                request.RecipeId,
                                string.IsNullOrWhiteSpace(request.AutonomyMode) ? null : ParseEnum(request.AutonomyMode, CommandAutonomyMode.Supervised),
                                string.IsNullOrWhiteSpace(request.FidelityMode) ? null : ParseEnum(request.FidelityMode, MissionFidelityMode.Discrete),
                                surveyPacks);
                            return $"Deployed mission '{m.Name}' from template.";

                        default:
                            throw new ArgumentException($"Unsupported template action '{request.Action}'.");
                    }
                }));
            }));

        ops.MapPost("/bootstrap-demo", (BootstrapDemoRequest request, HttpContext context, UniverseSession session, PlanetarySurveyPacks surveyPacks) =>
            handle(() =>
            {
                var observer = authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.MutateOperations(request.Version, observer, (camp, owner) =>
                {
                    var op = camp.BootstrapSampleLunaOperations(owner, surveyPacks);
                    return $"Deployed '{op.Name}' with missions, intermodal relay, repeating rover queue, conditional rule, and inbox proposals.";
                }));
            }));
    }

    private static TEnum ParseEnum<TEnum>(string? raw, TEnum fallback) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;
        return Enum.TryParse<TEnum>(raw.Trim(), ignoreCase: true, out var parsed)
            ? parsed
            : throw new ArgumentException($"Invalid {typeof(TEnum).Name} value '{raw}'.");
    }

    private static QueuedOrderStep ToQueuedStep(StepInputDto dto) =>
        new(
            StepId: dto.StepId ?? string.Empty,
            Action: ParseEnum(dto.Action, OrderStepActionKind.WaitDuration),
            Label: dto.Label ?? dto.Action ?? "Order Step",
            SystemId: dto.SystemId ?? GalacticSectorRegistry.AuthoredSol.Id.Value,
            BodyId: dto.BodyId,
            OriginFacilityId: dto.OriginFacilityId,
            DestinationFacilityId: dto.DestinationFacilityId,
            CommodityId: dto.CommodityId,
            QuantityKg: dto.QuantityKg ?? 0.0,
            WaitDurationSeconds: dto.WaitDurationSeconds ?? 1_800,
            DelayBeforeStartSeconds: dto.DelayBeforeStartSeconds ?? 0,
            RecipeId: dto.RecipeId,
            TargetLatitudeDegrees: dto.TargetLatitudeDegrees,
            TargetLongitudeDegrees: dto.TargetLongitudeDegrees,
            ArrivalKind: dto.ArrivalKind,
            RoutePreference: ParseEnum(dto.RoutePreference, CourseRoutePreference.Fastest),
            TechId: dto.TechId);

    private static ConditionalInterruptRule ToConditionalRule(RuleInputDto dto) =>
        new(
            RuleId: dto.RuleId ?? string.Empty,
            Name: string.IsNullOrWhiteSpace(dto.Name) ? "Conditional Interrupt Rule" : dto.Name.Trim(),
            Metric: ParseEnum(dto.Metric, ConditionalRuleMetric.DestinationStorageFullPercent),
            EnterThreshold: dto.EnterThreshold ?? 90.0,
            ExitThreshold: dto.ExitThreshold ?? 70.0,
            CooldownSeconds: dto.CooldownSeconds ?? 3_600,
            DiversionAction: ParseEnum(dto.DiversionAction, OrderStepActionKind.HoldStandby),
            DiversionTargetId: dto.DiversionTargetId,
            CommodityId: dto.CommodityId,
            Enabled: dto.Enabled ?? true);

    private sealed record StepInputDto(
        string? StepId = null,
        string? Action = null,
        string? Label = null,
        string? SystemId = null,
        string? BodyId = null,
        string? OriginFacilityId = null,
        string? DestinationFacilityId = null,
        string? CommodityId = null,
        double? QuantityKg = null,
        int? WaitDurationSeconds = null,
        int? DelayBeforeStartSeconds = null,
        string? RecipeId = null,
        double? TargetLatitudeDegrees = null,
        double? TargetLongitudeDegrees = null,
        string? ArrivalKind = null,
        string? RoutePreference = null,
        string? TechId = null);

    private sealed record CapabilitiesPreviewRequest(
        string AssetId,
        string? TargetId = null,
        IReadOnlyList<StepInputDto>? Steps = null,
        string? Mode = null,
        string? ObserverId = null);

    private sealed record RuleInputDto(
        string? RuleId = null,
        string? Name = null,
        string? Metric = null,
        double? EnterThreshold = null,
        double? ExitThreshold = null,
        int? CooldownSeconds = null,
        string? DiversionAction = null,
        string? DiversionTargetId = null,
        string? CommodityId = null,
        bool? Enabled = true);

    private sealed record PreviewOrderQueueRequest(
        string SystemId,
        string? BodyId,
        string AssetId,
        IReadOnlyList<StepInputDto>? Steps = null,
        string? Mode = null,
        string? ObserverId = null);

    private sealed record OperationActionRequest(
        string InstanceId,
        long Revision,
        string? Action = "create",
        string? OperationId = null,
        string? Name = null,
        string? Description = null,
        string? OrganizationName = null,
        string? CommanderName = null,
        string? SystemId = null,
        string? BodyId = null,
        int? Priority = null,
        string? AutonomyMode = null,
        string? NotificationPolicy = null,
        string? State = null,
        bool? ActivateImmediately = true,
        string? Mode = null,
        string? ObserverId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record MissionActionRequest(
        string InstanceId,
        long Revision,
        string? Action = "create",
        string? MissionId = null,
        string? OperationId = null,
        string? Name = null,
        string? Summary = null,
        string? Kind = null,
        string? OrganizationName = null,
        string? CommanderName = null,
        string? SystemId = null,
        string? BodyId = null,
        string? OriginFacilityId = null,
        string? DestinationFacilityId = null,
        string? OrbitalDestinationBodyId = null,
        string? OrbitalDestinationFacilityId = null,
        string? CommodityId = null,
        string? RecipeId = null,
        double? TargetMassKg = null,
        double? MinStockThresholdKg = null,
        double? TargetStockKg = null,
        int? Priority = null,
        string? AutonomyMode = null,
        string? FidelityMode = null,
        string? NotificationPolicy = null,
        string? State = null,
        bool? AllowPoolDispatch = true,
        bool? ReleaseExcessOnSatisfied = true,
        string? ActivationTriggerKind = null,
        string? ActivationReferenceId = null,
        double? ActivationThresholdValue = null,
        long? ActivationTargetTicks = null,
        string? ActivationDescription = null,
        string? SatisfactionTriggerKind = null,
        IReadOnlyList<string>? DependsOnMissionIds = null,
        IReadOnlyList<string>? AssignedAssetIds = null,
        int? CorridorVehicleCount = null,
        string? RoutePreference = null,
        string? Mode = null,
        string? ObserverId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record QueueActionRequest(
        string InstanceId,
        long Revision,
        string? Action = "create",
        string? QueueId = null,
        string? AssetId = null,
        string? SystemId = null,
        string? BodyId = null,
        string? ParentMissionId = null,
        string? OrganizationName = null,
        bool? RepeatQueue = null,
        string? State = null,
        string? NotificationPolicy = null,
        IReadOnlyList<StepInputDto>? Steps = null,
        IReadOnlyList<RuleInputDto>? Rules = null,
        StepInputDto? Step = null,
        string? StepId = null,
        int? Delta = null,
        RuleInputDto? Rule = null,
        string? RuleId = null,
        string? DiversionReason = null,
        string? InterruptSlot = null,
        string? DiversionAction = null,
        string? DestinationFacilityId = null,
        string? CommodityId = null,
        double? QuantityKg = null,
        int? WaitDurationSeconds = null,
        string? Mode = null,
        string? ObserverId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record DecideProposalRequest(
        string InstanceId,
        long Revision,
        string ProposalId,
        bool Approve,
        string? Note = null,
        string? Mode = null,
        string? ObserverId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record ServiceRequestActionRequest(
        string InstanceId,
        long Revision,
        string? Action = "create",
        string? RequestId = null,
        string? Kind = null,
        string? State = null,
        string? Title = null,
        string? Details = null,
        string? SystemId = null,
        string? BodyId = null,
        string? SourceEntityId = null,
        string? CommodityId = null,
        double? QuantityKg = null,
        int? Priority = null,
        string? OrganizationName = null,
        string? MissionId = null,
        string? Mode = null,
        string? ObserverId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record TemplateActionRequest(
        string InstanceId,
        long Revision,
        string? Action = "instantiate",
        string? TemplateId = null,
        string? MissionId = null,
        string? Name = null,
        string? Category = null,
        string? SystemId = null,
        string? BodyId = null,
        string? OperationId = null,
        string? OriginFacilityId = null,
        string? DestinationFacilityId = null,
        string? OrbitalDestinationFacilityId = null,
        string? CommodityId = null,
        string? RecipeId = null,
        string? AutonomyMode = null,
        string? FidelityMode = null,
        string? Mode = null,
        string? ObserverId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record BootstrapDemoRequest(
        string InstanceId,
        long Revision,
        string? Mode = null,
        string? ObserverId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }
}
