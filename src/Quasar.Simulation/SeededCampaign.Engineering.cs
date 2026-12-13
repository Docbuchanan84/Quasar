using System.Collections.Immutable;

namespace Quasar.Simulation;

public sealed partial class SeededCampaign
{
    public const string EventTechUnlocked = "economy-tech-unlocked";

    private readonly Dictionary<string, HashSet<string>> unlockedTechnologiesByObserver = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ResearchProjectOrder> researchOrders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ComponentDesignRecord> componentDesigns = new(StringComparer.Ordinal); // key: "{designId}@{rev}"
    private readonly Dictionary<string, AssemblyDesignRecord> assemblyDesigns = new(StringComparer.Ordinal); // key: "{assemblyId}@{rev}"
    private readonly Dictionary<string, ManufacturedHardwareItem> manufacturedHardware = new(StringComparer.Ordinal);
    private long nextEngineeringSeq = 1;

    private static string DesignRevisionKey(string id, int revision) => FormattableString.Invariant($"{id}@{revision}");

    private void ClearEngineeringStateLocked()
    {
        unlockedTechnologiesByObserver.Clear();
        researchOrders.Clear();
        componentDesigns.Clear();
        assemblyDesigns.Clear();
        manufacturedHardware.Clear();
        nextEngineeringSeq = 1;
    }

    private HashSet<string> GetOrCreateUnlockedTechSetLocked(string observerId)
    {
        if (!unlockedTechnologiesByObserver.TryGetValue(observerId, out var set))
        {
            set = new HashSet<string>(TechnologyCatalog.StarterTechIds, StringComparer.Ordinal);
            unlockedTechnologiesByObserver[observerId] = set;
        }
        return set;
    }

    private void RestoreEngineeringLocked(
        ImmutableArray<ObserverTechnologyState> restoredTech,
        ImmutableArray<ResearchProjectOrder> restoredResearch,
        ImmutableArray<ComponentDesignRecord> restoredDesigns,
        ImmutableArray<AssemblyDesignRecord> restoredAssemblies,
        ImmutableArray<ManufacturedHardwareItem> restoredHardware)
    {
        ClearEngineeringStateLocked();

        if (!restoredTech.IsDefaultOrEmpty)
        {
            foreach (var st in restoredTech)
            {
                if (st is null || string.IsNullOrWhiteSpace(st.ObserverId))
                    throw new InvalidDataException("Invalid observer technology state in seeded checkpoint.");
                var set = GetOrCreateUnlockedTechSetLocked(st.ObserverId);
                if (!st.UnlockedTechIds.IsDefaultOrEmpty)
                    foreach (var id in st.UnlockedTechIds)
                        if (!string.IsNullOrWhiteSpace(id)) set.Add(id);
            }
        }

        if (!restoredResearch.IsDefaultOrEmpty)
        {
            foreach (var r in restoredResearch)
            {
                if (r is null || string.IsNullOrWhiteSpace(r.OrderId) || string.IsNullOrWhiteSpace(r.TechId))
                    throw new InvalidDataException("Invalid research project order in seeded checkpoint.");
                researchOrders[r.OrderId] = r;
                nextEngineeringSeq++;
            }
        }

        if (!restoredDesigns.IsDefaultOrEmpty)
        {
            foreach (var d in restoredDesigns)
            {
                if (d is null || string.IsNullOrWhiteSpace(d.DesignId) || d.Revision < 1 || !Enum.IsDefined(d.Family))
                    throw new InvalidDataException("Invalid component design record in seeded checkpoint.");
                componentDesigns[DesignRevisionKey(d.DesignId, d.Revision)] = d;
                nextEngineeringSeq++;
            }
        }

        if (!restoredAssemblies.IsDefaultOrEmpty)
        {
            foreach (var a in restoredAssemblies)
            {
                if (a is null || string.IsNullOrWhiteSpace(a.AssemblyId) || a.Revision < 1 || !Enum.IsDefined(a.Kind))
                    throw new InvalidDataException("Invalid assembly design record in seeded checkpoint.");
                assemblyDesigns[DesignRevisionKey(a.AssemblyId, a.Revision)] = a;
                nextEngineeringSeq++;
            }
        }

        if (!restoredHardware.IsDefaultOrEmpty)
        {
            foreach (var h in restoredHardware)
            {
                if (h is null || string.IsNullOrWhiteSpace(h.ItemId) || string.IsNullOrWhiteSpace(h.DesignId))
                    throw new InvalidDataException("Invalid manufactured hardware record in seeded checkpoint.");
                manufacturedHardware[h.ItemId] = h;
                nextEngineeringSeq++;
            }
        }
    }

    private (
        ImmutableArray<ObserverTechnologyState> Tech,
        ImmutableArray<ResearchProjectOrder> Research,
        ImmutableArray<ComponentDesignRecord> Designs,
        ImmutableArray<AssemblyDesignRecord> Assemblies,
        ImmutableArray<ManufacturedHardwareItem> Hardware) ExportEngineeringLocked()
    {
        var tech = unlockedTechnologiesByObserver.Count == 0
            ? default
            : ImmutableArray.CreateRange(unlockedTechnologiesByObserver
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new ObserverTechnologyState(kv.Key, [.. kv.Value.OrderBy(t => t, StringComparer.Ordinal)])));
        var research = researchOrders.Count == 0
            ? default
            : ImmutableArray.CreateRange(researchOrders.Values.OrderBy(r => r.OrderId, StringComparer.Ordinal));
        var designs = componentDesigns.Count == 0
            ? default
            : ImmutableArray.CreateRange(componentDesigns.Values
                .OrderBy(d => d.DesignId, StringComparer.Ordinal)
                .ThenBy(d => d.Revision));
        var assemblies = assemblyDesigns.Count == 0
            ? default
            : ImmutableArray.CreateRange(assemblyDesigns.Values
                .OrderBy(a => a.AssemblyId, StringComparer.Ordinal)
                .ThenBy(a => a.Revision));
        var hardware = manufacturedHardware.Count == 0
            ? default
            : ImmutableArray.CreateRange(manufacturedHardware.Values.OrderBy(h => h.ItemId, StringComparer.Ordinal));
        return (tech, research, designs, assemblies, hardware);
    }

    private void ScheduleAllEngineeringBoundariesLocked()
    {
        foreach (var order in researchOrders.Values)
            ScheduleResearchOrderLocked(order);
    }

    private void ScheduleResearchOrderLocked(ResearchProjectOrder order)
    {
        var next = !order.Completed ? order.CompletesAtTicks : null;
        ScheduleBoundaryLocked(ScheduledBoundaryDomain.ResearchOrder, order.OrderId, next);
    }

    // =========================================================================
    // Technology Graph & Analytical Research Labs
    // =========================================================================

    public ImmutableArray<string> GetUnlockedTechnologies(string observerId)
    {
        lock (gate)
            return [.. GetOrCreateUnlockedTechSetLocked(observerId).OrderBy(t => t, StringComparer.Ordinal)];
    }

    public ImmutableArray<ResearchProjectOrder> GetResearchOrders(string observerId)
    {
        lock (gate)
        {
            var now = simulation.AtTicks;
            return [.. researchOrders.Values
                .Where(r => string.Equals(r.ObserverId, observerId, StringComparison.Ordinal))
                .Select(r => ProjectResearchOrder(r, now))
                .OrderBy(r => r.OrderId, StringComparer.Ordinal)];
        }
    }

    private static ResearchProjectOrder ProjectResearchOrder(ResearchProjectOrder order, long atTicks)
    {
        if (order.Completed || atTicks <= order.LastMaterializedTicks || order.RatePointsPerHour <= 0)
            return order;
        var dtHours = (atTicks - order.LastMaterializedTicks) / (double)TimeSpan.TicksPerHour;
        var nextPts = Math.Min(order.RequiredPoints, order.CompletedPoints + order.RatePointsPerHour * dtHours);
        return order with { CompletedPoints = Math.Round(nextPts, 2) };
    }

    /// <summary>Lists the civilization's operational research labs and whether each has an active project.</summary>
    public ImmutableArray<ResearchLab> GetResearchLabs(string ownerId)
    {
        lock (gate)
        {
            var busyLabs = researchOrders.Values
                .Where(order => !order.Completed)
                .Select(order => order.LabFacilityId)
                .ToHashSet(StringComparer.Ordinal);

            return [.. economicFacilities.Values
                .Where(facility => string.Equals(facility.OwnerId, ownerId, StringComparison.Ordinal)
                    && FacilityHasOperationalCapability(facility, ProductionCatalog.CapResearchLab))
                .OrderBy(facility => facility.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(facility => facility.FacilityId, StringComparer.Ordinal)
                .Select(facility => new ResearchLab(facility.FacilityId, facility.Name, busyLabs.Contains(facility.FacilityId)))];
        }
    }

    /// <summary>Starts analytical research on a technology node using an operational facility with a Research Lab.</summary>
    public ResearchProjectOrder StartTechnologyResearch(string observerId, string labFacilityId, string techId)
    {
        var node = TechnologyCatalog.GetRequired(techId);

        lock (gate)
        {
            var unlocked = GetOrCreateUnlockedTechSetLocked(observerId);
            if (unlocked.Contains(node.TechId))
                throw new InvalidOperationException($"Technology '{node.Name}' is already unlocked.");
            if (!TechnologyCatalog.ArePrerequisitesMet(node.TechId, unlocked))
                throw new InvalidOperationException(
                    $"Prerequisites not met for '{node.Name}'. Unlock: {string.Join(", ", node.PrerequisiteTechIds.Where(p => !unlocked.Contains(p)))}.");

            var fac = FlushFacilityLocked(labFacilityId);
            if (!FacilityHasOperationalCapability(fac, ProductionCatalog.CapResearchLab))
                throw new InvalidOperationException($"Facility '{fac.Name}' requires an operational Research Lab ('research-lab') module.");

            var busyLab = researchOrders.Values.Any(r =>
                !r.Completed && string.Equals(r.LabFacilityId, labFacilityId, StringComparison.Ordinal));
            if (busyLab)
                throw new InvalidOperationException($"Research Lab at '{fac.Name}' already has an active research project.");

            var duplicateTech = researchOrders.Values.Any(r =>
                !r.Completed && string.Equals(r.ObserverId, observerId, StringComparison.Ordinal)
                && string.Equals(r.TechId, node.TechId, StringComparison.Ordinal));
            if (duplicateTech)
                throw new InvalidOperationException($"Technology '{node.Name}' is already being researched.");

            // Research speed scales cleanly with installed Research Labs and onsite Engineer cohorts!
            var labCount = fac.Modules
                .Where(m => m.Enabled && m.State == FacilityOperationalState.Operational && string.Equals(m.BlueprintId, "research-lab", StringComparison.Ordinal))
                .Sum(m => Math.Max(0.0, m.Scale));
            var engineerCount = populationCohorts.Values
                .Where(c => string.Equals(c.SettlementFacilityId, labFacilityId, StringComparison.Ordinal) && c.SkillTier == WorkforceSkillTier.Engineer)
                .Sum(c => c.Count);
            // Base 8 RP/hr per lab + 1.25 RP/hr per resident Engineer (up to 3× boost).
            var rateRpPerHr = Math.Round(Math.Max(4.0, labCount * 8.0 + Math.Min(labCount * 16.0, engineerCount * 1.25)), 2);

            var now = simulation.AtTicks;
            var durationHours = node.ResearchPointsRequired / rateRpPerHr;
            var completesAt = checked(now + Math.Max(TimeSpan.TicksPerSecond, (long)Math.Ceiling(durationHours * TimeSpan.TicksPerHour)));
            var orderId = FormattableString.Invariant($"tech-{nextEngineeringSeq++:000000}");

            var order = new ResearchProjectOrder(
                orderId,
                observerId,
                fac.SystemId,
                fac.BodyId,
                fac.FacilityId,
                node.TechId,
                node.ResearchPointsRequired,
                CompletedPoints: 0.0,
                RatePointsPerHour: rateRpPerHr,
                LastMaterializedTicks: now,
                CompletesAtTicks: completesAt,
                Completed: false,
                StatusMessage: $"Researching '{node.Name}' at {rateRpPerHr:F1} RP/hr (~{durationHours:F1} h).");

            researchOrders[orderId] = order;
            ScheduleResearchOrderLocked(order);
            return order;
        }
    }

    private void AdvanceDueResearchOrders(HashSet<string> orderIds, long atTicks, List<TerrestrialEventSpec> pendingEvents)
    {
        lock (gate)
        {
            var ordered = orderIds
                .Where(id => researchOrders.ContainsKey(id))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();

            foreach (var id in ordered)
            {
                var r = researchOrders[id];
                if (r.Completed || r.CompletesAtTicks is not { } dueAt || atTicks < dueAt)
                {
                    ScheduleResearchOrderLocked(r);
                    continue;
                }

                var unlocked = GetOrCreateUnlockedTechSetLocked(r.ObserverId);
                unlocked.Add(r.TechId);
                var nodeName = TechnologyCatalog.TryGet(r.TechId, out var n) ? n.Name : r.TechId;
                var done = r with
                {
                    CompletedPoints = r.RequiredPoints,
                    LastMaterializedTicks = atTicks,
                    CompletesAtTicks = null,
                    Completed = true,
                    StatusMessage = $"Completed: unlocked '{nodeName}'.",
                };
                researchOrders[id] = done;
                ScheduleResearchOrderLocked(done);
                pendingEvents.Add(new(r.SystemId, r.BodyId, r.OrderId, atTicks, EventTechUnlocked,
                    $"Technology unlocked: {nodeName} ({r.TechId}).", ShouldInterrupt: false));
            }
        }
    }

    // =========================================================================
    // Persistent Versioned Design Catalog (Immutable Validated Revisions!)
    // =========================================================================

    public ComponentDesignRecord PreviewComponentDesign(
        string observerId,
        ComponentDesignFamily family,
        string name,
        IReadOnlyDictionary<string, double> parameters)
    {
        HashSet<string> unlocked;
        long now;
        lock (gate)
        {
            unlocked = new HashSet<string>(GetOrCreateUnlockedTechSetLocked(observerId), StringComparer.Ordinal);
            now = simulation.AtTicks;
        }
        return ParametricEngineeringEvaluator.Evaluate(family, name, parameters, unlocked,
            designId: "preview", revision: 1, ownerId: observerId, atTicks: now);
    }

    /// <summary>
    /// Saves and validates a component design. If <paramref name="existingDesignId"/> already has revisions,
    /// creates an immutable next Revision (Revision N+1) so already-built/installed Revision N units NEVER mutate!
    /// </summary>
    public ComponentDesignRecord SaveComponentDesign(
        string observerId,
        ComponentDesignFamily family,
        string name,
        IReadOnlyDictionary<string, double> parameters,
        string? existingDesignId = null,
        bool requireValidated = true)
    {
        lock (gate)
        {
            var unlocked = GetOrCreateUnlockedTechSetLocked(observerId);
            string designId;
            int nextRev;
            if (!string.IsNullOrWhiteSpace(existingDesignId))
            {
                designId = existingDesignId.Trim();
                var maxRev = componentDesigns.Values
                    .Where(d => string.Equals(d.DesignId, designId, StringComparison.Ordinal))
                    .Select(d => d.Revision)
                    .DefaultIfEmpty(0)
                    .Max();
                nextRev = maxRev + 1;
            }
            else
            {
                designId = FormattableString.Invariant($"cmp-{nextEngineeringSeq++:000000}");
                nextRev = 1;
            }

            var evaluated = ParametricEngineeringEvaluator.Evaluate(
                family, name, parameters, unlocked, designId, nextRev, observerId, simulation.AtTicks);

            if (requireValidated && evaluated.Status != DesignStatus.Validated)
                throw new InvalidOperationException(
                    $"Design validation failed: {string.Join(" ", evaluated.ValidationIssues)}");

            componentDesigns[DesignRevisionKey(designId, nextRev)] = evaluated;
            return evaluated;
        }
    }

    /// <summary>Composes validated component design revisions into a deployable vehicle, ship, or facility assembly blueprint.</summary>
    public AssemblyDesignRecord SaveAssemblyDesign(
        string observerId,
        AssemblyKind kind,
        string name,
        IReadOnlyList<DesignSlotReference> slots,
        string? existingAssemblyId = null)
    {
        if (slots is null || slots.Count == 0)
            throw new ArgumentException("An assembly requires at least one validated component slot.", nameof(slots));

        lock (gate)
        {
            var baseHullMassKg = kind switch
            {
                AssemblyKind.CivilianVehicle => 4_500.0,
                AssemblyKind.OrbitalFreighter => 45_000.0,
                _ => 3_000.0,
            };

            var dryMass = baseHullMassKg;
            var payloadCap = 0.0;
            var powerBal = 0.0;
            var primaryVal = 0.0;
            var primaryUnit = "kg/h";
            var workHrs = 20.0;
            var bomMap = new Dictionary<string, double>(StringComparer.Ordinal)
            {
                [EconomyMaterials.StructuralFrames] = Math.Round(baseHullMassKg * 0.50, 1),
                [EconomyMaterials.MachineryParts] = Math.Round(baseHullMassKg * 0.25, 1),
            };

            foreach (var slot in slots)
            {
                var key = DesignRevisionKey(slot.DesignId, slot.Revision);
                if (!componentDesigns.TryGetValue(key, out var comp) || comp.Status != DesignStatus.Validated)
                    throw new KeyNotFoundException($"Validated component design '{slot.DesignId} rev {slot.Revision}' was not found.");

                if (comp.DerivedMetrics.TryGetValue("dryMassKg", out var dm)) dryMass += dm;
                if (comp.DerivedMetrics.TryGetValue("maxPayloadMassKg", out var pm)) payloadCap += pm;
                if (comp.DerivedMetrics.TryGetValue("electricalOutputKw", out var gen)) powerBal += gen;
                if (comp.DerivedMetrics.TryGetValue("powerDrawKw", out var draw)) powerBal -= draw;
                if (comp.DerivedMetrics.TryGetValue("excavationRateKgPerHour", out var er) || comp.DerivedMetrics.TryGetValue("extractionRateKgPerHour", out er))
                {
                    primaryVal += er;
                    primaryUnit = "kg/h";
                }
                else if (comp.DerivedMetrics.TryGetValue("thrustN", out var th))
                {
                    primaryVal += th / 1_000.0;
                    primaryUnit = "kN";
                }
                workHrs += comp.ManufacturingWorkHours;
                foreach (var item in comp.BillOfMaterials)
                    bomMap[item.CommodityId] = (bomMap.TryGetValue(item.CommodityId, out var c) ? c : 0.0) + item.MassKg;
            }

            if (primaryVal <= 0 && payloadCap > 0)
            {
                primaryVal = payloadCap / 1_000.0;
                primaryUnit = "t payload";
            }
            else if (primaryVal <= 0 && powerBal > 0)
            {
                primaryVal = powerBal;
                primaryUnit = "kW";
            }

            string assemblyId;
            int nextRev;
            if (!string.IsNullOrWhiteSpace(existingAssemblyId))
            {
                assemblyId = existingAssemblyId.Trim();
                nextRev = assemblyDesigns.Values
                    .Where(a => string.Equals(a.AssemblyId, assemblyId, StringComparison.Ordinal))
                    .Select(a => a.Revision)
                    .DefaultIfEmpty(0)
                    .Max() + 1;
            }
            else
            {
                assemblyId = FormattableString.Invariant($"asm-{nextEngineeringSeq++:000000}");
                nextRev = 1;
            }

            var record = new AssemblyDesignRecord(
                assemblyId,
                nextRev,
                kind,
                observerId,
                string.IsNullOrWhiteSpace(name) ? $"Custom {kind}" : name.Trim(),
                [.. slots],
                Math.Round(dryMass, 1),
                Math.Round(payloadCap, 1),
                Math.Round(powerBal, 1),
                Math.Round(primaryVal, 1),
                primaryUnit,
                [.. bomMap.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new CommodityQuantity(kv.Key, Math.Round(kv.Value, 1)))],
                Math.Round(workHrs, 1),
                simulation.AtTicks);

            assemblyDesigns[DesignRevisionKey(assemblyId, nextRev)] = record;
            return record;
        }
    }

    // =========================================================================
    // Real BOM-Consuming Manufacturing & Revision-Pinned Installation
    // =========================================================================

    /// <summary>
    /// Manufactures one revision-pinned hardware unit at a facility with <c>parts-fabrication</c> capability,
    /// consuming the design's exact Bill of Materials from the facility's physical inventory!
    /// </summary>
    public ManufacturedHardwareItem ManufactureComponentDesign(
        string observerId,
        string facilityId,
        string designId,
        int revision)
    {
        lock (gate)
        {
            var key = DesignRevisionKey(designId, revision);
            if (!componentDesigns.TryGetValue(key, out var design))
                throw new KeyNotFoundException($"Component design '{designId} rev {revision}' was not found.");
            if (design.Status != DesignStatus.Validated)
                throw new InvalidOperationException($"Component design '{design.Name}' must be Validated before manufacturing.");

            var fac = FlushFacilityLocked(facilityId);
            if (!FacilityHasOperationalCapability(fac, ProductionCatalog.CapPartsFabrication))
                throw new InvalidOperationException($"Facility '{fac.Name}' requires an operational Industrial Parts Fabricator ('parts-fabrication') to manufacture engineered components.");

            // Check & withdraw exact BOM atomically (all-or-nothing conservation!).
            var inv = fac.Inventory;
            foreach (var item in design.BillOfMaterials)
            {
                var avail = inv.AvailableKg(item.CommodityId);
                if (avail + 1e-6 < item.MassKg)
                    throw new InvalidOperationException(
                        $"Insufficient '{item.CommodityId}' at '{fac.Name}' to manufacture '{design.Name}' (need {item.MassKg:N1} kg, available {avail:N1} kg).");
            }
            foreach (var item in design.BillOfMaterials)
                inv = inv.Withdraw(item.CommodityId, item.MassKg);

            var updatedFac = fac with { Inventory = inv };
            economicFacilities[facilityId] = updatedFac;
            ScheduleFacilityLocked(updatedFac);

            var itemId = FormattableString.Invariant($"hw-{nextEngineeringSeq++:000000}");
            var hardware = new ManufacturedHardwareItem(
                itemId,
                observerId,
                fac.SystemId,
                fac.BodyId,
                fac.FacilityId,
                design.DesignId,
                design.Revision,
                design.Family,
                design.Name,
                design.DerivedMetrics, // Pinned snapshot: Revision 2 edits NEVER mutate installed Revision 1 hardware!
                simulation.AtTicks,
                InstalledOnId: null);

            manufacturedHardware[itemId] = hardware;
            return hardware;
        }
    }

    /// <summary>
    /// Installs a manufactured engineered component onto an extractor facility, power complex, or cargo carrier,
    /// applying its exact pinned Revision metrics directly to live simulation performance!
    /// </summary>
    public ManufacturedHardwareItem InstallManufacturedHardware(
        string hardwareItemId,
        string targetId)
    {
        lock (gate)
        {
            if (!manufacturedHardware.TryGetValue(hardwareItemId, out var hw))
                throw new KeyNotFoundException($"Manufactured hardware '{hardwareItemId}' was not found.");
            if (!string.IsNullOrWhiteSpace(hw.InstalledOnId))
                throw new InvalidOperationException($"Hardware '{hardwareItemId}' is already installed on '{hw.InstalledOnId}'.");

            switch (hw.Family)
            {
                case ComponentDesignFamily.ExcavationDrill:
                case ComponentDesignFamily.FluidPump:
                case ComponentDesignFamily.GasSeparator:
                    {
                        if (!extractionSites.TryGetValue(targetId, out var site))
                            throw new KeyNotFoundException($"No active extraction site found on '{targetId}'.");
                        if (hw.Family == ComponentDesignFamily.ExcavationDrill && site.Config.Mode != ExtractionMode.SolidExcavation)
                            throw new InvalidOperationException("Excavation Drill can only be installed on a SolidExcavation site.");
                        if (hw.Family == ComponentDesignFamily.FluidPump && site.Config.Mode != ExtractionMode.LiquidPumping)
                            throw new InvalidOperationException("Fluid Pump can only be installed on a LiquidPumping site.");
                        if (hw.Family == ComponentDesignFamily.GasSeparator && site.Config.Mode != ExtractionMode.GasCollection)
                            throw new InvalidOperationException("Gas Separator can only be installed on a GasCollection site.");

                        var engineeredRate = hw.PinnedMetrics.TryGetValue("excavationRateKgPerHour", out var er)
                            ? er
                            : hw.PinnedMetrics.TryGetValue("extractionRateKgPerHour", out var xr) ? xr : site.Config.NominalRateKgPerHour;

                        SweepExtractorIntoFacilityLocked(targetId, simulation.AtTicks);
                        site = extractionSites[targetId];
                        var upgradedSite = site with
                        {
                            Config = site.Config with
                            {
                                NominalRateKgPerHour = engineeredRate,
                                InstalledDesignId = hw.DesignId,
                                InstalledDesignRevision = hw.Revision,
                            },
                            EffectiveRateKgPerHour = site.EffectiveRateKgPerHour > 0
                                ? Math.Round(site.EffectiveRateKgPerHour * (engineeredRate / Math.Max(1.0, site.Config.NominalRateKgPerHour)), 2)
                                : engineeredRate,
                            LastUpdatedTicks = Math.Max(site.LastUpdatedTicks, simulation.AtTicks),
                            StatusMessage = $"Upgraded with engineered '{hw.DesignName}' ({hw.DesignId} rev {hw.Revision}): {engineeredRate:N0} kg/h nominal.",
                        };
                        extractionSites[targetId] = upgradedSite;
                        ScheduleBoundaryLocked(ScheduledBoundaryDomain.ExtractionSite, targetId,
                            ExtractionEngine.NextCausalTick(upgradedSite, remainingDepositKg: null));
                        break;
                    }

                case ComponentDesignFamily.PowerGenerator:
                    {
                        var fac = FlushFacilityLocked(targetId);
                        var outputKw = hw.PinnedMetrics.TryGetValue("electricalOutputKw", out var kw) ? kw : 180.0;
                        var isFission = hw.PinnedMetrics.TryGetValue("radiatorAreaM2", out var rad) && rad > 0;
                        var baseBp = isFission ? "fission-reactor-small" : "solar-power-array";
                        var baseKw = isFission ? 600.0 : 180.0;
                        var scale = Math.Round(Math.Max(0.1, outputKw / baseKw), 3);

                        var modId = FormattableString.Invariant($"mod-eng-{nextFacilityItemSeq++:000000}");
                        var installedMod = new InstalledFacilityModule(
                            modId, baseBp, Scale: scale, Enabled: true, State: FacilityOperationalState.Operational,
                            DesignId: hw.DesignId, DesignRevision: hw.Revision);
                        var upgradedFac = fac with { Modules = fac.Modules.Add(installedMod) };
                        economicFacilities[targetId] = upgradedFac;
                        RescheduleBodyFacilitiesLocked(upgradedFac.SystemId, upgradedFac.BodyId);
                        break;
                    }

                case ComponentDesignFamily.CargoModule:
                    {
                        if (!planetaryEntities.TryGetValue(targetId, out var carrier) || !CargoHoldSpec.IsPlanetaryCargoCarrier(carrier.Kind))
                            throw new KeyNotFoundException($"Civilian cargo carrier '{targetId}' was not found.");

                        var maxMass = hw.PinnedMetrics.TryGetValue("maxPayloadMassKg", out var mm) ? mm : 25_000.0;
                        var maxVol = hw.PinnedMetrics.TryGetValue("maxVolumeM3", out var mv) ? mv : 36.0;
                        var baseSpec = CargoHoldSpec.TryForPlanetaryEntity(carrier.Kind)!;
                        var upgradedSpec = baseSpec with
                        {
                            MaxMassKg = Math.Max(baseSpec.MaxMassKg, maxMass),
                            MaxVolumeM3 = Math.Max(baseSpec.MaxVolumeM3, maxVol),
                        };
                        var curHold = carrier.CargoHold ?? LocationInventory.CreateEmpty(carrier.Id, carrier.EffectiveOwnerId, baseSpec.ToPoolCapacities());
                        var upgradedCarrier = carrier with { CargoHold = curHold.WithCapacities(upgradedSpec.ToPoolCapacities()) };
                        planetaryEntities[targetId] = upgradedCarrier;
                        IndexBodyEntityLocked(upgradedCarrier);
                        break;
                    }

                default:
                    throw new InvalidOperationException($"Use the Fusion Torch refit command to install '{hw.Family}' onto a spacecraft.");
            }

            var updatedHw = hw with { InstalledOnId = targetId };
            manufacturedHardware[hardwareItemId] = updatedHw;
            return updatedHw;
        }
    }

    /// <summary>
    /// Fits a validated <see cref="FusionTorchDesign"/> directly onto any coasting powered spacecraft in a Seeded campaign,
    /// preserving its current propellant quantity (capped to tank capacity) and cargo mass!
    /// </summary>
    public PropulsionPerformance RefitSeededSpacecraftTorch(
        string observerId,
        SystemSummary summary,
        string shipId,
        FusionTorchDesign design)
    {
        var builtEngine = FusionTorchDesigner.BuildEngine(design, out _);

        lock (gate)
        {
            if (!simulation.ContainsContext(summary.Id))
                throw new KeyNotFoundException($"System '{summary.Id.Value}' has no active spacecraft context.");

            return simulation.MutateSystem(summary.Id, (_, movement) =>
            {
                if (!movement.ContainsSpacecraft(shipId))
                    throw new KeyNotFoundException($"Spacecraft '{shipId}' was not found in system '{summary.Id.Value}'.");
                var currentProp = movement.PropulsionOf(shipId)
                    ?? throw new InvalidOperationException($"Spacecraft '{shipId}' has no propellant engine mount.");

                var engine = builtEngine with { PropellantId = currentProp.Tank.PropellantId };

                var refitted = currentProp with
                {
                    Engine = engine,
                    ElectricDrive = null,
                };
                movement.RefitCoastingSpacecraft(shipId, refitted);
                return refitted.CalculatePerformance();
            });
        }
    }

    public (
        ImmutableArray<string> UnlockedTechIds,
        ImmutableArray<ResearchProjectOrder> ResearchOrders,
        ImmutableArray<ComponentDesignRecord> ComponentDesigns,
        ImmutableArray<AssemblyDesignRecord> AssemblyDesigns,
        ImmutableArray<ManufacturedHardwareItem> ManufacturedHardware) GetEngineeringState(string observerId, bool isOmniscient = false)
    {
        lock (gate)
        {
            var now = simulation.AtTicks;
            var unlocked = GetOrCreateUnlockedTechSetLocked(observerId);
            var research = researchOrders.Values
                .Where(r => isOmniscient || string.Equals(r.ObserverId, observerId, StringComparison.Ordinal))
                .Select(r => ProjectResearchOrder(r, now))
                .OrderBy(r => r.OrderId, StringComparer.Ordinal)
                .ToImmutableArray();
            var designs = componentDesigns.Values
                .Where(d => isOmniscient || string.Equals(d.OwnerId, observerId, StringComparison.Ordinal))
                .OrderBy(d => d.DesignId, StringComparer.Ordinal)
                .ThenBy(d => d.Revision)
                .ToImmutableArray();
            var assemblies = assemblyDesigns.Values
                .Where(a => isOmniscient || string.Equals(a.OwnerId, observerId, StringComparison.Ordinal))
                .OrderBy(a => a.AssemblyId, StringComparer.Ordinal)
                .ThenBy(a => a.Revision)
                .ToImmutableArray();
            var hardware = manufacturedHardware.Values
                .Where(h => isOmniscient || string.Equals(h.OwnerId, observerId, StringComparison.Ordinal))
                .OrderBy(h => h.ItemId, StringComparer.Ordinal)
                .ToImmutableArray();

            return ([.. unlocked.OrderBy(t => t, StringComparer.Ordinal)], research, designs, assemblies, hardware);
        }
    }
}
