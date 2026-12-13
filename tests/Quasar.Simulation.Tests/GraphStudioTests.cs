using System.Collections.Immutable;
using System.Text.Json;
using Quasar.Simulation.Graphs;

namespace Quasar.Simulation.Tests;

public sealed class GraphStudioTests
{
    [Fact]
    public void ExportExistingCatalog_RoundTripsDeterministically_AndMatchesAll14Technologies()
    {
        var exported = TechnologyCatalogGraphBridge.ExportExistingCatalog();
        var json1 = GraphStudioCodec.Serialize(exported);
        var restored = GraphStudioCodec.Deserialize(json1);
        var json2 = GraphStudioCodec.Serialize(restored);

        Assert.Equal(json1, json2);

        var validation = GraphStudioValidator.Validate(restored, forActiveSimulationPublication: true);
        Assert.False(validation.HasErrors, string.Join(Environment.NewLine, validation.Issues.Select(i => i.Message)));

        var compiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(restored);
        Assert.True(compiled.Succeeded);
        Assert.NotNull(compiled.Catalog);

        var catalog = compiled.Catalog!;
        Assert.Equal(TechnologyCatalog.Nodes.Length, catalog.Nodes.Length);
        Assert.Equal(
            TechnologyCatalog.StarterTechIds.OrderBy(id => id, StringComparer.Ordinal),
            catalog.StarterTechIds.OrderBy(id => id, StringComparer.Ordinal));

        foreach (var expected in TechnologyCatalog.Nodes)
        {
            Assert.True(catalog.TryGet(expected.TechId, out var actual), $"Missing exported tech '{expected.TechId}'.");
            Assert.Equal(expected.Name, actual.Name);
            Assert.Equal(expected.Tier, actual.Tier);
            Assert.Equal(expected.ResearchPointsRequired, actual.ResearchPointsRequired);
            Assert.Equal(expected.Summary, actual.Summary);
            Assert.Equal<string>(expected.Unlocks, actual.Unlocks);
            Assert.Equal(
                expected.PrerequisiteTechIds.OrderBy(id => id, StringComparer.Ordinal),
                actual.PrerequisiteTechIds.OrderBy(id => id, StringComparer.Ordinal));
        }

        // Verify ArePrerequisitesMet parity across starter and partial unlock sets.
        var starters = TechnologyCatalog.StarterTechIds.ToHashSet(StringComparer.Ordinal);
        var tier2Unlocked = new HashSet<string>(starters, StringComparer.Ordinal)
        {
            TechnologyCatalog.DeepDrilling,
            TechnologyCatalog.CryoFluidHandling,
            TechnologyCatalog.HeavyCargoFrames,
        };

        foreach (var node in TechnologyCatalog.Nodes)
        {
            Assert.Equal(
                TechnologyCatalog.ArePrerequisitesMet(node.TechId, starters),
                catalog.ArePrerequisitesMet(node.TechId, starters));
            Assert.Equal(
                TechnologyCatalog.ArePrerequisitesMet(node.TechId, tier2Unlocked),
                catalog.ArePrerequisitesMet(node.TechId, tier2Unlocked));
        }
    }

    [Fact]
    public void MultiLayerSample_IsValid_RoundTripsDeterministically_AndDemonstratesReferencesAndCycles()
    {
        var sample = TechnologyCatalogGraphBridge.CreateMultiLayerSample();
        var json1 = GraphStudioCodec.Serialize(sample);
        var restored = GraphStudioCodec.Deserialize(json1);
        var json2 = GraphStudioCodec.Serialize(restored);

        Assert.Equal(json1, json2);

        var report = GraphStudioValidator.Validate(restored, forActiveSimulationPublication: false);
        Assert.False(report.HasErrors, string.Join(Environment.NewLine, report.Issues.Select(i => i.Message)));

        // Sample includes 3 topic layers, 2 shortcut references, cross-layer progression, and a permitted informational reciprocal loop.
        var graph = Assert.Single(restored.Graphs);
        Assert.Equal(3, graph.Layers.Length);
        Assert.Equal(2, restored.Presentation.References.Length);

        var crossEdge = graph.Edges.Single(e => e.Id == "edge-cross-1");
        Assert.True(GraphStudioValidator.IsCrossLayerEdge(graph, crossEdge));
        Assert.Equal("mat-superconducting-alloys", crossEdge.SourceNodeId);
        Assert.Equal("prop-magnetic-nozzles", crossEdge.TargetNodeId);

        // Undirected edge endpoints are canonicalized lexicographically ('mat-carbon-composites' < 'prop-hall-thrusters').
        var undirected = graph.Edges.Single(e => e.Id == "edge-alt-1");
        Assert.Equal("mat-carbon-composites", undirected.SourceNodeId);
        Assert.Equal("prop-hall-thrusters", undirected.TargetNodeId);
    }

    [Fact]
    public void BlankProject_WithEmptyOrStarterSchema_ValidatesAndRoundTrips()
    {
        var empty = TechnologyCatalogGraphBridge.CreateBlankProject("proj-empty", "Empty Project", "user.empty", includeStarterSchema: false);
        Assert.Empty(empty.Schema.NodeTypes);
        Assert.Empty(empty.Schema.EdgeTypes);
        Assert.False(GraphStudioValidator.Validate(empty).HasErrors);
        Assert.Equal(GraphStudioCodec.Serialize(empty), GraphStudioCodec.Serialize(GraphStudioCodec.Deserialize(GraphStudioCodec.Serialize(empty))));

        var starter = TechnologyCatalogGraphBridge.CreateBlankProject("proj-starter", "Starter Project", "user.starter", includeStarterSchema: true);
        Assert.NotEmpty(starter.Schema.NodeTypes);
        Assert.NotEmpty(starter.Schema.EdgeTypes);
        Assert.False(GraphStudioValidator.Validate(starter).HasErrors);
    }

    [Fact]
    public void Codec_PreservesUnknownExtensions_StripsDefaultMetadata_AndRejectsUnsupportedFormatVersion()
    {
        var sample = TechnologyCatalogGraphBridge.CreateMultiLayerSample();
        var graph = sample.Graphs[0];
        var updatedNode = graph.Nodes[0] with
        {
            // 'is-keystone' default is false -> should be stripped on canonicalize!
            Metadata = (graph.Nodes[0].Metadata ?? ImmutableDictionary<string, JsonElement>.Empty)
                .SetItem("is-keystone", GraphStudioCodec.ToJsonElement(false)),
        };

        var withExt = sample with
        {
            Graphs = [graph with { Nodes = graph.Nodes.SetItem(0, updatedNode) }],
            Extensions = ImmutableDictionary<string, JsonElement>.Empty.Add(
                "future.mod-pack",
                GraphStudioCodec.ToJsonElement(new { zKey = 2, aKey = "keep-me" })),
        };

        var json = GraphStudioCodec.Serialize(withExt);
        var restored = GraphStudioCodec.Deserialize(json);

        // Default-equal metadata stripped for data-lean serialization
        var restoredNode = restored.Graphs[0].Nodes.Single(n => n.Id == updatedNode.Id);
        Assert.False(restoredNode.Metadata?.ContainsKey("is-keystone") == true);

        // Unknown extension preserved intact across round-trip
        Assert.NotNull(restored.Extensions);
        Assert.True(restored.Extensions!.TryGetValue("future.mod-pack", out var extVal));
        Assert.Equal("keep-me", extVal.GetProperty("aKey").GetString());
        Assert.Equal(2, extVal.GetProperty("zKey").GetInt32());

        // Unsupported formatVersion rejected explicitly
        var badJson = json.Replace("\"formatVersion\": 1", "\"formatVersion\": 99", StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => GraphStudioCodec.Deserialize(badJson));
    }

    [Fact]
    public void Validator_RejectsCrossLayerAndReferenceMediatedProgressionCycles()
    {
        var sample = TechnologyCatalogGraphBridge.CreateMultiLayerSample();
        var graph = sample.Graphs[0];

        // Add a progression edge from prop-torch-drives (layer-propulsion) back to mat-vacuum-smelting (layer-metallurgy)
        // forming a cross-layer cycle: mat-vacuum-smelting -> mat-superconducting-alloys -> prop-magnetic-nozzles -> prop-torch-drives -> mat-vacuum-smelting
        var cyclic = sample with
        {
            Graphs =
            [
                graph with
                {
                    Edges = graph.Edges.Add(new GraphEdge("edge-cycle-back", "prop-torch-drives", "mat-vacuum-smelting", "requires")),
                },
            ],
        };

        var report = GraphStudioValidator.Validate(cyclic);
        Assert.True(report.HasErrors);
        Assert.Contains(report.Issues, i => i.Severity == GraphValidationSeverity.Error && i.Code == "progression-cycle");
    }

    [Fact]
    public void Validator_DetectsDanglingRefs_HomeLayerRef_TombstonedId_ScopeAndTypeViolations_AndMetadataErrors()
    {
        var sample = TechnologyCatalogGraphBridge.CreateMultiLayerSample();
        var graph = sample.Graphs[0];

        // Introduce multiple distinct violations and verify every single one is caught cleanly.
        var badNode = graph.Nodes[0] with
        {
            Metadata = (graph.Nodes[0].Metadata ?? ImmutableDictionary<string, JsonElement>.Empty)
                .SetItem("domain-code", GraphStudioCodec.ToJsonElement("bad lower!"))
                .SetItem("readiness-level", GraphStudioCodec.ToJsonElement(99))
                .SetItem("maturity-band", GraphStudioCodec.ToJsonElement("not-an-enum"))
                .SetItem("primary-mentor-node", GraphStudioCodec.ToJsonElement("missing-node-id"))
                .SetItem("operating-temp-k", GraphStudioCodec.ToJsonElement(new { min = 500, max = 100 }))
                .SetItem("orphaned-custom-key", GraphStudioCodec.ToJsonElement("preserved")),
        };

        var mutated = sample with
        {
            Pack = sample.Pack with { TombstonedIds = ["edge-mat-1"] },
            Graphs =
            [
                graph with
                {
                    Nodes = graph.Nodes.SetItem(0, badNode),
                    Edges = graph.Edges
                        // CrossLayerOnly edge ('enables') used locally within layer-metallurgy
                        .Add(new GraphEdge("edge-bad-scope", "mat-vacuum-smelting", "mat-carbon-composites", "enables")),
                },
            ],
            Presentation = sample.Presentation with
            {
                References = sample.Presentation.References
                    .Add(new GraphNodeReference("ref-on-home", graph.Id, "mat-vacuum-smelting", "layer-metallurgy", 0, 0))
                    .Add(new GraphNodeReference("ref-dangling", graph.Id, "no-such-node", "layer-propulsion", 1, 1)),
            },
        };

        var report = GraphStudioValidator.Validate(mutated);
        var errorCodes = report.Issues.Where(i => i.Severity == GraphValidationSeverity.Error).Select(i => i.Code).ToHashSet(StringComparer.Ordinal);
        var warningCodes = report.Issues.Where(i => i.Severity == GraphValidationSeverity.Warning).Select(i => i.Code).ToHashSet(StringComparer.Ordinal);

        Assert.Contains("tombstoned-id-reused", errorCodes);
        Assert.Contains("edge-scope-violation", errorCodes);
        Assert.Contains("reference-on-home-layer", errorCodes);
        Assert.Contains("dangling-reference-node", errorCodes);
        Assert.Contains("property-constraint-violation", errorCodes);
        Assert.Contains("invalid-enum-value", errorCodes);
        Assert.Contains("dangling-metadata-reference", errorCodes);
        Assert.Contains("invalid-range-order", errorCodes);
        Assert.Contains("unknown-metadata-property", warningCodes);
    }

    [Fact]
    public void Validator_BlocksFutureUnimplementedBindingsOnActivePublication_ButAllowsInDraftWithReviewWarning()
    {
        var sample = TechnologyCatalogGraphBridge.CreateMultiLayerSample();
        var futureEdgeType = new GraphEdgeType(
            "doctrine-synergy",
            "Doctrine Synergy",
            "Future unimplemented C# combat/doctrine modifier.",
            GraphEdgeDirectionality.Directed,
            GraphEdgeScope.Both,
            ParticipatesInProgression: false,
            AllowCycles: true,
            BehaviorBinding: new GraphBehaviorBinding(GraphBehaviorBindingKind.FutureUnimplemented, "doctrine.synergy-bonus"),
            DefaultStyle: new GraphEdgeStyle("#f472b6", "dashed", 1.8, "arrow"));

        var graph = sample.Graphs[0];
        var withFuture = sample with
        {
            Schema = sample.Schema with { EdgeTypes = sample.Schema.EdgeTypes.Add(futureEdgeType) },
            Graphs =
            [
                graph with
                {
                    Edges = graph.Edges.Add(new GraphEdge("edge-future-1", "auto-flight-guidance", "prop-torch-drives", "doctrine-synergy")),
                },
            ],
        };

        var draftReport = GraphStudioValidator.Validate(withFuture, forActiveSimulationPublication: false);
        Assert.False(draftReport.HasErrors);
        Assert.True(draftReport.RequiresDeveloperReview);
        Assert.Contains(draftReport.Issues, i => i.Severity == GraphValidationSeverity.Warning && i.Code == "future-binding-review");

        var publishReport = GraphStudioValidator.Validate(withFuture, forActiveSimulationPublication: true);
        Assert.True(publishReport.HasErrors);
        Assert.Contains(publishReport.Issues, i => i.Severity == GraphValidationSeverity.Error && i.Code == "future-binding-blocked");
    }

    [Fact]
    public void ImpactAnalysis_ReportsAffectedEdgesReferencesMetadataAndSchemaConsumers()
    {
        var sample = TechnologyCatalogGraphBridge.CreateMultiLayerSample();
        var graphId = sample.Graphs[0].Id;

        var nodeImpact = GraphStudioValidator.AnalyzeNodeDeletion(sample, graphId, "mat-superconducting-alloys");
        Assert.True(nodeImpact.HasImpact);
        Assert.Contains("edge-mat-2", nodeImpact.AffectedEdgeIds);
        Assert.Contains("edge-cross-1", nodeImpact.AffectedEdgeIds);
        Assert.Contains("ref:mat-superconducting-alloys@layer-propulsion", nodeImpact.AffectedReferenceIds);

        var mentorImpact = GraphStudioValidator.AnalyzeNodeDeletion(sample, graphId, "mat-vacuum-smelting");
        Assert.Contains("node:mat-superconducting-alloys:primary-mentor-node", mentorImpact.AffectedMetadataOwners);

        var layerImpact = GraphStudioValidator.AnalyzeLayerDeletion(sample, graphId, "layer-metallurgy");
        Assert.Equal(3, layerImpact.AffectedNodeIds.Length);
        Assert.Contains("ref:mat-superconducting-alloys@layer-propulsion", layerImpact.AffectedReferenceIds);

        var schemaImpact = GraphStudioValidator.AnalyzeSchemaElementImpact(sample, "property", "domain-code");
        Assert.True(schemaImpact.HasImpact);
        Assert.Contains("node:mat-vacuum-smelting", schemaImpact.AffectedEntityIds);
        Assert.Contains("node-type:concept", schemaImpact.AffectedEntityIds);
    }

    [Fact]
    public void CommittedGraphFixtures_AreCanonicalValidAndMatchCatalogParity()
    {
        var repoRoot = FindRepoRoot();
        var techFixturePath = Path.Combine(repoRoot, "content", "graphs", "quasar-civilian-tech.graph.json");
        var sampleFixturePath = Path.Combine(repoRoot, "content", "graphs", "sample-multilayer-propulsion.graph.json");

        Assert.True(File.Exists(techFixturePath), $"Expected committed fixture at '{techFixturePath}'.");
        Assert.True(File.Exists(sampleFixturePath), $"Expected committed fixture at '{sampleFixturePath}'.");

        var techJson = File.ReadAllText(techFixturePath).Replace("\r\n", "\n", StringComparison.Ordinal);
        var techDoc = GraphStudioCodec.Deserialize(techJson);
        Assert.Equal(techJson, GraphStudioCodec.Serialize(techDoc));

        var compiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(techDoc);
        Assert.True(compiled.Succeeded);
        Assert.Equal(TechnologyCatalog.Nodes.Length, compiled.Catalog!.Nodes.Length);

        var sampleJson = File.ReadAllText(sampleFixturePath).Replace("\r\n", "\n", StringComparison.Ordinal);
        var sampleDoc = GraphStudioCodec.Deserialize(sampleJson);
        Assert.Equal(sampleJson, GraphStudioCodec.Serialize(sampleDoc));
        Assert.False(GraphStudioValidator.Validate(sampleDoc).HasErrors);
    }

    [Fact]
    public void ReviewRegressions_SchemaDefaultsCompile_MalformedRegexReturnsReport_AndPrereqBindingEnforcesDag()
    {
        // 1. Schema defaults stripped by canonical serialization must still resolve during compilation.
        var exported = TechnologyCatalogGraphBridge.ExportExistingCatalog();
        var updatedProps = exported.Schema.PropertyDefinitions
            .Select(p => p.Id == TechnologyCatalogGraphBridge.PropResearchPoints
                ? p with { DefaultValue = GraphStudioCodec.ToJsonElement(120.0) }
                : p)
            .ToImmutableArray();
        var withDefault = exported with { Schema = exported.Schema with { PropertyDefinitions = updatedProps } };
        var roundTripped = GraphStudioCodec.Deserialize(GraphStudioCodec.Serialize(withDefault));

        // 'deep-drilling' has cost 120, so canonicalization strips it from explicit metadata.
        var deepDrillingNode = roundTripped.Graphs[0].Nodes.Single(n => n.Id == TechnologyCatalog.DeepDrilling);
        Assert.False(deepDrillingNode.Metadata?.ContainsKey(TechnologyCatalogGraphBridge.PropResearchPoints) == true);
        var compiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(roundTripped);
        Assert.True(compiled.Succeeded);
        Assert.Equal(120.0, compiled.Catalog!.GetRequired(TechnologyCatalog.DeepDrilling).ResearchPointsRequired);

        // 2. Malformed regex pattern + text value returns validation issue instead of throwing.
        var sample = TechnologyCatalogGraphBridge.CreateMultiLayerSample();
        var badRegexProps = sample.Schema.PropertyDefinitions
            .Select(p => p.Id == "domain-code"
                ? p with { Constraints = new GraphPropertyConstraints(Pattern: "[unclosed"), DefaultValue = GraphStudioCodec.ToJsonElement("ABC") }
                : p)
            .ToImmutableArray();
        var badRegexDoc = sample with { Schema = sample.Schema with { PropertyDefinitions = badRegexProps } };
        var regexReport = GraphStudioValidator.Validate(badRegexDoc);
        Assert.Contains(regexReport.Issues, i => i.Severity == GraphValidationSeverity.Error && i.Code == "invalid-property-pattern");

        // 3. Edge type bound to tech.prerequisite cannot disable progression or allow cycles.
        var brokenEdgeTypes = exported.Schema.EdgeTypes
            .Select(et => et.Id == TechnologyCatalogGraphBridge.RequiresEdgeTypeId
                ? et with { ParticipatesInProgression = false, AllowCycles = true }
                : et)
            .ToImmutableArray();
        var brokenPrereqDoc = exported with { Schema = exported.Schema with { EdgeTypes = brokenEdgeTypes } };
        var brokenResult = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(brokenPrereqDoc);
        Assert.False(brokenResult.Succeeded);
        Assert.Contains(brokenResult.Validation.Issues, i => i.Code == "invalid-prerequisite-binding-semantics");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Quasar.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate Quasar repository root containing Quasar.slnx.");
    }
}
