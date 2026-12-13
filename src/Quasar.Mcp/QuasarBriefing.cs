using System.Globalization;
using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace Quasar.Mcp;

/// <summary>
/// Builds compact server-side gameplay briefings and post-advance deltas so agents can
/// inspect campaign state in ~300-600 tokens instead of 5-10 raw endpoint reads.
/// </summary>
internal static class QuasarBriefing
{
    public static async Task<CallToolResult> BuildBriefAsync(
        QuasarGame game,
        string scope,
        string? family,
        string? systemId,
        string? bodyId,
        int maxItems,
        long? sinceTicks,
        CancellationToken cancellationToken)
    {
        var normalizedScope = (scope ?? "overview").Trim().ToLowerInvariant();
        var clampedMax = Math.Clamp(maxItems, 1, 50);

        var shellResp = await game.Send(HttpMethod.Get, "/api/shell/state", null, null, cancellationToken);
        if (!shellResp.Succeeded || shellResp.Data is null)
            return QuasarGame.Result(shellResp);
        var shell = shellResp.Data.Value;

        if (normalizedScope == "saves")
        {
            return QuasarGame.Text(new
            {
                target = game.Target,
                scope = "saves",
                foreground = shell.GetProperty("foreground"),
                continueTarget = shell.GetProperty("continueTarget"),
                saves = SummarizeSaves(shell, clampedMax)
            });
        }

        var resolvedFamily = ResolveFamily(shell, family);
        if (resolvedFamily is null)
        {
            return QuasarGame.Text(new
            {
                target = game.Target,
                scope = normalizedScope,
                status = "no-active-campaign",
                continueTarget = shell.GetProperty("continueTarget"),
                saves = SummarizeSaves(shell, 10)
            });
        }

        return resolvedFamily == "legacy"
            ? await BuildLegacyBriefAsync(game, normalizedScope, clampedMax, cancellationToken)
            : await BuildSeededBriefAsync(game, normalizedScope, systemId, bodyId, clampedMax, sinceTicks, cancellationToken);
    }

    public static object[] SummarizeSaves(JsonElement shell, int maxItems = 12)
    {
        if (!shell.TryGetProperty("storedCampaigns", out var stored) || stored.ValueKind != JsonValueKind.Array)
            return [];

        var list = new List<object>();
        foreach (var item in stored.EnumerateArray().Take(maxItems))
        {
            var entry = new Dictionary<string, object?>
            {
                ["id"] = GetString(item, "id"),
                ["displayName"] = GetString(item, "displayName"),
                ["family"] = GetString(item, "family")
            };
            if (GetString(item, "updatedUtc") is { } updated) entry["updatedUtc"] = updated;
            if (GetInt(item, "checkpointCount") is { } cp && cp > 0) entry["checkpoints"] = cp;
            if (GetString(item, "latestCheckpointLabel") is { } label) entry["latestLabel"] = label;
            if (GetString(item, "error") is { } error) entry["error"] = error;
            list.Add(entry);
        }
        return [.. list];
    }

    public static async Task<AdvanceMarker?> CaptureSeededMarkerAsync(QuasarGame game, CancellationToken cancellationToken)
    {
        var statusResp = await game.Send(HttpMethod.Get, "/api/universe/status", null, null, cancellationToken);
        if (!statusResp.Succeeded || statusResp.Data is null) return null;
        var status = statusResp.Data.Value;
        return new AdvanceMarker(
            AtTicks: GetTicks(status, "atTicks"),
            LastEventSequence: GetLong(status, "lastEventSequence") ?? 0,
            ActiveSystemIds: GetStringArray(status, "activeSystemIds"));
    }

    public static async Task<object?> BuildSeededDeltaAsync(
        QuasarGame game,
        AdvanceMarker before,
        JsonElement afterStatus,
        CancellationToken cancellationToken)
    {
        var afterTicks = GetTicks(afterStatus, "atTicks");
        var afterSeq = GetLong(afterStatus, "lastEventSequence") ?? before.LastEventSequence;
        var newEvents = new List<object>();

        if (afterSeq > before.LastEventSequence)
        {
            var limit = Math.Clamp((int)(afterSeq - before.LastEventSequence) + 5, 10, 50);
            var eventsResp = await game.Send(HttpMethod.Get, "/api/universe/events", null,
                new Dictionary<string, string?> { ["limit"] = limit.ToString(CultureInfo.InvariantCulture) },
                cancellationToken);
            if (eventsResp.Succeeded && eventsResp.Data is { } evDoc
                && evDoc.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var ev in items.EnumerateArray())
                {
                    var seq = GetLong(ev, "sequence") ?? 0;
                    if (seq > before.LastEventSequence)
                    {
                        newEvents.Add(new
                        {
                            seq,
                            atTicks = GetString(ev, "atTicks"),
                            systemId = GetString(ev, "systemId"),
                            objectId = GetString(ev, "objectId"),
                            kind = GetString(ev, "kind"),
                            message = GetString(ev, "message")
                        });
                    }
                }
            }
        }

        var delta = new Dictionary<string, object?>
        {
            ["fromTicks"] = before.AtTicks.ToString(CultureInfo.InvariantCulture),
            ["toTicks"] = afterTicks.ToString(CultureInfo.InvariantCulture),
            ["elapsedSeconds"] = (afterTicks - before.AtTicks) / 10_000_000.0,
            ["newEventCount"] = newEvents.Count
        };
        if (newEvents.Count > 0) delta["newEvents"] = newEvents.Take(20).ToArray();
        if (afterStatus.TryGetProperty("interrupt", out var interrupt) && interrupt.ValueKind != JsonValueKind.Null)
            delta["interrupt"] = interrupt;
        if (afterStatus.TryGetProperty("flightNotice", out var notice) && notice.ValueKind != JsonValueKind.Null)
            delta["flightNotice"] = notice;
        return delta;
    }

    private static string? ResolveFamily(JsonElement shell, string? requestedFamily)
    {
        if (!string.IsNullOrWhiteSpace(requestedFamily))
        {
            var normalized = requestedFamily.Trim().ToLowerInvariant();
            if (normalized is "legacy" or "seeded")
                return HasCampaign(shell, normalized) ? normalized : null;
        }

        if (shell.TryGetProperty("foreground", out var fg)
            && GetString(fg, "family") is { } fgFamily
            && HasCampaign(shell, fgFamily))
            return fgFamily;

        if (HasCampaign(shell, "seeded")) return "seeded";
        if (HasCampaign(shell, "legacy")) return "legacy";
        return null;
    }

    private static bool HasCampaign(JsonElement shell, string family) =>
        shell.TryGetProperty(family, out var node)
        && node.TryGetProperty("hasCampaign", out var flag)
        && flag.ValueKind == JsonValueKind.True;

    private static async Task<CallToolResult> BuildLegacyBriefAsync(
        QuasarGame game,
        string scope,
        int maxItems,
        CancellationToken cancellationToken)
    {
        var labResp = await game.Send(HttpMethod.Get, "/api/lab", null, null, cancellationToken);
        if (!labResp.Succeeded || labResp.Data is null)
            return QuasarGame.Result(labResp);

        var lab = labResp.Data.Value;
        var world = lab.TryGetProperty("world", out var w) ? w : default;

        if (scope == "events")
        {
            return QuasarGame.Text(new
            {
                target = game.Target,
                family = "legacy",
                scope,
                instanceId = GetString(lab, "instanceId"),
                revision = GetLong(lab, "revision"),
                elapsedTicks = world.ValueKind == JsonValueKind.Object ? GetString(world, "elapsedTicks") : null,
                running = GetBool(lab, "running"),
                stopReason = GetString(lab, "stopReason"),
                interrupt = TryNonNull(lab, "interrupt"),
                flightNotice = TryNonNull(lab, "flightNotice")
            }, omitNulls: true);
        }

        var ships = new List<object>();
        if (world.ValueKind == JsonValueKind.Object
            && world.TryGetProperty("spacecraft", out var fleet)
            && fleet.ValueKind == JsonValueKind.Array)
        {
            foreach (var ship in fleet.EnumerateArray().Take(maxItems))
                ships.Add(SummarizeLegacyShip(ship));
        }
        else if (world.ValueKind == JsonValueKind.Object
            && world.TryGetProperty("ship", out var singleShip)
            && singleShip.ValueKind == JsonValueKind.Object)
        {
            ships.Add(SummarizeLegacyShip(singleShip));
        }

        if (scope == "fleet")
        {
            return QuasarGame.Text(new
            {
                target = game.Target,
                family = "legacy",
                scope,
                instanceId = GetString(lab, "instanceId"),
                revision = GetLong(lab, "revision"),
                elapsedTicks = world.ValueKind == JsonValueKind.Object ? GetString(world, "elapsedTicks") : null,
                ships,
                trajectory = world.ValueKind == JsonValueKind.Object ? SummarizeTrajectory(world) : null,
                flightPlan = world.ValueKind == JsonValueKind.Object ? TryNonNull(world, "flightPlan") : null
            }, omitNulls: true);
        }

        var bodyCount = 0;
        var bodyNames = new List<string>();
        if (world.ValueKind == JsonValueKind.Object
            && world.TryGetProperty("objects", out var objects)
            && objects.ValueKind == JsonValueKind.Array)
        {
            bodyCount = objects.GetArrayLength();
            foreach (var obj in objects.EnumerateArray().Take(maxItems))
            {
                var id = GetString(obj, "id") ?? "?";
                var name = GetString(obj, "name") ?? id;
                bodyNames.Add($"{id} ({name})");
            }
        }

        return QuasarGame.Text(new
        {
            target = game.Target,
            family = "legacy",
            scope,
            instanceId = GetString(lab, "instanceId"),
            revision = GetLong(lab, "revision"),
            running = GetBool(lab, "running"),
            stopReason = GetString(lab, "stopReason"),
            mode = GetString(lab, "mode"),
            durationSeconds = GetInt(lab, "durationSeconds"),
            elapsedTicks = world.ValueKind == JsonValueKind.Object ? GetString(world, "elapsedTicks") : null,
            ships,
            trajectory = world.ValueKind == JsonValueKind.Object ? SummarizeTrajectory(world) : null,
            bodyCount,
            bodies = bodyNames,
            interrupt = TryNonNull(lab, "interrupt"),
            flightNotice = TryNonNull(lab, "flightNotice")
        }, omitNulls: true);
    }

    private static async Task<CallToolResult> BuildSeededBriefAsync(
        QuasarGame game,
        string scope,
        string? systemId,
        string? bodyId,
        int maxItems,
        long? sinceTicks,
        CancellationToken cancellationToken)
    {
        var statusResp = await game.Send(HttpMethod.Get, "/api/universe/status", null, null, cancellationToken);
        if (!statusResp.Succeeded || statusResp.Data is null)
            return QuasarGame.Result(statusResp);
        var status = statusResp.Data.Value;

        var header = new Dictionary<string, object?>
        {
            ["target"] = game.Target,
            ["family"] = "seeded",
            ["scope"] = scope,
            ["campaign"] = status.TryGetProperty("campaign", out var c) && c.ValueKind == JsonValueKind.Object
                ? new { id = GetString(c, "id"), displayName = GetString(c, "displayName") }
                : null,
            ["instanceId"] = GetString(status, "instanceId"),
            ["revision"] = GetLong(status, "revision"),
            ["atTicks"] = GetString(status, "atTicks"),
            ["running"] = GetBool(status, "running"),
            ["stopReason"] = GetString(status, "stopReason"),
            ["activeSystemIds"] = GetStringArray(status, "activeSystemIds")
        };

        switch (scope)
        {
            case "events":
                {
                    var evResp = await game.Send(HttpMethod.Get, "/api/universe/events", null,
                        new Dictionary<string, string?> { ["limit"] = maxItems.ToString(CultureInfo.InvariantCulture) },
                        cancellationToken);
                    if (!evResp.Succeeded || evResp.Data is null) return QuasarGame.Result(evResp);
                    header["events"] = SummarizeEvents(evResp.Data.Value, sinceTicks, maxItems);
                    return QuasarGame.Text(header, omitNulls: true);
                }
            case "engineering":
                {
                    var engResp = await game.Send(HttpMethod.Get, "/api/universe/engineering/state", null, null, cancellationToken);
                    if (!engResp.Succeeded || engResp.Data is null) return QuasarGame.Result(engResp);
                    var eng = engResp.Data.Value;
                    header["techGraphCount"] = GetArrayCount(eng, "technologyGraph");
                    header["unlockedTechIds"] = GetStringArray(eng, "unlockedTechIds");
                    header["researchOrders"] = SummarizeResearch(eng, maxItems);
                    header["componentDesigns"] = SummarizeNamedItems(eng, "componentDesigns", maxItems);
                    header["assemblyDesigns"] = SummarizeNamedItems(eng, "assemblyDesigns", maxItems);
                    header["manufacturedHardwareCount"] = GetArrayCount(eng, "manufacturedHardware");
                    return QuasarGame.Text(header, omitNulls: true);
                }
            case "economy":
                {
                    var econResp = await game.Send(HttpMethod.Get, "/api/universe/economy/summary", null, null, cancellationToken);
                    if (econResp.Succeeded && econResp.Data is { } econDoc)
                        header["economySummary"] = econDoc.TryGetProperty("summary", out var summary) ? summary : econDoc;

                    var targetSystem = systemId ?? GetStringArray(status, "activeSystemIds").FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(targetSystem) && !string.IsNullOrWhiteSpace(bodyId))
                    {
                        var query = new Dictionary<string, string?> { ["systemId"] = targetSystem, ["bodyId"] = bodyId };
                        var facResp = await game.Send(HttpMethod.Get, "/api/universe/economy/facilities", null, query, cancellationToken);
                        if (facResp.Succeeded && facResp.Data is { } facDoc)
                            header["bodyFacilities"] = SummarizeBodyFacilities(facDoc, maxItems);
                    }
                    return QuasarGame.Text(header, omitNulls: true);
                }
            case "fleet":
                {
                    var systems = !string.IsNullOrWhiteSpace(systemId)
                        ? new[] { systemId }
                        : GetStringArray(status, "activeSystemIds").Take(5).ToArray();
                    var fleetRows = new List<object>();
                    foreach (var sys in systems)
                    {
                        var snapResp = await game.Send(HttpMethod.Get, "/api/universe/system/snapshot", null,
                            new Dictionary<string, string?> { ["systemId"] = sys }, cancellationToken);
                        if (!snapResp.Succeeded || snapResp.Data is null) continue;
                        var snap = snapResp.Data.Value;
                        if (!snap.TryGetProperty("spacecraft", out var ships) || ships.ValueKind != JsonValueKind.Array)
                            continue;
                        foreach (var ship in ships.EnumerateArray())
                        {
                            fleetRows.Add(SummarizeSeededShip(sys, ship));
                            if (fleetRows.Count >= maxItems) break;
                        }
                        if (fleetRows.Count >= maxItems) break;
                    }
                    header["spacecraft"] = fleetRows;
                    return QuasarGame.Text(header, omitNulls: true);
                }
            default: // "overview"
                {
                    var assetsResp = await game.Send(HttpMethod.Get, "/api/universe/assets", null, null, cancellationToken);
                    if (assetsResp.Succeeded && assetsResp.Data is { } assets)
                    {
                        header["totalSpacecraft"] = GetInt(assets, "totalSpacecraft");
                        header["totalTerrestrial"] = GetInt(assets, "totalTerrestrial");
                        if (assets.TryGetProperty("systems", out var sysArr) && sysArr.ValueKind == JsonValueKind.Array)
                        {
                            header["systems"] = sysArr.EnumerateArray().Take(maxItems).Select(s => new
                            {
                                systemId = GetString(s, "systemId"),
                                name = GetString(s, "displayName"),
                                spacecraft = GetInt(s, "spacecraftCount"),
                                terrestrial = GetInt(s, "terrestrialCount"),
                                activeOrders = GetInt(s, "activeTerrestrialOrders")
                            }).ToArray();
                        }
                    }

                    var econResp = await game.Send(HttpMethod.Get, "/api/universe/economy/summary", null, null, cancellationToken);
                    if (econResp.Succeeded && econResp.Data is { } econDoc && econDoc.TryGetProperty("summary", out var econSummary))
                    {
                        header["economy"] = SummarizeEconomyCompact(econSummary);
                    }

                    var evResp = await game.Send(HttpMethod.Get, "/api/universe/events", null,
                        new Dictionary<string, string?> { ["limit"] = Math.Min(maxItems, 8).ToString(CultureInfo.InvariantCulture) },
                        cancellationToken);
                    if (evResp.Succeeded && evResp.Data is { } evDoc)
                        header["recentEvents"] = SummarizeEvents(evDoc, sinceTicks, Math.Min(maxItems, 8));

                    if (status.TryGetProperty("interrupt", out var intr) && intr.ValueKind != JsonValueKind.Null)
                        header["interrupt"] = intr;
                    if (status.TryGetProperty("flightNotice", out var fn) && fn.ValueKind != JsonValueKind.Null)
                        header["flightNotice"] = fn;

                    return QuasarGame.Text(header, omitNulls: true);
                }
        }
    }

    private static object SummarizeLegacyShip(JsonElement ship)
    {
        var summary = new Dictionary<string, object?>
        {
            ["id"] = GetString(ship, "id"),
            ["name"] = GetString(ship, "name")
        };
        if (ship.TryGetProperty("shipStatus", out var st) && st.ValueKind == JsonValueKind.Object)
        {
            summary["propellantKg"] = GetDouble(st, "propellantMassKg") ?? GetDouble(st, "fuelKg");
            summary["propellantFraction"] = GetDouble(st, "propellantFraction") ?? GetDouble(st, "fuelFraction");
            summary["mode"] = GetString(st, "mode") ?? GetString(st, "propulsionMode");
        }
        if (ship.TryGetProperty("flightPlan", out var fp) && fp.ValueKind == JsonValueKind.Object)
        {
            summary["destinationId"] = GetString(fp, "destinationId");
            summary["arrivalTicks"] = GetString(fp, "arrivalTicks");
        }
        return summary;
    }

    private static object? SummarizeTrajectory(JsonElement world)
    {
        if (!world.TryGetProperty("trajectory", out var traj) || traj.ValueKind != JsonValueKind.Object)
            return null;
        return new
        {
            destinationId = GetString(traj, "destinationId"),
            arrivalTicks = GetString(traj, "arrivalTicks"),
            travelSeconds = GetDouble(traj, "travelSeconds")
        };
    }

    private static object SummarizeSeededShip(string systemId, JsonElement ship)
    {
        var info = new Dictionary<string, object?>
        {
            ["systemId"] = systemId,
            ["id"] = GetString(ship, "id"),
            ["name"] = GetString(ship, "name"),
            ["thrusting"] = GetBool(ship, "mapThrusting")
        };
        if (ship.TryGetProperty("shipStatus", out var st) && st.ValueKind == JsonValueKind.Object)
        {
            if (GetDouble(st, "propellantMassKg") is { } prop) info["propellantKg"] = prop;
            if (GetDouble(st, "propellantFraction") is { } frac) info["propellantFraction"] = Math.Round(frac, 4);
            if (GetString(st, "propulsionKind") is { } pk) info["propulsion"] = pk;
        }
        if (ship.TryGetProperty("flightPlan", out var fp) && fp.ValueKind == JsonValueKind.Object)
        {
            info["destinationId"] = GetString(fp, "destinationId");
            info["arrivalTicks"] = GetString(fp, "arrivalTicks");
        }
        else if (ship.TryGetProperty("trajectory", out var traj) && traj.ValueKind == JsonValueKind.Object)
        {
            info["destinationId"] = GetString(traj, "destinationId");
            info["arrivalTicks"] = GetString(traj, "arrivalTicks");
        }
        return info;
    }

    private static object SummarizeEvents(JsonElement evDoc, long? sinceTicks, int maxItems)
    {
        var rows = new List<object[]>();
        if (evDoc.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var ev in items.EnumerateArray())
            {
                if (sinceTicks is { } minTicks && GetTicks(ev, "atTicks") < minTicks)
                    continue;
                rows.Add([
                    GetLong(ev, "sequence") ?? 0,
                    GetString(ev, "atTicks") ?? "0",
                    GetString(ev, "systemId") ?? string.Empty,
                    GetString(ev, "objectId") ?? string.Empty,
                    GetString(ev, "kind") ?? string.Empty,
                    GetString(ev, "message") ?? string.Empty
                ]);
                if (rows.Count >= maxItems) break;
            }
        }
        return new
        {
            columns = new[] { "seq", "atTicks", "systemId", "objectId", "kind", "message" },
            rows
        };
    }

    private static object SummarizeEconomyCompact(JsonElement summary)
    {
        var compact = new Dictionary<string, object?>();
        foreach (var prop in summary.EnumerateObject())
        {
            if (prop.Value.ValueKind is JsonValueKind.Number or JsonValueKind.String or JsonValueKind.True or JsonValueKind.False)
                compact[prop.Name] = prop.Value;
            else if (prop.Value.ValueKind == JsonValueKind.Array)
                compact[prop.Name + "Count"] = prop.Value.GetArrayLength();
        }
        return compact;
    }

    private static object[] SummarizeBodyFacilities(JsonElement facDoc, int maxItems)
    {
        if (!facDoc.TryGetProperty("facilities", out var list) || list.ValueKind != JsonValueKind.Array)
            return [];
        return [.. list.EnumerateArray().Take(maxItems).Select(f => (object)new
        {
            id = GetString(f, "facilityId"),
            name = GetString(f, "name"),
            state = GetString(f, "operationalState"),
            bottleneck = GetString(f, "primaryBottleneck"),
            powerKw = new { gen = GetDouble(f, "powerGeneratedKw"), dem = GetDouble(f, "powerDemandedKw") },
            labor = new { avail = GetDouble(f, "laborAvailable"), used = GetDouble(f, "laborUsed") },
            throughput = GetDouble(f, "overallThroughputFactor"),
            modules = GetArrayCount(f, "modules"),
            orders = GetArrayCount(f, "orders"),
            queue = GetArrayCount(f, "constructionQueue"),
            stocks = GetArrayCount(f, "stocks")
        })];
    }

    private static object[] SummarizeResearch(JsonElement eng, int maxItems)
    {
        if (!eng.TryGetProperty("researchOrders", out var orders) || orders.ValueKind != JsonValueKind.Array)
            return [];
        return [.. orders.EnumerateArray().Take(maxItems).Select(r => (object)new
        {
            orderId = GetString(r, "orderId"),
            techId = GetString(r, "techId"),
            completed = GetBool(r, "completed"),
            progress = $"{GetDouble(r, "completedPoints") ?? 0:0.##}/{GetDouble(r, "requiredPoints") ?? 0:0.##}",
            ratePerHour = GetDouble(r, "ratePointsPerHour"),
            completesAtTicks = GetString(r, "completesAtTicks"),
            status = GetString(r, "statusMessage")
        })];
    }

    private static object[] SummarizeNamedItems(JsonElement doc, string propertyName, int maxItems)
    {
        if (!doc.TryGetProperty(propertyName, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return [];
        return [.. arr.EnumerateArray().Take(maxItems).Select(item => (object)new
        {
            id = GetString(item, "designId") ?? GetString(item, "assemblyId") ?? GetString(item, "id"),
            name = GetString(item, "name"),
            family = GetString(item, "family") ?? GetString(item, "kind"),
            revision = GetInt(item, "revision")
        })];
    }

    private static object? TryNonNull(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind != JsonValueKind.Null ? prop : null;

    private static string? GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    private static bool? GetBool(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? prop.GetBoolean()
            : null;

    private static int? GetInt(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val)
            ? val
            : null;

    private static long? GetLong(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var val)
            ? val
            : null;

    private static double? GetDouble(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var val)
            ? val
            : null;

    private static long GetTicks(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop)) return 0;
        if (prop.ValueKind == JsonValueKind.String
            && long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var num))
            return num;
        return 0;
    }

    private static int GetArrayCount(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Array ? prop.GetArrayLength() : 0;

    private static string[] GetStringArray(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Array
            ? [.. prop.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!)]
            : [];
}

internal sealed record AdvanceMarker(long AtTicks, long LastEventSequence, string[] ActiveSystemIds);
