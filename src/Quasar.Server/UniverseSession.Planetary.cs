using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record ScopedPlanetaryEntityView(
    string Id,
    string Kind,
    string Label,
    double LatitudeDegrees,
    double LongitudeDegrees,
    double HeightKm,
    double HeadingDegrees,
    double DepthMetres,
    PlanetaryDimensions Dimensions,
    PlanetarySpatialRegion SpatialRegion,
    ImmutableArray<string> Overlapping2dEntityIds,
    ImmutableArray<string> Overlapping3dEntityIds,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long PlacedAtTicks,
    string OwnerId = "civ-sol",
    string? ParentOrganizationId = null,
    int Quantity = 1,
    double CurrentSpeedMps = 0,
    double OrderedSpeedMps = 0,
    double? OrderedHeadingDegrees = null,
    double? TargetDepthMetres = null,
    double? TargetAltitudeKm = null,
    double? AglMetres = null,
    string OperationalState = "Stationary",
    string? StatusReason = null,
    PlanetaryMobilityProfile? MobilityProfile = null,
    PlanetaryActiveRoute? ActiveRoute = null,
    PlanetaryDirectOrder? DirectOrder = null,
    PlanetaryVerticalTransition? VerticalTransition = null,
    PlanetaryNotificationPreferences? Notifications = null,
    PlanetaryMobilityEvaluation? MobilitySnapshot = null);

public sealed record ScopedPlanetaryEntitiesResponse(
    string InstanceId,
    long Revision,
    string SystemId,
    string BodyId,
    bool SupportsPlacement,
    ImmutableArray<ScopedPlanetaryEntityView> Entities,
    ImmutableArray<PlanetaryEntityArchetype> Archetypes,
    string? EditedEntityId = null,
    PlanetaryPlacementEvaluation? Evaluation = null,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks = 0,
    PlanetaryRoutePlan? RoutePlan = null,
    ImmutableArray<PlanetaryMobilityProfile> MobilityPresets = default);

public sealed record ScopedSystemTerrestrialSummaryResponse(
    string InstanceId,
    long Revision,
    string Mode,
    string ObserverId,
    SystemTerrestrialSummary Summary);

public sealed record CampaignAssetSpacecraftView(
    string Id,
    string Name,
    string SystemId);

public sealed record CampaignAssetBodyView(
    string BodyId,
    string BodyName,
    string BodyKind,
    BodyTerrestrialSummary Summary,
    ImmutableArray<TerrestrialTreeEntry> Entries);

public sealed record CampaignAssetSystemView(
    string SystemId,
    string DisplayName,
    int SectorX,
    int SectorY,
    int SectorZ,
    double XParsecs,
    double YParsecs,
    double ZParsecs,
    int SpacecraftCount,
    int TerrestrialCount,
    int ActiveTerrestrialOrders,
    ImmutableArray<CampaignAssetSpacecraftView> Spacecraft,
    ImmutableArray<CampaignAssetBodyView> Bodies);

public sealed record CampaignAssetsResponse(
    string InstanceId,
    long Revision,
    string Mode,
    string ObserverId,
    int TotalSpacecraft,
    int TotalTerrestrial,
    ImmutableArray<CampaignAssetSystemView> Systems);

public sealed partial class UniverseSession
{
    public static readonly ImmutableArray<PlanetaryMobilityProfile> DeveloperMobilityPresets =
    [
        PlanetaryMobilityProfile.TankCompanyDefault,
        PlanetaryMobilityProfile.NavalShipDefault,
        PlanetaryMobilityProfile.SubmarineDefault,
        PlanetaryMobilityProfile.FixedWingAircraftDefault,
        PlanetaryMobilityProfile.HoverRotaryAircraftPreset,
        PlanetaryMobilityProfile.LowDensityAtmosphericPreset,
        PlanetaryMobilityProfile.StationaryLandDefault,
        PlanetaryMobilityProfile.StationarySubterraneanDefault,
    ];

    public CampaignAssetsResponse GetCampaignAssets(UniverseObserver observer)
    {
        SeededCampaign current;
        string currentInstance;
        long rev;
        CivilizationKnowledgeState knowledge;
        lock (gate)
        {
            current = RequireCampaignLocked();
            currentInstance = instanceId;
            rev = revision;
            knowledge = current.GetKnowledge(observer.ObserverId);
        }

        // Collect ONLY systems that currently host spacecraft or placed terrestrial entities (O(populated systems)).
        var candidateSystemIds = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var activeId in current.Simulation.ActiveSystemIds)
        {
            if (current.Simulation.SpacecraftIds(activeId).Length > 0)
                candidateSystemIds.Add(activeId.Value);
        }
        foreach (var terrSysId in current.GetPlanetaryEntitySystemIds())
            candidateSystemIds.Add(terrSysId.Value);

        var systems = ImmutableArray.CreateBuilder<CampaignAssetSystemView>();
        var totalShips = 0;
        var totalTerrestrial = 0;

        foreach (var sysIdText in candidateSystemIds)
        {
            var sysId = SystemId.Parse(sysIdText);
            var level = observer.Mode == UniverseViewMode.Omniscient
                ? SystemKnowledgeLevel.Surveyed
                : knowledge.SystemLevel(sysId);
            if (observer.Mode == UniverseViewMode.Civilization && level < SystemKnowledgeLevel.Visited)
                continue;

            var ships = ImmutableArray.CreateBuilder<CampaignAssetSpacecraftView>();
            if (current.Simulation.IsActive(sysId))
            {
                foreach (var shipId in current.Simulation.SpacecraftIds(sysId))
                {
                    var shipName = current.Simulation.SpacecraftDisplayName(sysId, shipId);
                    ships.Add(new(shipId, shipName, sysIdText));
                }
            }

            var terrSummary = current.GetSystemTerrestrialSummary(sysId, bodyId =>
                observer.Mode == UniverseViewMode.Omniscient
                || level == SystemKnowledgeLevel.Surveyed
                || knowledge.IsBodySurveyed(new(sysId, bodyId)));

            if (ships.Count == 0 && terrSummary.TotalEntities == 0)
                continue;

            var summary = current.ResolveSummary(sysId);
            var bodies = ImmutableArray.CreateBuilder<CampaignAssetBodyView>();
            if (terrSummary.TotalEntities > 0)
            {
                var cat = current.InspectSystem(summary);
                var entriesByBody = terrSummary.Entries
                    .GroupBy(e => e.BodyId, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.ToImmutableArray(), StringComparer.Ordinal);

                foreach (var bodySum in terrSummary.ByBody)
                {
                    var bodyDef = cat.Definition.Catalogue.Bodies.TryGetValue(bodySum.BodyId, out var b) ? b : null;
                    var bodyName = bodyDef?.Name ?? bodySum.BodyId;
                    var bodyKind = bodyDef?.Kind.ToString().ToLowerInvariant() ?? "planet";
                    var entries = entriesByBody.TryGetValue(bodySum.BodyId, out var list) ? list : [];
                    bodies.Add(new(bodySum.BodyId, bodyName, bodyKind, bodySum, entries));
                }
            }

            var p = summary.Anchor.AnchorParsecs;
            totalShips += ships.Count;
            totalTerrestrial += terrSummary.TotalEntities;
            systems.Add(new(
                summary.Id.Value,
                summary.DisplayName,
                summary.Sector.X,
                summary.Sector.Y,
                summary.Sector.Z,
                p.X,
                p.Y,
                p.Z,
                ships.Count,
                terrSummary.TotalEntities,
                terrSummary.ActiveOrders,
                ships.ToImmutable(),
                bodies.ToImmutable()));
        }

        // Sort authored Sol first, then alphabetically by display name for predictable scanning.
        var ordered = systems
            .OrderByDescending(s => string.Equals(s.SystemId, GalacticSectorRegistry.AuthoredSol.Id.Value, StringComparison.Ordinal))
            .ThenBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray();

        return new(
            currentInstance,
            rev,
            observer.Mode == UniverseViewMode.Omniscient ? "omniscient" : "civilization",
            observer.ObserverId,
            totalShips,
            totalTerrestrial,
            ordered);
    }

    public ScopedSystemTerrestrialSummaryResponse GetSystemTerrestrialSummary(
        UniverseObserver observer,
        string systemIdText,
        SectorAddress? sectorHint = null)
    {
        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        long rev;
        lock (gate) rev = revision;

        var canSeeAny = observer.Mode == UniverseViewMode.Omniscient || level >= SystemKnowledgeLevel.Visited;
        var result = canSeeAny
            ? current.GetSystemTerrestrialSummary(summary.Id, bodyId =>
                observer.Mode == UniverseViewMode.Omniscient
                || level == SystemKnowledgeLevel.Surveyed
                || knowledge.IsBodySurveyed(new(summary.Id, bodyId)))
            : new SystemTerrestrialSummary(summary.Id.Value, 0, 0, 0, 0, 0, 0, 0, [], []);

        return new(
            currentInstance,
            rev,
            observer.Mode == UniverseViewMode.Omniscient ? "omniscient" : "civilization",
            observer.ObserverId,
            result);
    }

    public ScopedPlanetaryEntitiesResponse GetPlanetaryEntities(
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint = null)
    {
        var (current, currentInstance, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyGeographyReadable(observer, summary.Id, localBodyId, level, knowledge);
        var world = current.InspectBodyGeography(summary, localBodyId, surveyPacks);
        long rev;
        lock (gate) rev = revision;
        return BuildPlanetaryEntitiesResponse(current, currentInstance, rev, summary.Id, localBodyId, world);
    }

    public PlanetaryPlacementEvaluation ValidatePlanetaryPlacement(
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string kindKey,
        double latitudeDegrees,
        double longitudeDegrees,
        double headingDegrees,
        double? depthMetres,
        string? excludeEntityId = null,
        PlanetaryMobilityProfile? mobilityProfile = null,
        double? altitudeKm = null)
    {
        var (current, _, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyGeographyReadable(observer, summary.Id, localBodyId, level, knowledge);
        if (!PlanetaryEntityArchetypes.TryParseKey(kindKey, out var kind))
            throw new ArgumentException($"Unsupported planetary entity kind '{kindKey}'.");
        mobilityProfile?.Validate();
        var location = ParseGeodeticDegrees(latitudeDegrees, longitudeDegrees, altitudeKm ?? 0);
        var world = current.InspectBodyGeography(summary, localBodyId, surveyPacks);
        return current.ValidatePlanetaryPlacement(summary.Id, localBodyId, world, kind, location,
            double.DegreesToRadians(headingDegrees % 360.0), depthMetres, excludeEntityId, mobilityProfile, altitudeKm);
    }

    public ScopedPlanetaryEntitiesResponse PlacePlanetaryEntity(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string kindKey,
        double latitudeDegrees,
        double longitudeDegrees,
        double headingDegrees,
        double? depthMetres,
        string? label,
        int? quantity = null,
        double? altitudeKm = null,
        PlanetaryMobilityProfile? mobilityProfile = null,
        string? parentOrganizationId = null,
        PlanetaryNotificationPreferences? notifications = null)
    {
        if (!PlanetaryEntityArchetypes.TryParseKey(kindKey, out var kind))
            throw new ArgumentException($"Unsupported planetary entity kind '{kindKey}'.");
        mobilityProfile?.Validate();
        var location = ParseGeodeticDegrees(latitudeDegrees, longitudeDegrees, altitudeKm ?? 0);
        var headingRad = double.DegreesToRadians(headingDegrees % 360.0);

        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before placing planetary entities.");
            var current = RequireCampaignLocked();
            var id = ParseSystemId(systemIdText);
            var summary = current.ResolveSummary(id, sectorHint);
            var knowledge = current.GetKnowledge(observer.ObserverId);
            var level = knowledge.SystemLevel(summary.Id);
            RequireBodyGeographyReadable(observer, summary.Id, localBodyId, level, knowledge);

            var world = current.InspectBodyGeography(summary, localBodyId, surveyPacks);
            var evaluation = current.ValidatePlanetaryPlacement(summary.Id, localBodyId, world, kind, location,
                headingRad, depthMetres, excludeEntityId: null, mobilityProfile, altitudeKm);
            if (!evaluation.IsValid)
                throw new ArgumentException(evaluation.Reason);

            var placed = current.PlacePlanetaryEntity(summary.Id, localBodyId, world, kind, location, headingRad,
                depthMetres, label, quantity, altitudeKm, mobilityProfile, observer.ObserverId, parentOrganizationId, notifications);
            AdvanceRevisionLocked();
            dirty = true;
            return BuildPlanetaryEntitiesResponse(current, instanceId, revision, summary.Id, localBodyId, world,
                placed.Id, evaluation);
        }
    }

    public ScopedPlanetaryEntitiesResponse ConfigurePlanetaryEntity(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string entityId,
        string? label,
        int? quantity,
        PlanetaryMobilityProfile? mobilityProfile,
        string? parentOrganizationId,
        PlanetaryNotificationPreferences? notifications)
    {
        if (string.IsNullOrWhiteSpace(entityId))
            throw new ArgumentException("entityId is required.");
        mobilityProfile?.Validate();

        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before configuring planetary entities.");
            var current = RequireCampaignLocked();
            var id = ParseSystemId(systemIdText);
            var summary = current.ResolveSummary(id, sectorHint);
            var knowledge = current.GetKnowledge(observer.ObserverId);
            var level = knowledge.SystemLevel(summary.Id);
            RequireBodyGeographyReadable(observer, summary.Id, localBodyId, level, knowledge);

            var world = current.InspectBodyGeography(summary, localBodyId, surveyPacks);
            var updated = current.ConfigurePlanetaryEntity(summary.Id, localBodyId, entityId, world,
                label, quantity, mobilityProfile, parentOrganizationId, notifications);
            AdvanceRevisionLocked();
            dirty = true;
            return BuildPlanetaryEntitiesResponse(current, instanceId, revision, summary.Id, localBodyId, world, updated.Id);
        }
    }

    public PlanetaryRoutePlan PreviewPlanetaryRoute(
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string entityId,
        IReadOnlyList<PlanetaryWaypoint> waypoints,
        string? modeText,
        double? orderedSpeedMps,
        double? targetDepthMetres,
        double? targetAltitudeKm,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(entityId))
            throw new ArgumentException("entityId is required.");
        var routeMode = ParseRouteMode(modeText);
        var (current, _, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyGeographyReadable(observer, summary.Id, localBodyId, level, knowledge);
        var world = current.InspectBodyGeography(summary, localBodyId, surveyPacks);
        return current.PreviewPlanetaryRoute(summary.Id, localBodyId, entityId, world, waypoints, routeMode,
            orderedSpeedMps, targetDepthMetres, targetAltitudeKm, cancellationToken);
    }

    public ScopedPlanetaryEntitiesResponse ExecutePlanetaryOrder(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string entityId,
        string operation,
        double? headingDegrees,
        double? orderedSpeedMps,
        double? targetDepthMetres,
        double? targetAltitudeKm,
        IReadOnlyList<PlanetaryWaypoint>? waypoints,
        string? routeModeText,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(entityId))
            throw new ArgumentException("entityId is required.");
        if (string.IsNullOrWhiteSpace(operation))
            throw new ArgumentException("operation is required.");

        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before issuing planetary orders.");
            var current = RequireCampaignLocked();
            var id = ParseSystemId(systemIdText);
            var summary = current.ResolveSummary(id, sectorHint);
            var knowledge = current.GetKnowledge(observer.ObserverId);
            var level = knowledge.SystemLevel(summary.Id);
            RequireBodyGeographyReadable(observer, summary.Id, localBodyId, level, knowledge);

            var world = current.InspectBodyGeography(summary, localBodyId, surveyPacks);
            ScopedPlanetaryEntityRecord updated;
            PlanetaryRoutePlan? routePlan = null;

            switch (operation.Trim().ToLowerInvariant())
            {
                case "direct":
                    if (headingDegrees is null || orderedSpeedMps is null)
                        throw new ArgumentException("Direct order requires headingDegrees and orderedSpeedMps.");
                    updated = current.IssuePlanetaryDirectOrder(summary.Id, localBodyId, entityId, world,
                        headingDegrees.Value, orderedSpeedMps.Value, targetDepthMetres, targetAltitudeKm);
                    break;

                case "route":
                    if (waypoints is null || waypoints.Count == 0)
                        throw new ArgumentException("Route order requires at least one waypoint.");
                    (updated, routePlan) = current.IssuePlanetaryRouteOrder(summary.Id, localBodyId, entityId, world,
                        waypoints, ParseRouteMode(routeModeText), orderedSpeedMps, targetDepthMetres, targetAltitudeKm, cancellationToken);
                    break;

                case "update":
                case "updatecontrols":
                case "controls":
                    updated = current.UpdatePlanetaryEntityControls(summary.Id, localBodyId, entityId, world,
                        orderedSpeedMps, headingDegrees, targetDepthMetres, targetAltitudeKm);
                    break;

                case "stop":
                case "hold":
                case "loiter":
                case "cancel":
                    updated = current.StopPlanetaryEntity(summary.Id, localBodyId, entityId, world, operation);
                    break;

                default:
                    throw new ArgumentException($"Unsupported planetary order operation '{operation}'.");
            }

            AdvanceRevisionLocked();
            dirty = true;
            return BuildPlanetaryEntitiesResponse(current, instanceId, revision, summary.Id, localBodyId, world,
                updated.Id, evaluation: null, routePlan: routePlan);
        }
    }

    public ScopedPlanetaryEntitiesResponse RepositionPlanetaryEntity(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string entityId,
        double latitudeDegrees,
        double longitudeDegrees,
        double headingDegrees,
        double? depthMetres,
        double? altitudeKm = null)
    {
        if (string.IsNullOrWhiteSpace(entityId))
            throw new ArgumentException("entityId is required.");
        var location = ParseGeodeticDegrees(latitudeDegrees, longitudeDegrees, altitudeKm ?? 0);
        var headingRad = double.DegreesToRadians(headingDegrees % 360.0);

        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before repositioning planetary entities.");
            var current = RequireCampaignLocked();
            var id = ParseSystemId(systemIdText);
            var summary = current.ResolveSummary(id, sectorHint);
            var knowledge = current.GetKnowledge(observer.ObserverId);
            var level = knowledge.SystemLevel(summary.Id);
            RequireBodyGeographyReadable(observer, summary.Id, localBodyId, level, knowledge);

            var world = current.InspectBodyGeography(summary, localBodyId, surveyPacks);
            var updated = current.RepositionPlanetaryEntity(summary.Id, localBodyId, entityId, world,
                location, headingRad, depthMetres, altitudeKm);
            var evaluation = current.ValidatePlanetaryPlacement(summary.Id, localBodyId, world, updated.Kind, location, headingRad,
                updated.DepthMetres, excludeEntityId: updated.Id, updated.MobilityProfile, altitudeKm);
            AdvanceRevisionLocked();
            dirty = true;
            return BuildPlanetaryEntitiesResponse(current, instanceId, revision, summary.Id, localBodyId, world,
                updated.Id, evaluation);
        }
    }

    public ScopedPlanetaryEntitiesResponse RemovePlanetaryEntity(
        SessionVersion expected,
        UniverseObserver observer,
        string systemIdText,
        string localBodyId,
        SectorAddress? sectorHint,
        string entityId)
    {
        if (string.IsNullOrWhiteSpace(entityId))
            throw new ArgumentException("entityId is required.");

        lock (gate)
        {
            RequireCurrentLocked(expected);
            if (running)
                throw new InvalidOperationException("Stop time processing before removing planetary entities.");
            var current = RequireCampaignLocked();
            var id = ParseSystemId(systemIdText);
            var summary = current.ResolveSummary(id, sectorHint);
            var knowledge = current.GetKnowledge(observer.ObserverId);
            var level = knowledge.SystemLevel(summary.Id);
            RequireBodyGeographyReadable(observer, summary.Id, localBodyId, level, knowledge);

            if (!current.RemovePlanetaryEntity(summary.Id, localBodyId, entityId))
                throw new KeyNotFoundException("Placed planetary entity was not found on this body.");
            var world = current.InspectBodyGeography(summary, localBodyId, surveyPacks);
            AdvanceRevisionLocked();
            dirty = true;
            return BuildPlanetaryEntitiesResponse(current, instanceId, revision, summary.Id, localBodyId, world);
        }
    }

    private static PlanetaryRouteMode ParseRouteMode(string? text) =>
        string.Equals(text?.Trim(), "manual", StringComparison.OrdinalIgnoreCase)
            ? PlanetaryRouteMode.Manual
            : PlanetaryRouteMode.Auto;

    private static void RequireBodyGeographyReadable(
        UniverseObserver observer,
        SystemId systemId,
        string localBodyId,
        SystemKnowledgeLevel level,
        CivilizationKnowledgeState knowledge)
    {
        if (string.IsNullOrWhiteSpace(localBodyId))
            throw new ArgumentException("bodyId is required.");
        var scopedBody = new ScopedBodyId(systemId, localBodyId);
        if (observer.Mode == UniverseViewMode.Civilization
            && level < SystemKnowledgeLevel.Surveyed
            && !knowledge.IsBodySurveyed(scopedBody))
        {
            throw new KeyNotFoundException("Planetary surface is not visible to this observer.");
        }
    }

    private static GeodeticPosition ParseGeodeticDegrees(double latitudeDegrees, double longitudeDegrees, double heightKm = 0)
    {
        if (!double.IsFinite(latitudeDegrees) || latitudeDegrees is < -90 or > 90
            || !double.IsFinite(longitudeDegrees) || !double.IsFinite(heightKm))
            throw new ArgumentException("Provide finite latitude [-90, 90], longitude, and height.");
        return PlanetaryCoordinates.Normalize(new(
            double.DegreesToRadians(latitudeDegrees),
            double.DegreesToRadians(longitudeDegrees % 360.0),
            heightKm));
    }

    private static ScopedPlanetaryEntitiesResponse BuildPlanetaryEntitiesResponse(
        SeededCampaign current,
        string currentInstance,
        long currentRevision,
        SystemId systemId,
        string localBodyId,
        PlanetaryGeography.PlanetaryWorld world,
        string? editedEntityId = null,
        PlanetaryPlacementEvaluation? evaluation = null,
        PlanetaryRoutePlan? routePlan = null)
    {
        var shape = world.Shape;
        var hasSolid = shape is { Kind: ReferenceSurfaceKind.SolidSurface }
            && shape.SupportsGeodeticCoordinates()
            && world.Describe().HasTerrain;
        var hasAtmo = shape is { Kind: ReferenceSurfaceKind.AtmosphericPressureLevel }
            && shape.SupportsGeodeticCoordinates();
        var supportsPlacement = hasSolid || hasAtmo;
        var records = current.GetPlanetaryEntities(systemId, localBodyId);
        var atTicks = current.AtTicks;

        var views = ImmutableArray.CreateBuilder<ScopedPlanetaryEntityView>(records.Length);
        for (var i = 0; i < records.Length; i++)
        {
            var rec = records[i];
            var sampled = PlanetaryOperationsEngine.SampleEntity(rec, world, atTicks, includeMobilitySnapshot: records.Length <= 64);
            var (overlaps2d, overlaps3d) = current.FindPlanetaryOverlaps(systemId, localBodyId, shape, sampled.SpatialRegion, excludeEntityId: rec.Id);
            views.Add(new(
                Id: rec.Id,
                Kind: PlanetaryEntityArchetypes.KeyOf(rec.Kind),
                Label: rec.Label,
                LatitudeDegrees: double.RadiansToDegrees(sampled.Location.LatitudeRadians),
                LongitudeDegrees: double.RadiansToDegrees(sampled.Location.LongitudeRadians),
                HeightKm: sampled.Location.HeightKm,
                HeadingDegrees: double.RadiansToDegrees(sampled.HeadingRadians),
                DepthMetres: sampled.DepthMetres,
                Dimensions: rec.Dimensions,
                SpatialRegion: sampled.SpatialRegion,
                Overlapping2dEntityIds: overlaps2d,
                Overlapping3dEntityIds: overlaps3d,
                PlacedAtTicks: rec.PlacedAtTicks,
                OwnerId: rec.EffectiveOwnerId,
                ParentOrganizationId: rec.ParentOrganizationId,
                Quantity: rec.EffectiveQuantity,
                CurrentSpeedMps: sampled.CurrentSpeedMps,
                OrderedSpeedMps: sampled.OrderedSpeedMps,
                OrderedHeadingDegrees: rec.OrderedHeadingRadians is { } oh ? double.RadiansToDegrees(oh) : null,
                TargetDepthMetres: rec.TargetDepthMetres,
                TargetAltitudeKm: rec.TargetAltitudeKm,
                AglMetres: sampled.AglMetres,
                OperationalState: sampled.OperationalState.ToString(),
                StatusReason: sampled.StatusReason,
                MobilityProfile: rec.EffectiveMobility,
                ActiveRoute: rec.ActiveRoute,
                DirectOrder: rec.DirectOrder,
                VerticalTransition: rec.VerticalTransition,
                Notifications: rec.EffectiveNotifications,
                MobilitySnapshot: sampled.MobilitySnapshot));
        }

        return new(
            currentInstance,
            currentRevision,
            systemId.Value,
            localBodyId,
            supportsPlacement,
            views.ToImmutable(),
            PlanetaryEntityArchetypes.MvpArchetypes,
            editedEntityId,
            evaluation,
            atTicks,
            routePlan,
            DeveloperMobilityPresets);
    }
}
