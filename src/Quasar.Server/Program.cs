using System.Text.Json;
using System.Text.Json.Serialization;
using Lib.Net.Http.WebPush;
using Quasar.Server.GraphStudio;
using Quasar.Server.Notifications;
using Quasar.Server.Persistence;
using Quasar.Simulation;
using Quasar.Simulation.Graphs;

namespace Quasar.Server;

public static class QuasarHost
{
    public static void Main(string[] args) => Build(args).Run();

    public static WebApplication Build(string[] args) => Build(WebApplication.CreateBuilder(args));

    public static WebApplication Build(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton(TimeProvider.System);
        var paths = PersistencePaths.Resolve(builder.Environment, builder.Configuration);
        var settings = PersistenceSettings.Read(paths.SettingsFile);
        builder.Services.AddSingleton(settings);
        var geographyRoot = builder.Configuration["Quasar:Geography:DataRoot"]
            ?? Environment.GetEnvironmentVariable("QUASAR_GEOGRAPHY_DATA")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quasar", "geography");
        builder.Services.AddSingleton(sp => new PlanetarySurveyPacks(geographyRoot, problem =>
            sp.GetRequiredService<ILogger<PlanetarySurveyPacks>>().LogWarning("{Problem}", problem)));
        builder.Services.AddSingleton<PlanetaryGeographyWork>();
        builder.Services.AddResponseCompression();
        var campaignStore = new SqliteCampaignStore(paths.DataRoot, settings.Autosave.RecoveryCheckpoints);
        builder.Services.AddSingleton(campaignStore);
        builder.Services.AddSingleton<ICampaignStore>(campaignStore);
        builder.Services.AddSingleton(new ShellForegroundTracker(paths.DataRoot));
        var allowDevOmniscient = builder.Configuration.GetValue("Quasar:Universe:AllowDeveloperOmniscient", true);
        builder.Services.AddSingleton(sp => new UniverseSession(
            sp.GetRequiredService<SqliteCampaignStore>(),
            sp.GetRequiredService<PlanetarySurveyPacks>(),
            allowDevOmniscient,
            sp.GetRequiredService<TimeProvider>()));
        builder.Services.AddSingleton(sp => new LabSession(startWithWorld: false, clock: sp.GetRequiredService<TimeProvider>()));
        builder.Services.AddSingleton(sp => new CampaignLifecycle(sp.GetRequiredService<LabSession>(),
            sp.GetRequiredService<ICampaignStore>(), settings, sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<CampaignLifecycle>>(), paths.DataRoot, sp.GetRequiredService<PlanetarySurveyPacks>()));
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.RespectRequiredConstructorParameters = true;
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<CheckpointKind>(JsonNamingPolicy.CamelCase));
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<GeographyEvidence>(JsonNamingPolicy.CamelCase));
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<PlanetaryWaterCoverage>(JsonNamingPolicy.CamelCase));
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<PlanetaryLiquid>(JsonNamingPolicy.CamelCase));
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<PlanetaryMaterialPhase>(JsonNamingPolicy.CamelCase));
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<CompositionBasis>(JsonNamingPolicy.CamelCase));
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<GraphEntityTargetKind>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<GraphPropertyValueType>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<GraphEdgeDirectionality>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<GraphEdgeScope>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<GraphEdgeLocationKind>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<GraphBehaviorBindingKind>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<GraphValidationSeverity>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        });
        var graphStudioRoot = GraphStudioStore.ResolveDataRoot(builder.Configuration);
        builder.Services.AddSingleton(new GraphStudioStore(graphStudioRoot));
        builder.Services.AddHttpClient<GitHubRestPublishingTransport>(client => client.Timeout = TimeSpan.FromSeconds(15))
            .RemoveAllLoggers();
        builder.Services.AddSingleton<IGitHubPublishingTransport>(sp => sp.GetRequiredService<GitHubRestPublishingTransport>());
        builder.Services.AddSingleton(sp => new GraphStudioGitHubPublisher(
            sp.GetRequiredService<GraphStudioStore>(),
            sp.GetRequiredService<IGitHubPublishingTransport>(),
            builder.Environment.ContentRootPath));
        builder.Services.AddHostedService<CampaignRunner>();
        builder.Services.AddSingleton(new ArrivalSubscriptionStore(Path.Combine(paths.DataRoot, "arrival-notifications.json")));
        builder.Services.AddHttpClient<PushServiceClient>(client => client.Timeout = TimeSpan.FromSeconds(8))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(10)
            })
            .RemoveAllLoggers();
        builder.Services.AddSingleton<ArrivalNotifications>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<ArrivalNotifications>());
        builder.Services.AddHostedService<LabRunner>();
        builder.Services.AddHostedService<UniverseRunner>();
        var app = builder.Build();

        app.Use(async (context, next) =>
        {
            if (context.Request.Path == "/" || context.Request.Path == "/index.html"
                || context.Request.Path.StartsWithSegments("/campaign")
                || context.Request.Path.StartsWithSegments("/tools")
                || context.Request.Path.StartsWithSegments("/torch-designer")
                || context.Request.Path.StartsWithSegments("/galaxy-lab")
                || context.Request.Path.StartsWithSegments("/graph-studio")
                || context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.Headers.CacheControl = "no-store";
            }

            // No cross-origin command access. JSON plus this check prevents ambient-browser form commands.
            if (HttpMethods.IsPost(context.Request.Method) && context.Request.Path.StartsWithSegments("/api"))
            {
                var origin = context.Request.Headers.Origin.ToString();
                if (!context.Request.HasJsonContentType() || !Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                    || uri.Authority != context.Request.Host.Value
                    || (uri.Scheme != "http" && uri.Scheme != "https"))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
            }
            try { await next(context); }
            catch (CampaignUnavailableException error) { await CampaignEndpoints.Unavailable(error).ExecuteAsync(context); }
        });
        app.UseWhen(context => HttpMethods.IsGet(context.Request.Method)
            && (context.Request.Path.StartsWithSegments("/api/lab/planets")
                || context.Request.Path.StartsWithSegments("/api/universe/system/geography"))
            && context.Request.Path.Value?.Contains("/geography", StringComparison.Ordinal) == true,
            branch => branch.UseResponseCompression());
        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapGet("/api/health", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new
            {
                application = "Quasar",
                status = "ready",
                stage = "system-lab",
                serverTimeUtc = DateTimeOffset.UtcNow
            });
        });

        app.MapGet("/api/lab", (LabSession session) => session.Snapshot());
        app.MapGet("/api/lab/spacecraft/{shipId}/flight-path", (string shipId, LabSession session, CancellationToken cancellationToken) =>
        {
            try { return Results.Ok(session.ForecastFlight(shipId, cancellationToken)); }
            catch (ArgumentException error) { return Results.BadRequest(new { error = error.Message }); }
            catch (Exception error) when (error is InvalidOperationException or ArithmeticException)
            { return Results.Conflict(new { error = "Flight forecast is unavailable from this state." }); }
        });
        app.MapGet("/api/lab/sail-preview", (double? angleDegrees, int? durationSeconds, LabSession session, CancellationToken cancellationToken) =>
        {
            try { return Results.Ok(session.PreviewSail(angleDegrees, durationSeconds ?? 0, cancellationToken)); }
            catch (InvalidOperationException error) { return Results.Conflict(new { error = error.Message }); }
            catch (Exception error) when (error is ArgumentException or OverflowException)
            { return Results.BadRequest(new { error = error.Message }); }
        });
        app.MapGet("/api/lab/course-preview", (string destinationId, int? flightSeconds, double? maneuverBudget,
            string? mode, string? arrivalKind, int? preferredFlightSeconds, double? reservePercent, bool? lockFlightTime, string? shipId,
            LabSession session, CancellationToken cancellationToken) =>
        {
            try
            {
                return mode switch
                {
                    null when arrivalKind is null => Results.Ok(session.PreviewCourse(destinationId, flightSeconds ?? 21600, maneuverBudget)),
                    "auto" when flightSeconds is null && shipId is not null => Results.Ok(session.PreviewDestination(
                        new(shipId, destinationId, arrivalKind ?? "approach", maneuverBudget, preferredFlightSeconds, reservePercent,
                            lockFlightTime ?? false), cancellationToken)),
                    "auto" when flightSeconds is null => Results.Ok(session.PreviewAutomaticCourse(destinationId, maneuverBudget,
                        cancellationToken, arrivalKind ?? "approach", preferredFlightSeconds, reservePercent, lockFlightTime ?? false)),
                    _ => Results.BadRequest(new { error = "Use automatic mode without specifying a flight duration." })
                };
            }
            catch (InvalidOperationException error) { return Results.Conflict(new { error = error.Message }); }
            catch (Exception error) when (error is ArgumentException or OverflowException)
            { return Results.BadRequest(new { error = error.Message }); }
        });
        app.MapGet("/api/lab/course-availability", (string shipId, string destinationId, string arrivalKind, string instanceId,
            long revision, int? preferredFlightSeconds, double? reservePercent, bool? lockFlightTime,
            LabSession session, CancellationToken cancellationToken) =>
        {
            try
            {
                return Results.Ok(session.CheckDestination(new(shipId, destinationId, arrivalKind,
                    PreferredFlightSeconds: preferredFlightSeconds, ReservePercent: reservePercent, LockFlightTime: lockFlightTime ?? false),
                    instanceId, revision, cancellationToken));
            }
            catch (InvalidOperationException error) { return Results.Conflict(new { error = error.Message }); }
            catch (Exception error) when (error is ArgumentException or OverflowException)
            { return Results.BadRequest(new { error = error.Message }); }
        });
        app.MapGet("/api/lab/trajectory-preview", (string destinationId, int? flightSeconds, LabSession session) =>
        {
            try { return Results.Ok(session.PreviewTravel(destinationId, flightSeconds ?? 21600)); }
            catch (InvalidOperationException error) { return Results.Conflict(new { error = error.Message }); }
            catch (Exception error) when (error is ArgumentException or OverflowException)
            { return Results.BadRequest(new { error = error.Message }); }
        });
        app.MapGet("/api/lab/target-state", (string kind, string targetId, long atTicks, LabSession session) =>
        {
            try { return Results.Ok(session.TargetStateAt(kind, targetId, atTicks)); }
            catch (InvalidOperationException error) { return Results.Conflict(new { error = error.Message }); }
            catch (Exception error) when (error is ArgumentException or OverflowException)
            { return Results.BadRequest(new { error = error.Message }); }
        });
        app.MapGet("/api/lab/spacecraft/state", (long atTicks, LabSession session) =>
        {
            try { return Results.Ok(new { atTicks = atTicks.ToString(System.Globalization.CultureInfo.InvariantCulture), state = session.ShipStateAt(atTicks) }); }
            catch (InvalidOperationException error) { return Results.Conflict(new { error = error.Message }); }
            catch (ArgumentException error) { return Results.BadRequest(new { error = error.Message }); }
        });
        app.MapGet("/api/lab/celestial/{bodyId}/state", (string bodyId, long atTicks, LabSession session) =>
        {
            try
            {
                var state = session.CelestialStateAt(bodyId, atTicks);
                // Strings preserve exact ticks for clients whose JSON numbers cannot represent Int64.
                return Results.Ok(new
                {
                    bodyId,
                    atTicks = atTicks.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    state.PositionKm,
                    state.VelocityKmPerSecond
                });
            }
            catch (KeyNotFoundException) { return Results.NotFound(new { error = "Unknown celestial body." }); }
        });
        app.MapPost("/api/lab/commands", (LabCommand command, LabSession session) =>
        {
            try { return Results.Ok(session.Execute(command)); }
            catch (InvalidOperationException error) { return Results.Conflict(new { error = error.Message }); }
            catch (Exception error) when (error is ArgumentException or OverflowException)
            { return Results.BadRequest(new { error = "Invalid command: " + error.Message }); }
        });

        app.MapPlanetaryWorkspace();
        app.MapPlanetaryGeography();
        app.MapCampaignEndpoints();
        app.MapUniverseEndpoints();
        app.MapShellEndpoints();
        app.MapArrivalNotificationEndpoints();
        app.MapTorchDesigner();
        app.MapGraphStudioEndpoints();

        // If an accepted custom civilian-tech graph file exists alongside the host and differs
        // from the built-in 14-node baseline, validate and activate it safely at startup.
        var acceptedTechPath = Path.Combine(builder.Environment.ContentRootPath, "content", "graphs", "quasar-civilian-tech.graph.json");
        if (File.Exists(acceptedTechPath))
        {
            try
            {
                var fileJson = File.ReadAllText(acceptedTechPath).Replace("\r\n", "\n", StringComparison.Ordinal);
                var doc = GraphStudioCodec.Deserialize(fileJson);
                var normalizedFileJson = GraphStudioCodec.Serialize(doc);
                var builtInJson = GraphStudioCodec.Serialize(TechnologyCatalogGraphBridge.ExportExistingCatalog());
                if (!string.Equals(normalizedFileJson, builtInJson, StringComparison.Ordinal))
                {
                    var compiled = TechnologyCatalogGraphBridge.CompileTechnologyCatalog(doc);
                    if (compiled.Succeeded && compiled.Catalog is not null)
                        TechnologyCatalog.TryApplyValidatedOverride(compiled.Catalog, out _);
                }
            }
            catch
            {
                // Never break host startup over a malformed external graph file; retain built-in catalog.
            }
        }

        // Explicit SPA routes for the unified game interface; unknown /api/* paths keep API 404s.
        static IResult ServeAppIndex(IWebHostEnvironment env)
        {
            var webRoot = env.WebRootPath;
            if (string.IsNullOrEmpty(webRoot))
                return Results.NotFound();
            var index = Path.Combine(webRoot, "index.html");
            return File.Exists(index)
                ? Results.File(index, "text/html; charset=utf-8")
                : Results.NotFound();
        }
        app.MapGet("/campaign/{**rest}", (IWebHostEnvironment env) => ServeAppIndex(env));
        app.MapGet("/tools/{**rest}", (IWebHostEnvironment env) => ServeAppIndex(env));
        return app;
    }
}
