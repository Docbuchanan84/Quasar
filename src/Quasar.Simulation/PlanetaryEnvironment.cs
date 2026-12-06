namespace Quasar.Simulation;

/// <summary>Terrain, water, geology, atmosphere, and biome at a single location, using compatible ellipsoid heights.</summary>
public sealed record PlanetaryPointEnvironment(GeographySurface Surface, double? ClearanceKm, double? DepthBelowGroundKm,
    double? ClearanceAboveBedKm, double? ClearanceAboveLiquidKm, double? SlopeDegrees, double SlopeSpacingKm, PlanetaryWaterSample Water,
    PlanetaryGeologyProfile Geology, PlanetaryAtmosphereSample Atmosphere, PlanetaryBiomeSample? Biome = null);

public static class PlanetaryEnvironment
{
    public static PlanetaryPointEnvironment At(PlanetaryGeography.PlanetaryWorld world, GeodeticPosition location, double maximumDepthKm = 5)
    {
        location = PlanetaryCoordinates.Normalize(location);
        var surface = world.SampleSurface(location);
        var water = world.SampleWater(location, surface);
        var material = world.SampleGeologyProfile(location, surface, water, maximumDepthKm);
        var air = world.SampleAtmosphere(location, surface);
        var biome = PlanetaryBiomeClassifier.Default.Classify(world.Body, location, surface, water, air, world.Seed);
        var clearance = location.HeightKm - surface.EllipsoidHeightKm;
        var liquidClearance = location.HeightKm - water.LiquidSurfaceHeightKm;
        var bedClearance = location.HeightKm - water.BedHeightKm;
        var depth = surface.EllipsoidHeightKm - location.HeightKm;
        return new(surface, clearance, depth is { } below ? Math.Max(0, below) : null, bedClearance, liquidClearance,
            world.SlopeDegrees(location), world.SlopeSpacingKm, water, material, air, biome);
    }
}
