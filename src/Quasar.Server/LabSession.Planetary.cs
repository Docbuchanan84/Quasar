using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record PlanetaryCommand(string InstanceId, long Revision, string ClientId, string Operation,
    string? Kind = null, string? EntityId = null, double? LatitudeDegrees = null, double? LongitudeDegrees = null,
    double? HeightKm = null, double? HeadingDegrees = null, double? SpeedKmPerSecond = null, bool TerrainRelative = false,
    double? DepthMetres = null);

public sealed record PlanetaryValidateRequest(string Kind, double LatitudeDegrees, double LongitudeDegrees,
    double? HeadingDegrees = null, double? DepthMetres = null, string? ExcludeEntityId = null);

public sealed record PlanetaryWorkspaceSnapshot(string InstanceId, long Revision, bool Running, string StopReason,
    int DurationSeconds, string Mode, bool RealTime, LabEvent? Interrupt, LabEvent? FlightNotice, string BodyId,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long ElapsedTicks, PlanetaryFixtureView[] Entities,
    string? EditedEntityId = null);

public sealed record PlanetaryLegView(double DestinationLatitudeDegrees, double DestinationLongitudeDegrees,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long ArrivalTicks, double ReferenceSpeedKmPerSecond);

public sealed record PlanetaryFixtureView(string Id, string Kind, double LatitudeDegrees, double LongitudeDegrees,
    double HeightKm, double HeadingDegrees, PlanetaryDimensions Dimensions, double SpeedKmPerSecond,
    PlanetaryLegView? Movement, CelestialState BodyFixedState, bool TerrainRelative, double DepthMetres = 0,
    PlanetarySpatialRegion? SpatialRegion = null, ImmutableArray<string> Overlapping2dEntityIds = default,
    ImmutableArray<string> Overlapping3dEntityIds = default)
{
    internal static PlanetaryFixtureView From(PlanetaryEntitySample sample,
        ImmutableArray<string> overlaps2d = default, ImmutableArray<string> overlaps3d = default)
    {
        var velocity = sample.BodyFixedState.VelocityKmPerSecond;
        var speed = double.Hypot(double.Hypot(velocity.X, velocity.Y), velocity.Z);
        var movement = sample.ActiveOrder is { } order && sample.ArrivalTicks is { } arrival
            ? new PlanetaryLegView(double.RadiansToDegrees(order.Destination.LatitudeRadians),
                double.RadiansToDegrees(order.Destination.LongitudeRadians), arrival, order.ReferenceSpeedKmPerSecond)
            : null;
        var kind = PlanetaryEntityArchetypes.KeyOf(sample.Kind);
        return new(sample.Id, kind, double.RadiansToDegrees(sample.Location.LatitudeRadians),
            double.RadiansToDegrees(sample.Location.LongitudeRadians), sample.Location.HeightKm,
            double.RadiansToDegrees(sample.HeadingRadians), sample.Dimensions, speed, movement, sample.BodyFixedState,
            sample.TerrainRelative, sample.DepthMetres, sample.SpatialRegion,
            overlaps2d.IsDefault ? [] : overlaps2d,
            overlaps3d.IsDefault ? [] : overlaps3d);
    }
}

public sealed record PlanetaryEntityStateView(string InstanceId, long Revision, string BodyId,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long AtTicks,
    PlanetaryFixtureView Entity, CelestialState InertialState);

public sealed partial class LabSession
{
    public PlanetaryWorkspaceSnapshot PlanetaryWorkspace(string bodyId)
    {
        lock (gate) return ReadPlanetaryWorkspace(RequireWorld(), bodyId);
    }

    public PlanetaryEntityStateView PlanetaryEntityAt(string bodyId, string entityId, long atTicks)
    {
        lock (gate)
        {
            var result = RequireWorld().PlanetaryEntityStateAt(bodyId, entityId, atTicks);
            return new(instanceId, revision, bodyId, atTicks, PlanetaryFixtureView.From(result.Entity), result.InertialState);
        }
    }

    public PlanetaryPlacementEvaluation ValidatePlanetaryPlacement(string bodyId, PlanetaryValidateRequest request)
    {
        var kind = ParseFixtureKind(request.Kind);
        if (!double.IsFinite(request.LatitudeDegrees) || request.LatitudeDegrees is < -90 or > 90
            || !double.IsFinite(request.LongitudeDegrees))
            throw new ArgumentException("Provide finite latitude [-90, 90] and longitude.");
        var loc = new GeodeticPosition(double.DegreesToRadians(request.LatitudeDegrees),
            double.DegreesToRadians(request.LongitudeDegrees % 360), 0);
        var headingRad = double.DegreesToRadians((request.HeadingDegrees ?? 0) % 360);
        lock (gate)
            return RequireWorld().ValidatePlanetaryPlacement(bodyId, kind, loc, headingRad, request.DepthMetres, request.ExcludeEntityId);
    }

    public PlanetaryWorkspaceSnapshot ExecutePlanetary(string bodyId, PlanetaryCommand command) =>
        ApplyPlanetaryCommand(bodyId, command, null);

    internal async Task<PlanetaryWorkspaceSnapshot> ExecutePlanetaryAsync(string bodyId, PlanetaryCommand command,
        PlanetaryGeographyWork work, CancellationToken cancellationToken)
    {
        if (command.Operation == "remove")
            return ExecutePlanetary(bodyId, command);

        var isMvpKind = command.Operation == "place" && IsMvpArchetypeKey(command.Kind);
        if (!command.TerrainRelative && !isMvpKind)
        {
            if (command.Operation == "reposition" && !string.IsNullOrWhiteSpace(command.EntityId))
            {
                lock (gate)
                {
                    var lab = RequireEditablePlanetarySession(command);
                    var existingKind = lab.PlanetaryEntityStateAt(bodyId, command.EntityId, lab.ElapsedTicks).Entity.Kind;
                    isMvpKind = IsMvpArchetype(existingKind);
                }
            }
            if (!isMvpKind)
                return ExecutePlanetary(bodyId, command);
        }

        var target = CommandPoint(command);
        PlanetaryGeography.PlanetaryWorld world;
        PlanetaryEntitySample? entity = null;
        long now;
        PlanetaryEntitySample[] existingSamples;
        lock (gate)
        {
            var lab = RequireEditablePlanetarySession(command);
            world = lab.Geography.Resolve(bodyId);
            now = lab.ElapsedTicks;
            existingSamples = lab.PlanetaryEntitiesAt(bodyId, now);
            if (command.Operation is "reposition" or "move")
                entity = lab.PlanetaryEntityStateAt(bodyId, command.EntityId
                    ?? throw new ArgumentException("Choose the fixture to edit."), now).Entity;
        }
        var targetKind = entity?.Kind ?? ParseFixtureKind(command.Kind);
        var prepared = await work.Run(() =>
        {
            if (IsMvpArchetype(targetKind) && command.Operation is "place" or "reposition")
            {
                var spatial = existingSamples.Where(e => e.SpatialRegion is not null)
                    .Select(e => new PlanetarySpatialEntry(e.Id, e.Kind, e.SpatialRegion!));
                var eval = PlanetaryPlacementValidator.Evaluate(world, targetKind, target,
                    double.DegreesToRadians((command.HeadingDegrees ?? 0) % 360), command.DepthMetres,
                    spatial, command.Operation == "reposition" ? command.EntityId : null);
                if (!eval.IsValid)
                    throw new ArgumentException(eval.Reason);
                return new TerrainPreparation(eval.ResolvedLocation, default, eval.DepthMetres, true);
            }
            return command.Operation switch
            {
                "place" or "reposition" => new TerrainPreparation(SystemLab.ResolveTerrainPlacement(world,
                    targetKind, target with
                    {
                        HeightKm = command.HeightKm ?? throw new ArgumentException("Provide the surface-relative height."),
                    }), default, 0, false),
                "move" when entity is not null && command.SpeedKmPerSecond is { } speed =>
                    new TerrainPreparation(null, SystemLab.ResolveTerrainMovement(world, entity, target, speed, now, cancellationToken), 0, false),
                _ => throw new ArgumentException("Choose a fixture operation and supply its required fields."),
            };
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return ApplyPlanetaryCommand(bodyId, command, prepared);
    }

    private PlanetaryWorkspaceSnapshot ApplyPlanetaryCommand(string bodyId, PlanetaryCommand command, TerrainPreparation? terrain)
    {
        lock (gate)
        {
            var lab = RequireEditablePlanetarySession(command);
            if (command.Operation == "remove" && !string.IsNullOrWhiteSpace(command.EntityId))
            {
                if (!lab.RemovePlanetaryEntity(bodyId, command.EntityId))
                    throw new KeyNotFoundException("This fixture is not on the selected body.");
                MarkWorldChanged(significant: true);
                AdvanceCommandRevision();
                return ReadPlanetaryWorkspace(lab, bodyId);
            }
            var point = CommandPoint(command);
            var terrainRelative = command.TerrainRelative || (terrain?.IsMvpDomainValidated ?? false);
            if (terrainRelative != (terrain is not null))
                throw new InvalidOperationException("Terrain-aware commands must prepare against the active geography.");
            string editedId;
            switch (command.Operation)
            {
                case "place" when command.EntityId is null && command.SpeedKmPerSecond is null:
                    var kind = ParseFixtureKind(command.Kind);
                    editedId = lab.PlacePlanetaryEntity(bodyId, kind, Location(), Heading(), terrainRelative, terrain?.DepthMetres ?? 0);
                    break;
                case "reposition" when !string.IsNullOrWhiteSpace(command.EntityId) && command.Kind is null
                    && command.SpeedKmPerSecond is null:
                    editedId = command.EntityId;
                    lab.RepositionPlanetaryEntity(bodyId, editedId, Location(), Heading(), terrainRelative, terrain?.DepthMetres ?? 0);
                    break;
                case "move" when !string.IsNullOrWhiteSpace(command.EntityId) && command.Kind is null
                    && command.HeightKm is null && command.HeadingDegrees is null && command.SpeedKmPerSecond is { } speed:
                    editedId = command.EntityId;
                    if (!command.TerrainRelative && lab.PlanetaryEntityStateAt(bodyId, editedId, lab.ElapsedTicks).Entity.TerrainRelative)
                        throw new InvalidOperationException("A terrain-relative fixture requires a terrain-aware movement order.");
                    lab.OrderPlanetaryMovement(bodyId, editedId, point.LatitudeRadians, point.LongitudeRadians, speed, terrain?.ProfileKm ?? default);
                    break;
                default:
                    throw new ArgumentException("Choose a fixture operation and supply its required fields.");
            }

            MarkWorldChanged(significant: true);
            AdvanceCommandRevision();
            return ReadPlanetaryWorkspace(lab, bodyId, editedId);

            GeodeticPosition Location() => terrain?.Location ?? point with
            {
                HeightKm = command.HeightKm ?? throw new ArgumentException("Provide an ellipsoid height."),
            };
            double Heading() => double.DegreesToRadians((command.HeadingDegrees ?? 0) % 360);
        }
    }

    private SystemLab RequireEditablePlanetarySession(PlanetaryCommand command)
    {
        RequireCurrent(new(command.InstanceId, command.Revision));
        RequireBrowserIdentity(command.ClientId);
        if (running) throw new InvalidOperationException("Stop time processing before editing planetary fixtures.");
        return RequireWorld();
    }

    private static GeodeticPosition CommandPoint(PlanetaryCommand command)
    {
        if (command.LatitudeDegrees is not { } latitude || command.LongitudeDegrees is not { } longitude
            || !double.IsFinite(latitude) || latitude is < -90 or > 90 || !double.IsFinite(longitude))
            throw new ArgumentException("Provide finite latitude and longitude. Latitude must be between -90° and 90°.");
        return new(double.DegreesToRadians(latitude), double.DegreesToRadians(longitude % 360), 0);
    }

    private static PlanetaryEntityKind ParseFixtureKind(string? kind) =>
        PlanetaryEntityArchetypes.TryParseKey(kind, out var parsed)
            ? parsed
            : throw new ArgumentException("Choose a supported fixture type.");

    private static bool IsMvpArchetypeKey(string? kind) =>
        PlanetaryEntityArchetypes.TryParseKey(kind, out var parsed) && IsMvpArchetype(parsed);

    private static bool IsMvpArchetype(PlanetaryEntityKind kind) => kind is
        PlanetaryEntityKind.TankCompany or PlanetaryEntityKind.NavalShip or PlanetaryEntityKind.Submarine
        or PlanetaryEntityKind.SurfaceFacility or PlanetaryEntityKind.SubterraneanFacility;

    private sealed record TerrainPreparation(GeodeticPosition? Location, ImmutableArray<double> ProfileKm,
        double DepthMetres = 0, bool IsMvpDomainValidated = false);

    private PlanetaryWorkspaceSnapshot ReadPlanetaryWorkspace(SystemLab lab, string bodyId, string? editedEntityId = null)
    {
        var samples = lab.PlanetaryEntitiesAt(bodyId, lab.ElapsedTicks);
        var entries = samples.Where(s => s.SpatialRegion is not null)
            .Select(s => new PlanetarySpatialEntry(s.Id, s.Kind, s.SpatialRegion!)).ToArray();
        var radiusKm = lab.Geography.Resolve(bodyId).Shape is { } shape
            ? Math.Sqrt(shape.EquatorialRadiusKm * shape.PolarRadiusKm)
            : 6_371.0;
        var views = samples.Select(sample =>
        {
            if (sample.SpatialRegion is null)
                return PlanetaryFixtureView.From(sample);
            var (o2d, o3d) = PlanetarySpatialIndex.FindOverlaps(entries, radiusKm, sample.SpatialRegion, sample.Id);
            return PlanetaryFixtureView.From(sample, o2d, o3d);
        }).ToArray();
        return new(instanceId, revision, running, stopReason, durationSeconds, mode, realTime, interrupt, flightNotice, bodyId,
            lab.ElapsedTicks, views, editedEntityId);
    }
}
