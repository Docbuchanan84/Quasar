using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record CargoCarrierView(
    string EntityId,
    string Label,
    string Kind,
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

public sealed record BodyLogisticsView(
    string InstanceId,
    long Revision,
    string SystemId,
    string BodyId,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    ImmutableArray<CargoCarrierView> Carriers,
    ImmutableArray<TransportOrderView> TransportOrders,
    ImmutableArray<InfrastructureLink> InfrastructureLinks);

public sealed record LogisticsMutationView(
    string InstanceId,
    long Revision,
    BodyLogisticsView Logistics,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TransportOrderView? Order = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InfrastructureLink? Link = null);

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
            if (e.Kind != PlanetaryEntityKind.CargoRover) continue;
            if (!isOmniscient && !string.Equals(e.EffectiveOwnerId, observer.ObserverId, StringComparison.Ordinal)) continue;
            var stocks = e.CargoHold?.Stocks ?? [];
            var stored = stocks.IsDefaultOrEmpty ? 0.0 : stocks.Sum(s => s.StoredKg);
            carriers.Add(new(e.Id, e.Label, e.Kind.ToString(), CargoHoldSpec.CargoRoverDefault.MaxMassKg,
                Math.Round(stored, 2), stocks));
        }

        var orders = current.GetBodyTransportOrders(summary.Id, localBodyId)
            .Where(o => isOmniscient || string.Equals(o.OwnerId, observer.ObserverId, StringComparison.Ordinal))
            .Select(ToTransportOrderView)
            .ToImmutableArray();

        var links = current.GetBodyInfrastructureLinks(summary.Id, localBodyId)
            .Where(l => isOmniscient || string.Equals(l.OwnerId, observer.ObserverId, StringComparison.Ordinal))
            .ToImmutableArray();

        return new(currentInstance, currentRev, summary.Id.Value, localBodyId, atTicks, carriers.ToImmutable(), orders, links);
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
        if (observer.Mode == UniverseViewMode.Civilization
            && level < SystemKnowledgeLevel.Surveyed
            && !knowledge.IsBodySurveyed(new(summary.Id, localBodyId)))
        {
            throw new KeyNotFoundException("Body is not visible to this observer.");
        }

        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        TransportOrder created;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before assigning a haul order.");
            created = current.AssignTerrestrialHaulOrder(owner, summary, localBodyId, carrierEntityId,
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
        string toFacilityId)
    {
        var kind = (kindText?.Trim().ToLowerInvariant()) switch
        {
            "road" or "gradedroad" or "graded-road" => InfrastructureLinkKind.GradedRoad,
            "power" or "powerconduit" or "power-conduit" => InfrastructureLinkKind.PowerConduit,
            _ => throw new ArgumentException("Infrastructure kind must be 'GradedRoad' or 'PowerConduit'."),
        };

        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        if (observer.Mode == UniverseViewMode.Civilization
            && level < SystemKnowledgeLevel.Surveyed
            && !knowledge.IsBodySurveyed(new(summary.Id, localBodyId)))
        {
            throw new KeyNotFoundException("Body is not visible to this observer.");
        }

        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        InfrastructureLink built;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before constructing infrastructure.");
            built = current.BuildInfrastructureLink(owner, summary, localBodyId, kind, fromFacilityId, toFacilityId,
                skipMaterialCost: false, surveyPacks);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }

        var logistics = GetBodyLogistics(observer, systemIdText, localBodyId, sectorHint);
        return new(currentInstance, nextRev, logistics, Link: built);
    }

    private static TransportOrderView ToTransportOrderView(TransportOrder o) => new(
        o.OrderId,
        o.OwnerId,
        o.SystemId,
        o.BodyId,
        o.Domain.ToString(),
        o.CarrierEntityId,
        o.OriginFacilityId,
        o.DestinationFacilityId,
        o.CommodityId,
        o.TargetMassKg,
        o.Repeat,
        o.State.ToString(),
        Math.Round(o.ReservedMassKg, 2),
        Math.Round(o.LoadedMassKg, 2),
        o.TripsCompleted,
        Math.Round(o.TotalDeliveredKg, 2),
        o.StatusMessage,
        o.ActionCompletesAtTicks);
}
