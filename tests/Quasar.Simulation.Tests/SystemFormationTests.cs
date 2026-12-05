using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class SystemFormationTests
{
    private static readonly UniverseSeed SeedA = new("0123456789abcdef0123456789abcdef");

    [Fact]
    public void FormationIsDeterministicPreservesBudgetsAndRespectsOrbitalSeparation()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var stars = new StellarGenerator(manifest);
        var formation = new SystemFormationGenerator(manifest);

        var systems = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 400).Items
            .Where(s => !s.IsAuthored).Take(120).ToArray();

        var blueprints = systems.Select(s => formation.Generate(stars.Generate(s))).ToArray();
        var reversed = systems.Reverse().Select(s => formation.Generate(stars.Generate(s))).Reverse().ToArray();

        for (var i = 0; i < blueprints.Length; i++)
        {
            Assert.Equal(blueprints[i].Planets.Length, reversed[i].Planets.Length);
            Assert.Equal(blueprints[i].SmallBodyFields.ToArray(), reversed[i].SmallBodyFields.ToArray());
            Assert.Equal(blueprints[i].UsedSolidMassEarth, reversed[i].UsedSolidMassEarth);
            Assert.Equal(blueprints[i].UsedVolatileMassEarth, reversed[i].UsedVolatileMassEarth);
        }

        Assert.All(blueprints, bp =>
        {
            Assert.True(bp.UsedSolidMassEarth <= bp.DiskSolidBudgetEarth + 1e-9);
            Assert.True(bp.UsedVolatileMassEarth <= bp.DiskVolatileBudgetEarth + 1e-9);
            Assert.InRange(bp.CandidateProposals, 0, SystemFormationGenerator.MaxPlanetSlots);
            Assert.InRange(bp.Planets.Length, 0, SystemFormationGenerator.MaxPlanetSlots);
            Assert.InRange(bp.SmallBodyFields.Length, 0, SystemFormationGenerator.MaxSmallBodyFields);

            // Planets must be strictly ordered outward with non-overlapping apsides and distinct stable slot IDs.
            Assert.Equal(bp.Planets.Length, bp.Planets.Select(p => p.Id).Distinct().Count());
            for (var p = 1; p < bp.Planets.Length; p++)
            {
                var prev = bp.Planets[p - 1];
                var curr = bp.Planets[p];
                Assert.True(curr.Slot > prev.Slot);
                Assert.True(curr.SemiMajorAxisAu > prev.SemiMajorAxisAu);
                Assert.True(curr.SemiMajorAxisAu * (1 - curr.Eccentricity) > prev.SemiMajorAxisAu * (1 + prev.Eccentricity));
            }

            foreach (var planet in bp.Planets)
            {
                Assert.InRange(planet.Moons.Length, 0, SystemFormationGenerator.MaxMoonSlotsPerPlanet);
                Assert.All(planet.Moons, m => Assert.Equal(planet.Id, m.ParentId));
                for (var m = 1; m < planet.Moons.Length; m++)
                {
                    var prevM = planet.Moons[m - 1];
                    var currM = planet.Moons[m];
                    Assert.True(currM.SemiMajorAxisKm * (1 - currM.Eccentricity) > prevM.SemiMajorAxisKm * (1 + prevM.Eccentricity));
                }
            }
        });
    }

    [Fact]
    public void PopulationContainsPlanetsMoonsEmptySystemsAndAggregateBelts()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var stars = new StellarGenerator(manifest);
        var formation = new SystemFormationGenerator(manifest);

        var systems = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 400).Items
            .Where(s => !s.IsAuthored).ToArray();
        var blueprints = systems.Select(s => formation.Generate(stars.Generate(s))).ToArray();

        Assert.Contains(blueprints, bp => bp.Planets.IsEmpty);
        Assert.Contains(blueprints, bp => bp.Planets.Length >= 3);
        Assert.Contains(blueprints, bp => bp.Planets.Any(p => !p.Moons.IsEmpty));
        Assert.Contains(blueprints, bp => bp.SmallBodyFields.Any(f => f.Kind == SmallBodyFieldKind.RockyBelt));
        Assert.Contains(blueprints, bp => bp.SmallBodyFields.Any(f => f.Kind == SmallBodyFieldKind.KuiperBelt));
        Assert.Contains(blueprints, bp => bp.Planets.Any(p => p.Family == PlanetFormationFamily.Terrestrial));
        Assert.Contains(blueprints, bp => bp.Planets.Any(p => p.Family is PlanetFormationFamily.GasGiant or PlanetFormationFamily.IceGiant));
    }

    [Fact]
    public void CandidateIdentitiesMatchPreRejectionSlotAddresses()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall);
        var sectors = new GalacticSectorRegistry(manifest);
        var stars = new StellarGenerator(manifest);
        var formation = new SystemFormationGenerator(manifest);

        var summary = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 100).Items
            .First(s => !s.IsAuthored);
        var bp = formation.Generate(stars.Generate(summary));

        foreach (var planet in bp.Planets)
        {
            Assert.Equal(manifest.BodyIdAt(new(summary.Id, "planet", planet.Slot)), planet.Id);
            foreach (var moon in planet.Moons)
                Assert.Equal(manifest.BodyIdAt(new(summary.Id, "moon", moon.Slot, planet.Id)), moon.Id);
        }
        foreach (var field in bp.SmallBodyFields)
            Assert.Equal(manifest.BodyIdAt(new(summary.Id, "belt", field.Slot)), field.Id);
    }

    [Fact]
    public void MissingOrWrongFormationStageVersionThrows()
    {
        var missing = new UniverseManifest(SeedA, UniversePresets.DevSmall, 0, UniverseManifest.CurrentIdentityVersion,
            [new(GalacticSectorRegistry.StageName, 1, []), new(StellarGenerator.StageName, 1, [])]);
        Assert.Throws<InvalidDataException>(() => new SystemFormationGenerator(missing));
    }
}
