using System.Collections.Immutable;

namespace Quasar.Simulation;

/// <summary>Top-level empire-wide industrial, logistics, population, and research KPIs.</summary>
public sealed record EmpireEconomySummary(
    int TotalSystems,
    int TotalBodies,
    int TotalFacilities,
    int TotalExtractionSites,
    int TotalPopulation,
    double TotalPowerGeneratedKw,
    double TotalPowerDemandedKw,
    int ActiveTransportOrders,
    int ActiveCorridors,
    int ActiveSpaceportTransfers,
    int ActiveResearchOrders,
    int BottleneckCount,
    int UnlockedTechCount,
    int TotalTechCount);

/// <summary>Aggregated commodity stockpile, net daily rate, and supply horizon across visible sites.</summary>
public sealed record CommodityBalanceEntry(
    string CommodityId,
    string CommodityName,
    string Phase,
    double TotalStoredKg,
    double NetRateKgPerDay,
    double? DaysOfSupply,
    string Status);

/// <summary>Per-facility diagnostic row nested under a populated <see cref="BodyEconomyEntry"/>.</summary>
public sealed record FacilitySummaryRow(
    string FacilityId,
    string Name,
    string EnvironmentKind,
    string OperationalState,
    double ThroughputFactor,
    double PowerGeneratedKw,
    double PowerDemandedKw,
    double LaborAvailable,
    double LaborUsed,
    int Population,
    string PrimaryBottleneck);

/// <summary>Populated body or orbital station rollup with per-facility drill-down rows.</summary>
public sealed record BodyEconomyEntry(
    string SystemId,
    string BodyId,
    bool IsOrbital,
    int FacilityCount,
    int ExtractionSiteCount,
    int Population,
    double PowerGeneratedKw,
    double PowerDemandedKw,
    int BottleneckCount,
    string PrimaryBottleneck,
    ImmutableArray<FacilitySummaryRow> Facilities);

/// <summary>Actionable shortage, power, workforce, or logistics alert with direct jump target coordinates.</summary>
public sealed record EconomyAlert(
    string Severity,
    string SystemId,
    string BodyId,
    bool IsOrbital,
    string? FacilityId,
    string FacilityName,
    string Category,
    string Message);

/// <summary>Complete sparse multi-scale economy management snapshot for one observer scope.</summary>
public sealed record EconomyOverviewSnapshot(
    long AtTicks,
    EmpireEconomySummary Empire,
    ImmutableArray<CommodityBalanceEntry> Commodities,
    ImmutableArray<BodyEconomyEntry> Bodies,
    ImmutableArray<EconomyAlert> Alerts);

public sealed partial class SeededCampaign
{
    /// <summary>
    /// Computes an observer-scoped empire/body/commodity/alert management summary strictly from
    /// populated in-memory economic structures. Never activates dormant systems or loads dormant catalogues.
    /// </summary>
    public EconomyOverviewSnapshot GetEconomyOverview(string observerId, bool isOmniscient)
    {
        if (string.IsNullOrWhiteSpace(observerId))
            observerId = "civ-sol";

        long now;
        var systemsSeen = new HashSet<string>(StringComparer.Ordinal);
        var facilitiesByBody = new Dictionary<(string SystemId, string BodyId), List<EconomicFacility>>();
        var extractorsByBody = new Dictionary<(string SystemId, string BodyId), List<ExtractionSiteRecord>>();
        var popByFacility = new Dictionary<string, int>(StringComparer.Ordinal);
        var popByBody = new Dictionary<(string SystemId, string BodyId), int>();

        var storedByCommodity = new Dictionary<string, double>(StringComparer.Ordinal);
        var netRateKgPerDay = new Dictionary<string, double>(StringComparer.Ordinal);
        var alertBuilder = ImmutableArray.CreateBuilder<EconomyAlert>();

        var activeTransportOrders = 0;
        var activeCorridors = 0;
        var activeSpaceportTransfers = 0;
        var activeResearchOrders = 0;
        var unlockedTechCount = TechnologyCatalog.StarterTechIds.Length;
        var totalFacilities = 0;
        var totalExtractors = 0;
        var totalPopulation = 0;
        var totalPowerGenKw = 0.0;
        var totalPowerDemKw = 0.0;
        var bottleneckCount = 0;

        var bodySummaries = ImmutableArray.CreateBuilder<BodyEconomyEntry>();

        lock (gate)
        {
            now = simulation.AtTicks;

            // 1. Collect visible economic facilities grouped by (SystemId, BodyId).
            foreach (var fac in economicFacilities.Values)
            {
                if (!isOmniscient && !string.Equals(fac.OwnerId, observerId, StringComparison.Ordinal))
                    continue;
                totalFacilities++;
                systemsSeen.Add(fac.SystemId);
                var key = (fac.SystemId, fac.BodyId);
                if (!facilitiesByBody.TryGetValue(key, out var list))
                    facilitiesByBody[key] = list = [];
                list.Add(fac);
            }

            // 2. Collect visible extraction sites.
            foreach (var site in extractionSites.Values)
            {
                if (!isOmniscient && !string.Equals(site.OwnerId, observerId, StringComparison.Ordinal))
                    continue;
                totalExtractors++;
                systemsSeen.Add(site.SystemId);
                var key = (site.SystemId, site.BodyId);
                if (!extractorsByBody.TryGetValue(key, out var list))
                    extractorsByBody[key] = list = [];
                list.Add(site);

                if (site.StoredOutputKg > 1e-9)
                    AddDelta(storedByCommodity, site.Config.CommodityId, site.StoredOutputKg);
                if (site.Config.Enabled && site.Bottleneck == ExtractionBottleneck.None && site.EffectiveRateKgPerHour > 1e-9)
                    AddDelta(netRateKgPerDay, site.Config.CommodityId, site.EffectiveRateKgPerHour * 24.0);

                if (site.Config.Enabled && site.Bottleneck != ExtractionBottleneck.None)
                {
                    bottleneckCount++;
                    var severity = site.Bottleneck == ExtractionBottleneck.DepositDepleted ? "Critical" : "Warning";
                    alertBuilder.Add(new(
                        severity,
                        site.SystemId,
                        site.BodyId,
                        IsOrbital: false,
                        site.EntityId,
                        site.EntityId,
                        "Extractor",
                        site.StatusMessage ?? $"Extractor {site.EntityId} bottleneck: {site.Bottleneck}."));
                }
            }

            // 3. Collect visible population headcounts.
            foreach (var cohort in populationCohorts.Values)
            {
                if (cohort.Count <= 0) continue;
                if (!isOmniscient && !string.Equals(cohort.OwnerId, observerId, StringComparison.Ordinal))
                    continue;
                totalPopulation += cohort.Count;
                systemsSeen.Add(cohort.SystemId);
                popByFacility[cohort.SettlementFacilityId] =
                    (popByFacility.TryGetValue(cohort.SettlementFacilityId, out var curFac) ? curFac : 0) + cohort.Count;
                var bKey = (cohort.SystemId, cohort.BodyId);
                popByBody[bKey] = (popByBody.TryGetValue(bKey, out var curBody) ? curBody : 0) + cohort.Count;
            }

            // 4. Count active logistics & surface alerts for blocked logistics.
            foreach (var order in transportOrders.Values)
            {
                if (!isOmniscient && !string.Equals(order.OwnerId, observerId, StringComparison.Ordinal))
                    continue;
                if (order.State is TransportOrderState.Delivered or TransportOrderState.Cancelled)
                    continue;
                activeTransportOrders++;
                if (order.State == TransportOrderState.Blocked)
                {
                    bottleneckCount++;
                    alertBuilder.Add(new(
                        "Warning",
                        order.SystemId,
                        order.BodyId,
                        IsOrbital: false,
                        order.OriginFacilityId,
                        order.OrderId,
                        "LogisticsBlocked",
                        order.StatusMessage ?? $"Transport order {order.OrderId} ({order.CommodityId}) is blocked."));
                }
            }

            foreach (var corr in corridorServices.Values)
            {
                if (!isOmniscient && !string.Equals(corr.OwnerId, observerId, StringComparison.Ordinal))
                    continue;
                if (corr.Active)
                    activeCorridors++;
            }

            foreach (var sto in surfaceToOrbitTransfers.Values)
            {
                if (!isOmniscient && !string.Equals(sto.OwnerId, observerId, StringComparison.Ordinal))
                    continue;
                if (sto.State is SurfaceToOrbitTransferState.Delivered or SurfaceToOrbitTransferState.Cancelled)
                    continue;
                activeSpaceportTransfers++;
                if (sto.State == SurfaceToOrbitTransferState.Blocked)
                {
                    var destBodyId = sto.IsAscent ? sto.OrbitalBodyId : sto.SurfaceBodyId;
                    var destFacilityId = sto.IsAscent ? sto.OrbitalFacilityId : sto.SurfaceFacilityId;
                    bottleneckCount++;
                    alertBuilder.Add(new(
                        "Warning",
                        sto.SystemId,
                        destBodyId,
                        IsOrbital: sto.IsAscent || destBodyId.StartsWith("station-", StringComparison.Ordinal),
                        destFacilityId,
                        sto.TransferId,
                        "LogisticsBlocked",
                        sto.StatusMessage ?? $"Spaceport transfer {sto.TransferId} is blocked."));
                }
            }

            foreach (var res in researchOrders.Values)
            {
                if (!isOmniscient && !string.Equals(res.ObserverId, observerId, StringComparison.Ordinal))
                    continue;
                if (!res.Completed)
                    activeResearchOrders++;
            }

            if (unlockedTechnologiesByObserver.TryGetValue(observerId, out var unlocked))
                unlockedTechCount = unlocked.Count;

            // 5. Evaluate each populated body ONCE for workforce/power, then sample each facility analytically.
            var allBodies = new SortedSet<(string SystemId, string BodyId)>(
                Comparer<(string SystemId, string BodyId)>.Create((a, b) =>
                {
                    var cmp = string.CompareOrdinal(a.SystemId, b.SystemId);
                    return cmp != 0 ? cmp : string.CompareOrdinal(a.BodyId, b.BodyId);
                }));
            foreach (var key in facilitiesByBody.Keys) allBodies.Add(key);
            foreach (var key in extractorsByBody.Keys) allBodies.Add(key);

            foreach (var bodyKey in allBodies)
            {
                facilitiesByBody.TryGetValue(bodyKey, out var bodyFacs);
                extractorsByBody.TryGetValue(bodyKey, out var bodyExts);

                Dictionary<string, SettlementSupportStatus>? settlements = null;
                Dictionary<string, ImmutableDictionary<string, double>>? extConsMap = null;
                ImmutableDictionary<string, FacilityWorkforceAllocation> allocations = ImmutableDictionary<string, FacilityWorkforceAllocation>.Empty;

                if (bodyFacs is { Count: > 0 } && populationCohorts.Count > 0)
                    (settlements, extConsMap, allocations) = EvaluateBodyWorkforceLocked(bodyKey.SystemId, bodyKey.BodyId);

                var facRows = ImmutableArray.CreateBuilder<FacilitySummaryRow>(bodyFacs?.Count ?? 0);
                var bodyPowerGen = 0.0;
                var bodyPowerDem = 0.0;
                var bodyBottlenecks = 0;
                var bodyPrimary = ProductionBottleneck.None;
                var isOrbital = bodyKey.BodyId.StartsWith("station-", StringComparison.Ordinal);

                if (bodyFacs is not null)
                {
                    bodyFacs.Sort((a, b) => string.CompareOrdinal(a.FacilityId, b.FacilityId));
                    foreach (var fac in bodyFacs)
                    {
                        if (fac.EnvironmentKind == FacilityEnvironmentKind.Orbital)
                            isOrbital = true;

                        var powerBonus = ComputeExternalPowerGridBonusKwLocked(fac.FacilityId);
                        double? laborOverride = null;
                        if (allocations.TryGetValue(fac.FacilityId, out var alloc) && alloc.UsesPopulationCohorts)
                            laborOverride = alloc.LaborAllocated;

                        ImmutableDictionary<string, double>? extCons = null;
                        extConsMap?.TryGetValue(fac.FacilityId, out extCons);
                        var extFlag = settlements is not null && settlements.TryGetValue(fac.FacilityId, out var st)
                            ? st.BottleneckFlag
                            : ProductionBottleneck.None;

                        var sampled = EconomicSimulationEngine.SampleAt(fac, now, powerBonus, laborOverride, extCons, extFlag);
                        var flow = sampled.Flow;

                        bodyPowerGen += flow.PowerGeneratedKw;
                        bodyPowerDem += flow.PowerDemandedKw;
                        totalPowerGenKw += flow.PowerGeneratedKw;
                        totalPowerDemKw += flow.PowerDemandedKw;

                        foreach (var stock in sampled.ProjectedFacility.Inventory.Stocks)
                        {
                            if (stock.StoredKg > 1e-9)
                                AddDelta(storedByCommodity, stock.CommodityId, stock.StoredKg);
                        }

                        foreach (var (cid, ratePerSec) in flow.NetCommodityRatesKgPerSec)
                        {
                            if (Math.Abs(ratePerSec) > 1e-12)
                                AddDelta(netRateKgPerDay, cid, ratePerSec * 86_400.0);
                        }

                        var facPop = popByFacility.TryGetValue(fac.FacilityId, out var fp) ? fp : 0;
                        facRows.Add(new(
                            fac.FacilityId,
                            fac.Name,
                            fac.EnvironmentKind.ToString(),
                            fac.OperationalState.ToString(),
                            Math.Round(flow.OverallThroughputFactor, 4),
                            Math.Round(flow.PowerGeneratedKw, 2),
                            Math.Round(flow.PowerDemandedKw, 2),
                            Math.Round(flow.LaborAvailable, 2),
                            Math.Round(flow.LaborUsed, 2),
                            facPop,
                            flow.PrimaryBottleneck.ToString()));

                        if (IsActionableBottleneck(flow.PrimaryBottleneck))
                        {
                            bodyBottlenecks++;
                            bottleneckCount++;
                            if (BottleneckSeverityRank(flow.PrimaryBottleneck) > BottleneckSeverityRank(bodyPrimary))
                                bodyPrimary = flow.PrimaryBottleneck;

                            var (severity, category, message) = DescribeFacilityAlert(fac, flow);
                            alertBuilder.Add(new(
                                severity,
                                fac.SystemId,
                                fac.BodyId,
                                fac.EnvironmentKind == FacilityEnvironmentKind.Orbital,
                                fac.FacilityId,
                                fac.Name,
                                category,
                                message));
                        }
                    }
                }

                var bodyPop = popByBody.TryGetValue(bodyKey, out var bp) ? bp : 0;
                bodySummaries.Add(new(
                    bodyKey.SystemId,
                    bodyKey.BodyId,
                    isOrbital,
                    bodyFacs?.Count ?? 0,
                    bodyExts?.Count ?? 0,
                    bodyPop,
                    Math.Round(bodyPowerGen, 2),
                    Math.Round(bodyPowerDem, 2),
                    bodyBottlenecks,
                    bodyPrimary.ToString(),
                    facRows.ToImmutable()));
            }
        }

        // 6. Build deterministic sorted commodity balance rows.
        var commodityIds = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var id in storedByCommodity.Keys) commodityIds.Add(id);
        foreach (var id in netRateKgPerDay.Keys) commodityIds.Add(id);

        var commodities = ImmutableArray.CreateBuilder<CommodityBalanceEntry>(commodityIds.Count);
        foreach (var cid in commodityIds)
        {
            var stored = storedByCommodity.TryGetValue(cid, out var s) ? s : 0.0;
            var netDay = netRateKgPerDay.TryGetValue(cid, out var r) ? r : 0.0;
            if (stored <= 1e-6 && Math.Abs(netDay) <= 1e-6)
                continue;

            var hasMeta = EconomyMaterials.TryGet(cid, out var meta);
            double? daysOfSupply = netDay < -1e-6 ? Math.Round(Math.Max(0.0, stored / -netDay), 2) : null;
            var status = netDay < -1e-6
                ? (stored <= 1e-6 ? "Exhausted" : "Deficit")
                : (netDay > 1e-6 ? "Surplus" : "Balanced");

            commodities.Add(new(
                cid,
                hasMeta ? meta.Name : cid,
                hasMeta ? meta.Phase.ToString() : "Solid",
                Math.Round(stored, 2),
                Math.Round(netDay, 2),
                daysOfSupply,
                status));
        }

        // Sort alerts: Critical first, then Warning, then Info, then System/Body/Facility.
        var alerts = alertBuilder.ToImmutable()
            .Sort((a, b) =>
            {
                var sa = AlertSeverityOrder(a.Severity);
                var sb = AlertSeverityOrder(b.Severity);
                if (sa != sb) return sa.CompareTo(sb);
                var cmp = string.CompareOrdinal(a.SystemId, b.SystemId);
                if (cmp != 0) return cmp;
                cmp = string.CompareOrdinal(a.BodyId, b.BodyId);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.FacilityName, b.FacilityName);
            });

        var empire = new EmpireEconomySummary(
            systemsSeen.Count,
            bodySummaries.Count,
            totalFacilities,
            totalExtractors,
            totalPopulation,
            Math.Round(totalPowerGenKw, 2),
            Math.Round(totalPowerDemKw, 2),
            activeTransportOrders,
            activeCorridors,
            activeSpaceportTransfers,
            activeResearchOrders,
            bottleneckCount,
            unlockedTechCount,
            TechnologyCatalog.Nodes.Length);

        return new(now, empire, commodities.ToImmutable(), bodySummaries.ToImmutable(), alerts);
    }

    private static void AddDelta(Dictionary<string, double> map, string key, double delta)
    {
        map[key] = (map.TryGetValue(key, out var existing) ? existing : 0.0) + delta;
    }

    private static bool IsActionableBottleneck(ProductionBottleneck b) => b is not (
        ProductionBottleneck.None
        or ProductionBottleneck.Disabled
        or ProductionBottleneck.OrderCompleted);

    private static int BottleneckSeverityRank(ProductionBottleneck b) => b switch
    {
        ProductionBottleneck.LifeSupportShortage => 100,
        ProductionBottleneck.PowerInsufficient => 80,
        ProductionBottleneck.FacilityNotOperational => 70,
        ProductionBottleneck.LaborInsufficient => 60,
        ProductionBottleneck.InsufficientHousing => 55,
        ProductionBottleneck.InsufficientInput => 50,
        ProductionBottleneck.AwaitingMaterials => 45,
        ProductionBottleneck.OutputStorageFull => 40,
        ProductionBottleneck.LowServices => 35,
        ProductionBottleneck.MissingCapability => 30,
        _ => 0,
    };

    private static int AlertSeverityOrder(string severity) => severity switch
    {
        "Critical" => 0,
        "Warning" => 1,
        _ => 2,
    };

    private static (string Severity, string Category, string Message) DescribeFacilityAlert(
        EconomicFacility fac, FacilityFlowSolution flow) => flow.PrimaryBottleneck switch
        {
            ProductionBottleneck.LifeSupportShortage => (
                "Critical",
                "LifeSupport",
                $"{fac.Name} has a life-support shortage (water, oxygen, or consumables depleted)."),
            ProductionBottleneck.PowerInsufficient => (
                "Critical",
                "Power",
                FormattableString.Invariant($"{fac.Name} power deficit ({flow.PowerGeneratedKw:0.#} kW gen / {flow.PowerDemandedKw:0.#} kW demand).")),
            ProductionBottleneck.LaborInsufficient => (
                "Warning",
                "Workforce",
                FormattableString.Invariant($"{fac.Name} workforce shortage ({flow.LaborAvailable:0.#} available / {flow.LaborUsed:0.#} active).")),
            ProductionBottleneck.InsufficientInput => (
                "Warning",
                "InputShortage",
                $"{fac.Name} production throttled or halted by missing input feedstock."),
            ProductionBottleneck.OutputStorageFull => (
                "Warning",
                "StorageFull",
                $"{fac.Name} output storage pool is full; haul or expand storage."),
            ProductionBottleneck.AwaitingMaterials => (
                "Warning",
                "Construction",
                $"{fac.Name} construction queue is awaiting BOM materials."),
            ProductionBottleneck.InsufficientHousing => (
                "Warning",
                "Housing",
                $"{fac.Name} population exceeds operational habitat bed capacity."),
            ProductionBottleneck.LowServices => (
                "Info",
                "Services",
                $"{fac.Name} civic services capacity is below resident headcount."),
            ProductionBottleneck.FacilityNotOperational => (
                "Warning",
                "Construction",
                $"{fac.Name} is not yet operational ({fac.OperationalState})."),
            _ => (
                "Info",
                "Production",
                $"{fac.Name} bottleneck: {flow.PrimaryBottleneck}."),
        };
}
