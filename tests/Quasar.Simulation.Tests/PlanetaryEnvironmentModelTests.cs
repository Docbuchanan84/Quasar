using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class PlanetaryEnvironmentModelTests
{
    [Fact]
    public void OceanUsesIndependentCoverageAndConvertsGeoidHeight()
    {
        var groundBelowSeaLevel = new GeographySurface(-0.08, -0.05, GeographyEvidence.SurveyDerived, HydroClass: 1);
        var land = PlanetaryHydrology.At("planet-earth", default, groundBelowSeaLevel);
        Assert.Equal(PlanetaryWaterCoverage.Dry, land.Coverage);
        Assert.Null(land.LiquidDepthKm);

        var seabed = new GeographySurface(-1, -0.96, GeographyEvidence.SurveyDerived, HydroClass: 2);
        var ocean = PlanetaryHydrology.At("planet-earth", default, seabed);
        Assert.Equal(PlanetaryWaterCoverage.Ocean, ocean.Coverage);
        Assert.Equal(0.04, ocean.LiquidSurfaceHeightKm!.Value, 12);
        Assert.Equal(-0.96, ocean.BedHeightKm!.Value, 12);
        Assert.Equal(1, ocean.LiquidDepthKm!.Value, 12);
    }

    [Fact]
    public void InlandBathymetryAndGroundedIceRequireIndependentHeights()
    {
        var lakeSurface = new GeographySurface(1.5, 1.52, GeographyEvidence.SurveyDerived, HydroClass: 3);
        Assert.Null(PlanetaryHydrology.At("planet-earth", default, lakeSurface).LiquidDepthKm);
        var lake = lakeSurface with { LiquidSurfaceHeightKm = 1.52, BedrockHeightKm = 1.41 };
        var water = PlanetaryHydrology.At("planet-earth", default, lake);
        Assert.Equal(0.11, water.LiquidDepthKm!.Value, 12);
        Assert.Null(PlanetaryHydrology.At("planet-earth", default, lake with { BedrockHeightKm = 1.54 }).LiquidDepthKm);

        var ice = lakeSurface with { HydroClass = 4, BedrockHeightKm = 1.21 };
        var glaciated = PlanetaryHydrology.At("planet-earth", default, ice);
        Assert.Equal(0.31, glaciated.IceThicknessKm!.Value, 12);
        Assert.Null(glaciated.LiquidSurfaceHeightKm);
        Assert.Null(PlanetaryHydrology.At("planet-earth", default, ice with { HydroClass = 5 }).IceThicknessKm);
    }

    [Fact]
    public void AGeneratedRiverCanBeAboveTheSeaLevelDatum()
    {
        var surface = new GeographySurface(1.1, 1.1, GeographyEvidence.Synthetic, BedrockHeightKm: 1.1,
            HydroClass: 6, LiquidSurfaceHeightKm: 1.103);
        var river = PlanetaryHydrology.At("planet-geography-test", default, surface);
        Assert.Equal(PlanetaryWaterCoverage.River, river.Coverage);
        Assert.Equal(GeographyEvidence.Synthetic, river.Evidence);
        Assert.Equal(0.003, river.LiquidDepthKm!.Value, 12);
    }

    [Theory]
    [InlineData("planet-jupiter", 165)]
    [InlineData("planet-saturn", 134)]
    [InlineData("planet-uranus", 76)]
    [InlineData("planet-neptune", 72)]
    public void GiantColumnsExposeSignedAltitudeAndFiniteGasDensity(string bodyId, double referenceTemperature)
    {
        var atReference = PlanetaryAtmosphere.At(bodyId, default, default);
        Assert.Equal(0, atReference.HeightFromReferenceKm);
        Assert.Equal(100_000, atReference.PressurePa);
        Assert.Equal(referenceTemperature, atReference.TemperatureK);
        Assert.True(atReference.MinimumHeightKm < 0 && atReference.MaximumHeightKm > 0);
        Assert.Contains(atReference.Constituents, component => component.Species == "H2" && component.DensityKgPerCubicMetre > 0);

        var deeper = PlanetaryAtmosphere.At(bodyId, new(0, 0, atReference.MinimumHeightKm!.Value), default);
        var higher = PlanetaryAtmosphere.At(bodyId, new(0, 0, atReference.MaximumHeightKm!.Value), default);
        var tooDeep = PlanetaryAtmosphere.At(bodyId, new(0, 0, atReference.MinimumHeightKm.Value - 0.001), default);
        Assert.Equal(200_000, deeper.PressurePa!.Value, 6);
        Assert.Equal(10_000, higher.PressurePa!.Value, 6);
        Assert.True(deeper.DensityKgPerCubicMetre > atReference.DensityKgPerCubicMetre
            && higher.DensityKgPerCubicMetre < atReference.DensityKgPerCubicMetre);
        Assert.Equal(GeographyEvidence.Unavailable, tooDeep.Evidence);
        Assert.Null(tooDeep.PressurePa);
        Assert.Equal(PlanetaryWaterCoverage.NotApplicable, PlanetaryHydrology.At(bodyId, default, default).Coverage);
    }

    [Fact]
    public void AtmosphericProfileDoesNotAttributeAirToSubmergedPoint()
    {
        var seabed = new GeographySurface(-1, -0.96, GeographyEvidence.SurveyDerived, HydroClass: 2);
        var underWater = PlanetaryAtmosphere.At("planet-earth", new(0, 0, 0), seabed);
        var atWater = PlanetaryAtmosphere.At("planet-earth", new(0, 0, 0.041), seabed);
        Assert.Equal(GeographyEvidence.NotApplicable, underWater.Evidence);
        Assert.Equal(GeographyEvidence.Modelled, atWater.Evidence);
        Assert.InRange(atWater.PressurePa!.Value, 101_300, 101_326);
    }

    [Fact]
    public void GeologicalColumnIsBoundedAndQualified()
    {
        var location = Degrees(86, 20);
        var surface = new GeographySurface(0.5, 0.48, GeographyEvidence.SurveyDerived);
        var water = PlanetaryHydrology.At("planet-mercury", location, surface);
        var profile = PlanetaryGeology.Profile("planet-mercury", 22, location, surface, water, 0.08);
        Assert.Equal("Local ground", profile.DepthReference);
        Assert.Equal(2, profile.Strata.Length);
        Assert.Equal(0, profile.Strata[0].TopDepthKm);
        Assert.Equal(profile.Strata[0].BottomDepthKm, profile.Strata[1].TopDepthKm);
        Assert.Equal(0.08, profile.Strata[^1].BottomDepthKm);
        Assert.Empty(profile.Occurrences);
        Assert.All(profile.Strata, stratum => Assert.Equal(GeographyEvidence.Modelled, stratum.Evidence));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PlanetaryGeology.Profile("planet-mercury", 22, location, surface, water, 21));
    }

    [Fact]
    public void GeneratedDepositIdentityAndMassDoNotDependOnPointOrRelief()
    {
        const string body = PlanetaryGeography.ShowcaseId;
        const ulong seed = 99;
        var surface = new GeographySurface(0.5, 0.48, GeographyEvidence.Synthetic);
        var water = PlanetaryHydrology.At(body, default, surface);
        PlanetaryOccurrence? found = null;
        for (var latitude = -1.9; latitude < 1.9 && found is null; latitude += 0.1)
            for (var longitude = -114.9; longitude < -105.1 && found is null; longitude += 0.1)
                found = PlanetaryGeology.Profile(body, seed, Degrees(latitude, longitude), surface, water)
                    .Occurrences.FirstOrDefault(occurrence => occurrence.InPlaceMassKg.HasValue);

        var deposit = Assert.IsType<PlanetaryOccurrence>(found);
        var centre = Degrees(deposit.CentreLatitudeDegrees!.Value, deposit.CentreLongitudeDegrees!.Value);
        var changedRelief = new GeographySurface(0.8, 0.78, GeographyEvidence.Synthetic);
        var centralProfile = PlanetaryGeology.Profile(body, seed, centre, changedRelief, water);
        var centralDeposit = Assert.Single(centralProfile.Occurrences, occurrence => occurrence.Id == deposit.Id);
        Assert.Equal(GeographyEvidence.Synthetic, centralDeposit.Evidence);
        Assert.Equal(deposit.InPlaceMassKg, centralDeposit.InPlaceMassKg);
        Assert.Equal(deposit.GradeMassFraction, centralDeposit.GradeMassFraction);
        var centreHalfThicknessKm = (centralDeposit.BottomDepthKm!.Value - centralDeposit.TopDepthKm!.Value) / 2;
        var host = PlanetaryGeology.SurfaceUnit(body, seed, centre,
            new GeographySurface(null, null, GeographyEvidence.Synthetic), water);
        var depositedMass = 4d / 3 * Math.PI * Math.Pow(centralDeposit.RadiusKm!.Value, 2) * centreHalfThicknessKm * 1e9
            * PlanetaryGeology.Materials.Single(material => material.Id == host!.MaterialId).DensityKgPerCubicMetre
            * centralDeposit.GradeMassFraction!.Value;
        Assert.InRange(centralDeposit.InPlaceMassKg!.Value / depositedMass, 0.999999999999, 1.000000000001);
    }

    [Fact]
    public void LakeErieUsesQualifiedSurveyReferenceAndLocalGeoidOffset()
    {
        var surface = new GeographySurface(0.152, 0.117, GeographyEvidence.SurveyDerived, BedrockHeightKm: 0.117, HydroClass: 8);
        var sample = PlanetaryHydrology.At("planet-earth", Degrees(42, -81), surface);
        Assert.Equal(PlanetaryWaterCoverage.InlandLiquid, sample.Coverage);
        Assert.Equal(0.1386, sample.LiquidSurfaceHeightKm!.Value, 12);
        Assert.Equal(0.0216, sample.LiquidDepthKm!.Value, 12);
        Assert.Equal(GeographyEvidence.Modelled, sample.Evidence);
        Assert.Contains("NOAA", sample.Qualification);
    }

    [Fact]
    public void GeneratedBodyHydrographyAndGeologyDoNotRequireShowcaseIdentity()
    {
        const string body = "fictional-catalogue-99";
        var surface = new GeographySurface(-0.23, -0.23, GeographyEvidence.Synthetic, HydroClass: 2);
        var water = PlanetaryHydrology.At(body, default, surface);
        Assert.Equal(GeographyEvidence.Synthetic, water.Evidence);
        Assert.Equal(0.23, water.LiquidDepthKm);
        var geology = PlanetaryGeology.Profile(body, 22, default, surface, water, equatorialRadiusKm: 4_100);
        Assert.Equal("Solid bed", geology.DepthReference);
        Assert.Equal(GeographyEvidence.Synthetic, geology.SurfaceUnit!.Evidence);
        Assert.Equal("sediment", geology.Strata[0].MaterialId);
    }
    private static GeodeticPosition Degrees(double latitude, double longitude) =>
        new(latitude * Math.PI / 180, longitude * Math.PI / 180, 0);
}
