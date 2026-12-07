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
    Pipeline = 2,
    Conveyor = 3,
}

/// <summary>Lifecycle state of an explicit surface-to-orbit shuttle transfer.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SurfaceToOrbitTransferState>))]
public enum SurfaceToOrbitTransferState
{
    InTransit = 0,
    Delivered = 1,
    Blocked = 2,
    Cancelled = 3,
}

/// <summary>Physical cargo hold specification for a civilian hauler, vessel, aircraft, or freighter.</summary>
public sealed record CargoHoldSpec(
    double MaxMassKg,
    double MaxVolumeM3,
    double TransferRateKgPerSecond,
    ImmutableArray<StorageForm> SupportedForms)
{
    private static readonly ImmutableArray<StorageForm> AllForms =
    [
        StorageForm.BulkSolid,
        StorageForm.LiquidTank,
        StorageForm.PressurizedGas,
        StorageForm.CryoTank,
        StorageForm.CratedParts,
        StorageForm.EngineeredUnit,
    ];

    public static CargoHoldSpec CargoRoverDefault { get; } = new(
        MaxMassKg: 15_000.0,
        MaxVolumeM3: 24.0,
        TransferRateKgPerSecond: 10.0,
        SupportedForms: AllForms);

    public static CargoHoldSpec CargoShipDefault { get; } = new(
        MaxMassKg: 500_000.0,
        MaxVolumeM3: 600.0,
        TransferRateKgPerSecond: 150.0,
        SupportedForms: AllForms);

    public static CargoHoldSpec CargoAircraftDefault { get; } = new(
        MaxMassKg: 25_000.0,
        MaxVolumeM3: 55.0,
        TransferRateKgPerSecond: 20.0,
        SupportedForms: AllForms);

    public static CargoHoldSpec OrbitalFreighterDefault { get; } = new(
        MaxMassKg: 200_000.0,
        MaxVolumeM3: 240.0,
        TransferRateKgPerSecond: 50.0,
        SupportedForms: AllForms);

    public static CargoHoldSpec ShuttleDefault { get; } = new(
        MaxMassKg: 35_000.0,
        MaxVolumeM3: 48.0,
        TransferRateKgPerSecond: 30.0,
        SupportedForms: AllForms);

    public static bool IsPlanetaryCargoCarrier(PlanetaryEntityKind kind) =>
        kind is PlanetaryEntityKind.CargoRover or PlanetaryEntityKind.CargoShip or PlanetaryEntityKind.CargoAircraft;

    public static CargoHoldSpec? TryForPlanetaryEntity(PlanetaryEntityKind kind) => kind switch
    {
        PlanetaryEntityKind.CargoRover => CargoRoverDefault,
        PlanetaryEntityKind.CargoShip => CargoShipDefault,
        PlanetaryEntityKind.CargoAircraft => CargoAircraftDefault,
        _ => null,
    };

    public static TransportDomain DomainForPlanetaryEntity(PlanetaryEntityKind kind) => kind switch
    {
        PlanetaryEntityKind.CargoRover => TransportDomain.LandSurface,
        PlanetaryEntityKind.CargoShip => TransportDomain.OceanSurface,
        PlanetaryEntityKind.CargoAircraft => TransportDomain.Atmospheric,
        _ => throw new ArgumentException($"Entity kind '{kind}' is not a civilian planetary cargo carrier."),
    };

    public static string? RequiredTerminalCapability(TransportDomain domain) => domain switch
    {
        TransportDomain.OceanSurface => ProductionCatalog.CapSeaportTerminal,
        TransportDomain.Atmospheric => ProductionCatalog.CapAirfieldTerminal,
        TransportDomain.OrbitalSpace => ProductionCatalog.CapOrbitalDock,
        _ => null,
    };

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

/// <summary>
/// Physical infrastructure link connecting two facilities on a celestial body:
/// GradedRoad, PowerConduit, Pipeline (continuous fluid/gas), or Conveyor (continuous bulk solid).
/// </summary>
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
    long BuiltAtTicks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double ThroughputKgPerSecond = 0.0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CommodityId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double PowerDemandKw = 0.0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long LastMaterializedTicks = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double TotalTransferredKg = 0.0);

/// <summary>Persistent cargo hold &amp; docking record for an orbital spacecraft (freighter, shuttle, etc.).</summary>
public sealed record SpacecraftCargoRecord(
    string ShipId,
    string SystemId,
    string OwnerId,
    LocationInventory CargoHold,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DockedFacilityId = null);

/// <summary>Explicit propellant- and time-costed surface-to-orbit cargo transfer between a SpaceportPad and OrbitalDock.</summary>
public sealed record SurfaceToOrbitTransfer(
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
    long LaunchedAtTicks,
    long ArrivesAtTicks,
    SurfaceToOrbitTransferState State,
    string? StatusMessage = null);

/// <summary>Demand-driven pull rule that automatically dispatches an eligible carrier when destination stock dips below threshold.</summary>
public sealed record ResupplyPolicy(
    string PolicyId,
    string OwnerId,
    string SystemId,
    string BodyId,
    string SourceFacilityId,
    string DestinationFacilityId,
    string CommodityId,
    double MinStockKg,
    double TargetStockKg,
    TransportDomain Domain,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PreferredCarrierEntityId = null,
    bool Enabled = true);

/// <summary>
/// Opt-in analytical scheduled corridor service representing N identical carriers on an established supply route,
/// delivering conserved periodic batches on the unified economy heap with O(1) scheduling overhead.
/// </summary>
public sealed record ScheduledCorridorService(
    string ServiceId,
    string OwnerId,
    string SystemId,
    string BodyId,
    TransportDomain Domain,
    string OriginFacilityId,
    string DestinationFacilityId,
    string CommodityId,
    int VehicleCount,
    double CapacityPerVehicleKg,
    double RoundTripSeconds,
    double TransferSeconds,
    bool Active,
    long LastMaterializedTicks,
    long? NextDeliveryTicks,
    int TripsCompleted = 0,
    double TotalDeliveredKg = 0.0,
    string? StatusMessage = null);
