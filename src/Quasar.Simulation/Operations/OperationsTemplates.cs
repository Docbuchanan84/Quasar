using System.Collections.Immutable;

namespace Quasar.Simulation;

/// <summary>Built-in library of reusable parameterized Mission &amp; SOP templates.</summary>
public static class OperationsTemplates
{
    public static ImmutableArray<MissionTemplate> BuiltIn { get; } =
    [
        new(
            TemplateId: "tpl-mining-supply-loop",
            Name: "Mining-to-Smelter Supply Loop",
            Category: "Civilian Logistics",
            Description: "Maintains target ore or volatile buffer at a processing facility using eligible surface carriers, with optional Corridor escalation.",
            MissionKind: OperationMissionKind.LogisticsSupply,
            DefaultOrganization: "Regional Transport Directorate",
            DefaultAutonomy: CommandAutonomyMode.Supervised,
            DefaultFidelity: MissionFidelityMode.Discrete,
            DefaultNotification: OperationNotificationPolicy.Notify,
            DefaultPriority: 3,
            DefaultMinStockKg: 4_000,
            DefaultTargetStockKg: 14_000,
            DefaultTargetMassKg: 10_000,
            IsBuiltIn: true,
            RequiredParameters: ["originFacilityId", "destinationFacilityId", "commodityId"],
            DefaultCommodityId: EconomyMaterials.WaterIce),

        new(
            TemplateId: "tpl-surface-orbit-relay",
            Name: "Surface-to-Orbit Propellant Relay",
            Category: "Intermodal Logistics",
            Description: "Coordinates multi-domain handoff from surface extractor/plant through a spaceport pad into orbital dock storage, tracking the bottleneck leg.",
            MissionKind: OperationMissionKind.IntermodalRelay,
            DefaultOrganization: "Orbital Logistics Authority",
            DefaultAutonomy: CommandAutonomyMode.Supervised,
            DefaultFidelity: MissionFidelityMode.Discrete,
            DefaultNotification: OperationNotificationPolicy.Notify,
            DefaultPriority: 2,
            DefaultMinStockKg: 3_000,
            DefaultTargetStockKg: 12_000,
            DefaultTargetMassKg: 8_000,
            IsBuiltIn: true,
            RequiredParameters: ["originFacilityId", "destinationFacilityId", "orbitalDestinationFacilityId", "commodityId"],
            DefaultCommodityId: EconomyMaterials.RefinedPropellant),

        new(
            TemplateId: "tpl-industrial-quota",
            Name: "Continuous Industrial Production Quota",
            Category: "Industry",
            Description: "Enforces prioritized refining or fabrication output at an economic facility while monitoring input and power bottlenecks.",
            MissionKind: OperationMissionKind.IndustrialProduction,
            DefaultOrganization: "Industrial Operations Bureau",
            DefaultAutonomy: CommandAutonomyMode.Autonomous,
            DefaultFidelity: MissionFidelityMode.Discrete,
            DefaultNotification: OperationNotificationPolicy.Notify,
            DefaultPriority: 4,
            DefaultMinStockKg: 0,
            DefaultTargetStockKg: 0,
            DefaultTargetMassKg: 25_000,
            IsBuiltIn: true,
            RequiredParameters: ["destinationFacilityId", "recipeId"],
            DefaultRecipeId: "electrolyze-water-ice"),

        new(
            TemplateId: "tpl-outpost-construction",
            Name: "Outpost Construction & Supply Program",
            Category: "Construction",
            Description: "Tracks facility expansion progress, emits construction material supply requests, and pauses or alerts upon completion.",
            MissionKind: OperationMissionKind.FacilityConstruction,
            DefaultOrganization: "Civil Engineering Corps",
            DefaultAutonomy: CommandAutonomyMode.Supervised,
            DefaultFidelity: MissionFidelityMode.Discrete,
            DefaultNotification: OperationNotificationPolicy.PauseClock,
            DefaultPriority: 2,
            DefaultMinStockKg: 2_000,
            DefaultTargetStockKg: 8_000,
            DefaultTargetMassKg: 6_000,
            IsBuiltIn: true,
            RequiredParameters: ["destinationFacilityId"],
            DefaultCommodityId: EconomyMaterials.StructuralFrames),

        new(
            TemplateId: "tpl-resource-survey-sweep",
            Name: "Planetary Resource Survey Sweep",
            Category: "Exploration",
            Description: "Schedules coarse-to-detailed orbital scans and surface prospecting across a target body.",
            MissionKind: OperationMissionKind.ResourceSurvey,
            DefaultOrganization: "Planetary Geological Survey",
            DefaultAutonomy: CommandAutonomyMode.Autonomous,
            DefaultFidelity: MissionFidelityMode.Discrete,
            DefaultNotification: OperationNotificationPolicy.Notify,
            DefaultPriority: 5,
            DefaultMinStockKg: 0,
            DefaultTargetStockKg: 0,
            DefaultTargetMassKg: 0,
            IsBuiltIn: true,
            RequiredParameters: ["bodyId"]),

        new(
            TemplateId: "tpl-system-survey-sweep",
            Name: "Autonomous System Survey Sweep",
            Category: "Exploration",
            Description: "Standing exploration mission: assigns an orbital survey vessel to automatically fly to unsurveyed bodies in the system, conduct 24h detailed scans, and move on to the next target.",
            MissionKind: OperationMissionKind.SystemSurveySweep,
            DefaultOrganization: "Deep Space Exploration Corps",
            DefaultAutonomy: CommandAutonomyMode.Autonomous,
            DefaultFidelity: MissionFidelityMode.Discrete,
            DefaultNotification: OperationNotificationPolicy.Notify,
            DefaultPriority: 3,
            DefaultMinStockKg: 0,
            DefaultTargetStockKg: 0,
            DefaultTargetMassKg: 0,
            IsBuiltIn: true,
            RequiredParameters: ["systemId"]),

        new(
            TemplateId: "tpl-orbital-freight-line",
            Name: "Interplanetary Orbital Freight Line",
            Category: "Orbital Logistics",
            Description: "Assigns an orbital freighter to run automated multi-leg Dock -> Refuel -> Load -> Transit -> Dock -> Unload loops between two Orbital Docks.",
            MissionKind: OperationMissionKind.OrbitalFreight,
            DefaultOrganization: "Orbital Logistics Authority",
            DefaultAutonomy: CommandAutonomyMode.Supervised,
            DefaultFidelity: MissionFidelityMode.Discrete,
            DefaultNotification: OperationNotificationPolicy.Notify,
            DefaultPriority: 2,
            DefaultMinStockKg: 5_000,
            DefaultTargetStockKg: 25_000,
            DefaultTargetMassKg: 20_000,
            IsBuiltIn: true,
            RequiredParameters: ["originFacilityId", "orbitalDestinationFacilityId", "commodityId"],
            DefaultCommodityId: EconomyMaterials.StructuralFrames),

        new(
            TemplateId: "tpl-emergency-sar-response",
            Name: "Standing Emergency & Logistics Recovery",
            Category: "Emergency & Support",
            Description: "Monitors open distress, medical evacuation, salvage, and shortage tickets in a region and proposes or dispatches rapid response.",
            MissionKind: OperationMissionKind.SupportAndRescue,
            DefaultOrganization: "Civil Safety & Recovery Service",
            DefaultAutonomy: CommandAutonomyMode.Manual,
            DefaultFidelity: MissionFidelityMode.Discrete,
            DefaultNotification: OperationNotificationPolicy.RequireDecision,
            DefaultPriority: 1,
            DefaultMinStockKg: 0,
            DefaultTargetStockKg: 0,
            DefaultTargetMassKg: 2_000,
            IsBuiltIn: true,
            RequiredParameters: ["bodyId"]),
    ];

    public static bool TryGetBuiltIn(string templateId, out MissionTemplate template)
    {
        foreach (var item in BuiltIn)
        {
            if (string.Equals(item.TemplateId, templateId, StringComparison.Ordinal))
            {
                template = item;
                return true;
            }
        }
        template = null!;
        return false;
    }
}
