using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record ResearchOrderView(
    string OrderId,
    string ObserverId,
    string SystemId,
    string BodyId,
    string LabFacilityId,
    string TechId,
    double RequiredPoints,
    double CompletedPoints,
    double RatePointsPerHour,
    bool Completed,
    string? StatusMessage,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long? CompletesAtTicks);

public sealed record EngineeringStateView(
    string InstanceId,
    long Revision,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    ImmutableArray<TechnologyNode> TechnologyGraph,
    ImmutableArray<string> UnlockedTechIds,
    ImmutableArray<ResearchOrderView> ResearchOrders,
    ImmutableArray<ComponentDesignRecord> ComponentDesigns,
    ImmutableArray<AssemblyDesignRecord> AssemblyDesigns,
    ImmutableArray<ManufacturedHardwareItem> ManufacturedHardware);

public sealed record EngineeringMutationView(
    string InstanceId,
    long Revision,
    EngineeringStateView State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ComponentDesignRecord? Design = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AssemblyDesignRecord? Assembly = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ManufacturedHardwareItem? Hardware = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ResearchOrderView? ResearchOrder = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PropulsionPerformance? Propulsion = null);

public sealed partial class UniverseSession
{
    public EngineeringStateView GetEngineeringState(UniverseObserver observer)
    {
        SeededCampaign current;
        string currentInstance;
        long currentRev;
        long atTicks;
        lock (gate)
        {
            current = campaign ?? throw new CampaignUnavailableException("No seeded campaign is loaded.", recoveryFailed: false);
            currentInstance = instanceId;
            currentRev = revision;
            atTicks = current.AtTicks;
        }

        var isOmniscient = observer.Mode == UniverseViewMode.Omniscient;
        var owner = isOmniscient ? "civ-sol" : observer.ObserverId;
        var (unlocked, research, designs, assemblies, hardware) = current.GetEngineeringState(owner, isOmniscient);
        return new(currentInstance, currentRev, atTicks, TechnologyCatalog.Nodes, unlocked,
            [.. research.Select(ToResearchOrderView)], designs, assemblies, hardware);
    }

    public ComponentDesignRecord PreviewComponentDesign(
        UniverseObserver observer,
        string familyText,
        string name,
        IReadOnlyDictionary<string, double> parameters)
    {
        var family = ParseComponentFamily(familyText);
        SeededCampaign current;
        lock (gate)
            current = campaign ?? throw new CampaignUnavailableException("No seeded campaign is loaded.", recoveryFailed: false);
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        return current.PreviewComponentDesign(owner, family, name, parameters);
    }

    public EngineeringMutationView SaveComponentDesign(
        SessionVersion expected,
        UniverseObserver observer,
        string familyText,
        string name,
        IReadOnlyDictionary<string, double> parameters,
        string? existingDesignId = null,
        bool requireValidated = true)
    {
        var family = ParseComponentFamily(familyText);
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        ComponentDesignRecord saved;
        string currentInstance;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before saving a component design.");
            var current = campaign!;
            saved = current.SaveComponentDesign(owner, family, name, parameters, existingDesignId, requireValidated);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
            currentInstance = instanceId;
        }
        return new(currentInstance, nextRev, GetEngineeringState(observer), Design: saved);
    }

    public EngineeringMutationView SaveAssemblyDesign(
        SessionVersion expected,
        UniverseObserver observer,
        string kindText,
        string name,
        IReadOnlyList<DesignSlotReference> slots,
        string? existingAssemblyId = null)
    {
        var kind = ParseAssemblyKind(kindText);
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        AssemblyDesignRecord saved;
        string currentInstance;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before saving an assembly design.");
            var current = campaign!;
            saved = current.SaveAssemblyDesign(owner, kind, name, slots, existingAssemblyId);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
            currentInstance = instanceId;
        }
        return new(currentInstance, nextRev, GetEngineeringState(observer), Assembly: saved);
    }

    public EngineeringMutationView ManufactureComponentDesign(
        SessionVersion expected,
        UniverseObserver observer,
        string facilityId,
        string designId,
        int designRevision)
    {
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        ManufacturedHardwareItem item;
        string currentInstance;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before manufacturing engineered hardware.");
            var current = campaign!;
            item = current.ManufactureComponentDesign(owner, facilityId, designId, designRevision);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
            currentInstance = instanceId;
        }
        return new(currentInstance, nextRev, GetEngineeringState(observer), Hardware: item);
    }

    public EngineeringMutationView InstallManufacturedHardware(
        SessionVersion expected,
        UniverseObserver observer,
        string hardwareItemId,
        string targetId)
    {
        ManufacturedHardwareItem item;
        string currentInstance;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before installing engineered hardware.");
            var current = campaign!;
            item = current.InstallManufacturedHardware(hardwareItemId, targetId);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
            currentInstance = instanceId;
        }
        return new(currentInstance, nextRev, GetEngineeringState(observer), Hardware: item);
    }

    public EngineeringMutationView StartTechnologyResearch(
        SessionVersion expected,
        UniverseObserver observer,
        string labFacilityId,
        string techId)
    {
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        ResearchProjectOrder order;
        string currentInstance;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before starting technology research.");
            var current = campaign!;
            order = current.StartTechnologyResearch(owner, labFacilityId, techId);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
            currentInstance = instanceId;
        }
        return new(currentInstance, nextRev, GetEngineeringState(observer), ResearchOrder: ToResearchOrderView(order));
    }

    public EngineeringMutationView RefitSeededSpacecraftTorch(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string shipId,
        FusionTorchDesign design,
        SectorAddress? sectorHint = null)
    {
        var (current, currentInstance, summary, _, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var owner = observer.Mode == UniverseViewMode.Omniscient ? "civ-sol" : observer.ObserverId;
        PropulsionPerformance perf;
        long nextRev;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running) throw new InvalidOperationException("Stop time processing before refitting a spacecraft torch.");
            perf = current.RefitSeededSpacecraftTorch(owner, summary, shipId, design);
            AdvanceRevisionLocked();
            dirty = true;
            nextRev = revision;
        }
        return new(currentInstance, nextRev, GetEngineeringState(observer), Propulsion: perf);
    }

    private static ComponentDesignFamily ParseComponentFamily(string? text) =>
        (text?.Trim().ToLowerInvariant()) switch
        {
            "excavationdrill" or "excavation-drill" or "drill" => ComponentDesignFamily.ExcavationDrill,
            "fluidpump" or "fluid-pump" or "pump" => ComponentDesignFamily.FluidPump,
            "gasseparator" or "gas-separator" or "separator" => ComponentDesignFamily.GasSeparator,
            "cargomodule" or "cargo-module" or "cargo" => ComponentDesignFamily.CargoModule,
            "powergenerator" or "power-generator" or "power" => ComponentDesignFamily.PowerGenerator,
            "fusiontorchdrive" or "fusion-torch" or "torch" => ComponentDesignFamily.FusionTorchDrive,
            _ => throw new ArgumentException($"Unknown component design family '{text}'."),
        };

    private static AssemblyKind ParseAssemblyKind(string? text) =>
        (text?.Trim().ToLowerInvariant()) switch
        {
            "civilianvehicle" or "vehicle" => AssemblyKind.CivilianVehicle,
            "facilitymodule" or "facility" => AssemblyKind.FacilityModule,
            "orbitalfreighter" or "freighter" or "ship" => AssemblyKind.OrbitalFreighter,
            _ => throw new ArgumentException($"Unknown assembly kind '{text}'."),
        };

    private static ResearchOrderView ToResearchOrderView(ResearchProjectOrder r) =>
        new(r.OrderId, r.ObserverId, r.SystemId, r.BodyId, r.LabFacilityId, r.TechId,
            r.RequiredPoints, r.CompletedPoints, r.RatePointsPerHour, r.Completed,
            r.StatusMessage, r.CompletesAtTicks);
}
