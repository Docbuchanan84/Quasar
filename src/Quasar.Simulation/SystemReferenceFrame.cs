namespace Quasar.Simulation;

/// <summary>
/// A point in the Sol-centred Galactic Cartesian frame. Keep the coarse parsec anchor and
/// local kilometre offset separate to retain position precision far from Sol.
/// </summary>
public readonly record struct GalacticPosition(Position3 AnchorParsecs, Position3 OffsetKm = default)
{
    public const double KilometresPerParsec = 30_856_775_814_913.673;

    public Position3 DisplacementFrom(GalacticPosition other)
    {
        RequireFinite();
        other.RequireFinite();
        var anchors = Vector3d.From(AnchorParsecs) - Vector3d.From(other.AnchorParsecs);
        var offsets = Vector3d.From(OffsetKm) - Vector3d.From(other.OffsetKm);
        var distance = (anchors * KilometresPerParsec + offsets).Position;
        new CelestialState(distance, default).RequireFinite();
        return distance;
    }

    internal void RequireFinite()
    {
        new CelestialState(AnchorParsecs, default).RequireFinite();
        new CelestialState(OffsetKm, default).RequireFinite();
    }
}

public readonly record struct GalacticState(GalacticPosition Position, Velocity3 VelocityKmPerSecond);

/// <summary>A translating origin and fixed right-handed system basis, expressed in Galactic axes.</summary>
public sealed class SystemReferenceFrame
{
    public GalacticPosition OriginAtEpoch { get; }
    public long EpochTicks { get; }
    public Velocity3 OriginVelocityKmPerSecond { get; }
    public Position3 XAxis { get; }
    public Position3 YAxis { get; }
    public Position3 ZAxis { get; }

    public SystemReferenceFrame(GalacticPosition originAtEpoch, Position3 xAxis, Position3 yAxis, Position3 zAxis,
        Velocity3 originVelocityKmPerSecond = default, long epochTicks = 0)
    {
        originAtEpoch.RequireFinite();
        new CelestialState(default, originVelocityKmPerSecond).RequireFinite();
        var x = Vector3d.From(xAxis);
        var y = Vector3d.From(yAxis);
        var z = Vector3d.From(zAxis);
        const double tolerance = 1e-12;
        if (!(Math.Abs(x.Length - 1) <= tolerance && Math.Abs(y.Length - 1) <= tolerance
            && Math.Abs(Vector3d.Dot(x, y)) <= tolerance && (Vector3d.Cross(x, y) - z).Length <= tolerance))
            throw new ArgumentException("System frame axes must form a right-handed orthonormal basis.");
        OriginAtEpoch = originAtEpoch;
        EpochTicks = epochTicks;
        OriginVelocityKmPerSecond = originVelocityKmPerSecond;
        XAxis = xAxis;
        YAxis = yAxis;
        ZAxis = zAxis;
    }

    public static SystemReferenceFrame Aligned(GalacticPosition originAtEpoch,
        Velocity3 originVelocityKmPerSecond = default, long epochTicks = 0) =>
        new(originAtEpoch, new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), originVelocityKmPerSecond, epochTicks);

    public GalacticState ToGalactic(CelestialState systemState, long atTicks)
    {
        systemState.RequireFinite();
        var origin = OriginAt(atTicks);
        var offset = (Vector3d.From(origin.OffsetKm) + Rotate(Vector3d.From(systemState.PositionKm))).Position;
        var velocity = (Vector3d.From(OriginVelocityKmPerSecond) + Rotate(Vector3d.From(systemState.VelocityKmPerSecond))).Velocity;
        new CelestialState(offset, velocity).RequireFinite();
        return new(new(origin.AnchorParsecs, offset), velocity);
    }

    public CelestialState ToSystem(GalacticState galacticState, long atTicks)
    {
        var relativePosition = Vector3d.From(galacticState.Position.DisplacementFrom(OriginAt(atTicks)));
        var relativeVelocity = Vector3d.From(galacticState.VelocityKmPerSecond) - Vector3d.From(OriginVelocityKmPerSecond);
        var state = new CelestialState(Unrotate(relativePosition).Position, Unrotate(relativeVelocity).Velocity);
        state.RequireFinite();
        return state;
    }

    private GalacticPosition OriginAt(long atTicks)
    {
        var seconds = (double)(((decimal)atTicks - EpochTicks) / TimeSpan.TicksPerSecond);
        var offset = Vector3d.From(OriginAtEpoch.OffsetKm) + Vector3d.From(OriginVelocityKmPerSecond) * seconds;
        return new(OriginAtEpoch.AnchorParsecs, offset.Position);
    }

    private Vector3d Rotate(Vector3d vector) => Vector3d.From(XAxis) * vector.X + Vector3d.From(YAxis) * vector.Y
        + Vector3d.From(ZAxis) * vector.Z;

    private Vector3d Unrotate(Vector3d vector) => new(Vector3d.Dot(vector, Vector3d.From(XAxis)),
        Vector3d.Dot(vector, Vector3d.From(YAxis)), Vector3d.Dot(vector, Vector3d.From(ZAxis)));
}
