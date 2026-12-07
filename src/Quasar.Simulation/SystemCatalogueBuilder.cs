using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

[JsonConverter(typeof(JsonStringEnumConverter<PlanetaryEnvironmentClass>))]
public enum PlanetaryEnvironmentClass
{
    AirlessRocky,
    DryTerrestrial,
    WetTerrestrial,
    FrozenWorld,
    SubNeptuneEnvelope,
    IceGiantAtmosphere,
    GasGiantAtmosphere,
}

/// <summary>Unified physical and environmental descriptor derived once per generated body.</summary>
public sealed record PlanetaryGenerationDescriptor(
    ScopedBodyId BodyId,
    string LocalId,
    string Name,
    PlanetFormationFamily Family,
    PlanetaryEnvironmentClass EnvironmentClass,
    double MassEarth,
    double MassKg,
    double GravitationalParameterKm3PerSecond2,
    double EquatorialRadiusKm,
    double PolarRadiusKm,
    double MeanDensityKgPerCubicMetre,
    double SurfaceGravityMetresPerSecondSquared,
    double EscapeSpeedKmPerSecond,
    double OrbitMeanFluxSolar,
    double BondAlbedo,
    double EquilibriumTemperatureK,
    double? EstimatedSurfaceTemperatureK,
    double VolatileFraction,
    double CoreMassFraction,
    double? SurfacePressurePa,
    double RotationPeriodHours,
    double ObliquityDegrees,
    bool TidallyLocked,
    BodyPhysicalDefinition Physical);

/// <summary>Finalized, validated star system catalogue ready for ephemeris, geography, and campaign contexts.</summary>
public sealed record GeneratedSystemCatalogue(
    SystemSummary Summary,
    StellarDescriptor Star,
    SystemDefinition Definition,
    ImmutableDictionary<string, PlanetaryGenerationDescriptor> Descriptors,
    ImmutableArray<AggregateSmallBodyField> SmallBodyFields,
    int RejectedByFinalValidation);

/// <summary>
/// Derives unified mass/radius/GM/shape/rotation/environment descriptors and finalizes validated
/// SystemDefinition + CelestialPositionService catalogues (stage: system-catalogues v1).
/// </summary>
public sealed class SystemCatalogueBuilder
{
    public const string StageName = "system-catalogues";
    public const uint StageVersion = 1;
    public const double EarthMassKg = 5.972168e24;
    public const double EarthRadiusKm = 6_371.0;
    public const double GravitationalConstantKm3PerKgS2 = 6.67430e-20;
    public const double EarthGmKm3PerSecond2 = EarthMassKg * GravitationalConstantKm3PerKgS2;
    public const double OneBarPa = 100_000.0;
    private const double SolarFluxZeroAlbedoEqTempK = 278.5;

    private static readonly PhysicalProvenance ModelProvenance =
        new("Quasar procedural body physics v1", "system-catalogues-v1", PhysicalEvidence.Model);

    private readonly StellarGenerator stellarGenerator;
    private readonly SystemFormationGenerator formationGenerator;

    public SystemCatalogueBuilder(UniverseManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        manifest.RequireStage(StageName, StageVersion);
        Manifest = manifest;
        stellarGenerator = new(manifest);
        formationGenerator = new(manifest);
    }

    public UniverseManifest Manifest { get; }

    private static readonly ImmutableArray<AggregateSmallBodyField> SolSmallBodyFields =
    [
        new(new(SystemId.Authored("sol"), "belt-main"), 0, "Main Asteroid Belt", SmallBodyFieldKind.RockyBelt,
            2.10, 3.30, 0.14, 0.0005, 0.04, "Authored Sol Main Asteroid Belt"),
        new(new(SystemId.Authored("sol"), "belt-kuiper"), 1, "Kuiper Belt", SmallBodyFieldKind.KuiperBelt,
            30.0, 50.0, 0.22, 0.02, 0.65, "Authored Sol Kuiper Belt"),
    ];

    public GeneratedSystemCatalogue Build(SystemSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        if (summary.IsAuthored && summary.Id == SystemId.Authored("sol"))
        {
            var (sol, solDescriptors) = SolBodyDescriptorCatalog.BuildSeededSol(AuthoredSystems.CreateSol());
            return new(summary, StellarGenerator.AuthoredSol, sol,
                solDescriptors, SolSmallBodyFields, 0);
        }

        var star = stellarGenerator.Generate(summary);
        var blueprint = formationGenerator.Generate(star);
        return Finalize(summary, blueprint);
    }

    public GeneratedSystemCatalogue Finalize(SystemSummary summary, SystemFormationBlueprint blueprint)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(blueprint);

        var star = blueprint.Star;
        var bodies = new List<CelestialBody>();
        var descriptors = ImmutableDictionary.CreateBuilder<string, PlanetaryGenerationDescriptor>(StringComparer.Ordinal);
        var rejected = 0;

        var starPhysical = new BodyPhysicalDefinition(
            Classification: PhysicalValue<BodyCompositionClass>.Known(BodyCompositionClass.Stellar, ModelProvenance),
            Shape: PhysicalValue<BodyReferenceShape>.Known(
                new(star.RadiusKm, star.RadiusKm, ReferenceSurfaceKind.Photosphere), ModelProvenance),
            Environment: new(
                ReferenceTemperatureK: PhysicalValue<double>.Known(star.EffectiveTemperatureK, ModelProvenance),
                Surface: PhysicalValue<SurfaceCondition>.Known(SurfaceCondition.Plasma, ModelProvenance)));

        bodies.Add(new(star.BodyId.LocalId, star.Name, CelestialBodyKind.Star,
            star.GravitationalParameterKm3PerSecond2, ParentId: null, Orbit: null,
            RadiusKm: star.RadiusKm, Physical: starPhysical));

        foreach (var planet in blueprint.Planets)
        {
            var planetFlux = MeanOrbitFluxSolar(star.LuminositySolar, planet.SemiMajorAxisAu, planet.Eccentricity);
            var planetDesc = DeriveDescriptor(planet.Id, planet.Name, planet.Family, planet.MassEarth,
                planet.CoreMassFraction, planet.VolatileFraction, planetFlux, planet.SemiMajorAxisAu,
                star.MassSolar, isMoon: false);

            var aKm = planet.SemiMajorAxisAu * SystemFormationGenerator.KilometresPerAu;
            var periapsisKm = aKm * (1.0 - planet.Eccentricity);
            if (periapsisKm <= 3.0 * (star.RadiusKm + planetDesc.EquatorialRadiusKm))
            {
                rejected++;
                continue;
            }

            var planetOrbit = new KeplerianOrbit(aKm, planet.Eccentricity, planet.InclinationRadians,
                planet.LongitudeOfAscendingNodeRadians, planet.ArgumentOfPeriapsisRadians,
                planet.MeanAnomalyAtEpochRadians, Manifest.GenerationEpochTicks);

            bodies.Add(new(planet.Id.LocalId, planet.Name, CelestialBodyKind.Planet,
                planetDesc.GravitationalParameterKm3PerSecond2, ParentId: star.BodyId.LocalId,
                Orbit: planetOrbit, RadiusKm: planetDesc.EquatorialRadiusKm, Physical: planetDesc.Physical));
            descriptors.Add(planet.Id.LocalId, planetDesc);

            var hillKm = periapsisKm * Math.Cbrt(planetDesc.GravitationalParameterKm3PerSecond2
                / (3.0 * star.GravitationalParameterKm3PerSecond2));

            foreach (var moon in planet.Moons)
            {
                var moonDesc = DeriveDescriptor(moon.Id, $"{planet.Name} {moon.Name}", moon.Family,
                    moon.MassEarth, coreMassFraction: 0.22, moon.VolatileFraction, planetFlux,
                    planet.SemiMajorAxisAu, star.MassSolar, isMoon: true);

                var moonPeriKm = moon.SemiMajorAxisKm * (1.0 - moon.Eccentricity);
                var moonApoKm = moon.SemiMajorAxisKm * (1.0 + moon.Eccentricity);
                var rocheLimitKm = 2.44 * planetDesc.EquatorialRadiusKm + moonDesc.EquatorialRadiusKm;
                if (moonPeriKm <= rocheLimitKm || moonApoKm >= 0.45 * hillKm)
                {
                    rejected++;
                    continue;
                }

                var moonOrbit = new KeplerianOrbit(moon.SemiMajorAxisKm, moon.Eccentricity, moon.InclinationRadians,
                    moon.LongitudeOfAscendingNodeRadians, moon.ArgumentOfPeriapsisRadians,
                    moon.MeanAnomalyAtEpochRadians, Manifest.GenerationEpochTicks);

                bodies.Add(new(moon.Id.LocalId, moonDesc.Name, CelestialBodyKind.Moon,
                    moonDesc.GravitationalParameterKm3PerSecond2, ParentId: planet.Id.LocalId,
                    Orbit: moonOrbit, RadiusKm: moonDesc.EquatorialRadiusKm, Physical: moonDesc.Physical));
                descriptors.Add(moon.Id.LocalId, moonDesc);
            }
        }

        var catalogue = new CelestialPositionService(bodies);
        var frame = SystemReferenceFrame.Aligned(summary.Anchor, epochTicks: Manifest.GenerationEpochTicks);
        var definition = new SystemDefinition(summary.Id, catalogue, star.BodyId.LocalId, frame,
            FormattableString.Invariant($"epoch-ticks:{Manifest.GenerationEpochTicks}"));
        return new(summary, star, definition, descriptors.ToImmutable(), blueprint.SmallBodyFields, rejected);
    }

    /// <summary>Exact elliptic-orbit time-mean stellar flux in solar constants.</summary>
    public static double MeanOrbitFluxSolar(double luminositySolar, double semiMajorAxisAu, double eccentricity)
    {
        if (luminositySolar <= 0 || semiMajorAxisAu <= 0 || eccentricity is < 0 or >= 1)
            throw new ArgumentOutOfRangeException(nameof(semiMajorAxisAu));
        return luminositySolar / (semiMajorAxisAu * semiMajorAxisAu * Math.Sqrt(1.0 - eccentricity * eccentricity));
    }

    public static double EquilibriumTemperatureK(double orbitMeanFluxSolar, double bondAlbedo) =>
        SolarFluxZeroAlbedoEqTempK * Math.Pow(Math.Max(1e-12, orbitMeanFluxSolar * (1.0 - Math.Clamp(bondAlbedo, 0.0, 0.95))), 0.25);

    /// <summary>Single mass/radius/GM/density/gravity/escape pipeline with distinct composition domains.</summary>
    public static (double MassKg, double GmKm3PerSecond2, double EquatorialRadiusKm, double PolarRadiusKm,
        double MeanDensityKgPerCubicMetre, double SurfaceGravityMPerS2, double EscapeSpeedKmPerSecond)
        DerivePhysicalMetrics(PlanetFormationFamily family, double massEarth, double coreMassFraction, double volatileFraction)
    {
        if (!double.IsFinite(massEarth) || massEarth <= 0)
            throw new ArgumentOutOfRangeException(nameof(massEarth));

        var cmf = Math.Clamp(coreMassFraction, 0.05, 0.50);
        var vol = Math.Clamp(volatileFraction, 0.0, 0.90);

        double radiusEarth = family switch
        {
            PlanetFormationFamily.Terrestrial or PlanetFormationFamily.SuperEarth =>
                // Zeng-like rocky scaling within solid-planet domain.
                (1.07 - 0.21 * cmf) * Math.Pow(Math.Clamp(massEarth, 1e-6, 12.0), 0.27),
            PlanetFormationFamily.IceWorld =>
                (1.26 + 0.16 * vol) * Math.Pow(Math.Clamp(massEarth, 1e-6, 10.0), 0.275),
            PlanetFormationFamily.SubNeptune =>
                Math.Clamp(1.65 * Math.Pow(Math.Clamp(massEarth, 1.5, 20.0), 0.30), 1.7, 4.4),
            PlanetFormationFamily.IceGiant =>
                Math.Clamp(3.88 * Math.Pow(Math.Clamp(massEarth, 6.0, 45.0) / 17.15, 0.28), 2.8, 6.5),
            PlanetFormationFamily.GasGiant =>
                Math.Clamp(11.2 * Math.Pow(Math.Clamp(massEarth, 25.0, 1500.0) / 317.8, 0.04), 8.0, 13.5),
            _ => throw new ArgumentOutOfRangeException(nameof(family)),
        };

        var flattening = family switch
        {
            PlanetFormationFamily.GasGiant => 0.055,
            PlanetFormationFamily.IceGiant => 0.022,
            PlanetFormationFamily.SubNeptune => 0.012,
            _ => 0.003,
        };

        var massKg = massEarth * EarthMassKg;
        var gm = massKg * GravitationalConstantKm3PerKgS2;
        var eqKm = radiusEarth * EarthRadiusKm;
        var polKm = eqKm * (1.0 - flattening);
        var volumeCubicMetres = 4.0 / 3.0 * Math.PI * eqKm * eqKm * polKm * 1e9;
        var density = massKg / volumeCubicMetres;
        var gravity = gm * 1_000.0 / (eqKm * eqKm); // km^3/s^2 -> m/s^2: *1e9 / (eqKm*1e3)^2 = *1e3 / eqKm^2
        var escape = Math.Sqrt(2.0 * gm / eqKm);
        return (massKg, gm, eqKm, polKm, density, gravity, escape);
    }

    private PlanetaryGenerationDescriptor DeriveDescriptor(ScopedBodyId bodyId, string name,
        PlanetFormationFamily family, double massEarth, double coreMassFraction, double volatileFraction,
        double orbitMeanFluxSolar, double orbitAu, double starMassSolar, bool isMoon)
    {
        var rng = Manifest.RandomFor(bodyId, StageName, "body-physics");
        var metrics = DerivePhysicalMetrics(family, massEarth, coreMassFraction, volatileFraction);

        var isPressureLevel = family is PlanetFormationFamily.GasGiant or PlanetFormationFamily.IceGiant or PlanetFormationFamily.SubNeptune;
        var albedo = family switch
        {
            PlanetFormationFamily.GasGiant => 0.32 + 0.20 * rng.UnitInterval(0),
            PlanetFormationFamily.IceGiant => 0.28 + 0.16 * rng.UnitInterval(0),
            PlanetFormationFamily.SubNeptune => 0.25 + 0.20 * rng.UnitInterval(0),
            PlanetFormationFamily.IceWorld => 0.40 + 0.35 * rng.UnitInterval(0),
            _ => 0.12 + 0.24 * rng.UnitInterval(0),
        };
        var tEq = EquilibriumTemperatureK(orbitMeanFluxSolar, albedo);

        var tidallyLocked = !isMoon && orbitAu < 0.25 * Math.Pow(starMassSolar, 0.5) && family != PlanetFormationFamily.GasGiant;
        var rotationHours = isPressureLevel
            ? 8.5 + 11.0 * rng.UnitInterval(1)
            : tidallyLocked
                ? Math.Clamp(Math.Sqrt(Math.Pow(orbitAu, 3) / starMassSolar) * 8765.81277, 12.0, 2000.0)
                : 10.0 + 62.0 * Math.Pow(rng.UnitInterval(1), 1.3);
        var obliquityDeg = tidallyLocked ? rng.UnitInterval(2) * 3.0 : rng.UnitInterval(2) * 32.0;

        // Classify environment family and explicit atmosphere/surface availability without habitability claims.
        PlanetaryEnvironmentClass envClass;
        AtmosphereKind atmoKind;
        double? surfacePressurePa;
        double? surfaceTempK;
        SurfaceCondition surfaceCondition;
        BodyComposition? atmoComp = null;

        if (family == PlanetFormationFamily.GasGiant)
        {
            envClass = PlanetaryEnvironmentClass.GasGiantAtmosphere;
            atmoKind = AtmosphereKind.Atmosphere;
            surfacePressurePa = null;
            surfaceTempK = null;
            surfaceCondition = SurfaceCondition.Gas;
            atmoComp = new(CompositionBasis.MoleFraction, [new("H2", 0.88), new("He", 0.12)]);
        }
        else if (family == PlanetFormationFamily.IceGiant)
        {
            envClass = PlanetaryEnvironmentClass.IceGiantAtmosphere;
            atmoKind = AtmosphereKind.Atmosphere;
            surfacePressurePa = null;
            surfaceTempK = null;
            surfaceCondition = SurfaceCondition.Gas;
            atmoComp = new(CompositionBasis.MoleFraction, [new("H2", 0.81), new("He", 0.16), new("CH4", 0.03)]);
        }
        else if (family == PlanetFormationFamily.SubNeptune)
        {
            envClass = PlanetaryEnvironmentClass.SubNeptuneEnvelope;
            atmoKind = AtmosphereKind.Atmosphere;
            surfacePressurePa = null;
            surfaceTempK = null;
            surfaceCondition = SurfaceCondition.Gas;
            atmoComp = new(CompositionBasis.MoleFraction, [new("H2", 0.78), new("He", 0.17), new("H2O", 0.05)]);
        }
        else
        {
            var canRetainAtmosphere = metrics.EscapeSpeedKmPerSecond >= 4.2 && tEq < 900.0;
            if (!canRetainAtmosphere)
            {
                envClass = tEq < 200.0 && volatileFraction > 0.15 ? PlanetaryEnvironmentClass.FrozenWorld : PlanetaryEnvironmentClass.AirlessRocky;
                atmoKind = metrics.EscapeSpeedKmPerSecond >= 2.5 ? AtmosphereKind.Exosphere : AtmosphereKind.NoAtmosphere;
                surfacePressurePa = null;
                surfaceTempK = tEq;
                surfaceCondition = envClass == PlanetaryEnvironmentClass.FrozenWorld ? SurfaceCondition.RockAndIce : SurfaceCondition.Rock;
            }
            else
            {
                atmoKind = AtmosphereKind.Atmosphere;
                var pressureBar = Math.Clamp(0.05 + Math.Pow(rng.UnitInterval(3), 1.5) * 4.5 * Math.Pow(massEarth, 0.4), 0.02, 40.0);
                surfacePressurePa = pressureBar * OneBarPa;
                var greenhouseK = Math.Clamp(18.0 * Math.Log10(1.0 + pressureBar * 4.0) + 12.0 * volatileFraction, 2.0, 95.0);
                surfaceTempK = tEq + greenhouseK;

                if (surfaceTempK is >= 265.0 and <= 360.0 && volatileFraction >= 0.01 && surfacePressurePa >= 6_000.0)
                {
                    envClass = PlanetaryEnvironmentClass.WetTerrestrial;
                    surfaceCondition = SurfaceCondition.Mixed;
                    atmoComp = new(CompositionBasis.MoleFraction, [new("N2", 0.76), new("CO2", 0.22), new("Ar", 0.02)]);
                }
                else if (surfaceTempK < 265.0 && (family == PlanetFormationFamily.IceWorld || volatileFraction >= 0.05))
                {
                    envClass = PlanetaryEnvironmentClass.FrozenWorld;
                    surfaceCondition = SurfaceCondition.RockAndIce;
                    atmoComp = new(CompositionBasis.MoleFraction, [new("N2", 0.85), new("CO2", 0.12), new("CH4", 0.03)]);
                }
                else
                {
                    envClass = PlanetaryEnvironmentClass.DryTerrestrial;
                    surfaceCondition = SurfaceCondition.Rock;
                    atmoComp = new(CompositionBasis.MoleFraction, [new("CO2", 0.92), new("N2", 0.07), new("Ar", 0.01)]);
                }
            }
        }

        var compClass = family switch
        {
            PlanetFormationFamily.GasGiant => BodyCompositionClass.GasGiant,
            PlanetFormationFamily.IceGiant => BodyCompositionClass.IceGiant,
            PlanetFormationFamily.IceWorld => BodyCompositionClass.Icy,
            PlanetFormationFamily.SubNeptune => BodyCompositionClass.MixedRockAndIce,
            _ => BodyCompositionClass.Terrestrial,
        };

        var shape = isPressureLevel
            ? new BodyReferenceShape(metrics.EquatorialRadiusKm, metrics.PolarRadiusKm,
                ReferenceSurfaceKind.AtmosphericPressureLevel, ReferencePressurePa: OneBarPa, DatumId: $"{bodyId.LocalId}-1bar-v1")
            : new BodyReferenceShape(metrics.EquatorialRadiusKm, metrics.PolarRadiusKm,
                ReferenceSurfaceKind.SolidSurface, DatumId: $"{bodyId.LocalId}-datum-v1");

        var obliquityRad = double.DegreesToRadians(obliquityDeg);
        var pole = new Position3(0, Math.Sin(obliquityRad), Math.Cos(obliquityRad));
        var primeMeridian = new Position3(1, 0, 0);
        var angularRate = Math.Tau / (rotationHours * 3600.0);
        var rotation = new BodyRotation(pole, primeMeridian, angularRate, Manifest.GenerationEpochTicks);

        var bodyEnv = new BodyEnvironment(
            Atmosphere: PhysicalValue<AtmosphereKind>.Known(atmoKind, ModelProvenance),
            AtmosphereComposition: atmoComp is not null ? PhysicalValue<BodyComposition>.Known(atmoComp, ModelProvenance) : PhysicalValue<BodyComposition>.NotApplicable,
            ReferencePressurePa: isPressureLevel
                ? PhysicalValue<double>.Known(OneBarPa, ModelProvenance)
                : surfacePressurePa is { } pPa ? PhysicalValue<double>.Known(pPa, ModelProvenance) : PhysicalValue<double>.NotApplicable,
            ReferenceTemperatureK: PhysicalValue<double>.Known(surfaceTempK ?? tEq, ModelProvenance),
            Surface: PhysicalValue<SurfaceCondition>.Known(surfaceCondition, ModelProvenance));

        var placement = !isPressureLevel
            ? atmoKind == AtmosphereKind.Atmosphere
                ? BodyPlacementCapabilities.Ground | BodyPlacementCapabilities.Atmospheric
                : BodyPlacementCapabilities.Ground
            : BodyPlacementCapabilities.None;

        var physical = new BodyPhysicalDefinition(
            Classification: PhysicalValue<BodyCompositionClass>.Known(compClass, ModelProvenance),
            Shape: PhysicalValue<BodyReferenceShape>.Known(shape, ModelProvenance),
            Rotation: PhysicalValue<BodyRotation>.Known(rotation, ModelProvenance),
            Environment: bodyEnv,
            Placement: placement);

        return new(bodyId, bodyId.LocalId, name, family, envClass, massEarth, metrics.MassKg,
            metrics.GmKm3PerSecond2, metrics.EquatorialRadiusKm, metrics.PolarRadiusKm,
            metrics.MeanDensityKgPerCubicMetre, metrics.SurfaceGravityMPerS2, metrics.EscapeSpeedKmPerSecond,
            orbitMeanFluxSolar, albedo, tEq, surfaceTempK, volatileFraction, coreMassFraction,
            surfacePressurePa, rotationHours, obliquityDeg, tidallyLocked, physical);
    }
}
