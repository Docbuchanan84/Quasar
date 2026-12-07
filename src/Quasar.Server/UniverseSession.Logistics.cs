using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record CargoCarrierView(
    string EntityId,
    string Label,
    string Kind,
    string Domain,
    double MaxMassKg,
    double StoredMassKg,
    ImmutableArray<CommodityStock> Stocks);

public sealed record TransportOrderView(
    string OrderId,
    string OwnerId,
    string SystemId,
    string BodyId,
    string Domain,
    string CarrierEntityId,
    string OriginFacilityId,
    string DestinationFacilityId,
    string CommodityId,
    double TargetMassKg,
    bool Repeat,
    string State,
    double ReservedMassKg,
    double LoadedMassKg,
    int TripsCompleted,
    double TotalDeliveredKg,
    string? StatusMessage,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long? ActionCompletesAtTicks);

public sealed record SurfaceToOrbitTransferView(
    string TransferId,
    string OwnerId,
    string SystemId,
    string SurfaceBodyId,
    string SurfaceFacilityId,
    string OrbitalBodyId,
    string OrbitalFacilityId,
    bool IsAscent,
    string CommodityId,
    double MassKg,
    double RequiredDeltaVMps,
    double PropellantConsumedKg,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long LaunchedAtTicks,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long ArrivesAtTicks,
    string State,
    string? StatusMessage);

public sealed record ScheduledCorridorServiceView(
    string ServiceId,
    string OwnerId,
    string SystemId,
    string BodyId,
    string Domain,
    string OriginFacilityId,
    string DestinationFacilityId,
    string CommodityId,
    int VehicleCount,
    double CapacityPerVehicleKg,
    double RoundTripSeconds,
    double TransferSeconds,
    bool Active,
    int TripsCompleted,
    double TotalDeliveredKg,
    string? StatusMessage,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long? NextDeliveryTicks);

public sealed record BodyLogisticsView(
    string InstanceId,
    long Revision,
    string SystemId,
    string BodyId,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    ImmutableArray<CargoCarrierView> Carriers,
    ImmutableArray<TransportOrderView> TransportOrders,
    ImmutableArray<InfrastructureLink> InfrastructureLinks,
    ImmutableArray<SurfaceToOrbitTransferView> SurfaceToOrbitTransfers,
    ImmutableArray<SpacecraftCargoRecord> SpacecraftCargo,
    ImmutableArray<ResupplyPolicy> ResupplyPolicies,
    ImmutableArray<ScheduledCorridorServiceView> CorridorServices);

public sealed record LogisticsMutationView(
    string InstanceId,
    long Revision,
    BodyLogisticsView Logistics,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TransportOrderView? Order = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InfrastructureLink? Link = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SurfaceToOrbitTransferView? SurfaceToOrbit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SpacecraftCargoRecord? SpacecraftCargo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ResupplyPolicy? ResupplyPolicy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ScheduledCorridorServiceView? CorridorService = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PropulsionPerformance? Propulsion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double TransferredKg = 0.0);

public sealed partial class UniverseSession
{
    public BodyLogisticsView GetBodyLogistics(
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint = null)
    {
        if (string.IsNullOrWhiteSpace(localBodyId))
            throw new ArgumentException("Body ID is required.", nameof(localBodyId));

        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        if (observer.Mode == UniverseViewMode.Civilization
            && level < SystemKnowledgeLevel.Surveyed
            && !knowledge.IsBodySurveyed(new(summary.Id, localBodyId)))
        {
            throw new KeyNotFoundException("Planetary logistics are not visible to this observer.");
        }

        current.FlushBodyContinuousLinks(summary.Id, localBodyId);

        long currentRev;
        long atTicks;
        lock (gate)
        {
            currentRev = revision;
            atTicks = current.AtTicks;
        }

        var isOmniscient = observer.Mode == UniverseViewMode.Omniscient;
        var entities = current.GetPlanetaryEntities(summary.Id, localBodyId);
        var carriers = ImmutableArray.CreateBuilder<CargoCarrierView>();
        foreach (var e in entities)
        {
            if (CargoHoldSpec.TryForPlanetaryEntity(e.Kind) is not { } spec) continue;
            if (!isOmniscient && !string.Equals(e.EffectiveOwnerId, observer.ObserverId, StringComparison.Ordinal)) continue;
            var stocks = e.CargoHold?.Stocks ?? [];
            var stored = stocks.IsDefaultOrEmpty ? 0.0 : stocks.Sum(s => s.StoredKg);
            var domain = CargoHoldSpec.DomainForPlanetaryEntity(e.Kind).ToString();
            carriers.Add(new(e.Id, e.Label, e.Kind.ToString(), domain, spec.MaxMassKg,
                Math.Round(stored, 2), stocks));
        }

        var orders = current.GetBodyTransportOrders(summary.Id, localBodyId)
            .Where(o => isOmniscient || string.Equals(o.OwnerId, observer.ObserverId, StringComparison.Ordinal))
            .Select(ToTransportOrderView)
            .ToImmutableArray();

        var links = current.GetBodyInfrastructureLinks(summary.Id, localBodyId)
            .Where(l => isOmniscient || string.Equals(l.OwnerId, observer.ObserverId, StringComparison.Ordinal))
            .ToImmutableArray();

        var stoTransfers = current.GetSystemSurfaceToOrbitTransfers(summary.Id)
            .Where(t => (isOmniscient || string.Equals(t.OwnerId, observer.ObserverId, StringComparison.Ordinal))
                && (string.Equals(t.SurfaceBodyId, localBodyId, StringComparison.Ordinal)
                    || string.Equals(t.OrbitalBodyId, localBodyId, StringComparison.Ordinal)))
            .Select(ToStoView)
            .ToImmutableArray();

        var shipCargo = current.GetSystemSpacecraftCargo(summary.Id)
            .Where(c => isOmniscient || string.Equals(c.OwnerId, observer.ObserverId, StringComparison.Ordinal))
            .ToImmutableArray();

        var policies = current.GetBodyResupplyPolicies(summary.Id, localBodyId)
            .Where(p => isOmniscient || string.Equals(p.OwnerId, observer.ObserverId, StringComparison.Ordinal))
            .ToImmutableArray();

        var corridors = current.GetBodyCorridorServices(summary.Id, localBodyId)
            .Where(c => isOmniscient || string.Equals(c.OwnerId, observer.ObserverId, StringComparison.Ordinal))
            .Select(ToCorridorView)
            .ToImmutableArray();

        return new(currentInstance, currentRev, summary.Id.Value, localBodyId, atTicks,
            carriers.ToImmutable(), orders, links, stoTransfers, shipCargo, policies, corridors);
    }

    public LogisticsMutationView AssignHaulOrder(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string carrierEntityId,
        string originFacilityId,
        string destinationFacilityId,
        string commodityId,
        double targetMassKg,
        bool repeat)
    {
        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyVisible(observer, summary, localBodyId, level, knowledge);

        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        TransportOrder created;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before assigning a haul order.");
            created = current.AssignPlanetaryHaulOrder(owner, summary, localBodyId, carrierEntityId,
                originFacilityId, destinationFacilityId, commodityId.Trim(), targetMassKg, repeat, surveyPacks);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }

        var logistics = GetBodyLogistics(observer, systemIdText, localBodyId, sectorHint);
        return new(currentInstance, nextRev, logistics, Order: ToTransportOrderView(created));
    }

    public LogisticsMutationView CancelHaulOrder(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string orderId)
    {
        var (current, currentInstance, _, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        TransportOrder cancelled;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before cancelling a haul order.");
            cancelled = current.CancelTransportOrder(orderId);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }

        var logistics = GetBodyLogistics(observer, systemIdText, localBodyId, sectorHint);
        return new(currentInstance, nextRev, logistics, Order: ToTransportOrderView(cancelled));
    }

    public LogisticsMutationView BuildInfrastructure(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string kindText,
        string fromFacilityId,
        string toFacilityId,
        string? commodityId = null)
    {
        var kind = (kindText?.Trim().ToLowerInvariant()) switch
        {
            "road" or "gradedroad" or "graded-road" => InfrastructureLinkKind.GradedRoad,
            "power" or "powerconduit" or "power-conduit" => InfrastructureLinkKind.PowerConduit,
            "pipeline" or "pipe" => InfrastructureLinkKind.Pipeline,
            "conveyor" or "belt" => InfrastructureLinkKind.Conveyor,
            _ => throw new ArgumentException("Infrastructure kind must be 'GradedRoad', 'PowerConduit', 'Pipeline', or 'Conveyor'."),
        };

        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyVisible(observer, summary, localBodyId, level, knowledge);

        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        InfrastructureLink built;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before building infrastructure.");
            built = current.BuildInfrastructureLink(owner, summary, localBodyId, kind,
                fromFacilityId, toFacilityId, skipMaterialCost: false, surveyPacks, commodityId);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }

        var logistics = GetBodyLogistics(observer, systemIdText, localBodyId, sectorHint);
        return new(currentInstance, nextRev, logistics, Link: built);
    }

    public SurfaceToOrbitEstimate EstimateSurfaceToOrbit(
        UniverseObserver observer,
        string systemIdText,
        string surfaceBodyId,
        SectorAddress? sectorHint,
        double payloadMassKg,
        bool isAscent)
    {
        var (current, _, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyVisible(observer, summary, surfaceBodyId, level, knowledge);
        return current.EstimateSurfaceToOrbitTransfer(summary, surfaceBodyId, payloadMassKg, isAscent, surveyPacks);
    }

    public LogisticsMutationView LaunchSurfaceToOrbit(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string surfaceBodyId,
        string surfaceFacilityId,
        string orbitalBodyId,
        string orbitalFacilityId,
        bool isAscent,
        string commodityId,
        double massKg,
        SectorAddress? sectorHint)
    {
        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyVisible(observer, summary, surfaceBodyId, level, knowledge);

        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        SurfaceToOrbitTransfer launched;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before launching a surface-to-orbit transfer.");
            launched = current.LaunchSurfaceToOrbitTransfer(owner, summary, surfaceBodyId, surfaceFacilityId,
                orbitalBodyId, orbitalFacilityId, isAscent, commodityId.Trim(), massKg, surveyPacks);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }

        var viewBodyId = isAscent ? surfaceBodyId : orbitalBodyId;
        var logistics = GetBodyLogistics(observer, systemIdText, viewBodyId, sectorHint);
        return new(currentInstance, nextRev, logistics, SurfaceToOrbit: ToStoView(launched));
    }

    public LogisticsMutationView DockSpacecraft(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string bodyId,
        string shipId,
        string orbitalFacilityId,
        SectorAddress? sectorHint)
    {
        var (current, currentInstance, summary, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        SpacecraftCargoRecord rec;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before docking.");
            rec = current.DockSpacecraftAtFacility(owner, summary, shipId, orbitalFacilityId);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var logistics = GetBodyLogistics(observer, systemIdText, bodyId, sectorHint);
        return new(currentInstance, nextRev, logistics, SpacecraftCargo: rec);
    }

    public LogisticsMutationView UndockSpacecraft(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string bodyId,
        string shipId,
        SectorAddress? sectorHint)
    {
        var (current, currentInstance, summary, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        SpacecraftCargoRecord rec;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before undocking.");
            rec = current.UndockSpacecraft(owner, summary.Id, shipId);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var logistics = GetBodyLogistics(observer, systemIdText, bodyId, sectorHint);
        return new(currentInstance, nextRev, logistics, SpacecraftCargo: rec);
    }

    public LogisticsMutationView TransferSpacecraftCargo(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string bodyId,
        string shipId,
        string commodityId,
        double massKg,
        bool loadOntoShip,
        SectorAddress? sectorHint)
    {
        var (current, currentInstance, summary, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        SpacecraftCargoRecord rec;
        double moved;
        PropulsionPerformance? perf;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before transferring spacecraft cargo.");
            (rec, moved, perf) = current.TransferSpacecraftCargo(owner, summary, shipId, commodityId.Trim(), massKg, loadOntoShip);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var logistics = GetBodyLogistics(observer, systemIdText, bodyId, sectorHint);
        return new(currentInstance, nextRev, logistics, SpacecraftCargo: rec, Propulsion: perf, TransferredKg: moved);
    }

    public LogisticsMutationView RefuelSpacecraftFromDock(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string bodyId,
        string shipId,
        double? requestedMassKg,
        SectorAddress? sectorHint)
    {
        var (current, currentInstance, summary, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        double transferred;
        PropulsionPerformance perf;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before refuelling from dock.");
            (transferred, perf) = current.RefuelSpacecraftFromFacility(owner, summary, shipId, requestedMassKg);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var logistics = GetBodyLogistics(observer, systemIdText, bodyId, sectorHint);
        return new(currentInstance, nextRev, logistics, Propulsion: perf, TransferredKg: transferred);
    }

    public LogisticsMutationView SetResupplyPolicy(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string sourceFacilityId,
        string destinationFacilityId,
        string commodityId,
        double minStockKg,
        double targetStockKg,
        string domainText,
        string? preferredCarrierEntityId,
        bool enabled)
    {
        var domain = ParseTransportDomain(domainText);
        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyVisible(observer, summary, localBodyId, level, knowledge);
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        ResupplyPolicy created;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before configuring resupply.");
            created = current.ConfigureResupplyPolicy(owner, summary, localBodyId, sourceFacilityId, destinationFacilityId,
                commodityId.Trim(), minStockKg, targetStockKg, domain, preferredCarrierEntityId, enabled, surveyPacks);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var logistics = GetBodyLogistics(observer, systemIdText, localBodyId, sectorHint);
        return new(currentInstance, nextRev, logistics, ResupplyPolicy: created);
    }

    public LogisticsMutationView RemoveResupplyPolicy(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string policyId)
    {
        var (current, currentInstance, _, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before removing resupply policy.");
            if (!current.RemoveResupplyPolicy(policyId))
                throw new KeyNotFoundException($"Resupply policy '{policyId}' was not found.");
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var logistics = GetBodyLogistics(observer, systemIdText, localBodyId, sectorHint);
        return new(currentInstance, nextRev, logistics);
    }

    public LogisticsMutationView CreateCorridorService(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string domainText,
        string originFacilityId,
        string destinationFacilityId,
        string commodityId,
        int vehicleCount)
    {
        var domain = ParseTransportDomain(domainText);
        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyVisible(observer, summary, localBodyId, level, knowledge);
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        ScheduledCorridorService created;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before creating a corridor service.");
            created = current.CreateScheduledCorridorService(owner, summary, localBodyId, domain,
                originFacilityId, destinationFacilityId, commodityId.Trim(), vehicleCount, surveyPacks);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var logistics = GetBodyLogistics(observer, systemIdText, localBodyId, sectorHint);
        return new(currentInstance, nextRev, logistics, CorridorService: ToCorridorView(created));
    }

    public LogisticsMutationView ToggleCorridorService(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string serviceId,
        bool active)
    {
        var (current, currentInstance, _, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        ScheduledCorridorService updated;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before updating a corridor service.");
            updated = current.SetCorridorServiceActive(serviceId, active);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var logistics = GetBodyLogistics(observer, systemIdText, localBodyId, sectorHint);
        return new(currentInstance, nextRev, logistics, CorridorService: ToCorridorView(updated));
    }

    public LogisticsMutationView RemoveCorridorService(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string serviceId)
    {
        var (current, currentInstance, _, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before removing a corridor service.");
            if (!current.RemoveScheduledCorridorService(serviceId))
                throw new KeyNotFoundException($"Corridor service '{serviceId}' was not found.");
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        var logistics = GetBodyLogistics(observer, systemIdText, localBodyId, sectorHint);
        return new(currentInstance, nextRev, logistics);
    }

    private static void RequireBodyVisible(UniverseObserver observer, SystemSummary summary, string localBodyId,
        SystemKnowledgeLevel level, CivilizationKnowledgeState knowledge)
    {
        if (observer.Mode == UniverseViewMode.Civilization
            && level < SystemKnowledgeLevel.Surveyed
            && !knowledge.IsBodySurveyed(new(summary.Id, localBodyId)))
        {
            throw new KeyNotFoundException("Body is not visible to this observer.");
        }
    }

    private static TransportDomain ParseTransportDomain(string? text) =>
        (text?.Trim().ToLowerInvariant()) switch
        {
            "land" or "landsurface" or "land-surface" or "ground" => TransportDomain.LandSurface,
            "sea" or "ocean" or "oceansurface" or "ocean-surface" or "maritime" => TransportDomain.OceanSurface,
            "air" or "atmospheric" => TransportDomain.Atmospheric,
            "space" or "orbital" or "orbitalspace" or "orbital-space" => TransportDomain.OrbitalSpace,
            _ => throw new ArgumentException("Domain must be 'LandSurface', 'OceanSurface', 'Atmospheric', or 'OrbitalSpace'."),
        };

    private static TransportOrderView ToTransportOrderView(TransportOrder o) =>
        new(o.OrderId, o.OwnerId, o.SystemId, o.BodyId, o.Domain.ToString(), o.CarrierEntityId,
            o.OriginFacilityId, o.DestinationFacilityId, o.CommodityId, o.TargetMassKg, o.Repeat,
            o.State.ToString(), Math.Round(o.ReservedMassKg, 2), Math.Round(o.LoadedMassKg, 2),
            o.TripsCompleted, Math.Round(o.TotalDeliveredKg, 2), o.StatusMessage, o.ActionCompletesAtTicks);

    private static SurfaceToOrbitTransferView ToStoView(SurfaceToOrbitTransfer t) =>
        new(t.TransferId, t.OwnerId, t.SystemId, t.SurfaceBodyId, t.SurfaceFacilityId,
            t.OrbitalBodyId, t.OrbitalFacilityId, t.IsAscent, t.CommodityId,
            Math.Round(t.MassKg, 2), t.RequiredDeltaVMps, t.PropellantConsumedKg,
            t.LaunchedAtTicks, t.ArrivesAtTicks, t.State.ToString(), t.StatusMessage);

    private static ScheduledCorridorServiceView ToCorridorView(ScheduledCorridorService c) =>
        new(c.ServiceId, c.OwnerId, c.SystemId, c.BodyId, c.Domain.ToString(),
            c.OriginFacilityId, c.DestinationFacilityId, c.CommodityId,
            c.VehicleCount, c.CapacityPerVehicleKg, c.RoundTripSeconds, c.TransferSeconds,
            c.Active, c.TripsCompleted, Math.Round(c.TotalDeliveredKg, 2),
            c.StatusMessage, c.NextDeliveryTicks);
}
