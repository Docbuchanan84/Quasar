using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Quasar.Server;

namespace Quasar.Mcp;

internal sealed record BatchReadItem(
    string Path,
    Dictionary<string, string?>? Query = null,
    string[]? Select = null,
    bool Shape = false,
    string? Key = null);

[McpServerToolType]
internal sealed class QuasarTools(QuasarGame game)
{
    private const string Lab = "/api/lab";
    private const string CampaignStatus = "/api/campaigns/status";
    private const string LabCommands = "/api/lab/commands";
    private const string ShellState = "/api/shell/state";

    [McpServerTool(Name = "quasar_status", ReadOnly = true, OpenWorld = true)]
    [Description("Identify this Quasar connection and inspect the foreground campaign, continue target, clock, session revisions, and compact saved-campaign summaries.")]
    public async Task<CallToolResult> Status(CancellationToken cancellationToken)
    {
        var state = await game.Send(HttpMethod.Get, ShellState, null, null, cancellationToken);
        if (!state.Succeeded) return QuasarGame.Result(state);
        var shell = state.Data!.Value;
        return QuasarGame.Text(new
        {
            target = game.Target,
            foreground = shell.GetProperty("foreground"),
            continueTarget = shell.GetProperty("continueTarget"),
            legacy = shell.GetProperty("legacy"),
            seeded = shell.GetProperty("seeded"),
            savedCampaigns = shell.GetProperty("storedCampaigns").GetArrayLength(),
            saves = QuasarBriefing.SummarizeSaves(shell, maxItems: 12)
        });
    }

    [McpServerTool(Name = "quasar_routes", ReadOnly = true, OpenWorld = false)]
    [Description("List, group, or describe gameplay API route contracts (query params, route params, and POST JSON body schemas) from the installed build.")]
    public CallToolResult Routes(
        [Description("Optional route prefix, such as /api/universe/economy.")] string? prefix = null,
        [Description("Optional exact route path (or 'POST /api/...') to inspect its query/body contract without reading server source.")] string? path = null,
        [Description("When true (or when path is set), returns parameter and JSON body schemas for matching routes (up to 12).")] bool describe = false,
        [Description("When true, returns compact prefix counts instead of listing every route.")] bool grouped = false)
    {
        if (!string.IsNullOrWhiteSpace(path) || describe)
        {
            return QuasarGame.Text(new
            {
                target = game.Target,
                source = "installed-build",
                contracts = game.DescribeRoutes(path, prefix)
            }, omitNulls: true);
        }

        if (grouped)
        {
            return QuasarGame.Text(new
            {
                target = game.Target,
                source = "installed-build",
                groups = game.GroupedRoutes(prefix)
            });
        }

        return QuasarGame.Text(new
        {
            target = game.Target,
            source = "installed-build",
            routes = game.Routes(prefix)
        });
    }

    [McpServerTool(Name = "quasar_brief", ReadOnly = true, OpenWorld = true)]
    [Description("Return a compact, high-signal campaign digest (~300-600 tokens) in one call instead of multiple raw reads. Scopes: overview, fleet, economy, engineering, events, saves.")]
    public Task<CallToolResult> Brief(
        CancellationToken cancellationToken,
        [Description("Brief scope: overview (default), fleet, economy, engineering, events, or saves.")] string scope = "overview",
        [Description("Optional campaign family override: legacy or seeded. Auto-detected when omitted.")] string? family = null,
        [Description("Optional systemId for fleet or economy drill-down.")] string? systemId = null,
        [Description("Optional bodyId (with systemId) for body-level economy facility summary.")] string? bodyId = null,
        [Description("Maximum items per list (1-50, default 15).")] int maxItems = 15,
        [Description("Optional minimum tick filter for events scope.")] long? sinceTicks = null)
        => QuasarBriefing.BuildBriefAsync(game, scope, family, systemId, bodyId, maxItems, sinceTicks, cancellationToken);

    [McpServerTool(Name = "quasar_batch", ReadOnly = true, OpenWorld = true)]
    [Description("Execute up to 8 read-only GET gameplay requests in a single turn with per-request select or shape projection.")]
    public async Task<CallToolResult> Batch(
        [Description("List of GET requests (up to 8), each with path and optional query, select, shape, and key.")] BatchReadItem[] requests,
        CancellationToken cancellationToken,
        [Description("Omit null properties from returned objects (default true).")] bool omitNulls = true,
        [Description("Optional total output character cap (1000-24000, default 12000).")] int? maxChars = null)
    {
        if (requests is null || requests.Length == 0 || requests.Length > 8)
            return Error("Provide between 1 and 8 read requests in requests.");

        var results = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (var i = 0; i < requests.Length; i++)
        {
            var req = requests[i];
            var key = string.IsNullOrWhiteSpace(req.Key) ? $"{i}:{req.Path}" : req.Key!;
            var resp = await game.Send(HttpMethod.Get, req.Path, null, req.Query, cancellationToken);
            if (!resp.Succeeded || resp.Data is null)
            {
                results[key] = new { status = resp.Status, data = resp.Data };
                continue;
            }

            var doc = resp.Data.Value;
            if (req.Shape)
            {
                results[key] = new { status = resp.Status, shape = JsonQuery.Outline(doc, maxDepth: 3) };
            }
            else if (req.Select is { Length: > 0 })
            {
                var (selected, missing) = JsonQuery.Select(doc, req.Select, omitNulls);
                results[key] = missing.Length > 0
                    ? (object)new { status = resp.Status, data = selected, missingPointers = missing }
                    : new { status = resp.Status, data = selected };
            }
            else
            {
                results[key] = new
                {
                    status = resp.Status,
                    data = omitNulls ? JsonQuery.ToNode(doc, omitNulls: true) : (object)doc
                };
            }
        }

        return QuasarGame.Text(new { target = game.Target, results }, maxChars: maxChars);
    }

    [McpServerTool(Name = "quasar_start", Destructive = true, OpenWorld = false)]
    [Description("Create a fresh campaign on the disposable connection. Use legacy for Pathfinder and seeded for universe, economy, and engineering.")]
    public Task<CallToolResult> Start(CancellationToken cancellationToken,
        [Description("Campaign family: legacy or seeded.")] string family = "legacy",
        [Description("Display name of the disposable campaign.")] string displayName = "Agent playtest",
        [Description("Optional 32-digit hexadecimal seed for reproducible seeded campaigns.")] string? seedHex = null,
        [Description("Optional seeded generation preset ID from GET /api/universe/presets.")] string? presetId = null,
        [Description("Optional select expressions (JSON pointers, wildcards, projections) to return a compact response.")] string[]? select = null)
    {
        return game.Mutate(async () =>
        {
            if (game.Live)
                return Error("quasar_start is for the disposable connection. Inspect the live campaign or its continue target with quasar_status.");
            if (family == "seeded")
                return QuasarGame.Result(await game.Send(HttpMethod.Post, "/api/universe/campaigns/new",
                    new { displayName, seedHex, presetId }, null, cancellationToken), select, omitNulls: select is { Length: > 0 });
            if (family != "legacy" || seedHex is not null || presetId is not null)
                return Error("Use legacy or seeded. Seed and preset apply to seeded campaigns.");

            var status = await game.Send(HttpMethod.Get, CampaignStatus, null, null, cancellationToken);
            if (!status.Succeeded) return QuasarGame.Result(status);
            var (instanceId, revision) = Version(status.Data!.Value);
            return QuasarGame.Result(await game.Send(HttpMethod.Post, "/api/campaigns/new",
                new { instanceId, revision, displayName }, null, cancellationToken), select, omitNulls: select is { Length: > 0 });
        }, cancellationToken);
    }

    [McpServerTool(Name = "quasar_resume", Destructive = true, OpenWorld = true)]
    [Description("Resume a saved campaign by ID. Get the intended ID from quasar_status (saves or continueTarget).")]
    public Task<CallToolResult> Resume(
        Guid campaignId,
        CancellationToken cancellationToken,
        [Description("Optional select expressions applied to the resumed session payload to keep output compact.")] string[]? select = null)
        => game.Mutate(async () =>
        {
            var state = await game.Send(HttpMethod.Get, ShellState, null, null, cancellationToken);
            if (!state.Succeeded) return QuasarGame.Result(state);
            var shell = state.Data!.Value;
            var entry = shell.GetProperty("storedCampaigns").EnumerateArray()
                .FirstOrDefault(item => item.GetProperty("id").GetGuid() == campaignId);
            if (entry.ValueKind == JsonValueKind.Undefined || entry.GetProperty("error").ValueKind != JsonValueKind.Null)
                return Error("The requested saved campaign is unavailable. Inspect quasar_status or quasar_brief(scope: 'saves').");

            var family = entry.GetProperty("family").GetString()!;
            var session = shell.GetProperty(family);
            var active = session.GetProperty("campaign");
            if (active.ValueKind == JsonValueKind.Object && active.GetProperty("id").GetGuid() == campaignId)
            {
                if (select is { Length: > 0 })
                {
                    var (selected, missing) = JsonQuery.Select(session, select, omitNulls: true);
                    return QuasarGame.Text(new { target = game.Target, family, mode = "attach-active", data = selected, missingPointers = missing });
                }
                return QuasarGame.Text(new { target = game.Target, family, mode = "attach-active", session });
            }

            var (instanceId, revision) = Version(session);
            var path = family == "seeded" ? "/api/universe/campaigns/load" : "/api/campaigns/continue";
            var resumed = await game.Send(HttpMethod.Post, path, new { instanceId, revision, campaignId }, null, cancellationToken);
            if (!resumed.Succeeded)
                return QuasarGame.Result(resumed);

            if (select is { Length: > 0 } && resumed.Data is { } resumedDoc)
            {
                var (selected, missing) = JsonQuery.Select(resumedDoc, select, omitNulls: true);
                return QuasarGame.Text(new { target = game.Target, family, mode = "load-checkpoint", status = resumed.Status, data = selected, missingPointers = missing });
            }
            return QuasarGame.Text(new { target = game.Target, family, mode = "load-checkpoint", status = resumed.Status, session = resumed.Data });
        }, cancellationToken);

    [McpServerTool(Name = "quasar_read", ReadOnly = true, OpenWorld = true)]
    [Description("Read a gameplay API endpoint or preview a course. Supports select pointers, wildcards (/*/{a,b}), filters ([k=v]), slices ([-5:]), and shape:true structural outline.")]
    public async Task<CallToolResult> Read(
        [Description("GET path from quasar_routes, e.g. /api/lab or /api/lab/course-preview.")] string path,
        CancellationToken cancellationToken,
        [Description("Query parameter names and values. Supply values as strings.")] Dictionary<string, string?>? query = null,
        [Description("JSON pointers or compact queries, e.g. /revision, /world/objects/*/{id,name}, /world/objects[id=ship-pathfinder]/fuel, /items[-5:]/{kind,message}.")] string[]? select = null,
        [Description("When true, returns a compact structural outline with array counts and char sizes instead of full values.")] bool shape = false,
        [Description("Omit null properties from returned objects (default true).")] bool omitNulls = true,
        [Description("Optional output character cap (1000-24000, default 12000).")] int? maxChars = null)
        => QuasarGame.Result(await game.Send(HttpMethod.Get, path, null, query, cancellationToken), select, shape, omitNulls, maxChars);

    [McpServerTool(Name = "quasar_write", Destructive = true, OpenWorld = true)]
    [Description("Submit a JSON gameplay command to this connection. Include current instanceId and revision when required. Use select to keep the response compact.")]
    public Task<CallToolResult> Write(
        [Description("POST path from quasar_routes, e.g. /api/lab/commands.")] string path,
        [Description("JSON request object using the endpoint's contract (discover via quasar_routes with path). For legacy commands, clientId defaults automatically.")] Dictionary<string, JsonElement> body,
        CancellationToken cancellationToken,
        [Description("JSON pointers or compact queries to return, e.g. /revision or /world/elapsedTicks.")] string[]? select = null,
        [Description("Optional query parameters. Supply values as strings.")] Dictionary<string, string?>? query = null,
        [Description("Omit null properties from returned objects (default true).")] bool omitNulls = true,
        [Description("Optional output character cap (1000-24000, default 12000).")] int? maxChars = null)
    {
        if (path.TrimEnd('/').Equals(LabCommands, StringComparison.OrdinalIgnoreCase)
            && !body.Keys.Contains("clientId", StringComparer.OrdinalIgnoreCase))
            body.Add("clientId", JsonSerializer.SerializeToElement(game.ClientId));
        return game.Mutate(async () => QuasarGame.Result(
            await game.Send(HttpMethod.Post, path, body, query, cancellationToken), select, shape: false, omitNulls, maxChars), cancellationToken);
    }

    [McpServerTool(Name = "quasar_advance", Destructive = true, OpenWorld = true)]
    [Description("Advance time using the current campaign version. Supports optional select, diff:true delta summary, and seeded until:'anyEvent'|'interrupt' stepping.")]
    public Task<CallToolResult> Advance(
        [Description("legacy or seeded, as reported by quasar_status.")] string family,
        string instanceId, long revision,
        [Description("Seconds to advance (in legacy: 1, 5, 30, 60, 3600, 86400, 432000, 1296000, or 2592000; in seeded: total budget when using until).")] long seconds,
        CancellationToken cancellationToken,
        [Description("Optional select expressions to filter the response payload.")] string[]? select = null,
        [Description("When true, includes a compact delta summary (elapsed ticks and newly generated events).")] bool diff = false,
        [Description("Seeded only: advance in steps until 'anyEvent' or 'interrupt', capped by seconds total.")] string? until = null,
        [Description("Seeded only (with until): step size in seconds per iteration (up to 20 steps).")] long? stepSeconds = null)
        => game.Mutate(async () =>
        {
            if (family == "seeded")
                return await AdvanceSeededAsync(instanceId, revision, seconds, select, diff, until, stepSeconds, cancellationToken);

            if (family != "legacy" || !LabSession.Durations.Any(duration => duration == seconds))
                return Error("Use legacy with a supported clock interval or seeded with a positive duration.");
            if (!string.IsNullOrWhiteSpace(until))
                return Error("The until option applies only to seeded campaigns (legacy stops automatically on interrupts).");

            string? beforeTicks = null;
            if (diff)
            {
                var pre = await game.Send(HttpMethod.Get, Lab, null, null, cancellationToken);
                if (pre.Succeeded && pre.Data is { } preDoc
                    && preDoc.TryGetProperty("world", out var w)
                    && w.TryGetProperty("elapsedTicks", out var t)
                    && t.ValueKind == JsonValueKind.String)
                    beforeTicks = t.GetString();
            }

            var configured = await game.Send(HttpMethod.Post, LabCommands,
                new { instanceId, revision, clientId = game.ClientId, operation = "configure", mode = "once", durationSeconds = seconds },
                null, cancellationToken);
            if (!configured.Succeeded) return QuasarGame.Result(configured);
            var (_, configuredRevision) = Version(configured.Data!.Value);
            var current = await game.Send(HttpMethod.Post, LabCommands,
                new { instanceId, revision = configuredRevision, clientId = game.ClientId, operation = "play" },
                null, cancellationToken);
            if (!current.Succeeded) return QuasarGame.Result(current);

            var deadline = TimeProvider.System.GetTimestamp();
            while (current.Data!.Value.GetProperty("running").GetBoolean())
            {
                if (TimeProvider.System.GetElapsedTime(deadline) >= TimeSpan.FromSeconds(12))
                    return Error("Play was accepted and the clock is still running. Inspect its state before issuing another advance.");
                await Task.Delay(100, cancellationToken);
                current = await game.Send(HttpMethod.Get, Lab, null, null, cancellationToken);
                if (!current.Succeeded) return QuasarGame.Result(current);
                if (Version(current.Data!.Value).InstanceId != instanceId)
                    return Error("The active campaign changed after Play was accepted. Read the current campaign state.");
            }

            object? delta = null;
            if (diff && beforeTicks is not null
                && long.TryParse(beforeTicks, NumberStyles.Integer, CultureInfo.InvariantCulture, out var startTicks)
                && current.Data is { } afterDoc
                && afterDoc.TryGetProperty("world", out var afterWorld)
                && afterWorld.TryGetProperty("elapsedTicks", out var afterTicksEl)
                && afterTicksEl.ValueKind == JsonValueKind.String
                && long.TryParse(afterTicksEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var endTicks))
            {
                delta = new
                {
                    fromTicks = beforeTicks,
                    toTicks = afterTicksEl.GetString(),
                    elapsedSeconds = (endTicks - startTicks) / 10_000_000.0
                };
            }

            var legacySelect = select is { Length: > 0 }
                ? select
                : ["/instanceId", "/revision", "/running", "/stopReason", "/world/elapsedTicks", "/interrupt", "/flightNotice"];
            return QuasarGame.Result(current, legacySelect, extraDelta: delta);
        }, cancellationToken);

    private async Task<CallToolResult> AdvanceSeededAsync(
        string instanceId,
        long revision,
        long seconds,
        string[]? select,
        bool diff,
        string? until,
        long? stepSeconds,
        CancellationToken cancellationToken)
    {
        var normalizedUntil = until?.Trim().ToLowerInvariant();
        if (normalizedUntil is not null and not ("anyevent" or "interrupt"))
            return Error("Use until: 'anyEvent' or 'interrupt' for seeded campaigns.");

        var wantDelta = diff || normalizedUntil is not null;
        var beforeMarker = wantDelta ? await QuasarBriefing.CaptureSeededMarkerAsync(game, cancellationToken) : null;

        if (normalizedUntil is null)
        {
            var resp = await game.Send(HttpMethod.Post, "/api/universe/clock/advance",
                new { instanceId, revision, deltaSeconds = seconds }, null, cancellationToken);
            if (!resp.Succeeded || !wantDelta || beforeMarker is null || resp.Data is null)
                return QuasarGame.Result(resp, select);

            var afterStatus = resp.Data.Value.TryGetProperty("status", out var st) ? st : resp.Data.Value;
            var delta = await QuasarBriefing.BuildSeededDeltaAsync(game, beforeMarker, afterStatus, cancellationToken);
            return QuasarGame.Result(resp, select, extraDelta: delta);
        }

        if (seconds <= 0)
            return Error("Provide a positive total seconds budget when using until.");

        const int maxSteps = 20;
        var chunk = stepSeconds is { } s && s > 0
            ? Math.Min(s, seconds)
            : Math.Max(1, Math.Min(seconds, Math.Max(60, seconds / 10)));

        var currentRev = revision;
        var remaining = seconds;
        var steps = 0;
        var stopCondition = "budget-exhausted";
        GameResponse? last = null;

        while (remaining > 0 && steps < maxSteps)
        {
            var step = Math.Min(chunk, remaining);
            last = await game.Send(HttpMethod.Post, "/api/universe/clock/advance",
                new { instanceId, revision = currentRev, deltaSeconds = step }, null, cancellationToken);
            if (!last.Succeeded || last.Data is null)
                return QuasarGame.Result(last);

            steps++;
            remaining -= step;
            var statusNode = last.Data.Value.TryGetProperty("status", out var st) ? st : last.Data.Value;
            currentRev = Version(statusNode).Revision;

            var hasInterrupt = statusNode.TryGetProperty("interrupt", out var intr) && intr.ValueKind != JsonValueKind.Null;
            var afterSeq = statusNode.TryGetProperty("lastEventSequence", out var seqEl) && seqEl.TryGetInt64(out var seq)
                ? seq
                : beforeMarker?.LastEventSequence ?? 0;
            var hasNewEvent = beforeMarker is not null && afterSeq > beforeMarker.LastEventSequence;

            if (hasInterrupt)
            {
                stopCondition = "interrupt";
                break;
            }
            if (normalizedUntil == "anyevent" && hasNewEvent)
            {
                stopCondition = "anyEvent";
                break;
            }
        }

        if (last is null || last.Data is null)
            return Error("No seeded advance step ran.");

        var finalStatus = last.Data.Value.TryGetProperty("status", out var finalSt) ? finalSt : last.Data.Value;
        var deltaSummary = beforeMarker is not null
            ? await QuasarBriefing.BuildSeededDeltaAsync(game, beforeMarker, finalStatus, cancellationToken)
            : null;
        var wrappedDelta = new { stopCondition, stepsExecuted = steps, remainingBudgetSeconds = remaining, summary = deltaSummary };
        return QuasarGame.Result(last, select, extraDelta: wrappedDelta);
    }

    private static (string InstanceId, long Revision) Version(JsonElement value) =>
        (value.GetProperty("instanceId").GetString()!, value.GetProperty("revision").GetInt64());

    private static CallToolResult Error(string message) => QuasarGame.Text(new { error = message }, isError: true);
}
