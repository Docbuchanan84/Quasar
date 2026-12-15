using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Quasar.Simulation.Graphs;

namespace Quasar.Server.GraphStudio;

public sealed class GraphStudioConcurrencyException : Exception
{
    public GraphStudioConcurrencyException(string message, string currentRevisionToken, long currentContentRevision, DateTimeOffset updatedUtc)
        : base(message)
    {
        CurrentRevisionToken = currentRevisionToken;
        CurrentContentRevision = currentContentRevision;
        UpdatedUtc = updatedUtc;
    }

    public string CurrentRevisionToken { get; }
    public long CurrentContentRevision { get; }
    public DateTimeOffset UpdatedUtc { get; }
}

public sealed record GraphProjectSummary(
    string ProjectId,
    string Name,
    string Namespace,
    long ContentRevision,
    string RevisionToken,
    DateTimeOffset UpdatedUtc,
    int LayerCount,
    int BoardCount,
    int NodeCount,
    int EdgeCount,
    int ReferenceCount,
    int ErrorCount,
    int WarningCount);

public sealed record GraphProjectDetail(
    GraphProjectDocument Document,
    string RevisionToken,
    string Sha256,
    DateTimeOffset UpdatedUtc,
    GraphValidationReport Validation,
    bool TechnologyParityAvailable,
    int CompiledTechnologyCount);

public sealed record GraphRevisionSummary(
    string RevisionId,
    string ProjectId,
    long Sequence,
    string Label,
    string Note,
    DateTimeOffset CreatedUtc,
    string Sha256);

public sealed record GraphSemanticDiff(
    ImmutableArray<string> AddedLayers,
    ImmutableArray<string> RemovedLayers,
    ImmutableArray<string> ModifiedLayers,
    ImmutableArray<string> AddedBoards,
    ImmutableArray<string> RemovedBoards,
    ImmutableArray<string> ModifiedBoards,
    ImmutableArray<string> ReparentedBoards,
    ImmutableArray<string> MovedNodes,
    ImmutableArray<string> AddedNodes,
    ImmutableArray<string> RemovedNodes,
    ImmutableArray<string> ModifiedNodes,
    ImmutableArray<string> AddedEdges,
    ImmutableArray<string> RemovedEdges,
    ImmutableArray<string> ModifiedEdges,
    ImmutableArray<string> AddedReferences,
    ImmutableArray<string> RemovedReferences,
    ImmutableArray<string> SchemaChanges,
    ImmutableArray<string> LayoutChanges,
    bool IsLayoutOnly);

public sealed record GraphRevisionDiffResult(
    string FromRef,
    string ToRef,
    string FromSha256,
    string ToSha256,
    int FromFormatVersion,
    int ToFormatVersion,
    bool Identical,
    GraphSemanticDiff Semantic,
    string UnifiedJsonDiff);

public sealed record GraphPublishJobRecord(
    string JobId,
    string ProjectId,
    string IdempotencyKey,
    string TargetPath,
    string BranchName,
    string BaseSha,
    string ContentSha256,
    int? PrNumber,
    string? PrUrl,
    string Status,
    string? CiStatus,
    bool DeveloperReviewRequired,
    string? ErrorMessage,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc);

/// <summary>
/// Isolated SQLite authoring backend for Quasar Graph Studio V2.
/// Keeps drafts, named revisions, optimistic concurrency tokens, and publish jobs strictly
/// separate from campaign saves. Reads V1 drafts and historical revisions losslessly without
/// overwriting historical snapshot bytes or hashes.
/// </summary>
public sealed class GraphStudioStore
{
    private readonly string databasePath;
    private readonly Lock gate = new();

    public GraphStudioStore(string dataRoot)
    {
        if (string.IsNullOrWhiteSpace(dataRoot))
            throw new ArgumentException("Graph Studio data root must be configured.", nameof(dataRoot));
        var fullRoot = Path.GetFullPath(dataRoot);
        Directory.CreateDirectory(fullRoot);
        databasePath = Path.Combine(fullRoot, "studio.db");
        InitializeSchema();
    }

    public string DatabasePath => databasePath;

    public static string ResolveDataRoot(IConfiguration configuration)
    {
        return configuration["Quasar:GraphStudio:DataRoot"]
            ?? Environment.GetEnvironmentVariable("QUASAR_GRAPH_STUDIO_DATA")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quasar", "graph-studio");
    }

    public void EnsureSeededDefaults()
    {
        lock (gate)
        {
            using var conn = Open();
            using var countCmd = conn.CreateCommand();
            countCmd.CommandText = "SELECT COUNT(*) FROM projects;";
            var count = Convert.ToInt64(countCmd.ExecuteScalar());
            if (count > 0)
                return;

            InsertNewProjectLocked(conn, TechnologyCatalogGraphBridge.CreateMultiLayerSample(), "Initial multi-layer sample fixture");
            InsertNewProjectLocked(conn, TechnologyCatalogGraphBridge.CreateMultiBoardSample(), "Initial multi-board layer-cake demo fixture");
            InsertNewProjectLocked(conn, TechnologyCatalogGraphBridge.ExportExistingCatalog(), "Initial import of Quasar 14-node TechnologyCatalog");
        }
    }

    public ImmutableArray<GraphProjectSummary> ListProjects()
    {
        lock (gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT project_id, name, namespace, content_revision, revision_token, updated_utc, draft_json
                FROM projects
                ORDER BY updated_utc DESC, project_id ASC;
                """;
            using var reader = cmd.ExecuteReader();
            var builder = ImmutableArray.CreateBuilder<GraphProjectSummary>();
            while (reader.Read())
            {
                var draftJson = reader.GetString(6);
                var doc = GraphStudioCodec.Deserialize(draftJson);
                var report = GraphStudioValidator.Validate(doc, forActiveSimulationPublication: false);
                var layerCount = doc.Graphs.Sum(g => g.Layers.IsDefault ? 0 : g.Layers.Length);
                var boardCount = doc.Graphs.Sum(g => g.Boards.IsDefault ? 0 : g.Boards.Length);
                var nodeCount = doc.Graphs.Sum(g => g.Nodes.IsDefault ? 0 : g.Nodes.Length);
                var edgeCount = doc.Graphs.Sum(g => g.Edges.IsDefault ? 0 : g.Edges.Length);
                var refCount = doc.Presentation.References.IsDefault ? 0 : doc.Presentation.References.Length;
                var errorCount = report.Issues.Count(i => i.Severity == GraphValidationSeverity.Error);
                var warningCount = report.Issues.Count(i => i.Severity == GraphValidationSeverity.Warning);

                builder.Add(new GraphProjectSummary(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt64(3),
                    reader.GetString(4),
                    DateTimeOffset.Parse(reader.GetString(5)),
                    layerCount,
                    boardCount,
                    nodeCount,
                    edgeCount,
                    refCount,
                    errorCount,
                    warningCount));
            }
            return builder.ToImmutable();
        }
    }

    public GraphProjectDetail? GetProject(string projectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        lock (gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT revision_token, sha256, updated_utc, draft_json
                FROM projects
                WHERE project_id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", projectId);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
                return null;

            return BuildDetail(
                GraphStudioCodec.Deserialize(reader.GetString(3)),
                reader.GetString(0),
                reader.GetString(1),
                DateTimeOffset.Parse(reader.GetString(2)));
        }
    }

    public GraphProjectDetail CreateProject(
        string template,
        string? name = null,
        string? requestedProjectId = null,
        string? @namespace = null,
        string? importJson = null)
    {
        GraphProjectDocument doc;
        string initialNote;

        switch (template)
        {
            case "blank":
                {
                    var pid = MakeUniqueSlug(requestedProjectId ?? name ?? "project");
                    var ns = string.IsNullOrWhiteSpace(@namespace) ? $"user.{pid.Replace('-', '.')}" : @namespace.Trim();
                    doc = TechnologyCatalogGraphBridge.CreateBlankProject(pid, string.IsNullOrWhiteSpace(name) ? "Untitled Graph Project" : name.Trim(), ns, includeStarterSchema: false);
                    initialNote = "Created blank project (empty schema)";
                    break;
                }
            case "starter":
                {
                    var pid = MakeUniqueSlug(requestedProjectId ?? name ?? "project");
                    var ns = string.IsNullOrWhiteSpace(@namespace) ? $"user.{pid.Replace('-', '.')}" : @namespace.Trim();
                    doc = TechnologyCatalogGraphBridge.CreateBlankProject(pid, string.IsNullOrWhiteSpace(name) ? "Starter Graph Project" : name.Trim(), ns, includeStarterSchema: true);
                    initialNote = "Created starter project with editable schema";
                    break;
                }
            case "import-existing-tech":
                doc = TechnologyCatalogGraphBridge.ExportExistingCatalog();
                if (!string.IsNullOrWhiteSpace(name))
                    doc = doc with { Pack = doc.Pack with { Name = name.Trim() } };
                if (!string.IsNullOrWhiteSpace(requestedProjectId))
                    doc = doc with { Pack = doc.Pack with { ProjectId = requestedProjectId.Trim() } };
                initialNote = "Imported Quasar 14-node TechnologyCatalog";
                break;
            case "sample-multilayer":
                doc = TechnologyCatalogGraphBridge.CreateMultiLayerSample();
                if (!string.IsNullOrWhiteSpace(name))
                    doc = doc with { Pack = doc.Pack with { Name = name.Trim() } };
                if (!string.IsNullOrWhiteSpace(requestedProjectId))
                    doc = doc with { Pack = doc.Pack with { ProjectId = requestedProjectId.Trim() } };
                initialNote = "Created multi-layer propulsion sample";
                break;
            case "sample-multiboard":
                doc = TechnologyCatalogGraphBridge.CreateMultiBoardSample();
                if (!string.IsNullOrWhiteSpace(name))
                    doc = doc with { Pack = doc.Pack with { Name = name.Trim() } };
                if (!string.IsNullOrWhiteSpace(requestedProjectId))
                    doc = doc with { Pack = doc.Pack with { ProjectId = requestedProjectId.Trim() } };
                initialNote = "Created multi-board layer-cake demo";
                break;
            case "import-json":
                if (string.IsNullOrWhiteSpace(importJson))
                    throw new ArgumentException("Import requires a non-empty Graph Studio JSON document.", nameof(importJson));
                doc = GraphStudioCodec.Deserialize(importJson, out var sourceVersion);
                if (!string.IsNullOrWhiteSpace(requestedProjectId))
                    doc = doc with { Pack = doc.Pack with { ProjectId = requestedProjectId.Trim() } };
                if (!string.IsNullOrWhiteSpace(name))
                    doc = doc with { Pack = doc.Pack with { Name = name.Trim() } };
                initialNote = sourceVersion < GraphStudioFormat.CurrentFormatVersion
                    ? $"Imported from Graph Studio v{sourceVersion} JSON (migrated to v{GraphStudioFormat.CurrentFormatVersion})"
                    : "Imported from deterministic Graph Studio JSON";
                break;
            default:
                throw new ArgumentException($"Unknown project template '{template}'.", nameof(template));
        }

        lock (gate)
        {
            using var conn = Open();
            var finalId = EnsureUnusedProjectIdLocked(conn, doc.Pack.ProjectId);
            if (!string.Equals(finalId, doc.Pack.ProjectId, StringComparison.Ordinal))
                doc = doc with { Pack = doc.Pack with { ProjectId = finalId } };

            return InsertNewProjectLocked(conn, doc, initialNote);
        }
    }

    /// <summary>
    /// Validates raw JSON strictly against CurrentFormatVersion before saving so older V1 clients
    /// cannot silently strip V2 hierarchy/board fields during a draft save.
    /// </summary>
    public GraphProjectDetail SaveDraftFromJson(string projectId, string rawDocumentJson, string expectedRevisionToken)
    {
        var doc = GraphStudioCodec.DeserializeStrictCurrent(rawDocumentJson);
        return SaveDraft(projectId, doc, expectedRevisionToken);
    }

    public GraphProjectDetail SaveDraft(string projectId, GraphProjectDocument document, string expectedRevisionToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrWhiteSpace(expectedRevisionToken))
            throw new ArgumentException("Saving a draft requires expectedRevisionToken for optimistic concurrency.", nameof(expectedRevisionToken));
        if (document.Pack.FormatVersion != GraphStudioFormat.CurrentFormatVersion)
        {
            throw new NotSupportedException(
                $"This Graph Studio host requires formatVersion {GraphStudioFormat.CurrentFormatVersion}, but received formatVersion '{document.Pack.FormatVersion}'. Reload Graph Studio before saving.");
        }

        lock (gate)
        {
            using var conn = Open();
            using var tx = conn.BeginTransaction();

            using var readCmd = conn.CreateCommand();
            readCmd.Transaction = tx;
            readCmd.CommandText = "SELECT content_revision, revision_token, updated_utc, sha256 FROM projects WHERE project_id = $id;";
            readCmd.Parameters.AddWithValue("$id", projectId);
            using var reader = readCmd.ExecuteReader();
            if (!reader.Read())
                throw new KeyNotFoundException($"Graph Studio project '{projectId}' was not found.");

            var currentRev = reader.GetInt64(0);
            var currentToken = reader.GetString(1);
            var currentUpdated = DateTimeOffset.Parse(reader.GetString(2));
            var currentSha = reader.GetString(3);
            reader.Close();

            if (!string.Equals(currentToken, expectedRevisionToken, StringComparison.Ordinal))
            {
                throw new GraphStudioConcurrencyException(
                    "This project was updated by another tab or device. Reload the latest revision before saving so newer edits are not overwritten.",
                    currentToken,
                    currentRev,
                    currentUpdated);
            }

            var normalizedDoc = document with
            {
                Pack = document.Pack with
                {
                    FormatVersion = GraphStudioFormat.CurrentFormatVersion,
                    ProjectId = projectId,
                    ContentRevision = currentRev + 1,
                },
            };

            var canonicalJson = GraphStudioCodec.Serialize(normalizedDoc);
            var sha = ComputeSha256Hex(canonicalJson);
            var now = DateTimeOffset.UtcNow;
            var nextRev = currentRev + 1;

            var newToken = MakeRevisionToken(nextRev);
            var storedDoc = GraphStudioCodec.Deserialize(canonicalJson);

            using var updateCmd = conn.CreateCommand();
            updateCmd.Transaction = tx;
            updateCmd.CommandText = """
                UPDATE projects
                SET name = $name,
                    namespace = $ns,
                    content_revision = $rev,
                    revision_token = $token,
                    updated_utc = $now,
                    draft_json = $json,
                    sha256 = $sha
                WHERE project_id = $id;
                """;
            updateCmd.Parameters.AddWithValue("$name", storedDoc.Pack.Name);
            updateCmd.Parameters.AddWithValue("$ns", storedDoc.Pack.Namespace);
            updateCmd.Parameters.AddWithValue("$rev", nextRev);
            updateCmd.Parameters.AddWithValue("$token", newToken);
            updateCmd.Parameters.AddWithValue("$now", now.ToString("O"));
            updateCmd.Parameters.AddWithValue("$json", canonicalJson);
            updateCmd.Parameters.AddWithValue("$sha", sha);
            updateCmd.Parameters.AddWithValue("$id", projectId);
            updateCmd.ExecuteNonQuery();

            tx.Commit();
            _ = currentSha;
            return BuildDetail(storedDoc, newToken, sha, now);
        }
    }

    public bool DeleteProject(string projectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        lock (gate)
        {
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            foreach (var sql in new[]
            {
                "DELETE FROM publish_jobs WHERE project_id = $id;",
                "DELETE FROM revisions WHERE project_id = $id;",
                "DELETE FROM projects WHERE project_id = $id;",
            })
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.Parameters.AddWithValue("$id", projectId);
                var affected = cmd.ExecuteNonQuery();
                if (sql.Contains("FROM projects", StringComparison.Ordinal))
                {
                    tx.Commit();
                    return affected > 0;
                }
            }
            tx.Commit();
            return false;
        }
    }

    public ImmutableArray<GraphRevisionSummary> ListRevisions(string projectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        lock (gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT revision_id, project_id, sequence, label, note, created_utc, sha256
                FROM revisions
                WHERE project_id = $id
                ORDER BY sequence DESC;
                """;
            cmd.Parameters.AddWithValue("$id", projectId);
            using var reader = cmd.ExecuteReader();
            var builder = ImmutableArray.CreateBuilder<GraphRevisionSummary>();
            while (reader.Read())
            {
                builder.Add(new GraphRevisionSummary(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetInt64(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    DateTimeOffset.Parse(reader.GetString(5)),
                    reader.GetString(6)));
            }
            return builder.ToImmutable();
        }
    }

    public GraphRevisionSummary CreateRevision(string projectId, string label, string? note = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        if (string.IsNullOrWhiteSpace(label))
            throw new ArgumentException("Revision label is required.", nameof(label));

        lock (gate)
        {
            using var conn = Open();
            using var tx = conn.BeginTransaction();

            using var readCmd = conn.CreateCommand();
            readCmd.Transaction = tx;
            readCmd.CommandText = "SELECT draft_json, sha256 FROM projects WHERE project_id = $id;";
            readCmd.Parameters.AddWithValue("$id", projectId);
            using var reader = readCmd.ExecuteReader();
            if (!reader.Read())
                throw new KeyNotFoundException($"Graph Studio project '{projectId}' was not found.");
            var json = reader.GetString(0);
            var sha = reader.GetString(1);
            reader.Close();

            var summary = InsertRevisionLocked(conn, tx, projectId, label.Trim(), note?.Trim() ?? "", json, sha);
            tx.Commit();
            return summary;
        }
    }

    public GraphProjectDetail RestoreRevision(string projectId, string revisionId, string expectedRevisionToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(revisionId);
        if (string.IsNullOrWhiteSpace(expectedRevisionToken))
            throw new ArgumentException("Restoring a revision requires expectedRevisionToken.", nameof(expectedRevisionToken));

        lock (gate)
        {
            using var conn = Open();
            using var tx = conn.BeginTransaction();

            using var projCmd = conn.CreateCommand();
            projCmd.Transaction = tx;
            projCmd.CommandText = "SELECT content_revision, revision_token, updated_utc, draft_json, sha256 FROM projects WHERE project_id = $id;";
            projCmd.Parameters.AddWithValue("$id", projectId);
            using var projReader = projCmd.ExecuteReader();
            if (!projReader.Read())
                throw new KeyNotFoundException($"Graph Studio project '{projectId}' was not found.");
            var currentRev = projReader.GetInt64(0);
            var currentToken = projReader.GetString(1);
            var currentUpdated = DateTimeOffset.Parse(projReader.GetString(2));
            var currentJson = projReader.GetString(3);
            var currentSha = projReader.GetString(4);
            projReader.Close();

            if (!string.Equals(currentToken, expectedRevisionToken, StringComparison.Ordinal))
            {
                throw new GraphStudioConcurrencyException(
                    "Project changed before restore; reload latest state first.",
                    currentToken,
                    currentRev,
                    currentUpdated);
            }

            using var revCmd = conn.CreateCommand();
            revCmd.Transaction = tx;
            revCmd.CommandText = "SELECT label, snapshot_json FROM revisions WHERE project_id = $pid AND revision_id = $rid;";
            revCmd.Parameters.AddWithValue("$pid", projectId);
            revCmd.Parameters.AddWithValue("$rid", revisionId);
            using var revReader = revCmd.ExecuteReader();
            if (!revReader.Read())
                throw new KeyNotFoundException($"Revision '{revisionId}' was not found for project '{projectId}'.");
            var targetLabel = revReader.GetString(0);
            var targetJson = revReader.GetString(1);
            revReader.Close();

            // Non-destructive restore: preserve existing draft verbatim before restoring (historical rows stay untouched).
            InsertRevisionLocked(conn, tx, projectId, $"Auto-backup before restore ({targetLabel})", "Automatic safety checkpoint", currentJson, currentSha);

            var nextRev = currentRev + 1;
            var restoredDoc = GraphStudioCodec.Deserialize(targetJson);
            restoredDoc = restoredDoc with
            {
                Pack = restoredDoc.Pack with
                {
                    FormatVersion = GraphStudioFormat.CurrentFormatVersion,
                    ProjectId = projectId,
                    ContentRevision = nextRev,
                },
            };
            var canonicalJson = GraphStudioCodec.Serialize(restoredDoc);
            var newSha = ComputeSha256Hex(canonicalJson);
            var newToken = MakeRevisionToken(nextRev);
            var now = DateTimeOffset.UtcNow;

            using var updCmd = conn.CreateCommand();
            updCmd.Transaction = tx;
            updCmd.CommandText = """
                UPDATE projects
                SET name = $name,
                    namespace = $ns,
                    content_revision = $rev,
                    revision_token = $token,
                    updated_utc = $now,
                    draft_json = $json,
                    sha256 = $sha
                WHERE project_id = $id;
                """;
            updCmd.Parameters.AddWithValue("$name", restoredDoc.Pack.Name);
            updCmd.Parameters.AddWithValue("$ns", restoredDoc.Pack.Namespace);
            updCmd.Parameters.AddWithValue("$rev", nextRev);
            updCmd.Parameters.AddWithValue("$token", newToken);
            updCmd.Parameters.AddWithValue("$now", now.ToString("O"));
            updCmd.Parameters.AddWithValue("$json", canonicalJson);
            updCmd.Parameters.AddWithValue("$sha", newSha);
            updCmd.Parameters.AddWithValue("$id", projectId);
            updCmd.ExecuteNonQuery();

            tx.Commit();
            return BuildDetail(GraphStudioCodec.Deserialize(canonicalJson), newToken, newSha, now);
        }
    }

    public GraphRevisionDiffResult ComputeDiff(string projectId, string fromRef, string toRef)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        lock (gate)
        {
            using var conn = Open();
            var (fromJson, fromSha) = ReadRefJsonLocked(conn, projectId, fromRef);
            var (toJson, toSha) = ReadRefJsonLocked(conn, projectId, toRef);
            return BuildDiffResult(fromRef, toRef, fromJson, fromSha, toJson, toSha);
        }
    }

    public static GraphRevisionDiffResult BuildDiffResult(
        string fromRef,
        string toRef,
        string? fromJson,
        string fromSha,
        string toJson,
        string toSha)
    {
        GraphProjectDocument? fromDoc = null;
        var fromVersion = 0;
        if (!string.IsNullOrWhiteSpace(fromJson))
            fromDoc = GraphStudioCodec.Deserialize(fromJson, out fromVersion);

        var toDoc = GraphStudioCodec.Deserialize(toJson, out var toVersion);
        var identical = string.Equals(fromJson ?? "", toJson, StringComparison.Ordinal);
        var semantic = ComputeSemanticDiff(fromDoc, toDoc, identical);
        var unified = BuildLineDiff(fromJson ?? "", toJson, fromRef, toRef);
        return new GraphRevisionDiffResult(fromRef, toRef, fromSha, toSha, fromVersion, toVersion, identical, semantic, unified);
    }

    public GraphPublishJobRecord? FindPublishJobByIdempotencyKey(string idempotencyKey)
    {
        lock (gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT job_id, project_id, idempotency_key, target_path, branch_name, base_sha, content_sha256,
                       pr_number, pr_url, status, ci_status, developer_review_required, error_message, created_utc, updated_utc
                FROM publish_jobs
                WHERE idempotency_key = $key;
                """;
            cmd.Parameters.AddWithValue("$key", idempotencyKey);
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? ReadPublishJob(reader) : null;
        }
    }

    public GraphPublishJobRecord? GetPublishJob(string projectId, string jobId)
    {
        lock (gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT job_id, project_id, idempotency_key, target_path, branch_name, base_sha, content_sha256,
                       pr_number, pr_url, status, ci_status, developer_review_required, error_message, created_utc, updated_utc
                FROM publish_jobs
                WHERE project_id = $pid AND job_id = $jid;
                """;
            cmd.Parameters.AddWithValue("$pid", projectId);
            cmd.Parameters.AddWithValue("$jid", jobId);
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? ReadPublishJob(reader) : null;
        }
    }

    public ImmutableArray<GraphPublishJobRecord> ListPublishJobs(string projectId)
    {
        lock (gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT job_id, project_id, idempotency_key, target_path, branch_name, base_sha, content_sha256,
                       pr_number, pr_url, status, ci_status, developer_review_required, error_message, created_utc, updated_utc
                FROM publish_jobs
                WHERE project_id = $pid
                ORDER BY created_utc DESC;
                """;
            cmd.Parameters.AddWithValue("$pid", projectId);
            using var reader = cmd.ExecuteReader();
            var builder = ImmutableArray.CreateBuilder<GraphPublishJobRecord>();
            while (reader.Read())
                builder.Add(ReadPublishJob(reader));
            return builder.ToImmutable();
        }
    }

    public void UpsertPublishJob(GraphPublishJobRecord job)
    {
        lock (gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO publish_jobs(
                    job_id, project_id, idempotency_key, target_path, branch_name, base_sha, content_sha256,
                    pr_number, pr_url, status, ci_status, developer_review_required, error_message, created_utc, updated_utc)
                VALUES (
                    $job_id, $project_id, $idempotency_key, $target_path, $branch_name, $base_sha, $content_sha256,
                    $pr_number, $pr_url, $status, $ci_status, $dev_review, $error_message, $created_utc, $updated_utc)
                ON CONFLICT(job_id) DO UPDATE SET
                    pr_number = excluded.pr_number,
                    pr_url = excluded.pr_url,
                    status = excluded.status,
                    ci_status = excluded.ci_status,
                    developer_review_required = excluded.developer_review_required,
                    error_message = excluded.error_message,
                    updated_utc = excluded.updated_utc;
                """;
            cmd.Parameters.AddWithValue("$job_id", job.JobId);
            cmd.Parameters.AddWithValue("$project_id", job.ProjectId);
            cmd.Parameters.AddWithValue("$idempotency_key", job.IdempotencyKey);
            cmd.Parameters.AddWithValue("$target_path", job.TargetPath);
            cmd.Parameters.AddWithValue("$branch_name", job.BranchName);
            cmd.Parameters.AddWithValue("$base_sha", job.BaseSha);
            cmd.Parameters.AddWithValue("$content_sha256", job.ContentSha256);
            cmd.Parameters.AddWithValue("$pr_number", job.PrNumber.HasValue ? job.PrNumber.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$pr_url", (object?)job.PrUrl ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$status", job.Status);
            cmd.Parameters.AddWithValue("$ci_status", (object?)job.CiStatus ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dev_review", job.DeveloperReviewRequired ? 1 : 0);
            cmd.Parameters.AddWithValue("$error_message", (object?)job.ErrorMessage ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$created_utc", job.CreatedUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$updated_utc", job.UpdatedUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    private void InitializeSchema()
    {
        lock (gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode = WAL;
                PRAGMA foreign_keys = ON;
                CREATE TABLE IF NOT EXISTS projects (
                    project_id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    namespace TEXT NOT NULL,
                    content_revision INTEGER NOT NULL,
                    revision_token TEXT NOT NULL,
                    updated_utc TEXT NOT NULL,
                    draft_json TEXT NOT NULL,
                    sha256 TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS revisions (
                    revision_id TEXT PRIMARY KEY,
                    project_id TEXT NOT NULL,
                    sequence INTEGER NOT NULL,
                    label TEXT NOT NULL,
                    note TEXT NOT NULL,
                    created_utc TEXT NOT NULL,
                    sha256 TEXT NOT NULL,
                    snapshot_json TEXT NOT NULL,
                    FOREIGN KEY (project_id) REFERENCES projects(project_id) ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS ix_revisions_project_seq ON revisions(project_id, sequence DESC);
                CREATE TABLE IF NOT EXISTS publish_jobs (
                    job_id TEXT PRIMARY KEY,
                    project_id TEXT NOT NULL,
                    idempotency_key TEXT NOT NULL UNIQUE,
                    target_path TEXT NOT NULL,
                    branch_name TEXT NOT NULL,
                    base_sha TEXT NOT NULL,
                    content_sha256 TEXT NOT NULL,
                    pr_number INTEGER,
                    pr_url TEXT,
                    status TEXT NOT NULL,
                    ci_status TEXT,
                    developer_review_required INTEGER NOT NULL,
                    error_message TEXT,
                    created_utc TEXT NOT NULL,
                    updated_utc TEXT NOT NULL,
                    FOREIGN KEY (project_id) REFERENCES projects(project_id) ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS ix_publish_jobs_project ON publish_jobs(project_id, created_utc DESC);
                """;
            cmd.ExecuteNonQuery();
        }
    }

    private SqliteConnection Open()
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
        var conn = new SqliteConnection(cs);
        conn.Open();
        return conn;
    }

    private GraphProjectDetail InsertNewProjectLocked(SqliteConnection conn, GraphProjectDocument doc, string initialNote)
    {
        using var tx = conn.BeginTransaction();
        var canonical = GraphStudioCodec.Serialize(doc);
        var sha = ComputeSha256Hex(canonical);
        var parsed = GraphStudioCodec.Deserialize(canonical);
        var now = DateTimeOffset.UtcNow;
        var token = MakeRevisionToken(parsed.Pack.ContentRevision);

        using var insertCmd = conn.CreateCommand();
        insertCmd.Transaction = tx;
        insertCmd.CommandText = """
            INSERT INTO projects(project_id, name, namespace, content_revision, revision_token, updated_utc, draft_json, sha256)
            VALUES ($id, $name, $ns, $rev, $token, $now, $json, $sha);
            """;
        insertCmd.Parameters.AddWithValue("$id", parsed.Pack.ProjectId);
        insertCmd.Parameters.AddWithValue("$name", parsed.Pack.Name);
        insertCmd.Parameters.AddWithValue("$ns", parsed.Pack.Namespace);
        insertCmd.Parameters.AddWithValue("$rev", parsed.Pack.ContentRevision);
        insertCmd.Parameters.AddWithValue("$token", token);
        insertCmd.Parameters.AddWithValue("$now", now.ToString("O"));
        insertCmd.Parameters.AddWithValue("$json", canonical);
        insertCmd.Parameters.AddWithValue("$sha", sha);
        insertCmd.ExecuteNonQuery();

        InsertRevisionLocked(conn, tx, parsed.Pack.ProjectId, "Initial revision", initialNote, canonical, sha);
        tx.Commit();
        return BuildDetail(parsed, token, sha, now);
    }

    private static GraphRevisionSummary InsertRevisionLocked(
        SqliteConnection conn,
        SqliteTransaction tx,
        string projectId,
        string label,
        string note,
        string json,
        string sha)
    {
        using var seqCmd = conn.CreateCommand();
        seqCmd.Transaction = tx;
        seqCmd.CommandText = "SELECT COALESCE(MAX(sequence), 0) + 1 FROM revisions WHERE project_id = $pid;";
        seqCmd.Parameters.AddWithValue("$pid", projectId);
        var nextSeq = Convert.ToInt64(seqCmd.ExecuteScalar());

        var revId = $"rev-{nextSeq}-{Guid.NewGuid().ToString("N")[..8]}";
        var now = DateTimeOffset.UtcNow;

        using var insCmd = conn.CreateCommand();
        insCmd.Transaction = tx;
        insCmd.CommandText = """
            INSERT INTO revisions(revision_id, project_id, sequence, label, note, created_utc, sha256, snapshot_json)
            VALUES ($rid, $pid, $seq, $label, $note, $now, $sha, $json);
            """;
        insCmd.Parameters.AddWithValue("$rid", revId);
        insCmd.Parameters.AddWithValue("$pid", projectId);
        insCmd.Parameters.AddWithValue("$seq", nextSeq);
        insCmd.Parameters.AddWithValue("$label", label);
        insCmd.Parameters.AddWithValue("$note", note);
        insCmd.Parameters.AddWithValue("$now", now.ToString("O"));
        insCmd.Parameters.AddWithValue("$sha", sha);
        insCmd.Parameters.AddWithValue("$json", json);
        insCmd.ExecuteNonQuery();

        return new GraphRevisionSummary(revId, projectId, nextSeq, label, note, now, sha);
    }

    private static (string Json, string Sha256) ReadRefJsonLocked(SqliteConnection conn, string projectId, string reference)
    {
        if (string.Equals(reference, "draft", StringComparison.OrdinalIgnoreCase))
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT draft_json, sha256 FROM projects WHERE project_id = $pid;";
            cmd.Parameters.AddWithValue("$pid", projectId);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
                throw new KeyNotFoundException($"Project '{projectId}' was not found.");
            return (reader.GetString(0), reader.GetString(1));
        }

        using var revCmd = conn.CreateCommand();
        revCmd.CommandText = "SELECT snapshot_json, sha256 FROM revisions WHERE project_id = $pid AND revision_id = $rid;";
        revCmd.Parameters.AddWithValue("$pid", projectId);
        revCmd.Parameters.AddWithValue("$rid", reference);
        using var revReader = revCmd.ExecuteReader();
        if (!revReader.Read())
            throw new KeyNotFoundException($"Revision '{reference}' was not found for project '{projectId}'.");
        return (revReader.GetString(0), revReader.GetString(1));
    }

    private static string EnsureUnusedProjectIdLocked(SqliteConnection conn, string baseId)
    {
        var candidate = baseId;
        var suffix = 2;
        while (true)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM projects WHERE project_id = $id LIMIT 1;";
            cmd.Parameters.AddWithValue("$id", candidate);
            if (cmd.ExecuteScalar() is null)
                return candidate;
            candidate = $"{baseId}-{suffix++}";
        }
    }

    private static GraphProjectDetail BuildDetail(GraphProjectDocument doc, string token, string sha, DateTimeOffset updatedUtc)
    {
        var validation = GraphStudioValidator.Validate(doc, forActiveSimulationPublication: false);
        var compiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(doc);
        return new GraphProjectDetail(
            doc,
            token,
            sha,
            updatedUtc,
            validation,
            compiled.Succeeded,
            compiled.Catalog?.Nodes.Length ?? 0);
    }

    private static GraphPublishJobRecord ReadPublishJob(SqliteDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetInt32(7),
            reader.IsDBNull(8) ? null : reader.GetString(8),
            reader.GetString(9),
            reader.IsDBNull(10) ? null : reader.GetString(10),
            reader.GetInt32(11) != 0,
            reader.IsDBNull(12) ? null : reader.GetString(12),
            DateTimeOffset.Parse(reader.GetString(13)),
            DateTimeOffset.Parse(reader.GetString(14)));

    private static GraphSemanticDiff ComputeSemanticDiff(GraphProjectDocument? fromDoc, GraphProjectDocument toDoc, bool identical)
    {
        var fromGraphs = fromDoc?.Graphs ?? ImmutableArray<GraphDefinition>.Empty;

        var fromLayers = fromGraphs.SelectMany(g => g.Layers.IsDefault ? [] : g.Layers).ToDictionary(l => l.Id, l => l, StringComparer.Ordinal);
        var toLayers = toDoc.Graphs.SelectMany(g => g.Layers.IsDefault ? [] : g.Layers).ToDictionary(l => l.Id, l => l, StringComparer.Ordinal);
        DiffKeyed(fromLayers, toLayers, l => GraphStudioCodec.ToJsonElement(l), out var addL, out var remL, out var modL);

        var fromBoards = fromGraphs.SelectMany(g => g.Boards.IsDefault ? [] : g.Boards).ToDictionary(b => b.Id, b => b, StringComparer.Ordinal);
        var toBoards = toDoc.Graphs.SelectMany(g => g.Boards.IsDefault ? [] : g.Boards).ToDictionary(b => b.Id, b => b, StringComparer.Ordinal);
        DiffKeyed(fromBoards, toBoards, b => GraphStudioCodec.ToJsonElement(b), out var addB, out var remB, out var modB);

        var reparentedBoards = ImmutableArray.CreateBuilder<string>();
        foreach (var id in fromBoards.Keys.Intersect(toBoards.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            var layerChanged = !string.Equals(fromBoards[id].LayerId, toBoards[id].LayerId, StringComparison.Ordinal);
            var parentChanged = !string.Equals(fromBoards[id].ParentBoardId, toBoards[id].ParentBoardId, StringComparison.Ordinal);
            if (layerChanged || parentChanged)
            {
                var fromLoc = string.IsNullOrWhiteSpace(fromBoards[id].ParentBoardId)
                    ? fromBoards[id].LayerId
                    : $"{fromBoards[id].LayerId}/{fromBoards[id].ParentBoardId}";
                var toLoc = string.IsNullOrWhiteSpace(toBoards[id].ParentBoardId)
                    ? toBoards[id].LayerId
                    : $"{toBoards[id].LayerId}/{toBoards[id].ParentBoardId}";
                reparentedBoards.Add($"{id}: {fromLoc} -> {toLoc}");
            }
        }

        var fromNodes = fromGraphs.SelectMany(g => g.Nodes.IsDefault ? [] : g.Nodes).ToDictionary(n => n.Id, n => n, StringComparer.Ordinal);
        var toNodes = toDoc.Graphs.SelectMany(g => g.Nodes.IsDefault ? [] : g.Nodes).ToDictionary(n => n.Id, n => n, StringComparer.Ordinal);
        DiffKeyed(fromNodes, toNodes, n => GraphStudioCodec.ToJsonElement(n), out var addN, out var remN, out var modN);

        var movedNodes = ImmutableArray.CreateBuilder<string>();
        foreach (var id in fromNodes.Keys.Intersect(toNodes.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!string.Equals(fromNodes[id].HomeBoardId, toNodes[id].HomeBoardId, StringComparison.Ordinal))
                movedNodes.Add($"{id}: {fromNodes[id].HomeBoardId} -> {toNodes[id].HomeBoardId}");
        }

        var fromEdges = fromGraphs.SelectMany(g => g.Edges.IsDefault ? [] : g.Edges).ToDictionary(e => e.Id, e => e, StringComparer.Ordinal);
        var toEdges = toDoc.Graphs.SelectMany(g => g.Edges.IsDefault ? [] : g.Edges).ToDictionary(e => e.Id, e => e, StringComparer.Ordinal);
        DiffKeyed(fromEdges, toEdges, e => GraphStudioCodec.ToJsonElement(e), out var addE, out var remE, out var modE);

        var fromRefsMap = (fromDoc?.Presentation.References ?? ImmutableArray<GraphNodeReference>.Empty).ToDictionary(r => r.Id, r => r, StringComparer.Ordinal);
        var toRefsMap = (toDoc.Presentation.References.IsDefault ? ImmutableArray<GraphNodeReference>.Empty : toDoc.Presentation.References).ToDictionary(r => r.Id, r => r, StringComparer.Ordinal);
        var addR = toRefsMap.Keys.Except(fromRefsMap.Keys).OrderBy(x => x, StringComparer.Ordinal).ToImmutableArray();
        var remR = fromRefsMap.Keys.Except(toRefsMap.Keys).OrderBy(x => x, StringComparer.Ordinal).ToImmutableArray();

        var schemaChanges = ImmutableArray.CreateBuilder<string>();
        var fromNt = (fromDoc?.Schema.NodeTypes ?? ImmutableArray<GraphNodeType>.Empty).ToDictionary(x => x.Id, StringComparer.Ordinal);
        var toNt = toDoc.Schema.NodeTypes.ToDictionary(x => x.Id, StringComparer.Ordinal);
        foreach (var id in toNt.Keys.Except(fromNt.Keys).OrderBy(x => x, StringComparer.Ordinal)) schemaChanges.Add($"+ node-type:{id}");
        foreach (var id in fromNt.Keys.Except(toNt.Keys).OrderBy(x => x, StringComparer.Ordinal)) schemaChanges.Add($"- node-type:{id}");
        foreach (var id in toNt.Keys.Intersect(fromNt.Keys).OrderBy(x => x, StringComparer.Ordinal))
            if (!GraphStudioCodec.JsonElementsEqual(GraphStudioCodec.ToJsonElement(fromNt[id]), GraphStudioCodec.ToJsonElement(toNt[id])))
                schemaChanges.Add($"~ node-type:{id}");

        var fromEt = (fromDoc?.Schema.EdgeTypes ?? ImmutableArray<GraphEdgeType>.Empty).ToDictionary(x => x.Id, StringComparer.Ordinal);
        var toEt = toDoc.Schema.EdgeTypes.ToDictionary(x => x.Id, StringComparer.Ordinal);
        foreach (var id in toEt.Keys.Except(fromEt.Keys).OrderBy(x => x, StringComparer.Ordinal)) schemaChanges.Add($"+ edge-type:{id}");
        foreach (var id in fromEt.Keys.Except(toEt.Keys).OrderBy(x => x, StringComparer.Ordinal)) schemaChanges.Add($"- edge-type:{id}");
        foreach (var id in toEt.Keys.Intersect(fromEt.Keys).OrderBy(x => x, StringComparer.Ordinal))
            if (!GraphStudioCodec.JsonElementsEqual(GraphStudioCodec.ToJsonElement(fromEt[id]), GraphStudioCodec.ToJsonElement(toEt[id])))
                schemaChanges.Add($"~ edge-type:{id}");

        var fromPr = (fromDoc?.Schema.PropertyDefinitions ?? ImmutableArray<GraphPropertyDefinition>.Empty).ToDictionary(x => x.Id, StringComparer.Ordinal);
        var toPr = toDoc.Schema.PropertyDefinitions.ToDictionary(x => x.Id, StringComparer.Ordinal);
        foreach (var id in toPr.Keys.Except(fromPr.Keys).OrderBy(x => x, StringComparer.Ordinal)) schemaChanges.Add($"+ property:{id}");
        foreach (var id in fromPr.Keys.Except(toPr.Keys).OrderBy(x => x, StringComparer.Ordinal)) schemaChanges.Add($"- property:{id}");
        foreach (var id in toPr.Keys.Intersect(fromPr.Keys).OrderBy(x => x, StringComparer.Ordinal))
            if (!GraphStudioCodec.JsonElementsEqual(GraphStudioCodec.ToJsonElement(fromPr[id]), GraphStudioCodec.ToJsonElement(toPr[id])))
                schemaChanges.Add($"~ property:{id}");

        // Presentation/layout changes (distinguishable from semantic graph changes)
        var layoutChanges = ImmutableArray.CreateBuilder<string>();
        AppendPresentationDiff("layer-layout", fromDoc?.Presentation.Layers, toDoc.Presentation.Layers, layoutChanges);
        AppendPresentationDiff("board-layout", fromDoc?.Presentation.Boards, toDoc.Presentation.Boards, layoutChanges);
        AppendPresentationDiff("node-layout", fromDoc?.Presentation.Nodes, toDoc.Presentation.Nodes, layoutChanges);
        AppendPresentationDiff("edge-anchor", fromDoc?.Presentation.EdgeAnchors, toDoc.Presentation.EdgeAnchors, layoutChanges);
        foreach (var id in fromRefsMap.Keys.Intersect(toRefsMap.Keys).OrderBy(x => x, StringComparer.Ordinal))
            if (!GraphStudioCodec.JsonElementsEqual(GraphStudioCodec.ToJsonElement(fromRefsMap[id]), GraphStudioCodec.ToJsonElement(toRefsMap[id])))
                layoutChanges.Add($"~ reference-layout:{id}");

        var fromViews = (fromDoc?.Presentation.SavedViews ?? ImmutableArray<GraphSavedView>.Empty).ToDictionary(v => v.Id, StringComparer.Ordinal);
        var toViews = (toDoc.Presentation.SavedViews.IsDefault ? ImmutableArray<GraphSavedView>.Empty : toDoc.Presentation.SavedViews).ToDictionary(v => v.Id, StringComparer.Ordinal);
        foreach (var id in toViews.Keys.Except(fromViews.Keys).OrderBy(x => x, StringComparer.Ordinal)) layoutChanges.Add($"+ saved-view:{id}");
        foreach (var id in fromViews.Keys.Except(toViews.Keys).OrderBy(x => x, StringComparer.Ordinal)) layoutChanges.Add($"- saved-view:{id}");
        foreach (var id in toViews.Keys.Intersect(fromViews.Keys).OrderBy(x => x, StringComparer.Ordinal))
            if (!GraphStudioCodec.JsonElementsEqual(GraphStudioCodec.ToJsonElement(fromViews[id]), GraphStudioCodec.ToJsonElement(toViews[id])))
                layoutChanges.Add($"~ saved-view:{id}");

        var packMetadataChanged = fromDoc is not null
            && (!string.Equals(fromDoc.Pack.Name, toDoc.Pack.Name, StringComparison.Ordinal)
                || !string.Equals(fromDoc.Pack.Description, toDoc.Pack.Description, StringComparison.Ordinal)
                || !string.Equals(fromDoc.Pack.Namespace, toDoc.Pack.Namespace, StringComparison.Ordinal)
                || !string.Equals(fromDoc.Pack.PackVersion, toDoc.Pack.PackVersion, StringComparison.Ordinal));

        var reparented = reparentedBoards.ToImmutable();
        var moved = movedNodes.ToImmutable();
        var schemaList = schemaChanges.ToImmutable();
        var layoutList = layoutChanges.ToImmutable();

        var hasSemanticChanges = packMetadataChanged
            || !addL.IsEmpty || !remL.IsEmpty || !modL.IsEmpty
            || !addB.IsEmpty || !remB.IsEmpty || !modB.IsEmpty
            || !reparented.IsEmpty || !moved.IsEmpty
            || !addN.IsEmpty || !remN.IsEmpty || !modN.IsEmpty
            || !addE.IsEmpty || !remE.IsEmpty || !modE.IsEmpty
            || !addR.IsEmpty || !remR.IsEmpty
            || !schemaList.IsEmpty;

        var isLayoutOnly = !identical && !hasSemanticChanges && !layoutList.IsEmpty;

        return new GraphSemanticDiff(
            addL, remL, modL,
            addB, remB, modB,
            reparented, moved,
            addN, remN, modN,
            addE, remE, modE,
            addR, remR,
            schemaList,
            layoutList,
            isLayoutOnly);
    }

    private static void AppendPresentationDiff<T>(
        string kind,
        ImmutableDictionary<string, T>? fromDict,
        ImmutableDictionary<string, T>? toDict,
        ImmutableArray<string>.Builder target)
    {
        var a = fromDict ?? ImmutableDictionary<string, T>.Empty;
        var b = toDict ?? ImmutableDictionary<string, T>.Empty;
        foreach (var id in b.Keys.Except(a.Keys).OrderBy(k => k, StringComparer.Ordinal))
            target.Add($"+ {kind}:{id}");
        foreach (var id in a.Keys.Except(b.Keys).OrderBy(k => k, StringComparer.Ordinal))
            target.Add($"- {kind}:{id}");
        foreach (var id in a.Keys.Intersect(b.Keys).OrderBy(k => k, StringComparer.Ordinal))
            if (!GraphStudioCodec.JsonElementsEqual(GraphStudioCodec.ToJsonElement(a[id]), GraphStudioCodec.ToJsonElement(b[id])))
                target.Add($"~ {kind}:{id}");
    }

    private static void DiffKeyed<T>(
        Dictionary<string, T> fromMap,
        Dictionary<string, T> toMap,
        Func<T, System.Text.Json.JsonElement> toJson,
        out ImmutableArray<string> added,
        out ImmutableArray<string> removed,
        out ImmutableArray<string> modified)
    {
        added = [.. toMap.Keys.Except(fromMap.Keys).OrderBy(k => k, StringComparer.Ordinal)];
        removed = [.. fromMap.Keys.Except(toMap.Keys).OrderBy(k => k, StringComparer.Ordinal)];
        var mod = ImmutableArray.CreateBuilder<string>();
        foreach (var key in fromMap.Keys.Intersect(toMap.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!GraphStudioCodec.JsonElementsEqual(toJson(fromMap[key]), toJson(toMap[key])))
                mod.Add(key);
        }
        modified = mod.ToImmutable();
    }

    private static string BuildLineDiff(string fromText, string toText, string fromLabel, string toLabel)
    {
        var a = fromText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var b = toText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var sb = new StringBuilder();
        sb.AppendLine($"--- {fromLabel}");
        sb.AppendLine($"+++ {toLabel}");

        var i = 0;
        var j = 0;
        var changedLines = 0;
        const int maxLines = 400;
        while ((i < a.Length || j < b.Length) && changedLines < maxLines)
        {
            if (i < a.Length && j < b.Length && string.Equals(a[i], b[j], StringComparison.Ordinal))
            {
                i++;
                j++;
                continue;
            }

            var syncA = -1;
            var syncB = -1;
            for (var look = 1; look <= 12 && syncA < 0 && syncB < 0; look++)
            {
                if (i + look < a.Length && j < b.Length && string.Equals(a[i + look], b[j], StringComparison.Ordinal))
                    syncA = i + look;
                else if (j + look < b.Length && i < a.Length && string.Equals(a[i], b[j + look], StringComparison.Ordinal))
                    syncB = j + look;
            }

            if (syncA >= 0)
            {
                while (i < syncA && changedLines < maxLines)
                {
                    sb.AppendLine($"- {a[i++]}");
                    changedLines++;
                }
            }
            else if (syncB >= 0)
            {
                while (j < syncB && changedLines < maxLines)
                {
                    sb.AppendLine($"+ {b[j++]}");
                    changedLines++;
                }
            }
            else
            {
                if (i < a.Length)
                {
                    sb.AppendLine($"- {a[i++]}");
                    changedLines++;
                }
                if (j < b.Length && changedLines < maxLines)
                {
                    sb.AppendLine($"+ {b[j++]}");
                    changedLines++;
                }
            }
        }

        if (changedLines >= maxLines)
            sb.AppendLine("... (diff truncated for readability; full JSON is exported deterministically)");

        return sb.ToString();
    }

    private static string MakeSlug(string raw)
    {
        var sb = new StringBuilder();
        var prevDash = false;
        foreach (var ch in raw.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
                prevDash = false;
            }
            else if (!prevDash && sb.Length > 0)
            {
                sb.Append('-');
                prevDash = true;
            }
        }
        var trimmed = sb.ToString().Trim('-');
        return string.IsNullOrEmpty(trimmed) ? "graph-project" : trimmed[..Math.Min(48, trimmed.Length)];
    }

    private static string MakeUniqueSlug(string raw) => MakeSlug(raw);

    private static string MakeRevisionToken(long revision) =>
        $"r{revision}-{Guid.NewGuid().ToString("N")[..10]}";

    public static string ComputeSha256Hex(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexStringLower(hash);
    }
}
