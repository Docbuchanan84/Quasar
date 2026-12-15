using System.Collections.Immutable;

namespace Quasar.Simulation;

public sealed partial class SeededCampaign
{
    public const string EventShipmentDelivered = "economy-shipment-delivered";
    public const string EventShipmentBlocked = "economy-shipment-blocked";
    public const string EventInfrastructureBuilt = "economy-infrastructure-built";
    public const string EventSpaceportTransferDelivered = "economy-spaceport-transfer-delivered";
    public const string EventSpaceportTransferBlocked = "economy-spaceport-transfer-blocked";

    private const double LandDockingProximityKm = 3.0;
    private const double SeaDockingProximityKm = 30.0;
    private const double AirDockingProximityKm = 15.0;
    private const double MaxPowerConduitLengthKm = 25.0;
    private const double MaxGradedRoadLengthKm = 250.0;
    private const double MaxPipelineLengthKm = 100.0;
    private const double MaxConveyorLengthKm = 40.0;
    private const long RepeatRetryPollTicks = TimeSpan.TicksPerHour;

    private readonly Dictionary<string, TransportOrder> transportOrders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, InfrastructureLink> infrastructureLinks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SpacecraftCargoRecord> spacecraftCargo = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SurfaceToOrbitTransfer> surfaceToOrbitTransfers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ResupplyPolicy> resupplyPolicies = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScheduledCorridorService> corridorServices = new(StringComparer.Ordinal);
    private long nextLogisticsSeq = 1;
    private long logisticsAutoRouteComputations;

    /// <summary>Telemetry counter of A* Auto route computations executed by logistics (used to verify repeat-leg route caching).</summary>
    public long LogisticsAutoRouteComputations => Interlocked.Read(ref logisticsAutoRouteComputations);

    private void ClearLogisticsStateLocked()
    {
        transportOrders.Clear();
        infrastructureLinks.Clear();
        spacecraftCargo.Clear();
        surfaceToOrbitTransfers.Clear();
        resupplyPolicies.Clear();
        corridorServices.Clear();
        InvalidateWorkforceCacheLocked();
        nextLogisticsSeq = 1;
    }

    private void RestoreLogisticsLocked(
        ImmutableArray<TransportOrder> restoredOrders,
        ImmutableArray<InfrastructureLink> restoredLinks,
        ImmutableArray<SpacecraftCargoRecord> restoredShipCargo,
        ImmutableArray<SurfaceToOrbitTransfer> restoredStoTransfers,
        ImmutableArray<ResupplyPolicy> restoredPolicies,
        ImmutableArray<ScheduledCorridorService> restoredCorridors)
    {
        ClearLogisticsStateLocked();

        if (!restoredOrders.IsDefaultOrEmpty)
        {
            foreach (var order in restoredOrders)
            {
                if (order is null || string.IsNullOrWhiteSpace(order.OrderId) || !Enum.IsDefined(order.State))
                    throw new InvalidDataException("Invalid transport order in seeded checkpoint.");
                transportOrders[order.OrderId] = order;
                nextLogisticsSeq++;
            }
        }

        if (!restoredLinks.IsDefaultOrEmpty)
        {
            foreach (var link in restoredLinks)
            {
                if (link is null || string.IsNullOrWhiteSpace(link.LinkId) || !Enum.IsDefined(link.Kind))
                    throw new InvalidDataException("Invalid infrastructure link in seeded checkpoint.");
                infrastructureLinks[link.LinkId] = link;
                nextLogisticsSeq++;
            }
        }

        if (!restoredShipCargo.IsDefaultOrEmpty)
        {
            foreach (var rec in restoredShipCargo)
            {
                if (rec is null || string.IsNullOrWhiteSpace(rec.ShipId) || rec.CargoHold is null)
                    throw new InvalidDataException("Invalid spacecraft cargo record in seeded checkpoint.");
                spacecraftCargo[rec.ShipId] = rec;
            }
        }

        if (!restoredStoTransfers.IsDefaultOrEmpty)
        {
            foreach (var tr in restoredStoTransfers)
            {
                if (tr is null || string.IsNullOrWhiteSpace(tr.TransferId) || !Enum.IsDefined(tr.State))
                    throw new InvalidDataException("Invalid surface-to-orbit transfer in seeded checkpoint.");
                surfaceToOrbitTransfers[tr.TransferId] = tr;
                nextLogisticsSeq++;
            }
        }

        if (!restoredPolicies.IsDefaultOrEmpty)
        {
            foreach (var pol in restoredPolicies)
            {
                if (pol is null || string.IsNullOrWhiteSpace(pol.PolicyId) || !Enum.IsDefined(pol.Domain))
                    throw new InvalidDataException("Invalid resupply policy in seeded checkpoint.");
                resupplyPolicies[pol.PolicyId] = pol;
                nextLogisticsSeq++;
            }
        }

        if (!restoredCorridors.IsDefaultOrEmpty)
        {
            foreach (var svc in restoredCorridors)
            {
                if (svc is null || string.IsNullOrWhiteSpace(svc.ServiceId) || !Enum.IsDefined(svc.Domain))
                    throw new InvalidDataException("Invalid scheduled corridor service in seeded checkpoint.");
                corridorServices[svc.ServiceId] = svc;
                nextLogisticsSeq++;
            }
        }
    }

    private (
        ImmutableArray<TransportOrder> Orders,
        ImmutableArray<InfrastructureLink> Links,
        ImmutableArray<SpacecraftCargoRecord> ShipCargo,
        ImmutableArray<SurfaceToOrbitTransfer> StoTransfers,
        ImmutableArray<ResupplyPolicy> Policies,
        ImmutableArray<ScheduledCorridorService> Corridors) ExportLogisticsLocked()
    {
        var orders = transportOrders.Count == 0
            ? default
            : ImmutableArray.CreateRange(transportOrders.Values
                .OrderBy(o => o.SystemId, StringComparer.Ordinal)
                .ThenBy(o => o.BodyId, StringComparer.Ordinal)
                .ThenBy(o => o.OrderId, StringComparer.Ordinal));
        var links = infrastructureLinks.Count == 0
            ? default
            : ImmutableArray.CreateRange(infrastructureLinks.Values
                .OrderBy(l => l.SystemId, StringComparer.Ordinal)
                .ThenBy(l => l.BodyId, StringComparer.Ordinal)
                .ThenBy(l => l.LinkId, StringComparer.Ordinal));
        var shipCargo = spacecraftCargo.Count == 0
            ? default
            : ImmutableArray.CreateRange(spacecraftCargo.Values
                .OrderBy(c => c.SystemId, StringComparer.Ordinal)
                .ThenBy(c => c.ShipId, StringComparer.Ordinal));
        var stoTransfers = surfaceToOrbitTransfers.Count == 0
            ? default
            : ImmutableArray.CreateRange(surfaceToOrbitTransfers.Values
                .OrderBy(t => t.SystemId, StringComparer.Ordinal)
                .ThenBy(t => t.TransferId, StringComparer.Ordinal));
        var policies = resupplyPolicies.Count == 0
            ? default
            : ImmutableArray.CreateRange(resupplyPolicies.Values
                .OrderBy(p => p.SystemId, StringComparer.Ordinal)
                .ThenBy(p => p.BodyId, StringComparer.Ordinal)
                .ThenBy(p => p.PolicyId, StringComparer.Ordinal));
        var corridors = corridorServices.Count == 0
            ? default
            : ImmutableArray.CreateRange(corridorServices.Values
                .OrderBy(c => c.SystemId, StringComparer.Ordinal)
                .ThenBy(c => c.BodyId, StringComparer.Ordinal)
                .ThenBy(c => c.ServiceId, StringComparer.Ordinal));
        return (orders, links, shipCargo, stoTransfers, policies, corridors);
    }

    private void ScheduleAllLogisticsBoundariesLocked()
    {
        foreach (var order in transportOrders.Values)
            ScheduleTransportOrderLocked(order);
        foreach (var link in infrastructureLinks.Values)
            ScheduleContinuousLinkLocked(link);
        foreach (var tr in surfaceToOrbitTransfers.Values)
            ScheduleSurfaceToOrbitTransferLocked(tr);
        foreach (var svc in corridorServices.Values)
            ScheduleCorridorServiceLocked(svc);
        foreach (var pol in resupplyPolicies.Values)
            ScheduleResupplyPolicyLocked(pol, simulation.AtTicks);
    }

    private void ScheduleTransportOrderLocked(TransportOrder order)
    {
        long? nextTick = order.State switch
        {
            TransportOrderState.Loading or TransportOrderState.Unloading => order.ActionCompletesAtTicks,
            TransportOrderState.Blocked when order.Repeat => order.ActionCompletesAtTicks,
            _ => null,
        };
        ScheduleBoundaryLocked(ScheduledBoundaryDomain.TransportOrder, order.OrderId, nextTick);
    }

    /// <summary>Computes surplus power (kW) supplied to <paramref name="facilityId"/> across directly linked operational PowerConduits.</summary>
    private double ComputeExternalPowerGridBonusKwLocked(string facilityId)
    {
        if (infrastructureLinks.Count == 0)
            return 0.0;

        var bonus = 0.0;
        foreach (var link in infrastructureLinks.Values)
        {
            if (link.Kind != InfrastructureLinkKind.PowerConduit)
                continue;
            string? neighborId = null;
            if (string.Equals(link.FromFacilityId, facilityId, StringComparison.Ordinal))
                neighborId = link.ToFacilityId;
            else if (string.Equals(link.ToFacilityId, facilityId, StringComparison.Ordinal))
                neighborId = link.FromFacilityId;

            if (neighborId is null || !economicFacilities.TryGetValue(neighborId, out var neighbor))
                continue;
            if (neighbor.OperationalState != FacilityOperationalState.Operational)
                continue;

            // Compute neighbor's own generated power minus its own local demand (never recursively forwarding to prevent cycles).
            var neighborFlow = EconomicSimulationEngine.SolveFlow(neighbor, externalPowerGridBonusKw: 0.0);
            var surplus = Math.Max(0.0, neighborFlow.PowerGeneratedKw - neighborFlow.PowerDemandedKw);
            if (surplus > 0)
                bonus += Math.Min(surplus, link.PowerTransferCapacityKw);
        }
        return bonus;
    }

    /// <summary>Returns the speed multiplier granted by an operational GradedRoad connecting two facilities (1.0 if none).</summary>
    private double GetRoadSpeedMultiplierLocked(string facilityA, string facilityB)
    {
        var best = 1.0;
        foreach (var link in infrastructureLinks.Values)
        {
            if (link.Kind != InfrastructureLinkKind.GradedRoad) continue;
            var matches = (string.Equals(link.FromFacilityId, facilityA, StringComparison.Ordinal)
                && string.Equals(link.ToFacilityId, facilityB, StringComparison.Ordinal))
                || (string.Equals(link.FromFacilityId, facilityB, StringComparison.Ordinal)
                && string.Equals(link.ToFacilityId, facilityA, StringComparison.Ordinal));
            if (matches && link.SpeedBonusFactor > best)
                best = link.SpeedBonusFactor;
        }
        return best;
    }

    /// <summary>
    /// Builds a physical GradedRoad, PowerConduit, Pipeline, or Conveyor between two co-body facilities,
    /// consuming real BOM materials from the origin facility's inventory unless <paramref name="skipMaterialCost"/> is set for bootstrap.
    /// </summary>
    public InfrastructureLink BuildInfrastructureLink(
        string observerId,
        SystemSummary summary,
        string localBodyId,
        InfrastructureLinkKind kind,
        string fromFacilityId,
        string toFacilityId,
        bool skipMaterialCost = false,
        PlanetarySurveyPacks? surveyPacks = null,
        string? commodityId = null)
    {
        if (string.Equals(fromFacilityId, toFacilityId, StringComparison.Ordinal))
            throw new ArgumentException("Infrastructure endpoints must be distinct facilities.");

        string? validatedCommodity = null;
        if (kind is InfrastructureLinkKind.Pipeline or InfrastructureLinkKind.Conveyor)
        {
            if (string.IsNullOrWhiteSpace(commodityId))
                throw new ArgumentException($"A commodityId is required when building a {kind}.", nameof(commodityId));
            var mat = EconomyMaterials.GetRequired(commodityId);
            if (kind == InfrastructureLinkKind.Pipeline && mat.StorageForm is not (StorageForm.LiquidTank or StorageForm.PressurizedGas or StorageForm.CryoTank))
                throw new ArgumentException($"Pipeline can only transport liquid, gas, or cryogenic commodities (not '{mat.Name}' / {mat.StorageForm}).");
            if (kind == InfrastructureLinkKind.Conveyor && mat.StorageForm != StorageForm.BulkSolid)
                throw new ArgumentException($"Conveyor can only transport bulk solid commodities (not '{mat.Name}' / {mat.StorageForm}).");
            validatedCommodity = mat.Id;
        }

        var world = InspectBodyGeography(summary, localBodyId, surveyPacks);
        var radiusKm = PlanetaryGeodesics.MeanRadiusKm(world.Shape, world.Body.RadiusKm);

        lock (gate)
        {
            if (!planetaryEntities.TryGetValue(fromFacilityId, out var fromEnt)
                || !planetaryEntities.TryGetValue(toFacilityId, out var toEnt)
                || !string.Equals(fromEnt.SystemId, summary.Id.Value, StringComparison.Ordinal)
                || !string.Equals(fromEnt.BodyId, localBodyId, StringComparison.Ordinal)
                || !string.Equals(toEnt.SystemId, summary.Id.Value, StringComparison.Ordinal)
                || !string.Equals(toEnt.BodyId, localBodyId, StringComparison.Ordinal))
            {
                throw new KeyNotFoundException("Both endpoints must be placed facilities on this body.");
            }

            var lengthKm = PlanetaryGeodesics.GreatCircleDistanceKm(fromEnt.Location, toEnt.Location, radiusKm);
            if (kind == InfrastructureLinkKind.PowerConduit && lengthKm > MaxPowerConduitLengthKm)
                throw new ArgumentException($"Power conduit distance ({lengthKm:F1} km) exceeds maximum local grid span ({MaxPowerConduitLengthKm:F0} km).");
            if (kind == InfrastructureLinkKind.GradedRoad && lengthKm > MaxGradedRoadLengthKm)
                throw new ArgumentException($"Graded road distance ({lengthKm:F1} km) exceeds maximum V1 corridor span ({MaxGradedRoadLengthKm:F0} km).");
            if (kind == InfrastructureLinkKind.Pipeline && lengthKm > MaxPipelineLengthKm)
                throw new ArgumentException($"Pipeline distance ({lengthKm:F1} km) exceeds maximum V1 span ({MaxPipelineLengthKm:F0} km).");
            if (kind == InfrastructureLinkKind.Conveyor && lengthKm > MaxConveyorLengthKm)
                throw new ArgumentException($"Conveyor distance ({lengthKm:F1} km) exceeds maximum V1 span ({MaxConveyorLengthKm:F0} km).");

            if (!skipMaterialCost)
            {
                var originFac = FlushFacilityLocked(fromFacilityId);
                var bom = GetInfrastructureBom(kind, lengthKm);
                var inv = originFac.Inventory;
                foreach (var item in bom)
                    inv = inv.Withdraw(item.CommodityId, item.MassKg);
                var updatedOrigin = originFac with { Inventory = inv };
                economicFacilities[fromFacilityId] = updatedOrigin;
                ScheduleFacilityLocked(updatedOrigin);
            }

            var now = simulation.AtTicks;
            var linkId = FormattableString.Invariant($"infra-{nextLogisticsSeq++:000000}");
            var link = new InfrastructureLink(
                linkId,
                summary.Id.Value,
                localBodyId,
                observerId,
                kind,
                fromFacilityId,
                toFacilityId,
                Math.Round(double.RadiansToDegrees(fromEnt.Location.LatitudeRadians), 4),
                Math.Round(double.RadiansToDegrees(fromEnt.Location.LongitudeRadians), 4),
                Math.Round(double.RadiansToDegrees(toEnt.Location.LatitudeRadians), 4),
                Math.Round(double.RadiansToDegrees(toEnt.Location.LongitudeRadians), 4),
                Math.Round(lengthKm, 2),
                SpeedBonusFactor: kind == InfrastructureLinkKind.GradedRoad ? 1.35 : 1.0,
                PowerTransferCapacityKw: kind == InfrastructureLinkKind.PowerConduit ? 500.0 : 0.0,
                BuiltAtTicks: now,
                ThroughputKgPerSecond: kind switch
                {
                    InfrastructureLinkKind.Pipeline => 20.0,
                    InfrastructureLinkKind.Conveyor => 30.0,
                    _ => 0.0,
                },
                CommodityId: validatedCommodity,
                PowerDemandKw: kind switch
                {
                    InfrastructureLinkKind.Pipeline => 45.0,
                    InfrastructureLinkKind.Conveyor => 40.0,
                    _ => 0.0,
                },
                LastMaterializedTicks: now,
                TotalTransferredKg: 0.0);
            infrastructureLinks[linkId] = link;
            if (kind == InfrastructureLinkKind.GradedRoad)
                InvalidateWorkforceCacheLocked();

            if (kind == InfrastructureLinkKind.PowerConduit)
            {
                if (economicFacilities.TryGetValue(fromFacilityId, out var fa)) ScheduleFacilityLocked(fa);
                if (economicFacilities.TryGetValue(toFacilityId, out var fb)) ScheduleFacilityLocked(fb);
            }
            else if (kind is InfrastructureLinkKind.Pipeline or InfrastructureLinkKind.Conveyor)
            {
                ScheduleContinuousLinkLocked(link);
            }

            return link;
        }
    }

    public static ImmutableArray<CommodityQuantity> GetInfrastructureBom(InfrastructureLinkKind kind, double lengthKm)
    {
        var km = Math.Max(1.0, lengthKm);
        return kind switch
        {
            InfrastructureLinkKind.GradedRoad => [new(EconomyMaterials.SilicateCeramics, Math.Round(25.0 * km, 1))],
            InfrastructureLinkKind.PowerConduit =>
            [
                new(EconomyMaterials.StructuralFrames, Math.Round(15.0 * km, 1)),
                new(EconomyMaterials.ElectronicComponents, Math.Round(5.0 * km, 1)),
            ],
            InfrastructureLinkKind.Pipeline =>
            [
                new(EconomyMaterials.SteelAlloy, Math.Round(35.0 * km, 1)),
                new(EconomyMaterials.MachineryParts, Math.Round(8.0 * km, 1)),
            ],
            InfrastructureLinkKind.Conveyor =>
            [
                new(EconomyMaterials.StructuralFrames, Math.Round(30.0 * km, 1)),
                new(EconomyMaterials.MachineryParts, Math.Round(12.0 * km, 1)),
            ],
            _ => [],
        };
    }

    /// <summary>Alias preserving Phase D1 call sites; delegates to multi-domain <see cref="AssignPlanetaryHaulOrder"/>.</summary>
    public TransportOrder AssignTerrestrialHaulOrder(
        string observerId,
        SystemSummary summary,
        string localBodyId,
        string carrierEntityId,
        string originFacilityId,
        string destinationFacilityId,
        string commodityId,
        double targetMassKg,
        bool repeat = false,
        PlanetarySurveyPacks? surveyPacks = null) =>
        AssignPlanetaryHaulOrder(observerId, summary, localBodyId, carrierEntityId, originFacilityId, destinationFacilityId,
            commodityId, targetMassKg, repeat, surveyPacks);

    /// <summary>
    /// Assigns a conserved multi-domain planetary haul order to a <see cref="PlanetaryEntityKind.CargoRover"/>,
    /// <see cref="PlanetaryEntityKind.CargoShip"/>, or <see cref="PlanetaryEntityKind.CargoAircraft"/> between two facilities.
    /// </summary>
    public TransportOrder AssignPlanetaryHaulOrder(
        string observerId,
        SystemSummary summary,
        string localBodyId,
        string carrierEntityId,
        string originFacilityId,
        string destinationFacilityId,
        string commodityId,
        double targetMassKg,
        bool repeat = false,
        PlanetarySurveyPacks? surveyPacks = null)
    {
        _ = EconomyMaterials.GetRequired(commodityId);
        if (!double.IsFinite(targetMassKg) || targetMassKg <= 0)
            throw new ArgumentOutOfRangeException(nameof(targetMassKg), "Target haul mass must be positive.");
        if (string.Equals(originFacilityId, destinationFacilityId, StringComparison.Ordinal))
            throw new ArgumentException("Origin and destination facilities must be distinct.");

        var world = InspectBodyGeography(summary, localBodyId, surveyPacks);

        ScopedPlanetaryEntityRecord carrier;
        CargoHoldSpec holdSpec;
        TransportDomain domain;
        lock (gate)
        {
            if (!planetaryEntities.TryGetValue(carrierEntityId, out carrier!)
                || !string.Equals(carrier.SystemId, summary.Id.Value, StringComparison.Ordinal)
                || !string.Equals(carrier.BodyId, localBodyId, StringComparison.Ordinal))
                throw new KeyNotFoundException($"Carrier '{carrierEntityId}' was not found on '{localBodyId}'.");
            holdSpec = CargoHoldSpec.TryForPlanetaryEntity(carrier.Kind)
                ?? throw new ArgumentException($"Entity '{carrierEntityId}' ({carrier.Kind}) is not a civilian cargo carrier.");
            domain = CargoHoldSpec.DomainForPlanetaryEntity(carrier.Kind);
            if (!economicFacilities.ContainsKey(originFacilityId) || !planetaryEntities.ContainsKey(originFacilityId))
                throw new KeyNotFoundException($"Origin economic facility '{originFacilityId}' was not found.");
            if (!economicFacilities.ContainsKey(destinationFacilityId) || !planetaryEntities.ContainsKey(destinationFacilityId))
                throw new KeyNotFoundException($"Destination economic facility '{destinationFacilityId}' was not found.");

            if (FindActiveHaulLocked(carrierEntityId) is not null)
                throw new InvalidOperationException($"{carrier.Label} already has a haul. Cancel it under Logistics → Active & Recent Transport Orders.");

            if (carrier.CargoHold is null)
            {
                carrier = carrier with
                {
                    CargoHold = LocationInventory.CreateEmpty(carrier.Id, observerId, holdSpec.ToPoolCapacities()),
                };
                planetaryEntities[carrier.Id] = carrier;
                IndexBodyEntityLocked(carrier);
            }
        }

        var now = simulation.AtTicks;
        var orderId = FormattableString.Invariant($"haul-{nextLogisticsSeq++:000000}");
        var order = new TransportOrder(
            orderId,
            observerId,
            summary.Id.Value,
            localBodyId,
            domain,
            carrierEntityId,
            originFacilityId,
            destinationFacilityId,
            commodityId,
            Math.Min(targetMassKg, holdSpec.MaxMassKg),
            repeat,
            TransportOrderState.Planned,
            ReservedMassKg: 0.0,
            LoadedMassKg: 0.0,
            ActionStartedAtTicks: now,
            ActionCompletesAtTicks: null,
            StatusMessage: $"Dispatching {domain} carrier.");

        lock (gate)
            transportOrders[orderId] = order;

        var pending = new List<TerrestrialEventSpec>();
        order = AdvanceTransportOrderState(order, world, now, pending);
        return order;
    }

    private TransportOrder? FindActiveHaulLocked(string carrierEntityId) =>
        transportOrders.Values.FirstOrDefault(order =>
            string.Equals(order.CarrierEntityId, carrierEntityId, StringComparison.Ordinal)
            && order.State is not (TransportOrderState.Delivered or TransportOrderState.Cancelled));

    /// <summary>Safely cancels an active haul order, releasing origin reservations while preserving any onboard cargo inside the rover.</summary>
    public TransportOrder CancelTransportOrder(string orderId)
    {
        lock (gate)
        {
            if (!transportOrders.TryGetValue(orderId, out var order))
                throw new KeyNotFoundException($"Transport order '{orderId}' was not found.");
            if (order.State is TransportOrderState.Delivered or TransportOrderState.Cancelled)
                return order;

            if (order.ReservedMassKg > 1e-6 && economicFacilities.TryGetValue(order.OriginFacilityId, out var origin))
            {
                var flushed = FlushFacilityLocked(order.OriginFacilityId);
                var released = flushed with { Inventory = flushed.Inventory.ReleaseReservation(order.CommodityId, order.ReservedMassKg) };
                economicFacilities[order.OriginFacilityId] = released;
                ScheduleFacilityLocked(released);
            }

            // Stop carrier movement cleanly while preserving any onboard cargo inside CargoHold.
            if (planetaryEntities.TryGetValue(order.CarrierEntityId, out var carrier) && carrier.ActiveRoute is not null)
            {
                var stopped = carrier with
                {
                    ActiveRoute = null,
                    CurrentSpeedMps = 0,
                    OrderedSpeedMps = 0,
                    OperationalState = PlanetaryOperationalState.Stationary,
                    StatusReason = "Haul order cancelled (cargo retained in hold).",
                };
                planetaryEntities[carrier.Id] = stopped;
                IndexBodyEntityLocked(stopped);
                ScheduleBoundaryLocked(ScheduledBoundaryDomain.PlanetaryEntity, stopped.Id, null);
            }

            var cancelled = order with
            {
                State = TransportOrderState.Cancelled,
                ReservedMassKg = 0.0,
                ActionCompletesAtTicks = null,
                StatusMessage = order.LoadedMassKg > 0
                    ? $"Cancelled; {order.LoadedMassKg:N0} kg {order.CommodityId} safely retained in vehicle hold."
                    : "Cancelled by operator.",
            };
            transportOrders[orderId] = cancelled;
            ScheduleTransportOrderLocked(cancelled);
            return cancelled;
        }
    }

    public ImmutableArray<TransportOrder> GetBodyTransportOrders(SystemId systemId, string localBodyId)
    {
        lock (gate)
        {
            return [.. transportOrders.Values
                .Where(o => string.Equals(o.SystemId, systemId.Value, StringComparison.Ordinal)
                    && string.Equals(o.BodyId, localBodyId, StringComparison.Ordinal))
                .OrderBy(o => o.OrderId, StringComparer.Ordinal)];
        }
    }

    public ImmutableArray<InfrastructureLink> GetBodyInfrastructureLinks(SystemId systemId, string localBodyId)
    {
        lock (gate)
        {
            return [.. infrastructureLinks.Values
                .Where(l => string.Equals(l.SystemId, systemId.Value, StringComparison.Ordinal)
                    && string.Equals(l.BodyId, localBodyId, StringComparison.Ordinal))
                .OrderBy(l => l.LinkId, StringComparer.Ordinal)];
        }
    }

    /// <summary>Called when a planetary entity finishes its movement leg so any attached TransportOrder progresses immediately.</summary>
    private void OnPlanetaryEntityArrivedForLogistics(
        string entityId,
        PlanetaryGeography.PlanetaryWorld world,
        long atTicks,
        List<TerrestrialEventSpec> pendingEvents)
    {
        TransportOrder? active = null;
        lock (gate)
        {
            foreach (var o in transportOrders.Values)
            {
                if (string.Equals(o.CarrierEntityId, entityId, StringComparison.Ordinal)
                    && o.State is TransportOrderState.MovingToOrigin or TransportOrderState.InTransit)
                {
                    active = o;
                    break;
                }
            }
        }
        if (active is null)
            return;

        AdvanceTransportOrderState(active, world, atTicks, pendingEvents);
    }

    private void AdvanceDueTransportOrders(
        HashSet<string> orderIds,
        long targetTicks,
        PlanetarySurveyPacks? surveyPacks,
        Dictionary<string, PlanetaryGeography.PlanetaryWorld> worldCache,
        List<TerrestrialEventSpec> pendingEvents)
    {
        List<TransportOrder> due;
        lock (gate)
        {
            due = orderIds
                .Where(id => transportOrders.ContainsKey(id))
                .Select(id => transportOrders[id])
                .OrderBy(o => o.SystemId, StringComparer.Ordinal)
                .ThenBy(o => o.BodyId, StringComparer.Ordinal)
                .ThenBy(o => o.OrderId, StringComparer.Ordinal)
                .ToList();
        }

        foreach (var order in due)
        {
            var bodyKey = BodyScopeKey(order.SystemId, order.BodyId);
            if (!worldCache.TryGetValue(bodyKey, out var world))
            {
                var summary = ResolveSummary(SystemId.Parse(order.SystemId));
                world = InspectBodyGeography(summary, order.BodyId, surveyPacks);
                worldCache[bodyKey] = world;
            }
            AdvanceTransportOrderState(order, world, targetTicks, pendingEvents);
        }
    }

    private TransportOrder AdvanceTransportOrderState(
        TransportOrder order,
        PlanetaryGeography.PlanetaryWorld world,
        long atTicks,
        List<TerrestrialEventSpec> pendingEvents)
    {
        var radiusKm = PlanetaryGeodesics.MeanRadiusKm(world.Shape, world.Body.RadiusKm);
        var current = order;

        // Loop at most 4 immediate transitions (e.g. Planned -> Loading if already docked, or Loading -> InTransit -> Unloading if short).
        for (var step = 0; step < 4; step++)
        {
            ScopedPlanetaryEntityRecord carrier;
            ScopedPlanetaryEntityRecord originEnt;
            ScopedPlanetaryEntityRecord destEnt;
            lock (gate)
            {
                if (!transportOrders.TryGetValue(current.OrderId, out current!))
                    return order;
                if (current.State is TransportOrderState.Delivered or TransportOrderState.Cancelled)
                    return current;
                if (!planetaryEntities.TryGetValue(current.CarrierEntityId, out carrier!)
                    || !planetaryEntities.TryGetValue(current.OriginFacilityId, out originEnt!)
                    || !planetaryEntities.TryGetValue(current.DestinationFacilityId, out destEnt!))
                {
                    current = current with
                    {
                        State = TransportOrderState.Blocked,
                        ActionCompletesAtTicks = null,
                        StatusMessage = "Carrier or endpoint facility was removed.",
                    };
                    transportOrders[current.OrderId] = current;
                    ScheduleTransportOrderLocked(current);
                    return current;
                }
            }

            var liveCarrierLoc = PlanetaryOperationsEngine.SampleEntity(carrier, world, atTicks).Location;
            var distToOriginKm = PlanetaryGeodesics.GreatCircleDistanceKm(liveCarrierLoc, originEnt.Location, radiusKm);
            var distToDestKm = PlanetaryGeodesics.GreatCircleDistanceKm(liveCarrierLoc, destEnt.Location, radiusKm);
            var holdSpec = CargoHoldSpec.TryForPlanetaryEntity(carrier.Kind) ?? CargoHoldSpec.CargoRoverDefault;
            var dockingKm = DockingProximityFor(current.Domain);
            var requiredTerminal = CargoHoldSpec.RequiredTerminalCapability(current.Domain);

            if (current.State is TransportOrderState.Planned or TransportOrderState.MovingToOrigin
                || (current.State == TransportOrderState.Blocked && current.LoadedMassKg <= 1e-6))
            {
                if (distToOriginKm > dockingKm)
                {
                    if (carrier.ActiveRoute is not null && current.State == TransportOrderState.MovingToOrigin)
                        return current;

                    var originApproach = ResolveCarrierApproachPoint(carrier, world, originEnt.Location, radiusKm);
                    var returnWaypoints = BuildReturnWaypoints(current.CachedOutboundWaypoints, originApproach);
                    var (routed, _) = RouteCarrierBetween(carrier, world, atTicks, originApproach,
                        returnWaypoints,
                        current.OriginFacilityId, current.DestinationFacilityId, isLaden: false);
                    CommitPlanetaryEntityUpdate(routed, world);

                    lock (gate)
                    {
                        current = current with
                        {
                            State = TransportOrderState.MovingToOrigin,
                            ActionStartedAtTicks = atTicks,
                            ActionCompletesAtTicks = null,
                            StatusMessage = $"En route to origin ({distToOriginKm:F1} km).",
                        };
                        transportOrders[current.OrderId] = current;
                        ScheduleTransportOrderLocked(current);
                    }
                    return current;
                }

                // Docked at Origin -> Verify Terminal Compatibility, Reserve stock, and start timed Loading!
                lock (gate)
                {
                    SweepExtractorIntoFacilityLocked(current.OriginFacilityId, atTicks);
                    var originFac = FlushFacilityLocked(current.OriginFacilityId);
                    if (requiredTerminal is not null && !FacilityHasOperationalCapability(originFac, requiredTerminal))
                    {
                        var nextRetry = current.Repeat ? checked(atTicks + RepeatRetryPollTicks) : (long?)null;
                        current = current with
                        {
                            State = TransportOrderState.Blocked,
                            ActionStartedAtTicks = atTicks,
                            ActionCompletesAtTicks = nextRetry,
                            StatusMessage = $"Origin '{originFac.Name}' lacks required '{requiredTerminal}' module for {current.Domain} loading.",
                        };
                        transportOrders[current.OrderId] = current;
                        ScheduleTransportOrderLocked(current);
                        pendingEvents.Add(new(current.SystemId, current.BodyId, current.OrderId, atTicks, EventShipmentBlocked,
                            current.StatusMessage!, ShouldInterrupt: false));
                        return current;
                    }

                    var hold = carrier.CargoHold ?? LocationInventory.CreateEmpty(carrier.Id, current.OwnerId, holdSpec.ToPoolCapacities());
                    var holdRoom = hold.MaxDepositableKg(current.CommodityId);
                    var avail = originFac.Inventory.AvailableKg(current.CommodityId);
                    var toLoad = Math.Min(current.TargetMassKg, Math.Min(holdRoom, avail));

                    if (toLoad <= 1e-4)
                    {
                        var nextRetry = current.Repeat ? checked(atTicks + RepeatRetryPollTicks) : (long?)null;
                        current = current with
                        {
                            State = TransportOrderState.Blocked,
                            ActionStartedAtTicks = atTicks,
                            ActionCompletesAtTicks = nextRetry,
                            StatusMessage = $"Waiting at origin for available '{current.CommodityId}'.",
                        };
                        transportOrders[current.OrderId] = current;
                        ScheduleTransportOrderLocked(current);
                        return current;
                    }

                    var reservedOrigin = originFac with { Inventory = originFac.Inventory.Reserve(current.CommodityId, toLoad) };
                    economicFacilities[current.OriginFacilityId] = reservedOrigin;
                    ScheduleFacilityLocked(reservedOrigin);

                    var loadDurationSec = Math.Max(1.0, Math.Ceiling(toLoad / holdSpec.TransferRateKgPerSecond));
                    var completesAt = checked(atTicks + (long)(loadDurationSec * TimeSpan.TicksPerSecond));
                    current = current with
                    {
                        State = TransportOrderState.Loading,
                        ReservedMassKg = toLoad,
                        ActionStartedAtTicks = atTicks,
                        ActionCompletesAtTicks = completesAt,
                        StatusMessage = $"Loading {toLoad:N0} kg {current.CommodityId}.",
                    };
                    transportOrders[current.OrderId] = current;
                    ScheduleTransportOrderLocked(current);
                }
                return current;
            }

            if (current.State == TransportOrderState.Loading)
            {
                if (current.ActionCompletesAtTicks is { } doneAt && atTicks < doneAt)
                    return current;

                // Complete Loading -> atomic transfer Origin(reserved) -> Carrier.CargoHold!
                lock (gate)
                {
                    var originFac = FlushFacilityLocked(current.OriginFacilityId);
                    var hold = carrier.CargoHold ?? LocationInventory.CreateEmpty(carrier.Id, current.OwnerId, holdSpec.ToPoolCapacities());
                    var (nextOriginInv, nextHold, moved) = LocationInventory.Transfer(
                        originFac.Inventory, hold, current.CommodityId, current.ReservedMassKg, fromReserved: true, allowPartial: true);
                    economicFacilities[current.OriginFacilityId] = originFac with { Inventory = nextOriginInv };
                    ScheduleFacilityLocked(economicFacilities[current.OriginFacilityId]);
                    RescheduleContinuousLinksForFacilityLocked(current.OriginFacilityId);

                    carrier = carrier with { CargoHold = nextHold };
                    planetaryEntities[carrier.Id] = carrier;
                    IndexBodyEntityLocked(carrier);

                    current = current with
                    {
                        State = TransportOrderState.InTransit,
                        ReservedMassKg = 0.0,
                        LoadedMassKg = nextHold.StoredKg(current.CommodityId),
                        ActionStartedAtTicks = atTicks,
                        ActionCompletesAtTicks = null,
                        StatusMessage = $"Transporting {nextHold.StoredKg(current.CommodityId):N0} kg {current.CommodityId} to destination.",
                    };
                    transportOrders[current.OrderId] = current;
                    ScheduleTransportOrderLocked(current);
                }

                // Dispatch carrier toward destination (caching Auto A* waypoints on Trip #1!).
                if (distToDestKm > dockingKm)
                {
                    var destApproach = ResolveCarrierApproachPoint(carrier, world, destEnt.Location, radiusKm);
                    var (routed, outboundWaypoints) = RouteCarrierBetween(carrier, world, atTicks, destApproach,
                        current.CachedOutboundWaypoints, current.OriginFacilityId, current.DestinationFacilityId, isLaden: true);
                    CommitPlanetaryEntityUpdate(routed, world);
                    if (current.CachedOutboundWaypoints.IsDefaultOrEmpty && !outboundWaypoints.IsDefaultOrEmpty)
                    {
                        lock (gate)
                        {
                            current = current with { CachedOutboundWaypoints = outboundWaypoints };
                            transportOrders[current.OrderId] = current;
                        }
                    }
                    return current;
                }
                continue;
            }

            if (current.State == TransportOrderState.InTransit
                || (current.State == TransportOrderState.Blocked && current.LoadedMassKg > 1e-6))
            {
                if (distToDestKm > dockingKm)
                {
                    if (carrier.ActiveRoute is not null)
                        return current;
                    var destApproach = ResolveCarrierApproachPoint(carrier, world, destEnt.Location, radiusKm);
                    var (routed, outboundWaypoints) = RouteCarrierBetween(carrier, world, atTicks, destApproach,
                        current.CachedOutboundWaypoints, current.OriginFacilityId, current.DestinationFacilityId, isLaden: true);
                    CommitPlanetaryEntityUpdate(routed, world);
                    if (current.CachedOutboundWaypoints.IsDefaultOrEmpty && !outboundWaypoints.IsDefaultOrEmpty)
                    {
                        lock (gate)
                        {
                            current = current with { CachedOutboundWaypoints = outboundWaypoints };
                            transportOrders[current.OrderId] = current;
                        }
                    }
                    return current;
                }

                // Docked at Destination -> Verify Terminal Compatibility + storage headroom, then begin timed Unloading!
                lock (gate)
                {
                    var destFac = FlushFacilityLocked(current.DestinationFacilityId);
                    var hold = carrier.CargoHold ?? LocationInventory.CreateEmpty(carrier.Id, current.OwnerId, holdSpec.ToPoolCapacities());
                    var onboard = hold.StoredKg(current.CommodityId);
                    if (requiredTerminal is not null && !FacilityHasOperationalCapability(destFac, requiredTerminal))
                    {
                        var nextRetry = current.Repeat ? checked(atTicks + RepeatRetryPollTicks) : (long?)null;
                        current = current with
                        {
                            State = TransportOrderState.Blocked,
                            LoadedMassKg = onboard,
                            ActionStartedAtTicks = atTicks,
                            ActionCompletesAtTicks = nextRetry,
                            StatusMessage = $"Destination '{destFac.Name}' lacks required '{requiredTerminal}' module; {onboard:N0} kg {current.CommodityId} safely retained aboard carrier.",
                        };
                        transportOrders[current.OrderId] = current;
                        ScheduleTransportOrderLocked(current);
                        pendingEvents.Add(new(current.SystemId, current.BodyId, current.OrderId, atTicks, EventShipmentBlocked,
                            current.StatusMessage!, ShouldInterrupt: false));
                        return current;
                    }

                    var destRoom = destFac.Inventory.MaxDepositableKg(current.CommodityId);
                    var toUnload = Math.Min(onboard, destRoom);

                    if (toUnload <= 1e-4)
                    {
                        var nextRetry = current.Repeat ? checked(atTicks + RepeatRetryPollTicks) : (long?)null;
                        current = current with
                        {
                            State = TransportOrderState.Blocked,
                            LoadedMassKg = onboard,
                            ActionStartedAtTicks = atTicks,
                            ActionCompletesAtTicks = nextRetry,
                            StatusMessage = $"Destination storage full; {onboard:N0} kg {current.CommodityId} safely held in carrier.",
                        };
                        transportOrders[current.OrderId] = current;
                        ScheduleTransportOrderLocked(current);
                        pendingEvents.Add(new(current.SystemId, current.BodyId, current.OrderId, atTicks, EventShipmentBlocked,
                            current.StatusMessage!, ShouldInterrupt: false));
                        return current;
                    }

                    var unloadDurationSec = Math.Max(1.0, Math.Ceiling(toUnload / holdSpec.TransferRateKgPerSecond));
                    var completesAt = checked(atTicks + (long)(unloadDurationSec * TimeSpan.TicksPerSecond));
                    current = current with
                    {
                        State = TransportOrderState.Unloading,
                        LoadedMassKg = onboard,
                        ActionStartedAtTicks = atTicks,
                        ActionCompletesAtTicks = completesAt,
                        StatusMessage = $"Unloading {toUnload:N0} kg {current.CommodityId}.",
                    };
                    transportOrders[current.OrderId] = current;
                    ScheduleTransportOrderLocked(current);
                }
                return current;
            }

            if (current.State == TransportOrderState.Unloading)
            {
                if (current.ActionCompletesAtTicks is { } doneAt && atTicks < doneAt)
                    return current;

                // Complete Unloading -> atomic transfer Carrier.CargoHold -> Destination.Inventory!
                lock (gate)
                {
                    var destFac = FlushFacilityLocked(current.DestinationFacilityId);
                    var hold = carrier.CargoHold ?? LocationInventory.CreateEmpty(carrier.Id, current.OwnerId, holdSpec.ToPoolCapacities());
                    var onboard = hold.StoredKg(current.CommodityId);
                    var (nextHold, nextDestInv, delivered) = LocationInventory.Transfer(
                        hold, destFac.Inventory, current.CommodityId, onboard, fromReserved: false, allowPartial: true);

                    var updatedDest = EconomicSimulationEngine.PullConstructionMaterials(destFac with { Inventory = nextDestInv });
                    economicFacilities[current.DestinationFacilityId] = updatedDest;
                    ScheduleFacilityLocked(updatedDest);
                    RescheduleContinuousLinksForFacilityLocked(current.DestinationFacilityId);

                    carrier = carrier with { CargoHold = nextHold };
                    planetaryEntities[carrier.Id] = carrier;
                    IndexBodyEntityLocked(carrier);

                    var remainingOnboard = nextHold.StoredKg(current.CommodityId);
                    if (remainingOnboard > 1e-4)
                    {
                        var nextRetry = current.Repeat ? checked(atTicks + RepeatRetryPollTicks) : (long?)null;
                        current = current with
                        {
                            State = TransportOrderState.Blocked,
                            LoadedMassKg = remainingOnboard,
                            TotalDeliveredKg = current.TotalDeliveredKg + delivered,
                            ActionStartedAtTicks = atTicks,
                            ActionCompletesAtTicks = nextRetry,
                            StatusMessage = $"Partially unloaded {delivered:N0} kg; {remainingOnboard:N0} kg retained (destination full).",
                        };
                        transportOrders[current.OrderId] = current;
                        ScheduleTransportOrderLocked(current);
                        return current;
                    }

                    pendingEvents.Add(new(current.SystemId, current.BodyId, current.OrderId, atTicks, EventShipmentDelivered,
                        $"Delivered {delivered:N0} kg {current.CommodityId} to '{updatedDest.Name}'.", ShouldInterrupt: false));

                    if (current.Repeat)
                    {
                        current = current with
                        {
                            State = TransportOrderState.MovingToOrigin,
                            LoadedMassKg = 0.0,
                            TripsCompleted = current.TripsCompleted + 1,
                            TotalDeliveredKg = current.TotalDeliveredKg + delivered,
                            ActionStartedAtTicks = atTicks,
                            ActionCompletesAtTicks = null,
                            StatusMessage = $"Returning to origin (trip #{current.TripsCompleted + 1} complete).",
                        };
                        transportOrders[current.OrderId] = current;
                        ScheduleTransportOrderLocked(current);
                    }
                    else
                    {
                        current = current with
                        {
                            State = TransportOrderState.Delivered,
                            LoadedMassKg = 0.0,
                            TripsCompleted = current.TripsCompleted + 1,
                            TotalDeliveredKg = current.TotalDeliveredKg + delivered,
                            ActionStartedAtTicks = atTicks,
                            ActionCompletesAtTicks = null,
                            StatusMessage = $"Delivered {delivered:N0} kg {current.CommodityId}.",
                        };
                        transportOrders[current.OrderId] = current;
                        ScheduleTransportOrderLocked(current);
                        return current;
                    }
                }
                // Loop once more to dispatch the return trip cleanly!
                continue;
            }
        }

        return current;
    }

    private static ImmutableArray<PlanetaryWaypoint> BuildReturnWaypoints(
        ImmutableArray<PlanetaryWaypoint> cachedOutbound,
        GeodeticPosition originLocation)
    {
        if (cachedOutbound.IsDefaultOrEmpty)
            return default;

        var builder = ImmutableArray.CreateBuilder<PlanetaryWaypoint>(cachedOutbound.Length);
        // Reverse any intermediate A* waypoints (excluding the outbound endpoint at destination), then terminate at origin.
        for (var i = cachedOutbound.Length - 2; i >= 0; i--)
            builder.Add(cachedOutbound[i]);
        builder.Add(new PlanetaryWaypoint(
            "origin",
            double.RadiansToDegrees(originLocation.LatitudeRadians),
            double.RadiansToDegrees(originLocation.LongitudeRadians),
            IsUserWaypoint: true));
        return builder.ToImmutable();
    }

    private (ScopedPlanetaryEntityRecord Routed, ImmutableArray<PlanetaryWaypoint> ValidatedWaypoints) RouteCarrierBetween(
        ScopedPlanetaryEntityRecord carrier,
        PlanetaryGeography.PlanetaryWorld world,
        long atTicks,
        GeodeticPosition destination,
        ImmutableArray<PlanetaryWaypoint> cachedWaypoints,
        string facilityA,
        string facilityB,
        bool isLaden)
    {
        double roadMultiplier;
        lock (gate)
            roadMultiplier = GetRoadSpeedMultiplierLocked(facilityA, facilityB);

        // Laden rovers climb/cruise slightly slower (~90%) while graded roads grant a real speed boost (1.35x).
        var payloadFactor = isLaden ? 0.90 : 1.0;
        var baseSpeed = carrier.EffectiveMobility.CruiseSpeedMps;
        var orderedSpeed = Math.Min(carrier.EffectiveMobility.MaxSpeedMps * roadMultiplier, baseSpeed * roadMultiplier * payloadFactor);
        var effectiveCarrier = roadMultiplier > 1.0
            ? carrier with { MobilityProfile = carrier.EffectiveMobility with { MaxSpeedMps = carrier.EffectiveMobility.MaxSpeedMps * roadMultiplier } }
            : carrier;

        // Reuse cached validated corridor waypoints in Manual mode on repeat legs -> ZERO redundant A* expansions!
        if (!cachedWaypoints.IsDefaultOrEmpty)
        {
            var reused = cachedWaypoints.Select(w => w with { SpeedMps = orderedSpeed }).ToArray();
            var (updatedCached, _) = PlanetaryOperationsEngine.IssueRouteOrder(
                effectiveCarrier, world, atTicks, reused, PlanetaryRouteMode.Manual, orderedSpeed);
            return (updatedCached, cachedWaypoints);
        }

        var destWp = new PlanetaryWaypoint(
            "dest",
            double.RadiansToDegrees(destination.LatitudeRadians),
            double.RadiansToDegrees(destination.LongitudeRadians),
            SpeedMps: orderedSpeed,
            IsUserWaypoint: true);
        Interlocked.Increment(ref logisticsAutoRouteComputations);
        var (updatedAuto, plan) = PlanetaryOperationsEngine.IssueRouteOrder(
            effectiveCarrier, world, atTicks, [destWp], PlanetaryRouteMode.Auto, orderedSpeed);
        return (updatedAuto, plan.Waypoints);
    }

    /// <summary>Flushes any co-located Phase B extractor output buffer into its facility's LocationInventory at <paramref name="atTicks"/>.</summary>
    private void SweepExtractorIntoFacilityLocked(string facilityId, long atTicks)
    {
        if (!extractionSites.TryGetValue(facilityId, out var site) || !economicFacilities.TryGetValue(facilityId, out var fac))
            return;

        if (site.LastUpdatedTicks < atTicks)
        {
            if (site.Config.Enabled && site.Bottleneck == ExtractionBottleneck.None && site.EffectiveRateKgPerHour > 0)
            {
                var (updated, deltaKg, _) = ExtractionEngine.AdvanceToTick(site, remainingDepositKg: null, atTicks);
                if (deltaKg > 0 && updated.Config.TargetDepositId is { } depId)
                    AddDepositDepletionLocked(updated.SystemId, updated.BodyId, depId, deltaKg);
                site = updated;
            }
            else
            {
                // Advance the clock watermark while paused/full so resuming extraction never back-dates
                // causal boundaries or retroactively credits output for idle time.
                site = site with { LastUpdatedTicks = atTicks };
            }
        }

        if (site.StoredOutputKg > 1e-6)
        {
            fac = FlushFacilityLocked(facilityId);
            var (nextInv, moved) = fac.Inventory.Deposit(site.Config.CommodityId, site.StoredOutputKg, allowPartial: true);
            if (moved > 1e-6)
            {
                economicFacilities[facilityId] = EconomicSimulationEngine.PullConstructionMaterials(fac with { Inventory = nextInv });
                ScheduleFacilityLocked(economicFacilities[facilityId]);
                RescheduleContinuousLinksForFacilityLocked(facilityId);
                var leftover = Math.Max(0.0, site.StoredOutputKg - moved);
                var nextBottleneck = site.Bottleneck == ExtractionBottleneck.OutputStorageFull
                    && site.Config.Enabled && (site.Config.StorageCapacityKg - leftover) > 1e-4
                    ? ExtractionBottleneck.None
                    : site.Bottleneck;
                site = site with { StoredOutputKg = Math.Round(leftover, 4), Bottleneck = nextBottleneck };
            }
        }

        extractionSites[facilityId] = site;
        ScheduleBoundaryLocked(ScheduledBoundaryDomain.ExtractionSite, site.EntityId, ExtractionEngine.NextCausalTick(site, remainingDepositKg: null));
    }

    /// <summary>
    /// Seeds the playable "Sol Industrialization (Luna Bootstrap)" scenario at Mare Tranquillitatis with zero debug spawns required:
    /// Lunar Base Alpha (power, smelter, sintering kiln, fabricator, construction bay, finite starter supplies),
    /// Tranquillitatis Extraction Outpost (active ilmenite extractor on moon-moon-dep-001),
    /// a starter PowerConduit + GradedRoad corridor, and Rover-1 CargoRover ready to haul.
    /// </summary>
    public void SeedSolIndustrializationLunaBootstrap(PlanetarySurveyPacks? surveyPacks = null)
    {
        var sol = GalacticSectorRegistry.AuthoredSol;
        var lunaWorld = InspectBodyGeography(sol, "moon-moon", surveyPacks);

        // Locate two clean, nearby flat Mare Tranquillitatis sites (~14 km apart, both inside moon-moon-dep-001's 165 km footprint).
        var hubLoc = FindValidLunarMarePoint(lunaWorld, 8.5, 31.4);
        var mineLoc = FindValidLunarMarePoint(lunaWorld, 8.85, 31.75);
        var roverLoc = FindValidLunarMarePoint(lunaWorld, 8.86, 31.77);

        // 1. Lunar Base Alpha — Central Processing, Fabrication, Construction, Habitation & Spaceport Hub.
        var hubEntity = PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld,
            PlanetaryEntityKind.SurfaceFacility, hubLoc, 0, label: "Lunar Base Alpha");
        InitializeEconomicFacility(
            "civ-sol", sol, "moon-moon", hubEntity.Id,
            nameOverride: "Lunar Base Alpha",
            starterModuleBlueprints:
            [
                "fission-reactor-small",
                "solar-power-array",
                "solar-power-array",
                "bulk-storage-yard",
                "ore-smelter-line",
                "sintering-kiln-line",
                "parts-fabricator-line",
                "construction-bay",
                "spaceport-pad",
                "habitation-module",
                "civic-services-module",
                "research-lab",
            ],
            initialStock:
            [
                new(EconomyMaterials.StructuralFrames, 3_500),
                new(EconomyMaterials.MachineryParts, 2_500),
                new(EconomyMaterials.ElectronicComponents, 1_200),
                new(EconomyMaterials.SilicateCeramics, 800),
                new(EconomyMaterials.TitaniumAlloy, 1_200),
                new(EconomyMaterials.SteelAlloy, 1_500),
                new(EconomyMaterials.WaterIce, 2_000),
                new(EconomyMaterials.RefinedPropellant, 30_000),
                new(EconomyMaterials.Water, 3_000),
                new(EconomyMaterials.Oxygen, 3_500),
                new(EconomyMaterials.LifeSupportConsumables, 4_000),
            ],
            seedWorkforceCapacity: 30.0,
            startOperational: true);
        AddPopulationCohort("civ-sol", sol, "moon-moon", hubEntity.Id, WorkforceSkillTier.General, 16, notes: "Lunar operations crew");
        AddPopulationCohort("civ-sol", sol, "moon-moon", hubEntity.Id, WorkforceSkillTier.Technician, 12, notes: "Refinery & logistics technicians");
        AddPopulationCohort("civ-sol", sol, "moon-moon", hubEntity.Id, WorkforceSkillTier.Engineer, 8, notes: "Base engineers");

        // 2. Tranquillitatis Extraction Outpost — Active Ilmenite Mine (powered via local PowerConduit from Lunar Base Alpha!).
        var mineEntity = PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld,
            PlanetaryEntityKind.SurfaceFacility, mineLoc, 0, label: "Tranquillitatis Mine");
        InitializeEconomicFacility(
            "civ-sol", sol, "moon-moon", mineEntity.Id,
            nameOverride: "Tranquillitatis Mine",
            starterModuleBlueprints: ["bulk-storage-yard"],
            initialStock: null,
            seedWorkforceCapacity: 12.0,
            startOperational: true);
        ConfigureExtractor(
            "civ-sol", isOmniscient: false, sol, "moon-moon", mineEntity.Id,
            new ExtractorConfiguration(
                ExtractionMode.SolidExcavation,
                EconomyMaterials.TitaniumIlmenite,
                "moon-moon-dep-001",
                NominalRateKgPerHour: 1_500.0,
                StorageCapacityKg: 25_000.0,
                Enabled: true),
            surveyPacks);

        // 3. Starter local PowerConduit + GradedRoad connecting Lunar Base Alpha and Tranquillitatis Mine.
        BuildInfrastructureLink("civ-sol", sol, "moon-moon", InfrastructureLinkKind.PowerConduit,
            hubEntity.Id, mineEntity.Id, skipMaterialCost: true, surveyPacks);
        BuildInfrastructureLink("civ-sol", sol, "moon-moon", InfrastructureLinkKind.GradedRoad,
            hubEntity.Id, mineEntity.Id, skipMaterialCost: true, surveyPacks);

        // 4. Rover-1 "Tranquillitatis Hauler" — 15 t CargoRover stationed at the Mine ready for hauling.
        PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld,
            PlanetaryEntityKind.CargoRover, roverLoc, 0, label: "Rover-1 Hauler");

        // 5. Earth Staryard Orbital Logistics Hub + Cislunar Orbital Freighter (staffed by real orbital cohorts!).
        var yardFac = InitializeEconomicFacility(
            "civ-sol", sol, "station-staryard",
            entityId: null,
            nameOverride: "Earth Staryard",
            starterModuleBlueprints: ["solar-power-array", "solar-power-array", "bulk-storage-yard", "orbital-dock", "habitation-module", "civic-services-module"],
            initialStock:
            [
                new(EconomyMaterials.RefinedPropellant, 120_000),
                new(EconomyMaterials.StructuralFrames, 4_000),
                new(EconomyMaterials.MachineryParts, 2_500),
                new(EconomyMaterials.ElectronicComponents, 1_500),
                new(EconomyMaterials.Water, 3_000),
                new(EconomyMaterials.Oxygen, 3_500),
                new(EconomyMaterials.LifeSupportConsumables, 4_000),
            ],
            seedWorkforceCapacity: 24.0,
            startOperational: true);
        AddPopulationCohort("civ-sol", sol, "station-staryard", yardFac.FacilityId, WorkforceSkillTier.General, 12, notes: "Dockyard crew");
        AddPopulationCohort("civ-sol", sol, "station-staryard", yardFac.FacilityId, WorkforceSkillTier.Technician, 12, notes: "Orbital logistics technicians");
        AddPopulationCohort("civ-sol", sol, "station-staryard", yardFac.FacilityId, WorkforceSkillTier.Engineer, 8, notes: "Staryard engineers");
        SpawnVessel(sol, "freighter", anchorBodyId: "station-staryard", customName: "Cislunar Clipper", observerIdToMarkVisited: "civ-sol");
    }

    private GeodeticPosition FindValidLunarMarePoint(PlanetaryGeography.PlanetaryWorld world, double latDeg, double lonDeg)
    {
        var initial = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(latDeg), double.DegreesToRadians(lonDeg), 0));
        if (ValidatePlanetaryPlacement(GalacticSectorRegistry.AuthoredSol.Id, "moon-moon", world,
            PlanetaryEntityKind.SurfaceFacility, initial, 0).IsValid)
            return initial;

        for (var i = 1; i <= 36; i++)
        {
            var candidate = PlanetaryCoordinates.Normalize(new(
                double.DegreesToRadians(latDeg + ((i % 6) - 2) * 0.12),
                double.DegreesToRadians(lonDeg + ((i / 6) - 2) * 0.12),
                0));
            if (ValidatePlanetaryPlacement(GalacticSectorRegistry.AuthoredSol.Id, "moon-moon", world,
                PlanetaryEntityKind.SurfaceFacility, candidate, 0).IsValid)
                return candidate;
        }
        return initial;
    }
}
