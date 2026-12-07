using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json.Serialization;
using Quasar.Server.Persistence;
using Quasar.Simulation;

namespace Quasar.Server;

public enum UniverseViewMode
{
    Civilization,
    Omniscient
}

public sealed record UniverseObserver(UniverseViewMode Mode, string ObserverId)
{
    public string AuthorityCacheScope(string instanceId, SystemKnowledgeLevel level) =>
        Mode == UniverseViewMode.Omniscient
            ? $"omniscient|{instanceId}"
            : $"civ:{ObserverId}:{(int)level}|{instanceId}";
}

public sealed record UniversePresetOption(
    string Id,
    string Label,
    double RadiusParsecs,
    double SectorWidthParsecs,
    double DensityPerCubicParsec);

public sealed record UniverseSessionStatus(
    string InstanceId,
    long Revision,
    bool HasCampaign,
    CampaignInfo? Campaign,
    CheckpointInfo? LastCheckpoint,
    bool Dirty,
    string? SeedHex,
    string? RegionName,
    double? GenerationRadiusParsecs,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    long LastEventSequence,
    int ActiveContextCount,
    int LoadedContextCount,
    long CataloguesMaterialized,
    int CachedCatalogueCount,
    bool AllowDeveloperOmniscient,
    ImmutableArray<string> ActiveSystemIds,
    bool Running = false,
    string StopReason = "Ready",
    int DurationSeconds = 3600,
    string Mode = "once",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool RealTime = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ScopedCampaignEventView? Interrupt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ScopedCampaignEventView? FlightNotice = null);

public sealed record GalaxySystemView(
    string SystemId,
    string DisplayName,
    double XParsecs,
    double YParsecs,
    double ZParsecs,
    int SectorX,
    int SectorY,
    int SectorZ,
    bool IsAuthored,
    bool IsActive,
    string KnowledgeLevel,
    double DistanceLightYears = 0,
    string? SpectralClass = null,
    int? PlanetCount = null,
    int? MoonCount = null,
    int? BeltCount = null,
    int? WetWorldCount = null,
    int? FrozenWorldCount = null,
    int? RockyWorldCount = null,
    int? GiantWorldCount = null,
    int SpacecraftCount = 0,
    int TerrestrialCount = 0);

public sealed record GalaxyPageView(
    string InstanceId,
    string Mode,
    string ObserverId,
    ImmutableArray<GalaxySystemView> Items,
    string? NextCursor,
    int ReturnedCount,
    int ActiveContextCount,
    bool Truncated = false);

public sealed record ScopedVec3View(double X, double Y, double Z);

public sealed record ScopedSystemFrameView(
    ScopedVec3View AnchorParsecs,
    ScopedVec3View OffsetKm,
    ScopedVec3View XAxis,
    ScopedVec3View YAxis,
    ScopedVec3View ZAxis,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long EpochTicks);

public sealed record ScopedCampaignEventView(
    long Sequence,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    string SystemId,
    string ObjectId,
    string Kind,
    string Message);

public sealed record ScopedEventsPageView(
    string InstanceId,
    string Mode,
    string ObserverId,
    ImmutableArray<ScopedCampaignEventView> Items);

public sealed record ScopedBodyDefinitionView(
    string LocalId,
    string ScopedId,
    string Name,
    string Kind,
    string? ParentId,
    double RadiusKm,
    double GravitationalParameterKm3PerSecond2,
    double? SemiMajorAxisKm,
    double? Eccentricity,
    double? InclinationDegrees,
    double? LongitudeOfAscendingNodeDegrees,
    double? ArgumentOfPeriapsisDegrees,
    string? EnvironmentClass,
    double? MassEarth,
    double? EquilibriumTemperatureK,
    double? EstimatedSurfaceTemperatureK,
    double? SurfacePressurePa,
    bool HasSolidSurface,
    bool IsSurveyed,
    double? BondAlbedo = null,
    double? VolatileFraction = null,
    double? CoreMassFraction = null,
    double? ObliquityDegrees = null,
    bool? TidallyLocked = null,
    double? RotationPeriodHours = null,
    string? AtmosphereCompositionSummary = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BodyTerrestrialSummary? TerrestrialSummary = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SurfaceParityTier = null);

public sealed record ScopedBeltView(
    string Id,
    string Name,
    string Kind,
    double InnerRadiusAu,
    double OuterRadiusAu,
    double EstimatedMassEarth);

public sealed record ScopedSystemDefinitionView(
    string InstanceId,
    string SystemId,
    string DisplayName,
    string Mode,
    string ObserverId,
    string KnowledgeLevel,
    bool IsAuthored,
    bool IsActive,
    int SectorX,
    int SectorY,
    int SectorZ,
    double XParsecs,
    double YParsecs,
    double ZParsecs,
    string? SpectralClass,
    double? StellarMassSolar,
    double? StellarLuminositySolar,
    double? StellarTemperatureK,
    double? StellarAgeGyr,
    string? PrimaryBodyId,
    ImmutableArray<ScopedBodyDefinitionView> Bodies,
    ImmutableArray<ScopedBeltView> Belts,
    ScopedSystemFrameView? Frame = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SystemTerrestrialSummary? TerrestrialSummary = null);

public sealed record ScopedBodyStateView(
    string LocalId,
    string Name,
    string Kind,
    string? ParentId,
    double RadiusKm,
    double XKm,
    double YKm,
    double ZKm,
    double VxKmPerSecond,
    double VyKmPerSecond,
    double VzKmPerSecond);

public sealed record ScopedSpacecraftStateView(
    string Id,
    double XKm,
    double YKm,
    double ZKm,
    double VxKmPerSecond,
    double VyKmPerSecond,
    double VzKmPerSecond,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Position3? MapHeading = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? MapThrusting = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NavigationOptions? Navigation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ShipStatus? ShipStatus = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SailStatus? SolarSail = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CommittedFlightPlan? FlightPlan = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TrajectoryDisplay? Trajectory = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FlightPathVersion = null);

public sealed record ScopedSystemSnapshotView(
    string InstanceId,
    long Revision,
    string SystemId,
    string Mode,
    string ObserverId,
    string KnowledgeLevel,
    bool IsActive,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    ImmutableArray<ScopedBodyStateView> Bodies,
    ImmutableArray<ScopedSpacecraftStateView> Spacecraft,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? FlightPathVersions = null);

public sealed class UniverseForbiddenException(string message) : Exception(message);

/// <summary>
/// Authoritative host session for seeded multi-system campaigns.
/// Keeps read/inspection scope strictly separate from physical context activation,
/// enforces observer visibility projection before serialization, and validates
/// session revision + system scope on all mutating commands.
/// </summary>
public sealed partial class UniverseSession
{
    public const int MaxGalaxyPageLimit = 200;
    public const double MaxQueryRadiusParsecs = 250.0;
    public const long MaxAdvanceSeconds = 365L * 86_400L * 10L;

    private static readonly string GameBuild = typeof(UniverseSession).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev";

    public static ImmutableArray<UniversePresetOption> Presets { get; } =
    [
        new("sol-industrialization", "Sol Industrialization (Luna Bootstrap)", UniversePresets.DevSmall.RadiusLightYears / 3.261563777,
            UniversePresets.DevSmall.SectorWidthLightYears / 3.261563777, UniversePresets.DevSmall.SampledSystemsPerCubicParsec),
        new("dev-small", "Dev Small (~15–30 systems)", UniversePresets.DevSmall.RadiusLightYears / 3.261563777,
            UniversePresets.DevSmall.SectorWidthLightYears / 3.261563777, UniversePresets.DevSmall.SampledSystemsPerCubicParsec),
        new("dev-medium", "Dev Medium (~150–300 systems)", UniversePresets.DevMedium.RadiusLightYears / 3.261563777,
            UniversePresets.DevMedium.SectorWidthLightYears / 3.261563777, UniversePresets.DevMedium.SampledSystemsPerCubicParsec),
        new("local-100ly", "Local 100 Light-Years (~2,000+ systems)", UniversePresets.Local100LightYears.RadiusLightYears / 3.261563777,
            UniversePresets.Local100LightYears.SectorWidthLightYears / 3.261563777, UniversePresets.Local100LightYears.SampledSystemsPerCubicParsec),
    ];

    private readonly object gate = new();
    private readonly object persistenceGate = new();
    private readonly SqliteCampaignStore store;
    private readonly PlanetarySurveyPacks? surveyPacks;
    private readonly bool allowDeveloperOmniscient;
    private readonly TimeProvider playbackClock;

    private SeededCampaign? campaign;
    private CampaignInfo? campaignInfo;
    private CheckpointInfo? lastCheckpoint;
    private string instanceId = Guid.NewGuid().ToString();
    private long revision;
    private bool dirty;
    private long lastAutosaveTimestamp;

    public UniverseSession(SqliteCampaignStore store, PlanetarySurveyPacks? surveyPacks = null,
        bool allowDeveloperOmniscient = true, TimeProvider? clock = null)
    {
        this.store = store;
        this.surveyPacks = surveyPacks;
        this.allowDeveloperOmniscient = allowDeveloperOmniscient;
        this.playbackClock = clock ?? TimeProvider.System;
        this.lastAutosaveTimestamp = this.playbackClock.GetTimestamp();
    }

    public bool AllowDeveloperOmniscient => allowDeveloperOmniscient;

    public UniverseObserver AuthorizeObserver(string? mode, string? observerId, bool hasDeveloperHeader)
    {
        var normalizedMode = string.IsNullOrWhiteSpace(mode) ? "civilization" : mode.Trim().ToLowerInvariant();
        if (normalizedMode == "omniscient")
        {
            if (!allowDeveloperOmniscient || !hasDeveloperHeader)
                throw new UniverseForbiddenException("Developer omniscient queries require host authorization and X-Quasar-Developer-View: 1.");
            return new(UniverseViewMode.Omniscient, "developer-omniscient");
        }
        if (normalizedMode != "civilization")
            throw new ArgumentException("Observer mode must be 'civilization' or 'omniscient'.", nameof(mode));

        var id = string.IsNullOrWhiteSpace(observerId) ? "civ-sol" : observerId.Trim();
        if (id.Length > 64 || id.Any(char.IsControl))
            throw new ArgumentException("Invalid observer ID.", nameof(observerId));
        return new(UniverseViewMode.Civilization, id);
    }

    public UniverseSessionStatus Status()
    {
        lock (gate)
            return BuildStatusLocked();
    }

    public IReadOnlyList<CampaignInfo> ListSeededCampaigns()
    {
        var list = new List<CampaignInfo>();
        foreach (var entry in store.ListCampaigns())
        {
            if (entry.Campaign is not null && store.IsSeededCampaign(entry.Id))
                list.Add(entry.Campaign);
        }
        return list;
    }

    public UniverseSessionStatus CreateCampaign(string displayName, string? seedHex, string? presetId,
        bool activateSol = true)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("Campaign display name is required.", nameof(displayName));
        var seed = string.IsNullOrWhiteSpace(seedHex)
            ? new UniverseSeed(Guid.NewGuid().ToString("N"))
            : new UniverseSeed(seedHex.Trim());
        var normalizedPreset = presetId?.Trim().ToLowerInvariant();
        var region = ResolvePreset(presetId);
        var manifest = UniversePresets.CreateManifest(seed, region);
        var created = SeededCampaign.Create(manifest);

        if (activateSol)
        {
            created.SpawnVessel(
                GalacticSectorRegistry.AuthoredSol,
                vesselClass: "pathfinder",
                anchorBodyId: "planet-earth",
                customName: "Pathfinder",
                explicitShipId: SystemLab.ShipId,
                observerIdToMarkVisited: null);
        }

        if (string.Equals(normalizedPreset, "sol-industrialization", StringComparison.Ordinal))
        {
            created.SeedSolIndustrializationLunaBootstrap(surveyPacks);
        }

        var storedInfo = store.CreateSeededCampaign(displayName.Trim(), GameBuild, created);
        var checkpoints = store.ListCheckpoints(storedInfo.Id);

        lock (gate)
        {
            campaign = created;
            campaignInfo = storedInfo;
            lastCheckpoint = checkpoints.Count > 0 ? checkpoints[0] : null;
            instanceId = Guid.NewGuid().ToString();
            revision = 0;
            dirty = false;
            lastAutosaveTimestamp = playbackClock.GetTimestamp();
            ResetClockAndPreviewsLocked();
            return BuildStatusLocked();
        }
    }

    public CheckpointInfo SaveNamed(SessionVersion expected, string label)
    {
        lock (persistenceGate)
        {
            SeededCampaign current;
            CampaignInfo info;
            long capturedRevision;
            lock (gate)
            {
                RequireCurrentLocked(expected);
                current = RequireCampaignLocked();
                info = campaignInfo ?? throw new InvalidOperationException("No stored seeded campaign is active.");
                capturedRevision = revision;
            }

            var saved = store.SaveSeededNamed(info.Id, info.HeadSequence, label, GameBuild, current);
            lock (gate)
            {
                if (campaignInfo?.Id == info.Id)
                {
                    campaignInfo = info with { HeadSequence = saved.Sequence, UpdatedUtc = saved.CreatedUtc };
                    lastCheckpoint = saved;
                    if (revision == capturedRevision)
                        dirty = false;
                    lastAutosaveTimestamp = playbackClock.GetTimestamp();
                }
                return saved;
            }
        }
    }

    /// <summary>
    /// Writes a recovery checkpoint for the active seeded campaign strictly when dirty and either
    /// <paramref name="force"/> is true (e.g. clean shutdown) or the configured autosave interval has elapsed.
    /// </summary>
    public CheckpointInfo? TryAutosaveIfDirty(AutosaveSettings settings, bool force = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!force && !settings.Enabled)
            return null;

        lock (gate)
        {
            if (!dirty || campaign is null || campaignInfo is null)
                return null;
            if (!force && playbackClock.GetElapsedTime(lastAutosaveTimestamp) < TimeSpan.FromSeconds(settings.IntervalSeconds))
                return null;
        }

        lock (persistenceGate)
        {
            SeededCampaign current;
            CampaignInfo info;
            long capturedRevision;
            lock (gate)
            {
                if (!dirty || campaign is null || campaignInfo is null)
                    return null;
                if (!force && playbackClock.GetElapsedTime(lastAutosaveTimestamp) < TimeSpan.FromSeconds(settings.IntervalSeconds))
                    return null;
                current = campaign;
                info = campaignInfo;
                capturedRevision = revision;
            }

            var saved = store.SaveSeededRecovery(info.Id, info.HeadSequence, GameBuild, current);
            lock (gate)
            {
                if (campaignInfo?.Id == info.Id)
                {
                    campaignInfo = info with { HeadSequence = saved.Sequence, UpdatedUtc = saved.CreatedUtc };
                    lastCheckpoint = saved;
                    if (revision == capturedRevision)
                        dirty = false;
                    lastAutosaveTimestamp = playbackClock.GetTimestamp();
                }
                return saved;
            }
        }
    }

    public UniverseSessionStatus SaveAsNewCampaign(SessionVersion expected, string displayName)
    {
        var trimmed = displayName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new ArgumentException("Campaign display name is required.", nameof(displayName));

        byte[] snapshotBytes;
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before saving as a new campaign.");
            snapshotBytes = RequireCampaignLocked().Save();
        }

        var cloned = SeededCampaign.Restore(snapshotBytes);
        var storedInfo = store.CreateSeededCampaign(trimmed, GameBuild, cloned, initialCheckpointLabel: trimmed);
        var checkpoints = store.ListCheckpoints(storedInfo.Id);

        lock (gate)
        {
            RequireCurrentLocked(expected);
            campaign = cloned;
            campaignInfo = storedInfo;
            lastCheckpoint = checkpoints.Count > 0 ? checkpoints[0] : null;
            instanceId = Guid.NewGuid().ToString();
            revision = 0;
            dirty = false;
            lastAutosaveTimestamp = playbackClock.GetTimestamp();
            ResetClockAndPreviewsLocked();
            return BuildStatusLocked();
        }
    }

    public UniverseSessionStatus LoadCampaign(SessionVersion expected, Guid campaignId, Guid? checkpointId = null)
    {
        lock (gate)
            RequireCurrentLocked(expected);

        var info = store.GetCampaign(campaignId);
        if (!store.IsSeededCampaign(campaignId))
            throw new InvalidDataException("The selected campaign is a legacy single-system campaign, not a seeded universe campaign.");

        LoadedSeededCheckpoint loaded;
        if (checkpointId is { } cpId)
        {
            loaded = store.LoadSeededCheckpoint(campaignId, cpId);
        }
        else
        {
            var recovery = store.LoadLatestValidSeededCheckpoint(campaignId);
            if (recovery.Checkpoint is null)
                throw new InvalidDataException("No valid seeded checkpoint could be recovered for this campaign.");
            loaded = recovery.Checkpoint;
        }

        lock (gate)
        {
            campaign = loaded.Campaign;
            campaignInfo = info;
            lastCheckpoint = loaded.Info;
            instanceId = Guid.NewGuid().ToString();
            revision = 0;
            dirty = false;
            lastAutosaveTimestamp = playbackClock.GetTimestamp();
            ResetClockAndPreviewsLocked();
            return BuildStatusLocked();
        }
    }

    /// <summary>Bounded, visibility-projected galaxy range query. Never activates systems.</summary>
    public GalaxyPageView QueryGalaxy(UniverseObserver observer, double centerX, double centerY, double centerZ,
        double radiusParsecs, int limit, string? cursor, bool includeSummary = false)
    {
        if (!double.IsFinite(centerX) || !double.IsFinite(centerY) || !double.IsFinite(centerZ)
            || !double.IsFinite(radiusParsecs) || radiusParsecs <= 0 || radiusParsecs > MaxQueryRadiusParsecs)
            throw new ArgumentException($"Query radius must be finite and within (0, {MaxQueryRadiusParsecs}] pc.");
        if (limit is < 1 or > MaxGalaxyPageLimit)
            throw new ArgumentException($"Limit must be between 1 and {MaxGalaxyPageLimit}.");

        SeededCampaign current;
        string currentInstance;
        CivilizationKnowledgeState knowledge;
        lock (gate)
        {
            current = RequireCampaignLocked();
            currentInstance = instanceId;
            knowledge = current.GetKnowledge(observer.ObserverId);
        }

        var sphere = new GalacticSphere(new(centerX, centerY, centerZ), radiusParsecs);
        if (observer.Mode == UniverseViewMode.Omniscient)
        {
            var page = current.Sectors.FindInSphere(sphere, limit, cursor);
            var items = page.Items
                .Select(s => BuildGalaxySystemView(current, s, UniverseViewMode.Omniscient, SystemKnowledgeLevel.Surveyed, knowledge, includeSummary))
                .ToImmutableArray();
            return new(currentInstance, "omniscient", observer.ObserverId, items, page.NextCursor, items.Length, current.ActiveContextCount, page.Truncated);
        }

        // Minimal civilization view: project ONLY systems known to this observer BEFORE serialization.
        // Unknown systems are never returned, counted, or leaked through pagination cursors.
        var knownIds = knowledge.DetectedSystems.IsDefault ? ImmutableArray<string>.Empty : knowledge.DetectedSystems;
        var candidates = new List<(SystemSummary Summary, SystemKnowledgeLevel Level)>();
        foreach (var idText in knownIds)
        {
            var sysId = SystemId.Parse(idText);
            var summary = current.ResolveSummary(sysId);
            if (!sphere.Contains(summary.Anchor.AnchorParsecs))
                continue;
            candidates.Add((summary, knowledge.SystemLevel(sysId)));
        }

        candidates.Sort((a, b) => string.CompareOrdinal(a.Summary.Id.Value, b.Summary.Id.Value));
        var startIndex = 0;
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            startIndex = candidates.FindIndex(c => string.CompareOrdinal(c.Summary.Id.Value, cursor) > 0);
            if (startIndex < 0) startIndex = candidates.Count;
        }
        var slice = candidates.Skip(startIndex).Take(limit)
            .Select(c => BuildGalaxySystemView(current, c.Summary, UniverseViewMode.Civilization, c.Level, knowledge, includeSummary))
            .ToImmutableArray();
        var nextCursor = startIndex + slice.Length < candidates.Count && slice.Length > 0
            ? slice[^1].SystemId
            : null;

        return new(currentInstance, "civilization", observer.ObserverId, slice, nextCursor, slice.Length, current.ActiveContextCount);
    }

    /// <summary>Bounded AABB galaxy viewport query (H2). Visibility-projected before serialization; never activates systems.</summary>
    public GalaxyPageView QueryGalaxyBounds(UniverseObserver observer, double minX, double minY, double minZ,
        double maxX, double maxY, double maxZ, int limit, string? cursor, bool includeSummary = false)
    {
        if (!double.IsFinite(minX) || !double.IsFinite(minY) || !double.IsFinite(minZ)
            || !double.IsFinite(maxX) || !double.IsFinite(maxY) || !double.IsFinite(maxZ)
            || minX > maxX || minY > maxY || minZ > maxZ)
            throw new ArgumentException("Bounding box coordinates must be finite with min <= max on every axis.");
        var maxSpan = MaxQueryRadiusParsecs * 2.0;
        if (maxX - minX > maxSpan || maxY - minY > maxSpan || maxZ - minZ > maxSpan)
            throw new ArgumentException($"Bounding box span on each axis cannot exceed {maxSpan} pc.");
        if (limit is < 1 or > MaxGalaxyPageLimit)
            throw new ArgumentException($"Limit must be between 1 and {MaxGalaxyPageLimit}.");

        SeededCampaign current;
        string currentInstance;
        CivilizationKnowledgeState knowledge;
        lock (gate)
        {
            current = RequireCampaignLocked();
            currentInstance = instanceId;
            knowledge = current.GetKnowledge(observer.ObserverId);
        }

        var bounds = new GalacticBounds(new(minX, minY, minZ), new(maxX, maxY, maxZ));
        if (observer.Mode == UniverseViewMode.Omniscient)
        {
            var page = current.Sectors.FindInBounds(bounds, limit, cursor);
            var items = page.Items
                .Select(s => BuildGalaxySystemView(current, s, UniverseViewMode.Omniscient, SystemKnowledgeLevel.Surveyed, knowledge, includeSummary))
                .ToImmutableArray();
            return new(currentInstance, "omniscient", observer.ObserverId, items, page.NextCursor, items.Length, current.ActiveContextCount, page.Truncated);
        }

        var knownIds = knowledge.DetectedSystems.IsDefault ? ImmutableArray<string>.Empty : knowledge.DetectedSystems;
        var candidates = new List<(SystemSummary Summary, SystemKnowledgeLevel Level)>();
        foreach (var idText in knownIds)
        {
            var sysId = SystemId.Parse(idText);
            var summary = current.ResolveSummary(sysId);
            if (!bounds.Contains(summary.Anchor.AnchorParsecs))
                continue;
            candidates.Add((summary, knowledge.SystemLevel(sysId)));
        }

        candidates.Sort((a, b) => string.CompareOrdinal(a.Summary.Id.Value, b.Summary.Id.Value));
        var startIndex = 0;
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            startIndex = candidates.FindIndex(c => string.CompareOrdinal(c.Summary.Id.Value, cursor) > 0);
            if (startIndex < 0) startIndex = candidates.Count;
        }
        var slice = candidates.Skip(startIndex).Take(limit)
            .Select(c => BuildGalaxySystemView(current, c.Summary, UniverseViewMode.Civilization, c.Level, knowledge, includeSummary))
            .ToImmutableArray();
        var nextCursor = startIndex + slice.Length < candidates.Count && slice.Length > 0
            ? slice[^1].SystemId
            : null;

        return new(currentInstance, "civilization", observer.ObserverId, slice, nextCursor, slice.Length, current.ActiveContextCount);
    }

    /// <summary>Visibility-projected nearest-system lookup around a 3D galactic point (H2). Never activates systems.</summary>
    public GalaxyPageView QueryNearestSystems(UniverseObserver observer, double x, double y, double z,
        double maxRadiusParsecs, int count, bool includeSummary = false)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z)
            || !double.IsFinite(maxRadiusParsecs) || maxRadiusParsecs <= 0 || maxRadiusParsecs > MaxQueryRadiusParsecs)
            throw new ArgumentException($"Search center must be finite and maxRadiusParsecs within (0, {MaxQueryRadiusParsecs}] pc.");
        if (count is < 1 or > MaxGalaxyPageLimit)
            throw new ArgumentException($"Count must be between 1 and {MaxGalaxyPageLimit}.");

        SeededCampaign current;
        string currentInstance;
        CivilizationKnowledgeState knowledge;
        lock (gate)
        {
            current = RequireCampaignLocked();
            currentInstance = instanceId;
            knowledge = current.GetKnowledge(observer.ObserverId);
        }

        var center = new Position3(x, y, z);
        if (observer.Mode == UniverseViewMode.Omniscient)
        {
            var nearest = current.Sectors.FindNearest(center, maxRadiusParsecs, count);
            var items = nearest
                .Select(s => BuildGalaxySystemView(current, s, UniverseViewMode.Omniscient, SystemKnowledgeLevel.Surveyed, knowledge, includeSummary))
                .ToImmutableArray();
            return new(currentInstance, "omniscient", observer.ObserverId, items, null, items.Length, current.ActiveContextCount);
        }

        var knownIds = knowledge.DetectedSystems.IsDefault ? ImmutableArray<string>.Empty : knowledge.DetectedSystems;
        var matches = new List<(double Distance, SystemSummary Summary, SystemKnowledgeLevel Level)>();
        foreach (var idText in knownIds)
        {
            var sysId = SystemId.Parse(idText);
            var summary = current.ResolveSummary(sysId);
            var p = summary.Anchor.AnchorParsecs;
            var dx = p.X - x;
            var dy = p.Y - y;
            var dz = p.Z - z;
            var dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (dist <= maxRadiusParsecs)
                matches.Add((dist, summary, knowledge.SystemLevel(sysId)));
        }

        var slice = matches
            .OrderBy(m => m.Distance)
            .ThenBy(m => m.Summary.Id.Value, StringComparer.Ordinal)
            .Take(count)
            .Select(m => BuildGalaxySystemView(current, m.Summary, UniverseViewMode.Civilization, m.Level, knowledge, includeSummary))
            .ToImmutableArray();

        return new(currentInstance, "civilization", observer.ObserverId, slice, null, slice.Length, current.ActiveContextCount);
    }

    /// <summary>Visibility-filtered read-only seeded campaign event history (H5).</summary>
    public ScopedEventsPageView GetEvents(UniverseObserver observer, int limit = 100)
    {
        if (limit is < 1 or > MaxGalaxyPageLimit)
            throw new ArgumentException($"Limit must be between 1 and {MaxGalaxyPageLimit}.");

        SeededCampaign current;
        string currentInstance;
        CivilizationKnowledgeState knowledge;
        lock (gate)
        {
            current = RequireCampaignLocked();
            currentInstance = instanceId;
            knowledge = current.GetKnowledge(observer.ObserverId);
        }

        var all = current.Simulation.AllEvents();
        var filtered = new List<ScopedCampaignEventView>(Math.Min(limit, all.Length));
        for (var i = all.Length - 1; i >= 0 && filtered.Count < limit; i--)
        {
            var ev = all[i];
            if (observer.Mode == UniverseViewMode.Civilization)
            {
                if (!TryParseSystemId(ev.Id.SystemId, out var evSysId)
                    || knowledge.SystemLevel(evSysId) < SystemKnowledgeLevel.Visited)
                    continue;
            }
            var entityName = current.TryGetPlanetaryEntityLabel(ev.Id.SpacecraftId)
                ?? (TryParseSystemId(ev.Id.SystemId, out var sysIdForName)
                    ? current.Simulation.SpacecraftDisplayName(sysIdForName, ev.Id.SpacecraftId)
                    : ev.Id.SpacecraftId);
            filtered.Add(new(ev.Sequence, ev.AtTicks, ev.Id.SystemId, ev.Id.SpacecraftId, ev.Kind,
                SystemFlightOperations.FormatEventMessage(entityName, ev.Kind)));
        }

        return new(
            currentInstance,
            observer.Mode == UniverseViewMode.Omniscient ? "omniscient" : "civilization",
            observer.ObserverId,
            [.. filtered]);
    }

    private static GalaxySystemView BuildGalaxySystemView(
        SeededCampaign current,
        SystemSummary summary,
        UniverseViewMode mode,
        SystemKnowledgeLevel level,
        CivilizationKnowledgeState knowledge,
        bool includeSummary)
    {
        const double lightYearsPerParsec = 3.261563777;
        var p = summary.Anchor.AnchorParsecs;
        var distanceLy = Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z) * lightYearsPerParsec;
        var levelText = mode == UniverseViewMode.Omniscient ? "omniscient" : LevelName(level);
        var isActive = current.Simulation.IsActive(summary.Id);
        var canSeeAssets = mode == UniverseViewMode.Omniscient || level >= SystemKnowledgeLevel.Visited;
        var spacecraftCount = canSeeAssets && isActive
            ? current.Simulation.SpacecraftIds(summary.Id).Length
            : 0;
        var terrestrialCount = canSeeAssets
            ? current.CountVisiblePlanetaryEntities(summary.Id, bodyId =>
                mode == UniverseViewMode.Omniscient
                || level == SystemKnowledgeLevel.Surveyed
                || knowledge.IsBodySurveyed(new(summary.Id, bodyId)))
            : 0;

        if (!includeSummary)
        {
            return new(summary.Id.Value, summary.DisplayName, p.X, p.Y, p.Z,
                summary.Sector.X, summary.Sector.Y, summary.Sector.Z,
                summary.IsAuthored, isActive, levelText, distanceLy,
                SpacecraftCount: spacecraftCount, TerrestrialCount: terrestrialCount);
        }

        var cat = current.InspectSystem(summary);
        var spectral = cat.Star.SpectralClass;
        if (mode == UniverseViewMode.Civilization && level < SystemKnowledgeLevel.Visited)
        {
            return new(summary.Id.Value, summary.DisplayName, p.X, p.Y, p.Z,
                summary.Sector.X, summary.Sector.Y, summary.Sector.Z,
                summary.IsAuthored, isActive, levelText, distanceLy, spectral,
                SpacecraftCount: spacecraftCount, TerrestrialCount: terrestrialCount);
        }

        var planetCount = 0;
        var moonCount = 0;
        foreach (var body in cat.Definition.Catalogue.Bodies.Values)
        {
            if (body.Kind == CelestialBodyKind.Planet) planetCount++;
            else if (body.Kind == CelestialBodyKind.Moon) moonCount++;
        }
        var beltCount = cat.SmallBodyFields.Length;

        if (mode == UniverseViewMode.Civilization && level < SystemKnowledgeLevel.Surveyed)
        {
            return new(summary.Id.Value, summary.DisplayName, p.X, p.Y, p.Z,
                summary.Sector.X, summary.Sector.Y, summary.Sector.Z,
                summary.IsAuthored, isActive, levelText, distanceLy, spectral,
                planetCount, moonCount, beltCount,
                SpacecraftCount: spacecraftCount, TerrestrialCount: terrestrialCount);
        }

        var wet = 0;
        var frozen = 0;
        var rocky = 0;
        var giant = 0;
        if (cat.Descriptors.Count > 0)
        {
            foreach (var desc in cat.Descriptors.Values)
            {
                if (!cat.Definition.Catalogue.Bodies.TryGetValue(desc.LocalId, out var body)
                    || body.Kind != CelestialBodyKind.Planet)
                    continue;
                switch (desc.EnvironmentClass)
                {
                    case PlanetaryEnvironmentClass.WetTerrestrial:
                        wet++;
                        break;
                    case PlanetaryEnvironmentClass.FrozenWorld:
                        frozen++;
                        break;
                    case PlanetaryEnvironmentClass.DryTerrestrial:
                    case PlanetaryEnvironmentClass.AirlessRocky:
                        rocky++;
                        break;
                    case PlanetaryEnvironmentClass.GasGiantAtmosphere:
                    case PlanetaryEnvironmentClass.IceGiantAtmosphere:
                    case PlanetaryEnvironmentClass.SubNeptuneEnvelope:
                        giant++;
                        break;
                }
            }
        }
        else if (summary.IsAuthored && summary.Id == GalacticSectorRegistry.AuthoredSol.Id)
        {
            foreach (var body in cat.Definition.Catalogue.Bodies.Values)
            {
                if (body.Kind != CelestialBodyKind.Planet) continue;
                if (body.Id == "planet-earth") wet++;
                else if (body.Physical?.Shape?.Observation?.Value?.Kind == ReferenceSurfaceKind.AtmosphericPressureLevel) giant++;
                else rocky++;
            }
        }

        return new(summary.Id.Value, summary.DisplayName, p.X, p.Y, p.Z,
            summary.Sector.X, summary.Sector.Y, summary.Sector.Z,
            summary.IsAuthored, isActive, levelText, distanceLy, spectral,
            planetCount, moonCount, beltCount, wet, frozen, rocky, giant,
            spacecraftCount, terrestrialCount);
    }

    /// <summary>Read-only scoped static system definition, projected by observer visibility. Never activates contexts.</summary>
    public ScopedSystemDefinitionView GetSystemDefinition(UniverseObserver observer, string systemIdText,
        SectorAddress? sectorHint = null)
    {
        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var cat = current.InspectSystem(summary);
        var star = cat.Star;
        var def = cat.Definition;

        var bodies = ImmutableArray.CreateBuilder<ScopedBodyDefinitionView>();
        foreach (var body in def.Catalogue.Bodies.Values.OrderBy(b => b.Id, StringComparer.Ordinal))
        {
            var isPrimaryStar = body.Id == def.PrimaryBodyId;
            // Detected-only civilization sees only the primary star, not undiscovered planets/moons.
            if (observer.Mode == UniverseViewMode.Civilization && level == SystemKnowledgeLevel.Detected && !isPrimaryStar)
                continue;

            cat.Descriptors.TryGetValue(body.Id, out var desc);
            var scopedId = new ScopedBodyId(summary.Id, body.Id);
            var bodySurveyed = observer.Mode == UniverseViewMode.Omniscient
                || level == SystemKnowledgeLevel.Surveyed
                || knowledge.IsBodySurveyed(scopedId);

            var shape = body.Physical?.Shape?.Observation?.Value;
            var envRef = body.Physical?.Environment;
            var surfacePressurePa = desc?.SurfacePressurePa ?? envRef?.ReferencePressurePa?.Observation?.Value;
            var atmoSummary = bodySurveyed ? FormatAtmosphereComposition(envRef?.AtmosphereComposition?.Observation?.Value) : null;
            var bodySummary = bodySurveyed ? current.GetBodyTerrestrialSummary(summary.Id, body.Id) : null;
            var parityTier = summary.IsAuthored && summary.Id == GalacticSectorRegistry.AuthoredSol.Id
                ? SolBodyDescriptorCatalog.ClassifyTier(body.Id).ToString()
                : shape?.Kind switch
                {
                    ReferenceSurfaceKind.SolidSurface => "BackboneSolidSurface",
                    ReferenceSurfaceKind.AtmosphericPressureLevel => "PressureLevelAtmosphere",
                    _ => "NonSurface",
                };
            bodies.Add(new(
                body.Id,
                $"{summary.Id.Value}/{body.Id}",
                body.Name,
                body.Kind.ToString(),
                body.ParentId,
                body.RadiusKm,
                body.GravitationalParameterKm3PerSecond2,
                body.Orbit?.SemiMajorAxisKm,
                body.Orbit?.Eccentricity,
                body.Orbit is { } o ? double.RadiansToDegrees(o.InclinationRadians) : null,
                body.Orbit is { } oNode ? double.RadiansToDegrees(oNode.LongitudeOfAscendingNodeRadians) : null,
                body.Orbit is { } oPeri ? double.RadiansToDegrees(oPeri.ArgumentOfPeriapsisRadians) : null,
                bodySurveyed ? desc?.EnvironmentClass.ToString() : null,
                desc?.MassEarth,
                desc?.EquilibriumTemperatureK,
                bodySurveyed ? desc?.EstimatedSurfaceTemperatureK : null,
                bodySurveyed ? surfacePressurePa : null,
                shape?.Kind == ReferenceSurfaceKind.SolidSurface,
                bodySurveyed,
                desc?.BondAlbedo,
                bodySurveyed ? desc?.VolatileFraction : null,
                bodySurveyed ? desc?.CoreMassFraction : null,
                bodySurveyed ? desc?.ObliquityDegrees : null,
                bodySurveyed ? desc?.TidallyLocked : null,
                bodySurveyed ? desc?.RotationPeriodHours : null,
                atmoSummary,
                bodySummary,
                parityTier));
        }

        var canSeeSystemTerrestrial = observer.Mode == UniverseViewMode.Omniscient || level >= SystemKnowledgeLevel.Visited;
        SystemTerrestrialSummary? systemTerrestrial = canSeeSystemTerrestrial
            ? current.GetSystemTerrestrialSummary(summary.Id, bodyId =>
                observer.Mode == UniverseViewMode.Omniscient
                || level == SystemKnowledgeLevel.Surveyed
                || knowledge.IsBodySurveyed(new(summary.Id, bodyId)))
            : null;

        var belts = observer.Mode == UniverseViewMode.Civilization && level == SystemKnowledgeLevel.Detected
            ? ImmutableArray<ScopedBeltView>.Empty
            : [.. cat.SmallBodyFields.Select(b => new ScopedBeltView(
                b.Id.LocalId, b.Name, b.Kind.ToString(), b.InnerAu, b.OuterAu, b.EstimatedTotalMassEarth))];

        ScopedSystemFrameView? frameView = def.Frame is { } frame
            ? new(
                new(frame.OriginAtEpoch.AnchorParsecs.X, frame.OriginAtEpoch.AnchorParsecs.Y, frame.OriginAtEpoch.AnchorParsecs.Z),
                new(frame.OriginAtEpoch.OffsetKm.X, frame.OriginAtEpoch.OffsetKm.Y, frame.OriginAtEpoch.OffsetKm.Z),
                new(frame.XAxis.X, frame.XAxis.Y, frame.XAxis.Z),
                new(frame.YAxis.X, frame.YAxis.Y, frame.YAxis.Z),
                new(frame.ZAxis.X, frame.ZAxis.Y, frame.ZAxis.Z),
                frame.EpochTicks)
            : null;

        return new(
            currentInstance,
            summary.Id.Value,
            summary.DisplayName,
            observer.Mode == UniverseViewMode.Omniscient ? "omniscient" : "civilization",
            observer.ObserverId,
            observer.Mode == UniverseViewMode.Omniscient ? "omniscient" : LevelName(level),
            summary.IsAuthored,
            current.Simulation.IsActive(summary.Id),
            summary.Sector.X, summary.Sector.Y, summary.Sector.Z,
            summary.Anchor.AnchorParsecs.X, summary.Anchor.AnchorParsecs.Y, summary.Anchor.AnchorParsecs.Z,
            star.SpectralClass,
            star.MassSolar,
            star.LuminositySolar,
            star.EffectiveTemperatureK,
            star.AgeGyr,
            def.PrimaryBodyId,
            bodies.ToImmutable(),
            belts,
            frameView,
            systemTerrestrial);
    }

    /// <summary>Read-only dynamic scoped snapshot at the authoritative campaign tick. Never activates contexts.</summary>
    public ScopedSystemSnapshotView GetSystemSnapshot(UniverseObserver observer, string systemIdText,
        SectorAddress? sectorHint = null)
    {
        var (current, currentInstance, summary, level, _) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var cat = current.InspectSystem(summary);
        long ticks;
        long currentRev;
        lock (gate)
        {
            ticks = current.AtTicks;
            currentRev = revision;
        }

        var states = cat.Definition.Catalogue.GetStates(ticks);
        var bodies = ImmutableArray.CreateBuilder<ScopedBodyStateView>();
        foreach (var body in cat.Definition.Catalogue.Bodies.Values.OrderBy(b => b.Id, StringComparer.Ordinal))
        {
            if (observer.Mode == UniverseViewMode.Civilization && level == SystemKnowledgeLevel.Detected
                && body.Id != cat.Definition.PrimaryBodyId)
                continue;
            var state = states[body.Id];
            bodies.Add(new(body.Id, body.Name, body.Kind.ToString(), body.ParentId, body.RadiusKm,
                state.PositionKm.X, state.PositionKm.Y, state.PositionKm.Z,
                state.VelocityKmPerSecond.X, state.VelocityKmPerSecond.Y, state.VelocityKmPerSecond.Z));
        }

        var spacecraft = ImmutableArray.CreateBuilder<ScopedSpacecraftStateView>();
        Dictionary<string, string>? flightPathVersions = null;
        var canSeeSpacecraft = observer.Mode == UniverseViewMode.Omniscient || level >= SystemKnowledgeLevel.Visited;
        if (canSeeSpacecraft && current.Simulation.IsActive(summary.Id))
        {
            var telemetry = current.Simulation.CaptureSystemSpacecraftTelemetry(summary.Id);
            flightPathVersions = new Dictionary<string, string>(telemetry.Length, StringComparer.Ordinal);
            foreach (var ship in telemetry)
            {
                flightPathVersions[ship.Id] = ship.FlightPathVersion;
                spacecraft.Add(new(
                    ship.Id,
                    ship.State.PositionKm.X, ship.State.PositionKm.Y, ship.State.PositionKm.Z,
                    ship.State.VelocityKmPerSecond.X, ship.State.VelocityKmPerSecond.Y, ship.State.VelocityKmPerSecond.Z,
                    ship.Name,
                    ship.MapHeading,
                    ship.MapThrusting,
                    ship.Navigation,
                    ship.ShipStatus,
                    ship.SolarSail,
                    ship.FlightPlan,
                    ship.Trajectory,
                    ship.FlightPathVersion));
            }
        }

        return new(
            currentInstance,
            currentRev,
            summary.Id.Value,
            observer.Mode == UniverseViewMode.Omniscient ? "omniscient" : "civilization",
            observer.ObserverId,
            observer.Mode == UniverseViewMode.Omniscient ? "omniscient" : LevelName(level),
            current.Simulation.IsActive(summary.Id),
            ticks,
            bodies.ToImmutable(),
            spacecraft.ToImmutable(),
            flightPathVersions);
    }

    /// <summary>Visibility-checked planetary world resolution with authority- and survey-aware cache scope. Never activates contexts.</summary>
    public (string InstanceId, string AuthorityScopeKey, PlanetaryGeography.PlanetaryWorld World, ResourceOverlayProjection ResourceOverlay) CaptureScopedGeography(
        UniverseObserver observer, string systemIdText, string localBodyId, SectorAddress? sectorHint = null)
    {
        if (string.IsNullOrWhiteSpace(localBodyId))
            throw new ArgumentException("Body ID is required.", nameof(localBodyId));

        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        var scopedBody = new ScopedBodyId(summary.Id, localBodyId);
        if (observer.Mode == UniverseViewMode.Civilization
            && level < SystemKnowledgeLevel.Surveyed
            && !knowledge.IsBodySurveyed(scopedBody))
        {
            throw new KeyNotFoundException("Planetary geography is not visible to this observer.");
        }

        var world = current.InspectBodyGeography(summary, localBodyId, surveyPacks);
        var overlay = current.BuildResourceOverlayProjection(
            observer.ObserverId,
            observer.Mode == UniverseViewMode.Omniscient,
            summary,
            localBodyId,
            surveyPacks);
        var scopeKey = observer.Mode == UniverseViewMode.Omniscient
            ? $"{observer.AuthorityCacheScope(currentInstance, level)}:omni"
            : $"{observer.AuthorityCacheScope(currentInstance, level)}:sr{overlay.SurveyRevision}:bl{(int)overlay.BodyLevel}";
        return (currentInstance, scopeKey, world, overlay);
    }

    public UniverseSessionStatus ActivateSystem(SessionVersion expected, string systemIdText,
        SectorAddress? sectorHint, bool includeScoutShip)
    {
        lock (gate)
        {
            RequireCurrentLocked(expected);
            var current = RequireCampaignLocked();
            var id = ParseSystemId(systemIdText);
            var summary = current.ResolveSummary(id, sectorHint);
            if (current.Simulation.ContainsContext(id))
                throw new InvalidOperationException($"System '{id.Value}' is already active.");

            if (running)
                throw new InvalidOperationException("Stop time processing before activating a system.");
            if (includeScoutShip)
            {
                current.SpawnVessel(summary, "pathfinder", anchorBodyId: null, customName: null, explicitShipId: null,
                    observerIdToMarkVisited: null);
            }
            else
            {
                current.ActivateSystem(summary, null);
            }

            AdvanceRevisionLocked();
            dirty = true;
            return BuildStatusLocked();
        }
    }

    public UniverseSessionStatus DeactivateSystem(SessionVersion expected, string systemIdText)
    {
        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before deactivating a system.");
            var current = RequireCampaignLocked();
            var id = ParseSystemId(systemIdText);
            if (!current.DeactivateSystem(id))
                throw new KeyNotFoundException($"System '{id.Value}' is not loaded.");
            AdvanceRevisionLocked();
            dirty = true;
            return BuildStatusLocked();
        }
    }

    public (UniverseSessionStatus Status, CampaignAdvance Advance) AdvanceClock(SessionVersion expected, long deltaSeconds)
    {
        if (deltaSeconds <= 0 || deltaSeconds > MaxAdvanceSeconds)
            throw new ArgumentException($"Advance duration must be between 1 and {MaxAdvanceSeconds} seconds.");

        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before manually advancing the clock.");
            var current = RequireCampaignLocked();
            var target = checked(current.AtTicks + deltaSeconds * TimeSpan.TicksPerSecond);
            var advance = current.AdvanceTo(target, surveyPacks);
            AdvanceRevisionLocked();
            dirty = true;
            return (BuildStatusLocked(), advance);
        }
    }

    public UniverseSessionStatus RecordSurvey(SessionVersion expected, string observerId, string systemIdText,
        SystemKnowledgeLevel level, string? localBodyId, SectorAddress? sectorHint = null)
    {
        lock (gate)
        {
            RequireCurrentLocked(expected);
            var current = RequireCampaignLocked();
            var id = ParseSystemId(systemIdText);
            var summary = current.ResolveSummary(id, sectorHint);

            ScopedBodyId? scopedBody = null;
            if (!string.IsNullOrWhiteSpace(localBodyId))
            {
                // Cross-scope guard: verify the body actually exists inside this exact system.
                var cat = current.InspectSystem(summary);
                if (!cat.Definition.Catalogue.Bodies.ContainsKey(localBodyId))
                    throw new ArgumentException($"Body '{localBodyId}' does not exist in system '{id.Value}'.");
                scopedBody = new ScopedBodyId(id, localBodyId);
            }

            current.RecordKnowledge(observerId, id, level, scopedBody, summary.Sector);
            AdvanceRevisionLocked();
            dirty = true;
            return BuildStatusLocked();
        }
    }

    private (SeededCampaign Campaign, string InstanceId, SystemSummary Summary, SystemKnowledgeLevel Level,
        CivilizationKnowledgeState Knowledge) ResolveVisibleSystem(UniverseObserver observer, string systemIdText,
        SectorAddress? sectorHint)
    {
        var id = ParseSystemId(systemIdText);
        SeededCampaign current;
        string currentInstance;
        CivilizationKnowledgeState knowledge;
        lock (gate)
        {
            current = RequireCampaignLocked();
            currentInstance = instanceId;
            knowledge = current.GetKnowledge(observer.ObserverId);
        }

        var level = observer.Mode == UniverseViewMode.Omniscient
            ? SystemKnowledgeLevel.Surveyed
            : knowledge.SystemLevel(id);
        if (observer.Mode == UniverseViewMode.Civilization && level == SystemKnowledgeLevel.Unknown)
            throw new KeyNotFoundException("System is not visible to this observer.");

        var summary = current.ResolveSummary(id, sectorHint);
        return (current, currentInstance, summary, level, knowledge);
    }

    private UniverseSessionStatus BuildStatusLocked() => campaign is null
        ? new(instanceId, revision, false, null, null, false, null, null, null, 0, 0, 0, 0, 0, 0, allowDeveloperOmniscient, [],
            running, stopReason, durationSeconds, mode, realTime, interrupt, flightNotice)
        : new(
            instanceId,
            revision,
            true,
            campaignInfo,
            lastCheckpoint,
            dirty,
            campaign.Manifest.Seed.Value,
            campaign.Manifest.Region.PresetId,
            campaign.Sectors.GenerationRadiusParsecs,
            campaign.AtTicks,
            campaign.LastEventSequence,
            campaign.ActiveContextCount,
            campaign.LoadedContextCount,
            campaign.CataloguesMaterialized,
            campaign.CachedCatalogueCount,
            allowDeveloperOmniscient,
            [.. campaign.Simulation.ActiveSystemIds.Select(id => id.Value)],
            running,
            stopReason,
            durationSeconds,
            mode,
            realTime,
            interrupt,
            flightNotice);

    private void RequireCurrentLocked(SessionVersion expected)
    {
        if (expected.InstanceId != instanceId || expected.Revision != revision)
            throw new InvalidOperationException("Universe session changed. Refresh and review before trying again.");
    }

    private SeededCampaign RequireCampaignLocked() =>
        campaign ?? throw new CampaignUnavailableException("Create or load a seeded universe campaign first.", recoveryFailed: false);

    private static UniverseGenerationRegion ResolvePreset(string? presetId) =>
        (presetId?.Trim().ToLowerInvariant()) switch
        {
            null or "" or "dev-small" or "sol-industrialization" => UniversePresets.DevSmall,
            "dev-medium" => UniversePresets.DevMedium,
            "local-100ly" => UniversePresets.Local100LightYears,
            _ => throw new ArgumentException($"Unknown universe preset '{presetId}'.")
        };

    private static SystemId ParseSystemId(string text)
    {
        try { return SystemId.Parse(text); }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            throw new ArgumentException($"Invalid system ID '{text}'.", ex);
        }
    }

    private static bool TryParseSystemId(string? text, out SystemId id)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            try
            {
                id = SystemId.Parse(text);
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                // Ignore malformed system IDs in historical event rows.
            }
        }
        id = default;
        return false;
    }

    private static string LevelName(SystemKnowledgeLevel level) => level switch
    {
        SystemKnowledgeLevel.Detected => "detected",
        SystemKnowledgeLevel.Visited => "visited",
        SystemKnowledgeLevel.Surveyed => "surveyed",
        _ => "unknown"
    };

    private static string? FormatAtmosphereComposition(BodyComposition? composition)
    {
        if (composition is null || composition.Constituents.IsDefaultOrEmpty)
            return null;
        var top = composition.Constituents
            .Where(c => c.Fraction >= 0.005)
            .OrderByDescending(c => c.Fraction)
            .Take(3)
            .Select(c => $"{c.Species} {Math.Round(c.Fraction * 100):0}%")
            .ToArray();
        return top.Length > 0 ? string.Join(" · ", top) : null;
    }
}
