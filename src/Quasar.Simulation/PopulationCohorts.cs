using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Skill tier for aggregated population cohorts (no individual-citizen agents in V1).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<WorkforceSkillTier>))]
public enum WorkforceSkillTier
{
    General = 0,
    Technician = 1,
    Engineer = 2,
}

/// <summary>Atmospheric habitability requirement governing whether external bottled oxygen is consumed.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HabitatEnvironmentMode>))]
public enum HabitatEnvironmentMode
{
    BreathableOpen = 0,
    PressurizedClosedLoop = 1,
}

/// <summary>Lifecycle state of a conserved passenger cohort relocation transfer.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PassengerTransferState>))]
public enum PassengerTransferState
{
    InTransit = 0,
    Arrived = 1,
    Blocked = 2,
    Cancelled = 3,
}

/// <summary>Persistent aggregated population group residing at a settlement/habitat facility.</summary>
public sealed record PopulationCohort(
    string CohortId,
    string OwnerId,
    string SystemId,
    string BodyId,
    string SettlementFacilityId,
    int Count,
    WorkforceSkillTier SkillTier,
    long ArrivedAtTicks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Notes = null);

/// <summary>Conserved physical transfer relocating a population cohort between settlements/stations.</summary>
public sealed record PassengerTransferOrder(
    string TransferId,
    string OwnerId,
    string SystemId,
    string OriginBodyId,
    string OriginFacilityId,
    string DestinationBodyId,
    string DestinationFacilityId,
    WorkforceSkillTier SkillTier,
    int Count,
    long DepartedAtTicks,
    long ArrivesAtTicks,
    PassengerTransferState State,
    string? StatusMessage = null);

/// <summary>Pure read-only settlement life-support, housing, and services evaluation for one habitat facility.</summary>
public sealed record SettlementSupportStatus(
    string FacilityId,
    string FacilityName,
    int TotalPopulation,
    int GeneralCount,
    int TechnicianCount,
    int EngineerCount,
    int BedCapacity,
    int ServicesCapacity,
    HabitatEnvironmentMode EnvironmentMode,
    double WaterConsumptionKgPerDay,
    double OxygenConsumptionKgPerDay,
    double ConsumablesConsumptionKgPerDay,
    double? WaterDaysOfSupply,
    double? OxygenDaysOfSupply,
    double? ConsumablesDaysOfSupply,
    double ServiceSatisfaction,
    double LifeSupportHealth,
    double EffectiveWorkforceEfficiency,
    double EffectiveLaborOutput,
    string PrimaryIssue,
    ProductionBottleneck BottleneckFlag);

/// <summary>Deterministic workforce allocation result for one facility within a body/commute basin.</summary>
public sealed record FacilityWorkforceAllocation(
    string FacilityId,
    string FacilityName,
    int Priority,
    double LaborDemanded,
    double LaborAllocated,
    double AllocationRatio,
    bool UsesPopulationCohorts);

/// <summary>
/// Authoritative life-support consumption evaluator and deterministic non-double-booked workforce allocator.
/// </summary>
public static class WorkforceAllocator
{
    // Closed-loop recycled per-person daily makeup consumption rates (kg / person / day).
    public const double WaterKgPerPersonPerDay = 0.50;
    public const double OxygenKgPerPersonPerDay = 0.85;
    public const double ConsumablesKgPerPersonPerDay = 1.20;

    public const double LowSupplyWarningDays = 3.0;
    public const double CommuteRadiusKm = 25.0;

    /// <summary>Skill-weighted labor multiplier per resident.</summary>
    public static double LaborWeight(WorkforceSkillTier tier) => tier switch
    {
        WorkforceSkillTier.Engineer => 1.50,
        WorkforceSkillTier.Technician => 1.25,
        _ => 1.00,
    };

    /// <summary>Computes total operational bed capacity and civic services capacity from installed habitat/civic modules.</summary>
    public static (int BedCapacity, int ServicesCapacity) ComputeSettlementCapacities(EconomicFacility facility)
    {
        var beds = 0;
        var services = 0;
        if (!facility.Modules.IsDefaultOrEmpty)
        {
            foreach (var mod in facility.Modules)
            {
                if (!mod.Enabled || mod.State != FacilityOperationalState.Operational)
                    continue;
                if (!ProductionCatalog.TryGetBlueprint(mod.BlueprintId, out var bp))
                    continue;
                beds += (int)Math.Floor(bp.BedCapacity * Math.Max(0.0, mod.Scale));
                services += (int)Math.Floor(bp.ServicesCapacity * Math.Max(0.0, mod.Scale));
            }
        }
        return (beds, services);
    }

    /// <summary>Determines whether a surface body offers a breathable open-air atmosphere (Earth-like O₂ &amp; pressure).</summary>
    public static HabitatEnvironmentMode DetermineEnvironmentMode(
        FacilityEnvironmentKind envKind,
        PlanetaryGeography.PlanetaryWorld? world,
        GeodeticPosition? surfaceLocation)
    {
        if (envKind != FacilityEnvironmentKind.Surface || world is null || surfaceLocation is null)
            return HabitatEnvironmentMode.PressurizedClosedLoop;

        var surface = world.SampleSurface(surfaceLocation.Value);
        var hKm = (surface.EllipsoidHeightKm ?? 0.0) + 0.002;
        var atm = world.SampleAtmosphere(surfaceLocation.Value with { HeightKm = hKm }, surface);
        if (atm.PressurePa is not { } pPa || !double.IsFinite(pPa))
            return HabitatEnvironmentMode.PressurizedClosedLoop;

        var pBar = pPa / 100_000.0;
        if (pBar is < 0.55 or > 2.2)
            return HabitatEnvironmentMode.PressurizedClosedLoop;

        // Check breathable O2 partial pressure (~0.14..0.40 bar) and low CO2 (< 0.02 bar).
        var o2Fraction = 0.0;
        var co2Fraction = 0.0;
        if (!atm.Constituents.IsDefaultOrEmpty)
        {
            foreach (var c in atm.Constituents)
            {
                var sp = c.Species.Trim().ToUpperInvariant();
                if (sp is "O2" or "O₂" || sp.Contains("OXYGEN", StringComparison.Ordinal))
                    o2Fraction += c.Fraction;
                if (sp is "CO2" or "CO₂" || sp.Contains("CARBON DIOXIDE", StringComparison.Ordinal))
                    co2Fraction += c.Fraction;
            }
        }
        var pO2 = pBar * o2Fraction;
        var pCo2 = pBar * co2Fraction;
        return pO2 is >= 0.14 and <= 0.42 && pCo2 <= 0.02
            ? HabitatEnvironmentMode.BreathableOpen
            : HabitatEnvironmentMode.PressurizedClosedLoop;
    }

    /// <summary>Evaluates settlement housing, life-support consumption, days of supply, and effective labor output.</summary>
    public static (SettlementSupportStatus Status, ImmutableDictionary<string, double> ConsumptionKgPerSec) EvaluateSettlement(
        EconomicFacility facility,
        IReadOnlyList<PopulationCohort> facilityCohorts,
        HabitatEnvironmentMode envMode)
    {
        var general = 0;
        var tech = 0;
        var eng = 0;
        var rawLabor = 0.0;

        foreach (var c in facilityCohorts)
        {
            if (c.Count <= 0) continue;
            switch (c.SkillTier)
            {
                case WorkforceSkillTier.General: general += c.Count; break;
                case WorkforceSkillTier.Technician: tech += c.Count; break;
                case WorkforceSkillTier.Engineer: eng += c.Count; break;
            }
            rawLabor += c.Count * LaborWeight(c.SkillTier);
        }

        var totalPop = general + tech + eng;
        var (beds, services) = ComputeSettlementCapacities(facility);

        if (totalPop == 0)
        {
            var empty = new SettlementSupportStatus(
                facility.FacilityId, facility.Name, 0, 0, 0, 0, beds, services, envMode,
                0, 0, 0, null, null, null, 1.0, 1.0, 1.0, 0.0, "Unpopulated", ProductionBottleneck.None);
            return (empty, ImmutableDictionary<string, double>.Empty);
        }

        var waterPerDay = totalPop * WaterKgPerPersonPerDay;
        var consumablesPerDay = totalPop * ConsumablesKgPerPersonPerDay;
        var oxygenPerDay = envMode == HabitatEnvironmentMode.PressurizedClosedLoop
            ? totalPop * OxygenKgPerPersonPerDay
            : 0.0;

        var waterAvail = facility.Inventory.AvailableKg(EconomyMaterials.Water);
        var consAvail = facility.Inventory.AvailableKg(EconomyMaterials.LifeSupportConsumables);
        var oxyAvail = facility.Inventory.AvailableKg(EconomyMaterials.Oxygen);

        var waterDays = waterPerDay > 0 ? waterAvail / waterPerDay : (double?)null;
        var consDays = consumablesPerDay > 0 ? consAvail / consumablesPerDay : (double?)null;
        var oxyDays = oxygenPerDay > 0 ? oxyAvail / oxygenPerDay : (double?)null;

        var waterDry = waterPerDay > 0 && waterAvail <= 1e-4;
        var consDry = consumablesPerDay > 0 && consAvail <= 1e-4;
        var oxyDry = oxygenPerDay > 0 && oxyAvail <= 1e-4;
        var lifeSupportShortage = waterDry || consDry || oxyDry;

        var overcrowded = beds < totalPop;
        var serviceSat = services >= totalPop ? 1.0 : Math.Clamp(services / (double)totalPop, 0.0, 1.0);

        // Decision E1: graceful productivity degradation + urgent warning/shortage flags.
        var lsHealth = lifeSupportShortage ? 0.25 : 1.0;
        var housingFactor = overcrowded ? Math.Clamp(beds / (double)totalPop, 0.40, 1.0) : 1.0;
        var serviceFactor = 0.70 + 0.30 * serviceSat;
        var efficiency = Math.Clamp(lsHealth * housingFactor * serviceFactor, 0.10, 1.0);
        var effectiveLabor = rawLabor * efficiency;

        var lowSupply = (waterDays is < LowSupplyWarningDays)
            || (consDays is < LowSupplyWarningDays)
            || (oxyDays is < LowSupplyWarningDays);

        string issue;
        ProductionBottleneck flag;
        if (lifeSupportShortage)
        {
            issue = oxyDry ? "LifeSupportShortage (Oxygen)"
                : waterDry ? "LifeSupportShortage (Water)"
                : "LifeSupportShortage (Consumables)";
            flag = ProductionBottleneck.LifeSupportShortage;
        }
        else if (overcrowded)
        {
            issue = "InsufficientHousing";
            flag = ProductionBottleneck.InsufficientHousing;
        }
        else if (lowSupply)
        {
            issue = "LowLifeSupportWarning";
            flag = ProductionBottleneck.None;
        }
        else if (serviceSat < 0.999)
        {
            issue = "LowServices";
            flag = ProductionBottleneck.LowServices;
        }
        else
        {
            issue = "Healthy";
            flag = ProductionBottleneck.None;
        }

        var rates = ImmutableDictionary.CreateBuilder<string, double>(StringComparer.Ordinal);
        if (waterPerDay > 0) rates[EconomyMaterials.Water] = waterPerDay / 86_400.0;
        if (consumablesPerDay > 0) rates[EconomyMaterials.LifeSupportConsumables] = consumablesPerDay / 86_400.0;
        if (oxygenPerDay > 0) rates[EconomyMaterials.Oxygen] = oxygenPerDay / 86_400.0;

        var status = new SettlementSupportStatus(
            facility.FacilityId,
            facility.Name,
            totalPop,
            general,
            tech,
            eng,
            beds,
            services,
            envMode,
            Math.Round(waterPerDay, 2),
            Math.Round(oxygenPerDay, 2),
            Math.Round(consumablesPerDay, 2),
            waterDays is { } wd ? Math.Round(wd, 2) : null,
            oxyDays is { } od ? Math.Round(od, 2) : null,
            consDays is { } cd ? Math.Round(cd, 2) : null,
            Math.Round(serviceSat, 3),
            Math.Round(lsHealth, 3),
            Math.Round(efficiency, 3),
            Math.Round(effectiveLabor, 2),
            issue,
            flag);

        return (status, rates.ToImmutable());
    }

    /// <summary>Computes a facility's total desired labor demand (operational module overhead + construction + enabled orders).</summary>
    public static double ComputeFacilityLaborDemand(EconomicFacility facility)
    {
        var demand = 0.0;
        if (!facility.Modules.IsDefaultOrEmpty)
        {
            foreach (var mod in facility.Modules)
            {
                if (!mod.Enabled || mod.State != FacilityOperationalState.Operational)
                    continue;
                if (!ProductionCatalog.TryGetBlueprint(mod.BlueprintId, out var bp))
                    continue;
                var scale = Math.Max(0.0, mod.Scale);
                var autoMult = Math.Clamp(1.0 - bp.AutomationFactor, 0.0, 1.0);
                if (bp.PowerGenerationKw > 0 || bp.ConstructionWorkRatePerHour > 0 || bp.AddedStorage.Length > 0
                    || bp.BedCapacity > 0 || bp.ServicesCapacity > 0)
                {
                    demand += bp.LaborDemand * scale * autoMult;
                }
            }
        }

        if (!facility.ConstructionQueue.IsDefaultOrEmpty)
            demand += 2.0;

        if (!facility.Orders.IsDefaultOrEmpty && facility.OperationalState == FacilityOperationalState.Operational)
        {
            foreach (var order in facility.Orders)
            {
                if (!order.Enabled) continue;
                if (order.Mode == ProductionOrderMode.FixedBatches && (order.RemainingBatches ?? 0.0) <= 1e-7) continue;
                if (ProductionCatalog.TryGetRecipe(order.RecipeId, out var recipe))
                    demand += recipe.LaborDemand;
            }
        }
        return demand;
    }

    /// <summary>
    /// Deterministically allocates effective cohort labor across facilities on a body without double-booking:
    /// strictly enforces <c>sum(LaborAllocated) &lt;= sum(EffectiveLaborOutput)</c> in facility priority order.
    /// </summary>
    public static ImmutableDictionary<string, FacilityWorkforceAllocation> AllocateForBody(
        IReadOnlyList<EconomicFacility> bodyFacilities,
        IReadOnlyDictionary<string, SettlementSupportStatus> settlements,
        Func<string, string, bool> canCommute)
    {
        var totalCohortLabor = settlements.Values.Sum(s => s.EffectiveLaborOutput);
        var hasAnyCohorts = settlements.Values.Any(s => s.TotalPopulation > 0);
        var result = ImmutableDictionary.CreateBuilder<string, FacilityWorkforceAllocation>(StringComparer.Ordinal);

        if (!hasAnyCohorts)
        {
            // Preserve backward-compatible SeedWorkforceCapacity fallback when no PopulationCohorts exist on the body.
            foreach (var fac in bodyFacilities)
            {
                var demand = ComputeFacilityLaborDemand(fac);
                var avail = Math.Max(0.0, fac.SeedWorkforceCapacity);
                var ratio = demand > 1e-6 ? Math.Clamp(avail / demand, 0.0, 1.0) : 1.0;
                result[fac.FacilityId] = new(fac.FacilityId, fac.Name, fac.WorkforcePriority,
                    Math.Round(demand, 2), Math.Round(avail, 2), Math.Round(ratio, 3), UsesPopulationCohorts: false);
            }
            return result.ToImmutable();
        }

        // Remaining available labor pool per habitat facility (prevents double-booking across commute basins!).
        var remainingByHabitat = settlements
            .Where(kv => kv.Value.EffectiveLaborOutput > 0)
            .ToDictionary(kv => kv.Key, kv => kv.Value.EffectiveLaborOutput, StringComparer.Ordinal);

        var orderedFacilities = bodyFacilities
            .OrderBy(f => f.WorkforcePriority)
            .ThenBy(f => f.FacilityId, StringComparer.Ordinal)
            .ToList();

        foreach (var fac in orderedFacilities)
        {
            var demand = ComputeFacilityLaborDemand(fac);
            var remainingNeed = demand;
            var allocated = 0.0;

            // Draw first from the facility's own onsite habitat (if populated), then commuting neighbors in deterministic ID order.
            if (remainingNeed > 1e-6 && remainingByHabitat.TryGetValue(fac.FacilityId, out var ownPool) && ownPool > 1e-6)
            {
                var take = Math.Min(remainingNeed, ownPool);
                allocated += take;
                remainingNeed -= take;
                remainingByHabitat[fac.FacilityId] = ownPool - take;
            }

            if (remainingNeed > 1e-6)
            {
                foreach (var habId in remainingByHabitat.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList())
                {
                    if (string.Equals(habId, fac.FacilityId, StringComparison.Ordinal)) continue;
                    var pool = remainingByHabitat[habId];
                    if (pool <= 1e-6) continue;
                    if (!canCommute(habId, fac.FacilityId)) continue;
                    var take = Math.Min(remainingNeed, pool);
                    allocated += take;
                    remainingNeed -= take;
                    remainingByHabitat[habId] = pool - take;
                    if (remainingNeed <= 1e-6) break;
                }
            }

            var ratio = demand > 1e-6 ? Math.Clamp(allocated / demand, 0.0, 1.0) : 1.0;
            result[fac.FacilityId] = new(fac.FacilityId, fac.Name, fac.WorkforcePriority,
                Math.Round(demand, 2), Math.Round(allocated, 2), Math.Round(ratio, 3), UsesPopulationCohorts: true);
        }

        // Sanity guard: allocated labor can never exceed total cohort effective labor.
        var totalAllocated = result.Values.Sum(v => v.LaborAllocated);
        if (totalAllocated > totalCohortLabor + 1e-3)
            throw new InvalidOperationException($"Workforce double-booking invariant violated ({totalAllocated:F2} > {totalCohortLabor:F2}).");

        return result.ToImmutable();
    }
}
