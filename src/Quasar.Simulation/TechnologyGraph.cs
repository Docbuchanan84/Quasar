using System.Collections.Immutable;
using Quasar.Simulation.Graphs;

namespace Quasar.Simulation;

/// <summary>One node in Quasar's compact 14-node V1 civilian industrialization technology DAG.</summary>
public sealed record TechnologyNode(
    string TechId,
    string Name,
    int Tier,
    double ResearchPointsRequired,
    ImmutableArray<string> PrerequisiteTechIds,
    string Summary,
    ImmutableArray<string> Unlocks);

public sealed record ResearchLab(string FacilityId, string Name, bool Busy);

/// <summary>Active or completed analytical research project running at a facility with a Research Lab.</summary>
public sealed record ResearchProjectOrder(
    string OrderId,
    string ObserverId,
    string SystemId,
    string BodyId,
    string LabFacilityId,
    string TechId,
    double RequiredPoints,
    double CompletedPoints,
    double RatePointsPerHour,
    long LastMaterializedTicks,
    long? CompletesAtTicks,
    bool Completed = false,
    string? StatusMessage = null);

/// <summary>Persistent per-observer technology unlock ledger.</summary>
public sealed record ObserverTechnologyState(
    string ObserverId,
    ImmutableArray<string> UnlockedTechIds)
{
    public bool IsUnlocked(string techId) =>
        !UnlockedTechIds.IsDefaultOrEmpty && UnlockedTechIds.Contains(techId);
}

/// <summary>Declarative compact 4-tier, 14-node technology graph for Economy Gameplay V1.</summary>
public static class TechnologyCatalog
{
    // Tier 1 — Starter baseline (unlocked at campaign start)
    public const string BasicLunarIndustry = "basic-lunar-industry";
    public const string SurfaceLogistics = "surface-logistics";
    public const string ClosedLoopHabitats = "closed-loop-habitats";

    // Tier 2 — Lunar, Martian & Cryogenic Expansion
    public const string DeepDrilling = "deep-drilling";
    public const string CryoFluidHandling = "cryo-fluid-handling";
    public const string ThinAtmosphereHarvesting = "thin-atmosphere-harvesting";
    public const string HeavyCargoFrames = "heavy-cargo-frames";
    public const string BioregenerativeLifeSupport = "bioregenerative-life-support";

    // Tier 3 — Orbital Power, Automation & Heavy Logistics
    public const string HighEfficiencySolar = "high-efficiency-solar";
    public const string CompactFissionCores = "compact-fission-cores";
    public const string IndustrialAutomation = "industrial-automation";
    public const string CislunarFreightArchitectures = "cislunar-freight-architectures";

    // Tier 4 — Advanced Propulsion & Outer Sol
    public const string HighIspTorchNozzles = "high-isp-torch-nozzles";
    public const string OuterSolCryoExtraction = "outer-sol-cryo-extraction";

    public static ImmutableArray<string> BuiltInStarterTechIds { get; } =
    [
        BasicLunarIndustry,
        SurfaceLogistics,
        ClosedLoopHabitats,
    ];

    public static ImmutableArray<TechnologyNode> BuiltInNodes { get; } =
    [
        // Tier 1
        new(BasicLunarIndustry, "Basic Surface Industry", 1, 0, [],
            "Foundational regolith excavation, thermal smelting, sintering, and CNC parts fabrication.",
            ["Starter drills (<=1.5 m bore)", "Starter solar (<=24% eff) & 600 kW fission", "Core smelting & fabrication"]),
        new(SurfaceLogistics, "Terrestrial Cargo Logistics", 1, 0, [],
            "Heavy pressurized cargo rovers, graded roads, and local site power conduits.",
            ["Cargo Rover (15 t)", "Graded Roads & Power Conduits", "Starter Cargo Modules (<=60 m³)"]),
        new(ClosedLoopHabitats, "Pressurized Habitation & Life Support", 1, 0, [],
            "Modular pressurized crew quarters, water recycling, and civic crew support.",
            ["Habitation Module (40 beds)", "Life Support Plant", "Medical & Civic Hub"]),

        // Tier 2
        new(DeepDrilling, "Deep Subterranean Drilling", 2, 120, [BasicLunarIndustry],
            "High-torque titanium rotary bores capable of penetrating thick bedrock and deep mineral veins.",
            ["Excavation Drill bore up to 3.2 m", "Subterranean depth rating up to 6.0 km", "Titanium cutter heads"]),
        new(CryoFluidHandling, "Cryogenic Fluid Handling", 2, 140, [BasicLunarIndustry],
            "Sub-100 K cryogenic seals and high-head impellers for Titan hydrocarbon seas and liquid propellants.",
            ["Cryo-rated Fluid Pumps", "Pressure head up to 120 bar", "Cryogenic Tank cargo modules"]),
        new(ThinAtmosphereHarvesting, "Thin-Atmosphere Compression", 2, 130, [BasicLunarIndustry],
            "Multi-stage radial compressors for capturing Martian CO₂ and low-pressure volatiles.",
            ["Gas Separator compression ratio up to 24:1", "Min ambient pressure down to 0.004 bar"]),
        new(HeavyCargoFrames, "Heavy Modular Cargo Frames", 2, 150, [SurfaceLogistics],
            "Reinforced composite cargo shells scaling payload mass and transfer rates across all domains.",
            ["Cargo Modules up to 260 m³", "Titanium lightweight hulls", "High-throughput cargo cranes"]),
        new(BioregenerativeLifeSupport, "Bioregenerative Ecology", 2, 130, [ClosedLoopHabitats],
            "Closed-loop hydroponics and oxygen recovery lowering external consumables dependence.",
            ["Hydroponics Bay efficiency", "Reduced habitat consumables makeup"]),

        // Tier 3
        new(HighEfficiencySolar, "Multi-Junction Photovoltaics", 3, 200, [DeepDrilling],
            "Rare-earth multi-junction solar blankets delivering high power-to-mass ratios in vacuum and orbit.",
            ["Solar Power Generators up to 38% cell efficiency", "Solar array areas up to 4,000 m²"]),
        new(CompactFissionCores, "High-Density Fission Cores", 3, 240, [DeepDrilling, CryoFluidHandling],
            "Liquid-metal cooled micro-reactors and carbon-carbon radiators for shadowed craters and outer Sol.",
            ["Fission Power Generators up to 4,000 kW thermal", "High-power orbital & polar complexes"]),
        new(IndustrialAutomation, "Industrial Robotics & Telemetry", 3, 240, [HeavyCargoFrames],
            "Autonomous excavation and fabrication controllers reducing human crew workload per tonne.",
            ["Automated drill & equipment designs (-35% labor)", "Higher equipment uptime"]),
        new(CislunarFreightArchitectures, "Cislunar Freight Architectures", 3, 220, [HeavyCargoFrames, CryoFluidHandling],
            "Standardized orbital docking manifolds and high-capacity freighter chassis for Earth-Luna-Mars trade.",
            ["Heavy Orbital Freighter assemblies", "Expanded spaceport turnaround"]),

        // Tier 4
        new(HighIspTorchNozzles, "High-Field Magnetic Torch Nozzles", 4, 340, [CompactFissionCores, CislunarFreightArchitectures],
            "Superconducting confinement coils expanding Fusion Torch jet power and exhaust velocity envelopes.",
            ["Expanded Fusion Torch design bounds", "Interplanetary heavy freighter refits"]),
        new(OuterSolCryoExtraction, "Outer-Sol Cryo-Industrial Rigs", 4, 320, [CryoFluidHandling, ThinAtmosphereHarvesting, CompactFissionCores],
            "Integrated nuclear-heated drills and cryogenic separators built for Jovian and Saturnian moons.",
            ["Max-scale cryo separators & pumps", "Extreme-cold automated extraction assemblies"]),
    ];

    private static readonly ImmutableDictionary<string, TechnologyNode> BuiltInNodeMap =
        BuiltInNodes.ToImmutableDictionary(n => n.TechId, StringComparer.Ordinal);

    private static readonly Lock ActiveGate = new();
    private static ImmutableArray<TechnologyNode> activeNodes = BuiltInNodes;
    private static ImmutableArray<string> activeStarterTechIds = BuiltInStarterTechIds;
    private static ImmutableDictionary<string, TechnologyNode> activeNodeMap = BuiltInNodeMap;
    private static bool isUsingCustomOverride;
    private static string activeSourceLabel = "Built-in Economy V1 Catalog (14 technologies)";

    public static ImmutableArray<string> StarterTechIds
    {
        get { lock (ActiveGate) return activeStarterTechIds; }
    }

    public static ImmutableArray<TechnologyNode> Nodes
    {
        get { lock (ActiveGate) return activeNodes; }
    }

    public static bool IsUsingCustomOverride
    {
        get { lock (ActiveGate) return isUsingCustomOverride; }
    }

    public static string ActiveSourceLabel
    {
        get { lock (ActiveGate) return activeSourceLabel; }
    }

    /// <summary>
    /// Safely applies a validated Graph Studio compiled catalog for live playtesting.
    /// Requires all 14 core technology IDs referenced by EngineeringDesignCatalog to remain present
    /// so saved campaigns and engineering bounds never break.
    /// </summary>
    public static bool TryApplyValidatedOverride(CompiledTechnologyCatalog compiled, out string? error)
    {
        ArgumentNullException.ThrowIfNull(compiled);
        if (compiled.Nodes.IsDefaultOrEmpty)
        {
            error = "Compiled catalog has no technologies.";
            return false;
        }

        var map = compiled.Nodes.ToImmutableDictionary(n => n.TechId, StringComparer.Ordinal);
        foreach (var core in BuiltInNodes)
        {
            if (!map.ContainsKey(core.TechId))
            {
                error = $"Core technology '{core.TechId}' is required by EngineeringDesignCatalog and cannot be removed in V1.";
                return false;
            }
        }

        lock (ActiveGate)
        {
            activeNodes = compiled.Nodes;
            activeStarterTechIds = compiled.StarterTechIds.IsDefaultOrEmpty ? BuiltInStarterTechIds : compiled.StarterTechIds;
            activeNodeMap = map;
            isUsingCustomOverride = true;
            activeSourceLabel = $"Graph Studio override ({compiled.SourceNamespace} v{compiled.PackVersion} r{compiled.ContentRevision})";
        }
        error = null;
        return true;
    }

    public static void ResetToBuiltIn()
    {
        lock (ActiveGate)
        {
            activeNodes = BuiltInNodes;
            activeStarterTechIds = BuiltInStarterTechIds;
            activeNodeMap = BuiltInNodeMap;
            isUsingCustomOverride = false;
            activeSourceLabel = "Built-in Economy V1 Catalog (14 technologies)";
        }
    }

    public static bool TryGet(string? techId, out TechnologyNode node)
    {
        ImmutableDictionary<string, TechnologyNode> snapshot;
        lock (ActiveGate) snapshot = activeNodeMap;
        if (!string.IsNullOrWhiteSpace(techId) && snapshot.TryGetValue(techId, out var found))
        {
            node = found;
            return true;
        }
        node = null!;
        return false;
    }

    public static TechnologyNode GetRequired(string techId) =>
        TryGet(techId, out var n) ? n : throw new ArgumentException($"Unknown technology '{techId}'.", nameof(techId));

    public static bool ArePrerequisitesMet(string techId, IReadOnlySet<string> unlocked)
    {
        var node = GetRequired(techId);
        foreach (var prereq in node.PrerequisiteTechIds)
            if (!unlocked.Contains(prereq))
                return false;
        return true;
    }
}
