namespace Quasar.Simulation;

/// <summary>Geodetic latitude and east-positive longitude in radians, with normal height in km.</summary>
public readonly record struct GeodeticPosition(double LatitudeRadians, double LongitudeRadians, double HeightKm);

/// <summary>East, north, and ellipsoid-normal up in body-fixed axes.</summary>
public readonly record struct LocalTangentAxes(Position3 East, Position3 North, Position3 Up);

/// <summary>Rotating body-fixed axes and angular velocity expressed in system-inertial axes.</summary>
public readonly record struct BodyOrientation(Position3 XAxis, Position3 YAxis, Position3 ZAxis,
    Velocity3 AngularVelocityRadiansPerSecond)
{
    internal static BodyOrientation At(BodyRotation rotation, long atTicks)
    {
        var pole = Vector3d.From(rotation.Pole);
        pole /= pole.Length;
        var eastAtEpoch = Vector3d.Cross(pole, Vector3d.From(rotation.PrimeMeridianAtEpoch));
        eastAtEpoch /= eastAtEpoch.Length;
        var meridianAtEpoch = Vector3d.Cross(eastAtEpoch, pole);
        var spin = rotation.AngularRateRadiansPerSecond;
        var phase = 0d;
        if (spin != 0)
        {
            var period = Math.Tau / Math.Abs(spin);
            var seconds = ((decimal)atTicks - rotation.EpochTicks) / TimeSpan.TicksPerSecond;
            phase = Math.CopySign(Math.Tau, spin) * ((double)(seconds % (decimal)period) / period);
        }
        var (sin, cos) = Math.SinCos(phase);
        var xAxis = meridianAtEpoch * cos + eastAtEpoch * sin;
        var yAxis = Vector3d.Cross(pole, xAxis);
        return new(xAxis.Position, yAxis.Position, pole.Position, (pole * spin).Velocity);
    }
}

/// <summary>One pose binds both the translation and rotation used by a batch of state transforms.</summary>
public readonly record struct PlanetaryFrame(CelestialState Centre, BodyOrientation Orientation)
{
    /// <summary>Converts position and body-relative velocity to inertial position and velocity.</summary>
    public CelestialState ToInertial(CelestialState bodyFixed)
    {
        bodyFixed.RequireFinite();
        var offset = Rotate(Vector3d.From(bodyFixed.PositionKm));
        var velocity = Rotate(Vector3d.From(bodyFixed.VelocityKmPerSecond))
            + Vector3d.Cross(Vector3d.From(Orientation.AngularVelocityRadiansPerSecond), offset);
        var state = new CelestialState((Vector3d.From(Centre.PositionKm) + offset).Position,
            (Vector3d.From(Centre.VelocityKmPerSecond) + velocity).Velocity);
        state.RequireFinite();
        return state;
    }

    /// <summary>Removes orbital translation and rigid rotation to recover body-relative velocity.</summary>
    public CelestialState ToBodyFixed(CelestialState inertial)
    {
        inertial.RequireFinite();
        var offset = Vector3d.From(inertial.PositionKm) - Vector3d.From(Centre.PositionKm);
        var velocity = Vector3d.From(inertial.VelocityKmPerSecond) - Vector3d.From(Centre.VelocityKmPerSecond)
            - Vector3d.Cross(Vector3d.From(Orientation.AngularVelocityRadiansPerSecond), offset);
        var state = new CelestialState(Unrotate(offset).Position, Unrotate(velocity).Velocity);
        state.RequireFinite();
        return state;
    }

    private Vector3d Rotate(Vector3d value) => Vector3d.From(Orientation.XAxis) * value.X
        + Vector3d.From(Orientation.YAxis) * value.Y + Vector3d.From(Orientation.ZAxis) * value.Z;

    private Vector3d Unrotate(Vector3d value) => new(Vector3d.Dot(value, Vector3d.From(Orientation.XAxis)),
        Vector3d.Dot(value, Vector3d.From(Orientation.YAxis)), Vector3d.Dot(value, Vector3d.From(Orientation.ZAxis)));
}

/// <summary>Pure reference-ellipsoid geometry shared by authored and generated bodies.</summary>
public static class PlanetaryCoordinates
{
    public static GeodeticPosition Normalize(GeodeticPosition location)
    {
        if (!double.IsFinite(location.LatitudeRadians) || Math.Abs(location.LatitudeRadians) > Math.PI / 2
            || !double.IsFinite(location.LongitudeRadians) || !double.IsFinite(location.HeightKm))
            throw new ArgumentOutOfRangeException(nameof(location), "A finite location with latitude in [-π/2, π/2] is required.");
        if (Math.Abs(location.LatitudeRadians) == Math.PI / 2) return location with { LongitudeRadians = 0 };
        var longitude = Math.IEEERemainder(location.LongitudeRadians, Math.Tau);
        return location with { LongitudeRadians = longitude >= Math.PI ? longitude - Math.Tau : longitude };
    }

    public static Position3 ToBodyFixed(BodyReferenceShape shape, GeodeticPosition location)
    {
        RequireEllipsoid(shape);
        location = Normalize(location);
        RequireSupportedHeight(shape, location.HeightKm);
        if (Math.Abs(location.LatitudeRadians) == Math.PI / 2)
        {
            var pole = new Position3(0, 0, Math.CopySign(shape.PolarRadiusKm + location.HeightKm, location.LatitudeRadians));
            RequireFinite(pole);
            return pole;
        }
        var (sinLat, cosLat) = Math.SinCos(location.LatitudeRadians);
        var (sinLon, cosLon) = Math.SinCos(location.LongitudeRadians);
        var eqKm = shape.GeodeticEquatorialRadiusKm;
        var ratio = shape.PolarRadiusKm / eqKm;
        var denominator = double.Hypot(cosLat, ratio * sinLat);
        var radial = (eqKm / denominator + location.HeightKm) * cosLat;
        var position = new Position3(radial * cosLon, radial * sinLon,
            (shape.PolarRadiusKm * (ratio / denominator) + location.HeightKm) * sinLat);
        RequireFinite(position);
        return position;
    }

    public static GeodeticPosition ToGeodetic(BodyReferenceShape shape, Position3 position)
    {
        RequireEllipsoid(shape);
        RequireFinite(position);
        var radial = double.Hypot(position.X, position.Y);
        var z = Math.Abs(position.Z);
        if (radial == 0)
        {
            var height = z - shape.PolarRadiusKm;
            RequireSupportedHeight(shape, height);
            return new(Math.CopySign(Math.PI / 2, position.Z), 0, height);
        }

        // Solve the ellipsoid normal equation within one quadrant. The height bound excludes
        // the deep interior where multiple intersecting ellipsoid normals can describe a point.
        var a = shape.GeodeticEquatorialRadiusKm;
        var b = shape.PolarRadiusKm;
        var ratio = b / a;
        var eccentricitySquared = 1 - ratio * ratio;
        var latitude = 0d;
        if (z != 0)
        {
            var lower = 0d;
            var upper = Math.PI / 2;
            var scaledRadial = radial / a;
            var scaledZ = z / a;
            for (var i = 0; i < 52; i++)
            {
                latitude = (lower + upper) / 2;
                var (sin, cos) = Math.SinCos(latitude);
                var residual = scaledRadial * sin - scaledZ * cos
                    - eccentricitySquared * sin * cos / double.Hypot(cos, ratio * sin);
                if (residual == 0) break;
                if (residual > 0) upper = latitude;
                else lower = latitude;
            }
        }
        var (sinLat, cosLat) = Math.SinCos(latitude);
        var denominator = double.Hypot(cosLat, ratio * sinLat);
        var heightKm = (radial - a * (cosLat / denominator)) * cosLat
            + (z - b * (ratio * sinLat / denominator)) * sinLat;
        RequireSupportedHeight(shape, heightKm);
        return Normalize(new(Math.CopySign(latitude, position.Z), Math.Atan2(position.Y, position.X), heightKm));
    }

    public static LocalTangentAxes LocalTangentFrame(GeodeticPosition location)
    {
        location = Normalize(location);
        var (sinLat, cosLat) = Math.SinCos(location.LatitudeRadians);
        var (sinLon, cosLon) = Math.SinCos(location.LongitudeRadians);
        return new(new(-sinLon, cosLon, 0), new(-sinLat * cosLon, -sinLat * sinLon, cosLat),
            new(cosLat * cosLon, cosLat * sinLon, sinLat));
    }

    /// <summary>Converts to east/north/up km and km/s at a stationary body-fixed anchor.</summary>
    public static CelestialState ToLocalTangent(BodyReferenceShape shape, GeodeticPosition anchor, CelestialState bodyFixed)
    {
        bodyFixed.RequireFinite();
        var origin = Vector3d.From(ToBodyFixed(shape, anchor));
        var axes = LocalTangentFrame(anchor);
        var offset = Project(Vector3d.From(bodyFixed.PositionKm) - origin, axes);
        var velocity = Project(Vector3d.From(bodyFixed.VelocityKmPerSecond), axes);
        var state = new CelestialState(offset.Position, velocity.Velocity);
        state.RequireFinite();
        return state;
    }

    /// <summary>Converts east/north/up km and km/s at an anchor to body-fixed position and velocity.</summary>
    public static CelestialState FromLocalTangent(BodyReferenceShape shape, GeodeticPosition anchor, CelestialState local)
    {
        local.RequireFinite();
        var origin = Vector3d.From(ToBodyFixed(shape, anchor));
        var axes = LocalTangentFrame(anchor);
        var position = origin + Resolve(Vector3d.From(local.PositionKm), axes);
        var velocity = Resolve(Vector3d.From(local.VelocityKmPerSecond), axes);
        var state = new CelestialState(position.Position, velocity.Velocity);
        state.RequireFinite();
        return state;
    }

    private static Vector3d Project(Vector3d value, LocalTangentAxes axes) => new(
        Vector3d.Dot(value, Vector3d.From(axes.East)), Vector3d.Dot(value, Vector3d.From(axes.North)),
        Vector3d.Dot(value, Vector3d.From(axes.Up)));

    private static Vector3d Resolve(Vector3d value, LocalTangentAxes axes) => Vector3d.From(axes.East) * value.X
        + Vector3d.From(axes.North) * value.Y + Vector3d.From(axes.Up) * value.Z;

    private static void RequireEllipsoid(BodyReferenceShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        shape.Validate();
        if (!shape.SupportsGeodeticCoordinates())
            throw new InvalidOperationException("This reference shape has no supported geodetic transform.");
    }

    private static void RequireSupportedHeight(BodyReferenceShape shape, double heightKm)
    {
        var eqKm = shape.GeodeticEquatorialRadiusKm;
        var minimumRadius = Math.Min(eqKm, shape.PolarRadiusKm);
        var maximumRadius = Math.Max(eqKm, shape.PolarRadiusKm);
        var minimumCurvatureRadius = minimumRadius * (minimumRadius / maximumRadius);
        if (!double.IsFinite(heightKm) || heightKm <= -minimumCurvatureRadius)
            throw new ArgumentOutOfRangeException(nameof(heightKm), "Height reaches the ambiguous deep interior of the reference ellipsoid.");
    }

    private static void RequireFinite(Position3 position)
    {
        if (!double.IsFinite(position.X) || !double.IsFinite(position.Y) || !double.IsFinite(position.Z))
            throw new ArgumentOutOfRangeException(nameof(position), "A finite Cartesian position is required.");
    }
}
