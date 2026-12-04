using Quasar.Server;

namespace Quasar.Simulation.Tests;

public sealed class PlanetaryFixtureTests
{
    private const string Earth = "planet-earth";
    private const string Mars = "planet-mars";
    private static readonly long Second = TimeSpan.TicksPerSecond;

    [Fact]
    public void InstallationKeepsItsBodyCoordinateAndAddsOrbitalAndSpinVelocity()
    {
        var lab = new SystemLab();
        var id = lab.PlacePlanetaryEntity(Earth, PlanetaryEntityKind.Installation, new(0, Math.PI, 0), 0.2);
        var before = lab.PlanetaryEntityStateAt(Earth, id, 0);
        Assert.Equal(-Math.PI, before.Entity.Location.LongitudeRadians);
        Assert.Equal(default, before.Entity.BodyFixedState.VelocityKmPerSecond);

        var later = lab.PlanetaryEntityStateAt(Earth, id, 30 * Second);
        Assert.Equal(before.Entity, later.Entity);
        var centre = lab.CelestialPositions.GetState(Earth, 30 * Second);
        var rotationalVelocity = Vector3d.From(later.InertialState.VelocityKmPerSecond) - Vector3d.From(centre.VelocityKmPerSecond);
        Assert.InRange(rotationalVelocity.Length, 0.465, 0.466);
        var left = lab.PlanetaryEntityStateAt(Earth, id, 29 * Second).InertialState;
        var right = lab.PlanetaryEntityStateAt(Earth, id, 31 * Second).InertialState;
        var difference = (Vector3d.From(right.PositionKm) - Vector3d.From(left.PositionKm)) / 2;
        Assert.InRange((difference - Vector3d.From(later.InertialState.VelocityKmPerSecond)).Length, 0, 1e-6);
        Assert.Equal(0, lab.ElapsedTicks);
    }

    [Theory]
    [InlineData(Earth, PlanetaryEntityKind.GroundVehicle, 0)]
    [InlineData(Mars, PlanetaryEntityKind.AtmosphericVehicle, 5)]
    public void LegAcrossAntimeridianKeepsHeightAndSurvivesCheckpoint(string body, PlanetaryEntityKind kind, double height)
    {
        var lab = new SystemLab();
        var longitude = double.DegreesToRadians(179);
        var latitude = double.DegreesToRadians(71);
        var id = lab.PlacePlanetaryEntity(body, kind, new(latitude, longitude, height), 0);
        lab.OrderPlanetaryMovement(body, id, latitude, -longitude, 0.05);
        var start = Assert.Single(lab.PlanetaryEntitiesAt(body, 0));
        Assert.NotNull(start.ActiveOrder);
        var arrival = start.ArrivalTicks!.Value;
        var time = arrival / 2;
        lab.Advance(TimeSpan.FromTicks(time));
        var midpoint = Assert.Single(lab.PlanetaryEntitiesAt(body, lab.ElapsedTicks));
        Assert.InRange(Math.Abs(midpoint.Location.LongitudeRadians), Math.PI - 1e-6, Math.PI);
        Assert.Equal(height, midpoint.Location.HeightKm);
        Assert.InRange(midpoint.HeadingRadians, 1.56, 1.58);

        var before = lab.PlanetaryEntityStateAt(body, id, time - Second).Entity.BodyFixedState;
        var after = lab.PlanetaryEntityStateAt(body, id, time + Second).Entity.BodyFixedState;
        var derivative = (Vector3d.From(after.PositionKm) - Vector3d.From(before.PositionKm)) / 2;
        Assert.InRange((derivative - Vector3d.From(midpoint.BodyFixedState.VelocityKmPerSecond)).Length, 0, 1e-8);

        var payload = SimulationStateJson.Serialize(lab.ExportState());
        var restored = SystemLab.RestoreState(SimulationStateJson.Deserialize(payload));
        Assert.Equal(midpoint, Assert.Single(restored.PlanetaryEntitiesAt(body, time)));
        Assert.Equal(lab.ShipStateAt(time), restored.ShipStateAt(time));
        Assert.Equal(lab.Snapshot().Events, restored.Snapshot().Events);
        Assert.Equal(payload, SimulationStateJson.Serialize(restored.ExportState()));
        restored.Advance(TimeSpan.FromDays(30));
        lab.Advance(TimeSpan.FromDays(15));
        lab.Advance(TimeSpan.FromDays(15));
        var final = Assert.Single(restored.PlanetaryEntitiesAt(body, restored.ElapsedTicks));
        Assert.Equal(start.ActiveOrder.Destination, final.Location);
        Assert.Null(final.ActiveOrder);
        Assert.Equal(default, final.BodyFixedState.VelocityKmPerSecond);
        Assert.Equal(final, Assert.Single(lab.PlanetaryEntitiesAt(body, lab.ElapsedTicks)));
    }

    [Fact]
    public void RejectsUnsupportedOrAmbiguousOrdersAndRepositionClearsMovement()
    {
        var lab = new SystemLab();
        Assert.Throws<ArgumentException>(() => lab.PlacePlanetaryEntity("planet-jupiter", PlanetaryEntityKind.GroundVehicle, default, 0));
        Assert.Throws<ArgumentException>(() => lab.PlacePlanetaryEntity(Earth, PlanetaryEntityKind.AtmosphericVehicle, default, 0));
        Assert.Throws<ArgumentException>(() => lab.PlacePlanetaryEntity(Earth, PlanetaryEntityKind.GroundVehicle, new(0, 0, 1), 0));
        var installation = lab.PlacePlanetaryEntity(Earth, PlanetaryEntityKind.Installation, default, 0);
        Assert.Throws<ArgumentException>(() => lab.OrderPlanetaryMovement(Earth, installation, 0, 1, 0.1));
        var id = lab.PlacePlanetaryEntity(Earth, PlanetaryEntityKind.GroundVehicle, default, 0);
        Assert.Throws<ArgumentException>(() => lab.OrderPlanetaryMovement(Earth, id, 0, Math.PI, 0.1));
        Assert.Throws<OverflowException>(() => lab.OrderPlanetaryMovement(Earth, id, 0, 1, 1e-20));
        Assert.Throws<KeyNotFoundException>(() => lab.OrderPlanetaryMovement(Mars, id, 0, 1, 0.1));
        lab.OrderPlanetaryMovement(Earth, id, 0, 0, 0.1);
        Assert.Null(lab.PlanetaryEntityStateAt(Earth, id, 0).Entity.ActiveOrder);
        lab.OrderPlanetaryMovement(Earth, id, 0, 1, 0.1);

        lab.Advance(TimeSpan.FromSeconds(5));
        lab.RepositionPlanetaryEntity(Earth, id, new(Math.PI / 2, 1, 0), -0.5);
        var repositioned = lab.PlanetaryEntityStateAt(Earth, id, lab.ElapsedTicks).Entity;
        Assert.Equal(new(Math.PI / 2, 0, 0), repositioned.Location);
        Assert.Equal(Math.Tau - 0.5, repositioned.HeadingRadians);
        Assert.Null(repositioned.ActiveOrder);
        Assert.Throws<InvalidOperationException>(() => lab.PlanetaryEntityStateAt(Earth, id, lab.ElapsedTicks - 1));
    }

    [Fact]
    public void PlanetaryFixturesShareTheRealTimeClockAndGlobalCommandRevision()
    {
        var time = new ManualTime();
        var session = new LabSession(clock: time);
        var browser = Guid.NewGuid().ToString();
        var initial = session.PlanetaryWorkspace(Mars);
        var placed = session.ExecutePlanetary(Mars, new(initial.InstanceId, initial.Revision, browser,
            "place", Kind: "groundVehicle", LatitudeDegrees: 0, LongitudeDegrees: 0, HeightKm: 0));
        Assert.Equal(initial.Revision + 1, placed.Revision);
        var fixture = Assert.Single(placed.Entities);
        Assert.Equal(fixture.Id, placed.EditedEntityId);
        var move = new PlanetaryCommand(placed.InstanceId, placed.Revision, browser,
            "move", EntityId: fixture.Id, LatitudeDegrees: 0, LongitudeDegrees: 1, SpeedKmPerSecond: 0.01);
        var ordered = session.ExecutePlanetary(Mars, move);
        Assert.Throws<InvalidOperationException>(() => session.ExecutePlanetary(Mars, move));
        Assert.Equal(0, ordered.ElapsedTicks);

        var configured = session.Execute(new(ordered.InstanceId, ordered.Revision, browser,
            "configure", DurationSeconds: 1, Mode: "continuous", RealTime: true));
        var playing = session.Execute(new(configured.InstanceId, configured.Revision, browser, "play"));
        Assert.Throws<InvalidOperationException>(() => session.ExecutePlanetary(Mars, move with { Revision = playing.Revision }));
        time.Ticks = 2 * Second;
        session.Tick();
        var advanced = session.PlanetaryWorkspace(Mars);
        Assert.Equal(2 * Second, advanced.ElapsedTicks);
        Assert.True(Assert.Single(advanced.Entities).LongitudeDegrees > 0);
        session.Execute(new(advanced.InstanceId, advanced.Revision, browser, "stop"));
        time.Ticks = 60 * Second;
        session.Tick();
        var stopped = session.PlanetaryWorkspace(Mars);
        Assert.Equal(advanced.ElapsedTicks, stopped.ElapsedTicks);
        Assert.Equal(advanced.Entities, stopped.Entities);
    }

    [Fact]
    public void PhysicalDefinitionsAndFixturesAreVersionedAndValidatedDuringRestore()
    {
        var lab = new SystemLab();
        var legacy = lab.ExportState();
        legacy = legacy with { Simulation = legacy.Simulation.ForLegacyCheckpoint(12), Geography = default };
        var migrated = SystemLab.RestoreState(SimulationStateJson.Deserialize(SimulationStateJson.Serialize(legacy)));
        Assert.Empty(migrated.PlanetaryEntitiesAt(Earth, lab.ElapsedTicks));
        Assert.Equal(lab.Snapshot().Objects, migrated.Snapshot().Objects);
        Assert.Equal(lab.ShipStateAt(0), migrated.ShipStateAt(0));
        Assert.NotNull(migrated.PlanetaryBodies.GetBodyProperties(Earth).Body.Physical);

        lab.PlacePlanetaryEntity(Earth, PlanetaryEntityKind.Installation, default, 0);
        var current = lab.ExportState();
        var fixture = Assert.Single(current.PlanetaryEntities);
        Assert.Throws<InvalidDataException>(() => SimulationStateJson.Serialize(current with { Simulation = legacy.Simulation }));
        Assert.Throws<InvalidDataException>(() => SystemLab.RestoreState(current with { PlanetaryEntities = [fixture, fixture] }));
        Assert.Throws<InvalidDataException>(() => SystemLab.RestoreState(current with { PlanetaryEntities = [fixture with { DatumId = "wrong" }] }));
        Assert.Throws<InvalidDataException>(() => SystemLab.RestoreState(current with { PlanetaryEntities = [fixture with { AnchorAtTicks = 1 }] }));
        Assert.Equal(fixture.Id, Assert.Single(lab.PlanetaryEntitiesAt(Earth, 0)).Id);
    }

    [Fact]
    public void ABodyCanSupportGroundPlacementWithoutSupportingAtmosphericFlight()
    {
        var source = new PhysicalProvenance("Test catalogue", "Airless fixture", PhysicalEvidence.Model);
        var physical = new BodyPhysicalDefinition(
            Shape: PhysicalValue<BodyReferenceShape>.Known(new(100, 90, ReferenceSurfaceKind.SolidSurface, DatumId: "test-datum"), source),
            Rotation: PhysicalValue<BodyRotation>.Known(new(new(0, 0, 1), new(1, 0, 0), -0.001), source),
            Environment: new(Atmosphere: PhysicalValue<AtmosphereKind>.Known(AtmosphereKind.NoAtmosphere, source)),
            Placement: BodyPlacementCapabilities.Ground);
        const string bodyId = "test-airless";
        var lab = new SystemLab(new MovementExecution(new([new(bodyId, "Airless test body", CelestialBodyKind.Moon, 10, Physical: physical)])));

        var id = lab.PlacePlanetaryEntity(bodyId, PlanetaryEntityKind.GroundVehicle, default, 0);
        Assert.Throws<ArgumentException>(() => lab.PlacePlanetaryEntity(bodyId, PlanetaryEntityKind.AtmosphericVehicle, new(0, 0, 1), 0));
        var state = lab.PlanetaryEntityStateAt(bodyId, id, 0);
        Assert.Equal(new Position3(100, 0, 0), state.Entity.BodyFixedState.PositionKm);
        Assert.Equal(new Velocity3(0, -0.1, 0), state.InertialState.VelocityKmPerSecond);
    }

    private sealed class ManualTime : TimeProvider
    {
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public long Ticks { get; set; }
        public override long GetTimestamp() => Ticks;
    }
}
