using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Quasar.Server;

namespace Quasar.Mcp;

[McpServerToolType]
internal sealed class QuasarTools(QuasarGame game)
{
    private const string Lab = "/api/lab";
    private const string CampaignStatus = "/api/campaigns/status";
    private const string LabCommands = "/api/lab/commands";
    private const string ShellState = "/api/shell/state";

    [McpServerTool(Name = "quasar_status", ReadOnly = true, OpenWorld = true)]
    [Description("Identify this Quasar connection and inspect the foreground campaign, saved-game continue target, clock, and session revisions.")]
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
            savedCampaigns = shell.GetProperty("storedCampaigns").GetArrayLength()
        });
    }

    [McpServerTool(Name = "quasar_routes", ReadOnly = true, OpenWorld = false)]
    [Description("List supported gameplay API route templates from the installed build. The Tailscale host may be running a different version.")]
    public CallToolResult Routes([Description("Optional route prefix, such as /api/universe/economy.")] string? prefix = null)
        => QuasarGame.Text(new { target = game.Target, source = "installed-build", routes = game.Routes(prefix) });

    [McpServerTool(Name = "quasar_start", Destructive = true, OpenWorld = false)]
    [Description("Create a fresh campaign on the disposable connection. Use legacy for Pathfinder and seeded for universe, economy, and engineering.")]
    public Task<CallToolResult> Start(CancellationToken cancellationToken,
        [Description("Campaign family: legacy or seeded.")] string family = "legacy",
        [Description("Display name of the disposable campaign.")] string displayName = "Agent playtest",
        [Description("Optional 32-digit hexadecimal seed for reproducible seeded campaigns.")] string? seedHex = null,
        [Description("Optional seeded generation preset ID from GET /api/universe/presets.")] string? presetId = null)
    {
        return game.Mutate(async () =>
        {
            if (game.Live)
                return Error("quasar_start is for the disposable connection. Inspect the live campaign or its continue target with quasar_status.");
            if (family == "seeded")
                return QuasarGame.Result(await game.Send(HttpMethod.Post, "/api/universe/campaigns/new",
                    new { displayName, seedHex, presetId }, null, cancellationToken));
            if (family != "legacy" || seedHex is not null || presetId is not null)
                return Error("Use legacy or seeded. Seed and preset apply to seeded campaigns.");

            var status = await game.Send(HttpMethod.Get, CampaignStatus, null, null, cancellationToken);
            if (!status.Succeeded) return QuasarGame.Result(status);
            var (instanceId, revision) = Version(status.Data!.Value);
            return QuasarGame.Result(await game.Send(HttpMethod.Post, "/api/campaigns/new",
                new { instanceId, revision, displayName }, null, cancellationToken));
        }, cancellationToken);
    }

    [McpServerTool(Name = "quasar_resume", Destructive = true, OpenWorld = true)]
    [Description("Resume a saved campaign by ID. Get the intended ID from quasar_status or the saved campaigns in /api/shell/state.")]
    public Task<CallToolResult> Resume(Guid campaignId, CancellationToken cancellationToken)
        => game.Mutate(async () =>
        {
            var state = await game.Send(HttpMethod.Get, ShellState, null, null, cancellationToken);
            if (!state.Succeeded) return QuasarGame.Result(state);
            var shell = state.Data!.Value;
            var entry = shell.GetProperty("storedCampaigns").EnumerateArray()
                .FirstOrDefault(item => item.GetProperty("id").GetGuid() == campaignId);
            if (entry.ValueKind == JsonValueKind.Undefined || entry.GetProperty("error").ValueKind != JsonValueKind.Null)
                return Error("The requested saved campaign is unavailable. Inspect /api/shell/state.");

            var family = entry.GetProperty("family").GetString()!;
            var session = shell.GetProperty(family);
            var active = session.GetProperty("campaign");
            if (active.ValueKind == JsonValueKind.Object && active.GetProperty("id").GetGuid() == campaignId)
                return QuasarGame.Text(new { target = game.Target, family, mode = "attach-active", session });

            var (instanceId, revision) = Version(session);
            var path = family == "seeded" ? "/api/universe/campaigns/load" : "/api/campaigns/continue";
            var resumed = await game.Send(HttpMethod.Post, path, new { instanceId, revision, campaignId }, null, cancellationToken);
            return resumed.Succeeded
                ? QuasarGame.Text(new { target = game.Target, family, mode = "load-checkpoint", status = resumed.Status, session = resumed.Data })
                : QuasarGame.Result(resumed);
        }, cancellationToken);

    [McpServerTool(Name = "quasar_read", ReadOnly = true, OpenWorld = true)]
    [Description("Read a gameplay API endpoint or preview a course. Use select to return only the fields needed.")]
    public async Task<CallToolResult> Read(
        [Description("GET path from quasar_routes, e.g. /api/lab or /api/lab/course-preview.")] string path,
        CancellationToken cancellationToken,
        [Description("Query parameter names and values. Supply values as strings.")] Dictionary<string, string?>? query = null,
        [Description("JSON pointers to return, e.g. /revision or /world/objects/0/id.")] string[]? select = null)
        => QuasarGame.Result(await game.Send(HttpMethod.Get, path, null, query, cancellationToken), select);

    [McpServerTool(Name = "quasar_write", Destructive = true, OpenWorld = true)]
    [Description("Submit a JSON gameplay command to this connection. Include the current instanceId and revision when required. Check state after any uncertain result.")]
    public Task<CallToolResult> Write(
        [Description("POST path from quasar_routes, e.g. /api/lab/commands.")] string path,
        [Description("JSON request object using the endpoint's contract. For legacy commands, clientId defaults to a valid ID for this connection.")] Dictionary<string, JsonElement> body,
        CancellationToken cancellationToken,
        [Description("JSON pointers to return, e.g. /revision or /world/elapsedTicks.")] string[]? select = null,
        [Description("Optional query parameters. Supply values as strings.")] Dictionary<string, string?>? query = null)
    {
        if (path.TrimEnd('/').Equals(LabCommands, StringComparison.OrdinalIgnoreCase)
            && !body.Keys.Contains("clientId", StringComparer.OrdinalIgnoreCase))
            body.Add("clientId", JsonSerializer.SerializeToElement(game.ClientId));
        return game.Mutate(async () => QuasarGame.Result(
            await game.Send(HttpMethod.Post, path, body, query, cancellationToken), select), cancellationToken);
    }

    [McpServerTool(Name = "quasar_advance", Destructive = true, OpenWorld = true)]
    [Description("Advance time once using the current campaign version. Reports the final clock and interrupt for legacy or the game clock response for seeded.")]
    public Task<CallToolResult> Advance(
        [Description("legacy or seeded, as reported by quasar_status.")] string family,
        string instanceId, long revision,
        [Description("In legacy use a clock interval: 1, 5, 30, 60, 3600, 86400, 432000, 1296000, or 2592000 seconds.")] long seconds,
        CancellationToken cancellationToken)
        => game.Mutate(async () =>
        {
            if (family == "seeded")
                return QuasarGame.Result(await game.Send(HttpMethod.Post, "/api/universe/clock/advance",
                    new { instanceId, revision, deltaSeconds = seconds }, null, cancellationToken));
            if (family != "legacy" || !LabSession.Durations.Any(duration => duration == seconds))
                return Error("Use legacy with a supported clock interval or seeded with a positive duration.");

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
            return QuasarGame.Result(current,
                ["/instanceId", "/revision", "/running", "/stopReason", "/world/elapsedTicks", "/interrupt", "/flightNotice"]);
        }, cancellationToken);

    private static (string InstanceId, long Revision) Version(JsonElement value) =>
        (value.GetProperty("instanceId").GetString()!, value.GetProperty("revision").GetInt64());

    private static CallToolResult Error(string message) => QuasarGame.Text(new { error = message }, isError: true);
}
