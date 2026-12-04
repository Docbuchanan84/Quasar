namespace Quasar.Simulation;

/// <summary>The built-in catalogues enter the headless simulation through the common system contract.</summary>
public static class AuthoredSystems
{
    internal const string HeliosPrimary = "star-helios";

    private static readonly CelestialBody[] HeliosBodies =
    [
        new(HeliosPrimary, "Helios", CelestialBodyKind.Star, 1.32712440018e11),
        new("planet-iris", "Iris", CelestialBodyKind.Planet, 398600.435, HeliosPrimary,
            ReferenceState: new(new(1_200_000, 400_000, 200_000), default)),
        new("planet-nereid", "Nereid", CelestialBodyKind.Planet, 42828.375, HeliosPrimary,
            ReferenceState: new(new(-2_000_000, 1_300_000, -600_000), default))
    ];

    public static SystemDefinition CreateSol() => CreateSol(SolarSystem.CreateCatalogue());

    public static SystemDefinition CreateHelios(SystemReferenceFrame? frame = null) =>
        new(SystemId.Authored("helios"), new(HeliosBodies), HeliosPrimary, frame);

    internal static SystemDefinition BindLegacyCatalogue(CelestialPositionService catalogue)
    {
        if (SolarSystem.HasStockOrbits(catalogue.Bodies))
            return CreateSol(catalogue);
        if (catalogue.Bodies.Count == HeliosBodies.Length && HeliosBodies.All(body =>
            catalogue.Bodies.TryGetValue(body.Id, out var saved) && saved == body))
            return new(SystemId.Authored("helios"), catalogue, HeliosPrimary);

        // The old lab allowed custom modifications and selected a fixture primary by local ID.
        // Preserve that convenience without treating either local ID as evidence of Galactic axes.
        var primaryId = catalogue.Bodies.ContainsKey(SolarSystem.Sun) ? SolarSystem.Sun : HeliosPrimary;
        var hasPrimary = catalogue.Bodies.TryGetValue(primaryId, out var primary) && primary.GravitationalParameterKm3PerSecond2 > 0;
        return new(SystemId.Authored("legacy-custom"), catalogue, hasPrimary ? primaryId : null);
    }

    private static SystemDefinition CreateSol(CelestialPositionService catalogue) =>
        new(SystemId.Authored("sol"), catalogue, SolarSystem.Sun, SolFrame, SolarSystem.Epoch);

    // Standard fixed ICRS-to-Galactic matrix columns, with the J2000 ecliptic transformed
    // to equatorial coordinates by the Horizons fixed obliquity of 84381.448 arcseconds.
    private static readonly SystemReferenceFrame SolFrame = BuildSolFrame();

    private static SystemReferenceFrame BuildSolFrame()
    {
        var x = new Vector3d(-0.0548755604162154, 0.4941094278755837, -0.8676661490190047);
        var y = new Vector3d(-0.8734370902348850, -0.4448296299600112, -0.1980763734312015);
        var z = new Vector3d(-0.4838350155487132, 0.7469822444972189, 0.4559837761750669);
        var (sin, cos) = Math.SinCos(double.DegreesToRadians(84381.448 / 3600));
        return new(default, x.Position, (y * cos + z * sin).Position, (z * cos - y * sin).Position);
    }
}
