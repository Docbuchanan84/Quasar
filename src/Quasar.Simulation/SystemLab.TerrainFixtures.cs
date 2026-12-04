using System.Collections.Immutable;

namespace Quasar.Simulation;

public sealed partial class SystemLab
{
    private const int MaximumTerrainSamples = 513;

    /// <summary>Resolve a confirmed terrain-relative placement before taking the simulation writer.</summary>
    public static GeodeticPosition ResolveTerrainPlacement(PlanetaryGeography.PlanetaryWorld world, PlanetaryEntityKind kind,
        GeodeticPosition requested)
    {
        requested = PlanetaryCoordinates.Normalize(requested);
        var ground = GroundAt(world, requested, allowWater: kind == PlanetaryEntityKind.AtmosphericVehicle);
        if (kind == PlanetaryEntityKind.AtmosphericVehicle)
        {
            if (requested.HeightKm is <= 0 or > 100)
                throw new ArgumentException("Enter a positive surface clearance in kilometres, up to 100 km.");
            return requested with { HeightKm = ground + requested.HeightKm };
        }
        return requested with { HeightKm = ground };
    }

    /// <summary>Validate the applicable leg at source scale and retain an immutable height profile for a ground vehicle.</summary>
    public static ImmutableArray<double> ResolveTerrainMovement(PlanetaryGeography.PlanetaryWorld world, PlanetaryEntitySample entity,
        GeodeticPosition target, double speedKmPerSecond, long now, CancellationToken cancellationToken = default)
    {
        if (world.Shape is not { DatumId: { } datum } shape || entity.Kind == PlanetaryEntityKind.Installation)
            throw new ArgumentException("This fixture does not support terrain movement.");
        var ground = entity.Kind == PlanetaryEntityKind.GroundVehicle;
        if (ground && !entity.TerrainRelative)
            throw new InvalidOperationException("Reposition this reference fixture on terrain before issuing a terrain movement order.");
        target = PlanetaryCoordinates.Normalize(target with { HeightKm = entity.Location.HeightKm });
        var provisional = new PlanetaryFixture(new(entity.Id, entity.BodyId, datum, entity.Kind, entity.Dimensions,
            entity.Location, entity.HeadingRadians, now, new(target, speedKmPerSecond)), shape);
        if (!provisional.HasLeg) return ground ? [entity.Location.HeightKm, entity.Location.HeightKm] : default;
        var segments = Math.Ceiling(provisional.ArcKm / world.SlopeSpacingKm);
        if (segments >= MaximumTerrainSamples)
            throw new ArgumentException("This terrain leg exceeds the source-scale sampling budget. Choose a nearer destination.");
        var count = (int)Math.Max(1, segments);
        var profile = ground ? ImmutableArray.CreateBuilder<double>(count + 1) : null;
        for (var index = 0; index <= count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var point = index == 0 ? entity.Location : index == count ? target : provisional.LocationAtFraction(index / (double)count);
            var terrain = GroundAt(world, point, allowWater: !ground);
            if (ground)
            {
                if (index == 0 && Math.Abs(terrain - point.HeightKm) > 0.005)
                    throw new InvalidOperationException("Reposition the vehicle on terrain to start this leg.");
                profile!.Add(index == 0 ? point.HeightKm : terrain);
            }
            else if (point.HeightKm <= terrain)
                throw new InvalidOperationException("The selected altitude fails the terrain clearance check along this leg.");
        }
        return profile is null ? default : profile.MoveToImmutable();
    }

    private static double GroundAt(PlanetaryGeography.PlanetaryWorld world, GeodeticPosition location, bool allowWater)
    {
        var surface = world.SampleSurface(location);
        if (surface.EllipsoidHeightKm is not { } ground)
            throw new InvalidOperationException("Terrain is unavailable here.");
        var water = PlanetaryHydrology.At(world.Body.Id, location, surface);
        if (water.Coverage is PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid or PlanetaryWaterCoverage.River)
        {
            if (!allowWater) throw new InvalidOperationException("Ground fixtures require solid land.");
            return water.LiquidSurfaceHeightKm ?? throw new InvalidOperationException("Liquid surface height is unavailable here.");
        }
        return ground;
    }
}
