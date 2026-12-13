using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Quasar.Simulation.Graphs;

namespace Quasar.Server.GraphStudio;

public sealed record GitHubBaseFileSnapshot(
    string BaseBranchSha,
    string? ExistingFileSha,
    string? ExistingContent);

public sealed record GitHubCreatedPullRequest(
    int Number,
    string Url,
    string HeadBranch,
    string HeadSha);

public sealed record GitHubPullRequestStatus(
    string State,
    bool Merged,
    string CiStatus);

public sealed class GitHubPublishingConflictException : Exception
{
    public GitHubPublishingConflictException(string message) : base(message) { }
}

public sealed class GitHubPublishingAuthException : Exception
{
    public GitHubPublishingAuthException(string message) : base(message) { }
}

public interface IGitHubPublishingTransport
{
    bool IsConfigured { get; }
    string RepositorySlug { get; }
    Task<GitHubBaseFileSnapshot> GetBaseFileAsync(string targetPath, CancellationToken cancellationToken);
    Task<GitHubCreatedPullRequest> CreatePullRequestAsync(
        string branchName,
        string baseBranchSha,
        string targetPath,
        string? existingFileSha,
        string contentJson,
        string commitMessage,
        string prTitle,
        string prBody,
        CancellationToken cancellationToken);
    Task<GitHubPullRequestStatus> GetPullRequestStatusAsync(int prNumber, CancellationToken cancellationToken);
}

public sealed record GraphPublishPreviewResponse(
    string ProjectId,
    string TargetPath,
    string ProposedBranchName,
    string BaseSha,
    string ContentSha256,
    bool CredentialsConfigured,
    string RepositorySlug,
    bool CanSubmit,
    bool DeveloperReviewRequired,
    string? BlockerMessage,
    GraphValidationReport Validation,
    GraphRevisionDiffResult Diff);

/// <summary>
/// Server-side GitHub REST transport using a scoped token supplied via environment/configuration
/// (QUASAR_GITHUB_TOKEN or Quasar:GraphStudio:GitHubToken). Never exposes tokens to clients or logs.
/// </summary>
public sealed class GitHubRestPublishingTransport : IGitHubPublishingTransport
{
    private readonly HttpClient http;
    private readonly string? token;
    private readonly string owner;
    private readonly string repo;
    private readonly string baseBranch;

    public GitHubRestPublishingTransport(HttpClient http, IConfiguration configuration)
    {
        this.http = http;
        token = configuration["Quasar:GraphStudio:GitHubToken"]
            ?? Environment.GetEnvironmentVariable("QUASAR_GITHUB_TOKEN");
        owner = configuration["Quasar:GraphStudio:GitHubOwner"]
            ?? Environment.GetEnvironmentVariable("QUASAR_GITHUB_OWNER")
            ?? "Docbuchanan84";
        repo = configuration["Quasar:GraphStudio:GitHubRepo"]
            ?? Environment.GetEnvironmentVariable("QUASAR_GITHUB_REPO")
            ?? "Quasar";
        baseBranch = configuration["Quasar:GraphStudio:GitHubBaseBranch"] ?? "main";
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(token);
    public string RepositorySlug => $"{owner}/{repo}";

    public async Task<GitHubBaseFileSnapshot> GetBaseFileAsync(string targetPath, CancellationToken cancellationToken)
    {
        EnsureConfigured();

        using var refReq = BuildRequest(HttpMethod.Get, $"https://api.github.com/repos/{owner}/{repo}/git/ref/heads/{baseBranch}");
        using var refResp = await http.SendAsync(refReq, cancellationToken);
        await EnsureSuccessOrThrowAsync(refResp, "fetching main branch HEAD");
        using var refDoc = JsonDocument.Parse(await refResp.Content.ReadAsStringAsync(cancellationToken));
        var baseSha = refDoc.RootElement.GetProperty("object").GetProperty("sha").GetString()
            ?? throw new InvalidOperationException("GitHub ref response missing commit SHA.");

        using var fileReq = BuildRequest(HttpMethod.Get, $"https://api.github.com/repos/{owner}/{repo}/contents/{targetPath}?ref={baseBranch}");
        using var fileResp = await http.SendAsync(fileReq, cancellationToken);
        if (fileResp.StatusCode == System.Net.HttpStatusCode.NotFound)
            return new GitHubBaseFileSnapshot(baseSha, null, null);

        await EnsureSuccessOrThrowAsync(fileResp, "fetching existing content file");
        using var fileDoc = JsonDocument.Parse(await fileResp.Content.ReadAsStringAsync(cancellationToken));
        var fileSha = fileDoc.RootElement.GetProperty("sha").GetString();
        var encoded = fileDoc.RootElement.GetProperty("content").GetString()?.Replace("\n", "", StringComparison.Ordinal) ?? "";
        var content = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
        return new GitHubBaseFileSnapshot(baseSha, fileSha, content);
    }

    public async Task<GitHubCreatedPullRequest> CreatePullRequestAsync(
        string branchName,
        string baseBranchSha,
        string targetPath,
        string? existingFileSha,
        string contentJson,
        string commitMessage,
        string prTitle,
        string prBody,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();

        // 1. Create dedicated publisher branch from baseBranchSha
        var createRefPayload = JsonSerializer.Serialize(new
        {
            @ref = $"refs/heads/{branchName}",
            sha = baseBranchSha,
        });
        using var createRefReq = BuildJsonRequest(HttpMethod.Post, $"https://api.github.com/repos/{owner}/{repo}/git/refs", createRefPayload);
        using var createRefResp = await http.SendAsync(createRefReq, cancellationToken);
        if (createRefResp.StatusCode == System.Net.HttpStatusCode.UnprocessableEntity)
        {
            throw new GitHubPublishingConflictException($"Branch '{branchName}' already exists on GitHub.");
        }
        await EnsureSuccessOrThrowAsync(createRefResp, "creating publisher branch");

        // 2. Commit allowlisted file on the new branch
        var putBody = new Dictionary<string, object?>
        {
            ["message"] = commitMessage,
            ["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(contentJson)),
            ["branch"] = branchName,
        };
        if (!string.IsNullOrEmpty(existingFileSha))
            putBody["sha"] = existingFileSha;

        using var putReq = BuildJsonRequest(HttpMethod.Put, $"https://api.github.com/repos/{owner}/{repo}/contents/{targetPath}", JsonSerializer.Serialize(putBody));
        using var putResp = await http.SendAsync(putReq, cancellationToken);
        if (putResp.StatusCode == System.Net.HttpStatusCode.Conflict)
            throw new GitHubPublishingConflictException("Target file changed on base branch before commit; preview again against latest main.");
        await EnsureSuccessOrThrowAsync(putResp, "committing graph file");
        using var putDoc = JsonDocument.Parse(await putResp.Content.ReadAsStringAsync(cancellationToken));
        var commitSha = putDoc.RootElement.GetProperty("commit").GetProperty("sha").GetString() ?? baseBranchSha;

        // 3. Open Pull Request against main (never auto-merges!)
        var prPayload = JsonSerializer.Serialize(new
        {
            title = prTitle,
            head = branchName,
            @base = baseBranch,
            body = prBody,
        });
        using var prReq = BuildJsonRequest(HttpMethod.Post, $"https://api.github.com/repos/{owner}/{repo}/pulls", prPayload);
        using var prResp = await http.SendAsync(prReq, cancellationToken);
        await EnsureSuccessOrThrowAsync(prResp, "opening pull request");
        using var prDoc = JsonDocument.Parse(await prResp.Content.ReadAsStringAsync(cancellationToken));
        var number = prDoc.RootElement.GetProperty("number").GetInt32();
        var url = prDoc.RootElement.GetProperty("html_url").GetString() ?? "";

        return new GitHubCreatedPullRequest(number, url, branchName, commitSha);
    }

    public async Task<GitHubPullRequestStatus> GetPullRequestStatusAsync(int prNumber, CancellationToken cancellationToken)
    {
        EnsureConfigured();

        using var prReq = BuildRequest(HttpMethod.Get, $"https://api.github.com/repos/{owner}/{repo}/pulls/{prNumber}");
        using var prResp = await http.SendAsync(prReq, cancellationToken);
        await EnsureSuccessOrThrowAsync(prResp, "reading pull request status");
        using var prDoc = JsonDocument.Parse(await prResp.Content.ReadAsStringAsync(cancellationToken));
        var state = prDoc.RootElement.GetProperty("state").GetString() ?? "open";
        var merged = prDoc.RootElement.TryGetProperty("merged", out var m) && m.ValueKind == JsonValueKind.True;
        var headSha = prDoc.RootElement.GetProperty("head").GetProperty("sha").GetString() ?? "";

        var ciStatus = "pending";
        if (!string.IsNullOrEmpty(headSha))
        {
            using var chkReq = BuildRequest(HttpMethod.Get, $"https://api.github.com/repos/{owner}/{repo}/commits/{headSha}/check-runs");
            using var chkResp = await http.SendAsync(chkReq, cancellationToken);
            if (chkResp.IsSuccessStatusCode)
            {
                using var chkDoc = JsonDocument.Parse(await chkResp.Content.ReadAsStringAsync(cancellationToken));
                if (chkDoc.RootElement.TryGetProperty("check_runs", out var runs) && runs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var run in runs.EnumerateArray())
                    {
                        var name = run.GetProperty("name").GetString();
                        if (string.Equals(name, "verify", StringComparison.OrdinalIgnoreCase))
                        {
                            var runStatus = run.GetProperty("status").GetString();
                            var conclusion = run.TryGetProperty("conclusion", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                            ciStatus = string.Equals(runStatus, "completed", StringComparison.OrdinalIgnoreCase)
                                ? (conclusion ?? "completed")
                                : (runStatus ?? "pending");
                            break;
                        }
                    }
                }
            }
        }

        return new GitHubPullRequestStatus(state, merged, ciStatus);
    }

    private void EnsureConfigured()
    {
        if (!IsConfigured)
            throw new GitHubPublishingAuthException("GitHub publishing credentials are not configured on the host. Set QUASAR_GITHUB_TOKEN (repo-scoped fine-grained token or GitHub App installation token) to enable direct PR submission, or use deterministic JSON export.");
    }

    private HttpRequestMessage BuildRequest(HttpMethod method, string url)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("QuasarGraphStudio", "1.0"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private HttpRequestMessage BuildJsonRequest(HttpMethod method, string url, string json)
    {
        var req = BuildRequest(method, url);
        req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return req;
    }

    private static async Task EnsureSuccessOrThrowAsync(HttpResponseMessage resp, string operation)
    {
        if (resp.IsSuccessStatusCode)
            return;
        if (resp.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            throw new GitHubPublishingAuthException($"GitHub rejected credentials while {operation} (HTTP {(int)resp.StatusCode}).");
        var detail = await resp.Content.ReadAsStringAsync();
        throw new InvalidOperationException($"GitHub API failed while {operation} (HTTP {(int)resp.StatusCode}): {detail[..Math.Min(240, detail.Length)]}");
    }
}

/// <summary>
/// Enforces allowlisted repository paths, dedicated graph-studio/* branch naming, C# validation
/// gates, stale-base conflict checks, and idempotent PR creation without ever auto-merging.
/// </summary>
public sealed class GraphStudioGitHubPublisher
{
    public const string AllowedDirectoryPrefix = "content/graphs/";
    public const string AllowedFileSuffix = ".graph.json";
    public const string BranchPrefix = "graph-studio/";

    private static readonly Regex SafeSlugRegex = new("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.Compiled);

    private readonly GraphStudioStore store;
    private readonly IGitHubPublishingTransport transport;
    private readonly string? localContentRoot;

    public GraphStudioGitHubPublisher(GraphStudioStore store, IGitHubPublishingTransport transport, string? localContentRoot = null)
    {
        this.store = store;
        this.transport = transport;
        this.localContentRoot = localContentRoot;
    }

    public static string ValidateAndBuildTargetPath(string targetSlug)
    {
        if (string.IsNullOrWhiteSpace(targetSlug))
            throw new ArgumentException("Target content slug is required.", nameof(targetSlug));
        var slug = targetSlug.Trim().ToLowerInvariant();
        if (slug.Contains('/', StringComparison.Ordinal)
            || slug.Contains('\\', StringComparison.Ordinal)
            || slug.Contains("..", StringComparison.Ordinal)
            || !SafeSlugRegex.IsMatch(slug))
        {
            throw new ArgumentException(
                $"Invalid target slug '{targetSlug}'. Publisher only allows lowercase letters, digits, and hyphens under '{AllowedDirectoryPrefix}<slug>{AllowedFileSuffix}'.",
                nameof(targetSlug));
        }

        return $"{AllowedDirectoryPrefix}{slug}{AllowedFileSuffix}";
    }

    public static string BuildBranchName(string targetSlug, long contentRevision, string contentSha256)
    {
        var slug = targetSlug.Trim().ToLowerInvariant();
        var shortSha = contentSha256.Length >= 8 ? contentSha256[..8] : contentSha256;
        return $"{BranchPrefix}{slug}-r{contentRevision}-{shortSha}";
    }

    public async Task<GraphPublishPreviewResponse> PreviewAsync(string projectId, string targetSlug, CancellationToken cancellationToken)
    {
        var detail = store.GetProject(projectId)
            ?? throw new KeyNotFoundException($"Graph Studio project '{projectId}' was not found.");

        var targetPath = ValidateAndBuildTargetPath(targetSlug);
        var canonicalJson = GraphStudioCodec.Serialize(detail.Document);
        var contentSha = GraphStudioStore.ComputeSha256Hex(canonicalJson);
        var branchName = BuildBranchName(targetSlug, detail.Document.Pack.ContentRevision, contentSha);

        var draftReport = GraphStudioValidator.Validate(detail.Document, forActiveSimulationPublication: false);
        var publishReport = GraphStudioValidator.Validate(detail.Document, forActiveSimulationPublication: true);
        var devReviewRequired = draftReport.RequiresDeveloperReview || publishReport.Issues.Any(i => i.Code == "future-binding-blocked");

        string baseSha = "local-snapshot";
        string? existingContent = null;
        string? blocker = null;

        if (transport.IsConfigured)
        {
            try
            {
                var snapshot = await transport.GetBaseFileAsync(targetPath, cancellationToken);
                baseSha = snapshot.BaseBranchSha;
                existingContent = snapshot.ExistingContent;
            }
            catch (Exception ex) when (ex is GitHubPublishingAuthException or InvalidOperationException or HttpRequestException)
            {
                blocker = ex.Message;
            }
        }
        else
        {
            blocker = "Server-side GitHub token (QUASAR_GITHUB_TOKEN) is not configured. Export JSON works locally; configure a scoped token to submit PRs directly.";
            existingContent = TryReadLocalBaseline(targetPath);
        }

        var existingSha = existingContent is null ? "(new-file)" : GraphStudioStore.ComputeSha256Hex(existingContent);
        var diff = GraphStudioStore.BuildDiffResult(
            $"main:{targetPath}",
            $"draft:{detail.Document.Pack.ProjectId}@r{detail.Document.Pack.ContentRevision}",
            existingContent,
            existingSha,
            canonicalJson,
            contentSha);

        if (publishReport.HasErrors && blocker is null)
            blocker = "C# publication gate found blocking validation errors. Resolve all errors before submitting.";
        else if (diff.Identical && blocker is null)
            blocker = "No differences from current main baseline.";

        var canSubmit = transport.IsConfigured && !publishReport.HasErrors && !diff.Identical && blocker is null;

        return new GraphPublishPreviewResponse(
            projectId,
            targetPath,
            branchName,
            baseSha,
            contentSha,
            transport.IsConfigured,
            transport.RepositorySlug,
            canSubmit,
            devReviewRequired,
            blocker,
            publishReport,
            diff);
    }

    public async Task<GraphPublishJobRecord> SubmitAsync(
        string projectId,
        string targetSlug,
        string? expectedBaseSha,
        string? customTitle,
        string? customNotes,
        CancellationToken cancellationToken)
    {
        var detail = store.GetProject(projectId)
            ?? throw new KeyNotFoundException($"Graph Studio project '{projectId}' was not found.");

        var targetPath = ValidateAndBuildTargetPath(targetSlug);
        var canonicalJson = GraphStudioCodec.Serialize(detail.Document);
        var contentSha = GraphStudioStore.ComputeSha256Hex(canonicalJson);

        var publishReport = GraphStudioValidator.Validate(detail.Document, forActiveSimulationPublication: true);
        if (publishReport.HasErrors)
        {
            var firstErr = publishReport.Issues.First(i => i.Severity == GraphValidationSeverity.Error).Message;
            throw new InvalidOperationException($"Publication blocked by C# validation gate: {firstErr}");
        }

        var baseSnapshot = await transport.GetBaseFileAsync(targetPath, cancellationToken);
        if (!string.IsNullOrWhiteSpace(expectedBaseSha)
            && !string.Equals(expectedBaseSha, "local-snapshot", StringComparison.Ordinal)
            && !string.Equals(expectedBaseSha, baseSnapshot.BaseBranchSha, StringComparison.Ordinal))
        {
            throw new GitHubPublishingConflictException(
                $"Base branch moved since preview (expected {expectedBaseSha[..Math.Min(8, expectedBaseSha.Length)]}, current {baseSnapshot.BaseBranchSha[..Math.Min(8, baseSnapshot.BaseBranchSha.Length)]}). Refresh preview to verify diff before submitting.");
        }

        var idempotencyKey = $"{projectId}:{targetPath}:{baseSnapshot.BaseBranchSha}:{contentSha}";
        var existingJob = store.FindPublishJobByIdempotencyKey(idempotencyKey);
        if (existingJob is not null && existingJob.Status is "pr-opened" or "merged")
        {
            // Safe idempotent retry: return the existing PR without creating a duplicate!
            return existingJob;
        }

        var branchName = BuildBranchName(targetSlug, detail.Document.Pack.ContentRevision, contentSha);
        var draftReport = GraphStudioValidator.Validate(detail.Document, forActiveSimulationPublication: false);
        var devReview = draftReport.RequiresDeveloperReview;
        var now = DateTimeOffset.UtcNow;
        var jobId = existingJob?.JobId ?? $"pub-{Guid.NewGuid().ToString("N")[..12]}";

        var title = string.IsNullOrWhiteSpace(customTitle)
            ? $"Graph Studio: update {detail.Document.Pack.Name} (r{detail.Document.Pack.ContentRevision})"
            : customTitle.Trim();
        var commitMsg = $"Graph Studio: publish {targetPath} (rev {detail.Document.Pack.ContentRevision})";
        var body = BuildPullRequestBody(detail, targetPath, branchName, contentSha, devReview, customNotes);

        try
        {
            var pr = await transport.CreatePullRequestAsync(
                branchName,
                baseSnapshot.BaseBranchSha,
                targetPath,
                baseSnapshot.ExistingFileSha,
                canonicalJson,
                commitMsg,
                title,
                body,
                cancellationToken);

            var record = new GraphPublishJobRecord(
                jobId,
                projectId,
                idempotencyKey,
                targetPath,
                pr.HeadBranch,
                baseSnapshot.BaseBranchSha,
                contentSha,
                pr.Number,
                pr.Url,
                "pr-opened",
                "pending",
                devReview,
                null,
                existingJob?.CreatedUtc ?? now,
                DateTimeOffset.UtcNow);
            store.UpsertPublishJob(record);
            return record;
        }
        catch (Exception ex) when (ex is GitHubPublishingConflictException or GitHubPublishingAuthException or InvalidOperationException or HttpRequestException)
        {
            var failed = new GraphPublishJobRecord(
                jobId,
                projectId,
                idempotencyKey,
                targetPath,
                branchName,
                baseSnapshot.BaseBranchSha,
                contentSha,
                null,
                null,
                "failed",
                null,
                devReview,
                ex.Message,
                existingJob?.CreatedUtc ?? now,
                DateTimeOffset.UtcNow);
            store.UpsertPublishJob(failed);
            throw;
        }
    }

    public async Task<GraphPublishJobRecord> RefreshJobAsync(string projectId, string jobId, CancellationToken cancellationToken)
    {
        var job = store.GetPublishJob(projectId, jobId)
            ?? throw new KeyNotFoundException($"Publish job '{jobId}' not found.");
        if (!job.PrNumber.HasValue)
            return job;

        var status = await transport.GetPullRequestStatusAsync(job.PrNumber.Value, cancellationToken);
        var nextStatus = status.Merged ? "merged" : (string.Equals(status.State, "closed", StringComparison.OrdinalIgnoreCase) ? "closed" : "pr-opened");
        var updated = job with
        {
            Status = nextStatus,
            CiStatus = status.CiStatus,
            UpdatedUtc = DateTimeOffset.UtcNow,
        };
        store.UpsertPublishJob(updated);
        return updated;
    }

    private string? TryReadLocalBaseline(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(localContentRoot))
            return null;
        var relative = targetPath.Replace('/', Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(localContentRoot, relative));
        var root = Path.GetFullPath(localContentRoot);
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            return null;
        return File.ReadAllText(full).Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    private static string BuildPullRequestBody(
        GraphProjectDetail detail,
        string targetPath,
        string branchName,
        string contentSha,
        bool devReviewRequired,
        string? notes)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Graph Studio Content Submission");
        sb.AppendLine();
        sb.AppendLine($"- **Project:** `{detail.Document.Pack.ProjectId}` ({detail.Document.Pack.Name})");
        sb.AppendLine($"- **Namespace / Pack Version:** `{detail.Document.Pack.Namespace}` v`{detail.Document.Pack.PackVersion}`");
        sb.AppendLine($"- **Content Revision:** `r{detail.Document.Pack.ContentRevision}`");
        sb.AppendLine($"- **Target File (allowlisted):** `{targetPath}`");
        sb.AppendLine($"- **Publisher Branch:** `{branchName}`");
        sb.AppendLine($"- **Canonical SHA-256:** `{contentSha}`");
        sb.AppendLine($"- **C# Validation Gate:** Passed (0 errors)");
        if (devReviewRequired)
            sb.AppendLine("- **Developer Review Flag:** Contains future/unimplemented behavior metadata requiring C# review.");
        if (!string.IsNullOrWhiteSpace(notes))
        {
            sb.AppendLine();
            sb.AppendLine("### Author Notes");
            sb.AppendLine(notes.Trim());
        }
        sb.AppendLine();
        sb.AppendLine("> Opened explicitly from Quasar Graph Studio V1. Automated `verify` CI must pass and the owner must review and merge manually.");
        return sb.ToString();
    }
}
