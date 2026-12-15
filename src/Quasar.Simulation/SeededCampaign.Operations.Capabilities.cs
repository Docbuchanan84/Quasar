using System.Collections.Immutable;

namespace Quasar.Simulation;

public sealed partial class SeededCampaign
{
    /// <summary>
    /// Computes the live, physics-derived capability profile and context-sensitive order actions
    /// for a specific actor entity — evaluated against the projected end-of-queue Shadow State
    /// when <paramref name="draftSteps"/> are supplied (Aurora-style future-state queueing!).
    /// </summary>
    public EntityCapabilityProfile GetEntityCapabilityProfile(
        string observerId,
        bool isOmniscient,
        string assetId,
        string? targetId = null,
        IReadOnlyList<QueuedOrderStep>? draftSteps = null)
    {
        if (string.IsNullOrWhiteSpace(assetId))
            throw new ArgumentException("Asset ID is required.");

        lock (gate)
        {
            if (planetaryEntities.TryGetValue(assetId, out var pe))
            {
                if (!isOmniscient && !string.Equals(pe.EffectiveOwnerId, observerId, StringComparison.Ordinal))
                    throw new KeyNotFoundException($"Entity '{assetId}' is not owned by this observer.");

                if (economicFacilities.TryGetValue(assetId, out var hostedFac))
                    return BuildFacilityCapabilityProfileLocked(observerId, hostedFac, targetId, draftSteps);

                return BuildPlanetaryEntityCapabilityProfileLocked(pe, targetId, draftSteps);
            }

            if (economicFacilities.TryGetValue(assetId, out var fac))
            {
                if (!isOmniscient && !string.Equals(fac.OwnerId, observerId, StringComparison.Ordinal))
                    throw new KeyNotFoundException($"Facility '{assetId}' is not owned by this observer.");
                return BuildFacilityCapabilityProfileLocked(observerId, fac, targetId, draftSteps);
            }

            foreach (var sysId in simulation.ActiveSystemIds)
            {
                var telemetryList = simulation.CaptureSystemSpacecraftTelemetry(sysId);
                var ship = telemetryList.FirstOrDefault(t => string.Equals(t.Id, assetId, StringComparison.Ordinal));
                if (ship is not null)
                    return BuildSpacecraftCapabilityProfileLocked(sysId, ship, targetId, draftSteps);
            }

            throw new KeyNotFoundException($"Entity '{assetId}' was not found in active campaign state.");
        }
    }

    private EntityCapabilityProfile BuildSpacecraftCapabilityProfileLocked(
        SystemId sysId,
        SpacecraftTelemetry ship,
        string? targetId,
        IReadOnlyList<QueuedOrderStep>? draftSteps)
    {
        var caps = ImmutableArray.CreateBuilder<EntityCapabilityTag>();
        var actions = ImmutableArray.CreateBuilder<ContextualOrderAction>();

        var canPlot = ship.Navigation?.CanPlot ?? false;
        var hasSail = ship.SolarSail is not null;
        var hasElectric = ship.ShipStatus?.ElectricDrive is not null;
        var hasTorch = ship.ShipStatus?.Propulsion is not null;
        var prop = ship.ShipStatus?.Propulsion;

        if (hasTorch && prop is not null)
        {
            caps.Add(new("orbital-propulsion", "Torch / Rocket Propulsion",
                $"{prop.AvailablePropellantKg:F0} kg propellant · {prop.TheoreticalDeltaVMPerSecond / 1000.0:F1} km/s Δv · {prop.InitialAccelerationMPerSecond2:F2} m/s²"));
        }
        else if (hasElectric)
        {
            caps.Add(new("orbital-propulsion", "Fission-Electric Drive", "High-Isp continuous low-thrust interplanetary propulsion."));
        }
        else if (hasSail)
        {
            caps.Add(new("orbital-propulsion", "Solar Sail", "Propellantless photonic sail propulsion & gravity assists."));
        }

        spacecraftCargo.TryGetValue(ship.Id, out var cargoRec);
        var hasFreighterHold = cargoRec is not null
            || ship.Id.Contains("freighter", StringComparison.OrdinalIgnoreCase)
            || ship.Id.Contains("shuttle", StringComparison.OrdinalIgnoreCase)
            || ship.Name.Contains("Clipper", StringComparison.OrdinalIgnoreCase)
            || ship.Name.Contains("Freighter", StringComparison.OrdinalIgnoreCase);

        var maxCargo = cargoRec?.CargoHold.Capacities.Sum(c => c.MaxMassKg)
            ?? (hasFreighterHold ? CargoHoldSpec.OrbitalFreighterDefault.MaxMassKg : 0.0);
        var curCargo = cargoRec?.CargoHold.Stocks.Sum(s => s.StoredKg) ?? 0.0;
        var currentDockedFacId = cargoRec?.DockedFacilityId;

        if (hasFreighterHold && maxCargo > 0)
        {
            caps.Add(new("orbital-cargo", $"Orbital Cargo Hold ({maxCargo / 1000.0:F0} t)",
                !string.IsNullOrWhiteSpace(currentDockedFacId)
                    ? $"Docked at {FacilityNameLocked(currentDockedFacId)} ({curCargo / 1000.0:F1} t aboard)"
                    : $"{curCargo / 1000.0:F1} t aboard"));
        }

        caps.Add(new("orbital-sensors", "Orbital Reconnaissance & Survey", "Can run 24h detailed orbital surveys on celestial bodies."));

        // Compute Future Shadow State across any pending draft steps!
        var projections = draftSteps is { Count: > 0 }
            ? PreviewOrderQueueShadowStateLocked(sysId.Value, null, ship.Id, draftSteps)
            : [];
        var lastProj = projections.Length > 0 ? projections[^1] : null;
        var projectedDockedFacId = lastProj is not null ? lastProj.ProjectedDockedFacilityId : currentDockedFacId;
        var projectedCargoKg = lastProj is not null ? lastProj.ProjectedCargoMassKg : curCargo;
        var projectedLocLabel = lastProj?.ProjectedLocationLabel ?? (currentDockedFacId is not null ? FacilityNameLocked(currentDockedFacId) : "Deep Space");
        var projectedPropKg = lastProj?.ProjectedPropellantKg ?? prop?.AvailablePropellantKg;
        var projectedPropCapKg = lastProj?.ProjectedPropellantCapacityKg ?? prop?.AvailablePropellantKg;

        var isDockedNowOrProjected = !string.IsNullOrWhiteSpace(projectedDockedFacId);
        var unlockedViaShadow = string.IsNullOrWhiteSpace(currentDockedFacId) && isDockedNowOrProjected;

        ImmutableArray<string> destIds = [];
        if (simulation.TryGetDefinition(sysId, out var def) && def is not null)
        {
            destIds = [.. def.Catalogue.Bodies.Values
                .Where(b => b.Kind != CelestialBodyKind.Star)
                .OrderBy(b => b.Name, StringComparer.Ordinal)
                .Select(b => b.Id)];
        }

        var orbitalDocks = economicFacilities.Values
            .Where(f => string.Equals(f.SystemId, sysId.Value, StringComparison.Ordinal)
                && f.EnvironmentKind == FacilityEnvironmentKind.Orbital)
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => f.FacilityId)
            .ToImmutableArray();

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.OrbitalCourseTransit,
            Label: "Fly Orbital Course",
            Description: targetId is not null
                ? $"Plot and fly a verified finite-burn trajectory to '{targetId}' (auto-undocks if docked)."
                : "Plot and fly a verified finite-burn trajectory (Fastest / Efficient / Direct) to any world or station.",
            RequiredCapability: "orbital-propulsion",
            Available: canPlot,
            UnavailableReason: canPlot ? null : "Spacecraft has no active propulsion planner.",
            RequiresDestinationBody: true,
            RequiresRoutePreference: true,
            SuggestedDestinationIds: destIds));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.DockAtFacility,
            Label: "Dock at Orbital Station",
            Description: orbitalDocks.Length > 0
                ? "Dock with an Orbital Dock to unlock Refueling, Cargo Loading, and Cargo Unloading for subsequent steps."
                : "No Orbital Dock facilities exist in this system yet.",
            RequiredCapability: "orbital-docking",
            Available: orbitalDocks.Length > 0 && !isDockedNowOrProjected,
            UnavailableReason: orbitalDocks.Length == 0
                ? "No Orbital Dock facilities exist in this system."
                : $"Already projected docked at {FacilityNameLocked(projectedDockedFacId)}.",
            RequiresDestinationFacility: true,
            SuggestedDestinationIds: orbitalDocks));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.RefuelAndService,
            Label: "Refuel at Orbital Dock",
            Description: isDockedNowOrProjected
                ? $"Top up reaction mass from '{FacilityNameLocked(projectedDockedFacId)}'."
                : "Add a 'Dock at Orbital Station' step first to unlock mid-voyage refueling.",
            RequiredCapability: "orbital-propulsion",
            Available: hasTorch && isDockedNowOrProjected,
            UnavailableReason: !hasTorch
                ? "Solar sails / non-tank drives do not take chemical/torch propellant."
                : "Queue 'Dock at Orbital Station' first (or dock now) to unlock refueling.",
            UnlockedByShadowState: unlockedViaShadow));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.LoadCargo,
            Label: "Load Orbital Cargo",
            Description: isDockedNowOrProjected
                ? $"Load conserved cargo from '{FacilityNameLocked(projectedDockedFacId)}' into hold (updates ship Δv)."
                : "Queue 'Dock at Orbital Station' first to unlock orbital loading.",
            RequiredCapability: "orbital-cargo",
            Available: hasFreighterHold && isDockedNowOrProjected,
            UnavailableReason: !hasFreighterHold
                ? "Vessel has no orbital cargo hold installed."
                : "Queue 'Dock at Orbital Station' first to unlock cargo loading.",
            RequiresCommodity: true,
            RequiresQuantity: true,
            UnlockedByShadowState: unlockedViaShadow));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.UnloadCargo,
            Label: "Unload Orbital Cargo",
            Description: isDockedNowOrProjected
                ? $"Unload cargo aboard into '{FacilityNameLocked(projectedDockedFacId)}'."
                : "Queue 'Dock at Orbital Station' first to unlock orbital unloading.",
            RequiredCapability: "orbital-cargo",
            Available: hasFreighterHold && isDockedNowOrProjected && projectedCargoKg > 1e-3,
            UnavailableReason: !hasFreighterHold
                ? "Vessel has no orbital cargo hold installed."
                : !isDockedNowOrProjected
                    ? "Queue 'Dock at Orbital Station' first to unlock unloading."
                    : "Projected cargo hold is empty at this step.",
            RequiresCommodity: true,
            RequiresQuantity: true,
            UnlockedByShadowState: unlockedViaShadow));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.UndockFromFacility,
            Label: "Undock from Station",
            Description: "Release docking clamps and return to free orbital flight.",
            RequiredCapability: "orbital-docking",
            Available: isDockedNowOrProjected,
            UnavailableReason: "Vessel is not docked at this step.",
            UnlockedByShadowState: unlockedViaShadow));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.SurveyBody,
            Label: "Orbital Resource Survey",
            Description: "Run a 24h detailed orbital scan on the target body to reveal deposits & atmospheric reservoirs.",
            RequiredCapability: "orbital-sensors",
            Available: true,
            RequiresDestinationBody: true,
            SuggestedDestinationIds: destIds));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.WaitDuration,
            Label: "Hold Orbit / Loiter",
            Description: "Station-keep for a timed interval before executing the next leg.",
            RequiredCapability: "orbital-propulsion",
            Available: true,
            RequiresDuration: true));

        var destName = ship.ShipStatus?.DestinationId ?? "target";
        var statusText = ship.FlightPlan is not null
            ? $"En route to {destName} ({ship.ShipStatus?.Status ?? "Transit"})"
            : !string.IsNullOrWhiteSpace(currentDockedFacId)
                ? $"Docked at {FacilityNameLocked(currentDockedFacId)}"
                : ship.ShipStatus?.Status ?? "Coasting";

        return new EntityCapabilityProfile(
            AssetId: ship.Id,
            AssetName: ship.Name,
            AssetKind: hasSail ? "Solar Sailcraft" : hasElectric ? "Fission-Electric Ship" : hasFreighterHold ? "Orbital Freighter" : "Torch Spacecraft",
            SystemId: sysId.Value,
            BodyId: null,
            CurrentStatus: statusText,
            MaxCargoMassKg: maxCargo,
            CurrentCargoMassKg: Math.Round(curCargo, 1),
            Capabilities: caps.ToImmutable(),
            ContextualActions: actions.ToImmutable(),
            ProjectedLocationLabel: projectedLocLabel,
            ProjectedDockedFacilityId: projectedDockedFacId,
            ProjectedPropellantKg: projectedPropKg is { } pk ? Math.Round(pk, 1) : null,
            ProjectedPropellantCapacityKg: projectedPropCapKg is { } pc ? Math.Round(pc, 1) : null,
            StepProjections: projections);
    }

    private EntityCapabilityProfile BuildPlanetaryEntityCapabilityProfileLocked(
        ScopedPlanetaryEntityRecord pe,
        string? targetId,
        IReadOnlyList<QueuedOrderStep>? draftSteps)
    {
        var caps = ImmutableArray.CreateBuilder<EntityCapabilityTag>();
        var actions = ImmutableArray.CreateBuilder<ContextualOrderAction>();
        var mob = pe.EffectiveMobility;
        var holdSpec = CargoHoldSpec.TryForPlanetaryEntity(pe.Kind);
        var curCargo = pe.CargoHold?.Stocks.Sum(s => s.StoredKg) ?? 0.0;

        if (mob.IsMobile)
        {
            caps.Add(new($"mobility-{mob.Domain.ToString().ToLowerInvariant()}", $"{mob.Domain} Mobility",
                $"{mob.ProfileName} · cruise {mob.CruiseSpeedMps:F1} m/s · max {mob.MaxSpeedMps:F1} m/s"));
        }

        if (holdSpec is not null)
        {
            var dom = CargoHoldSpec.DomainForPlanetaryEntity(pe.Kind);
            caps.Add(new("cargo-transport", $"{dom} Cargo Hold ({holdSpec.MaxMassKg / 1000.0:F0} t)",
                $"{curCargo / 1000.0:F1} / {holdSpec.MaxMassKg / 1000.0:F0} t aboard"));
        }

        var projections = draftSteps is { Count: > 0 }
            ? PreviewOrderQueueShadowStateLocked(pe.SystemId, pe.BodyId, pe.Id, draftSteps)
            : [];
        var lastProj = projections.Length > 0 ? projections[^1] : null;

        var bodyFacs = economicFacilities.Values
            .Where(f => string.Equals(f.SystemId, pe.SystemId, StringComparison.Ordinal)
                && string.Equals(f.BodyId, pe.BodyId, StringComparison.Ordinal))
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => f.FacilityId)
            .ToImmutableArray();

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.HaulCommodity,
            Label: "Haul Conserved Cargo",
            Description: "Drive to origin facility, load conserved cargo, haul to destination, and unload.",
            RequiredCapability: "cargo-transport",
            Available: holdSpec is not null && bodyFacs.Length >= 2,
            UnavailableReason: holdSpec is null
                ? $"{pe.Label} ({pe.Kind}) has no cargo hold."
                : bodyFacs.Length < 2
                    ? $"Needs at least 2 facilities on {pe.BodyId} to haul between."
                    : null,
            RequiresOriginFacility: true,
            RequiresDestinationFacility: true,
            RequiresCommodity: true,
            RequiresQuantity: true,
            SuggestedDestinationIds: bodyFacs));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.MoveToCoordinates,
            Label: targetId is not null ? $"Transit to {FacilityNameLocked(targetId)}" : $"Drive / Fly ({mob.Domain})",
            Description: "Plan and execute a terrain/environment-validated A* route to a facility or coordinates.",
            RequiredCapability: $"mobility-{mob.Domain.ToString().ToLowerInvariant()}",
            Available: mob.IsMobile,
            UnavailableReason: mob.IsMobile ? null : "Stationary entities cannot move.",
            RequiresDestinationFacility: true,
            RequiresCoordinates: true,
            SuggestedDestinationIds: bodyFacs));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.LoadCargo,
            Label: "Load Cargo",
            Description: "Transfer conserved cargo from a facility into this carrier's hold.",
            RequiredCapability: "cargo-transport",
            Available: holdSpec is not null && bodyFacs.Length >= 1,
            UnavailableReason: holdSpec is null ? $"{pe.Label} has no cargo hold." : "No facility on this body.",
            RequiresOriginFacility: true,
            RequiresCommodity: true,
            RequiresQuantity: true,
            SuggestedDestinationIds: bodyFacs));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.UnloadCargo,
            Label: "Unload Cargo",
            Description: "Unload cargo from this carrier's hold into a destination facility.",
            RequiredCapability: "cargo-transport",
            Available: holdSpec is not null && bodyFacs.Length >= 1,
            UnavailableReason: holdSpec is null ? $"{pe.Label} has no cargo hold." : "No facility on this body.",
            RequiresDestinationFacility: true,
            RequiresCommodity: true,
            RequiresQuantity: true,
            SuggestedDestinationIds: bodyFacs));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.RefuelAndService,
            Label: "Service & Recharge",
            Description: "Hold for maintenance, recharge, or crew turnaround.",
            RequiredCapability: "maintenance",
            Available: true,
            RequiresDuration: true));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.HoldStandby,
            Label: "Hold Position / Loiter",
            Description: "Maintain current station or airborne loiter for a timed window.",
            RequiredCapability: "command",
            Available: true,
            RequiresDuration: true));

        return new EntityCapabilityProfile(
            AssetId: pe.Id,
            AssetName: pe.Label,
            AssetKind: pe.Kind.ToString(),
            SystemId: pe.SystemId,
            BodyId: pe.BodyId,
            CurrentStatus: $"{pe.OperationalState} ({pe.StatusReason ?? $"{pe.CurrentSpeedMps:F1} m/s"})",
            MaxCargoMassKg: holdSpec?.MaxMassKg ?? 0.0,
            CurrentCargoMassKg: Math.Round(curCargo, 1),
            Capabilities: caps.ToImmutable(),
            ContextualActions: actions.ToImmutable(),
            ProjectedLocationLabel: lastProj?.ProjectedLocationLabel ?? pe.BodyId,
            StepProjections: projections);
    }

    private EntityCapabilityProfile BuildFacilityCapabilityProfileLocked(
        string observerId,
        EconomicFacility fac,
        string? targetId,
        IReadOnlyList<QueuedOrderStep>? draftSteps)
    {
        _ = targetId;
        var caps = ImmutableArray.CreateBuilder<EntityCapabilityTag>();
        var actions = ImmutableArray.CreateBuilder<ContextualOrderAction>();
        var installedCapTags = new HashSet<string>(StringComparer.Ordinal);

        foreach (var mod in fac.Modules)
        {
            if (!mod.Enabled || mod.State != FacilityOperationalState.Operational)
                continue;
            if (!ProductionCatalog.TryGetBlueprint(mod.BlueprintId, out var bp))
                continue;
            foreach (var tag in bp.CapabilityTags)
                installedCapTags.Add(tag);
            caps.Add(new(bp.BlueprintId, bp.Name, bp.Summary));
        }

        var supportedRecipes = ProductionCatalog.Recipes
            .Where(r => installedCapTags.Contains(r.RequiredCapability))
            .Select(r => r.RecipeId)
            .ToImmutableArray();

        var hasSpaceport = installedCapTags.Contains(ProductionCatalog.CapSpaceportPad);
        var hasOrbitalDock = installedCapTags.Contains(ProductionCatalog.CapOrbitalDock);
        var hasResearchLab = installedCapTags.Contains(ProductionCatalog.CapResearchLab);

        var unlocked = GetOrCreateUnlockedTechSetLocked(observerId);
        var activeTechs = researchOrders.Values
            .Where(r => !r.Completed && string.Equals(r.ObserverId, observerId, StringComparison.Ordinal))
            .Select(r => r.TechId)
            .ToHashSet(StringComparer.Ordinal);
        var eligibleTechs = TechnologyCatalog.Nodes
            .Where(n => !unlocked.Contains(n.TechId)
                && !activeTechs.Contains(n.TechId)
                && n.PrerequisiteTechIds.All(p => unlocked.Contains(p)))
            .Select(n => n.TechId)
            .ToImmutableArray();

        var orbitalDocks = economicFacilities.Values
            .Where(f => string.Equals(f.SystemId, fac.SystemId, StringComparison.Ordinal)
                && f.EnvironmentKind == FacilityEnvironmentKind.Orbital
                && !string.Equals(f.FacilityId, fac.FacilityId, StringComparison.Ordinal))
            .Select(f => f.FacilityId)
            .ToImmutableArray();

        var surfacePads = economicFacilities.Values
            .Where(f => string.Equals(f.SystemId, fac.SystemId, StringComparison.Ordinal)
                && f.EnvironmentKind == FacilityEnvironmentKind.Surface
                && FacilityHasOperationalCapability(f, ProductionCatalog.CapSpaceportPad))
            .Select(f => f.FacilityId)
            .ToImmutableArray();

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.RunProductionBatch,
            Label: "Queue Production Batches",
            Description: supportedRecipes.Length > 0
                ? $"Run {supportedRecipes.Length} recipe(s) supported by installed operational modules (waits for real batch completion)."
                : "Install an operational smelting, electrolysis, refining, or fabrication module first.",
            RequiredCapability: "production",
            Available: supportedRecipes.Length > 0,
            UnavailableReason: supportedRecipes.Length > 0 ? null : $"'{fac.Name}' has no operational production modules installed.",
            RequiresRecipe: true,
            RequiresQuantity: true,
            AllowedRecipeIds: supportedRecipes));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.StartResearchProject,
            Label: "Start Technology Research",
            Description: hasResearchLab
                ? $"Assign this facility's Research Lab to an eligible technology ({eligibleTechs.Length} available)."
                : "Requires an operational Research Lab module.",
            RequiredCapability: ProductionCatalog.CapResearchLab,
            Available: hasResearchLab && eligibleTechs.Length > 0,
            UnavailableReason: !hasResearchLab
                ? $"'{fac.Name}' has no operational Research Lab module."
                : "No eligible unresearched technologies remain.",
            RequiresTech: true,
            AllowedTechIds: eligibleTechs));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.SurfaceToOrbitTransfer,
            Label: hasOrbitalDock ? "Launch Orbital Descent Shuttle" : "Launch Surface-to-Orbit Ascent",
            Description: hasSpaceport
                ? "Launch conserved cargo from this Spaceport Pad to an Orbital Dock (consumes Δv propellant)."
                : hasOrbitalDock
                    ? "Send conserved cargo from this Orbital Dock down to a surface Spaceport Pad."
                    : "Requires an operational Spaceport Pad or Orbital Dock module.",
            RequiredCapability: hasOrbitalDock ? ProductionCatalog.CapOrbitalDock : ProductionCatalog.CapSpaceportPad,
            Available: (hasSpaceport && orbitalDocks.Length > 0) || (hasOrbitalDock && surfacePads.Length > 0),
            UnavailableReason: !(hasSpaceport || hasOrbitalDock)
                ? $"'{fac.Name}' lacks an operational Spaceport Pad or Orbital Dock module."
                : "No counterpart Orbital Dock or surface Spaceport Pad available in this system.",
            RequiresDestinationFacility: true,
            RequiresCommodity: true,
            RequiresQuantity: true,
            SuggestedDestinationIds: hasOrbitalDock ? surfacePads : orbitalDocks));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.WaitDuration,
            Label: "Delay / Hold Queue Step",
            Description: "Wait a scheduled interval before triggering the next facility order.",
            RequiredCapability: "facility-control",
            Available: true,
            RequiresDuration: true));

        var flow = EconomicSimulationEngine.SolveFlow(fac);
        var maxStorage = fac.Inventory.Capacities.Sum(c => c.MaxMassKg);
        var curStorage = fac.Inventory.Stocks.Sum(s => s.StoredKg);
        var projections = draftSteps is { Count: > 0 }
            ? PreviewOrderQueueShadowStateLocked(fac.SystemId, fac.BodyId, fac.FacilityId, draftSteps)
            : [];

        return new EntityCapabilityProfile(
            AssetId: fac.FacilityId,
            AssetName: fac.Name,
            AssetKind: $"Facility ({fac.EnvironmentKind})",
            SystemId: fac.SystemId,
            BodyId: fac.BodyId,
            CurrentStatus: flow.PrimaryBottleneck == ProductionBottleneck.None
                ? $"Operational · Power {flow.PowerGeneratedKw:F0}/{flow.PowerDemandedKw:F0} kW"
                : $"Bottleneck: {flow.PrimaryBottleneck}",
            MaxCargoMassKg: Math.Round(maxStorage, 1),
            CurrentCargoMassKg: Math.Round(curStorage, 1),
            Capabilities: caps.ToImmutable(),
            ContextualActions: actions.ToImmutable(),
            ProjectedLocationLabel: fac.Name,
            StepProjections: projections);
    }

    // =========================================================================
    // Real Physical Domain Executors (Multi-Leg Starships, Vehicles, Facilities)
    // =========================================================================

    private (string? BoundRef, long? CompletesAt, string StatusMessage) TryExecuteOrbitalCourseStep(
        AssetOrderQueue queue,
        QueuedOrderStep step)
    {
        var destBodyId = step.BodyId ?? step.DestinationFacilityId;
        if (string.IsNullOrWhiteSpace(destBodyId))
            return ("retry:course", checked(simulation.AtTicks + TimeSpan.TicksPerHour), "No orbital destination selected.");

        if (destBodyId.Contains('/', StringComparison.Ordinal))
            destBodyId = destBodyId[(destBodyId.LastIndexOf('/') + 1)..];

        try
        {
            var sysId = SystemId.Parse(queue.SystemId);
            // Auto-undock cleanly if currently docked so multi-leg sequences flow smoothly!
            lock (gate)
            {
                if (spacecraftCargo.TryGetValue(queue.AssetId, out var cargoRec) && !string.IsNullOrWhiteSpace(cargoRec.DockedFacilityId))
                    spacecraftCargo[queue.AssetId] = cargoRec with { DockedFacilityId = null };
            }

            var arrivalKind = string.IsNullOrWhiteSpace(step.ArrivalKind) ? "approach" : step.ArrivalKind.Trim();
            var order = new DestinationOrder(queue.AssetId, destBodyId, arrivalKind);
            var capture = simulation.CaptureDestinationOrder(sysId, order);
            var routes = capture(CancellationToken.None);

            var chosen = step.RoutePreference switch
            {
                CourseRoutePreference.Efficient => routes.Efficient ?? routes.Fastest ?? routes.Direct ?? routes.Tuned,
                CourseRoutePreference.Direct => routes.Direct ?? routes.Fastest ?? routes.Efficient ?? routes.Tuned,
                _ => routes.Fastest ?? routes.Direct ?? routes.Efficient ?? routes.Tuned,
            };

            if (chosen is null)
            {
                var reason = routes.Reasons.Length > 0 ? routes.Reasons[0] : "No feasible trajectory found.";
                return ("retry:course", checked(simulation.AtTicks + TimeSpan.TicksPerHour), $"Course infeasible: {reason}");
            }

            chosen.Commit();
            var eta = long.TryParse(chosen.Trajectory.ArrivalTicks, out var parsedEta)
                ? parsedEta
                : checked(simulation.AtTicks + (long)Math.Max(60.0, chosen.Trajectory.TravelSeconds) * TimeSpan.TicksPerSecond);
            var hrs = (eta - simulation.AtTicks) / (double)TimeSpan.TicksPerHour;
            var etaLabel = hrs >= 48 ? $"{hrs / 24.0:F1} d" : $"{hrs:F1} h";
            return ($"course:{queue.SystemId}:{queue.AssetId}", eta,
                $"Committed {step.RoutePreference} course to {destBodyId} (ETA {etaLabel}).");
        }
        catch (Exception ex)
        {
            return ("retry:course", checked(simulation.AtTicks + TimeSpan.TicksPerHour), $"Course plotting deferred: {ex.Message}");
        }
    }

    private (string? BoundRef, long? CompletesAt, string StatusMessage) TryExecuteDockStep(
        AssetOrderQueue queue,
        QueuedOrderStep step)
    {
        var facId = step.DestinationFacilityId;
        if (string.IsNullOrWhiteSpace(facId))
            return ("retry:dock", checked(simulation.AtTicks + 600L * TimeSpan.TicksPerSecond), "Select an Orbital Dock facility to dock at.");

        try
        {
            var summary = ResolveSummary(SystemId.Parse(queue.SystemId));
            var rec = DockSpacecraftAtFacility(queue.OwnerId, summary, queue.AssetId, facId);
            return ($"dock:{rec.DockedFacilityId}", checked(simulation.AtTicks + 600L * TimeSpan.TicksPerSecond),
                $"Docked at {FacilityNameLocked(rec.DockedFacilityId)}.");
        }
        catch (Exception ex)
        {
            return ("retry:dock", checked(simulation.AtTicks + TimeSpan.TicksPerHour), $"Docking waiting: {ex.Message}");
        }
    }

    private (string? BoundRef, long? CompletesAt, string StatusMessage) TryExecuteUndockStep(AssetOrderQueue queue)
    {
        try
        {
            UndockSpacecraft(queue.OwnerId, SystemId.Parse(queue.SystemId), queue.AssetId);
            return (null, checked(simulation.AtTicks + 300L * TimeSpan.TicksPerSecond), "Undocked into free orbit.");
        }
        catch (Exception ex)
        {
            return (null, checked(simulation.AtTicks + 300L * TimeSpan.TicksPerSecond), $"Undock: {ex.Message}");
        }
    }

    private (string? BoundRef, long? CompletesAt, string StatusMessage) TryExecuteSpacecraftRefuelStep(
        AssetOrderQueue queue,
        QueuedOrderStep step)
    {
        try
        {
            var summary = ResolveSummary(SystemId.Parse(queue.SystemId));
            double? req = step.QuantityKg > 0 ? step.QuantityKg : null;
            var (transferred, perf) = RefuelSpacecraftFromFacility(queue.OwnerId, summary, queue.AssetId, req);
            return (null, checked(simulation.AtTicks + 900L * TimeSpan.TicksPerSecond),
                $"Refueled +{transferred:F0} kg propellant (tank now {perf.AvailablePropellantKg:F0} kg, Δv {perf.TheoreticalDeltaVMPerSecond / 1000.0:F1} km/s).");
        }
        catch (Exception ex)
        {
            return ("retry:refuel", checked(simulation.AtTicks + TimeSpan.TicksPerHour), $"Refuel waiting: {ex.Message}");
        }
    }

    private (string? BoundRef, long? CompletesAt, string StatusMessage) TryExecuteStartResearchStep(
        AssetOrderQueue queue,
        QueuedOrderStep step)
    {
        var labId = !string.IsNullOrWhiteSpace(step.DestinationFacilityId) ? step.DestinationFacilityId : queue.AssetId;
        if (string.IsNullOrWhiteSpace(step.TechId))
            return ("retry:research", checked(simulation.AtTicks + TimeSpan.TicksPerHour), "Select a technology to research.");

        try
        {
            var order = StartTechnologyResearch(queue.OwnerId, labId, step.TechId);
            return ($"research:{order.OrderId}", order.CompletesAtTicks ?? checked(simulation.AtTicks + 24 * TimeSpan.TicksPerHour),
                $"Researching {order.TechId} ({order.RequiredPoints:F0} RP).");
        }
        catch (Exception ex)
        {
            return ("retry:research", checked(simulation.AtTicks + TimeSpan.TicksPerHour), $"Research deferred: {ex.Message}");
        }
    }

    private (string? BoundRef, long? CompletesAt, string StatusMessage) TryExecutePlanetaryMoveStep(
        AssetOrderQueue queue,
        QueuedOrderStep step,
        PlanetarySurveyPacks? surveyPacks)
    {
        var bodyId = step.BodyId ?? queue.BodyId;
        if (string.IsNullOrWhiteSpace(bodyId))
            return ("retry:move", checked(simulation.AtTicks + TimeSpan.TicksPerHour), "Body ID required for planetary transit.");

        GeodeticPosition? destPos = null;
        string destLabel = "coordinates";
        lock (gate)
        {
            if (!string.IsNullOrWhiteSpace(step.DestinationFacilityId)
                && planetaryEntities.TryGetValue(step.DestinationFacilityId, out var targetEnt))
            {
                destPos = targetEnt.Location;
                destLabel = FacilityNameLocked(step.DestinationFacilityId);
            }
            else if (step.TargetLatitudeDegrees.HasValue && step.TargetLongitudeDegrees.HasValue)
            {
                destPos = PlanetaryCoordinates.Normalize(new GeodeticPosition(
                    double.DegreesToRadians(step.TargetLatitudeDegrees.Value),
                    double.DegreesToRadians(step.TargetLongitudeDegrees.Value),
                    0.0));
                destLabel = $"{step.TargetLatitudeDegrees:F2}°, {step.TargetLongitudeDegrees:F2}°";
            }
        }

        if (destPos is null)
            return ("retry:move", checked(simulation.AtTicks + TimeSpan.TicksPerHour), "Specify a destination facility or lat/lon coordinates.");

        try
        {
            var sysId = SystemId.Parse(queue.SystemId);
            var summary = ResolveSummary(sysId);
            var world = InspectBodyGeography(summary, bodyId, surveyPacks);
            var wp = new PlanetaryWaypoint(
                Id: $"ops-wp-{queue.ActiveStepIndex + 1}",
                LatitudeDegrees: double.RadiansToDegrees(destPos.Value.LatitudeRadians),
                LongitudeDegrees: double.RadiansToDegrees(destPos.Value.LongitudeRadians));
            var (updated, plan) = IssuePlanetaryRouteOrder(sysId, bodyId, queue.AssetId, world, [wp], PlanetaryRouteMode.Auto);
            var eta = PlanetaryOperationsEngine.NextEventTick(updated)
                ?? checked(simulation.AtTicks + (long)(Math.Max(60.0, plan.TotalDurationSeconds) * TimeSpan.TicksPerSecond));
            return ($"move:{queue.AssetId}", eta,
                $"Routing {updated.Label} -> {destLabel} ({plan.TotalDistanceKm:F1} km, ETA {plan.TotalDurationSeconds / 60.0:F0} min).");
        }
        catch (Exception ex)
        {
            return ("retry:move", checked(simulation.AtTicks + TimeSpan.TicksPerHour), $"Planetary routing failed: {ex.Message}");
        }
    }

    private (string? BoundRef, long? CompletesAt, string StatusMessage) TryExecuteSurfaceToOrbitStep(
        AssetOrderQueue queue,
        QueuedOrderStep step,
        PlanetarySurveyPacks? surveyPacks)
    {
        var originId = step.OriginFacilityId ?? queue.AssetId;
        var destId = step.DestinationFacilityId;
        if (string.IsNullOrWhiteSpace(originId) || string.IsNullOrWhiteSpace(destId) || string.IsNullOrWhiteSpace(step.CommodityId))
            return ("retry:sto", checked(simulation.AtTicks + TimeSpan.TicksPerHour), "Surface-to-orbit transfer requires origin, destination, and commodity.");

        EconomicFacility? originFac;
        EconomicFacility? destFac;
        lock (gate)
        {
            economicFacilities.TryGetValue(originId, out originFac);
            economicFacilities.TryGetValue(destId, out destFac);
        }

        if (originFac is null || destFac is null)
            return ("retry:sto", checked(simulation.AtTicks + TimeSpan.TicksPerHour), "Both surface pad and orbital dock facilities must exist.");

        var isAscent = originFac.EnvironmentKind != FacilityEnvironmentKind.Orbital;
        var surfFac = isAscent ? originFac : destFac;
        var orbFac = isAscent ? destFac : originFac;

        try
        {
            var summary = ResolveSummary(SystemId.Parse(queue.SystemId));
            var transfer = LaunchSurfaceToOrbitTransfer(
                queue.OwnerId,
                summary,
                surfFac.BodyId,
                surfFac.FacilityId,
                orbFac.BodyId,
                orbFac.FacilityId,
                isAscent,
                step.CommodityId,
                Math.Max(100.0, step.QuantityKg),
                surveyPacks);
            return ($"sto:{transfer.TransferId}", transfer.ArrivesAtTicks,
                $"{(isAscent ? "Ascent" : "Descent")} shuttle {transfer.TransferId} launched ({transfer.MassKg / 1000.0:F1} t {transfer.CommodityId}, Δv {transfer.RequiredDeltaVMps:F0} m/s).");
        }
        catch (Exception ex)
        {
            return ("retry:sto", checked(simulation.AtTicks + TimeSpan.TicksPerHour), $"Spaceport launch deferred: {ex.Message}");
        }
    }

    private (string? BoundRef, long? CompletesAt, string StatusMessage) TryExecuteDirectCargoStep(
        AssetOrderQueue queue,
        QueuedOrderStep step,
        bool isLoad)
    {
        if (string.IsNullOrWhiteSpace(step.CommodityId))
            return ("retry:cargo", checked(simulation.AtTicks + 300L * TimeSpan.TicksPerSecond), "Commodity required for cargo transfer.");

        var mass = Math.Max(100.0, step.QuantityKg);
        var now = simulation.AtTicks;

        // 1. Spacecraft docked cargo transfer (uses authoritative TransferSpacecraftCargo to recalculate Δv!)
        bool isSpacecraft;
        lock (gate)
        {
            isSpacecraft = simulation.ActiveSystemIds.Any(s => simulation.SpacecraftIds(s).Contains(queue.AssetId, StringComparer.Ordinal));
        }
        if (isSpacecraft)
        {
            try
            {
                var summary = ResolveSummary(SystemId.Parse(queue.SystemId));
                var (_, movedKg, perf) = TransferSpacecraftCargo(queue.OwnerId, summary, queue.AssetId, step.CommodityId, mass, loadOntoShip: isLoad);
                var dvNote = perf is not null ? $" (Δv {perf.TheoreticalDeltaVMPerSecond / 1000.0:F1} km/s)" : string.Empty;
                return (null, checked(now + 600L * TimeSpan.TicksPerSecond),
                    $"{(isLoad ? "Loaded" : "Unloaded")} {movedKg / 1000.0:F1} t {step.CommodityId}{dvNote}.");
            }
            catch (Exception ex)
            {
                return ("retry:cargo", checked(now + TimeSpan.TicksPerHour), $"Orbital cargo transfer waiting: {ex.Message}");
            }
        }

        // 2. Planetary carrier direct load/unload at target facility (requires same system, same body, and docking proximity)
        lock (gate)
        {
            var facId = isLoad ? step.OriginFacilityId : step.DestinationFacilityId;
            if (!string.IsNullOrWhiteSpace(facId)
                && planetaryEntities.TryGetValue(queue.AssetId, out var carrier)
                && carrier.CargoHold is not null
                && economicFacilities.TryGetValue(facId, out var fac))
            {
                if (!string.Equals(carrier.SystemId, fac.SystemId, StringComparison.Ordinal)
                    || !string.Equals(carrier.BodyId, fac.BodyId, StringComparison.Ordinal))
                {
                    return ("retry:cargo", checked(now + TimeSpan.TicksPerHour),
                        $"Carrier {carrier.Label} is not on the same world as {fac.Name}.");
                }

                if (planetaryEntities.TryGetValue(fac.FacilityId, out var facEnt))
                {
                    var radiusKm = 1_737.4;
                    if (simulation.TryGetDefinition(SystemId.Parse(carrier.SystemId), out var def)
                        && def is not null
                        && def.Catalogue.Bodies.TryGetValue(carrier.BodyId, out var body)
                        && body.RadiusKm > 1.0)
                    {
                        radiusKm = body.RadiusKm;
                    }

                    var domain = CargoHoldSpec.DomainForPlanetaryEntity(carrier.Kind);
                    var dockingKm = DockingProximityFor(domain);
                    var distKm = PlanetaryGeodesics.GreatCircleDistanceKm(carrier.Location, facEnt.Location, radiusKm);
                    if (distKm > dockingKm)
                    {
                        return ("retry:cargo", checked(now + TimeSpan.TicksPerHour),
                            $"Carrier {carrier.Label} is {distKm:F1} km from {fac.Name} (must be within {dockingKm:F1} km); move to facility first.");
                    }
                }

                if (isLoad)
                {
                    var (nextFacInv, nextHold, movedKg) = LocationInventory.Transfer(
                        fac.Inventory, carrier.CargoHold, step.CommodityId, mass, allowPartial: true);
                    if (movedKg <= 1e-3)
                        return ("retry:cargo", checked(now + TimeSpan.TicksPerHour), $"No transferable {step.CommodityId} at '{fac.Name}'.");
                    economicFacilities[fac.FacilityId] = fac with { Inventory = nextFacInv };
                    planetaryEntities[carrier.Id] = carrier with { CargoHold = nextHold };
                    IndexBodyEntityLocked(planetaryEntities[carrier.Id]);
                    ScheduleFacilityLocked(economicFacilities[fac.FacilityId]);
                    return (null, checked(now + 300L * TimeSpan.TicksPerSecond), $"Loaded {movedKg / 1000.0:F1} t {step.CommodityId} from {fac.Name}.");
                }
                else
                {
                    var (nextHold, nextFacInv, movedKg) = LocationInventory.Transfer(
                        carrier.CargoHold, fac.Inventory, step.CommodityId, mass, allowPartial: true);
                    if (movedKg <= 1e-3)
                        return ("retry:cargo", checked(now + TimeSpan.TicksPerHour), $"No {step.CommodityId} aboard {carrier.Label} (or destination full).");
                    planetaryEntities[carrier.Id] = carrier with { CargoHold = nextHold };
                    IndexBodyEntityLocked(planetaryEntities[carrier.Id]);
                    economicFacilities[fac.FacilityId] = fac with { Inventory = nextFacInv };
                    ScheduleFacilityLocked(economicFacilities[fac.FacilityId]);
                    return (null, checked(now + 300L * TimeSpan.TicksPerSecond), $"Unloaded {movedKg / 1000.0:F1} t {step.CommodityId} into {fac.Name}.");
                }
            }
        }

        return ("retry:cargo", checked(now + 600L * TimeSpan.TicksPerSecond), "Direct cargo transfer requires a valid carrier and facility.");
    }

    // =========================================================================
    // Top-Down Standing Fleet Missions: SystemSurveySweep & OrbitalFreight
    // =========================================================================

    private void BindSystemSurveySweepMission(OperationMission mission, PlanetarySurveyPacks? surveyPacks)
    {
        var sysId = SystemId.Parse(mission.SystemId);
        string? chosenShipId = null;
        string? nextBodyId = null;
        string? nextBodyName = null;
        int surveyedCount = 0;
        int totalSolidCount = 0;

        lock (gate)
        {
            if (!simulation.TryGetDefinition(sysId, out var def) || def is null)
                return;

            // Check if this mission already has an active queue running on a ship!
            var existingQueue = assetOrderQueues.Values.FirstOrDefault(q =>
                string.Equals(q.ParentMissionId, mission.MissionId, StringComparison.Ordinal)
                && q.State == OperationLifecycleState.Active);

            var survey = GetOrCreateSurveyLocked(mission.OwnerId);
            var candidateBodies = def.Catalogue.Bodies.Values
                .Where(b => b.Kind is CelestialBodyKind.Planet
                    or CelestialBodyKind.Moon
                    or CelestialBodyKind.DwarfPlanet
                    or CelestialBodyKind.Asteroid
                    or CelestialBodyKind.Comet)
                // Prioritize the player's explicit target body first, then major planets & moons by distance.
                .OrderBy(b => string.Equals(b.Id, mission.BodyId, StringComparison.Ordinal) ? 0 : 1)
                .ThenBy(b => b.Kind == CelestialBodyKind.Planet ? 0 : b.Kind == CelestialBodyKind.Moon ? 1 : 2)
                .ThenBy(b => b.Orbit?.SemiMajorAxisKm ?? double.MaxValue)
                .ThenBy(b => b.Name, StringComparer.Ordinal)
                .ToList();

            totalSolidCount = candidateBodies.Count;
            foreach (var b in candidateBodies)
            {
                var key = $"{mission.SystemId}/{b.Id}";
                var lvl = survey.BodyLevels.TryGetValue(key, out var l) ? l : BodyResourceSurveyLevel.None;
                if (lvl >= BodyResourceSurveyLevel.OrbitalDetailed)
                {
                    surveyedCount++;
                    continue;
                }
                if (nextBodyId is null)
                {
                    nextBodyId = b.Id;
                    nextBodyName = b.Name;
                }
            }

            if (existingQueue is not null)
            {
                if (operationMissions.TryGetValue(mission.MissionId, out var latest))
                {
                    operationMissions[mission.MissionId] = latest with
                    {
                        ProgressFraction = totalSolidCount > 0 ? (double)surveyedCount / totalSolidCount : 1.0,
                        StatusMessage = $"Sweeping {mission.SystemId} ({surveyedCount}/{totalSolidCount} surveyed) via {existingQueue.AssetName}: {existingQueue.StatusMessage}",
                    };
                }
                return;
            }

            if (nextBodyId is null)
            {
                if (operationMissions.TryGetValue(mission.MissionId, out var done))
                {
                    operationMissions[mission.MissionId] = done with
                    {
                        ProgressFraction = 1.0,
                        State = OperationLifecycleState.Satisfied,
                        StatusMessage = $"All {totalSolidCount} bodies in {mission.SystemId} surveyed to Orbital Detailed.",
                    };
                }
                return;
            }

            // Pick an assigned or idle survey/torch spacecraft (preferring non-freighter explorers with torch propulsion).
            var ships = simulation.CaptureSystemSpacecraftTelemetry(sysId);
            var busyShipIds = assetOrderQueues.Values
                .Where(q => q.State == OperationLifecycleState.Active)
                .Select(q => q.AssetId)
                .ToHashSet(StringComparer.Ordinal);

            var preferred = ships.FirstOrDefault(s =>
                mission.AssignedAssetIds.Contains(s.Id, StringComparer.Ordinal) && !busyShipIds.Contains(s.Id));
            var pool = mission.AllowPoolDispatch
                ? ships
                    .Where(s => (s.Navigation?.CanPlot ?? false) && !busyShipIds.Contains(s.Id) && s.FlightPlan is null)
                    .OrderBy(s => s.Id.Contains("freighter", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenByDescending(s => s.ShipStatus?.Propulsion?.TheoreticalDeltaVMPerSecond ?? 0.0)
                    .FirstOrDefault()
                : null;
            chosenShipId = (preferred ?? pool)?.Id;
        }

        if (chosenShipId is null || nextBodyId is null)
        {
            lock (gate)
            {
                if (operationMissions.TryGetValue(mission.MissionId, out var latest))
                    operationMissions[mission.MissionId] = latest with { StatusMessage = $"Awaiting available survey spacecraft for {nextBodyName ?? nextBodyId}." };
            }
            return;
        }

        // Dispatch a real 2-step queue: Fly to next unsurveyed body -> 24h Orbital Detailed Survey!
        var steps = new List<QueuedOrderStep>
        {
            new(
                StepId: "",
                Action: OrderStepActionKind.OrbitalCourseTransit,
                Label: $"Fly to {nextBodyName ?? nextBodyId}",
                SystemId: mission.SystemId,
                BodyId: nextBodyId,
                ArrivalKind: "approach",
                RoutePreference: mission.RoutePreference),
            new(
                StepId: "",
                Action: OrderStepActionKind.SurveyBody,
                Label: $"Detailed Survey: {nextBodyName ?? nextBodyId}",
                SystemId: mission.SystemId,
                BodyId: nextBodyId),
        };

        var q = CreateOrderQueue(
            ownerId: mission.OwnerId,
            assetId: chosenShipId,
            systemId: mission.SystemId,
            bodyId: nextBodyId,
            parentMissionId: mission.MissionId,
            organizationName: mission.OrganizationName,
            repeatQueue: false,
            notificationPolicy: mission.NotificationPolicy,
            steps: steps,
            surveyPacks: surveyPacks);

        lock (gate)
        {
            if (operationMissions.TryGetValue(mission.MissionId, out var latest))
            {
                operationMissions[mission.MissionId] = latest with
                {
                    ProgressFraction = totalSolidCount > 0 ? (double)surveyedCount / totalSolidCount : 0.0,
                    BoundOrderRefs = latest.BoundOrderRefs.Contains($"queue:{q.QueueId}") ? latest.BoundOrderRefs : latest.BoundOrderRefs.Add($"queue:{q.QueueId}"),
                    StatusMessage = $"Dispatched {q.AssetName} to survey {nextBodyName ?? nextBodyId} ({surveyedCount}/{totalSolidCount} complete).",
                };
            }
        }
    }

    private void BindOrbitalFreightMission(OperationMission mission, PlanetarySurveyPacks? surveyPacks)
    {
        if (string.IsNullOrWhiteSpace(mission.OriginFacilityId)
            || string.IsNullOrWhiteSpace(mission.OrbitalDestinationFacilityId)
            || string.IsNullOrWhiteSpace(mission.CommodityId))
            return;

        var sysId = SystemId.Parse(mission.SystemId);
        string? chosenFreighterId = null;
        string? originBodyId = null;
        string? destBodyId = null;

        lock (gate)
        {
            if (assetOrderQueues.Values.Any(q =>
                string.Equals(q.ParentMissionId, mission.MissionId, StringComparison.Ordinal)
                && q.State == OperationLifecycleState.Active))
            {
                return;
            }

            if (!economicFacilities.TryGetValue(mission.OriginFacilityId, out var oFac)
                || !economicFacilities.TryGetValue(mission.OrbitalDestinationFacilityId, out var dFac))
                return;
            originBodyId = oFac.BodyId;
            destBodyId = dFac.BodyId;

            var busyShipIds = assetOrderQueues.Values
                .Where(q => q.State == OperationLifecycleState.Active)
                .Select(q => q.AssetId)
                .ToHashSet(StringComparer.Ordinal);

            var ships = simulation.CaptureSystemSpacecraftTelemetry(sysId);
            var candidate = ships.FirstOrDefault(s =>
                !busyShipIds.Contains(s.Id)
                && (mission.AssignedAssetIds.Contains(s.Id, StringComparer.Ordinal)
                    || (mission.AllowPoolDispatch && (spacecraftCargo.ContainsKey(s.Id)
                        || s.Id.Contains("freighter", StringComparison.OrdinalIgnoreCase)
                        || s.Name.Contains("Clipper", StringComparison.OrdinalIgnoreCase)))));
            chosenFreighterId = candidate?.Id;
        }

        if (chosenFreighterId is null || originBodyId is null || destBodyId is null)
        {
            lock (gate)
            {
                if (operationMissions.TryGetValue(mission.MissionId, out var latest))
                    operationMissions[mission.MissionId] = latest with { StatusMessage = "Awaiting idle orbital freighter for multi-leg route." };
            }
            return;
        }

        var mass = Math.Max(1_000.0, mission.TargetMassKg);
        var steps = new List<QueuedOrderStep>
        {
            new("", OrderStepActionKind.OrbitalCourseTransit, $"Transit to {originBodyId}", mission.SystemId, BodyId: originBodyId, ArrivalKind: "approach", RoutePreference: mission.RoutePreference),
            new("", OrderStepActionKind.DockAtFacility, $"Dock at {FacilityNameLocked(mission.OriginFacilityId)}", mission.SystemId, BodyId: originBodyId, DestinationFacilityId: mission.OriginFacilityId),
            new("", OrderStepActionKind.RefuelAndService, "Refuel at Origin Dock", mission.SystemId, BodyId: originBodyId, DestinationFacilityId: mission.OriginFacilityId),
            new("", OrderStepActionKind.LoadCargo, $"Load {mass / 1000.0:F0} t {mission.CommodityId}", mission.SystemId, BodyId: originBodyId, OriginFacilityId: mission.OriginFacilityId, CommodityId: mission.CommodityId, QuantityKg: mass),
            new("", OrderStepActionKind.OrbitalCourseTransit, $"Transit to {destBodyId}", mission.SystemId, BodyId: destBodyId, ArrivalKind: "approach", RoutePreference: mission.RoutePreference),
            new("", OrderStepActionKind.DockAtFacility, $"Dock at {FacilityNameLocked(mission.OrbitalDestinationFacilityId)}", mission.SystemId, BodyId: destBodyId, DestinationFacilityId: mission.OrbitalDestinationFacilityId),
            new("", OrderStepActionKind.UnloadCargo, $"Unload {mission.CommodityId}", mission.SystemId, BodyId: destBodyId, DestinationFacilityId: mission.OrbitalDestinationFacilityId, CommodityId: mission.CommodityId, QuantityKg: mass),
        };

        var q = CreateOrderQueue(
            ownerId: mission.OwnerId,
            assetId: chosenFreighterId,
            systemId: mission.SystemId,
            bodyId: originBodyId,
            parentMissionId: mission.MissionId,
            organizationName: mission.OrganizationName,
            repeatQueue: true,
            notificationPolicy: mission.NotificationPolicy,
            steps: steps,
            surveyPacks: surveyPacks);

        lock (gate)
        {
            if (operationMissions.TryGetValue(mission.MissionId, out var latest))
            {
                operationMissions[mission.MissionId] = latest with
                {
                    BoundOrderRefs = latest.BoundOrderRefs.Add($"queue:{q.QueueId}"),
                    StatusMessage = $"Assigned {q.AssetName} to repeating 7-step orbital freight loop.",
                };
            }
        }
    }

    private void AppendSpacecraftToRegisterLocked(ImmutableArray<UnifiedRegisterEntry>.Builder rows)
    {
        foreach (var sysId in simulation.ActiveSystemIds)
        {
            var telemetry = simulation.CaptureSystemSpacecraftTelemetry(sysId);
            foreach (var ship in telemetry)
            {
                var fp = ship.FlightPlan;
                var destId = ship.ShipStatus?.DestinationId;
                var inFlight = fp is not null || destId is not null;
                spacecraftCargo.TryGetValue(ship.Id, out var cargoRec);
                var dockedLabel = cargoRec?.DockedFacilityId is { } df ? $"Docked at {FacilityNameLocked(df)}" : null;

                var summary = fp is not null
                    ? $"Course to {destId ?? "destination"} ({fp.ArrivalKind}) · {ship.ShipStatus?.SpeedKmPerSecond:F1} km/s"
                    : dockedLabel ?? $"{ship.ShipStatus?.Status ?? "Coasting"} · {ship.ShipStatus?.SpeedKmPerSecond:F1} km/s";
                var progress = 0.0;
                if (fp is not null && fp.ArrivalTicks > fp.StartTicks)
                    progress = Math.Clamp((double)(simulation.AtTicks - fp.StartTicks) / (fp.ArrivalTicks - fp.StartTicks), 0.0, 1.0);

                rows.Add(new UnifiedRegisterEntry(
                    EntryId: $"ship:{sysId.Value}:{ship.Id}",
                    Tier: "DirectOrder",
                    DomainKind: ship.SolarSail is not null ? "Solar Sailcraft" : ship.ShipStatus?.ElectricDrive is not null ? "Fission-Electric" : "Spacecraft",
                    Title: inFlight ? $"{ship.Name} → {destId ?? "Course"}" : dockedLabel is not null ? $"{ship.Name} ({dockedLabel})" : $"{ship.Name} (Orbital Standby)",
                    OrganizationName: "Fleet Navigation",
                    State: inFlight ? "Active" : "Standby",
                    SystemId: sysId.Value,
                    BodyId: destId,
                    EntityId: ship.Id,
                    EntityLabel: ship.Name,
                    ParentId: null,
                    Priority: inFlight ? 3 : 6,
                    ProgressFraction: progress,
                    StartedAtTicks: fp?.StartTicks,
                    EstimatedEndTicks: fp?.ArrivalTicks,
                    StatusSummary: summary,
                    IsBlocked: false));
            }
        }
    }
}
