using System.Text.Json;
using Quasar.Simulation;
using Quasar.Simulation.Graphs;

namespace Quasar.Server.GraphStudio;

public sealed record CreateGraphProjectRequest(
    string Template,
    string? Name = null,
    string? ProjectId = null,
    string? Namespace = null,
    string? ImportJson = null);

public sealed record SaveGraphDraftRequest(
    string ExpectedRevisionToken,
    JsonElement Document,
    int? ClientFormatVersion = null);

public sealed record CreateGraphRevisionRequest(
    string Label,
    string? Note = null);

public sealed record RestoreGraphRevisionRequest(
    string ExpectedRevisionToken);

public sealed record AnalyzeImpactRequest(
    string Kind,
    string? GraphId,
    string TargetId);

public sealed record PublishPreviewRequest(
    string TargetSlug);

public sealed record PublishSubmitRequest(
    string TargetSlug,
    string? ExpectedBaseSha = null,
    string? Title = null,
    string? Notes = null);

public static class GraphStudioEndpoints
{
    public static void MapGraphStudioEndpoints(this WebApplication app)
    {
        app.MapGet("/api/graph-studio/projects", (GraphStudioStore store) =>
        {
            store.EnsureSeededDefaults();
            return Results.Ok(new { projects = store.ListProjects() });
        });

        app.MapPost("/api/graph-studio/projects", (CreateGraphProjectRequest request, GraphStudioStore store) =>
        {
            try
            {
                var created = store.CreateProject(
                    request.Template,
                    request.Name,
                    request.ProjectId,
                    request.Namespace,
                    request.ImportJson);
                return Results.Ok(created);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException or NotSupportedException or JsonException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapGet("/api/graph-studio/projects/{projectId}", (string projectId, GraphStudioStore store) =>
        {
            var project = store.GetProject(projectId);
            return project is null
                ? Results.NotFound(new { error = $"Project '{projectId}' not found." })
                : Results.Ok(project);
        });

        app.MapPost("/api/graph-studio/projects/{projectId}/draft", (string projectId, SaveGraphDraftRequest request, HttpContext httpContext, GraphStudioStore store) =>
        {
            try
            {
                var declaredClientVersion = request.ClientFormatVersion;
                if (declaredClientVersion is null
                    && httpContext.Request.Headers.TryGetValue("X-Quasar-GraphStudio-Format", out var headerVal)
                    && int.TryParse(headerVal.ToString(), out var parsedHeader))
                {
                    declaredClientVersion = parsedHeader;
                }

                if (declaredClientVersion != GraphStudioFormat.CurrentFormatVersion)
                {
                    return Results.BadRequest(new
                    {
                        error = $"This Graph Studio host requires a formatVersion {GraphStudioFormat.CurrentFormatVersion} client (received '{declaredClientVersion?.ToString() ?? "legacy/unspecified"}'). Reload Graph Studio before saving so multi-board layout fields are not lost.",
                        code = "unsupported-format-version",
                        requiredFormatVersion = GraphStudioFormat.CurrentFormatVersion,
                    });
                }

                if (request.Document.ValueKind != JsonValueKind.Object)
                    return Results.BadRequest(new { error = "Draft document payload must be a JSON object." });

                var saved = store.SaveDraftFromJson(projectId, request.Document.GetRawText(), request.ExpectedRevisionToken);
                return Results.Ok(saved);
            }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
            catch (GraphStudioConcurrencyException ex)
            {
                return Results.Conflict(new
                {
                    error = ex.Message,
                    code = "concurrency-conflict",
                    currentRevisionToken = ex.CurrentRevisionToken,
                    currentContentRevision = ex.CurrentContentRevision,
                    updatedUtc = ex.UpdatedUtc,
                });
            }
            catch (NotSupportedException ex)
            {
                return Results.BadRequest(new
                {
                    error = ex.Message,
                    code = "unsupported-format-version",
                    requiredFormatVersion = GraphStudioFormat.CurrentFormatVersion,
                });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException or JsonException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/graph-studio/projects/{projectId}/delete", (string projectId, GraphStudioStore store) =>
        {
            var deleted = store.DeleteProject(projectId);
            return deleted
                ? Results.Ok(new { deleted = true, projectId })
                : Results.NotFound(new { error = $"Project '{projectId}' not found." });
        });

        app.MapPost("/api/graph-studio/projects/{projectId}/impact", (string projectId, AnalyzeImpactRequest request, GraphStudioStore store) =>
        {
            var project = store.GetProject(projectId);
            if (project is null)
                return Results.NotFound(new { error = $"Project '{projectId}' not found." });

            return request.Kind switch
            {
                "node" when !string.IsNullOrWhiteSpace(request.GraphId) =>
                    Results.Ok(GraphStudioValidator.AnalyzeNodeDeletion(project.Document, request.GraphId, request.TargetId)),
                "board" when !string.IsNullOrWhiteSpace(request.GraphId) =>
                    Results.Ok(GraphStudioValidator.AnalyzeBoardDeletion(project.Document, request.GraphId, request.TargetId)),
                "layer" when !string.IsNullOrWhiteSpace(request.GraphId) =>
                    Results.Ok(GraphStudioValidator.AnalyzeLayerDeletion(project.Document, request.GraphId, request.TargetId)),
                "node-type" or "edge-type" or "property" =>
                    Results.Ok(GraphStudioValidator.AnalyzeSchemaElementImpact(project.Document, request.Kind, request.TargetId)),
                _ => Results.BadRequest(new { error = $"Unsupported impact analysis request kind '{request.Kind}'." }),
            };
        });

        app.MapGet("/api/graph-studio/projects/{projectId}/revisions", (string projectId, GraphStudioStore store) =>
        {
            if (store.GetProject(projectId) is null)
                return Results.NotFound(new { error = $"Project '{projectId}' not found." });
            return Results.Ok(new { revisions = store.ListRevisions(projectId) });
        });

        app.MapPost("/api/graph-studio/projects/{projectId}/revisions", (string projectId, CreateGraphRevisionRequest request, GraphStudioStore store) =>
        {
            try
            {
                var rev = store.CreateRevision(projectId, request.Label, request.Note);
                return Results.Ok(rev);
            }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        app.MapGet("/api/graph-studio/projects/{projectId}/revisions/diff", (string projectId, string from, string to, GraphStudioStore store) =>
        {
            try
            {
                var diff = store.ComputeDiff(projectId, from, to);
                return Results.Ok(diff);
            }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        app.MapPost("/api/graph-studio/projects/{projectId}/revisions/{revisionId}/restore", (
            string projectId,
            string revisionId,
            RestoreGraphRevisionRequest request,
            GraphStudioStore store) =>
        {
            try
            {
                var restored = store.RestoreRevision(projectId, revisionId, request.ExpectedRevisionToken);
                return Results.Ok(restored);
            }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
            catch (GraphStudioConcurrencyException ex)
            {
                return Results.Conflict(new
                {
                    error = ex.Message,
                    code = "concurrency-conflict",
                    currentRevisionToken = ex.CurrentRevisionToken,
                    currentContentRevision = ex.CurrentContentRevision,
                    updatedUtc = ex.UpdatedUtc,
                });
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        app.MapGet("/api/graph-studio/projects/{projectId}/export", (string projectId, GraphStudioStore store) =>
        {
            var project = store.GetProject(projectId);
            if (project is null)
                return Results.NotFound(new { error = $"Project '{projectId}' not found." });
            var json = GraphStudioCodec.Serialize(project.Document);
            var safeName = $"{project.Document.Pack.ProjectId}.graph.json";
            return Results.Text(json, "application/json; charset=utf-8") is IResult res
                ? new FileContentResultWithName(json, safeName)
                : Results.NotFound();
        });

        app.MapPost("/api/graph-studio/projects/{projectId}/publish/preview", async (
            string projectId,
            PublishPreviewRequest request,
            GraphStudioGitHubPublisher publisher,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var preview = await publisher.PreviewAsync(projectId, request.TargetSlug, cancellationToken);
                return Results.Ok(preview);
            }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        app.MapPost("/api/graph-studio/projects/{projectId}/publish/submit", async (
            string projectId,
            PublishSubmitRequest request,
            GraphStudioGitHubPublisher publisher,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var job = await publisher.SubmitAsync(
                    projectId,
                    request.TargetSlug,
                    request.ExpectedBaseSha,
                    request.Title,
                    request.Notes,
                    cancellationToken);
                return Results.Ok(job);
            }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
            catch (GitHubPublishingConflictException ex) { return Results.Conflict(new { error = ex.Message, code = "publish-conflict" }); }
            catch (GitHubPublishingAuthException ex) { return Results.Json(new { error = ex.Message, code = "publish-auth" }, statusCode: StatusCodes.Status422UnprocessableEntity); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapGet("/api/graph-studio/projects/{projectId}/publish/jobs", (string projectId, GraphStudioStore store) =>
        {
            if (store.GetProject(projectId) is null)
                return Results.NotFound(new { error = $"Project '{projectId}' not found." });
            return Results.Ok(new { jobs = store.ListPublishJobs(projectId) });
        });

        app.MapPost("/api/graph-studio/projects/{projectId}/publish/jobs/{jobId}/refresh", async (
            string projectId,
            string jobId,
            GraphStudioGitHubPublisher publisher,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var updated = await publisher.RefreshJobAsync(projectId, jobId, cancellationToken);
                return Results.Ok(updated);
            }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
            catch (GitHubPublishingAuthException ex) { return Results.Json(new { error = ex.Message, code = "publish-auth" }, statusCode: StatusCodes.Status422UnprocessableEntity); }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // Apply a validated tech-graph draft locally to Quasar's active runtime technology catalog
        // for immediate local test play (never alters saved campaign unlock ledgers or core 14 IDs).
        app.MapPost("/api/graph-studio/projects/{projectId}/apply-test-tech", (string projectId, GraphStudioStore store) =>
        {
            var project = store.GetProject(projectId);
            if (project is null)
                return Results.NotFound(new { error = $"Project '{projectId}' not found." });

            var compiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(project.Document);
            if (!compiled.Succeeded || compiled.Catalog is null)
                return Results.BadRequest(new { error = "Project failed C# technology compilation.", validation = compiled.Validation });

            if (!TechnologyCatalog.TryApplyValidatedOverride(compiled.Catalog, out var reason))
                return Results.BadRequest(new { error = reason });

            return Results.Ok(new
            {
                applied = true,
                nodeCount = compiled.Catalog.Nodes.Length,
                starterCount = compiled.Catalog.StarterTechIds.Length,
                sourceNamespace = compiled.Catalog.SourceNamespace,
                contentRevision = compiled.Catalog.ContentRevision,
            });
        });

        app.MapGet("/api/graph-studio/runtime-tech-status", () =>
            Results.Ok(new
            {
                usingOverride = TechnologyCatalog.IsUsingCustomOverride,
                sourceLabel = TechnologyCatalog.ActiveSourceLabel,
                nodeCount = TechnologyCatalog.Nodes.Length,
            }));

        app.MapPost("/api/graph-studio/runtime-tech-reset", () =>
        {
            TechnologyCatalog.ResetToBuiltIn();
            return Results.Ok(new
            {
                usingOverride = false,
                sourceLabel = TechnologyCatalog.ActiveSourceLabel,
                nodeCount = TechnologyCatalog.Nodes.Length,
            });
        });

        // Standalone SPA route for /graph-studio/
        app.MapGet("/graph-studio/{**rest}", (IWebHostEnvironment env) =>
        {
            var webRoot = env.WebRootPath;
            if (string.IsNullOrEmpty(webRoot))
                return Results.NotFound();
            var index = Path.Combine(webRoot, "graph-studio", "index.html");
            return File.Exists(index)
                ? Results.File(index, "text/html; charset=utf-8")
                : Results.NotFound();
        });
    }

    private sealed class FileContentResultWithName(string json, string fileName) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.ContentType = "application/json; charset=utf-8";
            httpContext.Response.Headers.ContentDisposition = $"attachment; filename=\"{fileName}\"";
            await httpContext.Response.WriteAsync(json);
        }
    }
}
