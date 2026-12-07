using System.Collections.Immutable;

namespace Quasar.Simulation;

public sealed partial class SeededCampaign
{
    private const long ResupplyCheckIntervalTicks = TimeSpan.TicksPerHour / 2; // 30 min check cadence when armed
    private const double OrbitalDockProximityKm = 500_000.0;

    private static double DockingProximityFor(TransportDomain domain) => domain switch
    {
        TransportDomain.OceanSurface => SeaDockingProximityKm,
        TransportDomain.Atmospheric => AirDockingProximityKm,
        _ => LandDockingProximityKm,
    };

    private static bool FacilityHasOperationalCapability(EconomicFacility facility, string capabilityTag)
    {
        if (facility.OperationalState != FacilityOperationalState.Operational || facility.Modules.IsDefaultOrEmpty)
            return false;
        foreach (var mod in facility.Modules)
        {
            if (mod.State != FacilityOperationalState.Operational || !mod.Enabled)
                continue;
            if (ProductionCatalog.TryGetBlueprint(mod.BlueprintId, out var bp)
                && !bp.CapabilityTags.IsDefaultOrEmpty
                && bp.CapabilityTags.Contains(capabilityTag))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Resolves a valid approach point for maritime or aerial carriers targeting a land-based facility
    /// (e.g. offshore deep-water berth adjacent to a coastal SeaportTerminal for a CargoShip).
    /// </summary>
    private static GeodeticPosition ResolveCarrierApproachPoint(
        ScopedPlanetaryEntityRecord carrier,
        PlanetaryGeography.PlanetaryWorld world,
        GeodeticPosition facilityLoc,
        double radiusKm)
    {
        if (carrier.EffectiveMobility.Domain == PlanetaryPlacementDomain.LandSurface)
            return facilityLoc;

        if (carrier.EffectiveMobility.Domain == PlanetaryPlacementDomain.Atmospheric)
        {
            var cruiseHeight = carrier.TargetAltitudeKm ?? Math.Max(carrier.Location.HeightKm, 2.0);
            return facilityLoc with { HeightKm = cruiseHeight };
        }

        // Maritime CargoShip: if the facility sits on coastal land, find the closest navigable ocean point within SeaDockingProximityKm.
        var direct = PlanetaryEnvironmentalMobility.EvaluateAt(world, carrier.EffectiveMobility, carrier.Dimensions, facilityLoc, 0, null);
        if (direct.IsTraversable)
            return facilityLoc;

        var latDeg = double.RadiansToDegrees(facilityLoc.LatitudeRadians);
        var lonDeg = double.RadiansToDegrees(facilityLoc.LongitudeRadians);
        var kmPerDeg = Math.PI * radiusKm / 180.0;
        var cosLat = Math.Max(0.15, Math.Cos(facilityLoc.LatitudeRadians));

        double[] radiiKm = [3.0, 7.0, 14.0, 22.0, 28.0];
        foreach (var rKm in radiiKm)
        {
            var dLat = rKm / kmPerDeg;
            var dLon = rKm / (kmPerDeg * cosLat);
            for (var i = 0; i < 16; i++)
            {
                var angle = i * (2.0 * Math.PI / 16.0);
                var cand = PlanetaryCoordinates.Normalize(new(
                    double.DegreesToRadians(Math.Clamp(latDeg + Math.Sin(angle) * dLat, -89.0, 89.0)),
                    double.DegreesToRadians(lonDeg + Math.Cos(angle) * dLon),
                    0));
                var eval = PlanetaryEnvironmentalMobility.EvaluateAt(world, carrier.EffectiveMobility, carrier.Dimensions, cand, 0, null);
                if (eval.IsTraversable)
                    return cand;
            }
        }
        return facilityLoc;
    }

    // =========================================================================
    // Continuous Short-Range Infrastructure (Pipelines & Conveyors)
    // =========================================================================

    private void RescheduleContinuousLinksForFacilityLocked(string facilityId)
    {
        foreach (var link in infrastructureLinks.Values)
        {
            if (link.Kind is InfrastructureLinkKind.Pipeline or InfrastructureLinkKind.Conveyor
                && (string.Equals(link.FromFacilityId, facilityId, StringComparison.Ordinal)
                    || string.Equals(link.ToFacilityId, facilityId, StringComparison.Ordinal)))
            {
                ScheduleContinuousLinkLocked(link);
            }
        }
    }

    private void ScheduleContinuousLinkLocked(InfrastructureLink link)
    {
        if (link.Kind is not (InfrastructureLinkKind.Pipeline or InfrastructureLinkKind.Conveyor)
            || string.IsNullOrWhiteSpace(link.CommodityId)
            || link.ThroughputKgPerSecond <= 0)
        {
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.ContinuousLink, link.LinkId, null);
            return;
        }

        if (!economicFacilities.TryGetValue(link.FromFacilityId, out var fromFac)
            || !economicFacilities.TryGetValue(link.ToFacilityId, out var toFac))
        {
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.ContinuousLink, link.LinkId, null);
            return;
        }

        var avail = fromFac.Inventory.AvailableKg(link.CommodityId);
        var room = toFac.Inventory.MaxDepositableKg(link.CommodityId);
        var transferable = Math.Min(avail, room);
        if (transferable <= 1e-4)
        {
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.ContinuousLink, link.LinkId, null);
            return;
        }

        var durationSec = Math.Max(1.0, Math.Ceiling(transferable / link.ThroughputKgPerSecond));
        var baseTick = Math.Max(link.LastMaterializedTicks, simulation.AtTicks);
        var nextTick = checked(baseTick + (long)(durationSec * TimeSpan.TicksPerSecond));
        ScheduleBoundaryLocked(ScheduledBoundaryDomain.ContinuousLink, link.LinkId, nextTick);
    }

    private void AdvanceDueContinuousLinks(HashSet<string> linkIds, long targetTicks)
    {
        lock (gate)
        {
            var ordered = linkIds
                .Where(id => infrastructureLinks.ContainsKey(id))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
            foreach (var linkId in ordered)
                MaterializeContinuousLinkLocked(linkId, targetTicks);
        }
    }

    private InfrastructureLink? MaterializeContinuousLinkLocked(string linkId, long atTicks)
    {
        if (!infrastructureLinks.TryGetValue(linkId, out var link))
            return null;
        if (link.Kind is not (InfrastructureLinkKind.Pipeline or InfrastructureLinkKind.Conveyor)
            || string.IsNullOrWhiteSpace(link.CommodityId)
            || link.ThroughputKgPerSecond <= 0)
            return link;

        var dtTicks = atTicks - link.LastMaterializedTicks;
        if (dtTicks <= 0)
        {
            ScheduleContinuousLinkLocked(link);
            return link;
        }

        if (!economicFacilities.TryGetValue(link.FromFacilityId, out _) || !economicFacilities.TryGetValue(link.ToFacilityId, out _))
            return link;

        SweepExtractorIntoFacilityLocked(link.FromFacilityId, atTicks);
        var fromFac = FlushFacilityLocked(link.FromFacilityId);
        var toFac = FlushFacilityLocked(link.ToFacilityId);

        var dtSeconds = dtTicks / (double)TimeSpan.TicksPerSecond;
        var maxFlowKg = link.ThroughputKgPerSecond * dtSeconds;
        var (nextFromInv, nextToInv, moved) = LocationInventory.Transfer(
            fromFac.Inventory, toFac.Inventory, link.CommodityId, maxFlowKg, fromReserved: false, allowPartial: true);

        if (moved > 1e-6)
        {
            economicFacilities[link.FromFacilityId] = fromFac with { Inventory = nextFromInv };
            var updatedTo = EconomicSimulationEngine.PullConstructionMaterials(toFac with { Inventory = nextToInv });
            economicFacilities[link.ToFacilityId] = updatedTo;
            ScheduleFacilityLocked(economicFacilities[link.FromFacilityId]);
            ScheduleFacilityLocked(updatedTo);
        }

        var updatedLink = link with
        {
            LastMaterializedTicks = atTicks,
            TotalTransferredKg = Math.Round(link.TotalTransferredKg + moved, 4),
        };
        infrastructureLinks[linkId] = updatedLink;
        ScheduleContinuousLinkLocked(updatedLink);
        return updatedLink;
    }

    /// <summary>Materializes all active pipelines/conveyors on a body up to the current clock for live UI reads.</summary>
    public void FlushBodyContinuousLinks(SystemId systemId, string localBodyId)
    {
        lock (gate)
        {
            var now = simulation.AtTicks;
            var ids = infrastructureLinks.Values
                .Where(l => string.Equals(l.SystemId, systemId.Value, StringComparison.Ordinal)
                    && string.Equals(l.BodyId, localBodyId, StringComparison.Ordinal)
                    && l.Kind is InfrastructureLinkKind.Pipeline or InfrastructureLinkKind.Conveyor)
                .Select(l => l.LinkId)
                .ToList();
            foreach (var id in ids)
                MaterializeContinuousLinkLocked(id, now);
        }
    }

    // =========================================================================
    // Explicit Surface-to-Orbit Shuttle Transfers
    // =========================================================================

    public SurfaceToOrbitEstimate EstimateSurfaceToOrbitTransfer(
        SystemSummary summary,
        string surfaceBodyId,
        double payloadMassKg,
        bool isAscent,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        var cat = InspectSystem(summary);
        if (!cat.Definition.Catalogue.Bodies.TryGetValue(surfaceBodyId, out var body))
            throw new KeyNotFoundException($"Body '{surfaceBodyId}' was not found in system '{summary.Id.Value}'.");

        var mu = cat.Definition.Catalogue.GetEnvironment(surfaceBodyId).GravitationalParameterKm3PerSecond2;
        var world = InspectBodyGeography(summary, surfaceBodyId, surveyPacks);
        var hasSolidSurface = world.Shape is { } sh && sh.SupportsGeodeticCoordinates()
            && sh.Kind is not (ReferenceSurfaceKind.AtmosphericPressureLevel or ReferenceSurfaceKind.Photosphere);
        var pressureBar = SampleRepresentativeSurfacePressureBar(world);
        return SpaceportTransferModel.Evaluate(body, hasSolidSurface, mu, pressureBar, payloadMassKg, isAscent);
    }

    private static double SampleRepresentativeSurfacePressureBar(PlanetaryGeography.PlanetaryWorld world)
    {
        var surfaceSample = world.SampleSurface(new(0, 0, 0));
        var hKm = (surfaceSample.EllipsoidHeightKm ?? 0.0) + 0.002;
        var atm = world.SampleAtmosphere(new(0, 0, hKm), surfaceSample);
        return atm.PressurePa is { } p && double.IsFinite(p) ? Math.Max(0.0, p / 100_000.0) : 0.0;
    }

    public SurfaceToOrbitTransfer LaunchSurfaceToOrbitTransfer(
        string observerId,
        SystemSummary summary,
        string surfaceBodyId,
        string surfaceFacilityId,
        string orbitalBodyId,
        string orbitalFacilityId,
        bool isAscent,
        string commodityId,
        double massKg,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        _ = EconomyMaterials.GetRequired(commodityId);
        var estimate = EstimateSurfaceToOrbitTransfer(summary, surfaceBodyId, massKg, isAscent, surveyPacks);
        if (!estimate.IsFeasible)
            throw new InvalidOperationException(estimate.Reason);

        var originFacId = isAscent ? surfaceFacilityId : orbitalFacilityId;
        var destFacId = isAscent ? orbitalFacilityId : surfaceFacilityId;

        lock (gate)
        {
            var surfaceFac = FlushFacilityLocked(surfaceFacilityId);
            var orbitalFac = FlushFacilityLocked(orbitalFacilityId);

            if (!string.Equals(surfaceFac.SystemId, summary.Id.Value, StringComparison.Ordinal)
                || !string.Equals(surfaceFac.BodyId, surfaceBodyId, StringComparison.Ordinal))
                throw new KeyNotFoundException($"Surface facility '{surfaceFacilityId}' does not exist on '{surfaceBodyId}'.");
            if (!string.Equals(orbitalFac.SystemId, summary.Id.Value, StringComparison.Ordinal)
                || !string.Equals(orbitalFac.BodyId, orbitalBodyId, StringComparison.Ordinal))
                throw new KeyNotFoundException($"Orbital facility '{orbitalFacilityId}' does not exist on '{orbitalBodyId}'.");

            if (!FacilityHasOperationalCapability(surfaceFac, ProductionCatalog.CapSpaceportPad))
                throw new InvalidOperationException($"Surface facility '{surfaceFac.Name}' requires an operational Spaceport Pad ('spaceport-pad').");
            if (!FacilityHasOperationalCapability(orbitalFac, ProductionCatalog.CapOrbitalDock))
                throw new InvalidOperationException($"Orbital facility '{orbitalFac.Name}' requires an operational Orbital Docking Bay ('orbital-dock').");

            var originFac = isAscent ? surfaceFac : orbitalFac;
            var availProp = originFac.Inventory.AvailableKg(EconomyMaterials.RefinedPropellant);
            var requiredProp = estimate.RequiredPropellantKg;

            // If transferring RefinedPropellant itself, origin must cover BOTH payload AND launch propellant!
            var neededPropTotal = string.Equals(commodityId, EconomyMaterials.RefinedPropellant, StringComparison.Ordinal)
                ? requiredProp + massKg
                : requiredProp;
            if (availProp + 1e-6 < neededPropTotal)
                throw new InvalidOperationException(
                    $"Insufficient '{EconomyMaterials.RefinedPropellant}' at '{originFac.Name}' (need {neededPropTotal:N0} kg including {requiredProp:N0} kg launch fuel, available {availProp:N0} kg).");

            var availCargo = originFac.Inventory.AvailableKg(commodityId);
            if (!string.Equals(commodityId, EconomyMaterials.RefinedPropellant, StringComparison.Ordinal) && availCargo + 1e-6 < massKg)
                throw new InvalidOperationException(
                    $"Insufficient '{commodityId}' at '{originFac.Name}' (need {massKg:N0} kg, available {availCargo:N0} kg).");

            // Atomically deduct propellant (burned during ascent/descent) and cargo (in flight).
            var nextInv = originFac.Inventory
                .Withdraw(EconomyMaterials.RefinedPropellant, requiredProp)
                .Withdraw(commodityId, massKg);
            economicFacilities[originFacId] = originFac with { Inventory = nextInv };
            ScheduleFacilityLocked(economicFacilities[originFacId]);

            var now = simulation.AtTicks;
            var arrivesAt = checked(now + (long)(estimate.DurationSeconds * TimeSpan.TicksPerSecond));
            var transferId = FormattableString.Invariant($"sto-{nextLogisticsSeq++:000000}");
            var transfer = new SurfaceToOrbitTransfer(
                transferId,
                observerId,
                summary.Id.Value,
                surfaceBodyId,
                surfaceFacilityId,
                orbitalBodyId,
                orbitalFacilityId,
                isAscent,
                commodityId,
                massKg,
                estimate.RequiredDeltaVMps,
                requiredProp,
                now,
                arrivesAt,
                SurfaceToOrbitTransferState.InTransit,
                estimate.Reason);
            surfaceToOrbitTransfers[transferId] = transfer;
            ScheduleSurfaceToOrbitTransferLocked(transfer);
            return transfer;
        }
    }

    public ImmutableArray<SurfaceToOrbitTransfer> GetSystemSurfaceToOrbitTransfers(SystemId systemId)
    {
        lock (gate)
        {
            return [.. surfaceToOrbitTransfers.Values
                .Where(t => string.Equals(t.SystemId, systemId.Value, StringComparison.Ordinal))
                .OrderBy(t => t.TransferId, StringComparer.Ordinal)];
        }
    }

    private void ScheduleSurfaceToOrbitTransferLocked(SurfaceToOrbitTransfer transfer)
    {
        long? nextTick = transfer.State switch
        {
            SurfaceToOrbitTransferState.InTransit => transfer.ArrivesAtTicks,
            SurfaceToOrbitTransferState.Blocked => checked(Math.Max(simulation.AtTicks, transfer.ArrivesAtTicks) + RepeatRetryPollTicks),
            _ => null,
        };
        ScheduleBoundaryLocked(ScheduledBoundaryDomain.SurfaceToOrbitTransfer, transfer.TransferId, nextTick);
    }

    private void AdvanceDueSurfaceToOrbitTransfers(HashSet<string> transferIds, long atTicks, List<TerrestrialEventSpec> pendingEvents)
    {
        lock (gate)
        {
            var ordered = transferIds
                .Where(id => surfaceToOrbitTransfers.ContainsKey(id))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();

            foreach (var id in ordered)
            {
                var tr = surfaceToOrbitTransfers[id];
                if (tr.State is SurfaceToOrbitTransferState.Delivered or SurfaceToOrbitTransferState.Cancelled)
                    continue;
                if (tr.State == SurfaceToOrbitTransferState.InTransit && atTicks < tr.ArrivesAtTicks)
                {
                    ScheduleSurfaceToOrbitTransferLocked(tr);
                    continue;
                }

                var destFacId = tr.IsAscent ? tr.OrbitalFacilityId : tr.SurfaceFacilityId;
                var destBodyId = tr.IsAscent ? tr.OrbitalBodyId : tr.SurfaceBodyId;
                if (!economicFacilities.ContainsKey(destFacId))
                {
                    var blocked = tr with
                    {
                        State = SurfaceToOrbitTransferState.Blocked,
                        StatusMessage = "Destination terminal no longer exists; cargo held in orbit.",
                    };
                    surfaceToOrbitTransfers[id] = blocked;
                    ScheduleBoundaryLocked(ScheduledBoundaryDomain.SurfaceToOrbitTransfer, id, null);
                    continue;
                }

                var destFac = FlushFacilityLocked(destFacId);
                var (nextInv, deposited) = destFac.Inventory.Deposit(tr.CommodityId, tr.MassKg, allowPartial: true);
                if (deposited > 1e-6)
                {
                    var updatedDest = EconomicSimulationEngine.PullConstructionMaterials(destFac with { Inventory = nextInv });
                    economicFacilities[destFacId] = updatedDest;
                    ScheduleFacilityLocked(updatedDest);
                    RescheduleContinuousLinksForFacilityLocked(destFacId);
                }

                var remaining = Math.Max(0.0, tr.MassKg - deposited);
                if (remaining > 1e-4)
                {
                    var blocked = tr with
                    {
                        MassKg = remaining,
                        State = SurfaceToOrbitTransferState.Blocked,
                        ArrivesAtTicks = atTicks,
                        StatusMessage = $"Destination '{destFac.Name}' storage full; {remaining:N0} kg {tr.CommodityId} held in shuttle bay.",
                    };
                    surfaceToOrbitTransfers[id] = blocked;
                    ScheduleSurfaceToOrbitTransferLocked(blocked);
                    pendingEvents.Add(new(tr.SystemId, destBodyId, id, atTicks, EventSpaceportTransferBlocked,
                        blocked.StatusMessage!, ShouldInterrupt: false));
                }
                else
                {
                    var delivered = tr with
                    {
                        State = SurfaceToOrbitTransferState.Delivered,
                        StatusMessage = $"Delivered {tr.MassKg:N0} kg {tr.CommodityId} to '{destFac.Name}'.",
                    };
                    surfaceToOrbitTransfers[id] = delivered;
                    ScheduleSurfaceToOrbitTransferLocked(delivered);
                    pendingEvents.Add(new(tr.SystemId, destBodyId, id, atTicks, EventSpaceportTransferDelivered,
                        delivered.StatusMessage!, ShouldInterrupt: false));
                }
            }
        }
    }

    // =========================================================================
    // Orbital Freighter Docking, Cargo Transfer (Δv Coupled) & Real Refueling
    // =========================================================================

    public SpacecraftCargoRecord GetOrCreateSpacecraftCargo(string observerId, SystemId systemId, string shipId)
    {
        lock (gate)
            return GetOrCreateSpacecraftCargoLocked(observerId, systemId, shipId);
    }

    public ImmutableArray<SpacecraftCargoRecord> GetSystemSpacecraftCargo(SystemId systemId)
    {
        lock (gate)
        {
            return [.. spacecraftCargo.Values
                .Where(c => string.Equals(c.SystemId, systemId.Value, StringComparison.Ordinal))
                .OrderBy(c => c.ShipId, StringComparer.Ordinal)];
        }
    }

    private SpacecraftCargoRecord GetOrCreateSpacecraftCargoLocked(string observerId, SystemId systemId, string shipId)
    {
        if (spacecraftCargo.TryGetValue(shipId, out var existing))
            return existing;

        var spec = shipId.Contains("shuttle", StringComparison.OrdinalIgnoreCase)
            ? CargoHoldSpec.ShuttleDefault
            : CargoHoldSpec.OrbitalFreighterDefault;
        var created = new SpacecraftCargoRecord(
            shipId,
            systemId.Value,
            observerId,
            LocationInventory.CreateEmpty(shipId, observerId, spec.ToPoolCapacities()),
            DockedFacilityId: null);
        spacecraftCargo[shipId] = created;
        return created;
    }

    public SpacecraftCargoRecord DockSpacecraftAtFacility(
        string observerId,
        SystemSummary summary,
        string shipId,
        string orbitalFacilityId)
    {
        var cat = InspectSystem(summary);
        lock (gate)
        {
            if (!simulation.ContainsContext(summary.Id))
                throw new KeyNotFoundException($"System '{summary.Id.Value}' has no active spacecraft context.");
            if (!economicFacilities.TryGetValue(orbitalFacilityId, out var fac)
                || !string.Equals(fac.SystemId, summary.Id.Value, StringComparison.Ordinal))
                throw new KeyNotFoundException($"Orbital facility '{orbitalFacilityId}' was not found in system '{summary.Id.Value}'.");
            if (fac.EnvironmentKind != FacilityEnvironmentKind.Orbital || !FacilityHasOperationalCapability(fac, ProductionCatalog.CapOrbitalDock))
                throw new InvalidOperationException($"Facility '{fac.Name}' does not have an operational Orbital Docking Bay ('orbital-dock').");

            simulation.MutateSystem(summary.Id, (_, movement) =>
            {
                if (!movement.ContainsSpacecraft(shipId))
                    throw new KeyNotFoundException($"Spacecraft '{shipId}' is not active in system '{summary.Id.Value}'.");
                var view = movement.View(shipId);
                if (view.Status is not ("Coasting" or "Arrived"))
                    throw new InvalidOperationException($"Spacecraft '{shipId}' must finish maneuvering before docking (currently '{view.Status}').");

                if (cat.Definition.Catalogue.Bodies.ContainsKey(fac.BodyId))
                {
                    var stationPos = cat.Definition.Catalogue.GetState(fac.BodyId, simulation.AtTicks).PositionKm;
                    var distKm = view.State.PositionKm.DistanceTo(stationPos);
                    if (distKm > OrbitalDockProximityKm)
                        throw new InvalidOperationException(
                            $"Spacecraft '{shipId}' is {distKm:N0} km from '{fac.Name}' (must be within {OrbitalDockProximityKm:N0} km to dock).");
                }
            });

            var rec = GetOrCreateSpacecraftCargoLocked(observerId, summary.Id, shipId) with
            {
                DockedFacilityId = orbitalFacilityId,
            };
            spacecraftCargo[shipId] = rec;
            return rec;
        }
    }

    public SpacecraftCargoRecord UndockSpacecraft(string observerId, SystemId systemId, string shipId)
    {
        lock (gate)
        {
            var rec = GetOrCreateSpacecraftCargoLocked(observerId, systemId, shipId) with
            {
                DockedFacilityId = null,
            };
            spacecraftCargo[shipId] = rec;
            return rec;
        }
    }

    /// <summary>
    /// Atomically loads or unloads cargo between a docked spacecraft and its orbital dock facility,
    /// immediately updating <see cref="SpacecraftPropulsion.CargoMassKg"/> so Tsiolkovsky Δv reflects payload mass!
    /// </summary>
    public (SpacecraftCargoRecord Cargo, double MovedKg, PropulsionPerformance? Propulsion) TransferSpacecraftCargo(
        string observerId,
        SystemSummary summary,
        string shipId,
        string commodityId,
        double massKg,
        bool loadOntoShip)
    {
        _ = EconomyMaterials.GetRequired(commodityId);
        if (!double.IsFinite(massKg) || massKg <= 0)
            throw new ArgumentOutOfRangeException(nameof(massKg), "Transfer mass must be positive.");

        lock (gate)
        {
            if (!simulation.ContainsContext(summary.Id))
                throw new KeyNotFoundException($"Spacecraft '{shipId}' was not found in system '{summary.Id.Value}'.");

            var rec = GetOrCreateSpacecraftCargoLocked(observerId, summary.Id, shipId);
            if (string.IsNullOrWhiteSpace(rec.DockedFacilityId) || !economicFacilities.ContainsKey(rec.DockedFacilityId))
                throw new InvalidOperationException($"Spacecraft '{shipId}' must be docked at an Orbital Docking Bay to transfer cargo.");

            var fac = FlushFacilityLocked(rec.DockedFacilityId);
            if (!FacilityHasOperationalCapability(fac, ProductionCatalog.CapOrbitalDock))
                throw new InvalidOperationException($"Facility '{fac.Name}' lacks an operational Orbital Docking Bay.");

            LocationInventory nextFacInv;
            LocationInventory nextHold;
            double moved;
            if (loadOntoShip)
                (nextFacInv, nextHold, moved) = LocationInventory.Transfer(fac.Inventory, rec.CargoHold, commodityId, massKg, fromReserved: false, allowPartial: true);
            else
                (nextHold, nextFacInv, moved) = LocationInventory.Transfer(rec.CargoHold, fac.Inventory, commodityId, massKg, fromReserved: false, allowPartial: true);

            if (moved <= 1e-6)
                throw new InvalidOperationException(loadOntoShip
                    ? $"No available '{commodityId}' or hold capacity to load onto '{shipId}'."
                    : $"No '{commodityId}' onboard or storage space at '{fac.Name}' to unload.");

            var totalCargoKg = nextHold.Stocks.IsDefaultOrEmpty ? 0.0 : nextHold.Stocks.Sum(s => s.StoredKg);
            // Update spacecraft propulsion CargoMassKg FIRST so if ship is maneuvering/invalid, we don't mutate inventory!
            var perf = simulation.MutateSystem(summary.Id, (_, movement) =>
            {
                if (!movement.ContainsSpacecraft(shipId))
                    throw new KeyNotFoundException($"Spacecraft '{shipId}' was not found in system '{summary.Id.Value}'.");
                if (movement.PropulsionOf(shipId) is not { } currentProp)
                    return (PropulsionPerformance?)null;
                var updatedProp = currentProp with { CargoMassKg = totalCargoKg };
                movement.RefitCoastingSpacecraft(shipId, updatedProp);
                return updatedProp.CalculatePerformance();
            });

            var updatedFac = EconomicSimulationEngine.PullConstructionMaterials(fac with { Inventory = nextFacInv });
            economicFacilities[fac.FacilityId] = updatedFac;
            ScheduleFacilityLocked(updatedFac);

            var updatedRec = rec with { CargoHold = nextHold };
            spacecraftCargo[shipId] = updatedRec;

            return (updatedRec, moved, perf);
        }
    }

    /// <summary>
    /// Refuels a docked spacecraft directly from the orbital facility's physical inventory
    /// (conserving real propellant mass instead of debug-spawning fuel).
    /// </summary>
    public (double TransferredKg, PropulsionPerformance Propulsion) RefuelSpacecraftFromFacility(
        string observerId,
        SystemSummary summary,
        string shipId,
        double? requestedMassKg = null)
    {
        lock (gate)
        {
            if (!simulation.ContainsContext(summary.Id))
                throw new KeyNotFoundException($"Spacecraft '{shipId}' was not found in system '{summary.Id.Value}'.");

            var rec = GetOrCreateSpacecraftCargoLocked(observerId, summary.Id, shipId);
            if (string.IsNullOrWhiteSpace(rec.DockedFacilityId) || !economicFacilities.ContainsKey(rec.DockedFacilityId))
                throw new InvalidOperationException($"Spacecraft '{shipId}' must be docked at an Orbital Docking Bay to refuel.");

            var fac = FlushFacilityLocked(rec.DockedFacilityId);
            var (transferred, perf, updatedFac) = simulation.MutateSystem(summary.Id, (_, movement) =>
            {
                if (!movement.ContainsSpacecraft(shipId))
                    throw new KeyNotFoundException($"Spacecraft '{shipId}' was not found in system '{summary.Id.Value}'.");
                var prop = movement.PropulsionOf(shipId)
                    ?? throw new InvalidOperationException($"Spacecraft '{shipId}' has no propellant tank.");
                var tankRoom = prop.Tank.CapacityKg - prop.Tank.QuantityKg;
                if (tankRoom <= 1e-4)
                    return (0.0, prop.CalculatePerformance(), fac);

                var commodityId = MapPropellantIdToCommodity(prop.Tank.PropellantId);
                var avail = fac.Inventory.AvailableKg(commodityId);
                var desired = requestedMassKg is { } req && req > 0 ? Math.Min(req, tankRoom) : tankRoom;
                var toTransfer = Math.Min(desired, avail);
                if (toTransfer <= 1e-4)
                    throw new InvalidOperationException($"No '{commodityId}' available at '{fac.Name}' to refuel '{shipId}'.");

                var updatedProp = prop with { Tank = prop.Tank with { QuantityKg = prop.Tank.QuantityKg + toTransfer } };
                movement.RefitCoastingSpacecraft(shipId, updatedProp);
                var nextFac = fac with { Inventory = fac.Inventory.Withdraw(commodityId, toTransfer) };
                return (toTransfer, updatedProp.CalculatePerformance(), nextFac);
            });

            if (transferred > 1e-6)
            {
                economicFacilities[fac.FacilityId] = updatedFac;
                ScheduleFacilityLocked(updatedFac);
            }
            return (transferred, perf);
        }
    }

    private static string MapPropellantIdToCommodity(string propellantId) =>
        propellantId.Trim().ToLowerInvariant() switch
        {
            "argon" or "argon-gas" or "helium" => EconomyMaterials.Helium,
            "hydrogen" or "liquid-hydrogen" => EconomyMaterials.Hydrogen,
            "methane" or "liquid-methane" => EconomyMaterials.LiquidMethane,
            _ => EconomyMaterials.RefinedPropellant,
        };

    // =========================================================================
    // Automated Demand-Driven Resupply Policies
    // =========================================================================

    public ResupplyPolicy ConfigureResupplyPolicy(
        string observerId,
        SystemSummary summary,
        string localBodyId,
        string sourceFacilityId,
        string destinationFacilityId,
        string commodityId,
        double minStockKg,
        double targetStockKg,
        TransportDomain domain,
        string? preferredCarrierEntityId = null,
        bool enabled = true,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        _ = EconomyMaterials.GetRequired(commodityId);
        if (!double.IsFinite(minStockKg) || minStockKg < 0 || !double.IsFinite(targetStockKg) || targetStockKg <= minStockKg)
            throw new ArgumentException("Resupply thresholds require 0 <= MinStockKg < TargetStockKg.");
        if (string.Equals(sourceFacilityId, destinationFacilityId, StringComparison.Ordinal))
            throw new ArgumentException("Resupply source and destination facilities must be distinct.");

        ResupplyPolicy policy;
        lock (gate)
        {
            if (!economicFacilities.ContainsKey(sourceFacilityId) || !economicFacilities.ContainsKey(destinationFacilityId))
                throw new KeyNotFoundException("Both source and destination facilities must exist.");

            var policyId = FormattableString.Invariant($"resupply-{nextLogisticsSeq++:000000}");
            policy = new ResupplyPolicy(
                policyId,
                observerId,
                summary.Id.Value,
                localBodyId,
                sourceFacilityId,
                destinationFacilityId,
                commodityId,
                minStockKg,
                targetStockKg,
                domain,
                string.IsNullOrWhiteSpace(preferredCarrierEntityId) ? null : preferredCarrierEntityId.Trim(),
                enabled);
            resupplyPolicies[policyId] = policy;
            ScheduleResupplyPolicyLocked(policy, simulation.AtTicks);
        }

        // Immediately evaluate once so low stock dispatches a carrier without waiting 30 minutes!
        if (enabled)
        {
            var worldCache = new Dictionary<string, PlanetaryGeography.PlanetaryWorld>(StringComparer.Ordinal);
            var pending = new List<TerrestrialEventSpec>();
            EvaluateDueResupplyPolicies([policy.PolicyId], simulation.AtTicks, surveyPacks, worldCache, pending);
        }
        return policy;
    }

    public bool RemoveResupplyPolicy(string policyId)
    {
        lock (gate)
        {
            if (!resupplyPolicies.Remove(policyId))
                return false;
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.ResupplyCheck, policyId, null);
            return true;
        }
    }

    public ImmutableArray<ResupplyPolicy> GetBodyResupplyPolicies(SystemId systemId, string localBodyId)
    {
        lock (gate)
        {
            return [.. resupplyPolicies.Values
                .Where(p => string.Equals(p.SystemId, systemId.Value, StringComparison.Ordinal)
                    && string.Equals(p.BodyId, localBodyId, StringComparison.Ordinal))
                .OrderBy(p => p.PolicyId, StringComparer.Ordinal)];
        }
    }

    private void ScheduleResupplyPolicyLocked(ResupplyPolicy policy, long fromTicks)
    {
        var next = policy.Enabled ? checked(fromTicks + ResupplyCheckIntervalTicks) : (long?)null;
        ScheduleBoundaryLocked(ScheduledBoundaryDomain.ResupplyCheck, policy.PolicyId, next);
    }

    private void EvaluateDueResupplyPolicies(
        HashSet<string> policyIds,
        long atTicks,
        PlanetarySurveyPacks? surveyPacks,
        Dictionary<string, PlanetaryGeography.PlanetaryWorld> worldCache,
        List<TerrestrialEventSpec> pendingEvents)
    {
        List<ResupplyPolicy> due;
        lock (gate)
        {
            due = policyIds
                .Where(id => resupplyPolicies.ContainsKey(id))
                .Select(id => resupplyPolicies[id])
                .Where(p => p.Enabled)
                .OrderBy(p => p.PolicyId, StringComparer.Ordinal)
                .ToList();
        }

        foreach (var policy in due)
        {
            string? chosenCarrierId = null;
            double dispatchMassKg = 0.0;
            lock (gate)
            {
                if (!resupplyPolicies.TryGetValue(policy.PolicyId, out var latest) || !latest.Enabled)
                    continue;
                ScheduleResupplyPolicyLocked(latest, atTicks);

                if (!economicFacilities.ContainsKey(latest.SourceFacilityId)
                    || !economicFacilities.ContainsKey(latest.DestinationFacilityId))
                    continue;

                // Skip if an active order already serves this destination + commodity.
                var inFlight = transportOrders.Values.Any(o =>
                    string.Equals(o.DestinationFacilityId, latest.DestinationFacilityId, StringComparison.Ordinal)
                    && string.Equals(o.CommodityId, latest.CommodityId, StringComparison.Ordinal)
                    && o.State is not (TransportOrderState.Delivered or TransportOrderState.Cancelled));
                if (inFlight)
                    continue;

                SweepExtractorIntoFacilityLocked(latest.SourceFacilityId, atTicks);
                var destFac = FlushFacilityLocked(latest.DestinationFacilityId);
                var currentStock = destFac.Inventory.StoredKg(latest.CommodityId);
                if (currentStock >= latest.MinStockKg)
                    continue;

                var sourceFac = FlushFacilityLocked(latest.SourceFacilityId);
                var sourceAvail = sourceFac.Inventory.AvailableKg(latest.CommodityId);
                if (sourceAvail <= 1e-4)
                    continue;

                // Pick preferred carrier if idle, or any idle eligible carrier matching Domain on this body.
                var bodyKey = BodyScopeKey(latest.SystemId, latest.BodyId);
                if (!planetaryEntitiesByBody.TryGetValue(bodyKey, out var bodyMap))
                    continue;

                ScopedPlanetaryEntityRecord? candidate = null;
                if (latest.PreferredCarrierEntityId is { } prefId
                    && bodyMap.TryGetValue(prefId, out var prefEnt)
                    && IsIdleEligibleCarrierLocked(prefEnt, latest.Domain))
                {
                    candidate = prefEnt;
                }
                else
                {
                    candidate = bodyMap.Values
                        .Where(e => IsIdleEligibleCarrierLocked(e, latest.Domain))
                        .OrderBy(e => e.Id, StringComparer.Ordinal)
                        .FirstOrDefault();
                }

                if (candidate is null)
                    continue;

                var spec = CargoHoldSpec.TryForPlanetaryEntity(candidate.Kind)!;
                var needed = Math.Max(0.0, latest.TargetStockKg - currentStock);
                dispatchMassKg = Math.Min(needed, Math.Min(spec.MaxMassKg, sourceAvail));
                if (dispatchMassKg > 1e-4)
                    chosenCarrierId = candidate.Id;
            }

            if (chosenCarrierId is not null)
            {
                var summary = ResolveSummary(SystemId.Parse(policy.SystemId));
                var bodyKey = BodyScopeKey(policy.SystemId, policy.BodyId);
                if (!worldCache.TryGetValue(bodyKey, out var world))
                {
                    world = InspectBodyGeography(summary, policy.BodyId, surveyPacks);
                    worldCache[bodyKey] = world;
                }

                var order = AssignPlanetaryHaulOrder(
                    policy.OwnerId,
                    summary,
                    policy.BodyId,
                    chosenCarrierId,
                    policy.SourceFacilityId,
                    policy.DestinationFacilityId,
                    policy.CommodityId,
                    dispatchMassKg,
                    repeat: false,
                    surveyPacks);
                _ = order;
            }
        }
    }

    private bool IsIdleEligibleCarrierLocked(ScopedPlanetaryEntityRecord entity, TransportDomain domain)
    {
        if (!CargoHoldSpec.IsPlanetaryCargoCarrier(entity.Kind))
            return false;
        if (CargoHoldSpec.DomainForPlanetaryEntity(entity.Kind) != domain)
            return false;
        return !transportOrders.Values.Any(o =>
            string.Equals(o.CarrierEntityId, entity.Id, StringComparison.Ordinal)
            && o.State is not (TransportOrderState.Delivered or TransportOrderState.Cancelled));
    }

    // =========================================================================
    // Opt-In Analytical Scheduled Corridor Services (High-Volume Scaling)
    // =========================================================================

    public ScheduledCorridorService CreateScheduledCorridorService(
        string observerId,
        SystemSummary summary,
        string localBodyId,
        TransportDomain domain,
        string originFacilityId,
        string destinationFacilityId,
        string commodityId,
        int vehicleCount,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        _ = EconomyMaterials.GetRequired(commodityId);
        if (vehicleCount < 1 || vehicleCount > 500)
            throw new ArgumentOutOfRangeException(nameof(vehicleCount), "Corridor vehicle count must be between 1 and 500.");
        if (string.Equals(originFacilityId, destinationFacilityId, StringComparison.Ordinal))
            throw new ArgumentException("Corridor origin and destination facilities must be distinct.");

        var world = InspectBodyGeography(summary, localBodyId, surveyPacks);
        var radiusKm = PlanetaryGeodesics.MeanRadiusKm(world.Shape, world.Body.RadiusKm);

        lock (gate)
        {
            if (!economicFacilities.TryGetValue(originFacilityId, out var originFac)
                || !economicFacilities.TryGetValue(destinationFacilityId, out var destFac)
                || !planetaryEntities.TryGetValue(originFacilityId, out var originEnt)
                || !planetaryEntities.TryGetValue(destinationFacilityId, out var destEnt))
                throw new KeyNotFoundException("Both corridor origin and destination facilities must exist on this body.");

            var requiredTerminal = CargoHoldSpec.RequiredTerminalCapability(domain);
            if (requiredTerminal is not null)
            {
                if (!FacilityHasOperationalCapability(originFac, requiredTerminal))
                    throw new InvalidOperationException($"Origin '{originFac.Name}' lacks required '{requiredTerminal}' module for {domain} corridor.");
                if (!FacilityHasOperationalCapability(destFac, requiredTerminal))
                    throw new InvalidOperationException($"Destination '{destFac.Name}' lacks required '{requiredTerminal}' module for {domain} corridor.");
            }

            var (spec, baseCruiseMps) = domain switch
            {
                TransportDomain.OceanSurface => (CargoHoldSpec.CargoShipDefault, PlanetaryMobilityProfile.CargoShipDefault.CruiseSpeedMps),
                TransportDomain.Atmospheric => (CargoHoldSpec.CargoAircraftDefault, PlanetaryMobilityProfile.CargoAircraftDefault.CruiseSpeedMps),
                _ => (CargoHoldSpec.CargoRoverDefault, PlanetaryMobilityProfile.CargoRoverDefault.CruiseSpeedMps),
            };

            var roadMult = domain == TransportDomain.LandSurface
                ? GetRoadSpeedMultiplierLocked(originFacilityId, destinationFacilityId)
                : 1.0;
            // Average laden (0.90) + unladen (1.0) speed = 0.95 * base * roadMult.
            var avgSpeedMps = Math.Max(1.0, baseCruiseMps * roadMult * 0.95);
            var distanceKm = Math.Max(0.5, PlanetaryGeodesics.GreatCircleDistanceKm(originEnt.Location, destEnt.Location, radiusKm));
            var roundTripSec = Math.Max(60.0, Math.Round((2.0 * distanceKm * 1_000.0) / avgSpeedMps, 1));
            var transferSec = Math.Max(10.0, Math.Round((2.0 * spec.MaxMassKg) / spec.TransferRateKgPerSecond, 1));
            var cycleSec = roundTripSec + transferSec;

            var now = simulation.AtTicks;
            var nextDelivery = checked(now + (long)(cycleSec * TimeSpan.TicksPerSecond));
            var serviceId = FormattableString.Invariant($"corridor-{nextLogisticsSeq++:000000}");
            var svc = new ScheduledCorridorService(
                serviceId,
                observerId,
                summary.Id.Value,
                localBodyId,
                domain,
                originFacilityId,
                destinationFacilityId,
                commodityId,
                vehicleCount,
                spec.MaxMassKg,
                roundTripSec,
                transferSec,
                Active: true,
                LastMaterializedTicks: now,
                NextDeliveryTicks: nextDelivery,
                TripsCompleted: 0,
                TotalDeliveredKg: 0.0,
                StatusMessage: $"Active: {vehicleCount} × {spec.MaxMassKg / 1_000.0:F0} t {domain} service ({cycleSec / 60.0:F0} min cycle).");
            corridorServices[serviceId] = svc;
            ScheduleCorridorServiceLocked(svc);
            return svc;
        }
    }

    public ScheduledCorridorService SetCorridorServiceActive(string serviceId, bool active)
    {
        lock (gate)
        {
            if (!corridorServices.TryGetValue(serviceId, out var svc))
                throw new KeyNotFoundException($"Corridor service '{serviceId}' was not found.");
            var cycleTicks = (long)((svc.RoundTripSeconds + svc.TransferSeconds) * TimeSpan.TicksPerSecond);
            var updated = svc with
            {
                Active = active,
                LastMaterializedTicks = simulation.AtTicks,
                NextDeliveryTicks = active ? checked(simulation.AtTicks + Math.Max(TimeSpan.TicksPerSecond, cycleTicks)) : null,
                StatusMessage = active ? "Resumed." : "Paused by operator.",
            };
            corridorServices[serviceId] = updated;
            ScheduleCorridorServiceLocked(updated);
            return updated;
        }
    }

    public bool RemoveScheduledCorridorService(string serviceId)
    {
        lock (gate)
        {
            if (!corridorServices.Remove(serviceId))
                return false;
            ScheduleBoundaryLocked(ScheduledBoundaryDomain.CorridorService, serviceId, null);
            return true;
        }
    }

    public ImmutableArray<ScheduledCorridorService> GetBodyCorridorServices(SystemId systemId, string localBodyId)
    {
        lock (gate)
        {
            return [.. corridorServices.Values
                .Where(c => string.Equals(c.SystemId, systemId.Value, StringComparison.Ordinal)
                    && string.Equals(c.BodyId, localBodyId, StringComparison.Ordinal))
                .OrderBy(c => c.ServiceId, StringComparer.Ordinal)];
        }
    }

    private void ScheduleCorridorServiceLocked(ScheduledCorridorService svc)
    {
        var next = svc.Active ? svc.NextDeliveryTicks : null;
        ScheduleBoundaryLocked(ScheduledBoundaryDomain.CorridorService, svc.ServiceId, next);
    }

    private void AdvanceDueCorridorServices(HashSet<string> serviceIds, long atTicks, List<TerrestrialEventSpec> pendingEvents)
    {
        lock (gate)
        {
            var ordered = serviceIds
                .Where(id => corridorServices.ContainsKey(id))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();

            foreach (var id in ordered)
            {
                var svc = corridorServices[id];
                if (!svc.Active || svc.NextDeliveryTicks is not { } dueAt || atTicks < dueAt)
                {
                    ScheduleCorridorServiceLocked(svc);
                    continue;
                }

                var cycleTicks = Math.Max(TimeSpan.TicksPerSecond, (long)((svc.RoundTripSeconds + svc.TransferSeconds) * TimeSpan.TicksPerSecond));
                var nextDelivery = checked(atTicks + cycleTicks);

                if (!economicFacilities.ContainsKey(svc.OriginFacilityId) || !economicFacilities.ContainsKey(svc.DestinationFacilityId))
                {
                    var paused = svc with
                    {
                        Active = false,
                        NextDeliveryTicks = null,
                        StatusMessage = "Paused: endpoint facility removed.",
                    };
                    corridorServices[id] = paused;
                    ScheduleCorridorServiceLocked(paused);
                    continue;
                }

                SweepExtractorIntoFacilityLocked(svc.OriginFacilityId, atTicks);
                var originFac = FlushFacilityLocked(svc.OriginFacilityId);
                var destFac = FlushFacilityLocked(svc.DestinationFacilityId);

                var requiredTerminal = CargoHoldSpec.RequiredTerminalCapability(svc.Domain);
                if (requiredTerminal is not null
                    && (!FacilityHasOperationalCapability(originFac, requiredTerminal)
                        || !FacilityHasOperationalCapability(destFac, requiredTerminal)))
                {
                    var blocked = svc with
                    {
                        LastMaterializedTicks = atTicks,
                        NextDeliveryTicks = nextDelivery,
                        StatusMessage = $"Blocked: missing operational '{requiredTerminal}' at endpoint.",
                    };
                    corridorServices[id] = blocked;
                    ScheduleCorridorServiceLocked(blocked);
                    continue;
                }

                var batchMaxKg = svc.VehicleCount * svc.CapacityPerVehicleKg;
                var (nextOriginInv, nextDestInv, moved) = LocationInventory.Transfer(
                    originFac.Inventory, destFac.Inventory, svc.CommodityId, batchMaxKg, fromReserved: false, allowPartial: true);

                if (moved > 1e-6)
                {
                    economicFacilities[svc.OriginFacilityId] = originFac with { Inventory = nextOriginInv };
                    var updatedDest = EconomicSimulationEngine.PullConstructionMaterials(destFac with { Inventory = nextDestInv });
                    economicFacilities[svc.DestinationFacilityId] = updatedDest;
                    ScheduleFacilityLocked(economicFacilities[svc.OriginFacilityId]);
                    ScheduleFacilityLocked(updatedDest);
                    RescheduleContinuousLinksForFacilityLocked(svc.OriginFacilityId);
                    RescheduleContinuousLinksForFacilityLocked(svc.DestinationFacilityId);
                }

                var tripsThisCycle = moved > 1e-6
                    ? Math.Max(1, (int)Math.Ceiling(moved / Math.Max(1.0, svc.CapacityPerVehicleKg)))
                    : 0;
                var updated = svc with
                {
                    LastMaterializedTicks = atTicks,
                    NextDeliveryTicks = nextDelivery,
                    TripsCompleted = svc.TripsCompleted + tripsThisCycle,
                    TotalDeliveredKg = Math.Round(svc.TotalDeliveredKg + moved, 4),
                    StatusMessage = moved > 1e-6
                        ? $"Delivered {moved:N0} kg {svc.CommodityId} ({tripsThisCycle} trips)."
                        : $"Idle: awaiting '{svc.CommodityId}' or destination headroom.",
                };
                corridorServices[id] = updated;
                ScheduleCorridorServiceLocked(updated);
            }
        }
    }
}
