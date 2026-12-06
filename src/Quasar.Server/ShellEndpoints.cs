using System.Text.Json;
using System.Text.Json.Serialization;
using Quasar.Server.Persistence;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record ShellForegroundSelection(string? Family, Guid? CampaignId);

/// <summary>
/// Persists the most recently used campaign family and ID in DataRoot so Main Menu
/// Continue attaches to the right active authoritative session without altering SQLite save formats.
/// </summary>
public sealed class ShellForegroundTracker
{
    private readonly Lock gate = new();
    private readonly string filePath;
    private ShellForegroundSelection current;

    public ShellForegroundTracker(string dataRoot)
    {
        filePath = Path.Combine(dataRoot, "shell-foreground.json");
        current = ReadFromDisk(filePath);
    }

    public ShellForegroundSelection Current
    {
        get { lock (gate) return current; }
    }

    public ShellForegroundSelection Set(string family, Guid campaignId)
    {
        var normalized = NormalizeFamily(family);
        if (campaignId == Guid.Empty)
            throw new ArgumentException("Campaign ID is required.", nameof(campaignId));

        var next = new ShellForegroundSelection(normalized, campaignId);
        lock (gate)
        {
            current = next;
            WriteToDisk(filePath, next);
            return current;
        }
    }

    internal static string NormalizeFamily(string? family) =>
        (family?.Trim().ToLowerInvariant()) switch
        {
            "legacy" => "legacy",
            "seeded" => "seeded",
            _ => throw new ArgumentException("Campaign family must be 'legacy' or 'seeded'.", nameof(family))
        };

    private static ShellForegroundSelection ReadFromDisk(string path)
    {
        try
        {
            if (!File.Exists(path)) return new(null, null);
            var parsed = JsonSerializer.Deserialize<ShellForegroundSelection>(File.ReadAllText(path));
            if (parsed?.Family is "legacy" or "seeded" && parsed.CampaignId is { } id && id != Guid.Empty)
                return parsed;
        }
        catch (Exception)
        {
            // Ignore malformed or unreadable preference marker; host derives fallback from active/stored state.
        }
        return new(null, null);
    }

    private static void WriteToDisk(string path, ShellForegroundSelection value)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception)
        {
            // Best-effort marker write; in-memory foreground remains authoritative for this host run.
        }
    }
}

public sealed record StoredCampaignEntryView(
    string Family,
    Guid Id,
    string DisplayName,
    DateTimeOffset? CreatedUtc,
    DateTimeOffset? UpdatedUtc,
    long? HeadSequence,
    string? Error,
    string? LatestCheckpointLabel = null,
    int CheckpointCount = 0);

public sealed record ContinueTargetView(
    bool Available,
    string Mode,
    string? Family,
    Guid? CampaignId,
    string? DisplayName,
    bool Running,
    bool Dirty,
    string? Reason);

public sealed record LegacyFamilyShellView(
    bool HasCampaign,
    CampaignInfo? Campaign,
    string InstanceId,
    long Revision,
    bool Running,
    bool Dirty,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long? AtTicks,
    string? RecoveryError);

public sealed record SeededFamilyShellView(
    bool HasCampaign,
    CampaignInfo? Campaign,
    string InstanceId,
    long Revision,
    bool Dirty,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    string? RegionName,
    bool AllowDeveloperOmniscient,
    bool Running = false);

public sealed record ShellStateView(
    ShellForegroundSelection Foreground,
    ContinueTargetView ContinueTarget,
    LegacyFamilyShellView Legacy,
    SeededFamilyShellView Seeded,
    IReadOnlyList<StoredCampaignEntryView> StoredCampaigns);

internal static class ShellEndpoints
{
    internal static void MapShellEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/shell");

        api.MapGet("/state", (
            LabSession labSession,
            UniverseSession universeSession,
            ICampaignStore store,
            ShellForegroundTracker foreground) =>
        {
            var legacyStatus = labSession.CampaignStatus();
            long? legacyTicks = null;
            if (legacyStatus.Campaign is not null)
            {
                try { legacyTicks = labSession.Snapshot().World.ElapsedTicks; }
                catch (CampaignUnavailableException) { legacyTicks = null; }
            }

            var seededStatus = universeSession.Status();
            var legacyView = new LegacyFamilyShellView(
                HasCampaign: legacyStatus.Campaign is not null,
                Campaign: legacyStatus.Campaign,
                InstanceId: legacyStatus.InstanceId,
                Revision: legacyStatus.Revision,
                Running: legacyStatus.Running,
                Dirty: legacyStatus.Dirty,
                AtTicks: legacyTicks,
                RecoveryError: legacyStatus.RecoveryError);

            var seededView = new SeededFamilyShellView(
                HasCampaign: seededStatus.HasCampaign,
                Campaign: seededStatus.Campaign,
                InstanceId: seededStatus.InstanceId,
                Revision: seededStatus.Revision,
                Dirty: seededStatus.Dirty,
                AtTicks: seededStatus.AtTicks,
                RegionName: seededStatus.RegionName,
                AllowDeveloperOmniscient: seededStatus.AllowDeveloperOmniscient,
                Running: seededStatus.Running);

            var stored = new List<StoredCampaignEntryView>();
            foreach (var entry in store.ListCampaigns())
            {
                var isSeeded = false;
                string? latestLabel = null;
                var checkpointCount = 0;
                if (entry.Campaign is not null && entry.Error is null)
                {
                    try
                    {
                        var discovery = store.DiscoverCheckpoints(entry.Id);
                        checkpointCount = discovery.Checkpoints.Count;
                        if (checkpointCount > 0)
                        {
                            isSeeded = SeededCampaignCheckpoint.IsSeededStorageFormatVersion(discovery.Checkpoints[0].StateFormatVersion);
                            latestLabel = discovery.Checkpoints[0].Label
                                ?? discovery.Checkpoints.FirstOrDefault(cp => !string.IsNullOrWhiteSpace(cp.Label))?.Label;
                        }
                        else
                        {
                            isSeeded = store.IsSeededCampaign(entry.Id);
                        }
                    }
                    catch (Exception)
                    {
                        isSeeded = store.IsSeededCampaign(entry.Id);
                    }
                }

                stored.Add(new(
                    Family: isSeeded ? "seeded" : "legacy",
                    Id: entry.Id,
                    DisplayName: entry.Campaign?.DisplayName ?? $"Unreadable campaign ({entry.Id:D})",
                    CreatedUtc: entry.Campaign?.CreatedUtc,
                    UpdatedUtc: entry.Campaign?.UpdatedUtc,
                    HeadSequence: entry.Campaign?.HeadSequence,
                    Error: entry.Error is null ? null : "Campaign metadata could not be read.",
                    LatestCheckpointLabel: latestLabel,
                    CheckpointCount: checkpointCount));
            }

            stored.Sort((a, b) => Nullable.Compare(b.UpdatedUtc, a.UpdatedUtc));

            var currentForeground = foreground.Current;
            var continueTarget = ResolveContinueTarget(currentForeground, legacyView, seededView, stored);

            return Results.Ok(new ShellStateView(
                currentForeground,
                continueTarget,
                legacyView,
                seededView,
                stored));
        });

        api.MapPost("/foreground", (SetForegroundRequest request, ShellForegroundTracker tracker) =>
        {
            try
            {
                return Results.Ok(tracker.Set(request.Family, request.CampaignId));
            }
            catch (ArgumentException error)
            {
                return Results.BadRequest(new { code = "invalid_request", error = error.Message });
            }
        });
    }

    private static ContinueTargetView ResolveContinueTarget(
        ShellForegroundSelection foreground,
        LegacyFamilyShellView legacy,
        SeededFamilyShellView seeded,
        List<StoredCampaignEntryView> stored)
    {
        // 1. Prefer attaching to the foreground family if it already has an active authoritative session.
        if (foreground.Family == "seeded" && seeded.HasCampaign && seeded.Campaign is { } fgSeeded)
        {
            return new(true, "attach-active", "seeded", fgSeeded.Id, fgSeeded.DisplayName,
                Running: seeded.Running, Dirty: seeded.Dirty, Reason: null);
        }
        if (foreground.Family == "legacy" && legacy.HasCampaign && legacy.Campaign is { } fgLegacy)
        {
            return new(true, "attach-active", "legacy", fgLegacy.Id, fgLegacy.DisplayName,
                Running: legacy.Running, Dirty: legacy.Dirty, Reason: null);
        }

        // 2. If foreground points to a stored campaign that is not currently active, load its latest valid checkpoint.
        if (foreground.Family is not null && foreground.CampaignId is { } fgId)
        {
            var match = stored.FirstOrDefault(s => s.Id == fgId && s.Family == foreground.Family && s.Error is null);
            if (match is not null)
            {
                return new(true, "load-checkpoint", match.Family, match.Id, match.DisplayName,
                    Running: false, Dirty: false, Reason: null);
            }
        }

        // 3. Otherwise attach to any active authoritative session (seeded or legacy).
        if (seeded.HasCampaign && seeded.Campaign is { } activeSeeded)
        {
            return new(true, "attach-active", "seeded", activeSeeded.Id, activeSeeded.DisplayName,
                Running: seeded.Running, Dirty: seeded.Dirty, Reason: null);
        }
        if (legacy.HasCampaign && legacy.Campaign is { } activeLegacy)
        {
            return new(true, "attach-active", "legacy", activeLegacy.Id, activeLegacy.DisplayName,
                Running: legacy.Running, Dirty: legacy.Dirty, Reason: null);
        }

        // 4. Otherwise offer the most recently saved readable campaign across either family.
        var latestValid = stored.FirstOrDefault(s => s.Error is null);
        if (latestValid is not null)
        {
            return new(true, "load-checkpoint", latestValid.Family, latestValid.Id, latestValid.DisplayName,
                Running: false, Dirty: false, Reason: null);
        }

        if (stored.Count > 0)
        {
            return new(false, "none", null, null, null, false, false,
                "Stored campaigns exist but could not be read. Inspect Load Campaign for recovery details.");
        }

        return new(false, "none", null, null, null, false, false, "No saved campaigns available yet.");
    }

    private sealed record SetForegroundRequest(string Family, Guid CampaignId);
}
