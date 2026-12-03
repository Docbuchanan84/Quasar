using System.Collections.Immutable;

namespace Quasar.Simulation;

internal static partial class SolarSystem
{
    private static BodyEnvironment ReferenceEnvironment(string id) => id switch
    {
        Sun => new(
            Atmosphere: AtmosphereKindValue(AtmosphereKind.Atmosphere, "sun"),
            ReferenceTemperatureK: PhysicalValue<double>.Known(5772,
                new("IAU Resolution B3 (2015)", SolarNominalsUrl, PhysicalEvidence.Nominal,
                    "Nominal effective solar temperature.")),
            Surface: PhysicalValue<SurfaceCondition>.NotApplicable),

        "planet-mercury" => Exosphere("mercury", "https://science.nasa.gov/mercury/facts/"),

        "planet-venus" => TerrestrialEnvironment("venus",
            pressurePa: 9_200_000, pressureNotes: "Representative surface pressure.",
            temperatureK: 737, temperatureNotes: "Representative average surface temperature.",
            surface: SurfaceCondition.Rock, compositionNotes: "Rounded major near-surface gases by volume.",
            [new("CO2", .965), new("N2", .035)]),

        Earth => TerrestrialEnvironment("earth",
            pressurePa: 101_400, pressureNotes: "Representative surface pressure, expressed in pascals.",
            temperatureK: 288, temperatureNotes: "Representative average surface temperature.",
            surface: SurfaceCondition.Mixed, compositionNotes: "Major constituents of dry air by volume.",
            [new("N2", .7808), new("O2", .2095), new("Ar", .00934)]) with
        {
            BulkComposition = PhysicalValue<BodyComposition>.Known(
                new(CompositionBasis.MassFraction, [new("Fe", .320), new("O", .297), new("Si", .161), new("Mg", .154)]),
                new("McDonough (2003), Table 5", "https://doi.org/10.1016/B0-08-043751-6/02015-6", PhysicalEvidence.Model,
                    "Selected mass fractions of elements in a model of the whole Earth."))
        },

        "planet-mars" => TerrestrialEnvironment("mars",
            pressurePa: 636, pressureNotes: "Representative pressure at mean radius. Seasonal range approximately 400–870 Pa.",
            temperatureK: 214, temperatureNotes: "Representative average surface temperature.",
            surface: SurfaceCondition.Rock, compositionNotes: "Selected major gases by volume.",
            [new("CO2", .951), new("N2", .0259), new("Ar", .0194), new("O2", .0016), new("CO", .0006)]),

        "planet-jupiter" => GiantEnvironment("jupiter", 165,
            "Rounded major gases by volume. Reported uncertainty approximately two percentage points each.",
            [new("H2", .898), new("He", .102)]),

        "planet-saturn" => GiantEnvironment("saturn", 134,
            "Selected gases by volume. Reported uncertainties: hydrogen and helium ±2.4 percentage points, methane ±2,000 ppm.",
            [new("H2", .963), new("He", .0325), new("CH4", .0045)]),

        "planet-uranus" => GiantEnvironment("uranus", 76,
            "Rounded major gases by volume. Reported hydrogen and helium uncertainties ±3.3 percentage points.",
            [new("H2", .825), new("He", .152), new("CH4", .023)]),

        "planet-neptune" => GiantEnvironment("neptune", 72,
            "Hydrogen and helium by volume, each ±3.2 percentage points. Trace gases and methane omitted from this partial mixture.",
            [new("H2", .8), new("He", .19)]),

        "dwarfplanet-pluto" => new(
            Atmosphere: AtmosphereKindValue(AtmosphereKind.Atmosphere, "pluto"),
            AtmosphereComposition: PhysicalValue<BodyComposition>.Known(
                new(CompositionBasis.MoleFraction, [new("N2", .99), new("CH4", .005), new("CO", .0005)]),
                FactSheet("pluto", "Rounded major constituents as reported for the thin atmosphere.")),
            ReferencePressurePa: PhysicalValue<double>.Known(1.3,
                FactSheet("pluto", "Typical surface estimate of 13 microbar. The atmosphere varies seasonally.")),
            Surface: PhysicalValue<SurfaceCondition>.Known(SurfaceCondition.Ice,
                new("NASA New Horizons", "https://science.nasa.gov/dwarf-planets/pluto/facts/",
                    PhysicalEvidence.Measured, "Volatile ices are present on the surface."))),

        "moon-moon" => Exosphere("moon", "https://science.nasa.gov/moon/lunar-atmosphere/"),

        "moon-titan" => TitanEnvironment(),

        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    private static BodyEnvironment TerrestrialEnvironment(string body, double pressurePa, string pressureNotes,
        double temperatureK, string temperatureNotes, SurfaceCondition surface, string compositionNotes,
        ImmutableArray<CompositionFraction> composition) => new(
            Atmosphere: AtmosphereKindValue(AtmosphereKind.Atmosphere, body),
            AtmosphereComposition: PhysicalValue<BodyComposition>.Known(new(CompositionBasis.VolumeFraction, composition),
                FactSheet(body, compositionNotes)),
            ReferencePressurePa: PhysicalValue<double>.Known(pressurePa, FactSheet(body, pressureNotes)),
            ReferenceTemperatureK: PhysicalValue<double>.Known(temperatureK, FactSheet(body, temperatureNotes)),
            Surface: PhysicalValue<SurfaceCondition>.Known(surface,
                new("NASA Science", "https://science.nasa.gov/learn/basics-of-space-flight/chapter1-2/",
                    PhysicalEvidence.Measured, "Broad description of the solid surface and any surface water.")));

    private static BodyEnvironment GiantEnvironment(string body, double temperatureK, string compositionNotes,
        ImmutableArray<CompositionFraction> composition) => new(
            Atmosphere: AtmosphereKindValue(AtmosphereKind.Atmosphere, body),
            AtmosphereComposition: PhysicalValue<BodyComposition>.Known(new(CompositionBasis.VolumeFraction, composition),
                FactSheet(body, compositionNotes)),
            ReferencePressurePa: PhysicalValue<double>.Known(OneBarPa,
                FactSheet(body, "Conventional reference pressure of the atmospheric reference figure.", PhysicalEvidence.Nominal)),
            ReferenceTemperatureK: PhysicalValue<double>.Known(temperatureK,
                FactSheet(body, "Representative temperature at the 1-bar atmospheric level.")),
            Surface: PhysicalValue<SurfaceCondition>.NotApplicable);

    private static BodyEnvironment Exosphere(string body, string researchUrl) => new(
        Atmosphere: PhysicalValue<AtmosphereKind>.Known(AtmosphereKind.Exosphere,
            new("NASA Science", researchUrl, PhysicalEvidence.Measured, "Tenuous, surface-bounded exosphere.")),
        AtmosphereComposition: PhysicalValue<BodyComposition>.Unavailable,
        ReferencePressurePa: PhysicalValue<double>.Unavailable,
        Surface: PhysicalValue<SurfaceCondition>.Known(SurfaceCondition.Rock,
            FactSheet(body, "Broad description of the exposed rocky surface.", PhysicalEvidence.Measured)));

    private static BodyEnvironment TitanEnvironment()
    {
        const string report = "https://ntrs.nasa.gov/citations/20220016292";
        const string scienceProfile = "https://science.nasa.gov/saturn/moons/titan/facts/";
        const string nasa = "NASA/TM-20220016292";
        return new(
            Atmosphere: PhysicalValue<AtmosphereKind>.Known(AtmosphereKind.Atmosphere,
                new("NASA Science", scienceProfile, PhysicalEvidence.Measured)),
            AtmosphereComposition: PhysicalValue<BodyComposition>.Known(
                new(CompositionBasis.MoleFraction, [new("CH4", .056)]),
                new(nasa, report, PhysicalEvidence.Estimated, "Approximate methane mole fraction near the surface. Nitrogen dominates.")),
            ReferencePressurePa: PhysicalValue<double>.Known(147_000,
                new(nasa, report, PhysicalEvidence.Estimated, "Representative near-surface pressure based on mission measurements.")),
            ReferenceTemperatureK: PhysicalValue<double>.Known(90.6,
                new(nasa, report, PhysicalEvidence.Estimated, "Estimate of average surface temperature.")),
            Surface: PhysicalValue<SurfaceCondition>.Known(SurfaceCondition.RockAndIce,
                new("NASA Science", scienceProfile, PhysicalEvidence.Estimated,
                    "The rigid surface contains water ice with rocks and organics. Local liquid hydrocarbons are present.")));
    }

    private static PhysicalValue<AtmosphereKind> AtmosphereKindValue(AtmosphereKind value, string body) =>
        PhysicalValue<AtmosphereKind>.Known(value, FactSheet(body, "Atmosphere confirmed by observations.", PhysicalEvidence.Measured));

    private static PhysicalProvenance FactSheet(string body, string notes, PhysicalEvidence evidence = PhysicalEvidence.Estimated) =>
        new("NASA NSSDCA Fact Sheets", $"{FactSheetsUrl}{body}fact.html", evidence, notes);
}
