using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Civilian &amp; propulsion parametric component families in Economy Gameplay V1.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ComponentDesignFamily>))]
public enum ComponentDesignFamily
{
    ExcavationDrill = 0,
    FluidPump = 1,
    GasSeparator = 2,
    CargoModule = 3,
    PowerGenerator = 4,
    FusionTorchDrive = 5,
}

/// <summary>Lifecycle status of a versioned engineering design.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DesignStatus>))]
public enum DesignStatus
{
    Draft = 0,
    Validated = 1,
    Obsolete = 2,
}

/// <summary>Component-up assembly category composed from validated component revisions.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AssemblyKind>))]
public enum AssemblyKind
{
    CivilianVehicle = 0,
    FacilityModule = 1,
    OrbitalFreighter = 2,
}

/// <summary>Contextual "Teach While Designing" explanation generated directly from authoritative C# calculations.</summary>
public sealed record EngineeringExplanation(
    string Topic,
    string WhatItIs,
    string WhyItMatters,
    string SystemImpact);

/// <summary>Immutable evaluated preview or persisted revision of a parameterized civilian or propulsion component.</summary>
public sealed record ComponentDesignRecord(
    string DesignId,
    int Revision,
    ComponentDesignFamily Family,
    string OwnerId,
    string Name,
    DesignStatus Status,
    ImmutableDictionary<string, double> Parameters,
    ImmutableDictionary<string, double> DerivedMetrics,
    ImmutableArray<CommodityQuantity> BillOfMaterials,
    double ManufacturingWorkHours,
    ImmutableArray<string> RequiredTechIds,
    ImmutableArray<string> ValidationIssues,
    ImmutableArray<EngineeringExplanation> Explanations,
    long CreatedAtTicks);

/// <summary>Reference pinning a specific immutable <c>(DesignId, Revision)</c> inside a composed assembly or manufactured unit.</summary>
public sealed record DesignSlotReference(string SlotName, string DesignId, int Revision);

/// <summary>Component-up vehicle, ship, or facility assembly composed from validated component revisions.</summary>
public sealed record AssemblyDesignRecord(
    string AssemblyId,
    int Revision,
    AssemblyKind Kind,
    string OwnerId,
    string Name,
    ImmutableArray<DesignSlotReference> Components,
    double DryMassKg,
    double PayloadCapacityKg,
    double PowerBalanceKw,
    double PrimaryPerformanceValue,
    string PrimaryPerformanceUnit,
    ImmutableArray<CommodityQuantity> TotalBom,
    double AssemblyWorkHours,
    long CreatedAtTicks);

/// <summary>Manufactured hardware item sitting in a facility's inventory or pinned onto an installed extractor/facility/vehicle.</summary>
public sealed record ManufacturedHardwareItem(
    string ItemId,
    string OwnerId,
    string SystemId,
    string BodyId,
    string FacilityId,
    string DesignId,
    int Revision,
    ComponentDesignFamily Family,
    string DesignName,
    ImmutableDictionary<string, double> PinnedMetrics,
    long ManufacturedAtTicks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? InstalledOnId = null);

/// <summary>
/// Authoritative C# parametric engineering evaluator implementing Quasar's "One Engineering Truth"
/// and "Teach While Designing" pillars across 5 civilian component families plus the unified Fusion Torch.
/// </summary>
public static class ParametricEngineeringEvaluator
{
    public static ComponentDesignRecord Evaluate(
        ComponentDesignFamily family,
        string name,
        IReadOnlyDictionary<string, double> rawParameters,
        IReadOnlySet<string> unlockedTechIds,
        string designId = "preview",
        int revision = 1,
        string ownerId = "civ-sol",
        long atTicks = 0)
    {
        var p = rawParameters is null
            ? new Dictionary<string, double>(StringComparer.Ordinal)
            : new Dictionary<string, double>(rawParameters, StringComparer.Ordinal);

        return family switch
        {
            ComponentDesignFamily.ExcavationDrill => EvaluateDrill(designId, revision, ownerId, name, p, unlockedTechIds, atTicks),
            ComponentDesignFamily.FluidPump => EvaluatePump(designId, revision, ownerId, name, p, unlockedTechIds, atTicks),
            ComponentDesignFamily.GasSeparator => EvaluateGasSeparator(designId, revision, ownerId, name, p, unlockedTechIds, atTicks),
            ComponentDesignFamily.CargoModule => EvaluateCargoModule(designId, revision, ownerId, name, p, unlockedTechIds, atTicks),
            ComponentDesignFamily.PowerGenerator => EvaluatePowerGenerator(designId, revision, ownerId, name, p, unlockedTechIds, atTicks),
            ComponentDesignFamily.FusionTorchDrive => EvaluateFusionTorch(designId, revision, ownerId, name, p, unlockedTechIds, atTicks),
            _ => throw new ArgumentOutOfRangeException(nameof(family)),
        };
    }

    private static double Param(Dictionary<string, double> p, string key, double fallback) =>
        p.TryGetValue(key, out var val) && double.IsFinite(val) ? val : fallback;

    private static ComponentDesignRecord EvaluateDrill(
        string designId, int revision, string ownerId, string name,
        Dictionary<string, double> p, IReadOnlySet<string> unlocked, long atTicks)
    {
        var boreM = Param(p, "boreDiameterM", 1.2);
        var powerKw = Param(p, "drivePowerKw", 140.0);
        var alloyTier = Math.Round(Param(p, "alloyTier", 1.0)); // 1 = Steel, 2 = Titanium
        var automated = Math.Round(Param(p, "automated", 0.0)); // 0 = Crewed, 1 = Automated

        var issues = ImmutableArray.CreateBuilder<string>();
        var reqTech = ImmutableArray.CreateBuilder<string>();
        reqTech.Add(TechnologyCatalog.BasicLunarIndustry);

        if (boreM is < 0.4 or > 3.2) issues.Add("Bore diameter must be between 0.4 m and 3.2 m.");
        if (powerKw is < 40 or > 600) issues.Add("Drive power must be between 40 kW and 600 kW.");
        if (alloyTier is < 1 or > 2) issues.Add("Cutter alloy tier must be 1 (Steel) or 2 (Titanium).");

        if (boreM > 1.5 || alloyTier >= 2)
        {
            reqTech.Add(TechnologyCatalog.DeepDrilling);
            if (!unlocked.Contains(TechnologyCatalog.DeepDrilling))
                issues.Add("Requires technology 'Deep Subterranean Drilling' (deep-drilling) for bore > 1.5 m or titanium cutters.");
        }
        if (automated >= 1)
        {
            reqTech.Add(TechnologyCatalog.IndustrialAutomation);
            if (!unlocked.Contains(TechnologyCatalog.IndustrialAutomation))
                issues.Add("Requires technology 'Industrial Robotics & Telemetry' (industrial-automation) for automated drill rigs.");
        }

        // Physical scaling: excavation rate scales with bore cross-section (D^1.35) * drive power^0.65 * alloy cutter efficiency.
        var alloyBonus = alloyTier >= 2 ? 1.28 : 1.0;
        var rateKgPerHr = Math.Round(1_100.0 * Math.Pow(Math.Max(0.4, boreM), 1.35) * Math.Pow(Math.Max(40, powerKw) / 100.0, 0.65) * alloyBonus, 1);
        var maxDepthKm = Math.Round((alloyTier >= 2 ? 4.5 : 1.5) * Math.Sqrt(Math.Max(0.4, boreM)), 2);
        var dryMassKg = Math.Round(1_800.0 * Math.Pow(Math.Max(0.4, boreM), 1.8) + powerKw * 4.5 * (alloyTier >= 2 ? 0.85 : 1.0), 1);
        var laborReduction = automated >= 1 ? 0.35 : 0.0;

        var bom = ImmutableArray.CreateBuilder<CommodityQuantity>();
        bom.Add(new(EconomyMaterials.StructuralFrames, Math.Round(dryMassKg * 0.40, 1)));
        bom.Add(new(EconomyMaterials.MachineryParts, Math.Round(dryMassKg * 0.35, 1)));
        bom.Add(new(alloyTier >= 2 ? EconomyMaterials.TitaniumAlloy : EconomyMaterials.SteelAlloy, Math.Round(dryMassKg * 0.18, 1)));
        bom.Add(new(EconomyMaterials.ElectronicComponents, Math.Round(dryMassKg * (automated >= 1 ? 0.12 : 0.07), 1)));

        var normParams = ImmutableDictionary<string, double>.Empty
            .Add("boreDiameterM", Math.Round(boreM, 3))
            .Add("drivePowerKw", Math.Round(powerKw, 1))
            .Add("alloyTier", alloyTier)
            .Add("automated", automated);

        var metrics = ImmutableDictionary<string, double>.Empty
            .Add("excavationRateKgPerHour", rateKgPerHr)
            .Add("maxDepthKm", maxDepthKm)
            .Add("powerDrawKw", Math.Round(powerKw, 1))
            .Add("dryMassKg", dryMassKg)
            .Add("automationFactor", laborReduction);

        ImmutableArray<EngineeringExplanation> explanations =
        [
            new("Bore Diameter",
                "Width of the rotary cutter head biting into planetary regolith or bedrock.",
                "Larger bores cut quadratically more face area per turn, boosting ore extraction rate, but add heavy structural mass and require Deep Subterranean Drilling above 1.5 m.",
                $"Output: {rateKgPerHr:N0} kg/h · Max Depth: {maxDepthKm:F2} km"),
            new("Drive Power & Cutter Alloy",
                "Electrical torque supplied to the drill string and wear resistance of the cutter teeth.",
                "Titanium alloy cutters withstand harder rock at 1.28× throughput and triple depth rating while lowering rig mass compared to steel.",
                $"Power Draw: {powerKw:F0} kW · Rig Mass: {dryMassKg / 1_000.0:F2} t"),
        ];

        return new(designId, revision, ComponentDesignFamily.ExcavationDrill, ownerId,
            string.IsNullOrWhiteSpace(name) ? "Custom Excavation Drill" : name.Trim(),
            issues.Count == 0 ? DesignStatus.Validated : DesignStatus.Draft,
            normParams, metrics, bom.ToImmutable(),
            ManufacturingWorkHours: Math.Round(24.0 + dryMassKg / 180.0, 1),
            reqTech.Distinct(StringComparer.Ordinal).ToImmutableArray(),
            issues.ToImmutable(), explanations, atTicks);
    }

    private static ComponentDesignRecord EvaluatePump(
        string designId, int revision, string ownerId, string name,
        Dictionary<string, double> p, IReadOnlySet<string> unlocked, long atTicks)
    {
        var impellerM = Param(p, "impellerDiameterM", 0.55);
        var headBar = Param(p, "pressureHeadBar", 25.0);
        var cryo = Math.Round(Param(p, "cryoRated", 0.0));

        var issues = ImmutableArray.CreateBuilder<string>();
        var reqTech = ImmutableArray.CreateBuilder<string>();
        reqTech.Add(TechnologyCatalog.BasicLunarIndustry);

        if (impellerM is < 0.2 or > 1.6) issues.Add("Impeller diameter must be between 0.2 m and 1.6 m.");
        if (headBar is < 5 or > 120) issues.Add("Pressure head must be between 5 bar and 120 bar.");

        if (cryo >= 1 || headBar > 40)
        {
            reqTech.Add(TechnologyCatalog.CryoFluidHandling);
            if (!unlocked.Contains(TechnologyCatalog.CryoFluidHandling))
                issues.Add("Requires technology 'Cryogenic Fluid Handling' (cryo-fluid-handling) for cryogenic seals or pressure head > 40 bar.");
        }

        var rateKgPerHr = Math.Round(3_200.0 * Math.Pow(Math.Max(0.2, impellerM), 1.7) * Math.Sqrt(Math.Max(5, headBar) / 20.0), 1);
        var maxDepthKm = Math.Round(headBar * 0.045, 2);
        var powerKw = Math.Round(25.0 + (rateKgPerHr / 1_000.0) * (headBar * 0.42), 1);
        var dryMassKg = Math.Round(650.0 * Math.Pow(Math.Max(0.2, impellerM), 2.1) + headBar * 18.0 + (cryo >= 1 ? 350.0 : 0.0), 1);

        ImmutableArray<CommodityQuantity> bom =
        [
            new(EconomyMaterials.SteelAlloy, Math.Round(dryMassKg * 0.45, 1)),
            new(EconomyMaterials.MachineryParts, Math.Round(dryMassKg * 0.35, 1)),
            new(cryo >= 1 ? EconomyMaterials.TitaniumAlloy : EconomyMaterials.PolymersFeedstock, Math.Round(dryMassKg * 0.14, 1)),
            new(EconomyMaterials.ElectronicComponents, Math.Round(dryMassKg * 0.06, 1)),
        ];

        var normParams = ImmutableDictionary<string, double>.Empty
            .Add("impellerDiameterM", Math.Round(impellerM, 3))
            .Add("pressureHeadBar", Math.Round(headBar, 1))
            .Add("cryoRated", cryo);

        var metrics = ImmutableDictionary<string, double>.Empty
            .Add("extractionRateKgPerHour", rateKgPerHr)
            .Add("maxDepthKm", maxDepthKm)
            .Add("cryoCompatible", cryo >= 1 ? 1.0 : 0.0)
            .Add("powerDrawKw", powerKw)
            .Add("dryMassKg", dryMassKg);

        ImmutableArray<EngineeringExplanation> explanations =
        [
            new("Impeller & Pressure Head",
                "Centrifugal rotor diameter and discharge pressure lifting water, brine, or cryogenic methane from wells or coastlines.",
                "Higher pressure head reaches deeper subsurface aquifers but increases shaft power draw linearly.",
                $"Flow: {rateKgPerHr:N0} kg/h · Depth: {maxDepthKm:F2} km · Power: {powerKw:F0} kW"),
            new("Cryogenic Seal Package",
                "Metallic bellows and titanium housing rated below 100 K.",
                "Required to pump liquid methane/ethane on Titan without brittle seal fracture.",
                cryo >= 1 ? "Certified for Titan Cryo-Seas & Liquid Propellants" : "Standard Temperate Water / Brine Service"),
        ];

        return new(designId, revision, ComponentDesignFamily.FluidPump, ownerId,
            string.IsNullOrWhiteSpace(name) ? "Custom Fluid Pump" : name.Trim(),
            issues.Count == 0 ? DesignStatus.Validated : DesignStatus.Draft,
            normParams, metrics, bom, Math.Round(18.0 + dryMassKg / 160.0, 1),
            reqTech.Distinct(StringComparer.Ordinal).ToImmutableArray(),
            issues.ToImmutable(), explanations, atTicks);
    }

    private static ComponentDesignRecord EvaluateGasSeparator(
        string designId, int revision, string ownerId, string name,
        Dictionary<string, double> p, IReadOnlySet<string> unlocked, long atTicks)
    {
        var intakeM2 = Param(p, "intakeAreaM2", 10.0);
        var compRatio = Param(p, "compressorRatio", 6.0);
        var cryoStage = Math.Round(Param(p, "cryoStage", 0.0));

        var issues = ImmutableArray.CreateBuilder<string>();
        var reqTech = ImmutableArray.CreateBuilder<string>();
        reqTech.Add(TechnologyCatalog.BasicLunarIndustry);

        if (intakeM2 is < 2 or > 45) issues.Add("Intake area must be between 2 m² and 45 m².");
        if (compRatio is < 2 or > 24) issues.Add("Compressor ratio must be between 2:1 and 24:1.");

        if (compRatio > 8)
        {
            reqTech.Add(TechnologyCatalog.ThinAtmosphereHarvesting);
            if (!unlocked.Contains(TechnologyCatalog.ThinAtmosphereHarvesting))
                issues.Add("Requires technology 'Thin-Atmosphere Compression' (thin-atmosphere-harvesting) for compression ratio > 8:1.");
        }
        if (cryoStage >= 1)
        {
            reqTech.Add(TechnologyCatalog.OuterSolCryoExtraction);
            if (!unlocked.Contains(TechnologyCatalog.OuterSolCryoExtraction))
                issues.Add("Requires technology 'Outer-Sol Cryo-Industrial Rigs' (outer-sol-cryo-extraction) for cryogenic liquefaction stages.");
        }

        var rateKgPerHr = Math.Round(140.0 * Math.Max(2, intakeM2) * Math.Pow(Math.Max(2, compRatio) / 4.0, 0.72) * (cryoStage >= 1 ? 1.35 : 1.0), 1);
        var minPressureBar = Math.Round(0.12 / Math.Max(2, compRatio), 4);
        var powerKw = Math.Round(30.0 + intakeM2 * 4.5 * Math.Log(Math.Max(2, compRatio)) + (cryoStage >= 1 ? 85.0 : 0.0), 1);
        var dryMassKg = Math.Round(900.0 + intakeM2 * 65.0 + compRatio * 85.0 + (cryoStage >= 1 ? 600.0 : 0.0), 1);

        ImmutableArray<CommodityQuantity> bom =
        [
            new(EconomyMaterials.StructuralFrames, Math.Round(dryMassKg * 0.38, 1)),
            new(EconomyMaterials.MachineryParts, Math.Round(dryMassKg * 0.36, 1)),
            new(EconomyMaterials.ElectronicComponents, Math.Round(dryMassKg * 0.14, 1)),
            new(EconomyMaterials.SilicateCeramics, Math.Round(dryMassKg * 0.12, 1)),
        ];

        var normParams = ImmutableDictionary<string, double>.Empty
            .Add("intakeAreaM2", Math.Round(intakeM2, 1))
            .Add("compressorRatio", Math.Round(compRatio, 1))
            .Add("cryoStage", cryoStage);

        var metrics = ImmutableDictionary<string, double>.Empty
            .Add("extractionRateKgPerHour", rateKgPerHr)
            .Add("minAmbientPressureBar", minPressureBar)
            .Add("powerDrawKw", powerKw)
            .Add("dryMassKg", dryMassKg);

        ImmutableArray<EngineeringExplanation> explanations =
        [
            new("Intake Area & Compression Ratio",
                "Swept atmospheric duct cross-section and multi-stage pressure amplification.",
                "High compression ratios unlock harvesting in thin Martian CO₂ (0.006 bar), at the cost of logarithmic compressor power.",
                $"Collection: {rateKgPerHr:N0} kg/h · Min Pressure: {minPressureBar:F4} bar · Power: {powerKw:F0} kW"),
        ];

        return new(designId, revision, ComponentDesignFamily.GasSeparator, ownerId,
            string.IsNullOrWhiteSpace(name) ? "Custom Gas Separator" : name.Trim(),
            issues.Count == 0 ? DesignStatus.Validated : DesignStatus.Draft,
            normParams, metrics, bom, Math.Round(22.0 + dryMassKg / 150.0, 1),
            reqTech.Distinct(StringComparer.Ordinal).ToImmutableArray(),
            issues.ToImmutable(), explanations, atTicks);
    }

    private static ComponentDesignRecord EvaluateCargoModule(
        string designId, int revision, string ownerId, string name,
        Dictionary<string, double> p, IReadOnlySet<string> unlocked, long atTicks)
    {
        var volumeM3 = Param(p, "volumeM3", 36.0);
        var alloyTier = Math.Round(Param(p, "alloyTier", 1.0)); // 1 = Steel, 2 = Titanium
        var cryoInsulated = Math.Round(Param(p, "cryoInsulated", 0.0));

        var issues = ImmutableArray.CreateBuilder<string>();
        var reqTech = ImmutableArray.CreateBuilder<string>();
        reqTech.Add(TechnologyCatalog.SurfaceLogistics);

        if (volumeM3 is < 10 or > 260) issues.Add("Cargo volume must be between 10 m³ and 260 m³.");
        if (alloyTier is < 1 or > 2) issues.Add("Shell alloy tier must be 1 (Steel) or 2 (Titanium).");

        if (volumeM3 > 60 || alloyTier >= 2)
        {
            reqTech.Add(TechnologyCatalog.HeavyCargoFrames);
            if (!unlocked.Contains(TechnologyCatalog.HeavyCargoFrames))
                issues.Add("Requires technology 'Heavy Modular Cargo Frames' (heavy-cargo-frames) for volume > 60 m³ or titanium shells.");
        }
        if (cryoInsulated >= 1)
        {
            reqTech.Add(TechnologyCatalog.CryoFluidHandling);
            if (!unlocked.Contains(TechnologyCatalog.CryoFluidHandling))
                issues.Add("Requires technology 'Cryogenic Fluid Handling' (cryo-fluid-handling) for cryogenic insulation.");
        }

        // Rated structural payload scales with volume & titanium strength-to-weight ratio.
        var maxPayloadKg = Math.Round(volumeM3 * (alloyTier >= 2 ? 920.0 : 720.0), 0);
        var dryMassKg = Math.Round(volumeM3 * (alloyTier >= 2 ? 52.0 : 78.0) + (cryoInsulated >= 1 ? volumeM3 * 12.0 : 0.0), 1);
        var transferRateKgPerSec = Math.Round(8.0 + Math.Sqrt(volumeM3) * 2.2, 1);

        ImmutableArray<CommodityQuantity> bom =
        [
            new(EconomyMaterials.StructuralFrames, Math.Round(dryMassKg * 0.45, 1)),
            new(alloyTier >= 2 ? EconomyMaterials.TitaniumAlloy : EconomyMaterials.SteelAlloy, Math.Round(dryMassKg * 0.42, 1)),
            new(EconomyMaterials.MachineryParts, Math.Round(dryMassKg * 0.13, 1)),
        ];

        var normParams = ImmutableDictionary<string, double>.Empty
            .Add("volumeM3", Math.Round(volumeM3, 1))
            .Add("alloyTier", alloyTier)
            .Add("cryoInsulated", cryoInsulated);

        var metrics = ImmutableDictionary<string, double>.Empty
            .Add("maxPayloadMassKg", maxPayloadKg)
            .Add("maxVolumeM3", Math.Round(volumeM3, 1))
            .Add("transferRateKgPerSecond", transferRateKgPerSec)
            .Add("dryMassKg", dryMassKg);

        ImmutableArray<EngineeringExplanation> explanations =
        [
            new("Internal Volume & Structural Shell",
                "Pressurized or bulk container volume fitted onto surface haulers, ships, or orbital freighters.",
                "Titanium shells carry 28% more payload per cubic metre at 33% lower structural tare mass, improving rover slope climbing and freighter Δv.",
                $"Payload: {maxPayloadKg / 1_000.0:F1} t · Volume: {volumeM3:F0} m³ · Tare Mass: {dryMassKg / 1_000.0:F2} t"),
        ];

        return new(designId, revision, ComponentDesignFamily.CargoModule, ownerId,
            string.IsNullOrWhiteSpace(name) ? "Custom Cargo Hold" : name.Trim(),
            issues.Count == 0 ? DesignStatus.Validated : DesignStatus.Draft,
            normParams, metrics, bom, Math.Round(16.0 + dryMassKg / 200.0, 1),
            reqTech.Distinct(StringComparer.Ordinal).ToImmutableArray(),
            issues.ToImmutable(), explanations, atTicks);
    }

    private static ComponentDesignRecord EvaluatePowerGenerator(
        string designId, int revision, string ownerId, string name,
        Dictionary<string, double> p, IReadOnlySet<string> unlocked, long atTicks)
    {
        var mode = Math.Round(Param(p, "generatorMode", 0.0)); // 0 = SolarArray, 1 = FissionCore
        var scaleMetric = Param(p, "scaleMetric", mode >= 1 ? 1_200.0 : 800.0); // Solar area m² OR Fission thermal kW
        var effPct = Param(p, "efficiencyPct", mode >= 1 ? 32.0 : 22.0);

        var issues = ImmutableArray.CreateBuilder<string>();
        var reqTech = ImmutableArray.CreateBuilder<string>();
        reqTech.Add(TechnologyCatalog.BasicLunarIndustry);

        double elecKw;
        double radiatorM2;
        double dryMassKg;
        ImmutableArray<CommodityQuantity> bom;
        ImmutableArray<EngineeringExplanation> explanations;

        if (mode < 1)
        {
            // Solar Photovoltaic Array (1.36 kW/m² solar irradiance baseline at 1 AU)
            if (scaleMetric is < 200 or > 4_000) issues.Add("Solar array area must be between 200 m² and 4,000 m².");
            if (effPct is < 16 or > 38) issues.Add("Photovoltaic efficiency must be between 16% and 38%.");
            if (effPct > 24 || scaleMetric > 1_200)
            {
                reqTech.Add(TechnologyCatalog.HighEfficiencySolar);
                if (!unlocked.Contains(TechnologyCatalog.HighEfficiencySolar))
                    issues.Add("Requires technology 'Multi-Junction Photovoltaics' (high-efficiency-solar) for efficiency > 24% or area > 1,200 m².");
            }

            elecKw = Math.Round(scaleMetric * 1.361 * (effPct / 100.0), 1);
            radiatorM2 = 0.0;
            dryMassKg = Math.Round(scaleMetric * (1.8 + (effPct - 16.0) * 0.05), 1);
            bom =
            [
                new(EconomyMaterials.StructuralFrames, Math.Round(dryMassKg * 0.55, 1)),
                new(EconomyMaterials.ElectronicComponents, Math.Round(dryMassKg * 0.35, 1)),
                new(EconomyMaterials.SilicateCeramics, Math.Round(dryMassKg * 0.10, 1)),
            ];
            explanations =
            [
                new("Photovoltaic Area & Cell Efficiency",
                    "Deployed collector wing area and multi-junction sunlight-to-electricity conversion efficiency.",
                    "Higher efficiency generates more kW per m² with less structural boom mass, using more rare-earth electronics.",
                    $"Output (1 AU): {elecKw:F0} kW · Array Mass: {dryMassKg / 1_000.0:F2} t"),
            ];
        }
        else
        {
            // Compact Fission Core
            if (scaleMetric is < 400 or > 4_000) issues.Add("Fission thermal power must be between 400 kWth and 4,000 kWth.");
            if (effPct is < 24 or > 42) issues.Add("Thermal conversion efficiency must be between 24% and 42%.");
            if (scaleMetric > 1_800 || effPct > 34)
            {
                reqTech.Add(TechnologyCatalog.CompactFissionCores);
                if (!unlocked.Contains(TechnologyCatalog.CompactFissionCores))
                    issues.Add("Requires technology 'High-Density Fission Cores' (compact-fission-cores) for thermal power > 1,800 kWth or efficiency > 34%.");
            }

            elecKw = Math.Round(scaleMetric * (effPct / 100.0), 1);
            var wasteHeatKw = scaleMetric - elecKw;
            radiatorM2 = Math.Round(wasteHeatKw / 14.0, 1); // ~14 kW/m² high-temp radiator rejection
            dryMassKg = Math.Round(1_600.0 + scaleMetric * 1.15 + radiatorM2 * 9.5, 1);
            bom =
            [
                new(EconomyMaterials.StructuralFrames, Math.Round(dryMassKg * 0.35, 1)),
                new(EconomyMaterials.MachineryParts, Math.Round(dryMassKg * 0.30, 1)),
                new(EconomyMaterials.TitaniumAlloy, Math.Round(dryMassKg * 0.20, 1)),
                new(EconomyMaterials.ElectronicComponents, Math.Round(dryMassKg * 0.15, 1)),
            ];
            explanations =
            [
                new("Fission Thermal Core & Waste-Heat Radiators",
                    "Nuclear reactor thermal output, Brayton/Stirling conversion efficiency, and thermal rejection wings.",
                    "Fission operates continuously in polar shadow, underground mines, and outer Sol, but rejecting waste heat in vacuum requires radiator area proportional to (1 - efficiency).",
                    $"Electrical: {elecKw:F0} kW · Waste Heat: {wasteHeatKw:F0} kW · Radiators: {radiatorM2:F0} m²"),
            ];
        }

        var normParams = ImmutableDictionary<string, double>.Empty
            .Add("generatorMode", mode)
            .Add("scaleMetric", Math.Round(scaleMetric, 1))
            .Add("efficiencyPct", Math.Round(effPct, 1));

        var metrics = ImmutableDictionary<string, double>.Empty
            .Add("electricalOutputKw", elecKw)
            .Add("radiatorAreaM2", radiatorM2)
            .Add("dryMassKg", dryMassKg);

        return new(designId, revision, ComponentDesignFamily.PowerGenerator, ownerId,
            string.IsNullOrWhiteSpace(name) ? (mode >= 1 ? "Custom Fission Reactor" : "Custom Solar Array") : name.Trim(),
            issues.Count == 0 ? DesignStatus.Validated : DesignStatus.Draft,
            normParams, metrics, bom, Math.Round(30.0 + dryMassKg / 140.0, 1),
            reqTech.Distinct(StringComparer.Ordinal).ToImmutableArray(),
            issues.ToImmutable(), explanations, atTicks);
    }

    private static ComponentDesignRecord EvaluateFusionTorch(
        string designId, int revision, string ownerId, string name,
        Dictionary<string, double> p, IReadOnlySet<string> unlocked, long atTicks)
    {
        var jetPowerGw = Param(p, "jetPowerGw", 150.0);
        var exhaustKmS = Param(p, "exhaustSpeedKmPerSecond", 1_000.0);
        var nozzleM = Param(p, "nozzleDiameterM", 2.0);

        var issues = ImmutableArray.CreateBuilder<string>();
        var reqTech = ImmutableArray.CreateBuilder<string>();
        reqTech.Add(TechnologyCatalog.CislunarFreightArchitectures);

        if (jetPowerGw > 220 || exhaustKmS > 1_200)
        {
            reqTech.Add(TechnologyCatalog.HighIspTorchNozzles);
            if (!unlocked.Contains(TechnologyCatalog.HighIspTorchNozzles))
                issues.Add("Requires technology 'High-Field Magnetic Torch Nozzles' (high-isp-torch-nozzles) for jet power > 220 GW or exhaust > 1,200 km/s.");
        }

        var torchDesign = new FusionTorchDesign(jetPowerGw, exhaustKmS, nozzleM);
        ChemicalEngine? engine = null;
        try
        {
            engine = FusionTorchDesigner.BuildEngine(torchDesign, out _);
        }
        catch (ArgumentException ex)
        {
            issues.Add(ex.Message);
        }

        var dryMassKg = engine?.DryMassKg ?? 1_000.0;
        var thrustN = engine?.ThrustN ?? 0.0;
        var massFlow = engine is not null ? engine.ThrustN / engine.ExhaustVelocityMPerSecond : 0.0;
        ImmutableArray<CommodityQuantity> bom =
        [
            new(EconomyMaterials.TitaniumAlloy, Math.Round(dryMassKg * 0.45, 1)),
            new(EconomyMaterials.MachineryParts, Math.Round(dryMassKg * 0.30, 1)),
            new(EconomyMaterials.ElectronicComponents, Math.Round(dryMassKg * 0.25, 1)),
        ];

        var normParams = ImmutableDictionary<string, double>.Empty
            .Add("jetPowerGw", Math.Round(jetPowerGw, 1))
            .Add("exhaustSpeedKmPerSecond", Math.Round(exhaustKmS, 1))
            .Add("nozzleDiameterM", Math.Round(nozzleM, 2));

        var metrics = ImmutableDictionary<string, double>.Empty
            .Add("thrustN", Math.Round(thrustN, 1))
            .Add("massFlowKgPerSecond", Math.Round(massFlow, 4))
            .Add("exhaustVelocityMps", Math.Round(exhaustKmS * 1_000.0, 1))
            .Add("dryMassKg", Math.Round(dryMassKg, 1));

        ImmutableArray<EngineeringExplanation> explanations =
        [
            new("Magnetic Nozzle & Jet Power",
                "Fusion plasma jet power divided by exhaust speed yields continuous thrust (F = 2P / ve).",
                "Higher exhaust speed stretches propellant Δv across the Solar System, while lower exhaust speed trades Δv for higher thrust acceleration.",
                $"Thrust: {thrustN / 1_000.0:F1} kN · Mass Flow: {massFlow:F3} kg/s · Dry Mass: {dryMassKg / 1_000.0:F2} t"),
        ];

        return new(designId, revision, ComponentDesignFamily.FusionTorchDrive, ownerId,
            string.IsNullOrWhiteSpace(name) ? "Custom Fusion Torch" : name.Trim(),
            issues.Count == 0 ? DesignStatus.Validated : DesignStatus.Draft,
            normParams, metrics, bom, Math.Round(80.0 + dryMassKg / 120.0, 1),
            reqTech.Distinct(StringComparer.Ordinal).ToImmutableArray(),
            issues.ToImmutable(), explanations, atTicks);
    }
}
