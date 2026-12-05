using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class SystemCatalogueBuilderTests
{
    private static readonly UniverseSeed SeedA = new("0123456789abcdef0123456789abcdef");

    [Fact]
    public void AuthoredSolReturnsSolCatalogueWithExactEphemerisIntact()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall);
        var builder = new SystemCatalogueBuilder(manifest);

        var built = builder.Build(GalacticSectorRegistry.AuthoredSol);
        var direct = AuthoredSystems.CreateSol();

        Assert.Equal(SystemId.Authored("sol"), built.Definition.Id);
        Assert.Equal(direct.PrimaryBodyId, built.Definition.PrimaryBodyId);
        Assert.Equal(direct.Catalogue.Bodies.Count, built.Definition.Catalogue.Bodies.Count);
        Assert.Equal(
            direct.Catalogue.GetState(SolarSystem.Earth, TimeSpan.FromDays(30).Ticks),
            built.Definition.Catalogue.GetState(SolarSystem.Earth, TimeSpan.FromDays(30).Ticks));
    }

    [Fact]
    public void UnifiedPhysicsPipelineMatchesCelestialDerivedPropertiesAcrossAllGeneratedBodies()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);

        var systems = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 300).Items
            .Where(s => !s.IsAuthored).Take(80).ToArray();

        var totalBodies = 0;
        var seenClasses = new HashSet<PlanetaryEnvironmentClass>();
        foreach (var summary in systems)
        {
            var generated = builder.Build(summary);
            var catalogue = generated.Definition.Catalogue;
            Assert.Equal(summary.Id, generated.Definition.Id);
            Assert.NotNull(generated.Definition.Frame);
            Assert.Equal(summary.Anchor, generated.Definition.Frame!.OriginAtEpoch);

            // Every body must evaluate finite ephemerides across epochs.
            foreach (var tick in new[] { 0L, TimeSpan.FromDays(30).Ticks, TimeSpan.FromDays(365).Ticks })
            {
                var states = catalogue.GetStates(tick);
                Assert.Equal(catalogue.Bodies.Count, states.Count);
                foreach (var state in states.Values)
                {
                    Assert.True(double.IsFinite(state.PositionKm.X) && double.IsFinite(state.VelocityKmPerSecond.X));
                }
            }

            foreach (var (localId, desc) in generated.Descriptors)
            {
                totalBodies++;
                seenClasses.Add(desc.EnvironmentClass);
                var props = catalogue.GetBodyProperties(localId);
                Assert.Equal(desc.GravitationalParameterKm3PerSecond2, props.Body.GravitationalParameterKm3PerSecond2);
                Assert.InRange(props.Derived.MassKg!.Value / desc.MassKg, 0.999999, 1.000001);
                Assert.InRange(props.Derived.MeanDensityKgPerCubicMetre!.Value / desc.MeanDensityKgPerCubicMetre, 0.999999, 1.000001);
                Assert.InRange(props.Derived.EquatorialGravityMetresPerSecondSquared!.Value / desc.SurfaceGravityMetresPerSecondSquared, 0.999999, 1.000001);
                Assert.InRange(props.Derived.EquatorialEscapeSpeedKmPerSecond!.Value / desc.EscapeSpeedKmPerSecond, 0.999999, 1.000001);

                // Pressure-level giants never claim solid-surface ground placement.
                var shape = props.Body.Physical!.Shape!.Observation!.Value;
                if (desc.Family is PlanetFormationFamily.GasGiant or PlanetFormationFamily.IceGiant or PlanetFormationFamily.SubNeptune)
                {
                    Assert.Equal(ReferenceSurfaceKind.AtmosphericPressureLevel, shape.Kind);
                    Assert.Equal(SystemCatalogueBuilder.OneBarPa, shape.ReferencePressurePa);
                    Assert.Null(desc.EstimatedSurfaceTemperatureK);
                    Assert.Equal(BodyPlacementCapabilities.None, props.Body.Physical.Placement);
                }
                else
                {
                    Assert.Equal(ReferenceSurfaceKind.SolidSurface, shape.Kind);
                    Assert.NotNull(desc.EstimatedSurfaceTemperatureK);
                    Assert.True(props.Body.Physical.Placement.HasFlag(BodyPlacementCapabilities.Ground));
                }
            }
        }

        Assert.True(totalBodies > 100);
        Assert.Contains(PlanetaryEnvironmentClass.AirlessRocky, seenClasses);
        Assert.Contains(PlanetaryEnvironmentClass.DryTerrestrial, seenClasses);
        Assert.Contains(PlanetaryEnvironmentClass.FrozenWorld, seenClasses);
        Assert.Contains(PlanetaryEnvironmentClass.GasGiantAtmosphere, seenClasses);
        Assert.Contains(PlanetaryEnvironmentClass.IceGiantAtmosphere, seenClasses);
    }

    [Fact]
    public void MassRadiusDomainsRemainPhysicallyPlausibleForEachCompositionFamily()
    {
        var earthLike = SystemCatalogueBuilder.DerivePhysicalMetrics(PlanetFormationFamily.Terrestrial, 1.0, 0.32, 0.001);
        Assert.InRange(earthLike.EquatorialRadiusKm, 6_000, 6_700);
        Assert.InRange(earthLike.MeanDensityKgPerCubicMetre, 4_500, 6_500);
        Assert.InRange(earthLike.SurfaceGravityMPerS2, 8.5, 11.0);

        var iceWorld = SystemCatalogueBuilder.DerivePhysicalMetrics(PlanetFormationFamily.IceWorld, 0.5, 0.20, 0.50);
        Assert.InRange(iceWorld.MeanDensityKgPerCubicMetre, 1_500, 3_500);

        var neptuneLike = SystemCatalogueBuilder.DerivePhysicalMetrics(PlanetFormationFamily.IceGiant, 17.15, 0.18, 0.55);
        Assert.InRange(neptuneLike.EquatorialRadiusKm, 22_000, 27_000);
        Assert.InRange(neptuneLike.MeanDensityKgPerCubicMetre, 1_200, 2_200);

        var jupiterLike = SystemCatalogueBuilder.DerivePhysicalMetrics(PlanetFormationFamily.GasGiant, 317.8, 0.07, 0.10);
        Assert.InRange(jupiterLike.EquatorialRadiusKm, 65_000, 76_000);
        Assert.InRange(jupiterLike.MeanDensityKgPerCubicMetre, 1_000, 1_800);
    }

    [Fact]
    public void GeneratedCataloguesAreDeterministicAndSupportEmptySystems()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);

        var systems = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 300).Items
            .Where(s => !s.IsAuthored).ToArray();

        var emptyFound = false;
        foreach (var summary in systems.Take(60))
        {
            var a = builder.Build(summary);
            var b = builder.Build(summary);
            Assert.Equal(a.Definition.Catalogue.Bodies.Count, b.Definition.Catalogue.Bodies.Count);
            Assert.Equal(a.Descriptors.Count, b.Descriptors.Count);
            foreach (var key in a.Descriptors.Keys)
                Assert.Equal(a.Descriptors[key].GravitationalParameterKm3PerSecond2, b.Descriptors[key].GravitationalParameterKm3PerSecond2);
            if (a.Descriptors.IsEmpty)
            {
                emptyFound = true;
                Assert.Single(a.Definition.Catalogue.Bodies);
            }
        }
        Assert.True(emptyFound);
    }
}
