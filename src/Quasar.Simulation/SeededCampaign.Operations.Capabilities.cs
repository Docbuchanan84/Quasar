using System.Collections.Immutable;

namespace Quasar.Simulation;

public sealed partial class SeededCampaign
{
    /// <summary>
    /// Computes the live, physics-derived capability profile and context-sensitive order actions
    /// for a specific actor entity (Spacecraft, Planetary Vehicle, or Economic Facility) and optional target.
    /// </summary>
    public EntityCapabilityProfile GetEntityCapabilityProfile(
        string observerId,
        bool isOmniscient,
        string assetId,
        string? targetId = null)
    {
        if (string.IsNullOrWhiteSpace(assetId))
            throw new ArgumentException("Asset ID is required.");

        lock (gate)
        {
            // 1. Check Planetary Entity (Cargo Rover/Ship/Aircraft, Tank, Warship, Submarine, Aircraft, Stationary Facility Entity)
            if (planetaryEntities.TryGetValue(assetId, out var pe))
            {
                if (!isOmniscient && !string.Equals(pe.EffectiveOwnerId, observerId, StringComparison.Ordinal))
                    throw new KeyNotFoundException($"Entity '{assetId}' is not owned by this observer.");

                // If this planetary entity also hosts an EconomicFacility, inspect it as a facility!
                if (economicFacilities.TryGetValue(assetId, out var hostedFac))
                    return BuildFacilityCapabilityProfileLocked(hostedFac, targetId);

                return BuildPlanetaryEntityCapabilityProfileLocked(pe, targetId);
            }

            // 2. Check Economic Facility (including Orbital Stations like authored/sol/station-staryard)
            if (economicFacilities.TryGetValue(assetId, out var fac))
            {
                if (!isOmniscient && !string.Equals(fac.OwnerId, observerId, StringComparison.Ordinal))
                    throw new KeyNotFoundException($"Facility '{assetId}' is not owned by this observer.");
                return BuildFacilityCapabilityProfileLocked(fac, targetId);
            }

            // 3. Check Spacecraft in any active system!
            foreach (var sysId in simulation.ActiveSystemIds)
            {
                var telemetryList = simulation.CaptureSystemSpacecraftTelemetry(sysId);
                var ship = telemetryList.FirstOrDefault(t => string.Equals(t.Id, assetId, StringComparison.Ordinal));
                if (ship is not null)
                    return BuildSpacecraftCapabilityProfileLocked(sysId, ship, targetId);
            }

            throw new KeyNotFoundException($"Entity '{assetId}' was not found in active campaign state.");
        }
    }

    private EntityCapabilityProfile BuildSpacecraftCapabilityProfileLocked(
        SystemId sysId,
        SpacecraftTelemetry ship,
        string? targetId)
    {
        var caps = ImmutableArray.CreateBuilder<EntityCapabilityTag>();
        var actions = ImmutableArray.CreateBuilder<ContextualOrderAction>();

        var canPlot = ship.Navigation?.CanPlot ?? false;
        var hasSail = ship.SolarSail is not null;
        var hasElectric = ship.ShipStatus?.ElectricDrive is not null;
        var hasTorch = ship.ShipStatus?.Propulsion is not null;

        if (hasTorch)
        {
            var prop = ship.ShipStatus!.Propulsion!;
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
        var maxCargo = cargoRec?.CargoHold.Capacities.Sum(c => c.MaxMassKg) ?? 0.0;
        var curCargo = cargoRec?.CargoHold.Stocks.Sum(s => s.StoredKg) ?? 0.0;
        var isDocked = !string.IsNullOrWhiteSpace(cargoRec?.DockedFacilityId);

        if (cargoRec is not null && maxCargo > 0)
        {
            caps.Add(new("orbital-cargo", $"Orbital Cargo Hold ({maxCargo / 1000.0:F0} t)",
                isDocked ? $"Docked at {FacilityNameLocked(cargoRec.DockedFacilityId)} ({curCargo / 1000.0:F1} t aboard)" : $"{curCargo / 1000.0:F1} t aboard (undocked)"));
        }

        caps.Add(new("orbital-sensors", "Orbital Reconnaissance & Survey", "Can execute orbital resource scans upon arriving at a celestial body."));

        // Gather valid orbital destinations in this star system.
        ImmutableArray<string> destIds = [];
        if (simulation.TryGetDefinition(sysId, out var def) && def is not null)
        {
            destIds = [.. def.Catalogue.Bodies.Values
                .Where(b => b.Kind != CelestialBodyKind.Star)
                .OrderBy(b => b.Name, StringComparer.Ordinal)
                .Select(b => b.Id)];
        }

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.OrbitalCourseTransit,
            Label: "Plot & Fly Orbital Course",
            Description: targetId is not null
                ? $"Compute and execute a verified finite-burn trajectory to '{targetId}'."
                : "Compute and execute a verified finite-burn trajectory to any body or station in this system.",
            RequiredCapability: "orbital-propulsion",
            Available: canPlot,
            UnavailableReason: canPlot ? null : "Spacecraft has no active propulsion planner.",
            RequiresDestinationBody: true,
            SuggestedDestinationIds: destIds));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.SurveyBody,
            Label: "Conduct Orbital Resource Survey",
            Description: "Run a detailed orbital survey scan on a celestial body to map surface and subsurface deposits.",
            RequiredCapability: "orbital-sensors",
            Available: true,
            RequiresDestinationBody: true,
            SuggestedDestinationIds: destIds));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.LoadCargo,
            Label: "Load Orbital Cargo",
            Description: isDocked
                ? $"Load conserved cargo from docked station '{FacilityNameLocked(cargoRec!.DockedFacilityId)}' into ship hold."
                : "Requires an orbital cargo hold and docking at an Orbital Dock.",
            RequiredCapability: "orbital-cargo",
            Available: cargoRec is not null && isDocked,
            UnavailableReason: cargoRec is null
                ? "Vessel has no orbital cargo hold installed."
                : !isDocked
                    ? "Vessel must be docked at an Orbital Dock before loading cargo."
                    : null,
            RequiresCommodity: true,
            RequiresQuantity: true));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.UnloadCargo,
            Label: "Unload Orbital Cargo",
            Description: isDocked
                ? $"Unload cargo aboard into docked station '{FacilityNameLocked(cargoRec!.DockedFacilityId)}'."
                : "Requires an orbital cargo hold and docking at an Orbital Dock.",
            RequiredCapability: "orbital-cargo",
            Available: cargoRec is not null && isDocked && curCargo > 1e-3,
            UnavailableReason: cargoRec is null
                ? "Vessel has no orbital cargo hold installed."
                : !isDocked
                    ? "Vessel must be docked at an Orbital Dock before unloading."
                    : curCargo <= 1e-3
                        ? "Cargo hold is currently empty."
                        : null,
            RequiresCommodity: true,
            RequiresQuantity: true));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.RefuelAndService,
            Label: "Refuel from Orbital Dock",
            Description: isDocked
                ? $"Top up reaction mass from '{FacilityNameLocked(cargoRec!.DockedFacilityId)}'."
                : "Dock at an Orbital Dock with Refined Propellant to refuel.",
            RequiredCapability: "orbital-propulsion",
            Available: hasTorch && isDocked,
            UnavailableReason: !hasTorch
                ? "Solar sails / non-tank drives do not refuel propellant tanks."
                : !isDocked
                    ? "Dock at an Orbital Dock first."
                    : null,
            RequiresDuration: false));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.WaitDuration,
            Label: "Hold Orbit / Station-Keeping",
            Description: "Hold current orbit for a timed window before executing the next queued order.",
            RequiredCapability: "orbital-propulsion",
            Available: true,
            RequiresDuration: true));

        var destName = ship.ShipStatus?.DestinationId ?? "target";
        var statusText = ship.FlightPlan is not null
            ? $"En route to {destName} ({ship.ShipStatus?.Status ?? "Transit"})"
            : ship.ShipStatus?.Status ?? "Coasting";

        return new EntityCapabilityProfile(
            AssetId: ship.Id,
            AssetName: ship.Name,
            AssetKind: hasSail ? "Solar Sailcraft" : hasElectric ? "Fission-Electric Ship" : cargoRec is not null ? "Orbital Freighter" : "Torch Spacecraft",
            SystemId: sysId.Value,
            BodyId: null,
            CurrentStatus: statusText,
            MaxCargoMassKg: maxCargo,
            CurrentCargoMassKg: Math.Round(curCargo, 1),
            Capabilities: caps.ToImmutable(),
            ContextualActions: actions.ToImmutable());
    }

    private EntityCapabilityProfile BuildPlanetaryEntityCapabilityProfileLocked(
        ScopedPlanetaryEntityRecord pe,
        string? targetId)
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
                $"{curCargo / 1000.0:F1} / {holdSpec.MaxMassKg / 1000.0:F0} t aboard · {holdSpec.TransferRateKgPerSecond:F0} kg/s transfer"));
        }

        var bodyFacs = economicFacilities.Values
            .Where(f => string.Equals(f.SystemId, pe.SystemId, StringComparison.Ordinal)
                && string.Equals(f.BodyId, pe.BodyId, StringComparison.Ordinal))
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => f.FacilityId)
            .ToImmutableArray();

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.MoveToCoordinates,
            Label: targetId is not null ? $"Transit to {FacilityNameLocked(targetId)}" : $"Transit ({mob.Domain} Route)",
            Description: "Plan and execute a terrain/environment-validated A* planetary route to a facility or coordinates.",
            RequiredCapability: $"mobility-{mob.Domain.ToString().ToLowerInvariant()}",
            Available: mob.IsMobile,
            UnavailableReason: mob.IsMobile ? null : "Stationary entities cannot move.",
            RequiresDestinationFacility: true,
            RequiresCoordinates: true,
            SuggestedDestinationIds: bodyFacs));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.HaulCommodity,
            Label: "Haul Conserved Cargo",
            Description: "Drive to origin facility, load conserved cargo into hold, haul to destination facility, and unload.",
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
            Action: OrderStepActionKind.LoadCargo,
            Label: "Load Cargo at Facility",
            Description: "Transfer conserved cargo from a facility's inventory into this carrier's cargo hold.",
            RequiredCapability: "cargo-transport",
            Available: holdSpec is not null && bodyFacs.Length >= 1,
            UnavailableReason: holdSpec is null ? $"{pe.Label} has no cargo hold." : "No facility on this body.",
            RequiresOriginFacility: true,
            RequiresCommodity: true,
            RequiresQuantity: true,
            SuggestedDestinationIds: bodyFacs));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.UnloadCargo,
            Label: "Unload Cargo at Facility",
            Description: "Unload cargo from this carrier's hold into a destination facility's storage.",
            RequiredCapability: "cargo-transport",
            Available: holdSpec is not null && bodyFacs.Length >= 1,
            UnavailableReason: holdSpec is null ? $"{pe.Label} has no cargo hold." : "No facility on this body.",
            RequiresDestinationFacility: true,
            RequiresCommodity: true,
            RequiresQuantity: true,
            SuggestedDestinationIds: bodyFacs));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.RefuelAndService,
            Label: "Service & Standby Check",
            Description: "Hold at base/station for inspection, recharge, or crew turnaround before next step.",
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
            ContextualActions: actions.ToImmutable());
    }

    private EntityCapabilityProfile BuildFacilityCapabilityProfileLocked(
        EconomicFacility fac,
        string? targetId)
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
                ? $"Run {supportedRecipes.Length} recipe(s) supported by this facility's installed modules."
                : "Install an operational smelting, electrolysis, refining, or fabrication module first.",
            RequiredCapability: "production",
            Available: supportedRecipes.Length > 0,
            UnavailableReason: supportedRecipes.Length > 0 ? null : $"'{fac.Name}' has no operational production modules installed.",
            RequiresRecipe: true,
            RequiresQuantity: true,
            AllowedRecipeIds: supportedRecipes));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.SurfaceToOrbitTransfer,
            Label: hasOrbitalDock ? "Launch Orbital Descent Shuttle" : "Launch Surface-to-Orbit Ascent Shuttle",
            Description: hasSpaceport
                ? "Launch conserved cargo from this spaceport pad to an Orbital Dock (consumes Δv propellant)."
                : hasOrbitalDock
                    ? "Send conserved cargo from this Orbital Dock down to a surface Spaceport Pad."
                    : "Requires an operational Spaceport Pad or Orbital Dock module.",
            RequiredCapability: hasOrbitalDock ? ProductionCatalog.CapOrbitalDock : ProductionCatalog.CapSpaceportPad,
            Available: (hasSpaceport && orbitalDocks.Length > 0) || (hasOrbitalDock && surfacePads.Length > 0),
            UnavailableReason: !(hasSpaceport || hasOrbitalDock)
                ? $"'{fac.Name}' lacks an operational Spaceport Pad or Orbital Dock module."
                : "No counterpart orbital dock or surface spaceport pad available in this system.",
            RequiresDestinationFacility: true,
            RequiresCommodity: true,
            RequiresQuantity: true,
            SuggestedDestinationIds: hasOrbitalDock ? surfacePads : orbitalDocks));

        actions.Add(new ContextualOrderAction(
            Action: OrderStepActionKind.WaitDuration,
            Label: "Hold / Delay Queue Step",
            Description: "Wait a scheduled interval before triggering the next facility order.",
            RequiredCapability: "facility-control",
            Available: true,
            RequiresDuration: true));

        var flow = EconomicSimulationEngine.SolveFlow(fac);
        var maxStorage = fac.Inventory.Capacities.Sum(c => c.MaxMassKg);
        var curStorage = fac.Inventory.Stocks.Sum(s => s.StoredKg);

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
            ContextualActions: actions.ToImmutable());
    }

    // =========================================================================
    // Real Physical Domain Executors (No Stubs for Existing Quasar Systems!)
    // =========================================================================

    private (string? BoundRef, long? CompletesAt, string StatusMessage) TryExecuteOrbitalCourseStep(
        AssetOrderQueue queue,
        QueuedOrderStep step)
    {
        var destBodyId = step.BodyId ?? step.DestinationFacilityId;
        if (string.IsNullOrWhiteSpace(destBodyId))
            return (null, checked(simulation.AtTicks + TimeSpan.TicksPerHour), "No orbital destination selected.");

        // Normalize orbital facility ID ("authored/sol/station-staryard" -> "station-staryard").
        if (destBodyId.Contains('/', StringComparison.Ordinal))
            destBodyId = destBodyId[(destBodyId.LastIndexOf('/') + 1)..];

        try
        {
            var sysId = SystemId.Parse(queue.SystemId);
            var arrivalKind = string.IsNullOrWhiteSpace(step.ArrivalKind) ? "approach" : step.ArrivalKind.Trim();
            var order = new DestinationOrder(queue.AssetId, destBodyId, arrivalKind);
            var capture = simulation.CaptureDestinationOrder(sysId, order);
            var routes = capture(CancellationToken.None);
            var chosen = routes.Efficient ?? routes.Fastest ?? routes.Direct ?? routes.Tuned;
            if (chosen is null)
            {
                var reason = routes.Reasons.Length > 0 ? routes.Reasons[0] : "No feasible trajectory found.";
                return (null, checked(simulation.AtTicks + TimeSpan.TicksPerHour), $"Course infeasible: {reason}");
            }

            chosen.Commit();
            var eta = long.TryParse(chosen.Trajectory.ArrivalTicks, out var parsedEta)
                ? parsedEta
                : checked(simulation.AtTicks + (long)Math.Max(60.0, chosen.Trajectory.TravelSeconds) * TimeSpan.TicksPerSecond);
            return ($"course:{queue.SystemId}:{queue.AssetId}", eta,
                $"Committed verified orbital course to {destBodyId} (ETA {(eta - simulation.AtTicks) / (double)TimeSpan.TicksPerHour:F1} h).");
        }
        catch (Exception ex)
        {
            return (null, checked(simulation.AtTicks + TimeSpan.TicksPerHour), $"Course plotting deferred: {ex.Message}");
        }
    }

    private (string? BoundRef, long? CompletesAt, string StatusMessage) TryExecutePlanetaryMoveStep(
        AssetOrderQueue queue,
        QueuedOrderStep step,
        PlanetarySurveyPacks? surveyPacks)
    {
        var bodyId = step.BodyId ?? queue.BodyId;
        if (string.IsNullOrWhiteSpace(bodyId))
            return (null, checked(simulation.AtTicks + TimeSpan.TicksPerHour), "Body ID required for planetary transit.");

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
            return (null, checked(simulation.AtTicks + TimeSpan.TicksPerHour), "Specify a destination facility or lat/lon coordinates.");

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
            return (null, checked(simulation.AtTicks + TimeSpan.TicksPerHour), $"Planetary routing failed: {ex.Message}");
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
            return (null, checked(simulation.AtTicks + TimeSpan.TicksPerHour), "Surface-to-orbit transfer requires origin, destination, and commodity.");

        EconomicFacility? originFac;
        EconomicFacility? destFac;
        lock (gate)
        {
            economicFacilities.TryGetValue(originId, out originFac);
            economicFacilities.TryGetValue(destId, out destFac);
        }

        if (originFac is null || destFac is null)
            return (null, checked(simulation.AtTicks + TimeSpan.TicksPerHour), "Both surface pad and orbital dock facilities must exist.");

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
            return (null, checked(simulation.AtTicks + TimeSpan.TicksPerHour), $"Spaceport launch deferred: {ex.Message}");
        }
    }

    private (string? BoundRef, long? CompletesAt, string StatusMessage) TryExecuteDirectCargoStep(
        AssetOrderQueue queue,
        QueuedOrderStep step,
        bool isLoad)
    {
        if (string.IsNullOrWhiteSpace(step.CommodityId))
            return (null, checked(simulation.AtTicks + 300L * TimeSpan.TicksPerSecond), "Commodity required for cargo transfer.");

        var mass = Math.Max(100.0, step.QuantityKg);
        var now = simulation.AtTicks;

        // 1. Spacecraft docked cargo transfer
        lock (gate)
        {
            if (spacecraftCargo.TryGetValue(queue.AssetId, out var shipCargo))
            {
                if (string.IsNullOrWhiteSpace(shipCargo.DockedFacilityId))
                    return (null, checked(now + TimeSpan.TicksPerHour), "Spacecraft must be docked at an Orbital Dock for cargo transfer.");
                if (!economicFacilities.TryGetValue(shipCargo.DockedFacilityId, out var dockFac))
                    return (null, checked(now + TimeSpan.TicksPerHour), "Docked orbital facility not found.");

                if (isLoad)
                {
                    var (nextDockInv, nextHold, movedKg) = LocationInventory.Transfer(
                        dockFac.Inventory, shipCargo.CargoHold, step.CommodityId, mass, allowPartial: true);
                    if (movedKg <= 1e-3)
                        return (null, checked(now + TimeSpan.TicksPerHour), $"No transferable {step.CommodityId} at {dockFac.Name}.");
                    economicFacilities[dockFac.FacilityId] = dockFac with { Inventory = nextDockInv };
                    spacecraftCargo[queue.AssetId] = shipCargo with { CargoHold = nextHold };
                    return (null, checked(now + 600L * TimeSpan.TicksPerSecond), $"Loaded {movedKg / 1000.0:F1} t {step.CommodityId} from {dockFac.Name}.");
                }
                else
                {
                    var (nextHold, nextDockInv, movedKg) = LocationInventory.Transfer(
                        shipCargo.CargoHold, dockFac.Inventory, step.CommodityId, mass, allowPartial: true);
                    if (movedKg <= 1e-3)
                        return (null, checked(now + 300L * TimeSpan.TicksPerSecond), $"No {step.CommodityId} aboard (or dock full).");
                    spacecraftCargo[queue.AssetId] = shipCargo with { CargoHold = nextHold };
                    economicFacilities[dockFac.FacilityId] = dockFac with { Inventory = nextDockInv };
                    return (null, checked(now + 600L * TimeSpan.TicksPerSecond), $"Unloaded {movedKg / 1000.0:F1} t {step.CommodityId} into {dockFac.Name}.");
                }
            }

            // 2. Planetary carrier direct load/unload at target facility
            var facId = isLoad ? step.OriginFacilityId : step.DestinationFacilityId;
            if (!string.IsNullOrWhiteSpace(facId)
                && planetaryEntities.TryGetValue(queue.AssetId, out var carrier)
                && carrier.CargoHold is not null
                && economicFacilities.TryGetValue(facId, out var fac))
            {
                if (isLoad)
                {
                    var (nextFacInv, nextHold, movedKg) = LocationInventory.Transfer(
                        fac.Inventory, carrier.CargoHold, step.CommodityId, mass, allowPartial: true);
                    if (movedKg <= 1e-3)
                        return (null, checked(now + TimeSpan.TicksPerHour), $"No transferable {step.CommodityId} at '{fac.Name}'.");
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
                        return (null, checked(now + 300L * TimeSpan.TicksPerSecond), $"No {step.CommodityId} aboard {carrier.Label} (or destination full).");
                    planetaryEntities[carrier.Id] = carrier with { CargoHold = nextHold };
                    IndexBodyEntityLocked(planetaryEntities[carrier.Id]);
                    economicFacilities[fac.FacilityId] = fac with { Inventory = nextFacInv };
                    ScheduleFacilityLocked(economicFacilities[fac.FacilityId]);
                    return (null, checked(now + 300L * TimeSpan.TicksPerSecond), $"Unloaded {movedKg / 1000.0:F1} t {step.CommodityId} into {fac.Name}.");
                }
            }
        }

        return (null, checked(now + 600L * TimeSpan.TicksPerSecond), "Direct cargo transfer requires a valid carrier and facility.");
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
                var summary = fp is not null
                    ? $"Course to {destId ?? "destination"} ({fp.ArrivalKind}) · {ship.ShipStatus?.SpeedKmPerSecond:F1} km/s"
                    : $"{ship.ShipStatus?.Status ?? "Coasting"} · {ship.ShipStatus?.SpeedKmPerSecond:F1} km/s";
                var progress = 0.0;
                if (fp is not null && fp.ArrivalTicks > fp.StartTicks)
                    progress = Math.Clamp((double)(simulation.AtTicks - fp.StartTicks) / (fp.ArrivalTicks - fp.StartTicks), 0.0, 1.0);

                rows.Add(new UnifiedRegisterEntry(
                    EntryId: $"ship:{sysId.Value}:{ship.Id}",
                    Tier: "DirectOrder",
                    DomainKind: ship.SolarSail is not null ? "Solar Sailcraft" : ship.ShipStatus?.ElectricDrive is not null ? "Fission-Electric" : "Spacecraft",
                    Title: inFlight ? $"{ship.Name} → {destId ?? "Course"}" : $"{ship.Name} (Orbital Standby)",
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
