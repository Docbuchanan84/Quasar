namespace Quasar.Server;

internal static class PlanetaryEndpoints
{
    internal static void MapPlanetaryWorkspace(this WebApplication app)
    {
        app.MapGet("/api/lab/celestial/{bodyId}/definition", (string bodyId, LabSession session) =>
            Respond(() => session.PlanetaryDefinition(bodyId)));
        app.MapGet("/api/lab/planets/{bodyId}", (string bodyId, LabSession session) =>
            Respond(() => session.PlanetaryWorkspace(bodyId)));
        app.MapGet("/api/lab/planets/{bodyId}/entities/{entityId}/state",
            (string bodyId, string entityId, long atTicks, LabSession session) =>
                Respond(() => session.PlanetaryEntityAt(bodyId, entityId, atTicks)));
        app.MapPost("/api/lab/planets/{bodyId}/commands", (string bodyId, PlanetaryCommand command, LabSession session) =>
            Respond(() => session.ExecutePlanetary(bodyId, command)));
    }

    private static IResult Respond<T>(Func<T> operation)
    {
        try { return Results.Ok(operation()); }
        catch (KeyNotFoundException error) { return Results.NotFound(new { error = error.Message }); }
        catch (InvalidOperationException error) { return Results.Conflict(new { error = error.Message }); }
        catch (Exception error) when (error is ArgumentException or ArithmeticException)
        { return Results.BadRequest(new { error = error.Message }); }
    }
}
