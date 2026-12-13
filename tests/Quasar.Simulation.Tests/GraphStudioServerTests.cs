using System.Collections.Immutable;
using Microsoft.Data.Sqlite;
using Quasar.Server.GraphStudio;
using Quasar.Simulation;
using Quasar.Simulation.Graphs;

namespace Quasar.Simulation.Tests;

public sealed class GraphStudioServerTests : IDisposable
{
    private readonly string tempDir;

    public GraphStudioServerTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "quasar-graph-studio-tests-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(tempDir);
    }

    public void Dispose()
    {
        TechnologyCatalog.ResetToBuiltIn();
        try { Directory.Delete(tempDir, recursive: true); } catch { /* best-effort cleanup */ }
    }

    [Fact]
    public void Store_PersistsAcrossRestart_EnforcesOptimisticConcurrency_ExposesSemanticAndLayoutDiffs_AndRestoresRevisions()
    {
        var store1 = new GraphStudioStore(tempDir);
        store1.EnsureSeededDefaults();

        var initialList = store1.ListProjects();
        Assert.Contains(initialList, p => p.ProjectId == TechnologyCatalogGraphBridge.CivilianTechProjectId);
        Assert.Contains(initialList, p => p.ProjectId == "sample-multilayer-propulsion");
        Assert.Contains(initialList, p => p.ProjectId == "sample-multiboard-layer-cake" && p.LayerCount == 2 && p.BoardCount == 5);

        var created = store1.CreateProject("sample-multiboard", "My Layer Cake");
        var staleToken = created.RevisionToken;

        // 1. Layout-only edit: move board OriginX without changing semantic structure
        var revBeforeLayout = store1.CreateRevision(created.Document.Pack.ProjectId, "Before Layout Move");
        var boardId = "board-fabrication";
        var movedLayoutDoc = created.Document with
        {
            Presentation = created.Document.Presentation with
            {
                Boards = created.Document.Presentation.Boards!.SetItem(
                    boardId,
                    created.Document.Presentation.Boards![boardId] with { OriginX = 22.0 }),
            },
        };
        var savedLayout = store1.SaveDraft(created.Document.Pack.ProjectId, movedLayoutDoc, staleToken);
        Assert.NotEqual(staleToken, savedLayout.RevisionToken);

        var layoutDiff = store1.ComputeDiff(created.Document.Pack.ProjectId, revBeforeLayout.RevisionId, "draft");
        Assert.False(layoutDiff.Identical);
        Assert.True(layoutDiff.Semantic.IsLayoutOnly);
        Assert.Contains($"~ board-layout:{boardId}", layoutDiff.Semantic.LayoutChanges);
        Assert.Empty(layoutDiff.Semantic.ReparentedBoards);

        // Stale write must fail with concurrency conflict and NEVER overwrite newer work
        Assert.Throws<GraphStudioConcurrencyException>(() =>
            store1.SaveDraft(created.Document.Pack.ProjectId, created.Document, staleToken));

        // 2. Semantic membership change: reparent a board and move a node to another board
        var revBeforeReparent = store1.CreateRevision(created.Document.Pack.ProjectId, "Before Reparent");
        var g = savedLayout.Document.Graphs[0];
        var reparentedDoc = savedLayout.Document with
        {
            Graphs =
            [
                g with
                {
                    Boards = g.Boards.Select(b => b.Id == boardId ? b with { LayerId = "layer-operations" } : b).ToImmutableArray(),
                    Nodes = g.Nodes.Select(n => n.Id == "mb-cryo-coolers" ? n with { HomeBoardId = "board-materials" } : n).ToImmutableArray(),
                },
            ],
        };
        var savedReparent = store1.SaveDraft(created.Document.Pack.ProjectId, reparentedDoc, savedLayout.RevisionToken);
        var reparentDiff = store1.ComputeDiff(created.Document.Pack.ProjectId, revBeforeReparent.RevisionId, "draft");
        Assert.False(reparentDiff.Semantic.IsLayoutOnly);
        Assert.Contains($"{boardId}: layer-foundations -> layer-operations", reparentDiff.Semantic.ReparentedBoards);
        Assert.Contains("mb-cryo-coolers: board-cryogenics -> board-materials", reparentDiff.Semantic.MovedNodes);

        // Restart store from disk and verify persistence + non-destructive restore
        var store2 = new GraphStudioStore(tempDir);
        var reloaded = store2.GetProject(created.Document.Pack.ProjectId);
        Assert.NotNull(reloaded);
        Assert.Equal("layer-operations", reloaded!.Document.Graphs[0].Boards.Single(b => b.Id == boardId).LayerId);

        var restored = store2.RestoreRevision(created.Document.Pack.ProjectId, revBeforeReparent.RevisionId, reloaded.RevisionToken);
        Assert.Equal("layer-foundations", restored.Document.Graphs[0].Boards.Single(b => b.Id == boardId).LayerId);
        var allRevs = store2.ListRevisions(created.Document.Pack.ProjectId);
        Assert.Contains(allRevs, r => r.Label.Contains("Auto-backup before restore", StringComparison.Ordinal));
    }

    [Fact]
    public void Store_ReadsLegacyV1DraftAndRevisionsNonDestructively_AndRejectsStaleV1ClientSaves()
    {
        const string legacyV1Json = """
        {
          "graphs": [
            {
              "description": "",
              "edges": [],
              "id": "g1",
              "layers": [
                { "description": "Original V1", "id": "l1", "name": "Legacy One", "tags": [] }
              ],
              "name": "Legacy Graph",
              "nodes": [
                {
                  "description": "",
                  "homeLayerId": "l1",
                  "id": "n1",
                  "name": "Alpha Tech",
                  "nodeTypeId": "t1",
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
            "contentRevision": 1,
            "dependencies": [],
            "description": "Pre-V2 SQLite draft",
            "formatVersion": 1,
            "name": "Legacy SQLite Project",
            "namespace": "user.legacy.sqlite",
            "packVersion": "1.0.0",
            "projectId": "legacy-sqlite",
            "tombstonedIds": []
          },
          "presentation": {
            "edgeAnchors": {},
            "layers": {
              "l1": { "color": "#0369a1", "height": 14, "locked": false, "opacity": 0.3, "stackIndex": 0, "stackZ": 2, "visible": true, "width": 20 }
            },
            "nodes": { "n1": { "x": 1.5, "y": -2.5 } },
            "references": [],
            "savedViews": []
          },
          "schema": {
            "edgeTypes": [],
            "nodeTypes": [
              { "defaultStyle": { "color": "#38bdf8", "shape": "rounded-box", "size": 1 }, "description": "", "id": "t1", "name": "Tech", "propertyIds": [] }
            ],
            "propertyDefinitions": []
          }
        }
        """;

        var store = new GraphStudioStore(tempDir);
        var originalSha = GraphStudioStore.ComputeSha256Hex(legacyV1Json);
        var now = DateTimeOffset.UtcNow.ToString("O");

        // Seed raw V1 rows directly into SQLite just like a pre-upgrade studio.db
        using (var conn = new SqliteConnection($"Data Source={store.DatabasePath};Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO projects(project_id, name, namespace, content_revision, revision_token, updated_utc, draft_json, sha256)
                VALUES ('legacy-sqlite', 'Legacy SQLite Project', 'user.legacy.sqlite', 1, 'r1-legacy', $now, $json, $sha);
                INSERT INTO revisions(revision_id, project_id, sequence, label, note, created_utc, sha256, snapshot_json)
                VALUES ('rev-v1-orig', 'legacy-sqlite', 1, 'V1 Snapshot', 'Pre-upgrade', $now, $sha, $json);
                """;
            cmd.Parameters.AddWithValue("$now", now);
            cmd.Parameters.AddWithValue("$json", legacyV1Json);
            cmd.Parameters.AddWithValue("$sha", originalSha);
            cmd.ExecuteNonQuery();
        }

        // Reading migrates transparently in-memory without throwing
        var loaded = store.GetProject("legacy-sqlite");
        Assert.NotNull(loaded);
        Assert.Equal(GraphStudioFormat.CurrentFormatVersion, loaded!.Document.Pack.FormatVersion);
        Assert.Single(loaded.Document.Graphs[0].Layers);
        Assert.Equal("l1", Assert.Single(loaded.Document.Graphs[0].Boards).Id);

        // Stale V1 client attempting to POST V1 JSON to draft endpoint MUST be rejected without altering stored data
        Assert.Throws<NotSupportedException>(() =>
            store.SaveDraftFromJson("legacy-sqlite", legacyV1Json, loaded.RevisionToken));

        // Stale V1 client echoing pack.formatVersion=2 while stripping presentation.boards MUST also be rejected
        var spoofedV2MissingPresentationBoards = legacyV1Json.Replace("\"formatVersion\": 1", "\"formatVersion\": 2", StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() =>
            store.SaveDraftFromJson("legacy-sqlite", spoofedV2MissingPresentationBoards, loaded.RevisionToken));

        // Save a valid V2 edit (add a second sibling board on the migrated layer)
        var parentLayerId = loaded.Document.Graphs[0].Layers[0].Id;
        var g = loaded.Document.Graphs[0];
        var v2Doc = loaded.Document with
        {
            Graphs = [g with { Boards = g.Boards.Add(new GraphBoard("b2", parentLayerId, "Sibling Board")) }],
            Presentation = loaded.Document.Presentation with
            {
                Boards = loaded.Document.Presentation.Boards!.Add("b2", new GraphBoardPresentation(26, 0, 20, 14, "#047857", 0.28)),
            },
        };
        var savedV2 = store.SaveDraftFromJson("legacy-sqlite", GraphStudioCodec.Serialize(v2Doc), loaded.RevisionToken);
        Assert.Equal(2, savedV2.Document.Graphs[0].Boards.Length);

        // Diff against the pre-change V1 revision reports format upgrade 1 -> 2 and exact semantic board addition
        var diff = store.ComputeDiff("legacy-sqlite", "rev-v1-orig", "draft");
        Assert.Equal(1, diff.FromFormatVersion);
        Assert.Equal(2, diff.ToFormatVersion);
        Assert.Contains("b2", diff.Semantic.AddedBoards);
        Assert.Empty(diff.Semantic.RemovedBoards);

        // Safe restore from pre-change V1 revision succeeds and leaves original V1 revision bytes/hash untouched
        var restored = store.RestoreRevision("legacy-sqlite", "rev-v1-orig", savedV2.RevisionToken);
        Assert.Single(restored.Document.Graphs[0].Boards);
        Assert.Equal("l1", restored.Document.Graphs[0].Boards[0].Id);

        using (var conn = new SqliteConnection($"Data Source={store.DatabasePath};Pooling=False"))
        {
            conn.Open();
            using var checkCmd = conn.CreateCommand();
            checkCmd.CommandText = "SELECT sha256, snapshot_json FROM revisions WHERE revision_id = 'rev-v1-orig';";
            using var r = checkCmd.ExecuteReader();
            Assert.True(r.Read());
            Assert.Equal(originalSha, r.GetString(0));
            Assert.Equal(legacyV1Json, r.GetString(1));
        }
    }

    [Fact]
    public void TechnologyCatalogOverride_AcceptsValidMultiBoardCatalog_EnforcesCrossBoardPrereq_RejectsMissingCore_AndResets()
    {
        try
        {
            var doc = TechnologyCatalogGraphBridge.ExportExistingCatalog();
            var graph = doc.Graphs[0];
            var layerId = graph.Layers[0].Id;

            // Split technologies onto two coplanar sibling boards and add a new cross-board Requires edge
            var splitGraph = graph with
            {
                Boards = graph.Boards.Add(new GraphBoard("board-expansion", layerId, "Expansion Board")),
                Nodes = graph.Nodes.Select(n => n.Id == TechnologyCatalog.DeepDrilling
                    ? n with { Name = "Deep Borehole Mining (Custom)", HomeBoardId = "board-expansion" }
                    : n).ToImmutableArray(),
                Edges = graph.Edges.Add(new GraphEdge(
                    "req:surface-logistics-->deep-drilling",
                    TechnologyCatalog.SurfaceLogistics,
                    TechnologyCatalog.DeepDrilling,
                    TechnologyCatalogGraphBridge.RequiresEdgeTypeId)),
            };
            var editedDoc = doc with
            {
                Graphs = [splitGraph],
                Presentation = doc.Presentation with
                {
                    Boards = doc.Presentation.Boards!.Add("board-expansion", new GraphBoardPresentation(32, 0, 22, 14, "#047857", 0.28)),
                },
            };

            var compiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(editedDoc);
            Assert.True(compiled.Succeeded);
            Assert.True(TechnologyCatalog.TryApplyValidatedOverride(compiled.Catalog!, out var err), err);
            Assert.True(TechnologyCatalog.IsUsingCustomOverride);
            Assert.Equal("Deep Borehole Mining (Custom)", TechnologyCatalog.GetRequired(TechnologyCatalog.DeepDrilling).Name);

            // Prove runtime enforces the newly authored cross-board prerequisite!
            var onlyIndustry = new HashSet<string>(StringComparer.Ordinal) { TechnologyCatalog.BasicLunarIndustry };
            Assert.False(TechnologyCatalog.ArePrerequisitesMet(TechnologyCatalog.DeepDrilling, onlyIndustry));
            var industryAndLogistics = new HashSet<string>(StringComparer.Ordinal)
            {
                TechnologyCatalog.BasicLunarIndustry,
                TechnologyCatalog.SurfaceLogistics,
            };
            Assert.True(TechnologyCatalog.ArePrerequisitesMet(TechnologyCatalog.DeepDrilling, industryAndLogistics));

            // Missing core tech ID must still be rejected to keep EngineeringDesignCatalog safe
            var missingCore = new CompiledTechnologyCatalog(
                compiled.Catalog!.Nodes.Where(n => n.TechId != TechnologyCatalog.DeepDrilling).ToImmutableArray(),
                compiled.Catalog.StarterTechIds,
                "test", "1.0.0", 2);
            Assert.False(TechnologyCatalog.TryApplyValidatedOverride(missingCore, out var missingErr));
            Assert.Contains(TechnologyCatalog.DeepDrilling, missingErr);
        }
        finally
        {
            TechnologyCatalog.ResetToBuiltIn();
        }

        Assert.False(TechnologyCatalog.IsUsingCustomOverride);
        Assert.Equal("Deep Subterranean Drilling", TechnologyCatalog.GetRequired(TechnologyCatalog.DeepDrilling).Name);
    }

    [Fact]
    public async Task GitHubPublisher_EnforcesAllowlist_Idempotency_StaleBaseConflict_V1BaselineDiff_AuthFailure_AndCiPolling()
    {
        var store = new GraphStudioStore(tempDir);
        var created = store.CreateProject("import-existing-tech");
        var projectId = created.Document.Pack.ProjectId;

        var graph = created.Document.Graphs[0];
        var updatedNodes = graph.Nodes.SetItem(0, graph.Nodes[0] with { Summary = "Updated summary for PR test." });
        var saved = store.SaveDraft(projectId, created.Document with { Graphs = [graph with { Nodes = updatedNodes }] }, created.RevisionToken);
        Assert.NotNull(saved);

        Assert.Throws<ArgumentException>(() => GraphStudioGitHubPublisher.ValidateAndBuildTargetPath("../Program.cs"));
        Assert.Throws<ArgumentException>(() => GraphStudioGitHubPublisher.ValidateAndBuildTargetPath(".github/workflows/verify"));
        Assert.Throws<ArgumentException>(() => GraphStudioGitHubPublisher.ValidateAndBuildTargetPath("sub/folder"));
        Assert.Equal("content/graphs/quasar-civilian-tech.graph.json",
            GraphStudioGitHubPublisher.ValidateAndBuildTargetPath("quasar-civilian-tech"));

        // Verify V1 baseline on GitHub main diffs cleanly against V2 draft without false removals
        const string v1MainBaseline = """
        {
          "graphs": [
            {
              "description": "",
              "edges": [],
              "id": "g-main",
              "layers": [{ "description": "", "id": "b-main", "name": "Main", "tags": [] }],
              "name": "Main",
              "nodes": [{ "description": "", "homeLayerId": "b-main", "id": "n-main", "name": "Main Node", "nodeTypeId": "nt", "notes": "", "sources": [], "summary": "", "tags": [] }],
              "tags": []
            }
          ],
          "pack": { "contentRevision": 1, "dependencies": [], "description": "", "formatVersion": 1, "name": "Main Pack", "namespace": "user.main", "packVersion": "1.0.0", "projectId": "main-v1", "tombstonedIds": [] },
          "presentation": { "edgeAnchors": {}, "layers": { "b-main": { "color": "#0369a1", "height": 14, "locked": false, "opacity": 0.3, "stackIndex": 0, "stackZ": 0, "visible": true, "width": 20 } }, "nodes": { "n-main": { "x": 0, "y": 0 } }, "references": [], "savedViews": [] },
          "schema": { "edgeTypes": [], "nodeTypes": [{ "defaultStyle": { "color": "#38bdf8", "shape": "rounded-box", "size": 1 }, "description": "", "id": "nt", "name": "Tech", "propertyIds": [] }], "propertyDefinitions": [] }
        }
        """;
        var importedV1 = store.CreateProject("import-json", importJson: v1MainBaseline);
        var v1Transport = new FakeGitHubTransport
        {
            IsConfigured = true,
            BaseBranchSha = "ccc3333333333333",
            ExistingContent = v1MainBaseline,
        };
        var v1Publisher = new GraphStudioGitHubPublisher(store, v1Transport);
        var v1Preview = await v1Publisher.PreviewAsync(importedV1.Document.Pack.ProjectId, "main-v1", CancellationToken.None);
        Assert.Equal(1, v1Preview.Diff.FromFormatVersion);
        Assert.Equal(2, v1Preview.Diff.ToFormatVersion);
        Assert.Empty(v1Preview.Diff.Semantic.RemovedBoards);
        Assert.Empty(v1Preview.Diff.Semantic.RemovedNodes);

        var mockTransport = new FakeGitHubTransport
        {
            IsConfigured = true,
            BaseBranchSha = "aaa1111111111111",
            ExistingContent = GraphStudioCodec.Serialize(TechnologyCatalogGraphBridge.ExportExistingCatalog()),
        };
        var publisher = new GraphStudioGitHubPublisher(store, mockTransport);

        var preview = await publisher.PreviewAsync(projectId, "quasar-civilian-tech", CancellationToken.None);
        Assert.True(preview.CanSubmit);
        Assert.StartsWith("graph-studio/quasar-civilian-tech-r", preview.ProposedBranchName);
        Assert.Equal("content/graphs/quasar-civilian-tech.graph.json", preview.TargetPath);
        Assert.False(preview.Diff.Identical);

        mockTransport.BaseBranchSha = "bbb2222222222222";
        await Assert.ThrowsAsync<GitHubPublishingConflictException>(() =>
            publisher.SubmitAsync(projectId, "quasar-civilian-tech", preview.BaseSha, null, null, CancellationToken.None));
        Assert.Equal(0, mockTransport.CreatePrCalls);

        var job1 = await publisher.SubmitAsync(projectId, "quasar-civilian-tech", "bbb2222222222222", null, "Test PR notes", CancellationToken.None);
        Assert.Equal("pr-opened", job1.Status);
        Assert.Equal(42, job1.PrNumber);
        Assert.Equal(1, mockTransport.CreatePrCalls);

        var jobRetry = await publisher.SubmitAsync(projectId, "quasar-civilian-tech", "bbb2222222222222", null, "Retry", CancellationToken.None);
        Assert.Equal(job1.JobId, jobRetry.JobId);
        Assert.Equal(1, mockTransport.CreatePrCalls);

        mockTransport.NextStatus = new GitHubPullRequestStatus("open", Merged: false, CiStatus: "success");
        var refreshed = await publisher.RefreshJobAsync(projectId, job1.JobId, CancellationToken.None);
        Assert.Equal("pr-opened", refreshed.Status);
        Assert.Equal("success", refreshed.CiStatus);

        mockTransport.ThrowAuthFailure = true;
        await Assert.ThrowsAsync<GitHubPublishingAuthException>(() =>
            publisher.RefreshJobAsync(projectId, job1.JobId, CancellationToken.None));
    }

    private sealed class FakeGitHubTransport : IGitHubPublishingTransport
    {
        public bool IsConfigured { get; set; }
        public string RepositorySlug => "Docbuchanan84/Quasar";
        public string BaseBranchSha { get; set; } = "0000000000000000";
        public string? ExistingContent { get; set; }
        public int CreatePrCalls { get; private set; }
        public bool ThrowAuthFailure { get; set; }
        public GitHubPullRequestStatus NextStatus { get; set; } = new("open", false, "pending");

        public Task<GitHubBaseFileSnapshot> GetBaseFileAsync(string targetPath, CancellationToken cancellationToken)
        {
            if (ThrowAuthFailure) throw new GitHubPublishingAuthException("Mock auth rejected.");
            return Task.FromResult(new GitHubBaseFileSnapshot(BaseBranchSha, "file-sha-1", ExistingContent));
        }

        public Task<GitHubCreatedPullRequest> CreatePullRequestAsync(
            string branchName, string baseBranchSha, string targetPath, string? existingFileSha,
            string contentJson, string commitMessage, string prTitle, string prBody, CancellationToken cancellationToken)
        {
            if (ThrowAuthFailure) throw new GitHubPublishingAuthException("Mock auth rejected.");
            CreatePrCalls++;
            return Task.FromResult(new GitHubCreatedPullRequest(42, "https://github.com/Docbuchanan84/Quasar/pull/42", branchName, "head-sha-42"));
        }

        public Task<GitHubPullRequestStatus> GetPullRequestStatusAsync(int prNumber, CancellationToken cancellationToken)
        {
            if (ThrowAuthFailure) throw new GitHubPublishingAuthException("Mock auth rejected.");
            return Task.FromResult(NextStatus);
        }
    }
}
