using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using Quasar.Simulation;

namespace Quasar.Server;

internal sealed record GeographyTile(int Level, int X, int Y, int Side, double?[] HeightsMetres, double?[] BedMetres,
    double?[] LiquidSurfacesMetres, string?[] HydrologyClasses, string?[] GeologyUnits, string?[] ResourceMaterials,
    double[][][]? RiverLines);

internal sealed class PlanetaryGeographyWork : IDisposable
{
    private const int MaximumRequests = 24;
    private readonly SemaphoreSlim workers = new(4);
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 64 });
    private readonly ConcurrentDictionary<string, Lazy<Task<GeographyTile>>> pending = new(StringComparer.Ordinal);
    private int requests;

    internal async Task<T> Run<T>(Func<T> run, CancellationToken cancellationToken)
    {
        if (Interlocked.Increment(ref requests) > MaximumRequests)
        {
            Interlocked.Decrement(ref requests);
            throw new GeographyBusyException();
        }
        try
        {
            await workers.WaitAsync(cancellationToken);
            try { return await Task.Run(run, cancellationToken); }
            finally { workers.Release(); }
        }
        finally { Interlocked.Decrement(ref requests); }
    }

    internal Task<GeographyTile> GetTile(PlanetaryGeography.PlanetaryWorld world, GeographyDescription description,
        int level, int x, int y, CancellationToken cancellationToken)
    {
        var key = FormattableString.Invariant($"{description.Version}/{level}/{x}/{y}");
        if (cache.TryGetValue<GeographyTile>(key, out var tile) && tile is not null)
            return Task.FromResult(tile);
        cancellationToken.ThrowIfCancellationRequested();
        var entry = pending.GetOrAdd(key, _ => new(() => Generate()));
        return entry.Value.WaitAsync(cancellationToken);

        async Task<GeographyTile> Generate()
        {
            try
            {
                var result = await Run(() => SampleTile(world, level, x, y), CancellationToken.None);
                cache.Set(key, result, new MemoryCacheEntryOptions
                {
                    Size = 1,
                    SlidingExpiration = TimeSpan.FromMinutes(8),
                });
                return result;
            }
            finally { pending.TryRemove(key, out _); }
        }
    }

    private static GeographyTile SampleTile(PlanetaryGeography.PlanetaryWorld world, int level, int x, int y)
    {
        const int side = 33;
        var rows = 1 << level;
        var totalIntervals = (side - 1) * rows;
        var spacing = world.Shape!.EquatorialRadiusKm * Math.PI / totalIntervals;
        var length = side * side;
        var relief = new double?[length];
        var bed = new double?[length];
        var liquid = new double?[length];
        var hydro = new string?[length];
        var geology = new string?[length];
        var resources = new string?[length];
        for (var row = 0; row < side; row++)
        {
            for (var column = 0; column < side; column++)
            {
                var globalY = y * (side - 1) + row;
                var globalX = ((x * (side - 1) + column) % (2 * totalIntervals));
                var point = new GeodeticPosition(Math.PI * (0.5 - (double)globalY / totalIntervals),
                    Math.PI * ((double)globalX / totalIntervals - 1), 0);
                var surface = world.SampleSurface(point, spacing);
                var water = PlanetaryHydrology.At(world.Body.Id, point, surface);
                var unit = PlanetaryGeology.SurfaceUnit(world.Body.Id, world.Seed, point, surface, water);
                var index = row * side + column;
                relief[index] = Metres(surface.NamedElevationKm);
                var datumOffset = surface.NamedElevationKm - surface.EllipsoidHeightKm;
                bed[index] = Metres(water.BedHeightKm + datumOffset);
                liquid[index] = Metres(water.LiquidSurfaceHeightKm + datumOffset);
                hydro[index] = HydroName(water.Coverage);
                geology[index] = unit?.Name;
                resources[index] = unit is null ? null
                    : PlanetaryGeology.TileResource(world.Body.Id, world.Seed, point, surface, water, world.Shape.EquatorialRadiusKm);
            }
        }
        var tileDegrees = 180d / rows;
        var west = x * tileDegrees - 180;
        var north = 90 - y * tileDegrees;
        var rivers = world.MappedRiverLines(west, north - tileDegrees, west + tileDegrees, north);
        return new(level, x, y, side, relief, bed, liquid, hydro, geology, resources, rivers);

        static double? Metres(double? height) => height is { } value ? Math.Round(value * 1000, 1) : null;
    }

    private static string? HydroName(PlanetaryWaterCoverage coverage) => coverage switch
    {
        PlanetaryWaterCoverage.Ocean => "ocean",
        PlanetaryWaterCoverage.InlandLiquid => "inlandLiquid",
        PlanetaryWaterCoverage.River => "river",
        PlanetaryWaterCoverage.GroundedIce => "groundedIce",
        PlanetaryWaterCoverage.FloatingIce => "floatingIce",
        PlanetaryWaterCoverage.Dry => "dry",
        _ => null,
    };

    public void Dispose()
    {
        workers.Dispose();
        cache.Dispose();
    }
}

internal sealed class GeographyBusyException : Exception
{
    public GeographyBusyException() : base("Planetary geography is busy. Retry in a moment.") { }
}

internal static class PlanetaryGeographyEndpoints
{
    internal static void MapPlanetaryGeography(this WebApplication app)
    {
        var routes = app.MapGroup("/api/lab/planets/{bodyId}/geography");
        routes.MapGet("", (string bodyId, LabSession session) =>
            PlanetaryEndpoints.Respond(() => session.CaptureGeography(bodyId).World.Describe()));
        routes.MapGet("/point", (string bodyId, double latitudeDegrees, double longitudeDegrees, double? heightKm,
            double? depthKm, string? version, LabSession session, PlanetaryGeographyWork work, CancellationToken cancellationToken) =>
            Read(async () =>
            {
                var (instanceId, world) = session.CaptureGeography(bodyId);
                var definition = world.Describe();
                RequireVersion(version, definition);
                var point = PlanetaryCoordinates.Normalize(new GeodeticPosition(double.DegreesToRadians(latitudeDegrees),
                    double.DegreesToRadians(longitudeDegrees % 360), heightKm ?? 0));
                var result = await work.Run(() => (Sample: PlanetaryEnvironment.At(world, point, depthKm ?? 5),
                    NearbyRiverName: world.MappedRiverNear(point)), cancellationToken);
                var sample = result.Sample;
                return Results.Ok(new
                {
                    bodyId,
                    definition.Version,
                    instanceId,
                    LatitudeDegrees = double.RadiansToDegrees(point.LatitudeRadians),
                    LongitudeDegrees = double.RadiansToDegrees(point.LongitudeRadians),
                    point.HeightKm,
                    sample.Surface.NamedElevationKm,
                    sample.Surface.EllipsoidHeightKm,
                    sample.ClearanceKm,
                    sample.DepthBelowGroundKm,
                    sample.ClearanceAboveBedKm,
                    sample.ClearanceAboveLiquidKm,
                    sample.SlopeDegrees,
                    sample.SlopeSpacingKm,
                    definition.VerticalDatum,
                    definition.Source,
                    sample.Surface.Evidence,
                    definition.EffectiveResolutionKm,
                    VerticalUncertaintyMetres = world.VerticalUncertaintyMetres(sample.Surface.Evidence),
                    sample.Water,
                    sample.Geology,
                    sample.Atmosphere,
                    result.NearbyRiverName,
                });
            }));
        routes.MapGet("/tiles/{level:int}/{x:int}/{y:int}", (string bodyId, int level, int x, int y, string? version,
            LabSession session, PlanetaryGeographyWork work, HttpContext context, CancellationToken cancellationToken) =>
            Read(async () =>
            {
                var world = session.CaptureGeography(bodyId).World;
                var definition = world.Describe();
                RequireVersion(version, definition);
                if (!definition.HasTerrain) return Results.NotFound(new { error = definition.Status });
                if (level < 0 || level > definition.MaxTileLevel || x < 0 || x >= (2 << level) || y < 0 || y >= (1 << level))
                    return Results.BadRequest(new { error = "Invalid visible tile address." });
                var tile = await work.GetTile(world, definition, level, x, y, cancellationToken);
                if (version is not null && tile.HeightsMetres.Any(height => height.HasValue))
                    context.Response.Headers.CacheControl = "private, max-age=300";
                return Results.Ok(tile);
            }));
        app.MapGet("/api/lab/planetary-materials", () => Results.Ok(PlanetaryGeology.Materials));
    }

    private static void RequireVersion(string? expected, GeographyDescription definition)
    {
        if (expected is not null && expected != definition.Version)
            throw new InvalidOperationException("The planetary geography changed. Refresh the world definition.");
    }

    private static async Task<IResult> Read(Func<Task<IResult>> read)
    {
        try { return await read(); }
        catch (KeyNotFoundException error) { return Results.NotFound(new { error = error.Message }); }
        catch (GeographyBusyException error) { return Results.Json(new { error = error.Message }, statusCode: 429); }
        catch (InvalidOperationException error) { return Results.Conflict(new { error = error.Message }); }
        catch (Exception error) when (error is ArgumentException or ArithmeticException)
        { return Results.BadRequest(new { error = error.Message }); }
    }
}

public sealed partial class LabSession
{
    internal (string InstanceId, PlanetaryGeography.PlanetaryWorld World) CaptureGeography(string bodyId)
    {
        lock (gate) return (instanceId, RequireWorld().Geography.Resolve(bodyId));
    }
}
