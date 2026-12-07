using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record PassengerTransferView(
    string TransferId,
    string OwnerId,
    string SystemId,
    string OriginBodyId,
    string OriginFacilityId,
    string DestinationBodyId,
    string DestinationFacilityId,
    string SkillTier,
    int Count,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long DepartedAtTicks,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long ArrivesAtTicks,
    string State,
    string? StatusMessage);

public sealed record BodyPopulationView(
    string InstanceId,
    long Revision,
    string SystemId,
    string BodyId,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    int TotalPopulation,
    ImmutableArray<PopulationCohort> Cohorts,
    ImmutableArray<SettlementSupportStatus> Settlements,
    ImmutableArray<FacilityWorkforceAllocation> WorkforceAllocations,
    ImmutableArray<PassengerTransferView> PassengerTransfers);

public sealed record PopulationMutationView(
    string InstanceId,
    long Revision,
    BodyPopulationView Population,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PassengerTransferView? PassengerTransfer = null);

public sealed partial class UniverseSession
{
    public BodyPopulationView GetBodyPopulation(
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint = null)
    {
        if (string.IsNullOrWhiteSpace(localBodyId))
            throw new ArgumentException("Body ID is required.", nameof(localBodyId));

        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyVisible(observer, summary, localBodyId, level, knowledge);

        long currentRev;
        long atTicks;
        lock (gate)
        {
            currentRev = revision;
            atTicks = current.AtTicks;
        }

        var isOmniscient = observer.Mode == UniverseViewMode.Omniscient;
        var (cohorts, settlements, allocations, transfers) = current.GetBodyPopulationState(summary.Id, localBodyId, surveyPacks);
        var visibleCohorts = isOmniscient
            ? cohorts
            : [.. cohorts.Where(c => string.Equals(c.OwnerId, observer.ObserverId, StringComparison.Ordinal))];
        var visibleTransfers = transfers
            .Where(t => isOmniscient || string.Equals(t.OwnerId, observer.ObserverId, StringComparison.Ordinal))
            .Select(ToPassengerTransferView)
            .ToImmutableArray();
        var totalPop = visibleCohorts.IsDefaultOrEmpty ? 0 : visibleCohorts.Sum(c => c.Count);

        return new(currentInstance, currentRev, summary.Id.Value, localBodyId, atTicks,
            totalPop, visibleCohorts, settlements, allocations, visibleTransfers);
    }

    public PopulationMutationView SetFacilityWorkforcePriority(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        string facilityId,
        int priority,
        SectorAddress? sectorHint = null)
    {
        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyVisible(observer, summary, localBodyId, level, knowledge);

        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before changing workforce priority.");
            current.SetFacilityWorkforcePriority(facilityId, priority);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }

        var pop = GetBodyPopulation(observer, systemIdText, localBodyId, sectorHint);
        return new(currentInstance, nextRev, pop);
    }

    public PopulationMutationView RelocatePopulationCohort(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string originBodyId,
        string originFacilityId,
        string destinationBodyId,
        string destinationFacilityId,
        string skillTierText,
        int count,
        SectorAddress? sectorHint = null)
    {
        var tier = ParseSkillTier(skillTierText);
        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyVisible(observer, summary, originBodyId, level, knowledge);

        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        PassengerTransferOrder transfer;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before relocating population cohorts.");
            transfer = current.RelocatePopulationCohort(owner, summary, originBodyId, originFacilityId,
                destinationBodyId, destinationFacilityId, tier, count);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }

        var pop = GetBodyPopulation(observer, systemIdText, originBodyId, sectorHint);
        return new(currentInstance, nextRev, pop, ToPassengerTransferView(transfer));
    }

    private static WorkforceSkillTier ParseSkillTier(string? text) =>
        (text?.Trim().ToLowerInvariant()) switch
        {
            "general" => WorkforceSkillTier.General,
            "technician" or "tech" => WorkforceSkillTier.Technician,
            "engineer" or "eng" => WorkforceSkillTier.Engineer,
            _ => throw new ArgumentException("Skill tier must be 'General', 'Technician', or 'Engineer'."),
        };

    private static PassengerTransferView ToPassengerTransferView(PassengerTransferOrder t) =>
        new(t.TransferId, t.OwnerId, t.SystemId, t.OriginBodyId, t.OriginFacilityId,
            t.DestinationBodyId, t.DestinationFacilityId, t.SkillTier.ToString(), t.Count,
            t.DepartedAtTicks, t.ArrivesAtTicks, t.State.ToString(), t.StatusMessage);
}
