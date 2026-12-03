using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class PlanetaryCoordinatesTests
{
    private static readonly PhysicalProvenance Source = new("Test definition", "Test fixture", PhysicalEvidence.Model);
    private static readonly BodyReferenceShape EarthShape = new(6378.137, 6356.752314245,
        ReferenceSurfaceKind.SolidSurface, DatumId: "test-earth-ellipsoid");

    [Fact]
    public void EarthReferenceExamplesUseGeodeticLatitudeAndEllipsoidHeight()
    {
        Near(new(6378.137, 0, 0), PlanetaryCoordinates.ToBodyFixed(EarthShape, default));
        Near(new(0, 0, 6356.752314245), PlanetaryCoordinates.ToBodyFixed(EarthShape, new(Math.PI / 2, 1, 0)));
        var location = new GeodeticPosition(Math.PI / 4, Math.PI / 6, 1);
        var position = PlanetaryCoordinates.ToBodyFixed(EarthShape, location);
        Near(new(3912.960837424, 2259.148992815, 4488.055515647), position);
        var inverse = PlanetaryCoordinates.ToGeodetic(EarthShape, position);
        Assert.Equal(location.LatitudeRadians, inverse.LatitudeRadians, 12);
        Assert.Equal(location.LongitudeRadians, inverse.LongitudeRadians, 12);
        Assert.Equal(location.HeightKm, inverse.HeightKm, 8);
    }

    [Theory]
    [InlineData(0, 180, 0)]
    [InlineData(0, -180, 0)]
    [InlineData(45, 540, -2)]
    [InlineData(90, 53, 1)]
    [InlineData(-90, -53, 1)]
    [InlineData(89.999999, -179.999999, 300)]
    [InlineData(-89.999999, 179.999999, 300)]
    [InlineData(-30, 45, 1e8)]
    public void GeodeticSeamsPolesAndHeightRoundTrip(double latitudeDegrees, double longitudeDegrees, double heightKm)
    {
        var location = new GeodeticPosition(latitudeDegrees * Math.PI / 180, longitudeDegrees * Math.PI / 180, heightKm);
        var bodyFixed = PlanetaryCoordinates.ToBodyFixed(EarthShape, location);
        var result = PlanetaryCoordinates.ToGeodetic(EarthShape, bodyFixed);
        var expected = PlanetaryCoordinates.Normalize(location);
        Assert.InRange(result.LongitudeRadians, -Math.PI, Math.BitDecrement(Math.PI));
        Assert.Equal(expected.LatitudeRadians, result.LatitudeRadians, 12);
        Assert.Equal(expected.LongitudeRadians, result.LongitudeRadians, 12);
        Assert.InRange(Math.Abs(expected.HeightKm - result.HeightKm), 0, 1e-7);
        Near(bodyFixed, PlanetaryCoordinates.ToBodyFixed(EarthShape, result), 1e-7);
    }

    [Fact]
    public void CoordinateValidationRejectsInvalidLocationsDeepInteriorsAndUnsupportedShapes()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanetaryCoordinates.Normalize(new(Math.PI, 0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanetaryCoordinates.Normalize(new(0, double.NaN, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanetaryCoordinates.ToGeodetic(EarthShape, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanetaryCoordinates.ToBodyFixed(EarthShape, new(0, 0, -6400)));
        var triaxial = EarthShape with { IntermediateRadiusKm = 6310 };
        Assert.Throws<InvalidOperationException>(() => PlanetaryCoordinates.ToBodyFixed(triaxial, default));
    }

    [Fact]
    public void LocalTangentFrameTransformsPositionAndVelocityInEastNorthUpOrder()
    {
        var local = new CelestialState(new(0.1, 0.2, 0.3), new(0.4, 0.5, 0.6));
        var bodyFixed = PlanetaryCoordinates.FromLocalTangent(EarthShape, default, local);
        Near(new(6378.437, .1, .2), bodyFixed.PositionKm);
        Near(new(.6, .4, .5), bodyFixed.VelocityKmPerSecond);
        var inverse = PlanetaryCoordinates.ToLocalTangent(EarthShape, default, bodyFixed);
        Near(local.PositionKm, inverse.PositionKm);
        Near(local.VelocityKmPerSecond, inverse.VelocityKmPerSecond);
        Assert.Equal(PlanetaryCoordinates.LocalTangentFrame(new(Math.PI / 2, 0, 0)),
            PlanetaryCoordinates.LocalTangentFrame(new(Math.PI / 2, .7, 0)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void SignedSpinAndEpochOrientBodyFixedAxes(double direction)
    {
        var epoch = 21 * TimeSpan.TicksPerSecond;
        var spin = direction * Math.Tau / 4;
        var definition = BodyWithRotation(new(new(0, 0, 1), new(1, 0, 0), spin, epoch));
        var service = new CelestialPositionService([definition]);
        var orientation = service.GetOrientation(definition.Id, epoch + TimeSpan.TicksPerSecond)!.Value;
        Near(new(0, direction, 0), orientation.XAxis);
        Near(new(-direction, 0, 0), orientation.YAxis);
        Near(new(0, 0, 1), orientation.ZAxis);
        Near(new(0, 0, spin), orientation.AngularVelocityRadiansPerSecond);
        var before = service.GetOrientation(definition.Id, epoch - TimeSpan.TicksPerSecond)!.Value;
        Near(new(0, -direction, 0), before.XAxis);
    }

    [Fact]
    public void ExtremeTicksReduceRotationPhaseWithoutDroppingTheEpoch()
    {
        var rotation = new BodyRotation(new(0, 1, 0), new(0, 0, 1), Math.Tau, long.MinValue);
        var definition = BodyWithRotation(rotation);
        var service = new CelestialPositionService([definition]);
        var remainder = (long)(((decimal)long.MaxValue - long.MinValue) % TimeSpan.TicksPerSecond);
        var actual = service.GetOrientation(definition.Id, long.MaxValue);
        var expected = BodyOrientation.At(rotation with { EpochTicks = 0 }, remainder);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void InertialTransformIncludesOrbitalTranslationRigidSpinAndRelativeBodyMotion()
    {
        const double spin = 7.292115e-5;
        var definition = BodyWithRotation(new(new(0, 0, 1), new(1, 0, 0), spin));
        var service = new CelestialPositionService([definition]);
        var anchor = PlanetaryCoordinates.ToBodyFixed(EarthShape, default);
        var stationary = new CelestialState(anchor, default);
        var inertial = service.ToInertial(definition.Id, 0, stationary);
        Near(new(10 + EarthShape.EquatorialRadiusKm, 20, 30), inertial.PositionKm);
        Near(new(1, 2 + EarthShape.EquatorialRadiusKm * spin, 3), inertial.VelocityKmPerSecond);
        Near(stationary.PositionKm, service.ToBodyFixed(definition.Id, 0, inertial).PositionKm);
        Near(default, service.ToBodyFixed(definition.Id, 0, inertial).VelocityKmPerSecond);
        var hit = new CelestialState(anchor, new(0, .2, .01));
        var time = 8000L * TimeSpan.TicksPerSecond;
        var pose = service.GetPlanetaryFrame(definition.Id, time);
        var bodyFixed = pose.ToBodyFixed(pose.ToInertial(hit));
        Near(hit.PositionKm, bodyFixed.PositionKm);
        Near(hit.VelocityKmPerSecond, bodyFixed.VelocityKmPerSecond);
        var earlier = service.ToInertial(definition.Id, time - TimeSpan.TicksPerSecond, stationary).PositionKm;
        var later = service.ToInertial(definition.Id, time + TimeSpan.TicksPerSecond, stationary).PositionKm;
        var derivative = new Velocity3((later.X - earlier.X) / 2, (later.Y - earlier.Y) / 2, (later.Z - earlier.Z) / 2);
        Near(derivative, pose.ToInertial(stationary).VelocityKmPerSecond);
    }

    [Fact]
    public void IndependentPhysicalFactsShareOneIdentityAndDoNotChangeOrbitalState()
    {
        var primary = new CelestialBody("primary", "Fictional primary", CelestialBodyKind.Star, 1e10);
        var definition = new CelestialBody("authored", "Authored world", CelestialBodyKind.Planet, 398600.435436,
            primary.Id, new(1e8, .2), RadiusKm: 6420);
        var bare = new CelestialPositionService([primary, definition]);
        var enriched = bare.WithBody(definition with
        {
            Physical = new(Shape: PhysicalValue<BodyReferenceShape>.Known(EarthShape, Source),
                Environment: new(Atmosphere: PhysicalValue<AtmosphereKind>.Known(AtmosphereKind.NoAtmosphere, Source),
                    ReferencePressurePa: PhysicalValue<double>.Known(0, Source)))
        });
        IPlanetaryBodyQueries bodyQueries = enriched;
        var facts = bodyQueries.GetBodyProperties(definition.Id);
        Assert.Equal(6420, facts.Body.RadiusKm);
        Assert.Equal(6378.137, facts.Body.Physical!.Shape!.Observation!.Value.EquatorialRadiusKm);
        Assert.Equal(0d, facts.Body.Physical.Environment!.ReferencePressurePa!.Observation!.Value);
        Assert.InRange(facts.Derived.MassKg!.Value, 5.97e24, 5.98e24);
        Assert.InRange(facts.Derived.MeanDensityKgPerCubicMetre!.Value, 5500, 5520);
        Assert.InRange(facts.Derived.EquatorialGravityMetresPerSecondSquared!.Value, 9.79, 9.81);
        Assert.InRange(facts.Derived.EquatorialEscapeSpeedKmPerSecond!.Value, 11.17, 11.20);
        Assert.Equal(bare.GetEnvironment(definition.Id), facts.Orbit);
        var ticks = TimeSpan.TicksPerDay * 723;
        Assert.Equal(bare.GetState(definition.Id, ticks), enriched.GetState(definition.Id, ticks));
        Assert.Null(bodyQueries.GetOrientation(definition.Id, ticks));
        Assert.Throws<InvalidOperationException>(() => bodyQueries.GetPlanetaryFrame(definition.Id, ticks));
        IPlanetaryEnvironmentQueries environment = enriched;
        var sample = environment.GetSurfaceEnvironment(definition.Id, default, ticks);
        Assert.Equal(PhysicalAvailability.Unavailable, sample.PressurePa.Availability);
        Assert.Null(sample.PressurePa.Observation);
        Assert.Equal(EarthShape, sample.ReferenceShape.Observation!.Value);
        Near(new(6378.137, 0, 0), sample.ReferenceSurfacePositionKm!.Value);
        Assert.NotNull(sample.Tangent);
    }

    [Fact]
    public void PressureLevelGeometryDoesNotPromiseLocalPressureOrTerrain()
    {
        var gasGiant = new CelestialBody("giant", "Test gas giant", CelestialBodyKind.Planet, 1e7, Physical: new(
            Shape: PhysicalValue<BodyReferenceShape>.Known(
                new(60000, 55000, ReferenceSurfaceKind.AtmosphericPressureLevel, ReferencePressurePa: 100000), Source)));
        var irregular = new CelestialBody("unexplored", "Unexplored body", CelestialBodyKind.Other, 0);
        var catalogue = new CelestialPositionService([gasGiant, irregular]);
        var atGiant = catalogue.GetSurfaceEnvironment(gasGiant.Id, new GeodeticPosition(0, 0, 3), 123);
        Assert.Equal(PhysicalAvailability.Known, atGiant.ReferenceShape.Availability);
        Assert.Equal(100000, atGiant.ReferenceShape.Observation!.Value.ReferencePressurePa);
        Assert.Equal(PhysicalAvailability.NotApplicable, atGiant.TerrainHeightKm.Availability);
        Assert.Equal(PhysicalAvailability.Unavailable, atGiant.PressurePa.Availability);
        Assert.Equal(new Position3(60000, 0, 0), atGiant.ReferenceSurfacePositionKm);
        var atUnexplored = catalogue.GetSurfaceEnvironment(irregular.Id, default, 0);
        Assert.Equal(PhysicalAvailability.Unknown, atUnexplored.ReferenceShape.Availability);
        Assert.Null(atUnexplored.ReferenceSurfacePositionKm);
        Assert.Null(catalogue.GetBodyProperties(irregular.Id).Derived.MassKg);
    }

    [Fact]
    public void CatalogueRejectsInvalidPlacementAndAmbiguousFacts()
    {
        var rotation = new BodyRotation(new(0, 0, 1), new(1, 0, 0), 1);
        var definition = BodyWithRotation(rotation);
        var valid = definition.Physical!;
        Assert.Throws<ArgumentException>(() => new CelestialPositionService([definition with
        {
            Physical = valid with { Rotation = null }
        }]));
        Assert.Throws<ArgumentException>(() => new CelestialPositionService([definition with
        {
            Physical = valid with { Placement = BodyPlacementCapabilities.Ground | BodyPlacementCapabilities.Atmospheric }
        }]));
        Assert.Throws<ArgumentException>(() => new CelestialPositionService([definition with
        {
            Physical = valid with { Shape = new(PhysicalAvailability.Known) }
        }]));
        Assert.Throws<ArgumentException>(() => new CelestialPositionService([BodyWithRotation(rotation with
        {
            PrimeMeridianAtEpoch = rotation.Pole
        })]));
    }

    private static CelestialBody BodyWithRotation(BodyRotation rotation) => new("test", "Test World", CelestialBodyKind.Planet,
        398600.435436, ReferenceState: new(new(10, 20, 30), new(1, 2, 3)), Physical: new(
            Shape: PhysicalValue<BodyReferenceShape>.Known(EarthShape, Source),
            Rotation: PhysicalValue<BodyRotation>.Known(rotation, Source), Placement: BodyPlacementCapabilities.Ground));

    private static void Near(Position3 expected, Position3 actual, double tolerance = 1e-8) =>
        Assert.InRange(expected.DistanceTo(actual), 0, tolerance);

    private static void Near(Velocity3 expected, Velocity3 actual) =>
        Near(new Position3(expected.X, expected.Y, expected.Z), new Position3(actual.X, actual.Y, actual.Z));
}
