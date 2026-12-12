using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

public sealed record AtmosphericConstituent(string Species, double Fraction,
    [property: JsonConverter(typeof(JsonStringEnumConverter<CompositionBasis>))] CompositionBasis Basis,
    double? PartialPressurePa, double? DensityKgPerCubicMetre);

public sealed record PlanetaryAtmosphereSample(string? Reference, double? HeightFromReferenceKm,
    double? MinimumHeightKm, double? MaximumHeightKm, double? PressurePa, double? TemperatureK,
    double? DensityKgPerCubicMetre, GeographyEvidence Evidence, string? Source, string? Qualification,
    ImmutableArray<AtmosphericConstituent> Constituents);

/// <summary>Representative, bounded, static atmospheric columns for planetary inspection.</summary>
public static class PlanetaryAtmosphere
{
    private const double GasConstant = 8.31446261815324;
    private const double OneBarPa = 100_000;
    private const string GiantSource = "https://pdsatmospheres.nmsu.edu/data_and_services/atmospheres_data/Voyager/rss.html";
    private const string TerrestrialSource = "https://nssdc.gsfc.nasa.gov/planetary/factsheet/";

    internal static IPlanetaryAtmosphereProvider Unavailable { get; } = new ConstantAtmosphereProvider(
        new(null, null, null, null, null, null, null, GeographyEvidence.Unavailable, null, null, []));

    internal static IPlanetaryAtmosphereProvider SolMercury { get; } = new ConstantAtmosphereProvider(
        new(null, null, null, null, null, null, null, GeographyEvidence.NotApplicable,
            "https://science.nasa.gov/mercury/facts/",
            "A surface-bounded exosphere has no collisional atmosphere profile here.", []));

    internal static IPlanetaryAtmosphereProvider SolLuna { get; } = new ConstantAtmosphereProvider(
        new(null, null, null, null, null, null, null, GeographyEvidence.NotApplicable,
            "https://science.nasa.gov/moon/facts/",
            "The Moon has a tenuous exosphere and no collisional atmospheric column.", []));

    internal static IPlanetaryAtmosphereProvider SolJupiter { get; } = new ColumnAtmosphereProvider(
        Giant(165, 112, 24.79, 0.00222),
        new(CompositionBasis.MoleFraction, [new("H2", 0.898), new("He", 0.102)]),
        isTerrestrial: false, usesDatumOffset: false);

    internal static IPlanetaryAtmosphereProvider SolSaturn { get; } = new ColumnAtmosphereProvider(
        Giant(134, 84, 10.44, 0.00215),
        new(CompositionBasis.MoleFraction, [new("H2", 0.963), new("He", 0.0325), new("CH4", 0.0045)]),
        isTerrestrial: false, usesDatumOffset: false);

    internal static IPlanetaryAtmosphereProvider SolUranus { get; } = new ColumnAtmosphereProvider(
        Giant(76, 53, 8.87, 0.00264),
        new(CompositionBasis.MoleFraction, [new("H2", 0.825), new("He", 0.152), new("CH4", 0.023)]),
        isTerrestrial: false, usesDatumOffset: false);

    internal static IPlanetaryAtmosphereProvider SolNeptune { get; } = new ColumnAtmosphereProvider(
        Giant(72, 53, 11.15, 0.00265),
        new(CompositionBasis.MoleFraction, [new("H2", 0.8), new("He", 0.19)]),
        isTerrestrial: false, usesDatumOffset: false);

    internal static IPlanetaryAtmosphereProvider SolEarth { get; } = new ColumnAtmosphereProvider(
        new("Mean sea level (EGM2008 when available)", -1, 20, 288.15, 101_325,
            9.80665, 0.0289644, -6.5, 11, TerrestrialSource,
            "Representative dry-air column. The lapse rate becomes isothermal above 11 km."),
        new(CompositionBasis.MoleFraction, [new("N2", 0.7808), new("O2", 0.2095), new("Ar", 0.00934)]),
        isTerrestrial: true, usesDatumOffset: true);

    internal static IPlanetaryAtmosphereProvider SolMars { get; } = new ColumnAtmosphereProvider(
        new("Reference areoid when available", -10, 30, 214, 636, 3.71, 0.04334, 0, 30,
            TerrestrialSource, "Isothermal, representative mean-radius model. Local and seasonal variation is unresolved."),
        new(CompositionBasis.MoleFraction, [new("CO2", 0.951), new("N2", 0.0259), new("Ar", 0.0194)]),
        isTerrestrial: true, usesDatumOffset: true);

    internal static IPlanetaryAtmosphereProvider SolVenus { get; } = new ColumnAtmosphereProvider(
        new("Mean reference radius", -5, 45, 737, 9_200_000, 8.87, 0.04345, -8, 45,
            TerrestrialSource, "Representative lower atmosphere. Density uses the ideal-gas approximation."),
        new(CompositionBasis.MoleFraction, [new("CO2", 0.965), new("N2", 0.035)]),
        isTerrestrial: true, usesDatumOffset: false);

    public static PlanetaryAtmosphereSample At(string bodyId, GeodeticPosition location, GeographySurface surface,
        BodyEnvironment? reference = null)
    {
        var recipe = AuthoredPlanetaryEnvironmentRegistry.Default.ResolveLegacy(bodyId);
        return recipe.Atmosphere.Sample(location, surface, reference, recipe.Hydrology);
    }

    private static Column Giant(double atOneBarK, double atTenthBarK, double gravity, double molarMass)
    {
        // Temperatures at 1 and 0.1 bar are representative rounded occultation/fact-sheet values.
        // Below 1 bar, use a bounded ideal diatomic adiabat through 2 bar.
        var deepTemperature = atOneBarK * Math.Pow(2, 2d / 7);
        var minKm = HeightForPressureRatio(2, atOneBarK, deepTemperature, gravity, molarMass);
        var maxKm = HeightForPressureRatio(0.1, atOneBarK, atTenthBarK, gravity, molarMass);
        return new("1 bar", minKm, maxKm, atOneBarK, OneBarPa, gravity, molarMass,
            (atTenthBarK - atOneBarK) / maxKm, maxKm, GiantSource,
            "Representative 0.1–2 bar column with rounded Voyager temperatures and a shallow model below 1 bar.",
            (deepTemperature - atOneBarK) / minKm);
    }

    private static double HeightForPressureRatio(double pressureRatio, double atReferenceK, double atLimitK,
        double gravity, double molarMass)
    {
        var logarithmicMean = (atLimitK - atReferenceK) / Math.Log(atLimitK / atReferenceK);
        return -GasConstant * logarithmicMean * Math.Log(pressureRatio) / (1_000 * gravity * molarMass);
    }

    private static double? MolarMass(string species) => species switch
    {
        "H2" => 0.002016,
        "He" => 0.004003,
        "CH4" => 0.016043,
        "N2" or "CO" => 0.02801,
        "O2" => 0.031998,
        "Ar" => 0.039948,
        "CO2" => 0.04401,
        _ => null,
    };

    private sealed class ConstantAtmosphereProvider(PlanetaryAtmosphereSample sample) : IPlanetaryAtmosphereProvider
    {
        public PlanetaryAtmosphereSample Sample(GeodeticPosition location, GeographySurface surface,
            BodyEnvironment? reference, IPlanetaryHydrologyProvider hydrology) => sample;
    }

    private sealed class ColumnAtmosphereProvider(Column profile, BodyComposition defaultComposition,
        bool isTerrestrial, bool usesDatumOffset) : IPlanetaryAtmosphereProvider
    {
        public PlanetaryAtmosphereSample Sample(GeodeticPosition location, GeographySurface surface,
            BodyEnvironment? reference, IPlanetaryHydrologyProvider hydrology)
        {
            location = PlanetaryCoordinates.Normalize(location);
            var heightKm = location.HeightKm;
            var qualification = profile.Qualification;
            if (usesDatumOffset)
            {
                if (surface.NamedElevationKm is { } named && surface.EllipsoidHeightKm is { } ellipsoid)
                    heightKm -= ellipsoid - named;
                else
                    qualification += " Ellipsoid height approximates the reference datum at this point.";
            }

            var belowGround = isTerrestrial && surface.EllipsoidHeightKm is { } groundHeight && location.HeightKm < groundHeight;
            var belowWater = isTerrestrial && hydrology.Sample(location, surface).LiquidSurfaceHeightKm is { } waterHeight
                && location.HeightKm < waterHeight;
            if (belowGround || belowWater || heightKm < profile.MinimumHeightKm - 1e-10 || heightKm > profile.MaximumHeightKm + 1e-10)
                return new(profile.Reference, heightKm, profile.MinimumHeightKm, profile.MaximumHeightKm, null, null, null,
                    belowGround || belowWater ? GeographyEvidence.NotApplicable : GeographyEvidence.Unavailable, profile.Source,
                    belowGround ? "The requested point is below the solid surface."
                    : belowWater ? "The requested point is below the liquid surface." : "Outside the supported profile.", []);

            var (pressure, temperature) = profile.ValuesAt(heightKm);
            var density = pressure * profile.MolarMass / (GasConstant * temperature);
            var composition = reference?.AtmosphereComposition?.Observation?.Value ?? defaultComposition;
            var species = ImmutableArray.CreateBuilder<AtmosphericConstituent>();
            foreach (var component in composition.Constituents)
            {
                double? partialPressure = composition.Basis is CompositionBasis.MoleFraction or CompositionBasis.VolumeFraction
                    ? pressure * component.Fraction : null;
                var molarMass = MolarMass(component.Species);
                var componentDensity = composition.Basis == CompositionBasis.MassFraction
                    ? density * component.Fraction : partialPressure * molarMass / (GasConstant * temperature);
                species.Add(new(component.Species, component.Fraction, composition.Basis, partialPressure, componentDensity));
            }

            return new(profile.Reference, heightKm, profile.MinimumHeightKm, profile.MaximumHeightKm,
                pressure, temperature, density, GeographyEvidence.Modelled, profile.Source, qualification, species.ToImmutable());
        }
    }

    private sealed record Column(string Reference, double MinimumHeightKm, double MaximumHeightKm, double ReferenceTemperatureK,
        double ReferencePressurePa, double Gravity, double MolarMass, double LapseKPerKm, double IsothermalAboveKm,
        string Source, string Qualification, double? BelowReferenceLapseKPerKm = null)
    {
        public (double PressurePa, double TemperatureK) ValuesAt(double heightKm)
        {
            var lapse = heightKm < 0 ? BelowReferenceLapseKPerKm ?? LapseKPerKm : LapseKPerKm;
            var variableTemperatureHeight = Math.Min(heightKm, IsothermalAboveKm);
            var temperature = ReferenceTemperatureK + lapse * variableTemperatureHeight;
            var hydrostaticFactor = 1_000 * Gravity * MolarMass / GasConstant;
            var logPressureRatio = lapse != 0
                ? -hydrostaticFactor * Math.Log(temperature / ReferenceTemperatureK) / lapse
                : -hydrostaticFactor * variableTemperatureHeight / ReferenceTemperatureK;
            logPressureRatio -= hydrostaticFactor * (heightKm - variableTemperatureHeight) / temperature;
            return (ReferencePressurePa * Math.Exp(logPressureRatio), temperature);
        }
    }
}
