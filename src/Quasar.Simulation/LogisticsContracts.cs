using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Physical transport domain shared across terrestrial, maritime, aerial, and orbital logistics.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TransportDomain>))]
public enum TransportDomain
{
    LandSurface = 0,
    OceanSurface = 1,
    Atmospheric = 2,
    OrbitalSpace = 3,
}

/// <summary>Lifecycle state of a conserved physical <see cref="TransportOrder"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TransportOrderState>))]
public enum TransportOrderState
{
    Planned = 0,
    MovingToOrigin = 1,
    Loading = 2,
    InTransit = 3,
    Unloading = 4,
    Delivered = 5,
    Blocked = 6,
    Cancelled = 7,
}

/// <summary>Surface infrastructure corridor kind linking planetary facilities.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InfrastructureLinkKind>))]
public enum InfrastructureLinkKind
{
    GradedRoad = 0,
    PowerConduit = 1,
}

/// <summary>Physical cargo hold specification for a civilian hauler, vessel, aircraft, or freighter.</summary>
public sealed record CargoHoldSpec(
    double MaxMassKg,
    double MaxVolumeM3,
    double TransferRateKgPerSecond,
    ImmutableArray<StorageForm> SupportedForms)
{
    public static CargoHoldSpec CargoRoverDefault { get; } = new(
        MaxMassKg: 15_000.0,
        MaxVolumeM3: 24.0,
        TransferRateKgPerSecond: 10.0, // 36 t/hr (~25 min for full 15t load)
        SupportedForms:
        [
            StorageForm.BulkSolid,
            StorageForm.LiquidTank,
            StorageForm.PressurizedGas,
            StorageForm.CryoTank,
            StorageForm.CratedParts,
            StorageForm.EngineeredUnit,
        ]);

    public ImmutableArray<StoragePoolCapacity> ToPoolCapacities() =>
        [.. SupportedForms.Select(f => new StoragePoolCapacity(f, MaxMassKg, MaxVolumeM3))];
}

/// <summary>
/// Domain-agnostic conserved shipment order executed by a physical carrier between two facilities/terminals.
/// Reuses cached validated route geometry across repeat legs to eliminate redundant A* expansions.
/// </summary>
public sealed record TransportOrder(
    string OrderId,
    string OwnerId,
    string SystemId,
    string BodyId,
    TransportDomain Domain,
    string CarrierEntityId,
    string OriginFacilityId,
    string DestinationFacilityId,
    string CommodityId,
    double TargetMassKg,
    bool Repeat,
    TransportOrderState State,
    double ReservedMassKg,
    double LoadedMassKg,
    long ActionStartedAtTicks,
    long? ActionCompletesAtTicks,
    string? StatusMessage,
    int TripsCompleted = 0,
    double TotalDeliveredKg = 0.0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<PlanetaryWaypoint> CachedOutboundWaypoints = default);

/// <summary>Physical graded road or local power conduit connecting two facilities on a celestial body.</summary>
public sealed record InfrastructureLink(
    string LinkId,
    string SystemId,
    string BodyId,
    string OwnerId,
    InfrastructureLinkKind Kind,
    string FromFacilityId,
    string ToFacilityId,
    double FromLatitudeDegrees,
    double FromLongitudeDegrees,
    double ToLatitudeDegrees,
    double ToLongitudeDegrees,
    double LengthKm,
    double SpeedBonusFactor,
    double PowerTransferCapacityKw,
    long BuiltAtTicks);
