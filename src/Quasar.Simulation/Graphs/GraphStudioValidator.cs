using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Quasar.Simulation.Graphs;

/// <summary>
/// Authoritative C# validator and safe-change impact analyzer for Graph Studio V1 documents.
/// Separates blocking errors from authoring warnings and enforces progression DAG acyclicity across
/// canonical nodes, cross-layer edges, and reference-mediated paths.
/// </summary>
public static class GraphStudioValidator
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    public static GraphValidationReport Validate(
        GraphProjectDocument document,
        bool forActiveSimulationPublication = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        var issues = ImmutableArray.CreateBuilder<GraphValidationIssue>();

        ValidatePackHeader(document.Pack, issues, out var tombstones);
        ValidateSchema(document.Schema, tombstones, issues,
            out var nodeTypes, out var edgeTypes, out var propDefs,
            out var nodeTypeProps, out var edgeTypeProps);

        var usedNodeTypes = new HashSet<string>(StringComparer.Ordinal);
        var usedEdgeTypes = new HashSet<string>(StringComparer.Ordinal);

        // Validate project-level metadata
        ValidateMetadata(
            document.Pack.Metadata,
            GraphEntityTargetKind.Project,
            attachedPropertyIds: default,
            propDefs,
            graphNodes: null,
            graphId: null,
            entityId: document.Pack.ProjectId,
            issues);

        var graphIds = new HashSet<string>(StringComparer.Ordinal);
        var graphMap = new Dictionary<string, GraphDefinition>(StringComparer.Ordinal);
        var allNodeMapsByGraph = new Dictionary<string, Dictionary<string, GraphNode>>(StringComparer.Ordinal);
        var allLayerMapsByGraph = new Dictionary<string, Dictionary<string, GraphLayer>>(StringComparer.Ordinal);
        var allEdgeMapsByGraph = new Dictionary<string, Dictionary<string, GraphEdge>>(StringComparer.Ordinal);

        foreach (var graph in SafeArray(document.Graphs))
        {
            if (string.IsNullOrWhiteSpace(graph.Id))
            {
                issues.Add(Error("missing-graph-id", "Graph is missing a stable ID."));
                continue;
            }
            if (!graphIds.Add(graph.Id))
            {
                issues.Add(Error("duplicate-graph-id", $"Duplicate graph ID '{graph.Id}'.", graph.Id, graph.Id));
                continue;
            }
            CheckTombstone(graph.Id, "graph", tombstones, issues, graph.Id);
            if (string.IsNullOrWhiteSpace(graph.Name))
                issues.Add(Error("missing-graph-name", $"Graph '{graph.Id}' must have a name.", graph.Id, graph.Id));

            graphMap[graph.Id] = graph;

            var layerMap = new Dictionary<string, GraphLayer>(StringComparer.Ordinal);
            foreach (var layer in SafeArray(graph.Layers))
            {
                if (string.IsNullOrWhiteSpace(layer.Id))
                {
                    issues.Add(Error("missing-layer-id", $"Graph '{graph.Id}' contains a layer without an ID.", graph.Id));
                    continue;
                }
                if (!layerMap.TryAdd(layer.Id, layer))
                {
                    issues.Add(Error("duplicate-layer-id", $"Duplicate layer ID '{layer.Id}' in graph '{graph.Id}'.", graph.Id, layer.Id));
                    continue;
                }
                CheckTombstone(layer.Id, "layer", tombstones, issues, graph.Id);
                if (string.IsNullOrWhiteSpace(layer.Name))
                    issues.Add(Error("missing-layer-name", $"Layer '{layer.Id}' must have a name.", graph.Id, layer.Id));
            }
            allLayerMapsByGraph[graph.Id] = layerMap;

            var nodeMap = new Dictionary<string, GraphNode>(StringComparer.Ordinal);
            var nodesPerLayer = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var node in SafeArray(graph.Nodes))
            {
                if (string.IsNullOrWhiteSpace(node.Id))
                {
                    issues.Add(Error("missing-node-id", $"Graph '{graph.Id}' contains a node without an ID.", graph.Id));
                    continue;
                }
                if (!nodeMap.TryAdd(node.Id, node))
                {
                    issues.Add(Error("duplicate-node-id", $"Duplicate node ID '{node.Id}' in graph '{graph.Id}'.", graph.Id, node.Id));
                    continue;
                }
                CheckTombstone(node.Id, "node", tombstones, issues, graph.Id);
                if (string.IsNullOrWhiteSpace(node.Name))
                    issues.Add(Error("missing-node-name", $"Node '{node.Id}' must have a name.", graph.Id, node.Id));

                if (string.IsNullOrWhiteSpace(node.HomeLayerId) || !layerMap.ContainsKey(node.HomeLayerId))
                {
                    issues.Add(Error("dangling-home-layer",
                        $"Node '{node.Id}' references missing home layer '{node.HomeLayerId}'.",
                        graph.Id, node.Id));
                }
                else
                {
                    nodesPerLayer[node.HomeLayerId] = nodesPerLayer.GetValueOrDefault(node.HomeLayerId) + 1;
                }

                if (string.IsNullOrWhiteSpace(node.NodeTypeId) || !nodeTypes.TryGetValue(node.NodeTypeId, out var nt))
                {
                    issues.Add(Error("dangling-node-type",
                        $"Node '{node.Id}' references unknown node type '{node.NodeTypeId}'.",
                        graph.Id, node.Id));
                }
                else
                {
                    usedNodeTypes.Add(nt.Id);
                    if (nt.BehaviorBinding?.Kind == GraphBehaviorBindingKind.FutureUnimplemented)
                    {
                        if (forActiveSimulationPublication)
                        {
                            issues.Add(Error("future-binding-blocked",
                                $"Node '{node.Id}' uses node type '{nt.Id}' with unimplemented future behavior binding '{nt.BehaviorBinding.BindingKey ?? "(unnamed)"}', which cannot be activated in simulation.",
                                graph.Id, node.Id));
                        }
                        else
                        {
                            issues.Add(Warning("future-binding-review",
                                $"Node '{node.Id}' uses node type '{nt.Id}' with future behavior binding '{nt.BehaviorBinding.BindingKey ?? "(unnamed)"}' (requires developer review before simulation activation).",
                                graph.Id, node.Id));
                        }
                    }
                }
            }
            allNodeMapsByGraph[graph.Id] = nodeMap;

            // Validate graph, layer, and node metadata once nodeMap is complete so reference properties resolve cleanly.
            ValidateMetadata(graph.Metadata, GraphEntityTargetKind.Graph, default, propDefs, nodeMap, graph.Id, graph.Id, issues);

            foreach (var layer in layerMap.Values)
            {
                ValidateMetadata(layer.Metadata, GraphEntityTargetKind.Layer, default, propDefs, nodeMap, graph.Id, layer.Id, issues);
                if (nodesPerLayer.GetValueOrDefault(layer.Id) == 0)
                    issues.Add(Warning("empty-layer", $"Layer '{layer.Name}' ({layer.Id}) has no canonical nodes.", graph.Id, layer.Id));
            }

            foreach (var node in nodeMap.Values)
            {
                var attached = nodeTypeProps.TryGetValue(node.NodeTypeId, out var p) ? p : ImmutableArray<string>.Empty;
                ValidateMetadata(node.Metadata, GraphEntityTargetKind.Node, attached, propDefs, nodeMap, graph.Id, node.Id, issues);
            }

            // Validate edges
            var edgeMap = new Dictionary<string, GraphEdge>(StringComparer.Ordinal);
            var connectedNodes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var edge in SafeArray(graph.Edges))
            {
                if (string.IsNullOrWhiteSpace(edge.Id))
                {
                    issues.Add(Error("missing-edge-id", $"Graph '{graph.Id}' contains an edge without an ID.", graph.Id));
                    continue;
                }
                if (!edgeMap.TryAdd(edge.Id, edge))
                {
                    issues.Add(Error("duplicate-edge-id", $"Duplicate edge ID '{edge.Id}' in graph '{graph.Id}'.", graph.Id, edge.Id));
                    continue;
                }
                CheckTombstone(edge.Id, "edge", tombstones, issues, graph.Id);

                GraphNode? sourceNode = null;
                GraphNode? targetNode = null;
                var hasSource = !string.IsNullOrWhiteSpace(edge.SourceNodeId) && nodeMap.TryGetValue(edge.SourceNodeId, out sourceNode);
                var hasTarget = !string.IsNullOrWhiteSpace(edge.TargetNodeId) && nodeMap.TryGetValue(edge.TargetNodeId, out targetNode);

                if (!hasSource)
                {
                    issues.Add(Error("dangling-edge-source",
                        $"Edge '{edge.Id}' references missing canonical source node '{edge.SourceNodeId}'.",
                        graph.Id, edge.Id));
                }
                if (!hasTarget)
                {
                    issues.Add(Error("dangling-edge-target",
                        $"Edge '{edge.Id}' references missing canonical target node '{edge.TargetNodeId}'.",
                        graph.Id, edge.Id));
                }

                if (hasSource) connectedNodes.Add(edge.SourceNodeId);
                if (hasTarget) connectedNodes.Add(edge.TargetNodeId);

                if (string.IsNullOrWhiteSpace(edge.EdgeTypeId) || !edgeTypes.TryGetValue(edge.EdgeTypeId, out var et))
                {
                    issues.Add(Error("dangling-edge-type",
                        $"Edge '{edge.Id}' references unknown edge type '{edge.EdgeTypeId}'.",
                        graph.Id, edge.Id));
                    continue;
                }

                usedEdgeTypes.Add(et.Id);

                if (et.BehaviorBinding.Kind == GraphBehaviorBindingKind.FutureUnimplemented)
                {
                    if (forActiveSimulationPublication)
                    {
                        issues.Add(Error("future-binding-blocked",
                            $"Edge '{edge.Id}' uses edge type '{et.Id}' with unimplemented future behavior binding '{et.BehaviorBinding.BindingKey ?? "(unnamed)"}', which cannot be activated in simulation.",
                            graph.Id, edge.Id));
                    }
                    else
                    {
                        issues.Add(Warning("future-binding-review",
                            $"Edge '{edge.Id}' uses edge type '{et.Id}' with future behavior binding '{et.BehaviorBinding.BindingKey ?? "(unnamed)"}' (requires developer review before simulation activation).",
                            graph.Id, edge.Id));
                    }
                }

                if (hasSource && hasTarget)
                {
                    if (string.Equals(sourceNode!.Id, targetNode!.Id, StringComparison.Ordinal)
                        && (et.ParticipatesInProgression || !et.AllowCycles))
                    {
                        issues.Add(Error("invalid-self-loop",
                            $"Edge '{edge.Id}' forms a disallowed self-loop on node '{sourceNode.Id}'.",
                            graph.Id, edge.Id));
                    }

                    var isCrossLayer = !string.Equals(sourceNode.HomeLayerId, targetNode.HomeLayerId, StringComparison.Ordinal);
                    if (et.Scope == GraphEdgeScope.LocalOnly && isCrossLayer)
                    {
                        issues.Add(Error("edge-scope-violation",
                            $"Edge '{edge.Id}' ({et.Name}) is local-only but connects nodes on different home layers ('{sourceNode.HomeLayerId}' -> '{targetNode.HomeLayerId}').",
                            graph.Id, edge.Id));
                    }
                    else if (et.Scope == GraphEdgeScope.CrossLayerOnly && !isCrossLayer)
                    {
                        issues.Add(Error("edge-scope-violation",
                            $"Edge '{edge.Id}' ({et.Name}) is cross-layer-only but both endpoints belong to layer '{sourceNode.HomeLayerId}'.",
                            graph.Id, edge.Id));
                    }

                    ValidateEdgeEndpointTypes(edge, et, sourceNode, targetNode, graph.Id, issues);
                }

                var attached = edgeTypeProps.TryGetValue(et.Id, out var ep) ? ep : ImmutableArray<string>.Empty;
                ValidateMetadata(edge.Metadata, GraphEntityTargetKind.Edge, attached, propDefs, nodeMap, graph.Id, edge.Id, issues);
            }
            allEdgeMapsByGraph[graph.Id] = edgeMap;

            // Warn on orphan nodes when a graph has multiple nodes.
            if (nodeMap.Count > 1)
            {
                foreach (var node in nodeMap.Values)
                {
                    if (!connectedNodes.Contains(node.Id))
                        issues.Add(Warning("orphan-node", $"Node '{node.Name}' ({node.Id}) has no incident edges.", graph.Id, node.Id));
                }
            }

            // Validate progression DAG acyclicity across the full canonical graph (local + cross-layer + reference-mediated).
            CheckDirectedCycles(
                graph.Id,
                nodeMap,
                edgeMap.Values.Where(e => edgeTypes.TryGetValue(e.EdgeTypeId, out var et) && et.ParticipatesInProgression),
                "progression-cycle",
                "Progression dependency cycle detected",
                issues);

            // Also validate non-progression directed edge types that explicitly disallow cycles.
            var strictDirectedNonProgression = edgeMap.Values.Where(e =>
                edgeTypes.TryGetValue(e.EdgeTypeId, out var et)
                && !et.ParticipatesInProgression
                && !et.AllowCycles
                && et.Directionality == GraphEdgeDirectionality.Directed);
            CheckDirectedCycles(
                graph.Id,
                nodeMap,
                strictDirectedNonProgression,
                "disallowed-edge-cycle",
                "Cycle detected across non-cyclic edges",
                issues);
        }

        // Validate presentation: references, anchors, and layer/node presentation consistency
        ValidatePresentation(
            document.Presentation,
            tombstones,
            graphMap,
            allLayerMapsByGraph,
            allNodeMapsByGraph,
            allEdgeMapsByGraph,
            edgeTypes,
            propDefs,
            issues);

        // Warn on unused schema types (authoring hygiene)
        foreach (var nt in nodeTypes.Values)
        {
            if (!usedNodeTypes.Contains(nt.Id))
                issues.Add(Warning("unused-node-type", $"Node type '{nt.Name}' ({nt.Id}) is not currently used by any node.", entityId: nt.Id));
        }
        foreach (var et in edgeTypes.Values)
        {
            if (!usedEdgeTypes.Contains(et.Id))
                issues.Add(Warning("unused-edge-type", $"Edge type '{et.Name}' ({et.Id}) is not currently used by any edge.", entityId: et.Id));
        }

        return new GraphValidationReport(issues.ToImmutable());
    }

    public static bool IsCrossLayerEdge(GraphDefinition graph, GraphEdge edge)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(edge);
        var src = SafeArray(graph.Nodes).FirstOrDefault(n => string.Equals(n.Id, edge.SourceNodeId, StringComparison.Ordinal));
        var dst = SafeArray(graph.Nodes).FirstOrDefault(n => string.Equals(n.Id, edge.TargetNodeId, StringComparison.Ordinal));
        return src is not null && dst is not null && !string.Equals(src.HomeLayerId, dst.HomeLayerId, StringComparison.Ordinal);
    }

    /// <summary>Computes all edges, shortcut references, and metadata references affected by deleting a canonical node.</summary>
    public static GraphDeletionImpact AnalyzeNodeDeletion(GraphProjectDocument document, string graphId, string nodeId)
    {
        ArgumentNullException.ThrowIfNull(document);
        var graph = SafeArray(document.Graphs).FirstOrDefault(g => string.Equals(g.Id, graphId, StringComparison.Ordinal));
        if (graph is null)
            return new GraphDeletionImpact("node", nodeId, [], [], [], []);

        var affectedEdges = SafeArray(graph.Edges)
            .Where(e => string.Equals(e.SourceNodeId, nodeId, StringComparison.Ordinal)
                || string.Equals(e.TargetNodeId, nodeId, StringComparison.Ordinal))
            .Select(e => e.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToImmutableArray();

        var affectedRefs = SafeArray(document.Presentation.References)
            .Where(r => string.Equals(r.GraphId, graphId, StringComparison.Ordinal)
                && string.Equals(r.CanonicalNodeId, nodeId, StringComparison.Ordinal))
            .Select(r => r.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToImmutableArray();

        var refPropIds = SafeArray(document.Schema.PropertyDefinitions)
            .Where(p => p.ValueType == GraphPropertyValueType.Reference
                || (p.ValueType == GraphPropertyValueType.List && p.Constraints?.ListItemType == GraphPropertyValueType.Reference))
            .Select(p => p.Id)
            .ToHashSet(StringComparer.Ordinal);

        var affectedMetaOwners = new HashSet<string>(StringComparer.Ordinal);
        CollectMetadataNodeReferences(graph.Metadata, $"graph:{graph.Id}", refPropIds, nodeId, affectedMetaOwners);
        foreach (var layer in SafeArray(graph.Layers))
            CollectMetadataNodeReferences(layer.Metadata, $"layer:{layer.Id}", refPropIds, nodeId, affectedMetaOwners);
        foreach (var node in SafeArray(graph.Nodes))
            if (!string.Equals(node.Id, nodeId, StringComparison.Ordinal))
                CollectMetadataNodeReferences(node.Metadata, $"node:{node.Id}", refPropIds, nodeId, affectedMetaOwners);
        foreach (var edge in SafeArray(graph.Edges))
            CollectMetadataNodeReferences(edge.Metadata, $"edge:{edge.Id}", refPropIds, nodeId, affectedMetaOwners);

        return new GraphDeletionImpact(
            "node",
            nodeId,
            ImmutableArray<string>.Empty,
            affectedEdges,
            affectedRefs,
            [.. affectedMetaOwners.OrderBy(id => id, StringComparer.Ordinal)]);
    }

    /// <summary>Computes all canonical nodes, shortcut references, and incident edges affected by deleting a layer.</summary>
    public static GraphDeletionImpact AnalyzeLayerDeletion(GraphProjectDocument document, string graphId, string layerId)
    {
        ArgumentNullException.ThrowIfNull(document);
        var graph = SafeArray(document.Graphs).FirstOrDefault(g => string.Equals(g.Id, graphId, StringComparison.Ordinal));
        if (graph is null)
            return new GraphDeletionImpact("layer", layerId, [], [], [], []);

        var affectedNodes = SafeArray(graph.Nodes)
            .Where(n => string.Equals(n.HomeLayerId, layerId, StringComparison.Ordinal))
            .Select(n => n.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToImmutableArray();
        var affectedNodeSet = affectedNodes.ToHashSet(StringComparer.Ordinal);

        var affectedEdges = SafeArray(graph.Edges)
            .Where(e => affectedNodeSet.Contains(e.SourceNodeId) || affectedNodeSet.Contains(e.TargetNodeId))
            .Select(e => e.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToImmutableArray();

        var affectedRefs = SafeArray(document.Presentation.References)
            .Where(r => string.Equals(r.GraphId, graphId, StringComparison.Ordinal)
                && (string.Equals(r.HostLayerId, layerId, StringComparison.Ordinal)
                    || affectedNodeSet.Contains(r.CanonicalNodeId)))
            .Select(r => r.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToImmutableArray();

        return new GraphDeletionImpact(
            "layer",
            layerId,
            affectedNodes,
            affectedEdges,
            affectedRefs,
            ImmutableArray<string>.Empty);
    }

    /// <summary>Computes every entity affected by deleting or incompatibly altering a schema type or property definition.</summary>
    public static GraphSchemaChangeImpact AnalyzeSchemaElementImpact(
        GraphProjectDocument document,
        string schemaElementKind,
        string schemaElementId)
    {
        ArgumentNullException.ThrowIfNull(document);
        var affected = new HashSet<string>(StringComparer.Ordinal);

        switch (schemaElementKind)
        {
            case "node-type":
                foreach (var graph in SafeArray(document.Graphs))
                    foreach (var node in SafeArray(graph.Nodes))
                        if (string.Equals(node.NodeTypeId, schemaElementId, StringComparison.Ordinal))
                            affected.Add($"node:{node.Id}");
                foreach (var et in SafeArray(document.Schema.EdgeTypes))
                    if (SafeArray(et.AllowedSourceNodeTypeIds).Contains(schemaElementId)
                        || SafeArray(et.AllowedTargetNodeTypeIds).Contains(schemaElementId))
                        affected.Add($"edge-type:{et.Id}");
                break;

            case "edge-type":
                foreach (var graph in SafeArray(document.Graphs))
                    foreach (var edge in SafeArray(graph.Edges))
                        if (string.Equals(edge.EdgeTypeId, schemaElementId, StringComparison.Ordinal))
                            affected.Add($"edge:{edge.Id}");
                break;

            case "property":
                if (document.Pack.Metadata?.ContainsKey(schemaElementId) == true)
                    affected.Add($"project:{document.Pack.ProjectId}");
                foreach (var graph in SafeArray(document.Graphs))
                {
                    if (graph.Metadata?.ContainsKey(schemaElementId) == true)
                        affected.Add($"graph:{graph.Id}");
                    foreach (var layer in SafeArray(graph.Layers))
                        if (layer.Metadata?.ContainsKey(schemaElementId) == true)
                            affected.Add($"layer:{layer.Id}");
                    foreach (var node in SafeArray(graph.Nodes))
                        if (node.Metadata?.ContainsKey(schemaElementId) == true)
                            affected.Add($"node:{node.Id}");
                    foreach (var edge in SafeArray(graph.Edges))
                        if (edge.Metadata?.ContainsKey(schemaElementId) == true)
                            affected.Add($"edge:{edge.Id}");
                }
                foreach (var reference in SafeArray(document.Presentation.References))
                    if (reference.Metadata?.ContainsKey(schemaElementId) == true)
                        affected.Add($"reference:{reference.Id}");
                foreach (var nt in SafeArray(document.Schema.NodeTypes))
                    if (SafeArray(nt.PropertyIds).Contains(schemaElementId))
                        affected.Add($"node-type:{nt.Id}");
                foreach (var et in SafeArray(document.Schema.EdgeTypes))
                    if (SafeArray(et.PropertyIds).Contains(schemaElementId))
                        affected.Add($"edge-type:{et.Id}");
                break;
        }

        var ordered = affected.OrderBy(id => id, StringComparer.Ordinal).ToImmutableArray();
        var summary = ordered.Length == 0
            ? $"No entities reference {schemaElementKind} '{schemaElementId}'."
            : $"{ordered.Length} entity/schema reference(s) use {schemaElementKind} '{schemaElementId}' and require explicit migration or confirmation.";
        return new GraphSchemaChangeImpact(schemaElementKind, schemaElementId, ordered, summary);
    }

    private static void ValidatePackHeader(
        GraphPackHeader pack,
        ImmutableArray<GraphValidationIssue>.Builder issues,
        out HashSet<string> tombstones)
    {
        tombstones = new HashSet<string>(StringComparer.Ordinal);
        if (pack.FormatVersion != GraphStudioFormat.CurrentFormatVersion)
            issues.Add(Error("unsupported-format-version", $"Unsupported formatVersion '{pack.FormatVersion}'. Expected {GraphStudioFormat.CurrentFormatVersion}."));
        if (string.IsNullOrWhiteSpace(pack.ProjectId))
            issues.Add(Error("missing-project-id", "Pack header must define a stable projectId."));
        if (string.IsNullOrWhiteSpace(pack.Name))
            issues.Add(Error("missing-project-name", "Pack header must define a project name."));
        if (string.IsNullOrWhiteSpace(pack.Namespace))
            issues.Add(Error("missing-namespace", "Pack header must define a collision-safe namespace."));
        if (string.IsNullOrWhiteSpace(pack.PackVersion))
            issues.Add(Error("missing-pack-version", "Pack header must define a packVersion."));
        if (pack.ContentRevision < 1)
            issues.Add(Error("invalid-content-revision", "Pack contentRevision must be >= 1."));

        foreach (var id in SafeArray(pack.TombstonedIds))
        {
            if (string.IsNullOrWhiteSpace(id))
                issues.Add(Error("invalid-tombstone", "Tombstoned IDs cannot be blank."));
            else
                tombstones.Add(id);
        }
    }

    private static void ValidateSchema(
        GraphSchema schema,
        HashSet<string> tombstones,
        ImmutableArray<GraphValidationIssue>.Builder issues,
        out Dictionary<string, GraphNodeType> nodeTypes,
        out Dictionary<string, GraphEdgeType> edgeTypes,
        out Dictionary<string, GraphPropertyDefinition> propDefs,
        out Dictionary<string, ImmutableArray<string>> nodeTypeProps,
        out Dictionary<string, ImmutableArray<string>> edgeTypeProps)
    {
        propDefs = new Dictionary<string, GraphPropertyDefinition>(StringComparer.Ordinal);
        foreach (var prop in SafeArray(schema.PropertyDefinitions))
        {
            if (string.IsNullOrWhiteSpace(prop.Id))
            {
                issues.Add(Error("missing-property-id", "Property definition is missing a stable ID."));
                continue;
            }
            if (!propDefs.TryAdd(prop.Id, prop))
            {
                issues.Add(Error("duplicate-property-id", $"Duplicate property definition ID '{prop.Id}'.", entityId: prop.Id));
                continue;
            }
            CheckTombstone(prop.Id, "property-definition", tombstones, issues);
            if (string.IsNullOrWhiteSpace(prop.Name))
                issues.Add(Error("missing-property-name", $"Property definition '{prop.Id}' must have a name.", entityId: prop.Id));

            if (prop.ValueType == GraphPropertyValueType.Enum
                && (prop.Constraints is null || prop.Constraints.AllowedValues.IsDefaultOrEmpty))
            {
                issues.Add(Error("enum-missing-values", $"Enum property '{prop.Id}' must declare allowedValues.", entityId: prop.Id));
            }

            if (prop.Constraints is { Min: not null, Max: not null } c && c.Min > c.Max)
            {
                issues.Add(Error("invalid-property-bounds", $"Property '{prop.Id}' has min ({c.Min}) greater than max ({c.Max}).", entityId: prop.Id));
            }

            if (!string.IsNullOrEmpty(prop.Constraints?.Pattern))
            {
                try { _ = new Regex(prop.Constraints.Pattern, RegexOptions.None, RegexTimeout); }
                catch (ArgumentException ex)
                {
                    issues.Add(Error("invalid-property-pattern", $"Property '{prop.Id}' has invalid regex pattern: {ex.Message}", entityId: prop.Id));
                }
            }

            if (prop.DefaultValue.HasValue && prop.DefaultValue.Value.ValueKind != JsonValueKind.Undefined)
            {
                ValidatePropertyValue(prop, prop.DefaultValue.Value, graphNodes: null, graphId: null, entityId: prop.Id, issues);
            }
        }

        nodeTypes = new Dictionary<string, GraphNodeType>(StringComparer.Ordinal);
        nodeTypeProps = new Dictionary<string, ImmutableArray<string>>(StringComparer.Ordinal);
        foreach (var nt in SafeArray(schema.NodeTypes))
        {
            if (string.IsNullOrWhiteSpace(nt.Id))
            {
                issues.Add(Error("missing-node-type-id", "Node type is missing a stable ID."));
                continue;
            }
            if (!nodeTypes.TryAdd(nt.Id, nt))
            {
                issues.Add(Error("duplicate-node-type-id", $"Duplicate node type ID '{nt.Id}'.", entityId: nt.Id));
                continue;
            }
            CheckTombstone(nt.Id, "node-type", tombstones, issues);
            if (string.IsNullOrWhiteSpace(nt.Name))
                issues.Add(Error("missing-node-type-name", $"Node type '{nt.Id}' must have a name.", entityId: nt.Id));
            if (nt.DefaultStyle.Size <= 0 || !double.IsFinite(nt.DefaultStyle.Size))
                issues.Add(Error("invalid-node-style", $"Node type '{nt.Id}' must have a positive finite size.", entityId: nt.Id));

            ValidateBehaviorBinding(nt.BehaviorBinding, $"Node type '{nt.Id}'", nt.Id, issues);

            var validProps = ImmutableArray.CreateBuilder<string>();
            foreach (var propId in SafeArray(nt.PropertyIds))
            {
                if (!propDefs.TryGetValue(propId, out var def))
                {
                    issues.Add(Error("dangling-schema-property", $"Node type '{nt.Id}' references unknown property '{propId}'.", entityId: nt.Id, propertyId: propId));
                }
                else if (def.TargetKind != GraphEntityTargetKind.Node)
                {
                    issues.Add(Error("mismatched-property-target", $"Node type '{nt.Id}' references property '{propId}' targeted at '{def.TargetKind}', not 'Node'.", entityId: nt.Id, propertyId: propId));
                }
                else
                {
                    validProps.Add(propId);
                }
            }
            nodeTypeProps[nt.Id] = validProps.ToImmutable();
        }

        // Verify Reference property targetNodeTypeIds now that nodeTypes are indexed
        foreach (var prop in propDefs.Values)
        {
            if (prop.Constraints is not null)
            {
                foreach (var targetTypeId in SafeArray(prop.Constraints.TargetNodeTypeIds))
                {
                    if (!nodeTypes.ContainsKey(targetTypeId))
                    {
                        issues.Add(Error("dangling-property-target-type",
                            $"Property '{prop.Id}' restricts references to unknown node type '{targetTypeId}'.",
                            entityId: prop.Id));
                    }
                }
            }
        }

        edgeTypes = new Dictionary<string, GraphEdgeType>(StringComparer.Ordinal);
        edgeTypeProps = new Dictionary<string, ImmutableArray<string>>(StringComparer.Ordinal);
        foreach (var et in SafeArray(schema.EdgeTypes))
        {
            if (string.IsNullOrWhiteSpace(et.Id))
            {
                issues.Add(Error("missing-edge-type-id", "Edge type is missing a stable ID."));
                continue;
            }
            if (!edgeTypes.TryAdd(et.Id, et))
            {
                issues.Add(Error("duplicate-edge-type-id", $"Duplicate edge type ID '{et.Id}'.", entityId: et.Id));
                continue;
            }
            CheckTombstone(et.Id, "edge-type", tombstones, issues);
            if (string.IsNullOrWhiteSpace(et.Name))
                issues.Add(Error("missing-edge-type-name", $"Edge type '{et.Id}' must have a name.", entityId: et.Id));
            if (et.DefaultStyle.Thickness <= 0 || !double.IsFinite(et.DefaultStyle.Thickness))
                issues.Add(Error("invalid-edge-style", $"Edge type '{et.Id}' must have positive finite thickness.", entityId: et.Id));

            if (et.ParticipatesInProgression && et.AllowCycles)
                issues.Add(Error("progression-cannot-allow-cycles", $"Edge type '{et.Id}' participates in progression and cannot allow cycles.", entityId: et.Id));
            if (et.ParticipatesInProgression && et.Directionality == GraphEdgeDirectionality.Undirected)
                issues.Add(Error("progression-must-be-directed", $"Edge type '{et.Id}' participates in progression and must be directed (not undirected).", entityId: et.Id));

            ValidateBehaviorBinding(et.BehaviorBinding, $"Edge type '{et.Id}'", et.Id, issues);

            if (et.BehaviorBinding.Kind == GraphBehaviorBindingKind.SupportedCSharp
                && string.Equals(et.BehaviorBinding.BindingKey, GraphStudioFormat.BindingTechPrerequisite, StringComparison.Ordinal)
                && (et.Directionality != GraphEdgeDirectionality.Directed || !et.ParticipatesInProgression || et.AllowCycles))
            {
                issues.Add(Error("invalid-prerequisite-binding-semantics",
                    $"Edge type '{et.Id}' bound to '{GraphStudioFormat.BindingTechPrerequisite}' must be directed, participate in progression, and disallow cycles.",
                    entityId: et.Id));
            }

            foreach (var srcType in SafeArray(et.AllowedSourceNodeTypeIds))
            {
                if (!nodeTypes.ContainsKey(srcType))
                    issues.Add(Error("dangling-allowed-source-type", $"Edge type '{et.Id}' allows unknown source node type '{srcType}'.", entityId: et.Id));
            }
            foreach (var dstType in SafeArray(et.AllowedTargetNodeTypeIds))
            {
                if (!nodeTypes.ContainsKey(dstType))
                    issues.Add(Error("dangling-allowed-target-type", $"Edge type '{et.Id}' allows unknown target node type '{dstType}'.", entityId: et.Id));
            }

            var validProps = ImmutableArray.CreateBuilder<string>();
            foreach (var propId in SafeArray(et.PropertyIds))
            {
                if (!propDefs.TryGetValue(propId, out var def))
                {
                    issues.Add(Error("dangling-schema-property", $"Edge type '{et.Id}' references unknown property '{propId}'.", entityId: et.Id, propertyId: propId));
                }
                else if (def.TargetKind != GraphEntityTargetKind.Edge)
                {
                    issues.Add(Error("mismatched-property-target", $"Edge type '{et.Id}' references property '{propId}' targeted at '{def.TargetKind}', not 'Edge'.", entityId: et.Id, propertyId: propId));
                }
                else
                {
                    validProps.Add(propId);
                }
            }
            edgeTypeProps[et.Id] = validProps.ToImmutable();
        }
    }

    private static void ValidateBehaviorBinding(
        GraphBehaviorBinding? binding,
        string ownerLabel,
        string entityId,
        ImmutableArray<GraphValidationIssue>.Builder issues)
    {
        if (binding is null)
            return;

        if (binding.Kind == GraphBehaviorBindingKind.SupportedCSharp)
        {
            if (string.IsNullOrWhiteSpace(binding.BindingKey)
                || !GraphStudioFormat.SupportedCSharpBindings.Contains(binding.BindingKey))
            {
                issues.Add(Error("unsupported-csharp-binding",
                    $"{ownerLabel} claims supported-csharp binding '{binding.BindingKey ?? "(empty)"}' which is not implemented in C#.",
                    entityId: entityId));
            }
        }
    }

    private static void ValidateEdgeEndpointTypes(
        GraphEdge edge,
        GraphEdgeType edgeType,
        GraphNode sourceNode,
        GraphNode targetNode,
        string graphId,
        ImmutableArray<GraphValidationIssue>.Builder issues)
    {
        var allowedSrc = SafeArray(edgeType.AllowedSourceNodeTypeIds);
        var allowedDst = SafeArray(edgeType.AllowedTargetNodeTypeIds);
        if (allowedSrc.IsEmpty && allowedDst.IsEmpty)
            return;

        bool Matches(string sType, string tType) =>
            (allowedSrc.IsEmpty || allowedSrc.Contains(sType))
            && (allowedDst.IsEmpty || allowedDst.Contains(tType));

        var valid = Matches(sourceNode.NodeTypeId, targetNode.NodeTypeId)
            || (edgeType.Directionality == GraphEdgeDirectionality.Undirected
                && Matches(targetNode.NodeTypeId, sourceNode.NodeTypeId));

        if (!valid)
        {
            issues.Add(Error("incompatible-edge-endpoint-types",
                $"Edge '{edge.Id}' ({edgeType.Name}) does not permit connecting '{sourceNode.NodeTypeId}' to '{targetNode.NodeTypeId}'.",
                graphId, edge.Id));
        }
    }

    private static void ValidatePresentation(
        GraphPresentation presentation,
        HashSet<string> tombstones,
        Dictionary<string, GraphDefinition> graphMap,
        Dictionary<string, Dictionary<string, GraphLayer>> allLayerMapsByGraph,
        Dictionary<string, Dictionary<string, GraphNode>> allNodeMapsByGraph,
        Dictionary<string, Dictionary<string, GraphEdge>> allEdgeMapsByGraph,
        Dictionary<string, GraphEdgeType> edgeTypes,
        Dictionary<string, GraphPropertyDefinition> propDefs,
        ImmutableArray<GraphValidationIssue>.Builder issues)
    {
        var refMap = new Dictionary<string, GraphNodeReference>(StringComparer.Ordinal);
        var refPlacementsPerGraph = new HashSet<(string GraphId, string CanonicalNodeId, string HostLayerId)>();

        foreach (var reference in SafeArray(presentation.References))
        {
            if (string.IsNullOrWhiteSpace(reference.Id))
            {
                issues.Add(Error("missing-reference-id", "Node reference placement is missing a stable ID."));
                continue;
            }
            if (!refMap.TryAdd(reference.Id, reference))
            {
                issues.Add(Error("duplicate-reference-id", $"Duplicate node reference ID '{reference.Id}'.", reference.GraphId, reference.Id));
                continue;
            }
            CheckTombstone(reference.Id, "reference", tombstones, issues, reference.GraphId);

            if (!graphMap.ContainsKey(reference.GraphId))
            {
                issues.Add(Error("dangling-reference-graph", $"Reference '{reference.Id}' targets missing graph '{reference.GraphId}'.", reference.GraphId, reference.Id));
                continue;
            }

            var layerMap = allLayerMapsByGraph[reference.GraphId];
            var nodeMap = allNodeMapsByGraph[reference.GraphId];

            if (!layerMap.ContainsKey(reference.HostLayerId))
            {
                issues.Add(Error("dangling-reference-layer", $"Reference '{reference.Id}' targets missing host layer '{reference.HostLayerId}'.", reference.GraphId, reference.Id));
            }

            if (!nodeMap.TryGetValue(reference.CanonicalNodeId, out var canonicalNode))
            {
                issues.Add(Error("dangling-reference-node", $"Reference '{reference.Id}' targets missing canonical node '{reference.CanonicalNodeId}'.", reference.GraphId, reference.Id));
            }
            else if (string.Equals(canonicalNode.HomeLayerId, reference.HostLayerId, StringComparison.Ordinal))
            {
                issues.Add(Error("reference-on-home-layer",
                    $"Reference '{reference.Id}' places node '{canonicalNode.Id}' onto its own home layer '{canonicalNode.HomeLayerId}'.",
                    reference.GraphId, reference.Id));
            }

            if (!refPlacementsPerGraph.Add((reference.GraphId, reference.CanonicalNodeId, reference.HostLayerId)))
            {
                issues.Add(Warning("duplicate-reference-on-layer",
                    $"Canonical node '{reference.CanonicalNodeId}' has multiple shortcut references on layer '{reference.HostLayerId}'.",
                    reference.GraphId, reference.Id));
            }

            if (!double.IsFinite(reference.X) || !double.IsFinite(reference.Y))
                issues.Add(Error("invalid-reference-coordinates", $"Reference '{reference.Id}' has non-finite coordinates.", reference.GraphId, reference.Id));

            ValidateMetadata(reference.Metadata, GraphEntityTargetKind.Reference, default, propDefs, nodeMap, reference.GraphId, reference.Id, issues);
        }

        if (presentation.EdgeAnchors is not null)
        {
            foreach (var (edgeId, anchor) in presentation.EdgeAnchors)
            {
                string? owningGraphId = null;
                GraphEdge? edge = null;
                foreach (var (gId, edges) in allEdgeMapsByGraph)
                {
                    if (edges.TryGetValue(edgeId, out var found))
                    {
                        owningGraphId = gId;
                        edge = found;
                        break;
                    }
                }

                if (edge is null)
                {
                    issues.Add(Error("dangling-edge-anchor", $"Edge anchor references missing edge '{edgeId}'.", entityId: edgeId));
                    continue;
                }

                var isUndirected = edgeTypes.TryGetValue(edge.EdgeTypeId, out var et)
                    && et.Directionality == GraphEdgeDirectionality.Undirected;

                if (!string.IsNullOrEmpty(anchor.SourceReferenceId))
                {
                    if (!refMap.TryGetValue(anchor.SourceReferenceId, out var srcRef))
                    {
                        issues.Add(Error("dangling-anchor-reference", $"Edge anchor for '{edgeId}' references missing source reference '{anchor.SourceReferenceId}'.", owningGraphId, edgeId));
                    }
                    else if (!string.Equals(srcRef.CanonicalNodeId, edge.SourceNodeId, StringComparison.Ordinal)
                        && !(isUndirected && string.Equals(srcRef.CanonicalNodeId, edge.TargetNodeId, StringComparison.Ordinal)))
                    {
                        issues.Add(Error("mismatched-anchor-reference",
                            $"Edge anchor source reference '{anchor.SourceReferenceId}' resolves to '{srcRef.CanonicalNodeId}', not edge source '{edge.SourceNodeId}'.",
                            owningGraphId, edgeId));
                    }
                }

                if (!string.IsNullOrEmpty(anchor.TargetReferenceId))
                {
                    if (!refMap.TryGetValue(anchor.TargetReferenceId, out var dstRef))
                    {
                        issues.Add(Error("dangling-anchor-reference", $"Edge anchor for '{edgeId}' references missing target reference '{anchor.TargetReferenceId}'.", owningGraphId, edgeId));
                    }
                    else if (!string.Equals(dstRef.CanonicalNodeId, edge.TargetNodeId, StringComparison.Ordinal)
                        && !(isUndirected && string.Equals(dstRef.CanonicalNodeId, edge.SourceNodeId, StringComparison.Ordinal)))
                    {
                        issues.Add(Error("mismatched-anchor-reference",
                            $"Edge anchor target reference '{anchor.TargetReferenceId}' resolves to '{dstRef.CanonicalNodeId}', not edge target '{edge.TargetNodeId}'.",
                            owningGraphId, edgeId));
                    }
                }
            }
        }

        if (presentation.Layers is not null)
        {
            foreach (var (layerId, lp) in presentation.Layers)
            {
                if (!double.IsFinite(lp.StackZ) || lp.Width <= 0 || lp.Height <= 0 || lp.Opacity < 0 || lp.Opacity > 1)
                {
                    issues.Add(Error("invalid-layer-presentation",
                        $"Layer presentation '{layerId}' has invalid dimensions, opacity, or stackZ.",
                        entityId: layerId));
                }
            }
        }

        if (presentation.Nodes is not null)
        {
            foreach (var (nodeId, np) in presentation.Nodes)
            {
                if (!double.IsFinite(np.X) || !double.IsFinite(np.Y))
                {
                    issues.Add(Error("invalid-node-presentation",
                        $"Node presentation '{nodeId}' has non-finite coordinates.",
                        entityId: nodeId));
                }
            }
        }
    }

    private static void CheckDirectedCycles(
        string graphId,
        Dictionary<string, GraphNode> nodeMap,
        IEnumerable<GraphEdge> edges,
        string errorCode,
        string errorPrefix,
        ImmutableArray<GraphValidationIssue>.Builder issues)
    {
        var adj = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var edge in edges.OrderBy(e => e.Id, StringComparer.Ordinal))
        {
            if (!nodeMap.ContainsKey(edge.SourceNodeId) || !nodeMap.ContainsKey(edge.TargetNodeId))
                continue;
            if (!adj.TryGetValue(edge.SourceNodeId, out var list))
            {
                list = [];
                adj[edge.SourceNodeId] = list;
            }
            list.Add(edge.TargetNodeId);
        }

        foreach (var list in adj.Values)
            list.Sort(StringComparer.Ordinal);

        // 0 = unvisited, 1 = visiting (on stack), 2 = visited
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new List<string>();
        var reportedCycles = new HashSet<string>(StringComparer.Ordinal);

        void Dfs(string nodeId)
        {
            state[nodeId] = 1;
            stack.Add(nodeId);

            if (adj.TryGetValue(nodeId, out var neighbors))
            {
                foreach (var next in neighbors)
                {
                    var nextState = state.GetValueOrDefault(next);
                    if (nextState == 0)
                    {
                        Dfs(next);
                    }
                    else if (nextState == 1)
                    {
                        var startIdx = stack.IndexOf(next);
                        var cycleNodes = stack.Skip(startIdx).Append(next).ToArray();
                        var key = string.Join(" -> ", cycleNodes);
                        if (reportedCycles.Add(key))
                        {
                            issues.Add(Error(errorCode, $"{errorPrefix}: {key}.", graphId, next));
                        }
                    }
                }
            }

            stack.RemoveAt(stack.Count - 1);
            state[nodeId] = 2;
        }

        foreach (var nodeId in nodeMap.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (state.GetValueOrDefault(nodeId) == 0)
                Dfs(nodeId);
        }
    }

    private static void ValidateMetadata(
        ImmutableDictionary<string, JsonElement>? metadata,
        GraphEntityTargetKind targetKind,
        ImmutableArray<string> attachedPropertyIds,
        Dictionary<string, GraphPropertyDefinition> propDefs,
        Dictionary<string, GraphNode>? graphNodes,
        string? graphId,
        string entityId,
        ImmutableArray<GraphValidationIssue>.Builder issues)
    {
        // Check required properties attached to this entity type (or global for target kinds without explicit types)
        IEnumerable<GraphPropertyDefinition> requiredProps = targetKind is GraphEntityTargetKind.Node or GraphEntityTargetKind.Edge
            ? SafeArray(attachedPropertyIds)
                .Where(propDefs.ContainsKey)
                .Select(id => propDefs[id])
                .Where(p => p.Required)
            : propDefs.Values.Where(p => p.TargetKind == targetKind && p.Required);

        foreach (var req in requiredProps)
        {
            var hasExplicit = metadata is not null && metadata.TryGetValue(req.Id, out var val) && val.ValueKind != JsonValueKind.Null && val.ValueKind != JsonValueKind.Undefined;
            var hasDefault = req.DefaultValue.HasValue && req.DefaultValue.Value.ValueKind != JsonValueKind.Null && req.DefaultValue.Value.ValueKind != JsonValueKind.Undefined;
            if (!hasExplicit && !hasDefault)
            {
                issues.Add(Error("missing-required-property",
                    $"Entity '{entityId}' is missing required property '{req.Name}' ({req.Id}).",
                    graphId, entityId, req.Id));
            }
        }

        if (metadata is null || metadata.Count == 0)
            return;

        foreach (var (propId, value) in metadata.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (!propDefs.TryGetValue(propId, out var def) || def.TargetKind != targetKind)
            {
                issues.Add(Warning("unknown-metadata-property",
                    $"Entity '{entityId}' holds metadata key '{propId}' which is not defined for target kind '{targetKind}' (preserved until explicitly migrated or removed).",
                    graphId, entityId, propId));
                continue;
            }

            if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                if (def.Required && !def.DefaultValue.HasValue)
                {
                    issues.Add(Error("missing-required-property",
                        $"Required property '{def.Name}' ({propId}) on '{entityId}' cannot be null.",
                        graphId, entityId, propId));
                }
                continue;
            }

            ValidatePropertyValue(def, value, graphNodes, graphId, entityId, issues);
        }
    }

    private static void ValidatePropertyValue(
        GraphPropertyDefinition def,
        JsonElement value,
        Dictionary<string, GraphNode>? graphNodes,
        string? graphId,
        string entityId,
        ImmutableArray<GraphValidationIssue>.Builder issues)
    {
        var constraints = def.Constraints;

        switch (def.ValueType)
        {
            case GraphPropertyValueType.Text:
                if (value.ValueKind != JsonValueKind.String)
                {
                    issues.Add(Error("invalid-property-type", $"Property '{def.Id}' on '{entityId}' must be text.", graphId, entityId, def.Id));
                    return;
                }
                var text = value.GetString() ?? "";
                if (constraints?.MinLength is int minLen && text.Length < minLen)
                    issues.Add(Error("property-constraint-violation", $"Property '{def.Id}' on '{entityId}' length {text.Length} is below minimum {minLen}.", graphId, entityId, def.Id));
                if (constraints?.MaxLength is int maxLen && text.Length > maxLen)
                    issues.Add(Error("property-constraint-violation", $"Property '{def.Id}' on '{entityId}' length {text.Length} exceeds maximum {maxLen}.", graphId, entityId, def.Id));
                if (!string.IsNullOrEmpty(constraints?.Pattern))
                {
                    try
                    {
                        if (!Regex.IsMatch(text, constraints.Pattern, RegexOptions.None, RegexTimeout))
                            issues.Add(Error("property-constraint-violation", $"Property '{def.Id}' on '{entityId}' does not match pattern '{constraints.Pattern}'.", graphId, entityId, def.Id));
                    }
                    catch (ArgumentException)
                    {
                        // Invalid regex patterns are already reported by ValidateSchema ('invalid-property-pattern').
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        issues.Add(Error("property-constraint-violation", $"Property '{def.Id}' pattern evaluation timed out.", graphId, entityId, def.Id));
                    }
                }
                break;

            case GraphPropertyValueType.Integer:
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var intVal))
                {
                    issues.Add(Error("invalid-property-type", $"Property '{def.Id}' on '{entityId}' must be an integer.", graphId, entityId, def.Id));
                    return;
                }
                if (constraints?.Min is double iMin && intVal < iMin)
                    issues.Add(Error("property-constraint-violation", $"Property '{def.Id}' on '{entityId}' value {intVal} is below minimum {iMin}.", graphId, entityId, def.Id));
                if (constraints?.Max is double iMax && intVal > iMax)
                    issues.Add(Error("property-constraint-violation", $"Property '{def.Id}' on '{entityId}' value {intVal} exceeds maximum {iMax}.", graphId, entityId, def.Id));
                break;

            case GraphPropertyValueType.Decimal:
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var decVal) || !double.IsFinite(decVal))
                {
                    issues.Add(Error("invalid-property-type", $"Property '{def.Id}' on '{entityId}' must be a finite decimal number.", graphId, entityId, def.Id));
                    return;
                }
                if (constraints?.Min is double dMin && decVal < dMin)
                    issues.Add(Error("property-constraint-violation", $"Property '{def.Id}' on '{entityId}' value {decVal} is below minimum {dMin}.", graphId, entityId, def.Id));
                if (constraints?.Max is double dMax && decVal > dMax)
                    issues.Add(Error("property-constraint-violation", $"Property '{def.Id}' on '{entityId}' value {decVal} exceeds maximum {dMax}.", graphId, entityId, def.Id));
                break;

            case GraphPropertyValueType.Boolean:
                if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    issues.Add(Error("invalid-property-type", $"Property '{def.Id}' on '{entityId}' must be boolean.", graphId, entityId, def.Id));
                break;

            case GraphPropertyValueType.Enum:
                if (value.ValueKind != JsonValueKind.String)
                {
                    issues.Add(Error("invalid-property-type", $"Enum property '{def.Id}' on '{entityId}' must be a string.", graphId, entityId, def.Id));
                    return;
                }
                var enumVal = value.GetString() ?? "";
                if (constraints is not null && !constraints.AllowedValues.IsDefaultOrEmpty
                    && !constraints.AllowedValues.Contains(enumVal))
                {
                    issues.Add(Error("invalid-enum-value", $"Enum property '{def.Id}' on '{entityId}' has disallowed value '{enumVal}'.", graphId, entityId, def.Id));
                }
                break;

            case GraphPropertyValueType.Reference:
                if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
                {
                    issues.Add(Error("invalid-property-type", $"Reference property '{def.Id}' on '{entityId}' must be a non-empty canonical node ID.", graphId, entityId, def.Id));
                    return;
                }
                if (graphNodes is not null)
                {
                    var targetNodeId = value.GetString()!;
                    if (!graphNodes.TryGetValue(targetNodeId, out var targetNode))
                    {
                        issues.Add(Error("dangling-metadata-reference",
                            $"Reference property '{def.Id}' on '{entityId}' points to missing node '{targetNodeId}'.",
                            graphId, entityId, def.Id));
                    }
                    else if (constraints is not null && !constraints.TargetNodeTypeIds.IsDefaultOrEmpty
                        && !constraints.TargetNodeTypeIds.Contains(targetNode.NodeTypeId))
                    {
                        issues.Add(Error("incompatible-metadata-reference-type",
                            $"Reference property '{def.Id}' on '{entityId}' points to node '{targetNodeId}' of disallowed type '{targetNode.NodeTypeId}'.",
                            graphId, entityId, def.Id));
                    }
                }
                break;

            case GraphPropertyValueType.Range:
                if (value.ValueKind != JsonValueKind.Object
                    || !value.TryGetProperty("min", out var minEl) || minEl.ValueKind != JsonValueKind.Number || !minEl.TryGetDouble(out var rMin) || !double.IsFinite(rMin)
                    || !value.TryGetProperty("max", out var maxEl) || maxEl.ValueKind != JsonValueKind.Number || !maxEl.TryGetDouble(out var rMax) || !double.IsFinite(rMax))
                {
                    issues.Add(Error("invalid-property-type", $"Range property '{def.Id}' on '{entityId}' must be an object with finite numeric 'min' and 'max'.", graphId, entityId, def.Id));
                    return;
                }
                if (rMin > rMax)
                    issues.Add(Error("invalid-range-order", $"Range property '{def.Id}' on '{entityId}' has min ({rMin}) > max ({rMax}).", graphId, entityId, def.Id));
                if (constraints?.Min is double cMin && rMin < cMin)
                    issues.Add(Error("property-constraint-violation", $"Range property '{def.Id}' on '{entityId}' min ({rMin}) is below minimum {cMin}.", graphId, entityId, def.Id));
                if (constraints?.Max is double cMax && rMax > cMax)
                    issues.Add(Error("property-constraint-violation", $"Range property '{def.Id}' on '{entityId}' max ({rMax}) exceeds maximum {cMax}.", graphId, entityId, def.Id));
                break;

            case GraphPropertyValueType.List:
                if (value.ValueKind != JsonValueKind.Array)
                {
                    issues.Add(Error("invalid-property-type", $"List property '{def.Id}' on '{entityId}' must be a JSON array.", graphId, entityId, def.Id));
                    return;
                }
                var count = value.GetArrayLength();
                if (constraints?.MinLength is int lMin && count < lMin)
                    issues.Add(Error("property-constraint-violation", $"List property '{def.Id}' on '{entityId}' has {count} items (minimum {lMin}).", graphId, entityId, def.Id));
                if (constraints?.MaxLength is int lMax && count > lMax)
                    issues.Add(Error("property-constraint-violation", $"List property '{def.Id}' on '{entityId}' has {count} items (maximum {lMax}).", graphId, entityId, def.Id));

                if (constraints?.ListItemType is GraphPropertyValueType itemType)
                {
                    var itemDef = def with
                    {
                        ValueType = itemType,
                        Constraints = constraints with { MinLength = null, MaxLength = null, ListItemType = null },
                    };
                    foreach (var item in value.EnumerateArray())
                        ValidatePropertyValue(itemDef, item, graphNodes, graphId, entityId, issues);
                }
                break;
        }
    }

    private static void CollectMetadataNodeReferences(
        ImmutableDictionary<string, JsonElement>? metadata,
        string ownerTag,
        HashSet<string> refPropIds,
        string targetNodeId,
        HashSet<string> affected)
    {
        if (metadata is null || refPropIds.Count == 0)
            return;

        foreach (var (propId, val) in metadata)
        {
            if (!refPropIds.Contains(propId))
                continue;
            if (val.ValueKind == JsonValueKind.String && string.Equals(val.GetString(), targetNodeId, StringComparison.Ordinal))
            {
                affected.Add($"{ownerTag}:{propId}");
            }
            else if (val.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in val.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && string.Equals(item.GetString(), targetNodeId, StringComparison.Ordinal))
                    {
                        affected.Add($"{ownerTag}:{propId}");
                        break;
                    }
                }
            }
        }
    }

    private static void CheckTombstone(
        string id,
        string kind,
        HashSet<string> tombstones,
        ImmutableArray<GraphValidationIssue>.Builder issues,
        string? graphId = null)
    {
        if (tombstones.Contains(id))
            issues.Add(Error("tombstoned-id-reused", $"ID '{id}' for {kind} is tombstoned and must never be reused.", graphId, id));
    }

    private static GraphValidationIssue Error(string code, string message, string? graphId = null, string? entityId = null, string? propertyId = null) =>
        new(GraphValidationSeverity.Error, code, message, graphId, entityId, propertyId);

    private static GraphValidationIssue Warning(string code, string message, string? graphId = null, string? entityId = null, string? propertyId = null) =>
        new(GraphValidationSeverity.Warning, code, message, graphId, entityId, propertyId);

    private static ImmutableArray<T> SafeArray<T>(ImmutableArray<T> arr) =>
        arr.IsDefault ? ImmutableArray<T>.Empty : arr;
}
