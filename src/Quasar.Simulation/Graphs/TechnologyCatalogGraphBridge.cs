using System.Collections.Immutable;
using System.Text.Json;

namespace Quasar.Simulation.Graphs;

/// <summary>
/// Compiled narrow simulation view of a validated Graph Studio technology definition pack.
/// Mirrors TechnologyCatalog's lookup and prerequisite API without coupling simulation runtime
/// to presentation or editor concerns.
/// </summary>
public sealed class CompiledTechnologyCatalog
{
    private readonly ImmutableDictionary<string, TechnologyNode> nodeMap;

    public CompiledTechnologyCatalog(
        ImmutableArray<TechnologyNode> nodes,
        ImmutableArray<string> starterTechIds,
        string sourceNamespace,
        string packVersion,
        long contentRevision)
    {
        Nodes = nodes;
        StarterTechIds = starterTechIds;
        SourceNamespace = sourceNamespace;
        PackVersion = packVersion;
        ContentRevision = contentRevision;
        nodeMap = nodes.ToImmutableDictionary(n => n.TechId, StringComparer.Ordinal);
    }

    public ImmutableArray<TechnologyNode> Nodes { get; }
    public ImmutableArray<string> StarterTechIds { get; }
    public string SourceNamespace { get; }
    public string PackVersion { get; }
    public long ContentRevision { get; }

    public bool TryGet(string? techId, out TechnologyNode node)
    {
        if (!string.IsNullOrWhiteSpace(techId) && nodeMap.TryGetValue(techId, out var found))
        {
            node = found;
            return true;
        }
        node = null!;
        return false;
    }

    public TechnologyNode GetRequired(string techId) =>
        TryGet(techId, out var node)
            ? node
            : throw new ArgumentException($"Unknown technology '{techId}'.", nameof(techId));

    public bool ArePrerequisitesMet(string techId, IReadOnlySet<string> unlocked)
    {
        var node = GetRequired(techId);
        foreach (var prereq in node.PrerequisiteTechIds)
            if (!unlocked.Contains(prereq))
                return false;
        return true;
    }
}

public sealed record TechnologyCatalogCompileResult(
    bool Succeeded,
    CompiledTechnologyCatalog? Catalog,
    GraphValidationReport Validation);

/// <summary>
/// Lossless bridge between Quasar's existing 14-node TechnologyCatalog and Graph Studio V2
/// documents, plus starter project, multi-layer sample, and multi-board layer-cake demo builders.
/// </summary>
public static class TechnologyCatalogGraphBridge
{
    public const string CivilianTechProjectId = "quasar-civilian-tech";
    public const string CivilianTechNamespace = "quasar.core.tech";
    public const string CivilianTechGraphId = "civilian-industrialization";
    public const string CivilianTechLayerId = "elev-layer-civilian-industrialization";
    public const string CivilianTechBoardId = "layer-civilian-industrialization";
    public const string TechNodeTypeId = "tech-node";
    public const string RequiresEdgeTypeId = "requires";

    public const string PropTier = "tier";
    public const string PropResearchPoints = "research-points";
    public const string PropIsStarter = "is-starter";
    public const string PropUnlocks = "unlocks";

    /// <summary>
    /// Exports Quasar's existing 14-node, 4-tier TechnologyCatalog faithfully into a canonical
    /// Graph Studio V2 document. Preserves all 14 TechIds, starter flags, research point costs,
    /// summaries, unlock descriptors, prerequisite links, and original V1 board ID.
    /// </summary>
    public static GraphProjectDocument ExportExistingCatalog()
    {
        var starterSet = TechnologyCatalog.StarterTechIds.ToHashSet(StringComparer.Ordinal);

        var propDefs = ImmutableArray.Create(
            new GraphPropertyDefinition(
                PropTier, "Tier", "Visual progression tier from the existing civilian industrialization catalog.",
                GraphEntityTargetKind.Node, GraphPropertyValueType.Integer, Required: true,
                Constraints: new GraphPropertyConstraints(Min: 1, Max: 10)),
            new GraphPropertyDefinition(
                PropResearchPoints, "Research Points Required", "Research points needed to complete this technology.",
                GraphEntityTargetKind.Node, GraphPropertyValueType.Decimal, Unit: "RP", Required: true,
                Constraints: new GraphPropertyConstraints(Min: 0)),
            new GraphPropertyDefinition(
                PropIsStarter, "Starter Technology", "Unlocked automatically at campaign start.",
                GraphEntityTargetKind.Node, GraphPropertyValueType.Boolean, Required: false,
                DefaultValue: GraphStudioCodec.ToJsonElement(false)),
            new GraphPropertyDefinition(
                PropUnlocks, "Unlock Descriptors", "Human-readable capability summaries unlocked by this technology.",
                GraphEntityTargetKind.Node, GraphPropertyValueType.List, Required: false,
                Constraints: new GraphPropertyConstraints(ListItemType: GraphPropertyValueType.Text)));

        var schema = new GraphSchema(
            NodeTypes:
            [
                new GraphNodeType(
                    TechNodeTypeId,
                    "Civilian Technology",
                    "A researchable node in Quasar's civilian industrialization DAG.",
                    new GraphNodeStyle("#38bdf8", "rounded-box", 1.0),
                    PropertyIds: [PropTier, PropResearchPoints, PropIsStarter, PropUnlocks],
                    BehaviorBinding: new GraphBehaviorBinding(
                        GraphBehaviorBindingKind.SupportedCSharp,
                        GraphStudioFormat.BindingCivilianTechnology,
                        "Maps to Quasar.Simulation.TechnologyNode.")),
            ],
            EdgeTypes:
            [
                new GraphEdgeType(
                    RequiresEdgeTypeId,
                    "Requires",
                    "Source technology must be unlocked before researching the target technology.",
                    GraphEdgeDirectionality.Directed,
                    GraphEdgeScope.Both,
                    ParticipatesInProgression: true,
                    AllowCycles: false,
                    BehaviorBinding: new GraphBehaviorBinding(
                        GraphBehaviorBindingKind.SupportedCSharp,
                        GraphStudioFormat.BindingTechPrerequisite,
                        "Enforced by TechnologyCatalog.ArePrerequisitesMet and SeededCampaign.StartTechnologyResearch."),
                    DefaultStyle: new GraphEdgeStyle("#7dd3fc", "solid", 2.0, "arrow"),
                    AllowedSourceNodeTypeIds: [TechNodeTypeId],
                    AllowedTargetNodeTypeIds: [TechNodeTypeId]),
            ],
            PropertyDefinitions: propDefs);

        var nodesBuilder = ImmutableArray.CreateBuilder<GraphNode>();
        var edgesBuilder = ImmutableArray.CreateBuilder<GraphEdge>();
        var nodePresBuilder = ImmutableDictionary.CreateBuilder<string, GraphNodePresentation>(StringComparer.Ordinal);

        var byTier = TechnologyCatalog.Nodes
            .GroupBy(n => n.Tier)
            .OrderBy(g => g.Key)
            .ToArray();

        foreach (var tierGroup in byTier)
        {
            var tierNodes = tierGroup.ToArray();
            var x = (tierGroup.Key - 2.5) * 6.5;
            for (var i = 0; i < tierNodes.Length; i++)
            {
                var tn = tierNodes[i];
                var y = ((tierNodes.Length - 1) * 0.5 - i) * 3.6;

                var meta = ImmutableDictionary.CreateBuilder<string, JsonElement>(StringComparer.Ordinal);
                meta[PropTier] = GraphStudioCodec.ToJsonElement(tn.Tier);
                meta[PropResearchPoints] = GraphStudioCodec.ToJsonElement(tn.ResearchPointsRequired);
                if (starterSet.Contains(tn.TechId))
                    meta[PropIsStarter] = GraphStudioCodec.ToJsonElement(true);
                if (!tn.Unlocks.IsDefaultOrEmpty)
                    meta[PropUnlocks] = GraphStudioCodec.ToJsonElement(tn.Unlocks);

                nodesBuilder.Add(new GraphNode(
                    Id: tn.TechId,
                    HomeBoardId: CivilianTechBoardId,
                    NodeTypeId: TechNodeTypeId,
                    Name: tn.Name,
                    Summary: tn.Summary,
                    Description: tn.Summary,
                    Tags: [$"tier-{tn.Tier}"],
                    Metadata: meta.ToImmutable()));

                nodePresBuilder[tn.TechId] = new GraphNodePresentation(Math.Round(x, 2), Math.Round(y, 2));

                foreach (var prereqId in tn.PrerequisiteTechIds)
                {
                    edgesBuilder.Add(new GraphEdge(
                        Id: $"req:{prereqId}-->{tn.TechId}",
                        SourceNodeId: prereqId,
                        TargetNodeId: tn.TechId,
                        EdgeTypeId: RequiresEdgeTypeId));
                }
            }
        }

        var graph = new GraphDefinition(
            Id: CivilianTechGraphId,
            Name: "Civilian Industrialization V1",
            Description: "Faithful representation of Quasar's 14-node, 4-tier civilian industrialization technology DAG.",
            Tags: ["quasar-v1", "civilian", "technology"],
            Layers:
            [
                new GraphLayer(
                    Id: CivilianTechLayerId,
                    Name: "Civilian Industrialization"),
            ],
            Boards:
            [
                new GraphBoard(
                    Id: CivilianTechBoardId,
                    LayerId: CivilianTechLayerId,
                    Name: "Civilian Industrialization",
                    Description: "Single authoritative layer holding all 14 Economy V1 technologies; tiers are preserved as data and planar column layout.",
                    Tags: ["economy-v1"]),
            ],
            Nodes: nodesBuilder.ToImmutable(),
            Edges: edgesBuilder.ToImmutable());

        var presentation = new GraphPresentation(
            Layers: ImmutableDictionary<string, GraphLayerPresentation>.Empty.Add(
                CivilianTechLayerId,
                new GraphLayerPresentation(StackIndex: 0, StackZ: 0.0, Color: "#1e3a5f", Visible: true, Locked: false)),
            Boards: ImmutableDictionary<string, GraphBoardPresentation>.Empty.Add(
                CivilianTechBoardId,
                new GraphBoardPresentation(
                    OriginX: 0.0,
                    OriginY: 0.0,
                    Width: 28.0,
                    Height: 20.0,
                    Color: "#1e3a5f",
                    Opacity: 0.32,
                    Visible: true,
                    Locked: false)),
            Nodes: nodePresBuilder.ToImmutable(),
            References: ImmutableArray<GraphNodeReference>.Empty,
            EdgeAnchors: ImmutableDictionary<string, GraphEdgeAnchor>.Empty,
            SavedViews:
            [
                new GraphSavedView(
                    Id: "view-default-3d",
                    Name: "Overview 3D",
                    GraphId: CivilianTechGraphId,
                    Mode: "3d",
                    IsolatedLayerId: null,
                    IsolatedBoardId: null,
                    CameraTargetX: 0,
                    CameraTargetY: 0,
                    CameraTargetZ: 0,
                    CameraAlpha: Math.PI / 2,
                    CameraBeta: Math.PI / 3,
                    CameraRadius: 28),
            ]);

        var doc = new GraphProjectDocument(
            Pack: new GraphPackHeader(
                FormatVersion: GraphStudioFormat.CurrentFormatVersion,
                ProjectId: CivilianTechProjectId,
                Name: "Quasar Civilian Technology Catalog",
                Description: "Canonical Graph Studio export of Quasar.Simulation.TechnologyCatalog (14 nodes, 4 tiers).",
                Namespace: CivilianTechNamespace,
                PackVersion: "1.0.0",
                ContentRevision: 1),
            Schema: schema,
            Graphs: [graph],
            Presentation: presentation);

        return GraphStudioCodec.Canonicalize(doc);
    }

    /// <summary>
    /// Validates and compiles a Graph Studio document into a runtime-compatible technology catalog.
    /// Completely independent of layer/board categorization or visual coordinates.
    /// </summary>
    public static TechnologyCatalogCompileResult CompileTechnologyCatalog(GraphProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var report = GraphStudioValidator.Validate(document, forActiveSimulationPublication: true);
        if (report.HasErrors)
            return new TechnologyCatalogCompileResult(false, null, report);

        var techNodeTypeIds = document.Schema.NodeTypes
            .Where(nt => nt.BehaviorBinding?.Kind == GraphBehaviorBindingKind.SupportedCSharp
                && string.Equals(nt.BehaviorBinding.BindingKey, GraphStudioFormat.BindingCivilianTechnology, StringComparison.Ordinal))
            .Select(nt => nt.Id)
            .ToHashSet(StringComparer.Ordinal);

        var prereqEdgeTypeIds = document.Schema.EdgeTypes
            .Where(et => et.BehaviorBinding.Kind == GraphBehaviorBindingKind.SupportedCSharp
                && string.Equals(et.BehaviorBinding.BindingKey, GraphStudioFormat.BindingTechPrerequisite, StringComparison.Ordinal))
            .Select(et => et.Id)
            .ToHashSet(StringComparer.Ordinal);

        var propDefaults = document.Schema.PropertyDefinitions
            .Where(p => p.TargetKind == GraphEntityTargetKind.Node && p.DefaultValue.HasValue)
            .GroupBy(p => p.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().DefaultValue!.Value, StringComparer.Ordinal);

        var issues = report.Issues.ToBuilder();
        var compiledNodes = ImmutableArray.CreateBuilder<TechnologyNode>();
        var starterIds = ImmutableArray.CreateBuilder<string>();

        foreach (var graph in document.Graphs)
        {
            var prereqsByTarget = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var edge in graph.Edges)
            {
                if (!prereqEdgeTypeIds.Contains(edge.EdgeTypeId))
                    continue;
                if (!prereqsByTarget.TryGetValue(edge.TargetNodeId, out var list))
                {
                    list = [];
                    prereqsByTarget[edge.TargetNodeId] = list;
                }
                if (!list.Contains(edge.SourceNodeId, StringComparer.Ordinal))
                    list.Add(edge.SourceNodeId);
            }

            foreach (var node in graph.Nodes.Where(n => techNodeTypeIds.Contains(n.NodeTypeId)))
            {
                var tier = ReadInt(node.Metadata, propDefaults, PropTier, defaultValue: 1);
                var rp = ReadDouble(node.Metadata, propDefaults, PropResearchPoints, defaultValue: 0);
                var isStarter = ReadBool(node.Metadata, propDefaults, PropIsStarter, defaultValue: false);
                var unlocks = ReadStringArray(node.Metadata, propDefaults, PropUnlocks);
                var prereqs = prereqsByTarget.TryGetValue(node.Id, out var prereqList)
                    ? prereqList.OrderBy(id => id, StringComparer.Ordinal).ToImmutableArray()
                    : ImmutableArray<string>.Empty;

                if (isStarter)
                    starterIds.Add(node.Id);

                compiledNodes.Add(new TechnologyNode(
                    TechId: node.Id,
                    Name: node.Name,
                    Tier: tier,
                    ResearchPointsRequired: rp,
                    PrerequisiteTechIds: prereqs,
                    Summary: !string.IsNullOrEmpty(node.Summary) ? node.Summary : node.Description,
                    Unlocks: unlocks));
            }
        }

        if (compiledNodes.Count == 0)
        {
            issues.Add(new GraphValidationIssue(
                GraphValidationSeverity.Error,
                "no-compiled-technologies",
                "Document contains no nodes bound to 'tech.civilian-node'."));
            return new TechnologyCatalogCompileResult(false, null, new GraphValidationReport(issues.ToImmutable()));
        }

        var orderedNodes = compiledNodes
            .OrderBy(n => n.Tier)
            .ThenBy(n => n.TechId, StringComparer.Ordinal)
            .ToImmutableArray();
        var orderedStarters = starterIds
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToImmutableArray();

        var catalog = new CompiledTechnologyCatalog(
            orderedNodes,
            orderedStarters,
            document.Pack.Namespace,
            document.Pack.PackVersion,
            document.Pack.ContentRevision);

        return new TechnologyCatalogCompileResult(true, catalog, new GraphValidationReport(issues.ToImmutable()));
    }

    /// <summary>
    /// Builds the migrated 3-layer propulsion sample project preserving all original board/node/edge/ref IDs
    /// and demonstrating stacked topic planes, shortcut references, cross-board edges, and all 8 property types.
    /// </summary>
    public static GraphProjectDocument CreateMultiLayerSample()
    {
        const string graphId = "sample-layer-cake";
        const string elevMetallurgy = "elev-layer-metallurgy";
        const string elevPropulsion = "elev-layer-propulsion";
        const string elevAutomation = "elev-layer-automation";
        const string boardMetallurgy = "layer-metallurgy";
        const string boardPropulsion = "layer-propulsion";
        const string boardAutomation = "layer-automation";

        var schema = CreateSampleSchema();

        var nodes = ImmutableArray.Create(
            new GraphNode("mat-vacuum-smelting", boardMetallurgy, "concept", "Vacuum Arc Smelting",
                "Refining high-purity refractory alloys in low-gravity vacuum furnaces.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty
                    .Add("domain-code", GraphStudioCodec.ToJsonElement("MAT-01"))
                    .Add("readiness-level", GraphStudioCodec.ToJsonElement(6))
                    .Add("effort-points", GraphStudioCodec.ToJsonElement(80.0))
                    .Add("maturity-band", GraphStudioCodec.ToJsonElement("industrial"))
                    .Add("operating-temp-k", GraphStudioCodec.ToJsonElement(new { min = 1200, max = 2600 }))
                    .Add("key-artifacts", GraphStudioCodec.ToJsonElement(new[] { "Refractory ingot", "Low-void billet" }))),
            new GraphNode("mat-carbon-composites", boardMetallurgy, "capability", "Carbon-Carbon Radiators",
                "High-emissivity structural radiators for megawatt-scale thermal rejection.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty
                    .Add("domain-code", GraphStudioCodec.ToJsonElement("MAT-02"))
                    .Add("readiness-level", GraphStudioCodec.ToJsonElement(5))),
            new GraphNode("mat-superconducting-alloys", boardMetallurgy, "breakthrough", "High-Field Superconducting Coils",
                "Radiation-tolerant superconducting tape supporting high-field magnetic nozzles.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty
                    .Add("domain-code", GraphStudioCodec.ToJsonElement("MAT-03"))
                    .Add("is-keystone", GraphStudioCodec.ToJsonElement(true))
                    .Add("primary-mentor-node", GraphStudioCodec.ToJsonElement("mat-vacuum-smelting"))
                    .Add("operating-temp-k", GraphStudioCodec.ToJsonElement(new { min = 20, max = 95 }))),

            new GraphNode("prop-hall-thrusters", boardPropulsion, "capability", "High-Power Hall Thrusters",
                "Efficient electric propulsion for orbital tugs and slow freighters.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("PRP-01"))),
            new GraphNode("prop-magnetic-nozzles", boardPropulsion, "capability", "Magnetic Confinement Nozzles",
                "Contactless plasma exhaust shaping for high-Isp fusion torches.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("PRP-02"))),
            new GraphNode("prop-torch-drives", boardPropulsion, "breakthrough", "Interplanetary Fusion Torch",
                "Sustained multi-hundred-kN fusion propulsion uniting plasma nozzles and high-temp radiators.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty
                    .Add("domain-code", GraphStudioCodec.ToJsonElement("PRP-03"))
                    .Add("is-keystone", GraphStudioCodec.ToJsonElement(true))),

            new GraphNode("auto-sensor-fusion", boardAutomation, "concept", "Distributed Plasma Telemetry",
                "Real-time closed-loop magnetic field diagnostics across engine coils.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("AUT-01"))),
            new GraphNode("auto-flight-guidance", boardAutomation, "capability", "Autonomous Burn Guidance",
                "Automated finite-burn thrust vectoring and propellant margin management.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("AUT-02"))));

        const string refCoilsOnPropulsion = "ref:mat-superconducting-alloys@layer-propulsion";
        const string refNozzlesOnAutomation = "ref:prop-magnetic-nozzles@layer-automation";

        var edges = ImmutableArray.Create(
            new GraphEdge("edge-mat-1", "mat-vacuum-smelting", "mat-carbon-composites", "requires"),
            new GraphEdge("edge-mat-2", "mat-vacuum-smelting", "mat-superconducting-alloys", "requires"),
            new GraphEdge("edge-prop-1", "prop-hall-thrusters", "prop-magnetic-nozzles", "requires"),
            new GraphEdge("edge-prop-2", "prop-magnetic-nozzles", "prop-torch-drives", "requires"),
            new GraphEdge("edge-cross-1", "mat-superconducting-alloys", "prop-magnetic-nozzles", "requires", "Superconducting coils"),
            new GraphEdge("edge-cross-2", "mat-carbon-composites", "prop-torch-drives", "enables", "Thermal rejection"),
            new GraphEdge("edge-auto-1", "auto-sensor-fusion", "auto-flight-guidance", "requires"),
            new GraphEdge("edge-cross-3", "prop-magnetic-nozzles", "auto-sensor-fusion", "informs", "Field telemetry"),
            new GraphEdge("edge-cross-4", "auto-sensor-fusion", "prop-magnetic-nozzles", "informs", "Stability feedback"),
            new GraphEdge("edge-alt-1", "prop-hall-thrusters", "mat-carbon-composites", "substitutes", "Low-power trade"));

        var graph = new GraphDefinition(
            Id: graphId,
            Name: "Propulsion, Materials & Automation (Sample)",
            Description: "Illustrative multi-layer sample showing stacked topic planes, shortcut references, and typed cross-layer edges.",
            Tags: ["sample", "multilayer"],
            Layers:
            [
                new GraphLayer(elevMetallurgy, "Metallurgy & Materials"),
                new GraphLayer(elevPropulsion, "Propulsion Systems"),
                new GraphLayer(elevAutomation, "Telemetry & Automation"),
            ],
            Boards:
            [
                new GraphBoard(boardMetallurgy, elevMetallurgy, "Metallurgy & Materials", "Refractory alloys, radiators, and superconductors.", ["materials"]),
                new GraphBoard(boardPropulsion, elevPropulsion, "Propulsion Systems", "Electric thrusters, magnetic nozzles, and fusion torches.", ["propulsion"]),
                new GraphBoard(boardAutomation, elevAutomation, "Telemetry & Automation", "Closed-loop plasma diagnostics and autonomous flight guidance.", ["automation"]),
            ],
            Nodes: nodes,
            Edges: edges);

        var presentation = new GraphPresentation(
            Layers: ImmutableDictionary<string, GraphLayerPresentation>.Empty
                .Add(elevMetallurgy, new GraphLayerPresentation(0, 0.0, "#b45309", true, false))
                .Add(elevPropulsion, new GraphLayerPresentation(1, 6.0, "#0369a1", true, false))
                .Add(elevAutomation, new GraphLayerPresentation(2, 12.0, "#047857", true, false)),
            Boards: ImmutableDictionary<string, GraphBoardPresentation>.Empty
                .Add(boardMetallurgy, new GraphBoardPresentation(0.0, 0.0, 22.0, 14.0, "#b45309", 0.28, true, false))
                .Add(boardPropulsion, new GraphBoardPresentation(0.0, 0.0, 22.0, 14.0, "#0369a1", 0.28, true, false))
                .Add(boardAutomation, new GraphBoardPresentation(0.0, 0.0, 22.0, 14.0, "#047857", 0.28, true, false)),
            Nodes: ImmutableDictionary<string, GraphNodePresentation>.Empty
                .Add("mat-vacuum-smelting", new GraphNodePresentation(-6.0, 0.0))
                .Add("mat-carbon-composites", new GraphNodePresentation(2.0, 3.0))
                .Add("mat-superconducting-alloys", new GraphNodePresentation(2.0, -3.0))
                .Add("prop-hall-thrusters", new GraphNodePresentation(-6.0, 2.0))
                .Add("prop-magnetic-nozzles", new GraphNodePresentation(1.0, 0.0))
                .Add("prop-torch-drives", new GraphNodePresentation(7.0, 1.0))
                .Add("auto-sensor-fusion", new GraphNodePresentation(-2.0, 0.0))
                .Add("auto-flight-guidance", new GraphNodePresentation(5.0, 0.0)),
            References:
            [
                new GraphNodeReference(refCoilsOnPropulsion, graphId, "mat-superconducting-alloys", boardPropulsion, -5.0, -3.5),
                new GraphNodeReference(refNozzlesOnAutomation, graphId, "prop-magnetic-nozzles", boardAutomation, -7.0, 0.0),
            ],
            EdgeAnchors: ImmutableDictionary<string, GraphEdgeAnchor>.Empty
                .Add("edge-cross-1", new GraphEdgeAnchor(SourceReferenceId: refCoilsOnPropulsion))
                .Add("edge-cross-3", new GraphEdgeAnchor(SourceReferenceId: refNozzlesOnAutomation)),
            SavedViews:
            [
                new GraphSavedView("view-stack", "Full 3D Stack", graphId, "3d", null, null, 0, 0, 6, Math.PI / 2, Math.PI / 3, 24),
                new GraphSavedView("view-propulsion-2d", "Propulsion 2D", graphId, "2d", null, boardPropulsion, 0, 0, 6, Math.PI / 2, 0.01, 20),
            ]);

        var doc = new GraphProjectDocument(
            Pack: new GraphPackHeader(
                FormatVersion: GraphStudioFormat.CurrentFormatVersion,
                ProjectId: "sample-multilayer-propulsion",
                Name: "Multi-Layer Propulsion Sample",
                Description: "Clearly marked sample project demonstrating stacked topic layers, shortcut references, and typed cross-layer relationships.",
                Namespace: "quasar.samples.multilayer",
                PackVersion: "1.0.0",
                ContentRevision: 1),
            Schema: schema,
            Graphs: [graph],
            Presentation: presentation);

        return GraphStudioCodec.Canonicalize(doc);
    }

    /// <summary>
    /// Builds the Issue #161 multi-board layer-cake demo fixture:
    /// - Layer 1 (Foundations, Z=0): 3 non-overlapping boards (one beside another and one behind it)
    /// - Layer 2 (Operations, Z=8): 2 non-overlapping boards side-by-side
    /// Demonstrates branching local paths, same-elevation cross-board prerequisites, cross-elevation
    /// prerequisites, shortcut references with edge anchors, cross-board-only scope, and allowed
    /// informational cycles.
    /// </summary>
    public static GraphProjectDocument CreateMultiBoardSample()
    {
        const string graphId = "multiboard-layer-cake";
        const string layerFoundations = "layer-foundations";
        const string layerOperations = "layer-operations";
        const string boardMaterials = "board-materials";
        const string boardFabrication = "board-fabrication";
        const string boardCryogenics = "board-cryogenics";
        const string boardPropulsion = "board-propulsion";
        const string boardAutonomy = "board-autonomy";

        var schema = CreateSampleSchema();

        var nodes = ImmutableArray.Create(
            // Layer 1, Board A: Materials & Metallurgy (branching local path)
            new GraphNode("mb-vacuum-smelting", boardMaterials, "concept", "Vacuum Arc Smelting",
                "High-purity refractory alloy smelting in low-gravity vacuum furnaces.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("MAT-01"))),
            new GraphNode("mb-carbon-radiators", boardMaterials, "capability", "Carbon-Carbon Radiators",
                "High-emissivity structural radiators for megawatt-scale thermal rejection.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("MAT-02"))),
            new GraphNode("mb-superconductors", boardMaterials, "breakthrough", "High-Field Superconductors",
                "Radiation-tolerant superconducting coils enabling magnetic confinement.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty
                    .Add("domain-code", GraphStudioCodec.ToJsonElement("MAT-03"))
                    .Add("is-keystone", GraphStudioCodec.ToJsonElement(true))),

            // Layer 1, Board B (beside Board A): Orbital Fabrication
            new GraphNode("mb-zero-g-milling", boardFabrication, "concept", "Zero-G Precision Milling",
                "Automated subtractive and additive structural fabrication in orbit.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("FAB-01"))),
            new GraphNode("mb-modular-hulls", boardFabrication, "capability", "Modular Truss Hulls",
                "Thermal-integrated modular spacecraft frames assembled from orbital stock.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("FAB-02"))),

            // Layer 1, Board C (behind Board A): Cryogenics & Power
            new GraphNode("mb-cryo-coolers", boardCryogenics, "concept", "Closed-Cycle Cryocoolers",
                "Continuous sub-50 K thermal loops for coil and propellant conditioning.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("CRY-01"))),
            new GraphNode("mb-fusion-reactors", boardCryogenics, "breakthrough", "Compact Aneuteronic Cores",
                "High power-density magnetic fusion cores for deep-space drives.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty
                    .Add("domain-code", GraphStudioCodec.ToJsonElement("CRY-02"))
                    .Add("is-keystone", GraphStudioCodec.ToJsonElement(true))),

            // Layer 2, Board D: Torch Propulsion
            new GraphNode("mb-hall-thrusters", boardPropulsion, "capability", "High-Power Hall Thrusters",
                "High-Isp electric propulsion for cislunar logistics.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("PRP-01"))),
            new GraphNode("mb-mag-nozzles", boardPropulsion, "capability", "Magnetic Confinement Nozzles",
                "Contactless plasma exhaust shaping for fusion torch drives.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("PRP-02"))),
            new GraphNode("mb-fusion-torch", boardPropulsion, "breakthrough", "Interplanetary Fusion Torch",
                "Sustained multi-hundred-kN fusion propulsion integrating hull, core, and nozzle.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty
                    .Add("domain-code", GraphStudioCodec.ToJsonElement("PRP-03"))
                    .Add("is-keystone", GraphStudioCodec.ToJsonElement(true))),

            // Layer 2, Board E (beside Board D): Telemetry & Flight Autonomy
            new GraphNode("mb-plasma-telemetry", boardAutonomy, "concept", "Distributed Plasma Telemetry",
                "Closed-loop magnetic field and thermal diagnostics across drive coils.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("AUT-01"))),
            new GraphNode("mb-auto-guidance", boardAutonomy, "capability", "Autonomous Burn Guidance",
                "Automated finite-burn thrust vectoring and propellant margin control.",
                Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("AUT-02"))));

        const string refSuperconductorsOnProp = "ref:mb-superconductors@board-propulsion";
        const string refNozzlesOnAutonomy = "ref:mb-mag-nozzles@board-autonomy";

        var edges = ImmutableArray.Create(
            // Intra-board branching local path on board-materials
            new GraphEdge("mb-edge-local-1", "mb-vacuum-smelting", "mb-carbon-radiators", "requires"),
            new GraphEdge("mb-edge-local-2", "mb-vacuum-smelting", "mb-superconductors", "requires"),
            // Intra-board local paths on other boards
            new GraphEdge("mb-edge-local-3", "mb-zero-g-milling", "mb-modular-hulls", "requires"),
            new GraphEdge("mb-edge-local-4", "mb-cryo-coolers", "mb-fusion-reactors", "requires"),
            new GraphEdge("mb-edge-local-5", "mb-hall-thrusters", "mb-mag-nozzles", "requires"),
            new GraphEdge("mb-edge-local-6", "mb-mag-nozzles", "mb-fusion-torch", "requires"),
            new GraphEdge("mb-edge-local-7", "mb-plasma-telemetry", "mb-auto-guidance", "requires"),
            // Same-elevation cross-board prerequisites & cross-board-only edge on Layer 1
            new GraphEdge("mb-edge-sib-1", "mb-carbon-radiators", "mb-modular-hulls", "requires", "Radiator trusses"),
            new GraphEdge("mb-edge-sib-2", "mb-superconductors", "mb-fusion-reactors", "requires", "Confinement coils"),
            new GraphEdge("mb-edge-sib-3", "mb-vacuum-smelting", "mb-zero-g-milling", "enables", "Refractory feedstock"),
            // Cross-elevation prerequisites (Layer 1 -> Layer 2), including shortcut-anchored edge
            new GraphEdge("mb-edge-elev-1", "mb-superconductors", "mb-mag-nozzles", "requires", "Nozzle magnets"),
            new GraphEdge("mb-edge-elev-2", "mb-fusion-reactors", "mb-fusion-torch", "requires", "Core power"),
            new GraphEdge("mb-edge-elev-3", "mb-modular-hulls", "mb-fusion-torch", "requires", "Drive frame"),
            // Same-elevation cross-board allowed informational reciprocal cycle on Layer 2
            new GraphEdge("mb-edge-info-1", "mb-mag-nozzles", "mb-plasma-telemetry", "informs", "Coil diagnostics"),
            new GraphEdge("mb-edge-info-2", "mb-plasma-telemetry", "mb-mag-nozzles", "informs", "Stability tuning"));

        var graph = new GraphDefinition(
            Id: graphId,
            Name: "Multi-Board Layer Cake (Demo)",
            Description: "Two elevation layers with five coplanar non-overlapping boards demonstrating local, sibling-board, and cross-elevation relationships.",
            Tags: ["demo", "multiboard", "layer-cake"],
            Layers:
            [
                new GraphLayer(layerFoundations, "Foundations & Industry", "Three coplanar foundational boards arranged side-by-side and front-to-back.", ["foundations"]),
                new GraphLayer(layerOperations, "Propulsion & Autonomy", "Two coplanar operational systems boards elevated above Foundations.", ["operations"]),
            ],
            Boards:
            [
                new GraphBoard(boardMaterials, layerFoundations, "Materials & Metallurgy", "Refractory alloys, radiators, and superconductors.", ["materials"]),
                new GraphBoard(boardFabrication, layerFoundations, "Orbital Fabrication", "Zero-G milling and modular spacecraft frames.", ["fabrication"]),
                new GraphBoard(boardCryogenics, layerFoundations, "Cryogenics & Power", "Closed-cycle cryocoolers and compact fusion cores.", ["power"]),
                new GraphBoard(boardPropulsion, layerOperations, "Torch Propulsion", "Electric thrusters, magnetic nozzles, and fusion torches.", ["propulsion"]),
                new GraphBoard(boardAutonomy, layerOperations, "Telemetry & Autonomy", "Plasma telemetry and autonomous burn guidance.", ["autonomy"]),
            ],
            Nodes: nodes,
            Edges: edges);

        var presentation = new GraphPresentation(
            Layers: ImmutableDictionary<string, GraphLayerPresentation>.Empty
                .Add(layerFoundations, new GraphLayerPresentation(0, 0.0, "#b45309", true, false))
                .Add(layerOperations, new GraphLayerPresentation(1, 8.0, "#0369a1", true, false)),
            Boards: ImmutableDictionary<string, GraphBoardPresentation>.Empty
                .Add(boardMaterials, new GraphBoardPresentation(-14.0, 0.0, 22.0, 14.0, "#b45309", 0.28, true, false))
                .Add(boardFabrication, new GraphBoardPresentation(14.0, 0.0, 22.0, 14.0, "#0f766e", 0.28, true, false))
                .Add(boardCryogenics, new GraphBoardPresentation(-14.0, 18.0, 22.0, 14.0, "#6d28d9", 0.28, true, false))
                .Add(boardPropulsion, new GraphBoardPresentation(-14.0, 0.0, 22.0, 14.0, "#0369a1", 0.28, true, false))
                .Add(boardAutonomy, new GraphBoardPresentation(14.0, 0.0, 22.0, 14.0, "#047857", 0.28, true, false)),
            Nodes: ImmutableDictionary<string, GraphNodePresentation>.Empty
                .Add("mb-vacuum-smelting", new GraphNodePresentation(-6.0, 0.0))
                .Add("mb-carbon-radiators", new GraphNodePresentation(3.0, 3.0))
                .Add("mb-superconductors", new GraphNodePresentation(3.0, -3.0))
                .Add("mb-zero-g-milling", new GraphNodePresentation(-4.5, 0.0))
                .Add("mb-modular-hulls", new GraphNodePresentation(4.5, 1.5))
                .Add("mb-cryo-coolers", new GraphNodePresentation(-4.5, 0.0))
                .Add("mb-fusion-reactors", new GraphNodePresentation(4.5, 0.0))
                .Add("mb-hall-thrusters", new GraphNodePresentation(-6.5, 2.5))
                .Add("mb-mag-nozzles", new GraphNodePresentation(0.5, 0.0))
                .Add("mb-fusion-torch", new GraphNodePresentation(7.0, 0.5))
                .Add("mb-plasma-telemetry", new GraphNodePresentation(-4.0, 0.0))
                .Add("mb-auto-guidance", new GraphNodePresentation(5.0, 0.0)),
            References:
            [
                new GraphNodeReference(refSuperconductorsOnProp, graphId, "mb-superconductors", boardPropulsion, -5.5, -3.5),
                new GraphNodeReference(refNozzlesOnAutonomy, graphId, "mb-mag-nozzles", boardAutonomy, -7.5, -3.0),
            ],
            EdgeAnchors: ImmutableDictionary<string, GraphEdgeAnchor>.Empty
                .Add("mb-edge-elev-1", new GraphEdgeAnchor(SourceReferenceId: refSuperconductorsOnProp))
                .Add("mb-edge-info-1", new GraphEdgeAnchor(SourceReferenceId: refNozzlesOnAutonomy)),
            SavedViews:
            [
                new GraphSavedView("view-mb-3d", "Overview 3D", graphId, "3d", null, null, 0, 5, 4, Math.PI / 2, Math.PI / 3, 46),
                new GraphSavedView("view-mb-foundations-2d", "Foundations Layer 2D", graphId, "2d", layerFoundations, null, 0, 9, 0, Math.PI / 2, 0.002, 42),
                new GraphSavedView("view-mb-propulsion-2d", "Torch Propulsion Board 2D", graphId, "2d", null, boardPropulsion, -14, 0, 8, Math.PI / 2, 0.002, 22),
            ]);

        var doc = new GraphProjectDocument(
            Pack: new GraphPackHeader(
                FormatVersion: GraphStudioFormat.CurrentFormatVersion,
                ProjectId: "sample-multiboard-layer-cake",
                Name: "Multi-Board Layer Cake Demo",
                Description: "Two-layer, five-board demo showcasing coplanar sibling boards, three-level categorization, and cross-board/cross-layer links.",
                Namespace: "quasar.samples.multiboard",
                PackVersion: "1.0.0",
                ContentRevision: 1),
            Schema: schema,
            Graphs: [graph],
            Presentation: presentation);

        return GraphStudioCodec.Canonicalize(doc);
    }

    /// <summary>Creates a blank Graph Studio V2 project with either an empty schema or a small editable starter schema.</summary>
    public static GraphProjectDocument CreateBlankProject(
        string projectId,
        string name,
        string @namespace,
        bool includeStarterSchema = false)
    {
        var schema = includeStarterSchema
            ? new GraphSchema(
                NodeTypes:
                [
                    new GraphNodeType("node-default", "Node", "General editable node type.", new GraphNodeStyle("#38bdf8", "rounded-box", 1.0)),
                ],
                EdgeTypes:
                [
                    new GraphEdgeType("requires", "Requires", "Directed progression dependency.", GraphEdgeDirectionality.Directed, GraphEdgeScope.Both,
                        ParticipatesInProgression: true, AllowCycles: false,
                        BehaviorBinding: new GraphBehaviorBinding(GraphBehaviorBindingKind.Informational),
                        DefaultStyle: new GraphEdgeStyle("#7dd3fc", "solid", 2.0, "arrow")),
                    new GraphEdgeType("informs", "Informs", "Informational cross-link (cycles allowed).", GraphEdgeDirectionality.Directed, GraphEdgeScope.Both,
                        ParticipatesInProgression: false, AllowCycles: true,
                        BehaviorBinding: new GraphBehaviorBinding(GraphBehaviorBindingKind.Informational),
                        DefaultStyle: new GraphEdgeStyle("#a78bfa", "dotted", 1.6, "open")),
                ],
                PropertyDefinitions: ImmutableArray<GraphPropertyDefinition>.Empty)
            : new GraphSchema(
                ImmutableArray<GraphNodeType>.Empty,
                ImmutableArray<GraphEdgeType>.Empty,
                ImmutableArray<GraphPropertyDefinition>.Empty);

        const string defaultGraphId = "graph-main";
        var doc = new GraphProjectDocument(
            Pack: new GraphPackHeader(
                FormatVersion: GraphStudioFormat.CurrentFormatVersion,
                ProjectId: projectId,
                Name: name,
                Description: "",
                Namespace: @namespace,
                PackVersion: "0.1.0",
                ContentRevision: 1),
            Schema: schema,
            Graphs: [new GraphDefinition(defaultGraphId, "Main Graph")],
            Presentation: new GraphPresentation(
                Layers: ImmutableDictionary<string, GraphLayerPresentation>.Empty,
                Boards: ImmutableDictionary<string, GraphBoardPresentation>.Empty,
                Nodes: ImmutableDictionary<string, GraphNodePresentation>.Empty,
                References: ImmutableArray<GraphNodeReference>.Empty,
                EdgeAnchors: ImmutableDictionary<string, GraphEdgeAnchor>.Empty,
                SavedViews: ImmutableArray<GraphSavedView>.Empty));

        return GraphStudioCodec.Canonicalize(doc);
    }

    private static GraphSchema CreateSampleSchema()
    {
        var propDefs = ImmutableArray.Create(
            new GraphPropertyDefinition("domain-code", "Domain Code", "Short alphanumeric code.", GraphEntityTargetKind.Node, GraphPropertyValueType.Text,
                Constraints: new GraphPropertyConstraints(MinLength: 2, MaxLength: 16, Pattern: "^[A-Z0-9-]+$")),
            new GraphPropertyDefinition("readiness-level", "TRL", "Technology Readiness Level (1-9).", GraphEntityTargetKind.Node, GraphPropertyValueType.Integer,
                DefaultValue: GraphStudioCodec.ToJsonElement(3), Constraints: new GraphPropertyConstraints(Min: 1, Max: 9)),
            new GraphPropertyDefinition("effort-points", "Effort", "Estimated development effort.", GraphEntityTargetKind.Node, GraphPropertyValueType.Decimal,
                Unit: "RP", DefaultValue: GraphStudioCodec.ToJsonElement(100.0), Constraints: new GraphPropertyConstraints(Min: 0)),
            new GraphPropertyDefinition("is-keystone", "Keystone", "Marks a pivotal cross-layer breakthrough.", GraphEntityTargetKind.Node, GraphPropertyValueType.Boolean,
                DefaultValue: GraphStudioCodec.ToJsonElement(false)),
            new GraphPropertyDefinition("maturity-band", "Maturity Band", "Qualitative maturity classification.", GraphEntityTargetKind.Node, GraphPropertyValueType.Enum,
                DefaultValue: GraphStudioCodec.ToJsonElement("experimental"),
                Constraints: new GraphPropertyConstraints(AllowedValues: ["theoretical", "experimental", "industrial", "mature"])),
            new GraphPropertyDefinition("primary-mentor-node", "Anchor Concept", "Optional canonical node reference for editorial cross-linking.", GraphEntityTargetKind.Node, GraphPropertyValueType.Reference),
            new GraphPropertyDefinition("operating-temp-k", "Operating Temp Window", "Min/max operating temperature in kelvin.", GraphEntityTargetKind.Node, GraphPropertyValueType.Range,
                Unit: "K", Constraints: new GraphPropertyConstraints(Min: 0, Max: 100000)),
            new GraphPropertyDefinition("key-artifacts", "Key Artifacts", "Notable outputs enabled by this node.", GraphEntityTargetKind.Node, GraphPropertyValueType.List,
                Constraints: new GraphPropertyConstraints(ListItemType: GraphPropertyValueType.Text)));

        var allNodePropIds = propDefs.Select(p => p.Id).ToImmutableArray();

        return new GraphSchema(
            NodeTypes:
            [
                new GraphNodeType("concept", "Concept", "Foundational scientific or tactical idea.", new GraphNodeStyle("#60a5fa", "sphere", 0.9), allNodePropIds),
                new GraphNodeType("capability", "Capability", "Practical engineered capability or doctrine.", new GraphNodeStyle("#34d399", "rounded-box", 1.05), allNodePropIds),
                new GraphNodeType("breakthrough", "Breakthrough", "High-leverage milestone enabling new branches.", new GraphNodeStyle("#f59e0b", "octahedron", 1.2), allNodePropIds),
            ],
            EdgeTypes:
            [
                new GraphEdgeType("requires", "Requires", "Hard prerequisite progression edge.", GraphEdgeDirectionality.Directed, GraphEdgeScope.Both,
                    ParticipatesInProgression: true, AllowCycles: false,
                    BehaviorBinding: new GraphBehaviorBinding(GraphBehaviorBindingKind.SupportedCSharp, GraphStudioFormat.BindingTechPrerequisite),
                    DefaultStyle: new GraphEdgeStyle("#7dd3fc", "solid", 2.2, "arrow")),
                new GraphEdgeType("enables", "Enables", "Cross-layer capability unlock hint.", GraphEdgeDirectionality.Directed, GraphEdgeScope.CrossBoardOnly,
                    ParticipatesInProgression: true, AllowCycles: false,
                    BehaviorBinding: new GraphBehaviorBinding(GraphBehaviorBindingKind.Informational),
                    DefaultStyle: new GraphEdgeStyle("#fbbf24", "dashed", 2.0, "arrow")),
                new GraphEdgeType("informs", "Informs", "Informational cross-pollination (cycles permitted).", GraphEdgeDirectionality.Reciprocal, GraphEdgeScope.Both,
                    ParticipatesInProgression: false, AllowCycles: true,
                    BehaviorBinding: new GraphBehaviorBinding(GraphBehaviorBindingKind.Informational),
                    DefaultStyle: new GraphEdgeStyle("#a78bfa", "dotted", 1.6, "open")),
                new GraphEdgeType("substitutes", "Substitutes", "Alternative approach with undirected equivalence.", GraphEdgeDirectionality.Undirected, GraphEdgeScope.Both,
                    ParticipatesInProgression: false, AllowCycles: true,
                    BehaviorBinding: new GraphBehaviorBinding(GraphBehaviorBindingKind.Informational),
                    DefaultStyle: new GraphEdgeStyle("#94a3b8", "dashed", 1.4, "none")),
            ],
            PropertyDefinitions: propDefs);
    }

    private static bool TryResolveMetadataValue(
        ImmutableDictionary<string, JsonElement>? metadata,
        Dictionary<string, JsonElement> propDefaults,
        string key,
        out JsonElement element)
    {
        if (metadata is not null && metadata.TryGetValue(key, out element)
            && element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            return true;
        }
        if (propDefaults.TryGetValue(key, out element)
            && element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            return true;
        }
        element = default;
        return false;
    }

    private static int ReadInt(
        ImmutableDictionary<string, JsonElement>? metadata,
        Dictionary<string, JsonElement> propDefaults,
        string key,
        int defaultValue) =>
        TryResolveMetadataValue(metadata, propDefaults, key, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var val)
            ? val
            : defaultValue;

    private static double ReadDouble(
        ImmutableDictionary<string, JsonElement>? metadata,
        Dictionary<string, JsonElement> propDefaults,
        string key,
        double defaultValue) =>
        TryResolveMetadataValue(metadata, propDefaults, key, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var val)
            ? val
            : defaultValue;

    private static bool ReadBool(
        ImmutableDictionary<string, JsonElement>? metadata,
        Dictionary<string, JsonElement> propDefaults,
        string key,
        bool defaultValue) =>
        TryResolveMetadataValue(metadata, propDefaults, key, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? el.GetBoolean()
            : defaultValue;

    private static ImmutableArray<string> ReadStringArray(
        ImmutableDictionary<string, JsonElement>? metadata,
        Dictionary<string, JsonElement> propDefaults,
        string key)
    {
        if (!TryResolveMetadataValue(metadata, propDefaults, key, out var el) || el.ValueKind != JsonValueKind.Array)
            return ImmutableArray<string>.Empty;

        var builder = ImmutableArray.CreateBuilder<string>();
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is string s)
                builder.Add(s);
        }
        return builder.ToImmutable();
    }
}
