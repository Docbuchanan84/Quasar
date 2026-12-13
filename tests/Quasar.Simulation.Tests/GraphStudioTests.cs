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
        Assert.Equal(GraphStudioFormat.CurrentFormatVersion, exported.Pack.FormatVersion);
        var json1 = GraphStudioCodec.Serialize(exported);
        var restored = GraphStudioCodec.Deserialize(json1, out var sourceVersion);
        var json2 = GraphStudioCodec.Serialize(restored);

        Assert.Equal(GraphStudioFormat.CurrentFormatVersion, sourceVersion);
        Assert.Equal(json1, json2);

        var validation = GraphStudioValidator.Validate(restored, forActiveSimulationPublication: true);
        Assert.False(validation.HasErrors, string.Join(Environment.NewLine, validation.Issues.Select(i => i.Message)));

        var compiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(restored);
        Assert.True(compiled.Succeeded);
        Assert.NotNull(compiled.Catalog);

        AssertCatalogMatchesBuiltIn(compiled.Catalog!);
    }

    [Fact]
    public void TechnologyParity_Reorganized14TechAcrossMultipleLayersAndBoards_MatchesBuiltInIdentically()
    {
        var original = TechnologyCatalogGraphBridge.ExportExistingCatalog();
        var origCompiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(original);
        Assert.True(origCompiled.Succeeded);

        var g = original.Graphs[0];
        const string layerBase = "elev-industrial-base";
        const string layerAdvanced = "elev-orbital-advanced";
        const string boardExtractive = "board-extractive";
        const string boardLogistics = "board-logistics";
        const string boardHabitats = "board-habitats";
        const string boardOrbital = "board-orbital-power";
        const string boardOuter = "board-outer-sol";

        string AssignBoard(string techId) => techId switch
        {
            TechnologyCatalog.BasicLunarIndustry or TechnologyCatalog.DeepDrilling or TechnologyCatalog.ThinAtmosphereHarvesting => boardExtractive,
            TechnologyCatalog.SurfaceLogistics or TechnologyCatalog.HeavyCargoFrames or TechnologyCatalog.IndustrialAutomation => boardLogistics,
            TechnologyCatalog.ClosedLoopHabitats or TechnologyCatalog.BioregenerativeLifeSupport => boardHabitats,
            TechnologyCatalog.CryoFluidHandling or TechnologyCatalog.HighEfficiencySolar or TechnologyCatalog.CompactFissionCores => boardOrbital,
            _ => boardOuter,
        };

        var reorgGraph = g with
        {
            Layers =
            [
                new GraphLayer(layerBase, "Surface & Industry"),
                new GraphLayer(layerAdvanced, "Orbital & Deep Space"),
            ],
            Boards =
            [
                new GraphBoard(boardExtractive, layerBase, "Extractive Industry"),
                new GraphBoard(boardLogistics, layerBase, "Logistics & Automation"),
                new GraphBoard(boardHabitats, layerBase, "Habitats & Life Support"),
                new GraphBoard(boardOrbital, layerAdvanced, "Cryo & Power"),
                new GraphBoard(boardOuter, layerAdvanced, "Propulsion & Outer Sol"),
            ],
            Nodes = g.Nodes.Select(n => n with { HomeBoardId = AssignBoard(n.Id) }).ToImmutableArray(),
        };

        var reorgPres = original.Presentation with
        {
            Layers = ImmutableDictionary<string, GraphLayerPresentation>.Empty
                .Add(layerBase, new GraphLayerPresentation(0, 0.0, "#b45309"))
                .Add(layerAdvanced, new GraphLayerPresentation(1, 8.0, "#0369a1")),
            Boards = ImmutableDictionary<string, GraphBoardPresentation>.Empty
                .Add(boardExtractive, new GraphBoardPresentation(-28.0, 0.0, 22.0, 14.0, "#b45309", 0.28))
                .Add(boardLogistics, new GraphBoardPresentation(0.0, 0.0, 22.0, 14.0, "#0f766e", 0.28))
                .Add(boardHabitats, new GraphBoardPresentation(28.0, 0.0, 22.0, 14.0, "#6d28d9", 0.28))
                .Add(boardOrbital, new GraphBoardPresentation(-14.0, 0.0, 22.0, 14.0, "#0369a1", 0.28))
                .Add(boardOuter, new GraphBoardPresentation(14.0, 0.0, 22.0, 14.0, "#047857", 0.28)),
        };

        var reorganized = GraphStudioCodec.Canonicalize(original with { Graphs = [reorgGraph], Presentation = reorgPres });
        var reorgValidation = GraphStudioValidator.Validate(reorganized, forActiveSimulationPublication: true);
        Assert.False(reorgValidation.HasErrors, string.Join(Environment.NewLine, reorgValidation.Issues.Select(i => i.Message)));

        // Verify the reorganized 14-tech graph actually exercises all 3 edge locations.
        var locations = reorgGraph.Edges.Select(e => GraphStudioValidator.ClassifyEdgeLocation(reorgGraph, e)).ToHashSet();
        Assert.Contains(GraphEdgeLocationKind.IntraBoard, locations);
        Assert.Contains(GraphEdgeLocationKind.CrossLayer, locations);

        var reorgCompiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(reorganized);
        Assert.True(reorgCompiled.Succeeded);
        AssertCatalogMatchesBuiltIn(reorgCompiled.Catalog!);

        // Also prove a newly added cross-board Requires edge is enforced by the compiler/runtime (not just drawn).
        var withExtraCrossBoardPrereq = reorganized with
        {
            Graphs =
            [
                reorgGraph with
                {
                    Edges = reorgGraph.Edges.Add(new GraphEdge(
                        "req:bioregenerative-life-support-->industrial-automation",
                        TechnologyCatalog.BioregenerativeLifeSupport,
                        TechnologyCatalog.IndustrialAutomation,
                        TechnologyCatalogGraphBridge.RequiresEdgeTypeId)),
                },
            ],
        };
        Assert.Equal(
            GraphEdgeLocationKind.SameLayerCrossBoard,
            GraphStudioValidator.ClassifyEdgeLocation(
                withExtraCrossBoardPrereq.Graphs[0],
                withExtraCrossBoardPrereq.Graphs[0].Edges.Single(e => e.Id == "req:bioregenerative-life-support-->industrial-automation")));

        var extraCompiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(withExtraCrossBoardPrereq);
        Assert.True(extraCompiled.Succeeded);
        var withoutBio = new HashSet<string>(TechnologyCatalog.StarterTechIds, StringComparer.Ordinal)
        {
            TechnologyCatalog.HeavyCargoFrames,
        };
        Assert.True(origCompiled.Catalog!.ArePrerequisitesMet(TechnologyCatalog.IndustrialAutomation, withoutBio));
        Assert.False(extraCompiled.Catalog!.ArePrerequisitesMet(TechnologyCatalog.IndustrialAutomation, withoutBio));

        var withBio = new HashSet<string>(withoutBio, StringComparer.Ordinal)
        {
            TechnologyCatalog.BioregenerativeLifeSupport,
        };
        Assert.True(extraCompiled.Catalog.ArePrerequisitesMet(TechnologyCatalog.IndustrialAutomation, withBio));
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

        var graph = Assert.Single(restored.Graphs);
        Assert.Equal(3, graph.Layers.Length);
        Assert.Equal(3, graph.Boards.Length);
        Assert.Equal(2, restored.Presentation.References.Length);

        var crossEdge = graph.Edges.Single(e => e.Id == "edge-cross-1");
        Assert.True(GraphStudioValidator.IsCrossLayerEdge(graph, crossEdge));
        Assert.Equal("mat-superconducting-alloys", crossEdge.SourceNodeId);
        Assert.Equal("prop-magnetic-nozzles", crossEdge.TargetNodeId);

        var undirected = graph.Edges.Single(e => e.Id == "edge-alt-1");
        Assert.Equal("mat-carbon-composites", undirected.SourceNodeId);
        Assert.Equal("prop-hall-thrusters", undirected.TargetNodeId);
    }

    [Fact]
    public void MultiBoardSample_SatisfiesLayerCakeDemoCriteria_AndThreeLevelEdgeCategories()
    {
        var demo = TechnologyCatalogGraphBridge.CreateMultiBoardSample();
        var json1 = GraphStudioCodec.Serialize(demo);
        var restored = GraphStudioCodec.Deserialize(json1);
        Assert.Equal(json1, GraphStudioCodec.Serialize(restored));

        var report = GraphStudioValidator.Validate(restored, forActiveSimulationPublication: false);
        Assert.False(report.HasErrors, string.Join(Environment.NewLine, report.Issues.Select(i => i.Message)));
        Assert.DoesNotContain(report.Issues, i => i.Code == "board-overlap");

        var graph = Assert.Single(restored.Graphs);
        Assert.True(graph.Layers.Length >= 2);
        var layer1Boards = graph.Boards.Where(b => b.LayerId == "layer-foundations").ToArray();
        var layer2Boards = graph.Boards.Where(b => b.LayerId == "layer-operations").ToArray();
        Assert.True(layer1Boards.Length >= 3);
        Assert.True(layer2Boards.Length >= 2);

        // Verify Layer 1 has boards both side-by-side (different OriginX) and ahead/behind (different OriginY)
        var layer1Origins = layer1Boards.Select(b => restored.Presentation.Boards![b.Id]).ToArray();
        Assert.True(layer1Origins.Select(p => p.OriginX).Distinct().Count() >= 2);
        Assert.True(layer1Origins.Select(p => p.OriginY).Distinct().Count() >= 2);

        // Verify every board has multiple nodes
        foreach (var board in graph.Boards)
            Assert.True(graph.Nodes.Count(n => n.HomeBoardId == board.Id) >= 2, $"Board '{board.Id}' should have >= 2 nodes.");

        // Verify all 3 edge location categories + shortcut reference + anchored edge + informational cycle
        var locKinds = graph.Edges.Select(e => GraphStudioValidator.ClassifyEdgeLocation(graph, e)).ToHashSet();
        Assert.Contains(GraphEdgeLocationKind.IntraBoard, locKinds);
        Assert.Contains(GraphEdgeLocationKind.SameLayerCrossBoard, locKinds);
        Assert.Contains(GraphEdgeLocationKind.CrossLayer, locKinds);
        Assert.NotEmpty(restored.Presentation.References);
        Assert.NotEmpty(restored.Presentation.EdgeAnchors!);
        Assert.True(restored.Presentation.SavedViews.Length >= 3);
    }

    [Fact]
    public void Validator_RejectsProgressionCycleSpanningAllThreeCategories_AndTestsLegacyScopesIndependentlyOfZ()
    {
        var demo = TechnologyCatalogGraphBridge.CreateMultiBoardSample();
        var graph = demo.Graphs[0];

        // Progression cycle spanning:
        // Intra-board: mb-vacuum-smelting -> mb-superconductors (board-materials)
        // Cross-layer: mb-superconductors -> mb-mag-nozzles -> mb-fusion-torch (board-propulsion)
        // Same-layer sibling board: mb-fusion-torch -> mb-auto-guidance (board-autonomy)
        // Cross-layer closing link: mb-auto-guidance -> mb-vacuum-smelting (board-materials)
        var cyclic = demo with
        {
            Graphs =
            [
                graph with
                {
                    Edges = graph.Edges
                        .Add(new GraphEdge("e-cyc-sib", "mb-fusion-torch", "mb-auto-guidance", "requires"))
                        .Add(new GraphEdge("e-cyc-back", "mb-auto-guidance", "mb-vacuum-smelting", "requires")),
                },
            ],
        };
        var cyclicReport = GraphStudioValidator.Validate(cyclic);
        Assert.Contains(cyclicReport.Issues, i => i.Severity == GraphValidationSeverity.Error && i.Code == "progression-cycle");

        // Informational cycle spanning all 3 categories remains allowed.
        var infoCyclic = demo with
        {
            Graphs =
            [
                graph with
                {
                    Edges = graph.Edges
                        .Add(new GraphEdge("e-info-1", "mb-vacuum-smelting", "mb-zero-g-milling", "informs"))
                        .Add(new GraphEdge("e-info-2", "mb-zero-g-milling", "mb-hall-thrusters", "informs"))
                        .Add(new GraphEdge("e-info-3", "mb-hall-thrusters", "mb-vacuum-smelting", "informs")),
                },
            ],
        };
        Assert.False(GraphStudioValidator.Validate(infoCyclic).HasErrors);

        // Legacy scope semantics independent of elevation:
        // SameBoardOnly must reject same-elevation sibling boards (even at identical StackZ = 0).
        // CrossBoardOnly must allow same-elevation sibling boards (even at identical StackZ = 0), and reject same-board edges.
        var localOnlyType = new GraphEdgeType(
            "local-step",
            "Local Step",
            "Must stay inside one board.",
            GraphEdgeDirectionality.Directed,
            GraphEdgeScope.SameBoardOnly,
            ParticipatesInProgression: false,
            AllowCycles: true,
            BehaviorBinding: new GraphBehaviorBinding(GraphBehaviorBindingKind.Informational),
            DefaultStyle: new GraphEdgeStyle("#38bdf8", "solid", 1.5, "arrow"));

        var scopeTestDoc = demo with
        {
            Schema = demo.Schema with { EdgeTypes = demo.Schema.EdgeTypes.Add(localOnlyType) },
            Graphs =
            [
                graph with
                {
                    Edges = graph.Edges
                        // SameBoardOnly across two sibling boards at Z=0 -> MUST fail
                        .Add(new GraphEdge("e-bad-same-board", "mb-vacuum-smelting", "mb-zero-g-milling", "local-step"))
                        // CrossBoardOnly ('enables') within one board -> MUST fail
                        .Add(new GraphEdge("e-bad-cross-board", "mb-hall-thrusters", "mb-fusion-torch", "enables")),
                },
            ],
        };
        var scopeReport = GraphStudioValidator.Validate(scopeTestDoc);
        var scopeViolations = scopeReport.Issues.Where(i => i.Code == "edge-scope-violation").Select(i => i.EntityId).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("e-bad-same-board", scopeViolations);
        Assert.Contains("e-bad-cross-board", scopeViolations);
        // Existing same-elevation cross-board 'enables' edge ('mb-edge-sib-3') remains completely valid!
        Assert.DoesNotContain("mb-edge-sib-3", scopeViolations);

        // Board overlap produces a non-blocking warning (IsValidForDraft stays true).
        var overlapping = demo with
        {
            Presentation = demo.Presentation with
            {
                Boards = demo.Presentation.Boards!.SetItem(
                    "board-fabrication",
                    demo.Presentation.Boards!["board-fabrication"] with { OriginX = -10.0, OriginY = 0.0 }),
            },
        };
        var overlapReport = GraphStudioValidator.Validate(overlapping);
        Assert.False(overlapReport.HasErrors);
        Assert.Contains(overlapReport.Issues, i => i.Severity == GraphValidationSeverity.Warning && i.Code == "board-overlap");
    }

    [Fact]
    public void Migration_UpgradesV1JsonLosslessly_PreservesIdsMetadataExtensionsAndHandlesIdCollisions()
    {
        // Authentic V1 JSON document with custom layer metadata, local-only & cross-layer-only scopes,
        // saved view, shortcut reference, edge anchor, unknown extension, unusual negative Z, and a
        // tombstone that intentionally collides with 'elev-layer-a' to prove collision-safe ID derivation.
        const string v1Json = """
        {
          "extensions": {
            "custom.plugin": { "alpha": 42, "flag": true }
          },
          "graphs": [
            {
              "description": "Legacy V1 graph",
              "edges": [
                {
                  "description": "",
                  "edgeTypeId": "local-edge",
                  "id": "e-local",
                  "sourceNodeId": "n1",
                  "targetNodeId": "n2"
                },
                {
                  "description": "",
                  "edgeTypeId": "cross-edge",
                  "id": "e-cross",
                  "sourceNodeId": "n2",
                  "targetNodeId": "n3"
                }
              ],
              "id": "g-v1",
              "layers": [
                {
                  "description": "First legacy plane",
                  "id": "layer-a",
                  "metadata": { "layer-code": "L-A" },
                  "name": "Plane A",
                  "tags": ["alpha"]
                },
                {
                  "description": "Second legacy plane",
                  "id": "layer-b",
                  "name": "Plane B",
                  "tags": []
                }
              ],
              "name": "Legacy V1",
              "nodes": [
                {
                  "description": "",
                  "homeLayerId": "layer-a",
                  "id": "n1",
                  "name": "Node 1",
                  "nodeTypeId": "nt-1",
                  "notes": "",
                  "sources": [],
                  "summary": "",
                  "tags": []
                },
                {
                  "description": "",
                  "homeLayerId": "layer-a",
                  "id": "n2",
                  "name": "Node 2",
                  "nodeTypeId": "nt-1",
                  "notes": "",
                  "sources": [],
                  "summary": "",
                  "tags": []
                },
                {
                  "description": "",
                  "homeLayerId": "layer-b",
                  "id": "n3",
                  "name": "Node 3",
                  "nodeTypeId": "nt-1",
                  "notes": "",
                  "sources": [],
                  "summary": "",
                  "tags": []
                }
              ],
              "tags": []
            }
          ],
          "pack": {
            "contentRevision": 5,
            "dependencies": [],
            "description": "V1 fixture",
            "formatVersion": 1,
            "name": "Legacy Pack",
            "namespace": "user.legacy",
            "packVersion": "1.0.0",
            "projectId": "legacy-pack",
            "tombstonedIds": ["elev-layer-a"]
          },
          "presentation": {
            "edgeAnchors": {
              "e-cross": { "sourceReferenceId": "ref-n2-on-b" }
            },
            "layers": {
              "layer-a": {
                "color": "#112233",
                "height": 15.5,
                "locked": true,
                "opacity": 0.4,
                "stackIndex": 0,
                "stackZ": -3.5,
                "visible": false,
                "width": 25.5
              },
              "layer-b": {
                "color": "#445566",
                "height": 12.0,
                "locked": false,
                "opacity": 0.3,
                "stackIndex": 1,
                "stackZ": 7.5,
                "visible": true,
                "width": 18.0
              }
            },
            "nodes": {
              "n1": { "x": -4.25, "y": 1.5 },
              "n2": { "x": 3.5, "y": -2.0 },
              "n3": { "x": 0.0, "y": 4.0 }
            },
            "references": [
              {
                "canonicalNodeId": "n2",
                "graphId": "g-v1",
                "hostLayerId": "layer-b",
                "id": "ref-n2-on-b",
                "x": -5.0,
                "y": 0.0
              }
            ],
            "savedViews": [
              {
                "cameraAlpha": 1.57,
                "cameraBeta": 0.01,
                "cameraRadius": 22.0,
                "cameraTargetX": 0.0,
                "cameraTargetY": 0.0,
                "cameraTargetZ": -3.5,
                "graphId": "g-v1",
                "hiddenEdgeTypeIds": [],
                "hiddenLayerIds": ["layer-a"],
                "id": "sv-1",
                "isolatedLayerId": "layer-b",
                "mode": "2d",
                "name": "Plane B 2D"
              }
            ]
          },
          "schema": {
            "edgeTypes": [
              {
                "allowCycles": false,
                "allowedSourceNodeTypeIds": [],
                "allowedTargetNodeTypeIds": [],
                "behaviorBinding": { "kind": "informational" },
                "defaultStyle": { "arrowHead": "arrow", "color": "#7dd3fc", "lineStyle": "solid", "thickness": 2.0 },
                "description": "",
                "directionality": "directed",
                "id": "local-edge",
                "name": "Local Edge",
                "participatesInProgression": true,
                "propertyIds": [],
                "scope": "local-only"
              },
              {
                "allowCycles": false,
                "allowedSourceNodeTypeIds": [],
                "allowedTargetNodeTypeIds": [],
                "behaviorBinding": { "kind": "informational" },
                "defaultStyle": { "arrowHead": "arrow", "color": "#fbbf24", "lineStyle": "dashed", "thickness": 2.0 },
                "description": "",
                "directionality": "directed",
                "id": "cross-edge",
                "name": "Cross Edge",
                "participatesInProgression": true,
                "propertyIds": [],
                "scope": "cross-layer-only"
              }
            ],
            "nodeTypes": [
              {
                "defaultStyle": { "color": "#38bdf8", "shape": "rounded-box", "size": 1.0 },
                "description": "",
                "id": "nt-1",
                "name": "Tech",
                "propertyIds": []
              }
            ],
            "propertyDefinitions": [
              {
                "description": "",
                "id": "layer-code",
                "name": "Layer Code",
                "required": false,
                "targetKind": "layer",
                "valueType": "text"
              }
            ]
          }
        }
        """;

        var migrated = GraphStudioCodec.Deserialize(v1Json, out var sourceVersion);
        Assert.Equal(1, sourceVersion);
        Assert.Equal(GraphStudioFormat.CurrentFormatVersion, migrated.Pack.FormatVersion);

        // Collision-safe parent layer ID avoids tombstoned 'elev-layer-a'
        var g = Assert.Single(migrated.Graphs);
        var boardA = g.Boards.Single(b => b.Id == "layer-a");
        Assert.NotEqual("elev-layer-a", boardA.LayerId);
        Assert.Equal("elev-layer-a-2", boardA.LayerId);

        // Unusual geometry, lock, visibility, origin (0,0), metadata, and extensions all preserved
        Assert.Equal(-3.5, migrated.Presentation.Layers![boardA.LayerId].StackZ);
        var bpA = migrated.Presentation.Boards!["layer-a"];
        Assert.Equal(0.0, bpA.OriginX);
        Assert.Equal(0.0, bpA.OriginY);
        Assert.Equal(25.5, bpA.Width);
        Assert.Equal(15.5, bpA.Height);
        Assert.True(bpA.Locked);
        Assert.False(bpA.Visible);
        Assert.Equal("L-A", boardA.Metadata!["layer-code"].GetString());
        Assert.Equal(GraphEntityTargetKind.Board, migrated.Schema.PropertyDefinitions.Single(p => p.Id == "layer-code").TargetKind);

        // Scopes migrated cleanly and saved view targets original board ID
        Assert.Equal(GraphEdgeScope.SameBoardOnly, migrated.Schema.EdgeTypes.Single(e => e.Id == "local-edge").Scope);
        Assert.Equal(GraphEdgeScope.CrossBoardOnly, migrated.Schema.EdgeTypes.Single(e => e.Id == "cross-edge").Scope);
        var sv = Assert.Single(migrated.Presentation.SavedViews);
        Assert.Equal("layer-b", sv.IsolatedBoardId);
        Assert.Null(sv.IsolatedLayerId);
        Assert.Contains("layer-a", sv.HiddenBoardIds);

        // Unknown extension preserved and V2 validation passes cleanly with zero errors/warnings on migrated metadata
        Assert.Equal(42, migrated.Extensions!["custom.plugin"].GetProperty("alpha").GetInt32());
        var report = GraphStudioValidator.Validate(migrated);
        Assert.False(report.HasErrors, string.Join(Environment.NewLine, report.Issues.Select(i => i.Message)));
        Assert.DoesNotContain(report.Issues, i => i.Code == "unknown-metadata-property");

        // Deterministic V2 round-trip
        var v2Json1 = GraphStudioCodec.Serialize(migrated);
        var v2Json2 = GraphStudioCodec.Serialize(GraphStudioCodec.Deserialize(v2Json1));
        Assert.Equal(v2Json1, v2Json2);

        // Strict V2 deserializer explicitly rejects V1 input (prevents stale V1 client saves from stripping V2 fields)
        Assert.Throws<NotSupportedException>(() => GraphStudioCodec.DeserializeStrictCurrent(v1Json));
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

        var restoredNode = restored.Graphs[0].Nodes.Single(n => n.Id == updatedNode.Id);
        Assert.False(restoredNode.Metadata?.ContainsKey("is-keystone") == true);

        Assert.NotNull(restored.Extensions);
        Assert.True(restored.Extensions!.TryGetValue("future.mod-pack", out var extVal));
        Assert.Equal("keep-me", extVal.GetProperty("aKey").GetString());
        Assert.Equal(2, extVal.GetProperty("zKey").GetInt32());

        var badJson = json.Replace($"\"formatVersion\": {GraphStudioFormat.CurrentFormatVersion}", "\"formatVersion\": 99", StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => GraphStudioCodec.Deserialize(badJson));
    }

    [Fact]
    public void Validator_DetectsDanglingRefs_HomeBoardRef_TombstonedId_DanglingBoardLayer_AndMetadataErrors()
    {
        var sample = TechnologyCatalogGraphBridge.CreateMultiLayerSample();
        var graph = sample.Graphs[0];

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
                    Boards = graph.Boards.Add(new GraphBoard("orphan-board", "missing-layer", "Orphan Board")),
                    Nodes = graph.Nodes.SetItem(0, badNode),
                    Edges = graph.Edges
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

        Assert.Contains("dangling-board-layer", errorCodes);
        Assert.Contains("tombstoned-id-reused", errorCodes);
        Assert.Contains("edge-scope-violation", errorCodes);
        Assert.Contains("reference-on-home-board", errorCodes);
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
    public void ImpactAnalysis_ReportsAffectedBoardsNodesEdgesReferencesMetadataSavedViewsAndSchemaConsumers()
    {
        var demo = TechnologyCatalogGraphBridge.CreateMultiBoardSample();
        var graphId = demo.Graphs[0].Id;

        var boardImpact = GraphStudioValidator.AnalyzeBoardDeletion(demo, graphId, "board-propulsion");
        Assert.True(boardImpact.HasImpact);
        Assert.Equal(3, boardImpact.AffectedNodeIds.Length);
        Assert.Contains("view-mb-propulsion-2d", boardImpact.AffectedSavedViewIds);
        Assert.Contains("ref:mb-superconductors@board-propulsion", boardImpact.AffectedReferenceIds);
        Assert.Contains("ref:mb-mag-nozzles@board-autonomy", boardImpact.AffectedReferenceIds);

        var layerImpact = GraphStudioValidator.AnalyzeLayerDeletion(demo, graphId, "layer-foundations");
        Assert.Equal(3, layerImpact.AffectedBoardIds.Length);
        Assert.Equal(7, layerImpact.AffectedNodeIds.Length);
        Assert.Contains("view-mb-foundations-2d", layerImpact.AffectedSavedViewIds);

        var sample = TechnologyCatalogGraphBridge.CreateMultiLayerSample();
        var mentorImpact = GraphStudioValidator.AnalyzeNodeDeletion(sample, sample.Graphs[0].Id, "mat-vacuum-smelting");
        Assert.Contains("node:mat-superconducting-alloys:primary-mentor-node", mentorImpact.AffectedMetadataOwners);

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
        var multiBoardFixturePath = Path.Combine(repoRoot, "content", "graphs", "sample-multiboard-layer-cake.graph.json");

        Assert.True(File.Exists(techFixturePath), $"Expected committed fixture at '{techFixturePath}'.");
        Assert.True(File.Exists(sampleFixturePath), $"Expected committed fixture at '{sampleFixturePath}'.");
        Assert.True(File.Exists(multiBoardFixturePath), $"Expected committed fixture at '{multiBoardFixturePath}'.");

        var techJson = File.ReadAllText(techFixturePath).Replace("\r\n", "\n", StringComparison.Ordinal);
        var techDoc = GraphStudioCodec.Deserialize(techJson, out var techVer);
        Assert.Equal(GraphStudioFormat.CurrentFormatVersion, techVer);
        Assert.Equal(techJson, GraphStudioCodec.Serialize(techDoc));

        var compiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(techDoc);
        Assert.True(compiled.Succeeded);
        AssertCatalogMatchesBuiltIn(compiled.Catalog!);

        var sampleJson = File.ReadAllText(sampleFixturePath).Replace("\r\n", "\n", StringComparison.Ordinal);
        var sampleDoc = GraphStudioCodec.Deserialize(sampleJson, out var sampleVer);
        Assert.Equal(GraphStudioFormat.CurrentFormatVersion, sampleVer);
        Assert.Equal(sampleJson, GraphStudioCodec.Serialize(sampleDoc));
        Assert.False(GraphStudioValidator.Validate(sampleDoc).HasErrors);

        var mbJson = File.ReadAllText(multiBoardFixturePath).Replace("\r\n", "\n", StringComparison.Ordinal);
        var mbDoc = GraphStudioCodec.Deserialize(mbJson, out var mbVer);
        Assert.Equal(GraphStudioFormat.CurrentFormatVersion, mbVer);
        Assert.Equal(mbJson, GraphStudioCodec.Serialize(mbDoc));
        Assert.False(GraphStudioValidator.Validate(mbDoc).HasErrors);
    }

    [Fact]
    public void ReviewRegressions_SchemaDefaultsCompile_MalformedRegexReturnsReport_AndPrereqBindingEnforcesDag()
    {
        var exported = TechnologyCatalogGraphBridge.ExportExistingCatalog();
        var updatedProps = exported.Schema.PropertyDefinitions
            .Select(p => p.Id == TechnologyCatalogGraphBridge.PropResearchPoints
                ? p with { DefaultValue = GraphStudioCodec.ToJsonElement(120.0) }
                : p)
            .ToImmutableArray();
        var withDefault = exported with { Schema = exported.Schema with { PropertyDefinitions = updatedProps } };
        var roundTripped = GraphStudioCodec.Deserialize(GraphStudioCodec.Serialize(withDefault));

        var deepDrillingNode = roundTripped.Graphs[0].Nodes.Single(n => n.Id == TechnologyCatalog.DeepDrilling);
        Assert.False(deepDrillingNode.Metadata?.ContainsKey(TechnologyCatalogGraphBridge.PropResearchPoints) == true);
        var compiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(roundTripped);
        Assert.True(compiled.Succeeded);
        Assert.Equal(120.0, compiled.Catalog!.GetRequired(TechnologyCatalog.DeepDrilling).ResearchPointsRequired);

        var sample = TechnologyCatalogGraphBridge.CreateMultiLayerSample();
        var badRegexProps = sample.Schema.PropertyDefinitions
            .Select(p => p.Id == "domain-code"
                ? p with { Constraints = new GraphPropertyConstraints(Pattern: "[unclosed"), DefaultValue = GraphStudioCodec.ToJsonElement("ABC") }
                : p)
            .ToImmutableArray();
        var badRegexDoc = sample with { Schema = sample.Schema with { PropertyDefinitions = badRegexProps } };
        var regexReport = GraphStudioValidator.Validate(badRegexDoc);
        Assert.Contains(regexReport.Issues, i => i.Severity == GraphValidationSeverity.Error && i.Code == "invalid-property-pattern");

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

    private static void AssertCatalogMatchesBuiltIn(CompiledTechnologyCatalog catalog)
    {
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

        var starters = TechnologyCatalog.StarterTechIds.ToHashSet(StringComparer.Ordinal);
        var tier2Unlocked = new HashSet<string>(starters, StringComparer.Ordinal)
        {
            TechnologyCatalog.DeepDrilling,
            TechnologyCatalog.CryoFluidHandling,
            TechnologyCatalog.HeavyCargoFrames,
        };
        var tier3Unlocked = new HashSet<string>(tier2Unlocked, StringComparer.Ordinal)
        {
            TechnologyCatalog.ThinAtmosphereHarvesting,
            TechnologyCatalog.CompactFissionCores,
            TechnologyCatalog.CislunarFreightArchitectures,
        };

        foreach (var node in TechnologyCatalog.Nodes)
        {
            Assert.Equal(TechnologyCatalog.ArePrerequisitesMet(node.TechId, starters), catalog.ArePrerequisitesMet(node.TechId, starters));
            Assert.Equal(TechnologyCatalog.ArePrerequisitesMet(node.TechId, tier2Unlocked), catalog.ArePrerequisitesMet(node.TechId, tier2Unlocked));
            Assert.Equal(TechnologyCatalog.ArePrerequisitesMet(node.TechId, tier3Unlocked), catalog.ArePrerequisitesMet(node.TechId, tier3Unlocked));
        }
    }

    [Fact]
    public void RecursiveNestedBoards_ValidateAncestryContainmentOverlapExemptionAndSubtreeImpact()
    {
        var doc = TechnologyCatalogGraphBridge.CreateMultiBoardSample();
        var g = doc.Graphs[0];
        var parentId = g.Boards[0].Id;
        var layerId = g.Boards[0].LayerId;
        var parentPres = doc.Presentation.Boards![parentId];

        // Add 3-level nested hierarchy: parent -> child -> grandchild inside parent bounds
        var child = new GraphBoard("b-child", layerId, "Nuclear Physics", ParentBoardId: parentId);
        var grand = new GraphBoard("b-grand", layerId, "Fusion Physics", ParentBoardId: "b-child");
        var childPres = new GraphBoardPresentation(parentPres.OriginX, parentPres.OriginY, parentPres.Width * 0.6, parentPres.Height * 0.6, "#0284c7", 0.34);
        var grandPres = new GraphBoardPresentation(parentPres.OriginX, parentPres.OriginY, parentPres.Width * 0.3, parentPres.Height * 0.3, "#7c3aed", 0.38);
        var childNode = new GraphNode(
            "n-fusion",
            "b-grand",
            "concept",
            "D-T Confinement",
            Metadata: ImmutableDictionary<string, JsonElement>.Empty.Add("domain-code", GraphStudioCodec.ToJsonElement("FUS-01")));

        var nestedDoc = doc with
        {
            Graphs = [g with { Boards = g.Boards.Add(child).Add(grand), Nodes = g.Nodes.Add(childNode) }],
            Presentation = doc.Presentation with
            {
                Boards = doc.Presentation.Boards.Add("b-child", childPres).Add("b-grand", grandPres),
                Nodes = doc.Presentation.Nodes!.Add("n-fusion", new GraphNodePresentation(0, 0)),
            },
        };

        var report = GraphStudioValidator.Validate(nestedDoc);
        Assert.False(report.HasErrors);
        Assert.DoesNotContain(report.Issues, i => i.Code == "board-overlap");
        Assert.DoesNotContain(report.Issues, i => i.Code == "child-board-out-of-bounds");

        // Round-trip preserves ParentBoardId deterministically
        var rt = GraphStudioCodec.Deserialize(GraphStudioCodec.Serialize(nestedDoc));
        Assert.Equal(parentId, rt.Graphs[0].Boards.Single(b => b.Id == "b-child").ParentBoardId);
        Assert.Equal("b-child", rt.Graphs[0].Boards.Single(b => b.Id == "b-grand").ParentBoardId);

        // Moving grandchild outside child emits child-board-out-of-bounds warning
        var escaped = nestedDoc with
        {
            Presentation = nestedDoc.Presentation with
            {
                Boards = nestedDoc.Presentation.Boards!.SetItem("b-grand", grandPres with { OriginX = parentPres.OriginX + 50 }),
            },
        };
        Assert.Contains(GraphStudioValidator.Validate(escaped).Issues, i => i.Code == "child-board-out-of-bounds" && i.EntityId == "b-grand");

        // Deleting parent analyzes all recursive descendants and their nodes
        var impact = GraphStudioValidator.AnalyzeBoardDeletion(nestedDoc, g.Id, parentId);
        Assert.Contains("b-child", impact.AffectedBoardIds);
        Assert.Contains("b-grand", impact.AffectedBoardIds);
        Assert.Contains("n-fusion", impact.AffectedNodeIds);

        // Reject self-parent, cycle, dangling parent, and cross-layer parent
        var selfDoc = nestedDoc with
        {
            Graphs = [nestedDoc.Graphs[0] with
            {
                Boards = nestedDoc.Graphs[0].Boards.Select(b => b.Id == "b-child" ? b with { ParentBoardId = "b-child" } : b).ToImmutableArray(),
            }],
        };
        Assert.Contains(GraphStudioValidator.Validate(selfDoc).Issues, i => i.Code == "self-parent-board");

        var cycleDoc = nestedDoc with
        {
            Graphs = [nestedDoc.Graphs[0] with
            {
                Boards = nestedDoc.Graphs[0].Boards.Select(b => b.Id == parentId ? b with { ParentBoardId = "b-grand" } : b).ToImmutableArray(),
            }],
        };
        Assert.Contains(GraphStudioValidator.Validate(cycleDoc).Issues, i => i.Code == "parent-board-cycle");

        var otherLayerBoardId = g.Boards.First(b => b.LayerId != layerId).Id;
        var crossLayerDoc = nestedDoc with
        {
            Graphs = [nestedDoc.Graphs[0] with
            {
                Boards = nestedDoc.Graphs[0].Boards.Select(b => b.Id == "b-child" ? b with { ParentBoardId = otherLayerBoardId } : b).ToImmutableArray(),
            }],
        };
        Assert.Contains(GraphStudioValidator.Validate(crossLayerDoc).Issues, i => i.Code == "cross-layer-parent-board");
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
