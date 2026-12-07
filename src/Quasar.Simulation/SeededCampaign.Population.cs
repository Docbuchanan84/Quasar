using System.Collections.Immutable;

namespace Quasar.Simulation;

public sealed partial class SeededCampaign
{
    public const string EventPassengerTransferArrived = "economy-passenger-transfer-arrived";
    public const string EventPassengerTransferBlocked = "economy-passenger-transfer-blocked";

    private sealed record CachedBodyWorkforce(
        long StructureVersion,
        Dictionary<string, SettlementSupportStatus> Settlements,
        Dictionary<string, ImmutableDictionary<string, double>> ConsumptionByFacility,
        ImmutableDictionary<string, FacilityWorkforceAllocation> Allocations,
        List<(string FacilityId, bool HadWater, bool HadOxygen, bool HadConsumables)> LifeSupportChecks);

    private readonly Dictionary<string, PopulationCohort> populationCohorts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PassengerTransferOrder> passengerTransfers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HabitatEnvironmentMode> bodyHabitatModeCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> bodyRadiusKmCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CachedBodyWorkforce> bodyWorkforceCache = new(StringComparer.Ordinal);
    private long workforceStructureVersion;
    private long nextPopulationSeq = 1;

    private void InvalidateWorkforceCacheLocked()
    {
        workforceStructureVersion++;
    }

    private void ClearPopulationStateLocked()
    {
        populationCohorts.Clear();
        passengerTransfers.Clear();
        bodyWorkforceCache.Clear();
        workforceStructureVersion++;
        nextPopulationSeq = 1;
    }

    private void RestorePopulationLocked(
        ImmutableArray<PopulationCohort> restoredCohorts,
        ImmutableArray<PassengerTransferOrder> restoredTransfers)
    {
        ClearPopulationStateLocked();

        if (!restoredCohorts.IsDefaultOrEmpty)
        {
            foreach (var cohort in restoredCohorts)
            {
                if (cohort is null || string.IsNullOrWhiteSpace(cohort.CohortId) || cohort.Count < 0 || !Enum.IsDefined(cohort.SkillTier))
                    throw new InvalidDataException("Invalid population cohort in seeded checkpoint.");
                if (cohort.Count > 0)
                {
                    populationCohorts[cohort.CohortId] = cohort;
                    nextPopulationSeq++;
                }
            }
        }

        if (!restoredTransfers.IsDefaultOrEmpty)
        {
            foreach (var tr in restoredTransfers)
            {
                if (tr is null || string.IsNullOrWhiteSpace(tr.TransferId) || tr.Count <= 0
                    || !Enum.IsDefined(tr.SkillTier) || !Enum.IsDefined(tr.State))
                    throw new InvalidDataException("Invalid passenger transfer order in seeded checkpoint.");
                passengerTransfers[tr.TransferId] = tr;
                nextPopulationSeq++;
            }
        }
    }

    private (ImmutableArray<PopulationCohort> Cohorts, ImmutableArray<PassengerTransferOrder> Transfers) ExportPopulationLocked()
    {
        var cohorts = populationCohorts.Count == 0
            ? default
            : ImmutableArray.CreateRange(populationCohorts.Values
                .Where(c => c.Count > 0)
                .OrderBy(c => c.SystemId, StringComparer.Ordinal)
                .ThenBy(c => c.BodyId, StringComparer.Ordinal)
                .ThenBy(c => c.SettlementFacilityId, StringComparer.Ordinal)
                .ThenBy(c => c.CohortId, StringComparer.Ordinal));
        var transfers = passengerTransfers.Count == 0
            ? default
            : ImmutableArray.CreateRange(passengerTransfers.Values
                .OrderBy(t => t.SystemId, StringComparer.Ordinal)
                .ThenBy(t => t.TransferId, StringComparer.Ordinal));
        return (cohorts, transfers);
    }

    private void ScheduleAllPopulationBoundariesLocked()
    {
        foreach (var tr in passengerTransfers.Values)
            SchedulePassengerTransferLocked(tr);
    }

    private void SchedulePassengerTransferLocked(PassengerTransferOrder tr)
    {
        long? nextTick = tr.State switch
        {
            PassengerTransferState.InTransit => tr.ArrivesAtTicks,
            PassengerTransferState.Blocked => checked(Math.Max(simulation.AtTicks, tr.ArrivesAtTicks) + RepeatRetryPollTicks),
            _ => null,
        };
        ScheduleBoundaryLocked(ScheduledBoundaryDomain.PassengerTransfer, tr.TransferId, nextTick);
    }

    private HabitatEnvironmentMode ResolveHabitatEnvironmentModeLocked(EconomicFacility facility, PlanetarySurveyPacks? surveyPacks = null)
    {
        if (facility.EnvironmentKind != FacilityEnvironmentKind.Surface)
            return HabitatEnvironmentMode.PressurizedClosedLoop;

        var key = BodyScopeKey(facility.SystemId, facility.BodyId);
        if (bodyHabitatModeCache.TryGetValue(key, out var cached))
            return cached;

        // Inspect surface atmosphere once per populated body and cache.
        var summary = ResolveSummary(SystemId.Parse(facility.SystemId));
        var world = InspectBodyGeography(summary, facility.BodyId, surveyPacks);
        GeodeticPosition samplePos = planetaryEntities.TryGetValue(facility.FacilityId, out var ent)
            ? ent.Location
            : new GeodeticPosition(0, 0, 0);
        var mode = WorkforceAllocator.DetermineEnvironmentMode(facility.EnvironmentKind, world, samplePos);
        bodyHabitatModeCache[key] = mode;
        return mode;
    }

    /// <summary>Evaluates all populated settlements and non-double-booked workforce allocations for one body.</summary>
    private (
        Dictionary<string, SettlementSupportStatus> Settlements,
        Dictionary<string, ImmutableDictionary<string, double>> ConsumptionByFacility,
        ImmutableDictionary<string, FacilityWorkforceAllocation> Allocations)
        EvaluateBodyWorkforceLocked(string systemId, string bodyId, PlanetarySurveyPacks? surveyPacks = null, bool bypassCache = false)
    {
        var bodyKey = BodyScopeKey(systemId, bodyId);
        if (!bypassCache && bodyWorkforceCache.TryGetValue(bodyKey, out var cached)
            && cached.StructureVersion == workforceStructureVersion)
        {
            var lifeSupportUnchanged = true;
            foreach (var (facId, hadW, hadO, hadC) in cached.LifeSupportChecks)
            {
                if (!economicFacilities.TryGetValue(facId, out var f))
                {
                    lifeSupportUnchanged = false;
                    break;
                }
                if ((f.Inventory.AvailableKg(EconomyMaterials.Water) > 1e-6) != hadW
                    || (f.Inventory.AvailableKg(EconomyMaterials.Oxygen) > 1e-6) != hadO
                    || (f.Inventory.AvailableKg(EconomyMaterials.LifeSupportConsumables) > 1e-6) != hadC)
                {
                    lifeSupportUnchanged = false;
                    break;
                }
            }
            if (lifeSupportUnchanged)
                return (cached.Settlements, cached.ConsumptionByFacility, cached.Allocations);
        }

        var bodyFacs = economicFacilities.Values
            .Where(f => string.Equals(f.SystemId, systemId, StringComparison.Ordinal)
                && string.Equals(f.BodyId, bodyId, StringComparison.Ordinal))
            .ToList();

        var settlements = new Dictionary<string, SettlementSupportStatus>(StringComparer.Ordinal);
        var consumption = new Dictionary<string, ImmutableDictionary<string, double>>(StringComparer.Ordinal);

        if (bodyFacs.Count == 0)
            return (settlements, consumption, ImmutableDictionary<string, FacilityWorkforceAllocation>.Empty);

        // Quick O(1) check: if no cohorts exist anywhere in the campaign, skip grouping overhead!
        var anyOnBody = false;
        Dictionary<string, List<PopulationCohort>>? cohortsByFac = null;
        if (populationCohorts.Count > 0)
        {
            foreach (var c in populationCohorts.Values)
            {
                if (c.Count <= 0) continue;
                if (!string.Equals(c.SystemId, systemId, StringComparison.Ordinal)
                    || !string.Equals(c.BodyId, bodyId, StringComparison.Ordinal))
                    continue;
                anyOnBody = true;
                cohortsByFac ??= new Dictionary<string, List<PopulationCohort>>(StringComparer.Ordinal);
                if (!cohortsByFac.TryGetValue(c.SettlementFacilityId, out var list))
                    cohortsByFac[c.SettlementFacilityId] = list = [];
                list.Add(c);
            }
        }

        if (!anyOnBody)
        {
            var fallback = WorkforceAllocator.AllocateForBody(bodyFacs, settlements, static (_, _) => true);
            bodyWorkforceCache[bodyKey] = new(workforceStructureVersion, settlements, consumption, fallback, []);
            return (settlements, consumption, fallback);
        }

        // Resolve body radius once per populated body and cache.
        double bodyRadiusKm = 1_737.4;
        if (bodyFacs[0].EnvironmentKind == FacilityEnvironmentKind.Surface)
        {
            if (!bodyRadiusKmCache.TryGetValue(bodyKey, out bodyRadiusKm))
            {
                bodyRadiusKm = 1_737.4;
                var cat = InspectSystem(ResolveSummary(SystemId.Parse(systemId)));
                if (cat.Definition.Catalogue.Bodies.TryGetValue(bodyId, out var b))
                    bodyRadiusKm = Math.Max(1.0, b.RadiusKm);
                bodyRadiusKmCache[bodyKey] = bodyRadiusKm;
            }
        }

        var checks = new List<(string FacilityId, bool HadWater, bool HadOxygen, bool HadConsumables)>();
        foreach (var fac in bodyFacs)
        {
            var list = cohortsByFac is not null && cohortsByFac.TryGetValue(fac.FacilityId, out var found)
                ? (IReadOnlyList<PopulationCohort>)found
                : [];
            var envMode = ResolveHabitatEnvironmentModeLocked(fac, surveyPacks);
            var (status, rates) = WorkforceAllocator.EvaluateSettlement(fac, list, envMode);
            settlements[fac.FacilityId] = status;
            if (!rates.IsEmpty)
            {
                consumption[fac.FacilityId] = rates;
                checks.Add((
                    fac.FacilityId,
                    fac.Inventory.AvailableKg(EconomyMaterials.Water) > 1e-6,
                    fac.Inventory.AvailableKg(EconomyMaterials.Oxygen) > 1e-6,
                    fac.Inventory.AvailableKg(EconomyMaterials.LifeSupportConsumables) > 1e-6));
            }
        }

        bool CanCommute(string habId, string targetId)
        {
            if (string.Equals(habId, targetId, StringComparison.Ordinal))
                return true;
            if (GetRoadSpeedMultiplierLocked(habId, targetId) > 1.0)
                return true;
            if (!planetaryEntities.TryGetValue(habId, out var hEnt) || !planetaryEntities.TryGetValue(targetId, out var tEnt))
                return true; // Co-located orbital station modules share full commute access.
            return PlanetaryGeodesics.GreatCircleDistanceKm(hEnt.Location, tEnt.Location, bodyRadiusKm) <= WorkforceAllocator.CommuteRadiusKm;
        }

        var allocations = WorkforceAllocator.AllocateForBody(bodyFacs, settlements, CanCommute);
        bodyWorkforceCache[bodyKey] = new(workforceStructureVersion, settlements, consumption, allocations, checks);
        return (settlements, consumption, allocations);
    }

    private (
        double PowerBonusKw,
        double? AllocatedWorkforce,
        ImmutableDictionary<string, double>? ExternalConsumption,
        ProductionBottleneck ExternalFlag) GetFacilityFlowInputsLocked(EconomicFacility facility)
    {
        var powerBonus = ComputeExternalPowerGridBonusKwLocked(facility.FacilityId);
        if (populationCohorts.Count == 0)
            return (powerBonus, null, null, ProductionBottleneck.None);

        var (settlements, consumption, allocations) = EvaluateBodyWorkforceLocked(facility.SystemId, facility.BodyId);
        double? laborOverride = null;
        if (allocations.TryGetValue(facility.FacilityId, out var alloc) && alloc.UsesPopulationCohorts)
            laborOverride = alloc.LaborAllocated;

        consumption.TryGetValue(facility.FacilityId, out var extRates);
        var extFlag = settlements.TryGetValue(facility.FacilityId, out var status)
            ? status.BottleneckFlag
            : ProductionBottleneck.None;
        return (powerBonus, laborOverride, extRates, extFlag);
    }

    /// <summary>Reschedules all economic facilities on a body after cohort, habitat, or priority changes.</summary>
    private void RescheduleBodyFacilitiesLocked(string systemId, string bodyId)
    {
        InvalidateWorkforceCacheLocked();
        var bodyFacIds = economicFacilities.Values
            .Where(f => string.Equals(f.SystemId, systemId, StringComparison.Ordinal)
                && string.Equals(f.BodyId, bodyId, StringComparison.Ordinal))
            .Select(f => f.FacilityId)
            .ToList();
        foreach (var facId in bodyFacIds)
        {
            var flushed = FlushFacilityLocked(facId);
            ScheduleFacilityLocked(flushed);
        }
    }

    /// <summary>Adds a population cohort to a settlement/habitat facility, enforcing operational bed capacity by default.</summary>
    public PopulationCohort AddPopulationCohort(
        string observerId,
        SystemSummary summary,
        string localBodyId,
        string settlementFacilityId,
        WorkforceSkillTier skillTier,
        int count,
        bool enforceBedCapacity = true,
        string? notes = null)
    {
        if (count <= 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Cohort headcount must be positive.");

        lock (gate)
        {
            var fac = FlushFacilityLocked(settlementFacilityId);
            if (!string.Equals(fac.SystemId, summary.Id.Value, StringComparison.Ordinal)
                || !string.Equals(fac.BodyId, localBodyId, StringComparison.Ordinal))
                throw new KeyNotFoundException($"Settlement facility '{settlementFacilityId}' was not found on '{localBodyId}'.");

            var (beds, _) = WorkforceAllocator.ComputeSettlementCapacities(fac);
            var existingPop = populationCohorts.Values
                .Where(c => string.Equals(c.SettlementFacilityId, settlementFacilityId, StringComparison.Ordinal))
                .Sum(c => c.Count);

            if (enforceBedCapacity && existingPop + count > beds)
                throw new InvalidOperationException(
                    $"Insufficient housing at '{fac.Name}': {existingPop} residents + {count} incoming exceeds {beds} operational beds.");

            // Merge into existing cohort with same (facility, owner, skillTier) to keep cohort count compact and O(1)!
            var existing = populationCohorts.Values.FirstOrDefault(c =>
                string.Equals(c.SettlementFacilityId, settlementFacilityId, StringComparison.Ordinal)
                && string.Equals(c.OwnerId, observerId, StringComparison.Ordinal)
                && c.SkillTier == skillTier);

            PopulationCohort result;
            if (existing is not null)
            {
                result = existing with { Count = existing.Count + count, Notes = notes ?? existing.Notes };
                populationCohorts[existing.CohortId] = result;
            }
            else
            {
                var cohortId = FormattableString.Invariant($"cohort-{nextPopulationSeq++:000000}");
                result = new PopulationCohort(cohortId, observerId, summary.Id.Value, localBodyId,
                    settlementFacilityId, count, skillTier, simulation.AtTicks, notes);
                populationCohorts[cohortId] = result;
            }

            RescheduleBodyFacilitiesLocked(summary.Id.Value, localBodyId);
            return result;
        }
    }

    /// <summary>Updates a facility's workforce priority (1 = highest, 10 = lowest) and immediately recalculates body workforce allocation.</summary>
    public EconomicFacility SetFacilityWorkforcePriority(string facilityId, int priority)
    {
        if (priority is < 1 or > 10)
            throw new ArgumentOutOfRangeException(nameof(priority), "Workforce priority must be between 1 (highest) and 10 (lowest).");

        lock (gate)
        {
            var fac = FlushFacilityLocked(facilityId);
            var updated = fac with { WorkforcePriority = priority };
            economicFacilities[facilityId] = updated;
            RescheduleBodyFacilitiesLocked(updated.SystemId, updated.BodyId);
            return updated;
        }
    }

    /// <summary>
    /// Embarks a population cohort group for conserved physical transit to another habitat facility
    /// (same body, surface-to-orbit, or inter-body), deducting residents immediately and checking destination bed capacity on arrival.
    /// </summary>
    public PassengerTransferOrder RelocatePopulationCohort(
        string observerId,
        SystemSummary summary,
        string originBodyId,
        string originFacilityId,
        string destinationBodyId,
        string destinationFacilityId,
        WorkforceSkillTier skillTier,
        int count)
    {
        if (count <= 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Passenger transfer count must be positive.");
        if (string.Equals(originFacilityId, destinationFacilityId, StringComparison.Ordinal))
            throw new ArgumentException("Origin and destination settlements must be distinct.");

        lock (gate)
        {
            if (!economicFacilities.ContainsKey(originFacilityId))
                throw new KeyNotFoundException($"Origin settlement '{originFacilityId}' was not found.");
            if (!economicFacilities.ContainsKey(destinationFacilityId))
                throw new KeyNotFoundException($"Destination settlement '{destinationFacilityId}' was not found.");

            var originFac = FlushFacilityLocked(originFacilityId);
            var destFac = FlushFacilityLocked(destinationFacilityId);

            // Deduct exact count from matching origin cohorts (conserved headcount!).
            var matching = populationCohorts.Values
                .Where(c => string.Equals(c.SettlementFacilityId, originFacilityId, StringComparison.Ordinal)
                    && c.SkillTier == skillTier
                    && c.Count > 0)
                .OrderBy(c => c.CohortId, StringComparer.Ordinal)
                .ToList();
            var available = matching.Sum(c => c.Count);
            if (available < count)
                throw new InvalidOperationException(
                    $"Origin '{originFac.Name}' has only {available} {skillTier} residents available (requested {count}).");

            var remToEmbark = count;
            foreach (var c in matching)
            {
                if (remToEmbark <= 0) break;
                var take = Math.Min(remToEmbark, c.Count);
                var left = c.Count - take;
                if (left == 0)
                    populationCohorts.Remove(c.CohortId);
                else
                    populationCohorts[c.CohortId] = c with { Count = left };
                remToEmbark -= take;
            }

            // Realistic transit time: 2h intra-body, 12h cislunar/surface-to-orbit, 48h inter-body.
            var sameBody = string.Equals(originBodyId, destinationBodyId, StringComparison.Ordinal);
            var durationHours = sameBody
                ? 2.0
                : (originFac.EnvironmentKind == FacilityEnvironmentKind.Orbital || destFac.EnvironmentKind == FacilityEnvironmentKind.Orbital ? 12.0 : 36.0);

            var now = simulation.AtTicks;
            var arrivesAt = checked(now + (long)(durationHours * TimeSpan.TicksPerHour));
            var transferId = FormattableString.Invariant($"pax-{nextPopulationSeq++:000000}");
            var order = new PassengerTransferOrder(
                transferId,
                observerId,
                summary.Id.Value,
                originBodyId,
                originFacilityId,
                destinationBodyId,
                destinationFacilityId,
                skillTier,
                count,
                now,
                arrivesAt,
                PassengerTransferState.InTransit,
                $"Relocating {count} {skillTier} crew from '{originFac.Name}' to '{destFac.Name}' ({durationHours:F0} h transit).");

            passengerTransfers[transferId] = order;
            SchedulePassengerTransferLocked(order);
            RescheduleBodyFacilitiesLocked(originFac.SystemId, originFac.BodyId);
            return order;
        }
    }

    private void AdvanceDuePassengerTransfers(HashSet<string> transferIds, long atTicks, List<TerrestrialEventSpec> pendingEvents)
    {
        lock (gate)
        {
            var ordered = transferIds
                .Where(id => passengerTransfers.ContainsKey(id))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();

            foreach (var id in ordered)
            {
                var tr = passengerTransfers[id];
                if (tr.State is PassengerTransferState.Arrived or PassengerTransferState.Cancelled)
                    continue;
                if (tr.State == PassengerTransferState.InTransit && atTicks < tr.ArrivesAtTicks)
                {
                    SchedulePassengerTransferLocked(tr);
                    continue;
                }

                if (!economicFacilities.TryGetValue(tr.DestinationFacilityId, out _))
                {
                    var blocked = tr with
                    {
                        State = PassengerTransferState.Blocked,
                        StatusMessage = "Destination settlement no longer exists; passengers safely held aboard transport.",
                    };
                    passengerTransfers[id] = blocked;
                    ScheduleBoundaryLocked(ScheduledBoundaryDomain.PassengerTransfer, id, null);
                    continue;
                }

                var destFac = FlushFacilityLocked(tr.DestinationFacilityId);
                var (beds, _) = WorkforceAllocator.ComputeSettlementCapacities(destFac);
                var currentPop = populationCohorts.Values
                    .Where(c => string.Equals(c.SettlementFacilityId, tr.DestinationFacilityId, StringComparison.Ordinal))
                    .Sum(c => c.Count);

                if (currentPop + tr.Count > beds)
                {
                    var blocked = tr with
                    {
                        State = PassengerTransferState.Blocked,
                        ArrivesAtTicks = atTicks,
                        StatusMessage = $"Destination '{destFac.Name}' lacks housing beds ({currentPop}/{beds} occupied; need {tr.Count} beds).",
                    };
                    passengerTransfers[id] = blocked;
                    SchedulePassengerTransferLocked(blocked);
                    pendingEvents.Add(new(tr.SystemId, tr.DestinationBodyId, id, atTicks, EventPassengerTransferBlocked,
                        blocked.StatusMessage!, ShouldInterrupt: false));
                    continue;
                }

                // Disembark conserved cohort cleanly into destination settlement!
                var existing = populationCohorts.Values.FirstOrDefault(c =>
                    string.Equals(c.SettlementFacilityId, tr.DestinationFacilityId, StringComparison.Ordinal)
                    && string.Equals(c.OwnerId, tr.OwnerId, StringComparison.Ordinal)
                    && c.SkillTier == tr.SkillTier);
                if (existing is not null)
                {
                    populationCohorts[existing.CohortId] = existing with { Count = existing.Count + tr.Count };
                }
                else
                {
                    var cohortId = FormattableString.Invariant($"cohort-{nextPopulationSeq++:000000}");
                    populationCohorts[cohortId] = new PopulationCohort(cohortId, tr.OwnerId, tr.SystemId,
                        tr.DestinationBodyId, tr.DestinationFacilityId, tr.Count, tr.SkillTier, atTicks);
                }

                var arrived = tr with
                {
                    State = PassengerTransferState.Arrived,
                    StatusMessage = $"Disembarked {tr.Count} {tr.SkillTier} crew at '{destFac.Name}'.",
                };
                passengerTransfers[id] = arrived;
                SchedulePassengerTransferLocked(arrived);
                RescheduleBodyFacilitiesLocked(destFac.SystemId, destFac.BodyId);
                pendingEvents.Add(new(tr.SystemId, tr.DestinationBodyId, id, atTicks, EventPassengerTransferArrived,
                    arrived.StatusMessage!, ShouldInterrupt: false));
            }
        }
    }

    public (
        ImmutableArray<PopulationCohort> Cohorts,
        ImmutableArray<SettlementSupportStatus> Settlements,
        ImmutableArray<FacilityWorkforceAllocation> Allocations,
        ImmutableArray<PassengerTransferOrder> PassengerTransfers) GetBodyPopulationState(
        SystemId systemId,
        string localBodyId,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        lock (gate)
        {
            // Project facilities up to current clock so days-of-supply and life-support status are live!
            var bodyFacIds = economicFacilities.Values
                .Where(f => string.Equals(f.SystemId, systemId.Value, StringComparison.Ordinal)
                    && string.Equals(f.BodyId, localBodyId, StringComparison.Ordinal))
                .Select(f => f.FacilityId)
                .ToList();
            foreach (var fid in bodyFacIds)
                FlushFacilityLocked(fid);

            var (settlements, _, allocations) = EvaluateBodyWorkforceLocked(systemId.Value, localBodyId, surveyPacks, bypassCache: true);
            var cohorts = populationCohorts.Values
                .Where(c => string.Equals(c.SystemId, systemId.Value, StringComparison.Ordinal)
                    && string.Equals(c.BodyId, localBodyId, StringComparison.Ordinal)
                    && c.Count > 0)
                .OrderBy(c => c.SettlementFacilityId, StringComparer.Ordinal)
                .ThenBy(c => c.SkillTier)
                .ToImmutableArray();
            var transfers = passengerTransfers.Values
                .Where(t => string.Equals(t.SystemId, systemId.Value, StringComparison.Ordinal)
                    && (string.Equals(t.OriginBodyId, localBodyId, StringComparison.Ordinal)
                        || string.Equals(t.DestinationBodyId, localBodyId, StringComparison.Ordinal)))
                .OrderBy(t => t.TransferId, StringComparer.Ordinal)
                .ToImmutableArray();

            return (
                cohorts,
                [.. settlements.Values.OrderBy(s => s.FacilityName, StringComparer.Ordinal)],
                [.. allocations.Values.OrderBy(a => a.Priority).ThenBy(a => a.FacilityName, StringComparer.Ordinal)],
                transfers);
        }
    }
}
