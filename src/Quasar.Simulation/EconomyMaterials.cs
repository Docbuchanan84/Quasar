using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Physical containment class enforced by facility, vehicle, and station inventories.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StorageForm>))]
public enum StorageForm
{
    BulkSolid,
    LiquidTank,
    PressurizedGas,
    CryoTank,
    CratedParts,
    EngineeredUnit,
}

/// <summary>Industrial tier for grouping materials across extraction, refining, and manufacturing.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CommodityTier>))]
public enum CommodityTier
{
    RawSolid,
    RawLiquid,
    RawGas,
    Refined,
    Parts,
}

/// <summary>Authoritative physical specification for one tradeable, extractable, or manufactured commodity.</summary>
public sealed record EconomyCommodity(
    string Id,
    string Name,
    PlanetaryMaterialPhase Phase,
    StorageForm StorageForm,
    CommodityTier Tier,
    double DensityKgPerCubicMetre,
    string Summary);

/// <summary>
/// Compact V1 commodity catalog bridging planetary geology, surface hydrology, atmospheric constituents,
/// refining, manufacturing, and spacecraft propellant systems with one canonical ID namespace.
/// </summary>
public static class EconomyMaterials
{
    // Raw solids (aligned 1:1 with PlanetaryGeology material IDs)
    public const string IronOxideOre = "iron-oxide-ore";
    public const string TitaniumIlmenite = "titanium-ilmenite";
    public const string SilicateRock = "silicate-rock";
    public const string Regolith = "regolith";
    public const string WaterIce = "water-ice";
    public const string SulfideOre = "sulfide-ore";
    public const string RareEarthElements = "rare-earth-elements";

    // Raw liquids
    public const string Water = "water";
    public const string Hydrocarbons = "hydrocarbons";
    public const string LiquidMethane = "liquid-methane";

    // Raw gases
    public const string Hydrogen = "hydrogen";
    public const string Helium = "helium";
    public const string Methane = "methane";
    public const string CarbonDioxide = "carbon-dioxide";
    public const string Oxygen = "oxygen";
    public const string Nitrogen = "nitrogen";

    // Refined materials
    public const string SteelAlloy = "steel-alloy";
    public const string TitaniumAlloy = "titanium-alloy";
    public const string SilicateCeramics = "silicate-ceramics";
    public const string RefinedPropellant = "refined-propellant";
    public const string PolymersFeedstock = "polymers-feedstock";

    // Standardized parts & consumables
    public const string StructuralFrames = "structural-frames";
    public const string MachineryParts = "machinery-parts";
    public const string ElectronicComponents = "electronic-components";
    public const string LifeSupportConsumables = "life-support-consumables";

    public static ImmutableArray<EconomyCommodity> All { get; } =
    [
        // Raw solids
        new(IronOxideOre, "Iron Oxide Ore", PlanetaryMaterialPhase.Solid, StorageForm.BulkSolid, CommodityTier.RawSolid, 5_100,
            "Iron-bearing oxide ore for smelting structural steel alloys and metallic oxygen reduction."),
        new(TitaniumIlmenite, "Titanium Ilmenite", PlanetaryMaterialPhase.Solid, StorageForm.BulkSolid, CommodityTier.RawSolid, 4_720,
            "Iron-titanium oxide mineral concentrated in basaltic maria and mafic intrusions; source of titanium and byproduct oxygen."),
        new(SilicateRock, "Silicate Rock", PlanetaryMaterialPhase.Solid, StorageForm.BulkSolid, CommodityTier.RawSolid, 2_750,
            "Bulk silicate rock and basalt feedstock for sintered ceramics, radiation shielding, and civil foundations."),
        new(Regolith, "Surface Regolith", PlanetaryMaterialPhase.Solid, StorageForm.BulkSolid, CommodityTier.RawSolid, 1_650,
            "Unconsolidated planetary surface soil usable for sintering, shielding, and trace oxygen extraction."),
        new(WaterIce, "Water Ice", PlanetaryMaterialPhase.Solid, StorageForm.CryoTank, CommodityTier.RawSolid, 917,
            "Frozen water volatile found in polar cold traps, subsurface permafrost, and icy crusts; key source of water and propellant."),
        new(SulfideOre, "Metal Sulfide Ore", PlanetaryMaterialPhase.Solid, StorageForm.BulkSolid, CommodityTier.RawSolid, 4_500,
            "Copper-, nickel-, and iron-bearing hydrothermal or magmatic sulfide ore for electrical conductors and alloys."),
        new(RareEarthElements, "Rare-Earth Minerals", PlanetaryMaterialPhase.Solid, StorageForm.BulkSolid, CommodityTier.RawSolid, 4_900,
            "Refractory trace minerals required for high-efficiency electronics, permanent magnets, and precision sensors."),

        // Raw liquids
        new(Water, "Liquid Water", PlanetaryMaterialPhase.Liquid, StorageForm.LiquidTank, CommodityTier.RawLiquid, 1_000,
            "Liquid water pumped from surface oceans, lakes, rivers, or aquifers for life support, cooling, and electrolysis."),
        new(Hydrocarbons, "Crude Hydrocarbons", PlanetaryMaterialPhase.Liquid, StorageForm.LiquidTank, CommodityTier.RawLiquid, 850,
            "Biogenic liquid hydrocarbon deposits restricted to temperate wet worlds; feedstock for polymers and chemical synthesis."),
        new(LiquidMethane, "Liquid Methane", PlanetaryMaterialPhase.Liquid, StorageForm.CryoTank, CommodityTier.RawLiquid, 422,
            "Cryogenic liquid methane pumped from cold-world seas and lakes; direct fuel and carbon feedstock."),

        // Raw gases
        new(Hydrogen, "Hydrogen (H₂)", PlanetaryMaterialPhase.Gas, StorageForm.CryoTank, CommodityTier.RawGas, 70.8,
            "Lightest reaction mass and fusion/chemical propellant feedstock, collected from giant atmospheres or water electrolysis."),
        new(Helium, "Helium (He)", PlanetaryMaterialPhase.Gas, StorageForm.PressurizedGas, CommodityTier.RawGas, 125.0,
            "Inert pressurant, cryogenics working fluid, and fusion-system gas harvested from giant atmospheres."),
        new(Methane, "Methane Gas (CH₄)", PlanetaryMaterialPhase.Gas, StorageForm.CryoTank, CommodityTier.RawGas, 422.0,
            "Atmospheric methane harvested for rocket propellant synthesis and polymer chemistry."),
        new(CarbonDioxide, "Carbon Dioxide (CO₂)", PlanetaryMaterialPhase.Gas, StorageForm.PressurizedGas, CommodityTier.RawGas, 770.0,
            "Atmospheric carbon dioxide collected for Sabatier fuel synthesis, oxygen extraction, and agricultural greenhouses."),
        new(Oxygen, "Oxygen (O₂)", PlanetaryMaterialPhase.Gas, StorageForm.CryoTank, CommodityTier.RawGas, 1_141.0,
            "Breathable life-support oxidizer and chemical rocket oxidizer."),
        new(Nitrogen, "Nitrogen (N₂)", PlanetaryMaterialPhase.Gas, StorageForm.PressurizedGas, CommodityTier.RawGas, 807.0,
            "Habitat buffer gas and industrial fertilizer feedstock harvested from nitrogen-bearing atmospheres."),

        // Refined materials
        new(SteelAlloy, "Structural Steel Alloy", PlanetaryMaterialPhase.Solid, StorageForm.BulkSolid, CommodityTier.Refined, 7_850,
            "Refined iron alloy for heavy frames, pressure vessels, rails, and industrial infrastructure."),
        new(TitaniumAlloy, "Titanium Alloy", PlanetaryMaterialPhase.Solid, StorageForm.BulkSolid, CommodityTier.Refined, 4_430,
            "High strength-to-mass alloy for spacecraft structures, pressure hulls, and high-stress machinery."),
        new(SilicateCeramics, "Sintered Silicate Ceramics", PlanetaryMaterialPhase.Solid, StorageForm.BulkSolid, CommodityTier.Refined, 2_800,
            "Refined ceramic blocks, thermal liners, and structural masonry produced from rock and regolith."),
        new(RefinedPropellant, "Refined Propellant", PlanetaryMaterialPhase.Liquid, StorageForm.CryoTank, CommodityTier.Refined, 850,
            "Flight-grade reaction mass and propellant refined for spacecraft and orbital transfer operations."),
        new(PolymersFeedstock, "Industrial Polymers", PlanetaryMaterialPhase.Solid, StorageForm.BulkSolid, CommodityTier.Refined, 1_150,
            "Synthetic seals, insulation, composites, and cabling feedstock refined from carbon and hydrogen sources."),

        // Standardized parts
        new(StructuralFrames, "Structural Frames", PlanetaryMaterialPhase.Solid, StorageForm.CratedParts, CommodityTier.Parts, 1_200,
            "Prefabricated trusses, bulkheads, and mounting frames used to erect facilities and vehicles."),
        new(MachineryParts, "Machinery Parts", PlanetaryMaterialPhase.Solid, StorageForm.CratedParts, CommodityTier.Parts, 1_800,
            "Pumps, actuators, bearings, drills, and thermal exchangers for industrial assemblies."),
        new(ElectronicComponents, "Electronic Components", PlanetaryMaterialPhase.Solid, StorageForm.CratedParts, CommodityTier.Parts, 900,
            "Control boards, sensors, power electronics, and automation hardware."),
        new(LifeSupportConsumables, "Life Support Supplies", PlanetaryMaterialPhase.Solid, StorageForm.CratedParts, CommodityTier.Parts, 800,
            "Packaged water filters, food rations, medical kits, and atmosphere scrubbers sustaining crews and colonists."),
    ];

    private static readonly ImmutableDictionary<string, EconomyCommodity> ByIdMap =
        All.ToImmutableDictionary(c => c.Id, StringComparer.Ordinal);

    public static bool TryGet(string? id, out EconomyCommodity commodity)
    {
        if (!string.IsNullOrWhiteSpace(id) && ByIdMap.TryGetValue(id, out var found))
        {
            commodity = found;
            return true;
        }
        commodity = null!;
        return false;
    }

    public static EconomyCommodity GetRequired(string id) =>
        TryGet(id, out var found)
            ? found
            : throw new ArgumentException($"Unknown commodity '{id}'.", nameof(id));

    /// <summary>Maps an atmospheric constituent species code (e.g. CO2, H2, CH4) to a canonical V1 gas commodity ID.</summary>
    public static string? FromAtmosphericSpecies(string? species) => species?.Trim().ToUpperInvariant() switch
    {
        "H2" => Hydrogen,
        "HE" => Helium,
        "CH4" => Methane,
        "CO2" => CarbonDioxide,
        "O2" => Oxygen,
        "N2" => Nitrogen,
        _ => null,
    };

    /// <summary>Maps a surface hydrology liquid type to a canonical V1 raw liquid commodity ID.</summary>
    public static string? FromPlanetaryLiquid(PlanetaryLiquid? liquid) => liquid switch
    {
        PlanetaryLiquid.Water => Water,
        PlanetaryLiquid.Methane or PlanetaryLiquid.Ethane => LiquidMethane,
        _ => null,
    };

    /// <summary>Normalizes a geological material ID into a canonical V1 commodity ID.</summary>
    public static string? FromGeologyMaterial(string? materialId) => materialId switch
    {
        null or "" => null,
        "basalt" or "sediment" => SilicateRock,
        _ when ByIdMap.ContainsKey(materialId) => materialId,
        _ => null,
    };
}
