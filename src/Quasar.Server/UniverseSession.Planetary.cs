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
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long PlacedAtTicks);

public sealed record ScopedPlanetaryEntitiesResponse(
    string InstanceId,
    long Revision,
    string SystemId,
    string BodyId,
    bool SupportsPlacement,
    ImmutableArray<ScopedPlanetaryEntityView> Entities,
    ImmutableArray<PlanetaryEntityArchetype> Archetypes,
    string? EditedEntityId = null,
    PlanetaryPlacementEvaluation? Evaluation = null);

public sealed partial class UniverseSession
{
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
        string? excludeEntityId = null)
    {
        var (current, _, summary, level, knowledge) = ResolveVisibleSystem(observer, systemIdText, sectorHint);
        RequireBodyGeographyReadable(observer, summary.Id, localBodyId, level, knowledge);
        if (!PlanetaryEntityArchetypes.TryParseKey(kindKey, out var kind))
            throw new ArgumentException($"Unsupported planetary entity kind '{kindKey}'.");
        var location = ParseGeodeticDegrees(latitudeDegrees, longitudeDegrees);
        var world = current.InspectBodyGeography(summary, localBodyId, surveyPacks);
        return current.ValidatePlanetaryPlacement(summary.Id, localBodyId, world, kind, location,
            double.DegreesToRadians(headingDegrees % 360.0), depthMetres, excludeEntityId);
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
        string? label)
    {
        if (!PlanetaryEntityArchetypes.TryParseKey(kindKey, out var kind))
            throw new ArgumentException($"Unsupported planetary entity kind '{kindKey}'.");
        var location = ParseGeodeticDegrees(latitudeDegrees, longitudeDegrees);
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
            var evaluation = current.ValidatePlanetaryPlacement(summary.Id, localBodyId, world, kind, location, headingRad, depthMetres);
            if (!evaluation.IsValid)
                throw new ArgumentException(evaluation.Reason);

            var placed = current.PlacePlanetaryEntity(summary.Id, localBodyId, world, kind, location, headingRad, depthMetres, label);
            AdvanceRevisionLocked();
            dirty = true;
            return BuildPlanetaryEntitiesResponse(current, instanceId, revision, summary.Id, localBodyId, world,
                placed.Id, evaluation);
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
        double? depthMetres)
    {
        if (string.IsNullOrWhiteSpace(entityId))
            throw new ArgumentException("entityId is required.");
        var location = ParseGeodeticDegrees(latitudeDegrees, longitudeDegrees);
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
            var updated = current.RepositionPlanetaryEntity(summary.Id, localBodyId, entityId, world, location, headingRad, depthMetres);
            var evaluation = current.ValidatePlanetaryPlacement(summary.Id, localBodyId, world, updated.Kind, location, headingRad,
                updated.DepthMetres, excludeEntityId: updated.Id);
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

    private static GeodeticPosition ParseGeodeticDegrees(double latitudeDegrees, double longitudeDegrees)
    {
        if (!double.IsFinite(latitudeDegrees) || latitudeDegrees is < -90 or > 90 || !double.IsFinite(longitudeDegrees))
            throw new ArgumentException("Provide finite latitude [-90, 90] and longitude.");
        return PlanetaryCoordinates.Normalize(new(
            double.DegreesToRadians(latitudeDegrees),
            double.DegreesToRadians(longitudeDegrees % 360.0),
            0));
    }

    private static ScopedPlanetaryEntitiesResponse BuildPlanetaryEntitiesResponse(
        SeededCampaign current,
        string currentInstance,
        long currentRevision,
        SystemId systemId,
        string localBodyId,
        PlanetaryGeography.PlanetaryWorld world,
        string? editedEntityId = null,
        PlanetaryPlacementEvaluation? evaluation = null)
    {
        var shape = world.Shape;
        var supportsPlacement = shape is { Kind: ReferenceSurfaceKind.SolidSurface }
            && shape.SupportsGeodeticCoordinates()
            && world.Describe().HasTerrain;
        var records = current.GetPlanetaryEntities(systemId, localBodyId);
        var spatialEntries = current.BuildSpatialEntries(systemId, localBodyId, shape);
        var radiusKm = shape is not null ? Math.Sqrt(shape.EquatorialRadiusKm * shape.PolarRadiusKm) : 6_371.0;

        var views = ImmutableArray.CreateBuilder<ScopedPlanetaryEntityView>(records.Length);
        for (var i = 0; i < records.Length; i++)
        {
            var rec = records[i];
            var region = i < spatialEntries.Length
                ? spatialEntries[i].Region
                : PlanetarySpatialIndex.RegionForEntity(
                    shape ?? new(6371, 6371, ReferenceSurfaceKind.SolidSurface),
                    rec.Kind, rec.Location, rec.HeadingRadians, rec.Dimensions, rec.DepthMetres);
            var (overlaps2d, overlaps3d) = PlanetarySpatialIndex.FindOverlaps(spatialEntries, radiusKm, region, excludeEntityId: rec.Id);
            views.Add(new(
                rec.Id,
                PlanetaryEntityArchetypes.KeyOf(rec.Kind),
                rec.Label,
                double.RadiansToDegrees(rec.Location.LatitudeRadians),
                double.RadiansToDegrees(rec.Location.LongitudeRadians),
                rec.Location.HeightKm,
                double.RadiansToDegrees(rec.HeadingRadians),
                rec.DepthMetres,
                rec.Dimensions,
                region,
                overlaps2d,
                overlaps3d,
                rec.PlacedAtTicks));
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
            evaluation);
    }
}
