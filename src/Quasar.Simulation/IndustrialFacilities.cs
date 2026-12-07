using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Physical environment hosting an economic facility.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FacilityEnvironmentKind>))]
public enum FacilityEnvironmentKind
{
    Surface = 0,
    Subterranean = 1,
    Orbital = 2,
}

/// <summary>Lifecycle state of a facility or installed module.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FacilityOperationalState>))]
public enum FacilityOperationalState
{
    Planned = 0,
    UnderConstruction = 1,
    Operational = 2,
}

/// <summary>Production order execution mode.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProductionOrderMode>))]
public enum ProductionOrderMode
{
    Continuous = 0,
    FixedBatches = 1,
}

/// <summary>Explainable production or construction bottleneck surfaced directly in facility UI.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProductionBottleneck>))]
public enum ProductionBottleneck
{
    None = 0,
    Disabled = 1,
    MissingCapability = 2,
    PowerInsufficient = 3,
    LaborInsufficient = 4,
    InsufficientInput = 5,
    OutputStorageFull = 6,
    AwaitingMaterials = 7,
    FacilityNotOperational = 8,
    OrderCompleted = 9,
    LifeSupportShortage = 10,
    InsufficientHousing = 11,
    LowServices = 12,
}

/// <summary>Commodity + mass pair used in recipe inputs/outputs and construction BOMs.</summary>
public sealed record CommodityQuantity(string CommodityId, double MassKg);

/// <summary>Composable module blueprint defining power, labor, capability tags, storage pools, and construction BOM.</summary>
public sealed record FacilityModuleBlueprint(
    string BlueprintId,
    string Name,
    string Summary,
    ImmutableArray<string> CapabilityTags,
    ImmutableArray<FacilityEnvironmentKind> AllowedEnvironments,
    double PowerGenerationKw,
    double PowerDemandKw,
    double LaborDemand,
    double ConstructionWorkRatePerHour,
    ImmutableArray<StoragePoolCapacity> AddedStorage,
    ImmutableArray<CommodityQuantity> ConstructionBom,
    double ConstructionWorkHours,
    int BedCapacity = 0,
    int ServicesCapacity = 0,
    double AutomationFactor = 0.0);

/// <summary>Declarative, strictly mass-conserving industrial transformation recipe.</summary>
public sealed record ProductionRecipe(
    string RecipeId,
    string Name,
    string RequiredCapability,
    ImmutableArray<CommodityQuantity> Inputs,
    ImmutableArray<CommodityQuantity> Outputs,
    double TailingsKg,
    double BaseDurationHours,
    double PowerDemandKw,
    double LaborDemand,
    string? RequiredTechId = null)
{
    public double TotalInputMassKg => Inputs.Sum(i => i.MassKg);
    public double TotalOutputMassKg => Outputs.Sum(o => o.MassKg);
}

/// <summary>Installed (or queued) composable equipment module inside an <see cref="EconomicFacility"/>.</summary>
public sealed record InstalledFacilityModule(
    string ModuleId,
    string BlueprintId,
    double Scale = 1.0,
    bool Enabled = true,
    FacilityOperationalState State = FacilityOperationalState.Operational,
    string? DesignId = null,
    int? DesignRevision = null);

/// <summary>Active or queued production order running on an <see cref="EconomicFacility"/>.</summary>
public sealed record ProductionOrder(
    string OrderId,
    string RecipeId,
    int Priority = 5,
    ProductionOrderMode Mode = ProductionOrderMode.Continuous,
    double? RemainingBatches = null,
    bool Enabled = true,
    double CompletedBatches = 0.0);

/// <summary>Capacity- and material-limited construction or expansion project on a facility.</summary>
public sealed record ConstructionProject(
    string ProjectId,
    string BlueprintId,
    string? TargetModuleId,
    bool CompletesFacility,
    ImmutableArray<CommodityQuantity> RequiredMaterials,
    ImmutableArray<CommodityQuantity> DeliveredMaterials,
    double TotalWorkHours,
    double CompletedWorkHours,
    FacilityOperationalState State = FacilityOperationalState.Planned);

/// <summary>
/// Unified economic facility shared across planetary surfaces, subterranean mines, and orbital stations.
/// </summary>
public sealed record EconomicFacility(
    string FacilityId,
    string SystemId,
    string BodyId,
    string OwnerId,
    string Name,
    FacilityEnvironmentKind EnvironmentKind,
    FacilityOperationalState OperationalState,
    ImmutableArray<InstalledFacilityModule> Modules,
    ImmutableArray<ProductionOrder> Orders,
    ImmutableArray<ConstructionProject> ConstructionQueue,
    LocationInventory Inventory,
    double SeedWorkforceCapacity,
    long LastMaterializedTicks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int WorkforcePriority = 5)
{
    /// <summary>Recomputes total typed storage pool capacities from base facility bay plus operational storage modules.</summary>
    public static ImmutableArray<StoragePoolCapacity> ComputeTotalStorageCapacities(
        FacilityEnvironmentKind environment,
        ImmutableArray<InstalledFacilityModule> modules)
    {
        // Compact baseline bay on every facility so initial construction supplies and small buffers can land.
        ImmutableArray<StoragePoolCapacity> total = environment == FacilityEnvironmentKind.Orbital
            ? [
                new(StorageForm.BulkSolid, 40_000, 40),
                new(StorageForm.LiquidTank, 25_000, 30),
                new(StorageForm.PressurizedGas, 15_000, 30),
                new(StorageForm.CryoTank, 30_000, 60),
                new(StorageForm.CratedParts, 25_000, 40),
                new(StorageForm.EngineeredUnit, 20_000, 40),
              ]
            : [
                new(StorageForm.BulkSolid, 30_000, 30),
                new(StorageForm.LiquidTank, 15_000, 20),
                new(StorageForm.PressurizedGas, 10_000, 20),
                new(StorageForm.CryoTank, 20_000, 40),
                new(StorageForm.CratedParts, 15_000, 25),
                new(StorageForm.EngineeredUnit, 10_000, 20),
              ];

        if (!modules.IsDefaultOrEmpty)
        {
            foreach (var mod in modules)
            {
                if (mod.State != FacilityOperationalState.Operational || !mod.Enabled)
                    continue;
                if (!ProductionCatalog.TryGetBlueprint(mod.BlueprintId, out var bp) || bp.AddedStorage.IsDefaultOrEmpty)
                    continue;
                var scaled = bp.AddedStorage.Select(c => new StoragePoolCapacity(c.Form, c.MaxMassKg * mod.Scale, c.MaxVolumeM3 * mod.Scale));
                total = LocationInventory.CombineCapacities(total, scaled);
            }
        }
        return total;
    }

    public EconomicFacility WithRecomputedStorage() =>
        this with { Inventory = Inventory.WithCapacities(ComputeTotalStorageCapacities(EnvironmentKind, Modules)) };
}
