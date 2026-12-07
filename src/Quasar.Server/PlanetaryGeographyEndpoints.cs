using System.Text.Json.Serialization;
using Quasar.Simulation;

namespace Quasar.Server;

internal sealed record GeographyTile(int Level, int X, int Y, int Side, double?[] HeightsMetres, double?[] BedMetres,
    double?[] LiquidSurfacesMetres, string?[] HydrologyClasses, string?[] GeologyUnits, string?[] ResourceMaterials,
    double[][][]? RiverLines, string? WorldVersion = null, string? Source = null, string? VerticalDatum = null,
    double? TileSpacingKm = null, string?[]? BiomeIds = null, int[]? RiverOrders = null, double[]? RiverWidthsKm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] short[]? ResourceAbundance = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double?[]? ResourceDepthMetres = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] short[]? SurveyConfidence = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] short[]? SiteSuitability = null);

internal sealed class PlanetaryGeographyWork : IDisposable
{
    private readonly PlanetaryLocalGeographyService service = new();

    internal PlanetaryLocalGeographyService Service => service;

    internal Task<T> Run<T>(Func<T> run, CancellationToken cancellationToken) =>
        service.RunBoundedAsync(run, cancellationToken);

    internal async Task<GeographyTile> GetTile(PlanetaryGeography.PlanetaryWorld world, GeographyDescription description,
        int level, int x, int y, CancellationToken cancellationToken, string? scopeKey = null,
        ResourceOverlayProjection? resourceOverlay = null)
    {
        var tile = await service.GetTileAsync(world, level, x, y, scopeKey, cancellationToken, resourceOverlay);
        return new(tile.Level, tile.X, tile.Y, tile.Side, tile.HeightsMetres, tile.BedMetres,
            tile.LiquidSurfacesMetres, tile.HydrologyClasses, tile.GeologyUnits, tile.ResourceMaterials,
            tile.RiverLines, tile.WorldVersion, tile.Source, tile.VerticalDatum, tile.TileSpacingKm, tile.BiomeIds,
            tile.RiverOrders, tile.RiverWidthsKm, tile.ResourceAbundance, tile.ResourceDepthMetres,
            tile.SurveyConfidence, tile.SiteSuitability);
    }

    public void Dispose() => service.Dispose();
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
                    sample.Biome,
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
        catch (Exception error) when (error is GeographyBusyException or PlanetaryLocalGeographyBusyException)
        { return Results.Json(new { error = error.Message }, statusCode: 429); }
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
