namespace Quasar.Simulation;

/// <summary>Terrain, water, geology, and atmosphere at a single location, using compatible ellipsoid heights.</summary>
public sealed record PlanetaryPointEnvironment(GeographySurface Surface, double? ClearanceKm, double? DepthBelowGroundKm,
    double? ClearanceAboveBedKm, double? ClearanceAboveLiquidKm, double? SlopeDegrees, double SlopeSpacingKm, PlanetaryWaterSample Water,
    PlanetaryGeologyProfile Geology, PlanetaryAtmosphereSample Atmosphere);

public static class PlanetaryEnvironment
{
    public static PlanetaryPointEnvironment At(PlanetaryGeography.PlanetaryWorld world, GeodeticPosition location, double maximumDepthKm = 5)
    {
        location = PlanetaryCoordinates.Normalize(location);
        var surface = world.SampleSurface(location);
        var water = PlanetaryHydrology.At(world.Body.Id, location, surface);
        var material = PlanetaryGeology.Profile(world.Body.Id, world.Seed, location, surface, water, maximumDepthKm, world.Shape?.EquatorialRadiusKm);
        var air = world.SampleAtmosphere(location, surface);
        var clearance = location.HeightKm - surface.EllipsoidHeightKm;
        var liquidClearance = location.HeightKm - water.LiquidSurfaceHeightKm;
        var bedClearance = location.HeightKm - water.BedHeightKm;
        var depth = surface.EllipsoidHeightKm - location.HeightKm;
        return new(surface, clearance, depth is { } below ? Math.Max(0, below) : null, bedClearance, liquidClearance,
            world.SlopeDegrees(location), world.SlopeSpacingKm, water, material, air);
    }
}
