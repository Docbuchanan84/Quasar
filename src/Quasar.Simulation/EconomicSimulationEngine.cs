using System.Collections.Immutable;

namespace Quasar.Simulation;

/// <summary>Live status and throughput diagnosis for a single <see cref="ProductionOrder"/>.</summary>
public sealed record EvaluatedOrderState(
    string OrderId,
    string RecipeId,
    double Utilization,
    double BatchesPerHour,
    ProductionBottleneck Bottleneck,
    string StatusMessage);

/// <summary>Live status of the head <see cref="ConstructionProject"/> on a facility.</summary>
public sealed record EvaluatedConstructionState(
    string ProjectId,
    string BlueprintId,
    double MaterialFraction,
    double WorkFraction,
    double WorkRatePerHour,
    ProductionBottleneck Bottleneck,
    string StatusMessage);

/// <summary>Complete instantaneous steady-state flow solution for an <see cref="EconomicFacility"/>.</summary>
public sealed record FacilityFlowSolution(
    double PowerGeneratedKw,
    double PowerDemandedKw,
    double LaborAvailable,
    double LaborUsed,
    double OverallThroughputFactor,
    ProductionBottleneck PrimaryBottleneck,
    ImmutableArray<EvaluatedOrderState> Orders,
    EvaluatedConstructionState? ActiveConstruction,
    ImmutableDictionary<string, double> NetCommodityRatesKgPerSec,
    long? NextCausalTick);

/// <summary>Pure read-only analytical projection of an <see cref="EconomicFacility"/> at an arbitrary campaign tick.</summary>
public sealed record SampledFacilityState(
    EconomicFacility ProjectedFacility,
    FacilityFlowSolution Flow,
    ImmutableArray<StoragePoolUsage> StoragePools);

/// <summary>
/// Piecewise-analytical steady-state production, contention, and construction engine.
/// Computes exact net mass/volume/work rates and schedules only the next causal boundary tick
/// (input exhausted, storage full, batch done, construction complete) so 1-second steps and 30-day jumps
/// produce identical inventories and completion ticks with zero per-second ticking.
/// </summary>
public static class EconomicSimulationEngine
{
    public const string EventProductionBatchComplete = "economy-production-batch-complete";
    public const string EventConstructionComplete = "economy-construction-complete";
    public const string EventStockExhausted = "economy-stock-exhausted";
    public const string EventStorageFull = "economy-storage-full";
    public const string EventLifeSupportShortage = "economy-life-support-shortage";
    public const string EventLowLifeSupportWarning = "economy-low-life-support-warning";

    private const double Epsilon = 1e-9;
    private const double BaselineBootstrapWorkRatePerHour = 10.0;
    private const double MaxHorizonSeconds = 10.0 * 365.0 * 86_400.0;

    /// <summary>
    /// Evaluates steady-state power/labor/capability allocation, chained producer-consumer flow rates,
    /// construction work rate, and exact next causal boundary tick without mutating <paramref name="facility"/>.
    /// </summary>
    public static FacilityFlowSolution SolveFlow(
        EconomicFacility facility,
        double externalPowerGridBonusKw = 0.0,
        double? allocatedWorkforceOverride = null,
        ImmutableDictionary<string, double>? externalConsumptionKgPerSec = null,
        ProductionBottleneck externalShortageFlag = ProductionBottleneck.None)
    {
        ArgumentNullException.ThrowIfNull(facility);

        // 1. Aggregate operational module power, capability capacity, and construction work capacity.
        var powerGenKw = Math.Max(0.0, externalPowerGridBonusKw);
        var basePowerOverheadKw = 0.0;
        var baseLaborOverhead = 0.0;
        var constructionWorkCapPerHour = 0.0;
        var capScales = new Dictionary<string, double>(StringComparer.Ordinal);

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
                powerGenKw += bp.PowerGenerationKw * scale;
                // Only non-production infrastructure/habitat modules draw baseline overhead; production lines draw via active orders.
                if (bp.PowerGenerationKw > 0 || bp.ConstructionWorkRatePerHour > 0 || bp.AddedStorage.Length > 0
                    || bp.BedCapacity > 0 || bp.ServicesCapacity > 0)
                {
                    basePowerOverheadKw += bp.PowerDemandKw * scale;
                    baseLaborOverhead += bp.LaborDemand * scale * autoMult;
                }
                constructionWorkCapPerHour += bp.ConstructionWorkRatePerHour * scale;
                foreach (var tag in bp.CapabilityTags)
                    capScales[tag] = (capScales.TryGetValue(tag, out var cur) ? cur : 0.0) + scale;
            }
        }

        // Allow modest bootstrap construction rate (10 work-hr/hr) if no Construction Bay is installed yet.
        var effectiveConstructionRateMax = constructionWorkCapPerHour > 0 ? constructionWorkCapPerHour : BaselineBootstrapWorkRatePerHour;
        var laborAvailable = Math.Max(0.0, allocatedWorkforceOverride ?? facility.SeedWorkforceCapacity);
        var remPowerKw = Math.Max(0.0, powerGenKw - basePowerOverheadKw);
        var remLabor = Math.Max(0.0, laborAvailable - baseLaborOverhead);
        var totalPowerDemandedKw = basePowerOverheadKw;
        var totalLaborUsed = Math.Min(laborAvailable, baseLaborOverhead);

        // 2. Evaluate head construction project (highest operational priority if materials are delivered).
        EvaluatedConstructionState? activeConstruction = null;
        double constructionWorkRatePerSec = 0.0;
        double constructionRemainingAllowedWorkHours = 0.0;
        if (!facility.ConstructionQueue.IsDefaultOrEmpty)
        {
            var project = facility.ConstructionQueue[0];
            var matFrac = ComputeMaterialFraction(project);
            var allowedWork = project.TotalWorkHours * matFrac;
            var remAllowed = Math.Max(0.0, allowedWork - project.CompletedWorkHours);
            var workFrac = project.TotalWorkHours > Epsilon ? Math.Clamp(project.CompletedWorkHours / project.TotalWorkHours, 0.0, 1.0) : 1.0;

            if (remAllowed <= 1e-6 && matFrac < 1.0 - 1e-6)
            {
                activeConstruction = new(project.ProjectId, project.BlueprintId, matFrac, workFrac, 0.0,
                    ProductionBottleneck.AwaitingMaterials,
                    $"Awaiting construction materials ({matFrac * 100.0:F0}% delivered).");
            }
            else if (remAllowed > 1e-6)
            {
                // Construction requires small power (20 kW) unless bootstrapping an unpowered initial power module!
                var isBootstrappingPower = ProductionCatalog.TryGetBlueprint(project.BlueprintId, out var targetBp)
                    && targetBp.PowerGenerationKw > 0 && powerGenKw <= 1e-6;
                var constructPowerNeed = isBootstrappingPower ? 0.0 : 20.0;
                totalPowerDemandedKw += constructPowerNeed;
                var powerFactor = constructPowerNeed <= 0.0 ? 1.0 : Math.Clamp(remPowerKw / constructPowerNeed, 0.0, 1.0);
                var laborNeed = isBootstrappingPower ? 0.0 : 2.0;
                var laborFactor = laborNeed <= 0.0 ? 1.0 : Math.Clamp(remLabor / laborNeed, 0.0, 1.0);
                var factor = Math.Min(powerFactor, laborFactor);
                remPowerKw = Math.Max(0.0, remPowerKw - constructPowerNeed * factor);
                remLabor = Math.Max(0.0, remLabor - laborNeed * factor);
                totalLaborUsed += laborNeed * factor;

                var ratePerHr = effectiveConstructionRateMax * factor;
                constructionWorkRatePerSec = ratePerHr / 3_600.0;
                constructionRemainingAllowedWorkHours = remAllowed;
                var bottleneck = factor <= 1e-6
                    ? (powerFactor <= laborFactor ? ProductionBottleneck.PowerInsufficient : ProductionBottleneck.LaborInsufficient)
                    : factor < 0.999
                        ? (powerFactor <= laborFactor ? ProductionBottleneck.PowerInsufficient : ProductionBottleneck.LaborInsufficient)
                        : ProductionBottleneck.None;
                var msg = bottleneck == ProductionBottleneck.None
                    ? $"Constructing ({workFrac * 100.0:F0}% work, {ratePerHr:F1} wh/hr)."
                    : $"Construction limited by {bottleneck} ({factor * 100.0:F0}%).";
                activeConstruction = new(project.ProjectId, project.BlueprintId, matFrac, workFrac, ratePerHr, bottleneck, msg);
            }
        }

        // 3. Priority-ordered production order allocation (capability, power, labor).
        var orders = facility.Orders.IsDefaultOrEmpty
            ? []
            : facility.Orders.OrderBy(o => o.Priority).ThenBy(o => o.OrderId, StringComparer.Ordinal).ToArray();

        var workOrders = new WorkingOrder[orders.Length];
        var remainingCaps = new Dictionary<string, double>(capScales, StringComparer.Ordinal);

        for (var i = 0; i < orders.Length; i++)
        {
            var order = orders[i];
            if (!ProductionCatalog.TryGetRecipe(order.RecipeId, out var recipe))
            {
                workOrders[i] = new(order, null, 0, ProductionBottleneck.MissingCapability, $"Unknown recipe '{order.RecipeId}'.");
                continue;
            }
            if (facility.OperationalState != FacilityOperationalState.Operational)
            {
                workOrders[i] = new(order, recipe, 0, ProductionBottleneck.FacilityNotOperational, "Facility is not yet operational.");
                continue;
            }
            if (!order.Enabled)
            {
                workOrders[i] = new(order, recipe, 0, ProductionBottleneck.Disabled, "Order paused by operator.");
                continue;
            }
            if (order.Mode == ProductionOrderMode.FixedBatches && (order.RemainingBatches ?? 0.0) <= 1e-7)
            {
                workOrders[i] = new(order, recipe, 0, ProductionBottleneck.OrderCompleted, "Fixed batch target completed.");
                continue;
            }

            var availCap = remainingCaps.TryGetValue(recipe.RequiredCapability, out var c) ? c : 0.0;
            if (availCap <= 1e-6)
            {
                workOrders[i] = new(order, recipe, 0, ProductionBottleneck.MissingCapability,
                    $"Requires operational '{recipe.RequiredCapability}' module.");
                continue;
            }

            // One order consumes up to 1.0 capability unit (or whatever remains).
            var capFactor = Math.Min(1.0, availCap);
            var powerNeed = recipe.PowerDemandKw * capFactor;
            var laborNeed = recipe.LaborDemand * capFactor;
            totalPowerDemandedKw += powerNeed;

            var powerFactor = powerNeed <= 0.0 ? 1.0 : Math.Clamp(remPowerKw / powerNeed, 0.0, 1.0);
            var laborFactor = laborNeed <= 0.0 ? 1.0 : Math.Clamp(remLabor / laborNeed, 0.0, 1.0);
            var util = capFactor * Math.Min(powerFactor, laborFactor);

            remainingCaps[recipe.RequiredCapability] = Math.Max(0.0, availCap - util);
            remPowerKw = Math.Max(0.0, remPowerKw - recipe.PowerDemandKw * util);
            remLabor = Math.Max(0.0, remLabor - recipe.LaborDemand * util);
            totalLaborUsed += recipe.LaborDemand * util;

            var bottleneck = ProductionBottleneck.None;
            var msg = $"Running at {util * 100.0:F0}%";
            if (util < capFactor - 1e-4)
            {
                bottleneck = powerFactor <= laborFactor ? ProductionBottleneck.PowerInsufficient : ProductionBottleneck.LaborInsufficient;
                msg = $"Limited to {util * 100.0:F0}% by {bottleneck}";
            }
            workOrders[i] = new(order, recipe, util, bottleneck, msg);
        }

        // 4. Steady-state chained producer-consumer input & storage solver (4 passes settle multi-tier chains cleanly).
        var prodRate = new Dictionary<string, double>(StringComparer.Ordinal);
        var consRate = new Dictionary<string, double>(StringComparer.Ordinal);
        for (var pass = 0; pass < 4; pass++)
        {
            prodRate.Clear();
            consRate.Clear();
            foreach (var wo in workOrders)
            {
                if (wo.Recipe is null || wo.Utilization <= Epsilon) continue;
                var batchesPerSec = wo.Utilization / (wo.Recipe.BaseDurationHours * 3_600.0);
                foreach (var inp in wo.Recipe.Inputs)
                    consRate[inp.CommodityId] = (consRate.TryGetValue(inp.CommodityId, out var c) ? c : 0.0) + inp.MassKg * batchesPerSec;
                foreach (var outp in wo.Recipe.Outputs)
                    prodRate[outp.CommodityId] = (prodRate.TryGetValue(outp.CommodityId, out var p) ? p : 0.0) + outp.MassKg * batchesPerSec;
            }

            var changed = false;

            // Clamp consumers whose required input has 0 available stock and net negative rate.
            foreach (var (cid, cRate) in consRate)
            {
                if (cRate <= Epsilon) continue;
                var avail = facility.Inventory.AvailableKg(cid);
                var pRate = prodRate.TryGetValue(cid, out var p) ? p : 0.0;
                if (avail <= 1e-5 && cRate > pRate + Epsilon)
                {
                    var scale = Math.Clamp(pRate / cRate, 0.0, 1.0);
                    for (var i = 0; i < workOrders.Length; i++)
                    {
                        var wo = workOrders[i];
                        if (wo.Recipe is null || wo.Utilization <= Epsilon) continue;
                        if (wo.Recipe.Inputs.Any(inp => string.Equals(inp.CommodityId, cid, StringComparison.Ordinal)))
                        {
                            wo.Utilization *= scale;
                            wo.Bottleneck = ProductionBottleneck.InsufficientInput;
                            wo.StatusMessage = scale <= Epsilon
                                ? $"Paused: out of {cid}."
                                : $"Throttled to {wo.Utilization * 100.0:F0}% by upstream {cid} supply.";
                            workOrders[i] = wo;
                            changed = true;
                        }
                    }
                }
            }

            // Clamp producers whose output storage pool has 0 headroom (mass or volume) and net positive pool growth.
            var formNetMass = new Dictionary<StorageForm, double>();
            var formNetVol = new Dictionary<StorageForm, double>();
            foreach (var cid in prodRate.Keys.Union(consRate.Keys, StringComparer.Ordinal))
            {
                var net = (prodRate.TryGetValue(cid, out var p) ? p : 0.0) - (consRate.TryGetValue(cid, out var c) ? c : 0.0);
                var mat = EconomyMaterials.GetRequired(cid);
                formNetMass[mat.StorageForm] = (formNetMass.TryGetValue(mat.StorageForm, out var m) ? m : 0.0) + net;
                formNetVol[mat.StorageForm] = (formNetVol.TryGetValue(mat.StorageForm, out var v) ? v : 0.0) + net / mat.DensityKgPerCubicMetre;
            }

            foreach (var cap in facility.Inventory.Capacities)
            {
                var usage = facility.Inventory.GetPoolUsage(cap.Form);
                var remMass = Math.Max(0.0, usage.MaxMassKg - usage.UsedMassKg);
                var remVol = Math.Max(0.0, usage.MaxVolumeM3 - usage.UsedVolumeM3);
                var netMass = formNetMass.TryGetValue(cap.Form, out var nm) ? nm : 0.0;
                var netVol = formNetVol.TryGetValue(cap.Form, out var nv) ? nv : 0.0;
                if ((remMass <= 1e-4 && netMass > Epsilon) || (remVol <= 1e-6 && netVol > Epsilon))
                {
                    for (var i = 0; i < workOrders.Length; i++)
                    {
                        var wo = workOrders[i];
                        if (wo.Recipe is null || wo.Utilization <= Epsilon) continue;
                        var outputsToFullPool = wo.Recipe.Outputs.Any(o =>
                            EconomyMaterials.GetRequired(o.CommodityId).StorageForm == cap.Form);
                        if (!outputsToFullPool) continue;

                        // Check if this order's net contribution to the full pool is positive.
                        var orderNetToPool = 0.0;
                        foreach (var o in wo.Recipe.Outputs)
                            if (EconomyMaterials.GetRequired(o.CommodityId).StorageForm == cap.Form)
                                orderNetToPool += o.MassKg;
                        foreach (var inp in wo.Recipe.Inputs)
                            if (EconomyMaterials.GetRequired(inp.CommodityId).StorageForm == cap.Form)
                                orderNetToPool -= inp.MassKg;

                        if (orderNetToPool > 0)
                        {
                            wo.Utilization = 0.0;
                            wo.Bottleneck = ProductionBottleneck.OutputStorageFull;
                            wo.StatusMessage = $"Paused: {cap.Form} storage pool is full.";
                            workOrders[i] = wo;
                            changed = true;
                        }
                    }
                }
            }

            if (!changed) break;
        }

        // 5. Final exact net commodity rates and exact next causal boundary tick.
        var netRates = new Dictionary<string, double>(StringComparer.Ordinal);
        var evaluatedOrders = ImmutableArray.CreateBuilder<EvaluatedOrderState>(workOrders.Length);
        double minDtSeconds = double.PositiveInfinity;
        var activeCount = 0;
        var utilSum = 0.0;
        var primaryBottleneck = ProductionBottleneck.None;

        foreach (var wo in workOrders)
        {
            var batchesPerHr = wo.Recipe is not null ? wo.Utilization / wo.Recipe.BaseDurationHours : 0.0;
            evaluatedOrders.Add(new(wo.Order.OrderId, wo.Order.RecipeId, Math.Round(wo.Utilization, 4),
                Math.Round(batchesPerHr, 4), wo.Bottleneck, wo.StatusMessage));

            if (wo.Order.Enabled && wo.Bottleneck != ProductionBottleneck.OrderCompleted)
            {
                activeCount++;
                utilSum += wo.Utilization;
                if (primaryBottleneck == ProductionBottleneck.None && wo.Bottleneck != ProductionBottleneck.None)
                    primaryBottleneck = wo.Bottleneck;
            }

            if (wo.Recipe is null || wo.Utilization <= Epsilon) continue;
            var batchesPerSec = batchesPerHr / 3_600.0;
            foreach (var inp in wo.Recipe.Inputs)
                netRates[inp.CommodityId] = (netRates.TryGetValue(inp.CommodityId, out var v) ? v : 0.0) - inp.MassKg * batchesPerSec;
            foreach (var outp in wo.Recipe.Outputs)
                netRates[outp.CommodityId] = (netRates.TryGetValue(outp.CommodityId, out var v) ? v : 0.0) + outp.MassKg * batchesPerSec;

            if (wo.Order.Mode == ProductionOrderMode.FixedBatches && wo.Order.RemainingBatches is { } remBatches && remBatches > Epsilon)
            {
                minDtSeconds = Math.Min(minDtSeconds, remBatches / batchesPerSec);
            }
        }

        // Merge external life-support consumption (population cohorts) directly into analytical net rates!
        if (externalConsumptionKgPerSec is { Count: > 0 })
        {
            foreach (var (cid, extRate) in externalConsumptionKgPerSec)
            {
                if (extRate <= Epsilon) continue;
                var avail = facility.Inventory.AvailableKg(cid);
                var currentNet = netRates.TryGetValue(cid, out var cur) ? cur : 0.0;
                if (avail > 1e-5)
                {
                    netRates[cid] = currentNet - extRate;
                }
                else if (currentNet > Epsilon)
                {
                    // Consume only up to local production rate when buffer is empty (never negative!).
                    netRates[cid] = Math.Max(0.0, currentNet - extRate);
                }
            }
        }

        if (externalShortageFlag != ProductionBottleneck.None && primaryBottleneck == ProductionBottleneck.None)
            primaryBottleneck = externalShortageFlag;

        // Input & life-support exhaustion causal tick.
        foreach (var (cid, rate) in netRates)
        {
            if (rate < -Epsilon)
            {
                var avail = facility.Inventory.AvailableKg(cid);
                minDtSeconds = Math.Min(minDtSeconds, Math.Max(0.0, avail) / (-rate));
            }
        }

        // Output storage pool full causal tick (mass & volume).
        var finalFormMassRate = new Dictionary<StorageForm, double>();
        var finalFormVolRate = new Dictionary<StorageForm, double>();
        foreach (var (cid, rate) in netRates)
        {
            var mat = EconomyMaterials.GetRequired(cid);
            finalFormMassRate[mat.StorageForm] = (finalFormMassRate.TryGetValue(mat.StorageForm, out var m) ? m : 0.0) + rate;
            finalFormVolRate[mat.StorageForm] = (finalFormVolRate.TryGetValue(mat.StorageForm, out var v) ? v : 0.0) + rate / mat.DensityKgPerCubicMetre;
        }
        foreach (var cap in facility.Inventory.Capacities)
        {
            var usage = facility.Inventory.GetPoolUsage(cap.Form);
            if (finalFormMassRate.TryGetValue(cap.Form, out var mr) && mr > Epsilon)
            {
                var remMass = Math.Max(0.0, usage.MaxMassKg - usage.UsedMassKg);
                minDtSeconds = Math.Min(minDtSeconds, remMass / mr);
            }
            if (finalFormVolRate.TryGetValue(cap.Form, out var vr) && vr > Epsilon)
            {
                var remVol = Math.Max(0.0, usage.MaxVolumeM3 - usage.UsedVolumeM3);
                minDtSeconds = Math.Min(minDtSeconds, remVol / vr);
            }
        }

        // Construction completion causal tick.
        if (constructionWorkRatePerSec > Epsilon && constructionRemainingAllowedWorkHours > Epsilon)
        {
            minDtSeconds = Math.Min(minDtSeconds, constructionRemainingAllowedWorkHours / constructionWorkRatePerSec);
        }
        else if (primaryBottleneck == ProductionBottleneck.None && activeConstruction is { Bottleneck: not ProductionBottleneck.None } ac)
        {
            primaryBottleneck = ac.Bottleneck;
        }

        long? nextCausalTick = null;
        if (double.IsFinite(minDtSeconds))
        {
            var clampedSec = Math.Clamp(minDtSeconds, 0.0, MaxHorizonSeconds);
            var deltaTicks = Math.Max(1L, (long)Math.Ceiling(clampedSec * TimeSpan.TicksPerSecond));
            nextCausalTick = checked(facility.LastMaterializedTicks + deltaTicks);
        }

        var overallThroughput = activeCount > 0 ? utilSum / activeCount : (activeConstruction is not null && constructionWorkRatePerSec > 0 ? 1.0 : 0.0);

        return new(
            Math.Round(powerGenKw, 2),
            Math.Round(totalPowerDemandedKw, 2),
            Math.Round(laborAvailable, 2),
            Math.Round(totalLaborUsed, 2),
            Math.Round(overallThroughput, 4),
            primaryBottleneck,
            evaluatedOrders.ToImmutable(),
            activeConstruction,
            netRates.ToImmutableDictionary(StringComparer.Ordinal),
            nextCausalTick);
    }

    /// <summary>Pulls any newly available required materials from the facility's inventory into the head construction project.</summary>
    public static EconomicFacility PullConstructionMaterials(EconomicFacility facility)
    {
        if (facility.ConstructionQueue.IsDefaultOrEmpty)
            return facility;

        var head = facility.ConstructionQueue[0];
        if (head.RequiredMaterials.IsDefaultOrEmpty)
            return facility;

        var inv = facility.Inventory;
        var deliveredMap = head.DeliveredMaterials.IsDefaultOrEmpty
            ? new Dictionary<string, double>(StringComparer.Ordinal)
            : head.DeliveredMaterials.ToDictionary(q => q.CommodityId, q => q.MassKg, StringComparer.Ordinal);
        var changed = false;

        foreach (var req in head.RequiredMaterials)
        {
            var already = deliveredMap.TryGetValue(req.CommodityId, out var d) ? d : 0.0;
            var need = Math.Max(0.0, req.MassKg - already);
            if (need <= 1e-6) continue;
            var avail = inv.AvailableKg(req.CommodityId);
            if (avail <= 1e-6) continue;
            var take = Math.Min(need, avail);
            inv = inv.Withdraw(req.CommodityId, take);
            deliveredMap[req.CommodityId] = already + take;
            changed = true;
        }

        if (!changed)
            return facility;

        var updatedHead = head with
        {
            DeliveredMaterials = [.. deliveredMap.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new CommodityQuantity(kv.Key, Math.Round(kv.Value, 6)))],
            State = head.State == FacilityOperationalState.Planned ? FacilityOperationalState.UnderConstruction : head.State,
        };
        return facility with
        {
            Inventory = inv,
            ConstructionQueue = facility.ConstructionQueue.SetItem(0, updatedHead),
        };
    }

    /// <summary>Pure read-only analytical projection of a facility at <paramref name="atTicks"/> without mutating campaign state.</summary>
    public static SampledFacilityState SampleAt(
        EconomicFacility facility,
        long atTicks,
        double externalPowerGridBonusKw = 0.0,
        double? allocatedWorkforceOverride = null,
        ImmutableDictionary<string, double>? externalConsumptionKgPerSec = null,
        ProductionBottleneck externalShortageFlag = ProductionBottleneck.None)
    {
        var (projected, _) = AdvanceToTick(facility, atTicks, externalPowerGridBonusKw,
            allocatedWorkforceOverride, externalConsumptionKgPerSec, externalShortageFlag);
        var flow = SolveFlow(projected, externalPowerGridBonusKw,
            allocatedWorkforceOverride, externalConsumptionKgPerSec, externalShortageFlag);
        return new(projected, flow, projected.Inventory.AllPoolUsages());
    }

    /// <summary>
    /// Analytically advances an <see cref="EconomicFacility"/> from <c>LastMaterializedTicks</c> to <paramref name="targetTicks"/>,
    /// integrating production batches, inventory conservation, life-support drawdown, and construction progress cleanly across arbitrary step sizes.
    /// </summary>
    public static (EconomicFacility Updated, ImmutableArray<TerrestrialEventSpec> Events) AdvanceToTick(
        EconomicFacility facility,
        long targetTicks,
        double externalPowerGridBonusKw = 0.0,
        double? allocatedWorkforceOverride = null,
        ImmutableDictionary<string, double>? externalConsumptionKgPerSec = null,
        ProductionBottleneck externalShortageFlag = ProductionBottleneck.None)
    {
        var current = PullConstructionMaterials(facility);
        if (targetTicks <= current.LastMaterializedTicks)
            return (current, []);

        var events = ImmutableArray.CreateBuilder<TerrestrialEventSpec>();
        var guard = 0;

        while (current.LastMaterializedTicks < targetTicks && guard++ < 64)
        {
            current = PullConstructionMaterials(current);
            var flow = SolveFlow(current, externalPowerGridBonusKw,
                allocatedWorkforceOverride, externalConsumptionKgPerSec, externalShortageFlag);
            var stepEnd = flow.NextCausalTick is { } nt && nt < targetTicks ? nt : targetTicks;
            var dtSeconds = (double)(stepEnd - current.LastMaterializedTicks) / TimeSpan.TicksPerSecond;

            if (dtSeconds <= 0)
                break;

            // 1. Integrate net inventory deltas atomically (clamped carefully against floating-point overshoot at exact boundary).
            var deltas = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (cid, rate) in flow.NetCommodityRatesKgPerSec)
            {
                if (Math.Abs(rate) <= Epsilon) continue;
                var delta = rate * dtSeconds;
                if (delta < 0)
                {
                    var avail = current.Inventory.AvailableKg(cid);
                    if (-delta > avail) delta = -avail;
                }
                else
                {
                    var room = current.Inventory.MaxDepositableKg(cid);
                    if (delta > room) delta = room;
                }
                deltas[cid] = delta;
            }

            var nextInv = current.Inventory;
            if (deltas.Count > 0)
            {
                // Clamp pool-wide positive deltas slightly if rounding pushed combined pool sum over 1e-4 kg.
                ClampPositivePoolOverflow(nextInv, deltas);
                nextInv = nextInv.ApplyDeltasAtomic(deltas);
            }

            // 2. Integrate order batch progress.
            var nextOrders = current.Orders;
            if (!current.Orders.IsDefaultOrEmpty)
            {
                var orderRateMap = flow.Orders.ToDictionary(o => o.OrderId, o => o.BatchesPerHour / 3_600.0, StringComparer.Ordinal);
                var ordersBuilder = ImmutableArray.CreateBuilder<ProductionOrder>(current.Orders.Length);
                foreach (var order in current.Orders)
                {
                    var rate = orderRateMap.TryGetValue(order.OrderId, out var r) ? r : 0.0;
                    if (rate <= Epsilon)
                    {
                        ordersBuilder.Add(order);
                        continue;
                    }
                    var doneDelta = rate * dtSeconds;
                    if (order.Mode == ProductionOrderMode.FixedBatches && order.RemainingBatches is { } rem)
                    {
                        var applied = Math.Min(rem, doneDelta);
                        var nextRem = Math.Max(0.0, rem - applied);
                        if (nextRem <= 1e-6)
                        {
                            nextRem = 0.0;
                            events.Add(new(current.SystemId, current.BodyId, current.FacilityId, stepEnd,
                                EventProductionBatchComplete,
                                $"Facility '{current.Name}' completed batch order '{order.RecipeId}'.", ShouldInterrupt: false));
                        }
                        ordersBuilder.Add(order with
                        {
                            RemainingBatches = nextRem,
                            CompletedBatches = order.CompletedBatches + applied,
                        });
                    }
                    else
                    {
                        ordersBuilder.Add(order with { CompletedBatches = order.CompletedBatches + doneDelta });
                    }
                }
                nextOrders = ordersBuilder.ToImmutable();
            }

            // 3. Integrate head construction project progress.
            var nextModules = current.Modules;
            var nextQueue = current.ConstructionQueue;
            var nextOpState = current.OperationalState;
            var recomputeStorage = false;

            if (!current.ConstructionQueue.IsDefaultOrEmpty && flow.ActiveConstruction is { WorkRatePerHour: > 0 } ac)
            {
                var head = current.ConstructionQueue[0];
                var matFrac = ComputeMaterialFraction(head);
                var maxAllowed = head.TotalWorkHours * matFrac;
                var nextCompleted = Math.Min(maxAllowed, head.CompletedWorkHours + (ac.WorkRatePerHour / 3_600.0) * dtSeconds);

                if (matFrac >= 1.0 - 1e-6 && nextCompleted >= head.TotalWorkHours - 1e-5)
                {
                    // Construction completed!
                    nextQueue = current.ConstructionQueue.RemoveAt(0);
                    if (head.CompletesFacility)
                        nextOpState = FacilityOperationalState.Operational;
                    if (head.TargetModuleId is { } modId)
                    {
                        var modBuilder = ImmutableArray.CreateBuilder<InstalledFacilityModule>(current.Modules.Length);
                        foreach (var mod in current.Modules)
                        {
                            modBuilder.Add(string.Equals(mod.ModuleId, modId, StringComparison.Ordinal)
                                ? mod with { State = FacilityOperationalState.Operational }
                                : mod);
                        }
                        nextModules = modBuilder.ToImmutable();
                    }
                    recomputeStorage = true;
                    events.Add(new(current.SystemId, current.BodyId, current.FacilityId, stepEnd,
                        EventConstructionComplete,
                        $"Construction completed at '{current.Name}': {head.BlueprintId}.", ShouldInterrupt: false));
                }
                else
                {
                    nextQueue = current.ConstructionQueue.SetItem(0, head with
                    {
                        CompletedWorkHours = nextCompleted,
                        State = FacilityOperationalState.UnderConstruction,
                    });
                }
            }

            var prevInventory = current.Inventory;
            current = current with
            {
                Inventory = nextInv,
                Orders = nextOrders,
                Modules = nextModules,
                ConstructionQueue = nextQueue,
                OperationalState = nextOpState,
                LastMaterializedTicks = stepEnd,
            };
            if (recomputeStorage)
                current = current.WithRecomputedStorage();

            // Emit life-support shortage (urgent interrupt!) or stock-exhausted/storage-full notices on causal boundaries.
            if (externalConsumptionKgPerSec is { Count: > 0 })
            {
                foreach (var (cid, extRate) in externalConsumptionKgPerSec)
                {
                    if (extRate > Epsilon
                        && prevInventory.AvailableKg(cid) > 1e-4
                        && current.Inventory.AvailableKg(cid) <= 1e-4)
                    {
                        events.Add(new(current.SystemId, current.BodyId, current.FacilityId, stepEnd,
                            EventLifeSupportShortage,
                            $"Settlement '{current.Name}' exhausted '{cid}' life-support reserves!", ShouldInterrupt: true));
                    }
                }
            }

            if (flow.NextCausalTick == stepEnd)
            {
                var postFlow = SolveFlow(current, externalPowerGridBonusKw,
                    allocatedWorkforceOverride, externalConsumptionKgPerSec, externalShortageFlag);
                if (flow.PrimaryBottleneck == ProductionBottleneck.None
                    && postFlow.PrimaryBottleneck == ProductionBottleneck.InsufficientInput)
                {
                    events.Add(new(current.SystemId, current.BodyId, current.FacilityId, stepEnd,
                        EventStockExhausted,
                        $"Facility '{current.Name}' paused: input stock exhausted.", ShouldInterrupt: false));
                }
                else if (flow.PrimaryBottleneck == ProductionBottleneck.None
                    && postFlow.PrimaryBottleneck == ProductionBottleneck.OutputStorageFull)
                {
                    events.Add(new(current.SystemId, current.BodyId, current.FacilityId, stepEnd,
                        EventStorageFull,
                        $"Facility '{current.Name}' paused: output storage pool is full.", ShouldInterrupt: false));
                }
            }

            // If no more causal work remains, fast-forward timestamp directly to targetTicks.
            var afterFlow = SolveFlow(current, externalPowerGridBonusKw,
                allocatedWorkforceOverride, externalConsumptionKgPerSec, externalShortageFlag);
            if (afterFlow.NextCausalTick is null && afterFlow.NetCommodityRatesKgPerSec.IsEmpty
                && (afterFlow.ActiveConstruction is null || afterFlow.ActiveConstruction.WorkRatePerHour <= 0))
            {
                current = current with { LastMaterializedTicks = targetTicks };
                break;
            }
        }

        return (current, events.ToImmutable());
    }

    private static void ClampPositivePoolOverflow(LocationInventory inv, Dictionary<string, double> deltas)
    {
        foreach (var cap in inv.Capacities)
        {
            var usage = inv.GetPoolUsage(cap.Form);
            var netMass = 0.0;
            var netVol = 0.0;
            var posMass = 0.0;
            var posVol = 0.0;

            foreach (var (cid, delta) in deltas)
            {
                var mat = EconomyMaterials.GetRequired(cid);
                if (mat.StorageForm != cap.Form) continue;
                var dv = delta / mat.DensityKgPerCubicMetre;
                netMass += delta;
                netVol += dv;
                if (delta > 0)
                {
                    posMass += delta;
                    posVol += dv;
                }
            }

            var massExcess = (usage.UsedMassKg + netMass) - usage.MaxMassKg;
            var volExcess = (usage.UsedVolumeM3 + netVol) - usage.MaxVolumeM3;
            var scale = 1.0;
            if (massExcess > 0 && posMass > Epsilon)
                scale = Math.Min(scale, Math.Max(0.0, (posMass - massExcess) / posMass));
            if (volExcess > 0 && posVol > Epsilon)
                scale = Math.Min(scale, Math.Max(0.0, (posVol - volExcess) / posVol));

            if (scale < 1.0 - 1e-12)
            {
                foreach (var cid in deltas.Keys.ToArray())
                {
                    var mat = EconomyMaterials.GetRequired(cid);
                    if (mat.StorageForm == cap.Form && deltas[cid] > 0)
                        deltas[cid] *= scale;
                }
            }
        }
    }

    private static double ComputeMaterialFraction(ConstructionProject project)
    {
        if (project.RequiredMaterials.IsDefaultOrEmpty)
            return 1.0;
        var totalReq = 0.0;
        var totalDel = 0.0;
        var delMap = project.DeliveredMaterials.IsDefaultOrEmpty
            ? null
            : project.DeliveredMaterials.ToDictionary(q => q.CommodityId, q => q.MassKg, StringComparer.Ordinal);
        foreach (var req in project.RequiredMaterials)
        {
            if (req.MassKg <= 0) continue;
            totalReq += req.MassKg;
            var got = delMap is not null && delMap.TryGetValue(req.CommodityId, out var d) ? Math.Min(req.MassKg, d) : 0.0;
            totalDel += got;
        }
        return totalReq <= Epsilon ? 1.0 : Math.Clamp(totalDel / totalReq, 0.0, 1.0);
    }

    private struct WorkingOrder(ProductionOrder order, ProductionRecipe? recipe, double utilization,
        ProductionBottleneck bottleneck, string statusMessage)
    {
        public ProductionOrder Order = order;
        public ProductionRecipe? Recipe = recipe;
        public double Utilization = utilization;
        public ProductionBottleneck Bottleneck = bottleneck;
        public string StatusMessage = statusMessage;
    }
}
