using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record OperationsWorkspaceView(
    string InstanceId,
    long Revision,
    string Mode,
    string ObserverId,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    int PendingInboxCount,
    int OpenRequestsCount,
    int ActiveOperationsCount,
    int ActiveMissionsCount,
    int ActiveQueuesCount,
    int BlockedCount,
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

public sealed record OperationsMutationView(
    string InstanceId,
    long Revision,
    OperationsWorkspaceView Workspace,
    string? Message = null);

public sealed partial class UniverseSession
{
    public OperationsWorkspaceView GetOperationsWorkspace(UniverseObserver observer)
    {
        SeededCampaign current;
        string currentInstance;
        long currentRev;
        lock (gate)
        {
            if (campaign is null)
                throw new InvalidOperationException("No seeded campaign is loaded.");
            current = campaign;
            currentInstance = instanceId;
            currentRev = revision;
        }

        var isOmniscient = observer.Mode == UniverseViewMode.Omniscient;
        var snap = current.GetOperationsWorkspace(observer.ObserverId, isOmniscient);
        return BuildOperationsWorkspaceView(currentInstance, currentRev, observer, snap);
    }

    public OperationDryRunReport RunOperationsDryRun(UniverseObserver observer, string? operationId)
    {
        SeededCampaign current;
        lock (gate)
        {
            if (campaign is null)
                throw new InvalidOperationException("No seeded campaign is loaded.");
            current = campaign;
        }

        return current.RunOperationDryRun(
            string.IsNullOrWhiteSpace(operationId) ? null : operationId.Trim(),
            observer.ObserverId,
            observer.Mode == UniverseViewMode.Omniscient);
    }

    public ImmutableArray<OrderStepShadowProjection> PreviewOrderQueueShadow(
        UniverseObserver observer,
        string systemId,
        string? bodyId,
        string assetId,
        IReadOnlyList<QueuedOrderStep> steps)
    {
        _ = observer;
        SeededCampaign current;
        lock (gate)
        {
            if (campaign is null)
                throw new InvalidOperationException("No seeded campaign is loaded.");
            current = campaign;
        }

        return current.PreviewOrderQueueShadowState(systemId, bodyId, assetId, steps);
    }

    public EntityCapabilityProfile GetEntityCapabilities(
        UniverseObserver observer,
        string assetId,
        string? targetId,
        IReadOnlyList<QueuedOrderStep>? draftSteps = null)
    {
        SeededCampaign current;
        lock (gate)
        {
            if (campaign is null)
                throw new InvalidOperationException("No seeded campaign is loaded.");
            current = campaign;
        }

        return current.GetEntityCapabilityProfile(
            observer.ObserverId,
            observer.Mode == UniverseViewMode.Omniscient,
            assetId,
            targetId,
            draftSteps);
    }

    public OperationsMutationView MutateOperations(
        SessionVersion expected,
        UniverseObserver observer,
        Func<SeededCampaign, string, string?> action)
    {
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        SeededCampaign current;
        string currentInstance;
        long nextRev;
        string? message;

        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before modifying operations or orders.");
            current = campaign!;
            currentInstance = instanceId;
            message = action(current, owner);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }

        var snap = current.GetOperationsWorkspace(observer.ObserverId, observer.Mode == UniverseViewMode.Omniscient);
        var view = BuildOperationsWorkspaceView(currentInstance, nextRev, observer, snap);
        return new(currentInstance, nextRev, view, message);
    }

    private static OperationsWorkspaceView BuildOperationsWorkspaceView(
        string instanceId,
        long revision,
        UniverseObserver observer,
        OperationsWorkspaceSnapshot snap)
    {
        var pendingInbox = snap.CommandInbox.Count(p => p.State == CommandProposalState.Pending);
        var openReqs = snap.ServiceRequests.Count(r => r.State is ServiceRequestState.Open or ServiceRequestState.Claimed or ServiceRequestState.InProgress);
        var activeOps = snap.Operations.Count(o => o.State is OperationLifecycleState.Active or OperationLifecycleState.Scheduled);
        var activeMissions = snap.Missions.Count(m => m.State is OperationLifecycleState.Active or OperationLifecycleState.Scheduled);
        var activeQueues = snap.OrderQueues.Count(q => q.State is OperationLifecycleState.Active or OperationLifecycleState.Scheduled);
        var blockedCount = snap.RegisterEntries.Count(r => r.IsBlocked);

        return new OperationsWorkspaceView(
            InstanceId: instanceId,
            Revision: revision,
            Mode: observer.Mode == UniverseViewMode.Omniscient ? "omniscient" : "civilization",
            ObserverId: observer.ObserverId,
            AtTicks: snap.AtTicks,
            PendingInboxCount: pendingInbox,
            OpenRequestsCount: openReqs,
            ActiveOperationsCount: activeOps,
            ActiveMissionsCount: activeMissions,
            ActiveQueuesCount: activeQueues,
            BlockedCount: blockedCount,
            Operations: snap.Operations,
            Missions: snap.Missions,
            OrderQueues: snap.OrderQueues,
            ServiceRequests: snap.ServiceRequests,
            CommandInbox: snap.CommandInbox,
            Templates: snap.Templates,
            History: snap.History,
            BlockerChains: snap.BlockerChains,
            RegisterEntries: snap.RegisterEntries,
            GlobalForecast: snap.GlobalForecast,
            Catalog: snap.Catalog);
    }
}
