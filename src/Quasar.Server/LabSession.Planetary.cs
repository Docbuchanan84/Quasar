using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record PlanetaryCommand(string InstanceId, long Revision, string ClientId, string Operation,
    string? Kind = null, string? EntityId = null, double? LatitudeDegrees = null, double? LongitudeDegrees = null,
    double? HeightKm = null, double? HeadingDegrees = null, double? SpeedKmPerSecond = null, bool TerrainRelative = false);

public sealed record PlanetaryWorkspaceSnapshot(string InstanceId, long Revision, bool Running, string StopReason,
    int DurationSeconds, string Mode, bool RealTime, LabEvent? Interrupt, LabEvent? FlightNotice, string BodyId,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long ElapsedTicks, PlanetaryFixtureView[] Entities,
    string? EditedEntityId = null);

public sealed record PlanetaryLegView(double DestinationLatitudeDegrees, double DestinationLongitudeDegrees,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long ArrivalTicks, double ReferenceSpeedKmPerSecond);

public sealed record PlanetaryFixtureView(string Id, string Kind, double LatitudeDegrees, double LongitudeDegrees,
    double HeightKm, double HeadingDegrees, PlanetaryDimensions Dimensions, double SpeedKmPerSecond,
    PlanetaryLegView? Movement, CelestialState BodyFixedState, bool TerrainRelative)
{
    internal static PlanetaryFixtureView From(PlanetaryEntitySample sample)
    {
        var velocity = sample.BodyFixedState.VelocityKmPerSecond;
        var speed = double.Hypot(double.Hypot(velocity.X, velocity.Y), velocity.Z);
        var movement = sample.ActiveOrder is { } order && sample.ArrivalTicks is { } arrival
            ? new PlanetaryLegView(double.RadiansToDegrees(order.Destination.LatitudeRadians),
                double.RadiansToDegrees(order.Destination.LongitudeRadians), arrival, order.ReferenceSpeedKmPerSecond)
            : null;
        var kind = sample.Kind switch
        {
            PlanetaryEntityKind.Installation => "installation",
            PlanetaryEntityKind.GroundVehicle => "groundVehicle",
            PlanetaryEntityKind.AtmosphericVehicle => "atmosphericVehicle",
            _ => throw new ArgumentOutOfRangeException(nameof(sample))
        };
        return new(sample.Id, kind, double.RadiansToDegrees(sample.Location.LatitudeRadians),
            double.RadiansToDegrees(sample.Location.LongitudeRadians), sample.Location.HeightKm,
            double.RadiansToDegrees(sample.HeadingRadians), sample.Dimensions, speed, movement, sample.BodyFixedState, sample.TerrainRelative);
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

    public PlanetaryWorkspaceSnapshot ExecutePlanetary(string bodyId, PlanetaryCommand command) =>
        ApplyPlanetaryCommand(bodyId, command, null);

    internal async Task<PlanetaryWorkspaceSnapshot> ExecutePlanetaryAsync(string bodyId, PlanetaryCommand command,
        PlanetaryGeographyWork work, CancellationToken cancellationToken)
    {
        if (!command.TerrainRelative) return ExecutePlanetary(bodyId, command);

        var target = CommandPoint(command);
        PlanetaryGeography.PlanetaryWorld world;
        PlanetaryEntitySample? entity = null;
        long now;
        lock (gate)
        {
            var lab = RequireEditablePlanetarySession(command);
            world = lab.Geography.Resolve(bodyId);
            now = lab.ElapsedTicks;
            if (command.Operation is "reposition" or "move")
                entity = lab.PlanetaryEntityStateAt(bodyId, command.EntityId
                    ?? throw new ArgumentException("Choose the fixture to edit."), now).Entity;
        }
        var prepared = await work.Run(() => command.Operation switch
        {
            "place" or "reposition" => new TerrainPreparation(SystemLab.ResolveTerrainPlacement(world,
                entity?.Kind ?? ParseFixtureKind(command.Kind), target with
                {
                    HeightKm = command.HeightKm ?? throw new ArgumentException("Provide the surface-relative height."),
                }), default),
            "move" when entity is not null && command.SpeedKmPerSecond is { } speed =>
                new TerrainPreparation(null, SystemLab.ResolveTerrainMovement(world, entity, target, speed, now, cancellationToken)),
            _ => throw new ArgumentException("Choose a fixture operation and supply its required fields."),
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return ApplyPlanetaryCommand(bodyId, command, prepared);
    }

    private PlanetaryWorkspaceSnapshot ApplyPlanetaryCommand(string bodyId, PlanetaryCommand command, TerrainPreparation? terrain)
    {
        lock (gate)
        {
            var lab = RequireEditablePlanetarySession(command);
            var point = CommandPoint(command);
            if (command.TerrainRelative != (terrain is not null))
                throw new InvalidOperationException("Terrain-aware commands must prepare against the active geography.");
            string editedId;
            switch (command.Operation)
            {
                case "place" when command.EntityId is null && command.SpeedKmPerSecond is null:
                    var kind = ParseFixtureKind(command.Kind);
                    editedId = lab.PlacePlanetaryEntity(bodyId, kind, Location(), Heading(), command.TerrainRelative);
                    break;
                case "reposition" when !string.IsNullOrWhiteSpace(command.EntityId) && command.Kind is null
                    && command.SpeedKmPerSecond is null:
                    editedId = command.EntityId;
                    lab.RepositionPlanetaryEntity(bodyId, editedId, Location(), Heading(), command.TerrainRelative);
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

    private static PlanetaryEntityKind ParseFixtureKind(string? kind) => kind switch
    {
        "installation" => PlanetaryEntityKind.Installation,
        "groundVehicle" => PlanetaryEntityKind.GroundVehicle,
        "atmosphericVehicle" => PlanetaryEntityKind.AtmosphericVehicle,
        _ => throw new ArgumentException("Choose a supported fixture type."),
    };

    private sealed record TerrainPreparation(GeodeticPosition? Location, ImmutableArray<double> ProfileKm);

    private PlanetaryWorkspaceSnapshot ReadPlanetaryWorkspace(SystemLab lab, string bodyId, string? editedEntityId = null) =>
        new(instanceId, revision, running, stopReason, durationSeconds, mode, realTime, interrupt, flightNotice, bodyId,
            lab.ElapsedTicks, [.. lab.PlanetaryEntitiesAt(bodyId, lab.ElapsedTicks).Select(PlanetaryFixtureView.From)],
            editedEntityId);
}
