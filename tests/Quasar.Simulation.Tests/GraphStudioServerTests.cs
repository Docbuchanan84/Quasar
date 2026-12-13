using System.Collections.Immutable;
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
    public void Store_PersistsAcrossRestart_EnforcesOptimisticConcurrency_AndRestoresRevisions()
    {
        var store1 = new GraphStudioStore(tempDir);
        store1.EnsureSeededDefaults();

        var initialList = store1.ListProjects();
        Assert.Contains(initialList, p => p.ProjectId == TechnologyCatalogGraphBridge.CivilianTechProjectId);
        Assert.Contains(initialList, p => p.ProjectId == "sample-multilayer-propulsion");

        var created = store1.CreateProject("starter", "My Research Tree");
        var staleToken = created.RevisionToken;

        // Save edit #1
        var editedDoc = created.Document with
        {
            Pack = created.Document.Pack with { Name = "My Research Tree v2" },
        };
        var saved1 = store1.SaveDraft(created.Document.Pack.ProjectId, editedDoc, staleToken);
        Assert.Equal("My Research Tree v2", saved1.Document.Pack.Name);
        Assert.NotEqual(staleToken, saved1.RevisionToken);

        // Stale write must fail with concurrency conflict and NEVER overwrite newer work
        Assert.Throws<GraphStudioConcurrencyException>(() =>
            store1.SaveDraft(created.Document.Pack.ProjectId, created.Document, staleToken));

        // Create named revision, then make edit #2, diff, and restore
        var rev2 = store1.CreateRevision(created.Document.Pack.ProjectId, "Checkpoint v2", "Before adding layers");
        var editedDoc2 = saved1.Document with
        {
            Pack = saved1.Document.Pack with { Name = "My Research Tree v3" },
        };
        var saved2 = store1.SaveDraft(created.Document.Pack.ProjectId, editedDoc2, saved1.RevisionToken);

        var diff = store1.ComputeDiff(created.Document.Pack.ProjectId, rev2.RevisionId, "draft");
        Assert.False(diff.Identical);
        Assert.Contains("My Research Tree v3", diff.UnifiedJsonDiff);

        // Restart store from disk and verify persistence + non-destructive restore
        var store2 = new GraphStudioStore(tempDir);
        var reloaded = store2.GetProject(created.Document.Pack.ProjectId);
        Assert.NotNull(reloaded);
        Assert.Equal("My Research Tree v3", reloaded!.Document.Pack.Name);

        var restored = store2.RestoreRevision(created.Document.Pack.ProjectId, rev2.RevisionId, reloaded.RevisionToken);
        Assert.Equal("My Research Tree v2", restored.Document.Pack.Name);
        var allRevs = store2.ListRevisions(created.Document.Pack.ProjectId);
        Assert.Contains(allRevs, r => r.Label.Contains("Auto-backup before restore", StringComparison.Ordinal));
    }

    [Fact]
    public void TechnologyCatalogOverride_AcceptsValidEditedCatalog_RejectsMissingCoreTech_AndResetsCleanly()
    {
        try
        {
            var doc = TechnologyCatalogGraphBridge.ExportExistingCatalog();
            var graph = doc.Graphs[0];
            var idx = graph.Nodes.ToList().FindIndex(n => n.Id == TechnologyCatalog.DeepDrilling);
            var renamed = graph.Nodes[idx] with { Name = "Deep Borehole Mining (Custom)" };
            var editedDoc = doc with { Graphs = [graph with { Nodes = graph.Nodes.SetItem(idx, renamed) }] };

            var compiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(editedDoc);
            Assert.True(compiled.Succeeded);
            Assert.True(TechnologyCatalog.TryApplyValidatedOverride(compiled.Catalog!, out var err), err);
            Assert.True(TechnologyCatalog.IsUsingCustomOverride);
            Assert.Equal("Deep Borehole Mining (Custom)", TechnologyCatalog.GetRequired(TechnologyCatalog.DeepDrilling).Name);

            // Missing core tech ID must be rejected to keep EngineeringDesignCatalog safe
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
    public async Task GitHubPublisher_EnforcesAllowlist_Idempotency_StaleBaseConflict_AuthFailure_AndCiPolling()
    {
        var store = new GraphStudioStore(tempDir);
        var created = store.CreateProject("import-existing-tech");
        var projectId = created.Document.Pack.ProjectId;

        // Modify a node summary so there is a real diff to publish
        var graph = created.Document.Graphs[0];
        var updatedNodes = graph.Nodes.SetItem(0, graph.Nodes[0] with { Summary = "Updated summary for PR test." });
        var saved = store.SaveDraft(projectId, created.Document with { Graphs = [graph with { Nodes = updatedNodes }] }, created.RevisionToken);
        Assert.NotNull(saved);

        // Allowlist rejects path traversal, workflows, and arbitrary files
        Assert.Throws<ArgumentException>(() => GraphStudioGitHubPublisher.ValidateAndBuildTargetPath("../Program.cs"));
        Assert.Throws<ArgumentException>(() => GraphStudioGitHubPublisher.ValidateAndBuildTargetPath(".github/workflows/verify"));
        Assert.Throws<ArgumentException>(() => GraphStudioGitHubPublisher.ValidateAndBuildTargetPath("sub/folder"));
        Assert.Equal("content/graphs/quasar-civilian-tech.graph.json",
            GraphStudioGitHubPublisher.ValidateAndBuildTargetPath("quasar-civilian-tech"));

        var mockTransport = new FakeGitHubTransport
        {
            IsConfigured = true,
            BaseBranchSha = "aaa1111111111111",
            ExistingContent = GraphStudioCodec.Serialize(TechnologyCatalogGraphBridge.ExportExistingCatalog()),
        };
        var publisher = new GraphStudioGitHubPublisher(store, mockTransport);

        // 1. Preview succeeds and proposes graph-studio/* branch
        var preview = await publisher.PreviewAsync(projectId, "quasar-civilian-tech", CancellationToken.None);
        Assert.True(preview.CanSubmit);
        Assert.StartsWith("graph-studio/quasar-civilian-tech-r", preview.ProposedBranchName);
        Assert.Equal("content/graphs/quasar-civilian-tech.graph.json", preview.TargetPath);
        Assert.False(preview.Diff.Identical);

        // 2. Stale base SHA conflict is rejected cleanly
        mockTransport.BaseBranchSha = "bbb2222222222222";
        await Assert.ThrowsAsync<GitHubPublishingConflictException>(() =>
            publisher.SubmitAsync(projectId, "quasar-civilian-tech", preview.BaseSha, null, null, CancellationToken.None));
        Assert.Equal(0, mockTransport.CreatePrCalls);

        // 3. Submit against current base SHA succeeds
        var job1 = await publisher.SubmitAsync(projectId, "quasar-civilian-tech", "bbb2222222222222", null, "Test PR notes", CancellationToken.None);
        Assert.Equal("pr-opened", job1.Status);
        Assert.Equal(42, job1.PrNumber);
        Assert.Equal(1, mockTransport.CreatePrCalls);

        // 4. Idempotent retry returns the exact same PR without creating a duplicate
        var jobRetry = await publisher.SubmitAsync(projectId, "quasar-civilian-tech", "bbb2222222222222", null, "Retry", CancellationToken.None);
        Assert.Equal(job1.JobId, jobRetry.JobId);
        Assert.Equal(1, mockTransport.CreatePrCalls);

        // 5. Refresh updates CI status cleanly without auto-merging
        mockTransport.NextStatus = new GitHubPullRequestStatus("open", Merged: false, CiStatus: "success");
        var refreshed = await publisher.RefreshJobAsync(projectId, job1.JobId, CancellationToken.None);
        Assert.Equal("pr-opened", refreshed.Status);
        Assert.Equal("success", refreshed.CiStatus);

        // 6. Auth failure is surfaced and recorded cleanly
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
