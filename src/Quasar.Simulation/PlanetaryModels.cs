using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

public enum PhysicalAvailability { Unknown, Unavailable, NotApplicable, Known }
public enum PhysicalEvidence { Measured, Nominal, Estimated, Model }

/// <summary>A pinned source and its qualification, such as a pressure level, frame or epoch.</summary>
public sealed record PhysicalProvenance(string Source, string Reference, PhysicalEvidence Evidence, string? Notes = null);

public sealed record PhysicalObservation<T>(T Value, PhysicalProvenance Provenance);

/// <summary>Only a known value carries an observation. Absence is distinct from numeric zero.</summary>
public sealed record PhysicalValue<T>(PhysicalAvailability Availability, PhysicalObservation<T>? Observation = null)
{
    public static PhysicalValue<T> Unknown { get; } = new(PhysicalAvailability.Unknown);
    public static PhysicalValue<T> Unavailable { get; } = new(PhysicalAvailability.Unavailable);
    public static PhysicalValue<T> NotApplicable { get; } = new(PhysicalAvailability.NotApplicable);

    public static PhysicalValue<T> Known(T value, PhysicalProvenance provenance) =>
        new(PhysicalAvailability.Known, new(value, provenance));

    internal void Validate(Action<T> validate)
    {
        if (!Enum.IsDefined(Availability) || (Availability == PhysicalAvailability.Known) != (Observation is not null))
            throw new ArgumentException("Only known physical facts may carry values.");
        if (Observation is not { } observation) return;
        if (observation.Value is null || observation.Provenance is not { } provenance
            || string.IsNullOrWhiteSpace(provenance.Source) || string.IsNullOrWhiteSpace(provenance.Reference)
            || !Enum.IsDefined(provenance.Evidence))
            throw new ArgumentException("Known physical facts need a value and source.");
        validate(observation.Value);
    }
}

public enum BodyCompositionClass { Terrestrial, GasGiant, IceGiant, Rocky, Icy, MixedRockAndIce, Stellar, SmallBody }
public enum ReferenceSurfaceKind { SolidSurface, AtmosphericPressureLevel, Photosphere, ApproximateFigure }

[Flags]
public enum BodyPlacementCapabilities { None = 0, Ground = 1, Atmospheric = 2 }

/// <summary>
/// Reference geometry, independent of the legacy spacecraft clearance radius. An intermediate axis
/// records a triaxial figure for physical inspection and volume/density calculations. Slightly triaxial
/// bodies may supply an IAU-style mean-ellipsoid <paramref name="MappingEquatorialRadiusKm"/> so
/// geodetic mapping, tiles, and placement remain well-defined without falsifying measured triaxial radii.
/// </summary>
public sealed record BodyReferenceShape(double EquatorialRadiusKm, double PolarRadiusKm, ReferenceSurfaceKind Kind,
    double? IntermediateRadiusKm = null, double? ReferencePressurePa = null, string? DatumId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? MappingEquatorialRadiusKm = null)
{
    [JsonIgnore]
    public double GeodeticEquatorialRadiusKm => MappingEquatorialRadiusKm ?? EquatorialRadiusKm;

    public bool SupportsGeodeticCoordinates() =>
        IntermediateRadiusKm is null || IntermediateRadiusKm == EquatorialRadiusKm || MappingEquatorialRadiusKm is > 0;

    internal void Validate()
    {
        if (!double.IsFinite(EquatorialRadiusKm) || !double.IsFinite(PolarRadiusKm)
            || EquatorialRadiusKm <= 0 || PolarRadiusKm <= 0
            || IntermediateRadiusKm is { } intermediate && (!double.IsFinite(intermediate) || intermediate <= 0)
            || MappingEquatorialRadiusKm is { } mapping && (!double.IsFinite(mapping) || mapping <= 0)
            || !Enum.IsDefined(Kind) || DatumId is not null && string.IsNullOrWhiteSpace(DatumId))
            throw new ArgumentException("A body reference shape requires finite positive radii and a valid reference kind.");
        if (ReferencePressurePa is { } pressure && (!double.IsFinite(pressure) || pressure <= 0)
            || (Kind == ReferenceSurfaceKind.AtmosphericPressureLevel) != ReferencePressurePa.HasValue)
            throw new ArgumentException("A pressure-level surface must specify its positive reference pressure.");
    }
}

/// <summary>
/// Unit +Z and +X axes expressed in the system-inertial frame at the epoch. Positive angular
/// rate rotates +X toward +Y around +Z. A negative rate rotates in the opposite direction.
/// </summary>
public sealed record BodyRotation(Position3 Pole, Position3 PrimeMeridianAtEpoch, double AngularRateRadiansPerSecond,
    long EpochTicks = 0)
{
    internal void Validate()
    {
        var pole = Vector3d.From(Pole);
        var meridian = Vector3d.From(PrimeMeridianAtEpoch);
        var period = Math.Tau / Math.Abs(AngularRateRadiansPerSecond);
        if (!double.IsFinite(pole.Length) || Math.Abs(pole.Length - 1) > 1e-12
            || !double.IsFinite(meridian.Length) || Math.Abs(meridian.Length - 1) > 1e-12
            || Math.Abs(Vector3d.Dot(pole, meridian)) > 1e-12
            || !double.IsFinite(AngularRateRadiansPerSecond)
            || AngularRateRadiansPerSecond != 0 && period is < 1e-7 or > 1e20)
            throw new ArgumentException("Body rotation requires orthogonal unit axes and a supported signed spin rate.");
    }
}

public enum AtmosphereKind { Atmosphere, Exosphere, NoAtmosphere }
public enum SurfaceCondition { Rock, Ice, RockAndIce, Gas, Plasma, Mixed }
public enum CompositionBasis { MoleFraction, VolumeFraction, MassFraction }

public sealed record CompositionFraction(string Species, double Fraction);

/// <summary>Named fractions in [0, 1]. Incomplete compositions may describe less than the whole.</summary>
public sealed record BodyComposition(CompositionBasis Basis, ImmutableArray<CompositionFraction> Constituents)
{
    internal void Validate()
    {
        if (!Enum.IsDefined(Basis) || Constituents.IsDefaultOrEmpty)
            throw new ArgumentException("Composition requires a basis and at least one constituent.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var constituent in Constituents)
        {
            if (constituent is null || string.IsNullOrWhiteSpace(constituent.Species)
                || !names.Add(constituent.Species) || !double.IsFinite(constituent.Fraction)
                || constituent.Fraction is < 0 or > 1)
                throw new ArgumentException("Composition requires unique named fractions between zero and one.");
        }
        if (Constituents.Sum(constituent => constituent.Fraction) > 1 + 1e-12)
            throw new ArgumentException("Composition fractions cannot exceed the whole.");
    }
}

/// <summary>Global or reference conditions only. This does not describe conditions at every location.</summary>
public sealed record BodyEnvironment(PhysicalValue<AtmosphereKind>? Atmosphere = null,
    PhysicalValue<BodyComposition>? AtmosphereComposition = null, PhysicalValue<double>? ReferencePressurePa = null,
    PhysicalValue<double>? ReferenceTemperatureK = null, PhysicalValue<BodyComposition>? BulkComposition = null,
    PhysicalValue<SurfaceCondition>? Surface = null)
{
    internal void Validate()
    {
        Atmosphere?.Validate(BodyPhysicalDefinition.ValidateEnum);
        AtmosphereComposition?.Validate(composition => composition.Validate());
        ReferencePressurePa?.Validate(ValidateNonnegative);
        ReferenceTemperatureK?.Validate(ValidateNonnegative);
        BulkComposition?.Validate(composition => composition.Validate());
        Surface?.Validate(BodyPhysicalDefinition.ValidateEnum);
    }

    private static void ValidateNonnegative(double value)
    {
        if (!double.IsFinite(value) || value < 0)
            throw new ArgumentException("A reference pressure or temperature needs a finite nonnegative value.");
    }
}

/// <summary>Reference data attached to the existing celestial identity. Omitted facts are unknown.</summary>
public sealed record BodyPhysicalDefinition(PhysicalValue<BodyCompositionClass>? Classification = null,
    PhysicalValue<BodyReferenceShape>? Shape = null, PhysicalValue<BodyRotation>? Rotation = null,
    BodyEnvironment? Environment = null, BodyPlacementCapabilities Placement = BodyPlacementCapabilities.None)
{
    internal void Validate(CelestialBodyKind bodyKind)
    {
        Classification?.Validate(ValidateEnum);
        Shape?.Validate(shape => shape.Validate());
        Rotation?.Validate(rotation => rotation.Validate());
        Environment?.Validate();
        if (Placement == BodyPlacementCapabilities.None) return;

        const BodyPlacementCapabilities supported = BodyPlacementCapabilities.Ground | BodyPlacementCapabilities.Atmospheric;
        if ((Placement & ~supported) != 0 || bodyKind is CelestialBodyKind.Star or CelestialBodyKind.Station
            || Shape?.Observation?.Value is not { Kind: ReferenceSurfaceKind.SolidSurface, DatumId: not null } shape
            || !shape.SupportsGeodeticCoordinates() || Rotation?.Observation is null
            || Placement.HasFlag(BodyPlacementCapabilities.Atmospheric)
                && Environment?.Atmosphere?.Observation?.Value != AtmosphereKind.Atmosphere)
            throw new ArgumentException("Placement needs a supported solid datum and rotation. Atmospheric placement also needs an atmosphere.");
    }

    internal static void ValidateEnum<T>(T value) where T : struct, Enum
    {
        if (!Enum.IsDefined(value)) throw new ArgumentException("Invalid physical classification.");
    }
}

/// <summary>
/// Point-mass estimates at the reference equator. Density uses the volume of the declared
/// reference figure. An omitted or zero dynamical GM cannot establish a physical mass.
/// </summary>
public sealed record BodyDerivedProperties(double? MassKg, double? MeanDensityKgPerCubicMetre,
    double? EquatorialGravityMetresPerSecondSquared, double? EquatorialEscapeSpeedKmPerSecond);

public sealed record BodyProperties(CelestialBody Body, OrbitalEnvironment Orbit, BodyDerivedProperties Derived);

/// <summary>Map-independent body definitions and rotation queries shared by all catalogue sources.</summary>
public interface IPlanetaryBodyQueries
{
    BodyProperties GetBodyProperties(string bodyId);
    BodyOrientation? GetOrientation(string bodyId, long atTicks);
    PlanetaryFrame GetPlanetaryFrame(string bodyId, long atTicks);
}

/// <summary>Local conditions are queried separately from global/reference facts.</summary>
public interface IPlanetaryEnvironmentQueries
{
    BodySurfaceEnvironment GetSurfaceEnvironment(string bodyId, GeodeticPosition location, long atTicks);
}

/// <summary>Reference geometry at the same angles at zero ellipsoid height, plus local conditions at the requested location and time.</summary>
public sealed record BodySurfaceEnvironment(string BodyId, GeodeticPosition Location, long AtTicks,
    PhysicalValue<BodyReferenceShape> ReferenceShape, Position3? ReferenceSurfacePositionKm, LocalTangentAxes? Tangent,
    PhysicalValue<double> TerrainHeightKm, PhysicalValue<double> PressurePa, PhysicalValue<double> TemperatureK);
