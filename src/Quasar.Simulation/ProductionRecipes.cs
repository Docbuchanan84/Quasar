using System.Collections.Immutable;

namespace Quasar.Simulation;

/// <summary>
/// Declarative V1 catalogs of composable <see cref="FacilityModuleBlueprint"/> configurations and
/// strictly mass-conserving <see cref="ProductionRecipe"/> definitions shared across surface,
/// subterranean, and orbital installations.
/// </summary>
public static class ProductionCatalog
{
    public const string CapPowerGeneration = "power-generation";
    public const string CapBulkStorage = "bulk-storage";
    public const string CapOreSmelting = "ore-smelting";
    public const string CapElectrolysis = "electrolysis";
    public const string CapCeramicSintering = "ceramic-sintering";
    public const string CapChemicalRefining = "chemical-refining";
    public const string CapPartsFabrication = "parts-fabrication";
    public const string CapConstructionYard = "construction-yard";
    public const string CapSeaportTerminal = "seaport-terminal";
    public const string CapAirfieldTerminal = "airfield-terminal";
    public const string CapSpaceportPad = "spaceport-pad";
    public const string CapOrbitalDock = "orbital-dock";
    public const string CapHabitation = "habitation";
    public const string CapLifeSupport = "life-support";
    public const string CapHydroponics = "hydroponics";
    public const string CapCivicServices = "civic-services";
    public const string CapResearchLab = "research-lab";

    private static readonly ImmutableArray<FacilityEnvironmentKind> AllEnvs =
        [FacilityEnvironmentKind.Surface, FacilityEnvironmentKind.Subterranean, FacilityEnvironmentKind.Orbital];

    private static readonly ImmutableArray<FacilityEnvironmentKind> SunlitEnvs =
        [FacilityEnvironmentKind.Surface, FacilityEnvironmentKind.Orbital];

    private static readonly ImmutableArray<FacilityEnvironmentKind> SurfaceOnlyEnvs =
        [FacilityEnvironmentKind.Surface];

    private static readonly ImmutableArray<FacilityEnvironmentKind> OrbitalOnlyEnvs =
        [FacilityEnvironmentKind.Orbital];

    public static ImmutableArray<FacilityModuleBlueprint> ModuleBlueprints { get; } =
    [
        new(
            "solar-power-array",
            "Solar Power Array",
            "Photovoltaic array generating 180 kW clean electrical power on surface or orbital installations.",
            [CapPowerGeneration],
            SunlitEnvs,
            PowerGenerationKw: 180,
            PowerDemandKw: 0,
            LaborDemand: 0,
            ConstructionWorkRatePerHour: 0,
            AddedStorage: [],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 400), new(EconomyMaterials.ElectronicComponents, 150)],
            ConstructionWorkHours: 40),
        new(
            "fission-reactor-small",
            "Compact Fission Reactor",
            "All-environment 600 kW nuclear power module suited for polar cold traps, subterranean mines, and outer Sol.",
            [CapPowerGeneration],
            AllEnvs,
            PowerGenerationKw: 600,
            PowerDemandKw: 0,
            LaborDemand: 4,
            ConstructionWorkRatePerHour: 0,
            AddedStorage: [],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 1_200), new(EconomyMaterials.MachineryParts, 800), new(EconomyMaterials.ElectronicComponents, 300)],
            ConstructionWorkHours: 120),
        new(
            "bulk-storage-yard",
            "Industrial Warehouse & Tank Farm",
            "Expands typed storage pools across bulk solids, liquids, cryogenics, pressurized gas, and crated parts.",
            [CapBulkStorage],
            AllEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 10,
            LaborDemand: 1,
            ConstructionWorkRatePerHour: 0,
            AddedStorage:
            [
                new(StorageForm.BulkSolid, 120_000, 100),
                new(StorageForm.LiquidTank, 40_000, 50),
                new(StorageForm.CryoTank, 40_000, 80),
                new(StorageForm.PressurizedGas, 20_000, 40),
                new(StorageForm.CratedParts, 40_000, 60),
                new(StorageForm.EngineeredUnit, 25_000, 50),
            ],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 600), new(EconomyMaterials.SilicateCeramics, 200)],
            ConstructionWorkHours: 48),
        new(
            "ore-smelter-line",
            "Ore Smelting & Reduction Line",
            "High-temperature thermal reduction furnace refining iron oxide and ilmenite ores into alloys and oxygen.",
            [CapOreSmelting],
            AllEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 180,
            LaborDemand: 5,
            ConstructionWorkRatePerHour: 0,
            AddedStorage: [],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 900), new(EconomyMaterials.MachineryParts, 600), new(EconomyMaterials.SilicateCeramics, 200)],
            ConstructionWorkHours: 96),
        new(
            "volatile-refinery-line",
            "Cryo Electrolysis & Chemical Refinery",
            "Processes water ice, liquid water, methane, CO₂, and hydrocarbons into oxygen, hydrogen, polymers, and rocket propellant.",
            [CapElectrolysis, CapChemicalRefining],
            AllEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 160,
            LaborDemand: 4,
            ConstructionWorkRatePerHour: 0,
            AddedStorage: [],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 700), new(EconomyMaterials.MachineryParts, 550), new(EconomyMaterials.ElectronicComponents, 200)],
            ConstructionWorkHours: 80),
        new(
            "sintering-kiln-line",
            "Regolith Sintering Kiln",
            "Sinters raw regolith and silicate rock into structural ceramic masonry and thermal liners.",
            [CapCeramicSintering],
            AllEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 90,
            LaborDemand: 2,
            ConstructionWorkRatePerHour: 0,
            AddedStorage: [],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 500), new(EconomyMaterials.MachineryParts, 350)],
            ConstructionWorkHours: 60),
        new(
            "parts-fabricator-line",
            "Industrial Parts Fabricator",
            "CNC & additive manufacturing hall fabricating structural frames, machinery parts, electronics, and life-support supplies.",
            [CapPartsFabrication],
            AllEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 200,
            LaborDemand: 6,
            ConstructionWorkRatePerHour: 0,
            AddedStorage: [],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 800), new(EconomyMaterials.MachineryParts, 700), new(EconomyMaterials.ElectronicComponents, 350)],
            ConstructionWorkHours: 100),
        new(
            "construction-bay",
            "Site Construction & Assembly Bay",
            "Provides 25 work-hours/hour of dedicated on-site construction and module expansion capacity.",
            [CapConstructionYard],
            AllEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 50,
            LaborDemand: 4,
            ConstructionWorkRatePerHour: 25,
            AddedStorage: [],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 500), new(EconomyMaterials.MachineryParts, 350)],
            ConstructionWorkHours: 48),
        new(
            "seaport-terminal",
            "Maritime Seaport & Cryo Pier",
            "Coastal deep-draft bulk and cryogenic tanker terminal enabling maritime Cargo Ships across Water, Brine, Methane, or Ethane oceans.",
            [CapSeaportTerminal],
            SurfaceOnlyEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 45,
            LaborDemand: 3,
            ConstructionWorkRatePerHour: 0,
            AddedStorage:
            [
                new(StorageForm.BulkSolid, 60_000, 60),
                new(StorageForm.LiquidTank, 60_000, 75),
                new(StorageForm.CryoTank, 60_000, 120),
            ],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 900), new(EconomyMaterials.SilicateCeramics, 600), new(EconomyMaterials.MachineryParts, 350)],
            ConstructionWorkHours: 72),
        new(
            "airfield-terminal",
            "Atmospheric Airfield & Cargo Apron",
            "Runway and VTOL loading apron required for civilian Cargo Aircraft operations in dense or thin atmospheres.",
            [CapAirfieldTerminal],
            SurfaceOnlyEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 35,
            LaborDemand: 2,
            ConstructionWorkRatePerHour: 0,
            AddedStorage: [new(StorageForm.CratedParts, 25_000, 40)],
            ConstructionBom: [new(EconomyMaterials.SilicateCeramics, 500), new(EconomyMaterials.StructuralFrames, 400), new(EconomyMaterials.ElectronicComponents, 150)],
            ConstructionWorkHours: 54),
        new(
            "spaceport-pad",
            "Surface Spaceport Launch & Landing Pad",
            "Reinforced launch pad and propellant gantry enabling surface-to-orbit shuttle transfers and fueling.",
            [CapSpaceportPad],
            SurfaceOnlyEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 120,
            LaborDemand: 5,
            ConstructionWorkRatePerHour: 0,
            AddedStorage:
            [
                new(StorageForm.CryoTank, 150_000, 260),
                new(StorageForm.CratedParts, 40_000, 60),
            ],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 1_400), new(EconomyMaterials.SilicateCeramics, 900), new(EconomyMaterials.MachineryParts, 600), new(EconomyMaterials.ElectronicComponents, 350)],
            ConstructionWorkHours: 120),
        new(
            "orbital-dock",
            "Orbital Docking Bay & Propellant Manifold",
            "Pressurized docking ring, cargo transfer cranes, and propellant manifold for orbital freighters and surface-to-orbit shuttles.",
            [CapOrbitalDock],
            OrbitalOnlyEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 80,
            LaborDemand: 4,
            ConstructionWorkRatePerHour: 0,
            AddedStorage:
            [
                new(StorageForm.CryoTank, 180_000, 320),
                new(StorageForm.BulkSolid, 100_000, 100),
                new(StorageForm.CratedParts, 60_000, 90),
            ],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 1_200), new(EconomyMaterials.TitaniumAlloy, 500), new(EconomyMaterials.MachineryParts, 500), new(EconomyMaterials.ElectronicComponents, 300)],
            ConstructionWorkHours: 110),
        new(
            "habitation-module",
            "Pressurized Habitation Module",
            "Provides 40 pressurized crew quarters with closed-loop thermal and atmosphere recycling.",
            [CapHabitation],
            AllEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 40,
            LaborDemand: 1,
            ConstructionWorkRatePerHour: 0,
            AddedStorage:
            [
                new(StorageForm.LiquidTank, 8_000, 10),
                new(StorageForm.PressurizedGas, 6_000, 12),
                new(StorageForm.CratedParts, 8_000, 15),
            ],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 700), new(EconomyMaterials.TitaniumAlloy, 250), new(EconomyMaterials.ElectronicComponents, 150)],
            ConstructionWorkHours: 64,
            BedCapacity: 40),
        new(
            "life-support-plant",
            "Closed-Loop Life Support Plant",
            "Melts and electrolyzes water ice into potable water and breathable oxygen for pressurized settlements.",
            [CapLifeSupport],
            AllEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 70,
            LaborDemand: 2,
            ConstructionWorkRatePerHour: 0,
            AddedStorage: [],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 500), new(EconomyMaterials.MachineryParts, 400), new(EconomyMaterials.ElectronicComponents, 200)],
            ConstructionWorkHours: 56),
        new(
            "hydroponics-bay",
            "Bioregenerative Hydroponics Bay",
            "Cultivates staple food and biological life-support consumables while releasing breathable oxygen.",
            [CapHydroponics],
            AllEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 85,
            LaborDemand: 2,
            ConstructionWorkRatePerHour: 0,
            AddedStorage: [],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 600), new(EconomyMaterials.PolymersFeedstock, 300), new(EconomyMaterials.ElectronicComponents, 150)],
            ConstructionWorkHours: 64),
        new(
            "civic-services-module",
            "Medical & Civic Services Hub",
            "Provides medical care, recreation, and crew support for up to 60 inhabitants, maintaining peak workforce efficiency.",
            [CapCivicServices],
            AllEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 35,
            LaborDemand: 2,
            ConstructionWorkRatePerHour: 0,
            AddedStorage: [],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 550), new(EconomyMaterials.PolymersFeedstock, 200), new(EconomyMaterials.ElectronicComponents, 200)],
            ConstructionWorkHours: 52,
            ServicesCapacity: 60),
        new(
            "research-lab",
            "Engineering Research Laboratory",
            "Applies Engineer cohorts and instrumentation power to unlock technologies in the civilian industrialization graph.",
            [CapResearchLab],
            AllEnvs,
            PowerGenerationKw: 0,
            PowerDemandKw: 110,
            LaborDemand: 4,
            ConstructionWorkRatePerHour: 0,
            AddedStorage: [],
            ConstructionBom: [new(EconomyMaterials.StructuralFrames, 650), new(EconomyMaterials.ElectronicComponents, 450), new(EconomyMaterials.MachineryParts, 250)],
            ConstructionWorkHours: 72),
    ];

    public static ImmutableArray<ProductionRecipe> Recipes { get; } =
    [
        // Ore smelting & reduction (inputs == outputs + tailingsKg strictly!)
        new(
            "smelt-iron-steel",
            "Smelt Iron Oxide → Steel Alloy + O₂",
            CapOreSmelting,
            Inputs: [new(EconomyMaterials.IronOxideOre, 1_000)],
            Outputs: [new(EconomyMaterials.SteelAlloy, 620), new(EconomyMaterials.Oxygen, 120)],
            TailingsKg: 260,
            BaseDurationHours: 1.0,
            PowerDemandKw: 150,
            LaborDemand: 4),
        new(
            "reduce-ilmenite-titanium",
            "Reduce Ilmenite → Titanium + Steel + O₂",
            CapOreSmelting,
            Inputs: [new(EconomyMaterials.TitaniumIlmenite, 1_000)],
            Outputs: [new(EconomyMaterials.TitaniumAlloy, 380), new(EconomyMaterials.SteelAlloy, 320), new(EconomyMaterials.Oxygen, 160)],
            TailingsKg: 140,
            BaseDurationHours: 1.5,
            PowerDemandKw: 180,
            LaborDemand: 5),

        // Ceramic sintering
        new(
            "sinter-regolith-ceramics",
            "Sinter Regolith → Silicate Ceramics",
            CapCeramicSintering,
            Inputs: [new(EconomyMaterials.Regolith, 1_000)],
            Outputs: [new(EconomyMaterials.SilicateCeramics, 850)],
            TailingsKg: 150,
            BaseDurationHours: 1.0,
            PowerDemandKw: 80,
            LaborDemand: 2),
        new(
            "sinter-silicate-ceramics",
            "Sinter Silicate Rock → Silicate Ceramics",
            CapCeramicSintering,
            Inputs: [new(EconomyMaterials.SilicateRock, 1_000)],
            Outputs: [new(EconomyMaterials.SilicateCeramics, 900)],
            TailingsKg: 100,
            BaseDurationHours: 1.0,
            PowerDemandKw: 80,
            LaborDemand: 2),

        // Electrolysis & volatile refining
        new(
            "electrolyze-water-ice",
            "Melt & Electrolyze Water Ice → O₂ + H₂",
            CapElectrolysis,
            Inputs: [new(EconomyMaterials.WaterIce, 1_000)],
            Outputs: [new(EconomyMaterials.Oxygen, 880), new(EconomyMaterials.Hydrogen, 110)],
            TailingsKg: 10,
            BaseDurationHours: 1.0,
            PowerDemandKw: 140,
            LaborDemand: 3),
        new(
            "electrolyze-liquid-water",
            "Electrolyze Liquid Water → O₂ + H₂",
            CapElectrolysis,
            Inputs: [new(EconomyMaterials.Water, 1_000)],
            Outputs: [new(EconomyMaterials.Oxygen, 888), new(EconomyMaterials.Hydrogen, 112)],
            TailingsKg: 0,
            BaseDurationHours: 1.0,
            PowerDemandKw: 120,
            LaborDemand: 2),
        new(
            "synthesize-propellant-hydrolox",
            "Liquefy Hydrolox → Refined Propellant",
            CapChemicalRefining,
            Inputs: [new(EconomyMaterials.Oxygen, 800), new(EconomyMaterials.Hydrogen, 200)],
            Outputs: [new(EconomyMaterials.RefinedPropellant, 1_000)],
            TailingsKg: 0,
            BaseDurationHours: 1.0,
            PowerDemandKw: 100,
            LaborDemand: 2),
        new(
            "synthesize-propellant-methalox",
            "Liquefy Methalox → Refined Propellant",
            CapChemicalRefining,
            Inputs: [new(EconomyMaterials.Oxygen, 750), new(EconomyMaterials.LiquidMethane, 250)],
            Outputs: [new(EconomyMaterials.RefinedPropellant, 1_000)],
            TailingsKg: 0,
            BaseDurationHours: 1.0,
            PowerDemandKw: 90,
            LaborDemand: 2),
        new(
            "refine-hydrocarbon-polymers",
            "Crack Hydrocarbons → Industrial Polymers",
            CapChemicalRefining,
            Inputs: [new(EconomyMaterials.Hydrocarbons, 1_000)],
            Outputs: [new(EconomyMaterials.PolymersFeedstock, 780)],
            TailingsKg: 220,
            BaseDurationHours: 1.0,
            PowerDemandKw: 110,
            LaborDemand: 3),
        new(
            "sabatier-polymers-co2",
            "Sabatier CO₂ + H₂ → Polymers + Water",
            CapChemicalRefining,
            Inputs: [new(EconomyMaterials.CarbonDioxide, 650), new(EconomyMaterials.Hydrogen, 350)],
            Outputs: [new(EconomyMaterials.PolymersFeedstock, 520), new(EconomyMaterials.Water, 480)],
            TailingsKg: 0,
            BaseDurationHours: 1.5,
            PowerDemandKw: 130,
            LaborDemand: 3),

        // Standardized parts fabrication
        new(
            "fabricate-structural-frames",
            "Fabricate Structural Frames",
            CapPartsFabrication,
            Inputs: [new(EconomyMaterials.SteelAlloy, 400), new(EconomyMaterials.TitaniumAlloy, 100)],
            Outputs: [new(EconomyMaterials.StructuralFrames, 480)],
            TailingsKg: 20,
            BaseDurationHours: 1.0,
            PowerDemandKw: 120,
            LaborDemand: 4),
        new(
            "fabricate-machinery-parts",
            "Fabricate Machinery Parts",
            CapPartsFabrication,
            Inputs: [new(EconomyMaterials.SteelAlloy, 300), new(EconomyMaterials.TitaniumAlloy, 150), new(EconomyMaterials.PolymersFeedstock, 50)],
            Outputs: [new(EconomyMaterials.MachineryParts, 475)],
            TailingsKg: 25,
            BaseDurationHours: 1.5,
            PowerDemandKw: 160,
            LaborDemand: 5),
        new(
            "fabricate-machinery-ceramic",
            "Fabricate Lunar Machinery Parts (Ceramic Seal)",
            CapPartsFabrication,
            Inputs: [new(EconomyMaterials.SteelAlloy, 300), new(EconomyMaterials.TitaniumAlloy, 150), new(EconomyMaterials.SilicateCeramics, 50)],
            Outputs: [new(EconomyMaterials.MachineryParts, 470)],
            TailingsKg: 30,
            BaseDurationHours: 1.5,
            PowerDemandKw: 160,
            LaborDemand: 5),
        new(
            "fabricate-electronics",
            "Fabricate Electronic Components",
            CapPartsFabrication,
            Inputs: [new(EconomyMaterials.RareEarthElements, 120), new(EconomyMaterials.SulfideOre, 180), new(EconomyMaterials.SilicateCeramics, 100)],
            Outputs: [new(EconomyMaterials.ElectronicComponents, 320)],
            TailingsKg: 80,
            BaseDurationHours: 2.0,
            PowerDemandKw: 180,
            LaborDemand: 6),
        new(
            "assemble-life-support",
            "Assemble Life Support Supplies",
            CapPartsFabrication,
            Inputs: [new(EconomyMaterials.Water, 300), new(EconomyMaterials.Oxygen, 150), new(EconomyMaterials.PolymersFeedstock, 100)],
            Outputs: [new(EconomyMaterials.LifeSupportConsumables, 550)],
            TailingsKg: 0,
            BaseDurationHours: 1.0,
            PowerDemandKw: 90,
            LaborDemand: 3),
        new(
            "life-support-ice-melt",
            "Life Support Ice Melt & O₂ Recovery",
            CapLifeSupport,
            Inputs: [new(EconomyMaterials.WaterIce, 1_000)],
            Outputs: [new(EconomyMaterials.Water, 750), new(EconomyMaterials.Oxygen, 220)],
            TailingsKg: 30,
            BaseDurationHours: 1.0,
            PowerDemandKw: 70,
            LaborDemand: 2),
        new(
            "hydroponics-consumables",
            "Bioregenerative Hydroponics Harvest",
            CapHydroponics,
            Inputs: [new(EconomyMaterials.Water, 400), new(EconomyMaterials.CarbonDioxide, 100)],
            Outputs: [new(EconomyMaterials.LifeSupportConsumables, 420), new(EconomyMaterials.Oxygen, 80)],
            TailingsKg: 0,
            BaseDurationHours: 2.0,
            PowerDemandKw: 85,
            LaborDemand: 2),
    ];

    private static readonly ImmutableDictionary<string, FacilityModuleBlueprint> BlueprintMap =
        ModuleBlueprints.ToImmutableDictionary(b => b.BlueprintId, StringComparer.Ordinal);

    private static readonly ImmutableDictionary<string, ProductionRecipe> RecipeMap =
        Recipes.ToImmutableDictionary(r => r.RecipeId, StringComparer.Ordinal);

    public static bool TryGetBlueprint(string? blueprintId, out FacilityModuleBlueprint blueprint)
    {
        if (!string.IsNullOrWhiteSpace(blueprintId) && BlueprintMap.TryGetValue(blueprintId, out var found))
        {
            blueprint = found;
            return true;
        }
        blueprint = null!;
        return false;
    }

    public static FacilityModuleBlueprint GetRequiredBlueprint(string blueprintId) =>
        TryGetBlueprint(blueprintId, out var bp)
            ? bp
            : throw new ArgumentException($"Unknown facility module blueprint '{blueprintId}'.", nameof(blueprintId));

    public static bool TryGetRecipe(string? recipeId, out ProductionRecipe recipe)
    {
        if (!string.IsNullOrWhiteSpace(recipeId) && RecipeMap.TryGetValue(recipeId, out var found))
        {
            recipe = found;
            return true;
        }
        recipe = null!;
        return false;
    }

    public static ProductionRecipe GetRequiredRecipe(string recipeId) =>
        TryGetRecipe(recipeId, out var r)
            ? r
            : throw new ArgumentException($"Unknown production recipe '{recipeId}'.", nameof(recipeId));
}
