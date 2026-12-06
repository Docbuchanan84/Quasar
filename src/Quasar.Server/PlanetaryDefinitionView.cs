using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Quasar.Simulation;

namespace Quasar.Server;

public sealed record BodyPlacementView(bool Installation, bool GroundVehicle, bool AtmosphericVehicle,
    bool TankCompany = false, bool NavalShip = false, bool Submarine = false,
    bool SurfaceFacility = false, bool SubterraneanFacility = false);

public sealed record PlanetaryShapeView(string? DatumId, string Kind, double EquatorialRadiusKm, double PolarRadiusKm,
    double? IntermediateRadiusKm, double? ReferencePressurePa);

public sealed record PlanetaryOrbitView(string? ParentId, double SemiMajorAxisKm, double Eccentricity,
    double InclinationRadians, double LongitudeOfAscendingNodeRadians, double ArgumentOfPeriapsisRadians,
    double MeanAnomalyAtEpochRadians, [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long EpochTicks,
    double? PeriodSeconds);

public sealed record PlanetaryFactView(string Label, string? Value, string Availability, string? Source = null,
    string? SourceUrl = null, string? Context = null);

public sealed record PlanetaryDefinitionView(string InstanceId, string BodyId, string Name, string Kind,
    BodyPlacementView Placement, PlanetaryShapeView? Shape, PlanetaryOrbitView? Orbit, PlanetaryFactView[] Facts)
{
    internal static PlanetaryDefinitionView From(string instanceId, BodyProperties properties)
    {
        var body = properties.Body;
        var physical = body.Physical;
        var flags = physical?.Placement ?? BodyPlacementCapabilities.None;
        var ground = flags.HasFlag(BodyPlacementCapabilities.Ground);
        var shape = physical?.Shape?.Observation?.Value;
        var shapeView = shape is null ? null : new PlanetaryShapeView(PlanetaryGeography.InspectionDatum(body.Id, shape), shape.Kind switch
        {
            ReferenceSurfaceKind.SolidSurface => "solid",
            ReferenceSurfaceKind.AtmosphericPressureLevel => "pressureLevel",
            ReferenceSurfaceKind.Photosphere => "photosphere",
            _ => "approximateFigure"
        }, shape.EquatorialRadiusKm, shape.PolarRadiusKm, shape.IntermediateRadiusKm, shape.ReferencePressurePa);
        var orbit = body.Orbit is not { } elements ? null : new PlanetaryOrbitView(body.ParentId, elements.SemiMajorAxisKm,
            elements.Eccentricity, elements.InclinationRadians, elements.LongitudeOfAscendingNodeRadians,
            elements.ArgumentOfPeriapsisRadians, elements.MeanAnomalyAtEpochRadians, elements.EpochTicks, properties.Orbit.PeriodSeconds);
        var environment = physical?.Environment;
        var derived = properties.Derived;
        return new(instanceId, body.Id, body.Name, body.Kind.ToString().ToLowerInvariant(),
            new(ground, ground, flags.HasFlag(BodyPlacementCapabilities.Atmospheric),
                ground, ground, ground, ground, ground), shapeView, orbit,
            [
                Fact("Composition class", physical?.Classification, Humanize),
                Fact("Reference shape", physical?.Shape, DescribeShape),
                Fact("Rotation", physical?.Rotation, DescribeRotation),
                Fact("Spin pole (system XYZ)", physical?.Rotation,
                    value => $"({Number(value.Pole.X)}, {Number(value.Pole.Y)}, {Number(value.Pole.Z)})"),
                Fact("Prime meridian at epoch (system XYZ)", physical?.Rotation,
                    value => $"({Number(value.PrimeMeridianAtEpoch.X)}, {Number(value.PrimeMeridianAtEpoch.Y)}, {Number(value.PrimeMeridianAtEpoch.Z)})"),
                ModelFact("GM", body.GravitationalParameterKm3PerSecond2 > 0 ? body.GravitationalParameterKm3PerSecond2 : null,
                    "km³/s²", "Saved orbital model"),
                ModelFact("Equatorial gravity", derived.EquatorialGravityMetresPerSecondSquared, "m/s²",
                    "Point-mass gravity at the reference equator, without rotation"),
                ModelFact("Equatorial escape speed", derived.EquatorialEscapeSpeedKmPerSecond, "km/s",
                    "Point-mass escape speed at the reference equator"),
                ModelFact("Mass", derived.MassKg, "kg", "Derived from saved GM and the gravitational constant"),
                ModelFact("Mean density", derived.MeanDensityKgPerCubicMetre, "kg/m³", "Derived from reference volume"),
                Fact("Atmosphere", environment?.Atmosphere, Humanize),
                Fact("Atmospheric composition", environment?.AtmosphereComposition, DescribeComposition),
                Fact("Reference pressure", environment?.ReferencePressurePa, value => $"{Number(value)} Pa"),
                Fact("Reference temperature", environment?.ReferenceTemperatureK, value => $"{Number(value)} K"),
                Fact("Bulk composition", environment?.BulkComposition, DescribeComposition),
                Fact("Surface conditions", environment?.Surface, Humanize)
            ]);
    }

    private static PlanetaryFactView Fact<T>(string label, PhysicalValue<T>? value, Func<T, string> format)
    {
        if (value?.Observation is not { } observation)
            return new(label, null, JsonNamingPolicy.CamelCase.ConvertName((value?.Availability ?? PhysicalAvailability.Unknown).ToString()));
        var provenance = observation.Provenance;
        var url = Uri.TryCreate(provenance.Reference, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? provenance.Reference : null;
        var qualification = string.Join(" · ", new[] { Humanize(provenance.Evidence), provenance.Notes,
            url is null ? provenance.Reference : null }.OfType<string>());
        return new(label, format(observation.Value), "known", provenance.Source, url, qualification);
    }

    private static PlanetaryFactView ModelFact(string label, double? value, string unit, string context) =>
        value is { } number ? new(label, $"{Number(number)} {unit}", "known", Context: context)
            : new(label, null, "unavailable");

    private static string DescribeShape(BodyReferenceShape shape)
    {
        var axes = $"equator {Number(shape.EquatorialRadiusKm)} km, pole {Number(shape.PolarRadiusKm)} km";
        if (shape.IntermediateRadiusKm is { } intermediate) axes += $", intermediate {Number(intermediate)} km";
        return shape.ReferencePressurePa is { } pressure
            ? $"{Number(pressure)} Pa pressure level ({axes})"
            : $"{Humanize(shape.Kind)} ({axes})";
    }

    private static string DescribeRotation(BodyRotation rotation)
    {
        if (rotation.AngularRateRadiansPerSecond == 0) return "No rotation in the reference model";
        var hours = Math.Tau / Math.Abs(rotation.AngularRateRadiansPerSecond) / 3600;
        var direction = rotation.AngularRateRadiansPerSecond < 0 ? "Negative spin about the declared pole" : "Positive spin about the declared pole";
        return $"{direction}, {Number(hours)} h period, epoch tick {rotation.EpochTicks.ToString(CultureInfo.InvariantCulture)}";
    }

    private static string DescribeComposition(BodyComposition composition) =>
        $"{string.Join(", ", composition.Constituents.Select(item => $"{item.Species} {Number(item.Fraction * 100)}%"))} ({Humanize(composition.Basis).ToLowerInvariant()})";

    private static string Number(double value) => value.ToString("G9", CultureInfo.InvariantCulture);

    private static string Humanize<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
        return string.Concat(name.Select((letter, i) => i > 0 && char.IsUpper(letter) ? $" {char.ToLowerInvariant(letter)}" : letter.ToString()));
    }
}

public sealed partial class LabSession
{
    public PlanetaryDefinitionView PlanetaryDefinition(string bodyId)
    {
        string instance;
        IPlanetaryBodyQueries catalogue;
        lock (gate)
        {
            instance = instanceId;
            var lab = RequireWorld();
            if (bodyId == PlanetaryGeography.ShowcaseId)
                return PlanetaryDefinitionView.From(instance, lab.Geography.ShowcaseProperties());
            catalogue = lab.PlanetaryBodies;
        }
        return PlanetaryDefinitionView.From(instance, catalogue.GetBodyProperties(bodyId));
    }
}
