using System.Text.Json.Serialization;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record PlanetaryCommand(string InstanceId, long Revision, string ClientId, string Operation,
    string? Kind = null, string? EntityId = null, double? LatitudeDegrees = null, double? LongitudeDegrees = null,
    double? HeightKm = null, double? HeadingDegrees = null, double? SpeedKmPerSecond = null);

public sealed record PlanetaryWorkspaceSnapshot(string InstanceId, long Revision, bool Running, string StopReason,
    int DurationSeconds, string Mode, bool RealTime, LabEvent? Interrupt, LabEvent? FlightNotice, string BodyId,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long ElapsedTicks, PlanetaryFixtureView[] Entities,
    string? EditedEntityId = null);

public sealed record PlanetaryLegView(double DestinationLatitudeDegrees, double DestinationLongitudeDegrees,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long ArrivalTicks, double ReferenceSpeedKmPerSecond);

public sealed record PlanetaryFixtureView(string Id, string Kind, double LatitudeDegrees, double LongitudeDegrees,
    double HeightKm, double HeadingDegrees, PlanetaryDimensions Dimensions, double SpeedKmPerSecond,
    PlanetaryLegView? Movement, CelestialState BodyFixedState)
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
            double.RadiansToDegrees(sample.HeadingRadians), sample.Dimensions, speed, movement, sample.BodyFixedState);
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

    public PlanetaryWorkspaceSnapshot ExecutePlanetary(string bodyId, PlanetaryCommand command)
    {
        lock (gate)
        {
            RequireCurrent(new(command.InstanceId, command.Revision));
            RequireBrowserIdentity(command.ClientId);
            var lab = RequireWorld();
            if (running) throw new InvalidOperationException("Stop time processing before editing planetary fixtures.");
            if (command.LatitudeDegrees is not { } latitude || command.LongitudeDegrees is not { } longitude
                || !double.IsFinite(latitude) || latitude is < -90 or > 90 || !double.IsFinite(longitude))
                throw new ArgumentException("Provide finite latitude and longitude. Latitude must be between -90° and 90°.");

            var latitudeRadians = double.DegreesToRadians(latitude);
            var longitudeRadians = double.DegreesToRadians(longitude % 360);
            string editedId;
            switch (command.Operation)
            {
                case "place" when command.EntityId is null && command.SpeedKmPerSecond is null:
                    var kind = command.Kind switch
                    {
                        "installation" => PlanetaryEntityKind.Installation,
                        "groundVehicle" => PlanetaryEntityKind.GroundVehicle,
                        "atmosphericVehicle" => PlanetaryEntityKind.AtmosphericVehicle,
                        _ => throw new ArgumentException("Choose a supported fixture type.")
                    };
                    editedId = lab.PlacePlanetaryEntity(bodyId, kind, Location(), Heading());
                    break;
                case "reposition" when !string.IsNullOrWhiteSpace(command.EntityId) && command.Kind is null
                    && command.SpeedKmPerSecond is null:
                    editedId = command.EntityId;
                    lab.RepositionPlanetaryEntity(bodyId, editedId, Location(), Heading());
                    break;
                case "move" when !string.IsNullOrWhiteSpace(command.EntityId) && command.Kind is null
                    && command.HeightKm is null && command.HeadingDegrees is null && command.SpeedKmPerSecond is { } speed:
                    editedId = command.EntityId;
                    lab.OrderPlanetaryMovement(bodyId, editedId, latitudeRadians, longitudeRadians, speed);
                    break;
                default:
                    throw new ArgumentException("Choose a fixture operation and supply its required fields.");
            }

            MarkWorldChanged(significant: true);
            AdvanceCommandRevision();
            return ReadPlanetaryWorkspace(lab, bodyId, editedId);

            GeodeticPosition Location() => new(latitudeRadians, longitudeRadians,
                command.HeightKm ?? throw new ArgumentException("Provide an ellipsoid height."));
            double Heading() => double.DegreesToRadians((command.HeadingDegrees ?? 0) % 360);
        }
    }

    private PlanetaryWorkspaceSnapshot ReadPlanetaryWorkspace(SystemLab lab, string bodyId, string? editedEntityId = null) =>
        new(instanceId, revision, running, stopReason, durationSeconds, mode, realTime, interrupt, flightNotice, bodyId,
            lab.ElapsedTicks, [.. lab.PlanetaryEntitiesAt(bodyId, lab.ElapsedTicks).Select(PlanetaryFixtureView.From)],
            editedEntityId);
}
