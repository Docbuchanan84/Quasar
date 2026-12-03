namespace Quasar.Simulation.Tests;

public sealed class SolarSystemPhysicalTests
{
    [Fact]
    public void AllNaturalBodiesHaveSourcedFiguresAndOnlyEarthAndMarsSupportPlacement()
    {
        var catalogue = SolarSystem.CreateCatalogue();
        var natural = catalogue.Bodies.Values.Where(body => body.Kind != CelestialBodyKind.Station).ToArray();
        Assert.Equal(38, natural.Length);
        Assert.All(natural, body =>
        {
            var shape = Assert.IsType<PhysicalObservation<BodyReferenceShape>>(body.Physical?.Shape?.Observation);
            Assert.StartsWith("https://", shape.Provenance.Reference, StringComparison.Ordinal);
        });
        Assert.All(natural.Where(body => body.Kind == CelestialBodyKind.Planet), body =>
        {
            Assert.NotNull(body.Physical!.Classification!.Observation);
            Assert.NotNull(body.Physical.Rotation!.Observation);
            Assert.NotNull(body.Physical.Environment);
        });
        Assert.Equal(
            [SolarSystem.Earth, "planet-mars"],
            natural.Where(body => body.Physical!.Placement != BodyPlacementCapabilities.None)
                .Select(body => body.Id).Order(StringComparer.Ordinal));
        Assert.All(catalogue.Bodies.Values.Where(body => body.Kind == CelestialBodyKind.Station),
            body => Assert.Null(body.Physical));
    }

    [Fact]
    public void ReferenceDataDistinguishesTerrestrialShapesPressureLevelsAndMissingMass()
    {
        var catalogue = SolarSystem.CreateCatalogue();

        var mercury = catalogue.Bodies["planet-mercury"];
        Assert.Equal(2439.7, mercury.RadiusKm);
        Assert.Equal(2440.53, mercury.Physical!.Shape!.Observation!.Value.EquatorialRadiusKm);
        Assert.Equal(AtmosphereKind.Exosphere, mercury.Physical.Environment!.Atmosphere!.Observation!.Value);
        Assert.Equal(PhysicalAvailability.Unavailable, mercury.Physical.Environment.ReferencePressurePa!.Availability);

        var earth = catalogue.Bodies[SolarSystem.Earth].Physical!;
        Assert.Equal("earth-wgs84", earth.Shape!.Observation!.Value.DatumId);
        Assert.Equal(6356.752314245, earth.Shape.Observation.Value.PolarRadiusKm, 9);
        Assert.Equal(0.674951564246376, earth.Rotation!.Observation!.Value.PrimeMeridianAtEpoch.X, 14);
        Assert.Equal(0, earth.Rotation.Observation.Value.EpochTicks);
        var bulk = earth.Environment!.BulkComposition!.Observation!;
        Assert.Equal(CompositionBasis.MassFraction, bulk.Value.Basis);
        Assert.Equal(PhysicalEvidence.Model, bulk.Provenance.Evidence);
        Assert.Equal(.320, bulk.Value.Constituents.Single(entry => entry.Species == "Fe").Fraction);
        Assert.Contains("earth_000101_270228_261202.bpc", earth.Rotation.Observation.Provenance.Reference, StringComparison.Ordinal);
        Assert.True(catalogue.Bodies["planet-venus"].Physical!.Rotation!.Observation!.Value.AngularRateRadiansPerSecond < 0);
        Assert.True(catalogue.Bodies["planet-uranus"].Physical!.Rotation!.Observation!.Value.AngularRateRadiansPerSecond < 0);

        foreach (var name in new[] { "planet-jupiter", "planet-saturn", "planet-uranus", "planet-neptune" })
        {
            var giant = catalogue.Bodies[name].Physical!;
            Assert.Equal(ReferenceSurfaceKind.AtmosphericPressureLevel, giant.Shape!.Observation!.Value.Kind);
            Assert.Equal(100_000, giant.Shape.Observation.Value.ReferencePressurePa);
            Assert.Equal(PhysicalAvailability.NotApplicable, giant.Environment!.Surface!.Availability);
        }

        var phobos = catalogue.Bodies["moon-phobos"].Physical!.Shape!.Observation!.Value;
        Assert.Equal(11.4, phobos.IntermediateRadiusKm);
        Assert.False(phobos.SupportsGeodeticCoordinates());
        Assert.Null(catalogue.GetBodyProperties("comet-halley").Derived.MassKg);
        Assert.Null(catalogue.GetBodyProperties("dwarfplanet-makemake").Derived.MassKg);
    }

    [Fact]
    public void LegacyEnrichmentNeedsCompleteStockMotionAndPreservesThePayload()
    {
        var stock = SolarSystem.CreateCatalogue();
        var saved = stock.Bodies.Values.OrderByDescending(body => body.Id, StringComparer.Ordinal)
            .Select(body => body with { Physical = null }).ToArray();

        var enriched = SolarSystem.EnrichLegacyCatalogue(saved).ToArray();
        Assert.Equal(saved, enriched.Select(body => body with { Physical = null }).ToArray());
        Assert.Equal(38, enriched.Count(body => body.Physical is not null));

        var changedIndex = Array.FindIndex(saved, body => body.Id == SolarSystem.Earth);
        var earth = saved[changedIndex];
        saved[changedIndex] = earth with { Orbit = earth.Orbit! with { EpochTicks = 1 } };
        var unmatched = SolarSystem.EnrichLegacyCatalogue(saved).ToArray();
        Assert.Equal(saved, unmatched);
        Assert.All(unmatched, body => Assert.Null(body.Physical));
    }
}
