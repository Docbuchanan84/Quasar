using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class StellarDescriptorTests
{
    private static readonly UniverseSeed SeedA = new("0123456789abcdef0123456789abcdef");
    private static readonly UniverseSeed SeedB = new("fedcba9876543210fedcba9876543210");

    [Fact]
    public void AuthoredSolPreservesMeasuredConstantsAndStefanBoltzmannClosure()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall);
        var generator = new StellarGenerator(manifest);
        var sol = generator.Generate(GalacticSectorRegistry.AuthoredSol);

        Assert.True(sol.IsAuthored);
        Assert.Equal("G2V", sol.SpectralClass);
        Assert.Equal(1.0, sol.MassSolar);
        Assert.Equal(1.0, sol.RadiusSolar);
        Assert.Equal(1.0, sol.LuminositySolar);
        Assert.Equal(5772.0, sol.EffectiveTemperatureK);
        Assert.Equal(SolarSystem.Sun, sol.BodyId.LocalId);
        Assert.Equal(StellarGenerator.SolarGmKm3PerSecond2, sol.GravitationalParameterKm3PerSecond2);
    }

    [Theory]
    [InlineData(0.08, 0.0)]
    [InlineData(0.12, -0.3)]
    [InlineData(0.43, 0.0)]
    [InlineData(0.75, 0.2)]
    [InlineData(1.00, 0.0)]
    [InlineData(1.50, -0.5)]
    [InlineData(2.50, 0.3)]
    public void CalibrationMaintainsExactStefanBoltzmannClosureAcrossSupportedDomain(double massSolar, double feH)
    {
        var (rSolar, lSolar, tEff, lifetime) = StellarGenerator.EvaluateMainSequence(massSolar, feH);
        Assert.True(rSolar > 0 && lSolar > 0 && tEff > 0 && lifetime > 0);

        var rMetres = rSolar * StellarGenerator.SolarRadiusKm * 1_000.0;
        var recomputedLumWatts = 4.0 * Math.PI * rMetres * rMetres * StellarGenerator.StefanBoltzmannSi * Math.Pow(tEff, 4);
        var expectedLumWatts = lSolar * StellarGenerator.SolarLuminosityWatts;
        Assert.InRange(recomputedLumWatts / expectedLumWatts, 1.0 - 1e-12, 1.0 + 1e-12);
    }

    [Fact]
    public void SolarMassCalibrationMatchesSunAndIsMonotonicAcrossBreakpoints()
    {
        var sun = StellarGenerator.EvaluateMainSequence(1.0, 0.0);
        Assert.Equal(1.0, sun.RadiusSolar, 12);
        Assert.Equal(1.0, sun.LuminositySolar, 12);
        Assert.InRange(sun.EffectiveTemperatureK, 5770.0, 5774.0);
        Assert.Equal(10.0, sun.LifetimeGyr, 12);

        double prevL = 0, prevR = 0, prevT = 0;
        foreach (var mass in new[] { 0.08, 0.20, 0.429, 0.43, 0.431, 0.70, 0.999, 1.0, 1.001, 1.5, 2.0, 2.5 })
        {
            var (r, l, t, _) = StellarGenerator.EvaluateMainSequence(mass, 0.0);
            Assert.True(l > prevL, $"Luminosity not monotonic at {mass}");
            Assert.True(r > prevR, $"Radius not monotonic at {mass}");
            Assert.True(t > prevT, $"Temperature not monotonic at {mass}");
            prevL = l;
            prevR = r;
            prevT = t;
        }
    }

    [Fact]
    public void AgeConditioningGuaranteesMainSequenceSurvivalAndExcludesShortLivedMassiveStarsInOldSystems()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var generator = new StellarGenerator(manifest);
        var maxAt10Gyr = StellarGenerator.MaxSurvivingMassSolar(10.0, 0.0);
        Assert.InRange(maxAt10Gyr, 0.98, 1.02);

        for (uint slot = 0; slot < 50; slot++)
        {
            var id = manifest.SystemIdAt(new(new(1, 0, 0), slot));
            var oldSummary = new SystemSummary(id, $"Old-{slot}", false, new(1, 0, 0), slot,
                new(new(3.5, 0.5, 0.5)), RegionalAgeGyr: 11.5, RegionalMetallicityFeH: 0.0);
            var star = generator.Generate(oldSummary);
            Assert.True(star.AgeGyr <= star.MainSequenceLifetimeGyr + 1e-6);
            Assert.True(star.MassSolar <= 1.05);
        }
    }

    [Fact]
    public void GeneratedPopulationIsDeterministicRedDwarfDominatedAndSeedSensitive()
    {
        var manifestA = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var manifestB = UniversePresets.CreateManifest(SeedB, UniversePresets.DevMedium);
        var regA = new GalacticSectorRegistry(manifestA);
        var regB = new GalacticSectorRegistry(manifestB);
        var genA = new StellarGenerator(manifestA);
        var genB = new StellarGenerator(manifestB);

        var systemsA = regA.FindInSphere(new(default, regA.GenerationRadiusParsecs), limit: 1000).Items;
        var systemsB = regB.FindInSphere(new(default, regB.GenerationRadiusParsecs), limit: 1000).Items;

        var firstPass = systemsA.Select(genA.Generate).ToArray();
        var reversePass = systemsA.Reverse().Select(genA.Generate).Reverse().ToArray();
        Assert.Equal(firstPass, reversePass);

        Assert.All(firstPass, star =>
        {
            Assert.True(star.AgeGyr <= star.MainSequenceLifetimeGyr + 1e-6);
            Assert.InRange(star.MassSolar, StellarGenerator.MinMassSolar, StellarGenerator.MaxMassSolar);
            Assert.True(star.SnowLineAu > 0 && star.FluxReferenceInnerAu < star.FluxReferenceOuterAu);
            Assert.EndsWith("V", star.SpectralClass, StringComparison.Ordinal);
        });

        var statsA = genA.SummarizePopulation(systemsA);
        var statsB = genB.SummarizePopulation(systemsB);
        Assert.True(statsA.ClassM > statsA.TotalStars * 0.55, $"Expected M dwarfs to dominate, got {statsA.ClassM}/{statsA.TotalStars}");
        Assert.True(statsA.ClassK > 0 && statsA.ClassG > 0);
        Assert.NotEqual(statsA.MedianMassSolar, statsB.MedianMassSolar);
    }

    [Fact]
    public void MissingOrUnsupportedStellarStagePinThrows()
    {
        var noStellar = new UniverseManifest(SeedA, UniversePresets.DevSmall, 0, UniverseManifest.CurrentIdentityVersion,
            [new(GalacticSectorRegistry.StageName, GalacticSectorRegistry.StageVersion, [])]);
        Assert.Throws<InvalidDataException>(() => new StellarGenerator(noStellar));

        var wrongVersion = new UniverseManifest(SeedA, UniversePresets.DevSmall, 0, UniverseManifest.CurrentIdentityVersion,
            [new(StellarGenerator.StageName, 99, [])]);
        Assert.Throws<InvalidDataException>(() => new StellarGenerator(wrongVersion));
    }
}
