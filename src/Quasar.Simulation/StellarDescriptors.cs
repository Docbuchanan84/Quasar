using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

[JsonConverter(typeof(JsonStringEnumConverter<SpectralClassLetter>))]
public enum SpectralClassLetter { A, F, G, K, M }

/// <summary>Bounded single main-sequence stellar descriptor feeding system formation and catalogues.</summary>
public sealed record StellarDescriptor(
    SystemId SystemId,
    ScopedBodyId BodyId,
    string Name,
    bool IsAuthored,
    double MassSolar,
    double RadiusSolar,
    double LuminositySolar,
    double EffectiveTemperatureK,
    double AgeGyr,
    double MetallicityFeH,
    double MainSequenceLifetimeGyr,
    SpectralClassLetter SpectralLetter,
    int SpectralSubtype,
    string SpectralClass,
    double GravitationalParameterKm3PerSecond2,
    double RadiusKm,
    double SnowLineAu,
    double FluxReferenceInnerAu,
    double FluxReferenceOuterAu,
    string Provenance);

public sealed record StellarPopulationSummary(
    int TotalStars,
    int ClassA,
    int ClassF,
    int ClassG,
    int ClassK,
    int ClassM,
    double MinMassSolar,
    double MedianMassSolar,
    double MaxMassSolar);

/// <summary>
/// Deterministic single main-sequence stellar descriptor generator (stage: stellar-descriptors v1).
/// Uses a bounded two-segment Kroupa IMF conditioned on main-sequence survival at the system age,
/// piecewise empirical mass-luminosity and mass-radius calibrations, and exact Stefan-Boltzmann closure.
/// </summary>
public sealed class StellarGenerator
{
    public const string StageName = "stellar-descriptors";
    public const uint StageVersion = 1;

    public const double MinMassSolar = 0.08;
    public const double KroupaBreakMassSolar = 0.50;
    public const double MaxMassSolar = 2.50;

    public const double SolarGmKm3PerSecond2 = 1.32712440018e11;
    public const double SolarRadiusKm = 695_700.0;
    public const double SolarEffectiveTemperatureK = 5772.0; // IAU 2015 nominal
    public const double SolarLuminosityWatts = 3.828e26; // IAU 2015 nominal
    public const double StefanBoltzmannSi = 5.670374419e-8;
    public const double SolarMainSequenceLifetimeGyr = 10.0;

    private const double LowMassLuminosityBreak = 0.43;
    private static readonly double MidMassLuminosityExponent =
        Math.Log(1.0 / (0.23 * Math.Pow(LowMassLuminosityBreak, 2.3))) / Math.Log(1.0 / LowMassLuminosityBreak);

    public static StellarDescriptor AuthoredSol { get; } = new(
        SystemId.Authored("sol"),
        new(SystemId.Authored("sol"), SolarSystem.Sun),
        "Sun",
        IsAuthored: true,
        MassSolar: 1.0,
        RadiusSolar: 1.0,
        LuminositySolar: 1.0,
        EffectiveTemperatureK: SolarEffectiveTemperatureK,
        AgeGyr: 4.6,
        MetallicityFeH: 0.0,
        MainSequenceLifetimeGyr: SolarMainSequenceLifetimeGyr,
        SpectralLetter: SpectralClassLetter.G,
        SpectralSubtype: 2,
        SpectralClass: "G2V",
        GravitationalParameterKm3PerSecond2: SolarGmKm3PerSecond2,
        RadiusKm: SolarRadiusKm,
        SnowLineAu: 2.7,
        FluxReferenceInnerAu: Math.Sqrt(1.0 / 1.1),
        FluxReferenceOuterAu: Math.Sqrt(1.0 / 0.53),
        Provenance: "IAU 2015 nominal solar constants and JPL Sol fixture");

    public StellarGenerator(UniverseManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        manifest.RequireStage(StageName, StageVersion);
        Manifest = manifest;
    }

    public UniverseManifest Manifest { get; }

    public StellarDescriptor Generate(SystemSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        if (summary.IsAuthored && summary.Id == AuthoredSol.SystemId)
            return AuthoredSol;

        var ageGyr = Math.Clamp(summary.RegionalAgeGyr, 0.1, 13.0);
        var feH = Math.Clamp(summary.RegionalMetallicityFeH, -1.0, 0.5);
        var rng = Manifest.RandomFor(summary.Id, StageName, "primary-star");

        var maxSurvivingMass = MaxSurvivingMassSolar(ageGyr, feH);
        var massSolar = SampleTruncatedKroupaMass(rng.UnitInterval(0), maxSurvivingMass);
        var (radiusSolar, luminositySolar, temperatureK, lifetimeGyr) = EvaluateMainSequence(massSolar, feH);
        var (letter, subtype) = ClassifySpectral(temperatureK);
        var bodyId = Manifest.BodyIdAt(new(summary.Id, "star", 0));

        return new(
            summary.Id,
            bodyId,
            summary.DisplayName + " A",
            IsAuthored: false,
            MassSolar: massSolar,
            RadiusSolar: radiusSolar,
            LuminositySolar: luminositySolar,
            EffectiveTemperatureK: temperatureK,
            AgeGyr: ageGyr,
            MetallicityFeH: feH,
            MainSequenceLifetimeGyr: lifetimeGyr,
            SpectralLetter: letter,
            SpectralSubtype: subtype,
            SpectralClass: FormattableString.Invariant($"{letter}{subtype}V"),
            GravitationalParameterKm3PerSecond2: massSolar * SolarGmKm3PerSecond2,
            RadiusKm: radiusSolar * SolarRadiusKm,
            SnowLineAu: 2.7 * Math.Sqrt(luminositySolar),
            FluxReferenceInnerAu: Math.Sqrt(luminositySolar / 1.1),
            FluxReferenceOuterAu: Math.Sqrt(luminositySolar / 0.53),
            Provenance: "Quasar main-sequence piecewise calibration v1 (Kroupa IMF, Stefan-Boltzmann closure)");
    }

    /// <summary>Evaluate bounded main-sequence radius, luminosity, Stefan-Boltzmann temperature, and lifetime.</summary>
    public static (double RadiusSolar, double LuminositySolar, double EffectiveTemperatureK, double LifetimeGyr)
        EvaluateMainSequence(double massSolar, double metallicityFeH)
    {
        if (!double.IsFinite(massSolar) || massSolar < MinMassSolar - 1e-12 || massSolar > MaxMassSolar + 1e-12)
            throw new ArgumentOutOfRangeException(nameof(massSolar),
                $"Mass must lie within [{MinMassSolar}, {MaxMassSolar}] solar masses.");
        if (!double.IsFinite(metallicityFeH) || metallicityFeH < -1.5 || metallicityFeH > 1.0)
            throw new ArgumentOutOfRangeException(nameof(metallicityFeH), "Metallicity [Fe/H] must lie within [-1.5, 1.0].");

        var m = Math.Clamp(massSolar, MinMassSolar, MaxMassSolar);
        var baseLuminosity = m <= LowMassLuminosityBreak
            ? 0.23 * Math.Pow(m, 2.3)
            : m <= 1.0
                ? Math.Pow(m, MidMassLuminosityExponent)
                : Math.Pow(m, 3.8);

        var baseRadius = m <= 1.0 ? Math.Pow(m, 0.80) : Math.Pow(m, 0.60);

        // Mild bounded metallicity shifts (zero at [Fe/H] = 0): metal-poor stars are slightly hotter/brighter.
        var lumShiftDex = Math.Clamp(-0.15 * metallicityFeH, -0.25, 0.25);
        var radShiftDex = Math.Clamp(0.04 * metallicityFeH, -0.06, 0.06);
        var luminositySolar = baseLuminosity * Math.Pow(10.0, lumShiftDex);
        var radiusSolar = baseRadius * Math.Pow(10.0, radShiftDex);

        // Exact Stefan-Boltzmann closure anchored to IAU nominal solar luminosity and radius.
        var radiusMetres = radiusSolar * SolarRadiusKm * 1_000.0;
        var luminosityWatts = luminositySolar * SolarLuminosityWatts;
        var temperatureK = Math.Pow(luminosityWatts / (4.0 * Math.PI * radiusMetres * radiusMetres * StefanBoltzmannSi), 0.25);
        var lifetimeGyr = Math.Clamp(SolarMainSequenceLifetimeGyr * (m / luminositySolar), 0.05, 1000.0);
        return (radiusSolar, luminositySolar, temperatureK, lifetimeGyr);
    }

    /// <summary>Highest main-sequence mass in [MinMassSolar, MaxMassSolar] whose lifetime is at least ageGyr.</summary>
    public static double MaxSurvivingMassSolar(double ageGyr, double metallicityFeH)
    {
        if (EvaluateMainSequence(MaxMassSolar, metallicityFeH).LifetimeGyr >= ageGyr)
            return MaxMassSolar;
        if (EvaluateMainSequence(MinMassSolar, metallicityFeH).LifetimeGyr < ageGyr)
            return MinMassSolar;

        var low = MinMassSolar;
        var high = MaxMassSolar;
        for (var i = 0; i < 48; i++)
        {
            var mid = 0.5 * (low + high);
            if (EvaluateMainSequence(mid, metallicityFeH).LifetimeGyr >= ageGyr)
                low = mid;
            else
                high = mid;
        }
        return low;
    }

    /// <summary>Inverse-CDF draw from the two-segment Kroupa IMF truncated to [MinMassSolar, upperMassSolar].</summary>
    public static double SampleTruncatedKroupaMass(double unitDraw, double upperMassSolar)
    {
        var u = Math.Clamp(unitDraw, 0.0, 1.0 - 1e-15);
        var upper = Math.Clamp(upperMassSolar, MinMassSolar, MaxMassSolar);
        if (upper <= MinMassSolar + 1e-12)
            return MinMassSolar;

        const double alpha1 = 1.3;
        const double alpha2 = 2.3;
        const double p1 = 1.0 - alpha1; // -0.3
        const double p2 = 1.0 - alpha2; // -1.3

        var seg1High = Math.Min(upper, KroupaBreakMassSolar);
        var area1 = (Math.Pow(seg1High, p1) - Math.Pow(MinMassSolar, p1)) / p1;
        var area2 = 0.0;
        // Scale factor k makes the PDF continuous at KroupaBreakMassSolar: m^-1.3 == k * m^-2.3 => k = m_break.
        if (upper > KroupaBreakMassSolar)
            area2 = KroupaBreakMassSolar * (Math.Pow(upper, p2) - Math.Pow(KroupaBreakMassSolar, p2)) / p2;

        var target = u * (area1 + area2);
        if (target <= area1 || area2 <= 0)
        {
            var term = Math.Pow(MinMassSolar, p1) + target * p1;
            return Math.Clamp(Math.Pow(term, 1.0 / p1), MinMassSolar, seg1High);
        }

        var rem = (target - area1) / KroupaBreakMassSolar;
        var term2 = Math.Pow(KroupaBreakMassSolar, p2) + rem * p2;
        return Math.Clamp(Math.Pow(term2, 1.0 / p2), KroupaBreakMassSolar, upper);
    }

    public static (SpectralClassLetter Letter, int Subtype) ClassifySpectral(double effectiveTemperatureK)
    {
        if (effectiveTemperatureK >= 7500.0)
            return (SpectralClassLetter.A, SubtypeFromBand(effectiveTemperatureK, 7500.0, 10_000.0));
        if (effectiveTemperatureK >= 6000.0)
            return (SpectralClassLetter.F, SubtypeFromBand(effectiveTemperatureK, 6000.0, 7500.0));
        if (effectiveTemperatureK >= 5200.0)
            return (SpectralClassLetter.G, SubtypeFromBand(effectiveTemperatureK, 5200.0, 6000.0));
        if (effectiveTemperatureK >= 3700.0)
            return (SpectralClassLetter.K, SubtypeFromBand(effectiveTemperatureK, 3700.0, 5200.0));
        return (SpectralClassLetter.M, SubtypeFromBand(effectiveTemperatureK, 2300.0, 3700.0));
    }

    public StellarPopulationSummary SummarizePopulation(IEnumerable<SystemSummary> systems)
    {
        var masses = new List<double>();
        int a = 0, f = 0, g = 0, k = 0, m = 0;
        foreach (var summary in systems)
        {
            var star = Generate(summary);
            masses.Add(star.MassSolar);
            switch (star.SpectralLetter)
            {
                case SpectralClassLetter.A: a++; break;
                case SpectralClassLetter.F: f++; break;
                case SpectralClassLetter.G: g++; break;
                case SpectralClassLetter.K: k++; break;
                case SpectralClassLetter.M: m++; break;
            }
        }
        if (masses.Count == 0)
            return new(0, 0, 0, 0, 0, 0, 0, 0, 0);
        masses.Sort();
        var median = masses[masses.Count / 2];
        return new(masses.Count, a, f, g, k, m, masses[0], median, masses[^1]);
    }

    private static int SubtypeFromBand(double temperatureK, double lowK, double highK)
    {
        var fraction = Math.Clamp((highK - temperatureK) / (highK - lowK), 0.0, 0.999999);
        return Math.Clamp((int)Math.Floor(fraction * 10.0), 0, 9);
    }
}
