using Quasar.Server.Persistence;
using Quasar.Simulation;

namespace Quasar.Server;

internal static class UniverseEndpoints
{
    public const string DeveloperViewHeader = "X-Quasar-Developer-View";

    internal static void MapUniverseEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/universe");

        api.MapGet("/status", (UniverseSession session) => Results.Ok(session.Status()));
        api.MapGet("/presets", () => Results.Ok(UniverseSession.Presets));
        api.MapGet("/vessel-classes", () => Results.Ok(SystemFlightOperations.VesselClasses));
        api.MapGet("/campaigns", (UniverseSession session) => Results.Ok(session.ListSeededCampaigns()));

        api.MapPost("/campaigns/new", (CreateSeededRequest request, UniverseSession session, ShellForegroundTracker foreground) =>
            Handle(() =>
            {
                var created = session.CreateCampaign(request.DisplayName, request.SeedHex, request.PresetId, request.ActivateSol ?? true);
                if (created.Campaign is { } info) foreground.Set("seeded", info.Id);
                return Results.Json(created, statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/campaigns/save", (SaveSeededRequest request, UniverseSession session) =>
            Handle(() => Results.Json(
                session.SaveNamed(request.Version, request.Label),
                statusCode: StatusCodes.Status201Created)));

        api.MapPost("/campaigns/save-as", (SaveAsSeededRequest request, UniverseSession session, ShellForegroundTracker foreground) =>
            Handle(() =>
            {
                var created = session.SaveAsNewCampaign(request.Version, request.DisplayName);
                if (created.Campaign is { } info) foreground.Set("seeded", info.Id);
                return Results.Json(created, statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/campaigns/load", (LoadSeededRequest request, UniverseSession session, ShellForegroundTracker foreground) =>
            Handle(() =>
            {
                var loaded = session.LoadCampaign(request.Version, request.CampaignId, request.CheckpointId);
                if (loaded.Campaign is { } info) foreground.Set("seeded", info.Id);
                return Results.Ok(loaded);
            }));

        api.MapGet("/galaxy", (string? mode, string? observerId, double? centerX, double? centerY, double? centerZ,
            double? radiusParsecs, double? minX, double? minY, double? minZ, double? maxX, double? maxY, double? maxZ,
            int? limit, string? cursor, bool? includeSummary, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                var anyBounds = minX.HasValue || minY.HasValue || minZ.HasValue || maxX.HasValue || maxY.HasValue || maxZ.HasValue;
                if (anyBounds)
                {
                    if (!(minX.HasValue && minY.HasValue && minZ.HasValue && maxX.HasValue && maxY.HasValue && maxZ.HasValue))
                        throw new ArgumentException("AABB galaxy queries require all six minX/minY/minZ/maxX/maxY/maxZ parameters.");
                    return Results.Ok(session.QueryGalaxyBounds(observer, minX.Value, minY.Value, minZ.Value,
                        maxX.Value, maxY.Value, maxZ.Value, limit ?? 100, cursor, includeSummary ?? false));
                }
                return Results.Ok(session.QueryGalaxy(observer, centerX ?? 0, centerY ?? 0, centerZ ?? 0,
                    radiusParsecs ?? 100.0, limit ?? 100, cursor, includeSummary ?? false));
            }));

        api.MapGet("/galaxy/nearest", (string? mode, string? observerId, double? x, double? y, double? z,
            double? maxRadiusParsecs, int? count, bool? includeSummary, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.QueryNearestSystems(observer, x ?? 0, y ?? 0, z ?? 0,
                    maxRadiusParsecs ?? 50.0, count ?? 10, includeSummary ?? false));
            }));

        api.MapGet("/events", (string? mode, string? observerId, int? limit, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.GetEvents(observer, limit ?? 100));
            }));

        api.MapGet("/system/definition", (string systemId, string? mode, string? observerId,
            int? sectorX, int? sectorY, int? sectorZ, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                var hint = SectorHint(sectorX, sectorY, sectorZ);
                return Results.Ok(session.GetSystemDefinition(observer, systemId, hint));
            }));

        api.MapGet("/system/snapshot", (string systemId, string? mode, string? observerId,
            int? sectorX, int? sectorY, int? sectorZ, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                var hint = SectorHint(sectorX, sectorY, sectorZ);
                return Results.Ok(session.GetSystemSnapshot(observer, systemId, hint));
            }));

        api.MapGet("/system/geography", (string systemId, string bodyId,
            string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                var (_, _, world, _) = session.CaptureScopedGeography(observer, systemId, bodyId, SectorHint(sectorX, sectorY, sectorZ));
                return Results.Ok(world.Describe());
            }));

        api.MapGet("/system/geography/point", (string systemId, string bodyId,
            double latitudeDegrees, double longitudeDegrees, double? heightKm, double? depthKm, string? version,
            string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session, PlanetaryGeographyWork work, CancellationToken cancellationToken) =>
            HandleAsync(async () =>
            {
                var observer = Authorize(context, session, mode, observerId);
                var (instanceId, _, world, overlay) = session.CaptureScopedGeography(observer, systemId, bodyId, SectorHint(sectorX, sectorY, sectorZ));
                var definition = world.Describe();
                RequireVersion(version, definition);
                var point = PlanetaryCoordinates.Normalize(new GeodeticPosition(
                    double.DegreesToRadians(latitudeDegrees),
                    double.DegreesToRadians(longitudeDegrees % 360.0),
                    heightKm ?? 0.0));
                var canonical = await work.Service.QueryPointAsync(world, point, depthKm ?? 5.0, cancellationToken);
                var sample = canonical.Sample;
                var projectedGeology = overlay.ProjectPointGeology(sample.Geology, point);
                var reservoirs = overlay.CanInspectReservoirs
                    ? PlanetaryResourceCatalog.EvaluateEnvironmentalReservoirs(world, point, sample)
                    : [];
                context.Response.Headers.CacheControl = "private, no-store";
                return Results.Ok(new
                {
                    systemId,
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
                    canonical.VerticalUncertaintyMetres,
                    sample.Water,
                    Geology = projectedGeology,
                    Atmosphere = overlay.CanInspectReservoirs ? sample.Atmosphere : sample.Atmosphere with { Constituents = [] },
                    sample.Biome,
                    canonical.NearbyRiverName,
                    BodySurveyLevel = overlay.BodyLevel.ToString(),
                    overlay.SurveyRevision,
                    EnvironmentalReservoirs = reservoirs,
                });
            }));

        api.MapGet("/system/geography/tiles/{level:int}/{x:int}/{y:int}",
            (string systemId, string bodyId, int level, int x, int y, string? version,
            string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session, PlanetaryGeographyWork work, CancellationToken cancellationToken) =>
            HandleAsync(async () =>
            {
                var observer = Authorize(context, session, mode, observerId);
                var (_, scopeKey, world, overlay) = session.CaptureScopedGeography(observer, systemId, bodyId, SectorHint(sectorX, sectorY, sectorZ));
                var definition = world.Describe();
                RequireVersion(version, definition);
                if (!definition.HasTerrain)
                    return Results.NotFound(new { error = definition.Status });
                if (level < 0 || level > definition.MaxTileLevel || x < 0 || x >= (2 << level) || y < 0 || y >= (1 << level))
                    return Results.BadRequest(new { error = "Invalid visible tile address." });
                var tile = await work.GetTile(world, definition, level, x, y, cancellationToken, scopeKey, overlay);
                context.Response.Headers.CacheControl = "private, no-store";
                return Results.Ok(tile);
            }));

        api.MapPost("/clock/advance", (AdvanceUniverseRequest request, UniverseSession session) =>
            Handle(() =>
            {
                var (status, advance) = session.AdvanceClock(request.Version, request.DeltaSeconds);
                return Results.Ok(new { status, advance });
            }));

        api.MapPost("/clock/command", (ClockCommandRequest request, UniverseSession session) =>
            Handle(() => Results.Ok(session.ExecuteClockCommand(request.Version, request.Operation,
                request.DurationSeconds, request.Mode, request.RealTime))));

        api.MapGet("/spacecraft/flight-path", (string systemId, string shipId, string? mode, string? observerId,
            int? sectorX, int? sectorY, int? sectorZ, HttpContext context, UniverseSession session, CancellationToken cancellationToken) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.ForecastFlight(observer, systemId, SectorHint(sectorX, sectorY, sectorZ), shipId, cancellationToken));
            }));

        api.MapGet("/spacecraft/sail-preview", (string systemId, string shipId, double? angleDegrees, int? durationSeconds,
            string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session, CancellationToken cancellationToken) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.PreviewSail(observer, systemId, SectorHint(sectorX, sectorY, sectorZ), shipId,
                    angleDegrees, durationSeconds ?? 0, cancellationToken));
            }));

        api.MapGet("/spacecraft/course-preview", (string systemId, string shipId, string destinationId,
            string? arrivalKind, double? maneuverBudget, int? preferredFlightSeconds, double? reservePercent,
            bool? lockFlightTime, string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session, CancellationToken cancellationToken) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                var order = new DestinationOrder(shipId, destinationId, arrivalKind ?? "approach", maneuverBudget,
                    preferredFlightSeconds, reservePercent, lockFlightTime ?? false);
                return Results.Ok(session.PreviewDestination(observer, systemId, SectorHint(sectorX, sectorY, sectorZ), order, cancellationToken));
            }));

        api.MapGet("/spacecraft/course-availability", (string systemId, string shipId, string destinationId,
            string arrivalKind, string instanceId, long revision, int? preferredFlightSeconds, double? reservePercent,
            bool? lockFlightTime, string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session, CancellationToken cancellationToken) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                var order = new DestinationOrder(shipId, destinationId, arrivalKind,
                    PreferredFlightSeconds: preferredFlightSeconds, ReservePercent: reservePercent, LockFlightTime: lockFlightTime ?? false);
                return Results.Ok(session.CheckDestination(observer, systemId, SectorHint(sectorX, sectorY, sectorZ), order,
                    instanceId, revision, cancellationToken));
            }));

        api.MapPost("/spacecraft/spawn", (SpawnVesselRequest request, UniverseSession session) =>
            Handle(() =>
            {
                if (string.IsNullOrWhiteSpace(request.SystemId))
                    throw new ArgumentException("systemId is required.");
                return Results.Json(
                    session.SpawnVessel(request.Version, request.SystemId,
                        SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                        request.VesselClass, request.AnchorBodyId, request.DisplayName, request.ObserverId),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/spacecraft/command", (SpacecraftCommandRequest request, UniverseSession session) =>
            Handle(() =>
            {
                if (string.IsNullOrWhiteSpace(request.SystemId))
                    throw new ArgumentException("systemId is required.");
                return Results.Ok(session.ExecuteSpacecraftCommand(request.Version, request.SystemId, request.Operation,
                    request.ShipId, request.PreviewId, request.BurnDirection, request.BurnSeconds, request.TorchDesign));
            }));

        api.MapPost("/system/activate", (ActivateSystemRequest request, UniverseSession session) =>
            Handle(() =>
            {
                if (string.IsNullOrWhiteSpace(request.SystemId))
                    throw new ArgumentException("systemId is required.");
                if (!string.IsNullOrWhiteSpace(request.TargetScopeSystemId)
                    && !string.Equals(request.TargetScopeSystemId, request.SystemId, StringComparison.Ordinal))
                    throw new ArgumentException("Command target scope does not match systemId.");
                return Results.Ok(session.ActivateSystem(request.Version, request.SystemId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ), request.IncludeScoutShip ?? true));
            }));

        api.MapPost("/system/deactivate", (DeactivateSystemRequest request, UniverseSession session) =>
            Handle(() =>
            {
                if (string.IsNullOrWhiteSpace(request.SystemId))
                    throw new ArgumentException("systemId is required.");
                return Results.Ok(session.DeactivateSystem(request.Version, request.SystemId));
            }));

        api.MapPost("/knowledge/survey", (RecordSurveyRequest request, UniverseSession session) =>
            Handle(() =>
            {
                var level = ParseLevel(request.Level);
                return Results.Ok(session.RecordSurvey(request.Version, request.ObserverId ?? "civ-sol",
                    request.SystemId, level, request.LocalBodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ)));
            }));

        api.MapGet("/assets", (string? mode, string? observerId,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.GetCampaignAssets(observer));
            }));

        api.MapGet("/system/planetary/summary", (string systemId,
            string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.GetSystemTerrestrialSummary(observer, systemId, SectorHint(sectorX, sectorY, sectorZ)));
            }));

        api.MapGet("/system/planetary/entities", (string systemId, string bodyId,
            string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.GetPlanetaryEntities(observer, systemId, bodyId, SectorHint(sectorX, sectorY, sectorZ)));
            }));

        api.MapPost("/system/planetary/validate", (ValidatePlanetaryPlacementRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.ValidatePlanetaryPlacement(observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                    request.Kind, request.LatitudeDegrees, request.LongitudeDegrees,
                    request.HeadingDegrees ?? 0, request.DepthMetres, request.ExcludeEntityId,
                    request.MobilityProfile, request.AltitudeKm));
            }));

        api.MapPost("/system/planetary/place", (PlacePlanetaryEntityRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.PlacePlanetaryEntity(request.Version, observer, request.SystemId, request.BodyId,
                        SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                        request.Kind, request.LatitudeDegrees, request.LongitudeDegrees,
                        request.HeadingDegrees ?? 0, request.DepthMetres, request.Label,
                        request.Quantity, request.AltitudeKm, request.MobilityProfile,
                        request.ParentOrganizationId, request.Notifications),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/system/planetary/configure", (ConfigurePlanetaryEntityRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.ConfigurePlanetaryEntity(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                    request.EntityId, request.Label, request.Quantity, request.MobilityProfile,
                    request.ParentOrganizationId, request.Notifications));
            }));

        api.MapPost("/system/planetary/route/preview", (PreviewPlanetaryRouteRequest request,
            HttpContext context, UniverseSession session, CancellationToken cancellationToken) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.PreviewPlanetaryRoute(observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                    request.EntityId, request.Waypoints ?? [], request.RouteMode,
                    request.OrderedSpeedMps, request.TargetDepthMetres, request.TargetAltitudeKm, cancellationToken));
            }));

        api.MapPost("/system/planetary/order", (PlanetaryOrderRequest request,
            HttpContext context, UniverseSession session, CancellationToken cancellationToken) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.ExecutePlanetaryOrder(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                    request.EntityId, request.Operation, request.HeadingDegrees, request.OrderedSpeedMps,
                    request.TargetDepthMetres, request.TargetAltitudeKm, request.Waypoints, request.RouteMode, cancellationToken));
            }));

        api.MapPost("/system/planetary/reposition", (RepositionPlanetaryEntityRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.RepositionPlanetaryEntity(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                    request.EntityId, request.LatitudeDegrees, request.LongitudeDegrees,
                    request.HeadingDegrees ?? 0, request.DepthMetres, request.AltitudeKm));
            }));

        api.MapPost("/system/planetary/remove", (RemovePlanetaryEntityRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.RemovePlanetaryEntity(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ), request.EntityId));
            }));

        api.MapGet("/economy/materials", () => Results.Ok(EconomyMaterials.All));

        api.MapGet("/economy/resources", (string systemId, string bodyId,
            double? latitudeDegrees, double? longitudeDegrees, double? heightKm,
            string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                context.Response.Headers.CacheControl = "private, no-store";
                return Results.Ok(session.GetBodyResources(observer, systemId, bodyId,
                    SectorHint(sectorX, sectorY, sectorZ), latitudeDegrees, longitudeDegrees, heightKm));
            }));

        api.MapPost("/economy/survey/start", (StartResourceSurveyRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.StartResourceSurvey(request.Version, observer, request.SystemId, request.BodyId,
                        SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                        request.Kind, request.LatitudeDegrees, request.LongitudeDegrees, request.TargetDepositId),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/economy/extractor/configure", (ConfigureExtractorRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.ConfigureExtractor(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                    request.EntityId, request.ModeKind, request.CommodityId, request.TargetDepositId,
                    request.NominalRateKgPerHour, request.StorageCapacityKg, request.Enabled ?? true));
            }));

        api.MapGet("/economy/catalog", (UniverseSession session) => Results.Ok(session.GetEconomyCatalog()));

        api.MapGet("/economy/facilities", (string systemId, string bodyId,
            string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.GetBodyFacilities(observer, systemId, bodyId,
                    SectorHint(sectorX, sectorY, sectorZ)));
            }));

        api.MapPost("/economy/facilities/initialize", (InitializeFacilityRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.InitializeFacility(request.Version, observer, request.SystemId, request.BodyId,
                        SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                        request.EntityId, request.Name, request.StarterModuleBlueprints,
                        request.SeedWorkforceCapacity, request.StartOperational ?? true),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/economy/facilities/module/queue", (QueueFacilityModuleRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.QueueFacilityModule(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                    request.FacilityId, request.BlueprintId, request.Scale ?? 1.0));
            }));

        api.MapPost("/economy/facilities/order/set", (SetFacilityOrderRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.SetFacilityOrder(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                    request.FacilityId, request.RecipeId, request.Priority ?? 5, request.OrderMode ?? "Continuous",
                    request.TargetBatches, request.Enabled ?? true, request.ExistingOrderId));
            }));

        api.MapPost("/economy/facilities/order/remove", (RemoveFacilityOrderRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.RemoveFacilityOrder(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                    request.FacilityId, request.OrderId));
            }));

        api.MapPost("/economy/facilities/inventory/transfer", (TransferFacilityStockRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.TransferFacilityStock(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                    request.FromFacilityId, request.ToFacilityId, request.CommodityId, request.MassKg,
                    request.AllowPartial ?? false));
            }));

        api.MapGet("/economy/logistics", (string systemId, string bodyId,
            string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.GetBodyLogistics(observer, systemId, bodyId,
                    SectorHint(sectorX, sectorY, sectorZ)));
            }));

        api.MapPost("/economy/logistics/haul", (AssignHaulOrderRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.AssignHaulOrder(request.Version, observer, request.SystemId, request.BodyId,
                        SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                        request.CarrierEntityId, request.OriginFacilityId, request.DestinationFacilityId,
                        request.CommodityId, request.TargetMassKg, request.Repeat ?? false),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/economy/logistics/cancel", (CancelHaulOrderRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.CancelHaulOrder(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ), request.OrderId));
            }));

        api.MapPost("/economy/infrastructure/build", (BuildInfrastructureRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.BuildInfrastructure(request.Version, observer, request.SystemId, request.BodyId,
                        SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                        request.Kind, request.FromFacilityId, request.ToFacilityId, request.CommodityId),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapGet("/economy/spaceport/estimate", (string systemId, string surfaceBodyId, double payloadMassKg,
            bool? isAscent, string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.EstimateSurfaceToOrbit(observer, systemId, surfaceBodyId,
                    SectorHint(sectorX, sectorY, sectorZ), payloadMassKg, isAscent ?? true));
            }));

        api.MapPost("/economy/spaceport/transfer", (SurfaceToOrbitTransferRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.LaunchSurfaceToOrbit(request.Version, observer, request.SystemId, request.SurfaceBodyId,
                        request.SurfaceFacilityId, request.OrbitalBodyId, request.OrbitalFacilityId,
                        request.IsAscent, request.CommodityId, request.MassKg,
                        SectorHint(request.SectorX, request.SectorY, request.SectorZ)),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/economy/spacecraft/dock", (DockSpacecraftRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.DockSpacecraft(request.Version, observer, request.SystemId, request.BodyId,
                    request.ShipId, request.OrbitalFacilityId, SectorHint(request.SectorX, request.SectorY, request.SectorZ)));
            }));

        api.MapPost("/economy/spacecraft/undock", (UndockSpacecraftRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.UndockSpacecraft(request.Version, observer, request.SystemId, request.BodyId,
                    request.ShipId, SectorHint(request.SectorX, request.SectorY, request.SectorZ)));
            }));

        api.MapPost("/economy/spacecraft/cargo", (TransferSpacecraftCargoRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.TransferSpacecraftCargo(request.Version, observer, request.SystemId, request.BodyId,
                    request.ShipId, request.CommodityId, request.MassKg, request.LoadOntoShip,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ)));
            }));

        api.MapPost("/economy/spacecraft/refuel", (RefuelSpacecraftFromDockRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.RefuelSpacecraftFromDock(request.Version, observer, request.SystemId, request.BodyId,
                    request.ShipId, request.RequestedMassKg, SectorHint(request.SectorX, request.SectorY, request.SectorZ)));
            }));

        api.MapPost("/economy/resupply/set", (SetResupplyPolicyRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.SetResupplyPolicy(request.Version, observer, request.SystemId, request.BodyId,
                        SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                        request.SourceFacilityId, request.DestinationFacilityId, request.CommodityId,
                        request.MinStockKg, request.TargetStockKg, request.Domain,
                        request.PreferredCarrierEntityId, request.Enabled ?? true),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/economy/resupply/remove", (RemoveResupplyPolicyRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.RemoveResupplyPolicy(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ), request.PolicyId));
            }));

        api.MapPost("/economy/corridor/create", (CreateCorridorServiceRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.CreateCorridorService(request.Version, observer, request.SystemId, request.BodyId,
                        SectorHint(request.SectorX, request.SectorY, request.SectorZ),
                        request.Domain, request.OriginFacilityId, request.DestinationFacilityId,
                        request.CommodityId, request.VehicleCount),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/economy/corridor/toggle", (ToggleCorridorServiceRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.ToggleCorridorService(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ), request.ServiceId, request.Active));
            }));

        api.MapPost("/economy/corridor/remove", (RemoveCorridorServiceRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.RemoveCorridorService(request.Version, observer, request.SystemId, request.BodyId,
                    SectorHint(request.SectorX, request.SectorY, request.SectorZ), request.ServiceId));
            }));

        api.MapGet("/economy/population", (string systemId, string bodyId,
            string? mode, string? observerId, int? sectorX, int? sectorY, int? sectorZ,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.GetBodyPopulation(observer, systemId, bodyId,
                    SectorHint(sectorX, sectorY, sectorZ)));
            }));

        api.MapPost("/economy/population/priority", (SetWorkforcePriorityRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.SetFacilityWorkforcePriority(request.Version, observer, request.SystemId, request.BodyId,
                    request.FacilityId, request.Priority, SectorHint(request.SectorX, request.SectorY, request.SectorZ)));
            }));

        api.MapPost("/economy/population/relocate", (RelocatePopulationRequest request,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.RelocatePopulationCohort(request.Version, observer, request.SystemId, request.OriginBodyId,
                        request.OriginFacilityId, request.DestinationBodyId, request.DestinationFacilityId,
                        request.SkillTier, request.Count, SectorHint(request.SectorX, request.SectorY, request.SectorZ)),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapGet("/engineering/state", (string? mode, string? observerId, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.GetEngineeringState(observer));
            }));

        api.MapPost("/engineering/preview", (PreviewComponentDesignRequest request, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.PreviewComponentDesign(observer, request.Family, request.Name ?? "",
                    request.Parameters ?? new Dictionary<string, double>()));
            }));

        api.MapPost("/engineering/design/save", (SaveComponentDesignRequest request, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.SaveComponentDesign(request.Version, observer, request.Family, request.Name,
                        request.Parameters ?? new Dictionary<string, double>(), request.ExistingDesignId, request.RequireValidated ?? true),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/engineering/assembly/save", (SaveAssemblyDesignRequest request, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.SaveAssemblyDesign(request.Version, observer, request.Kind, request.Name,
                        request.Components ?? [], request.ExistingAssemblyId),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/engineering/manufacture", (ManufactureDesignRequest request, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.ManufactureComponentDesign(request.Version, observer, request.FacilityId, request.DesignId, request.DesignRevision),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapPost("/engineering/install", (InstallHardwareRequest request, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.InstallManufacturedHardware(request.Version, observer, request.HardwareItemId, request.TargetId));
            }));

        api.MapPost("/engineering/research/start", (StartResearchRequest request, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Json(
                    session.StartTechnologyResearch(request.Version, observer, request.LabFacilityId, request.TechId),
                    statusCode: StatusCodes.Status201Created);
            }));

        api.MapGet("/economy/summary", (string? mode, string? observerId,
            HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, mode, observerId);
                return Results.Ok(session.GetEconomyOverview(observer));
            }));

        api.MapPost("/engineering/torch/refit", (RefitSeededTorchRequest request, HttpContext context, UniverseSession session) =>
            Handle(() =>
            {
                var observer = Authorize(context, session, request.Mode, request.ObserverId);
                return Results.Ok(session.RefitSeededSpacecraftTorch(request.Version, observer, request.SystemId, request.ShipId,
                    request.Design, SectorHint(request.SectorX, request.SectorY, request.SectorZ)));
            }));

        api.MapOperationsEndpoints(Authorize, Handle);
    }

    private static UniverseObserver Authorize(HttpContext context, UniverseSession session, string? mode, string? observerId)
    {
        var header = context.Request.Headers[DeveloperViewHeader].ToString();
        var hasDeveloperHeader = string.Equals(header, "1", StringComparison.Ordinal)
            || string.Equals(header, "true", StringComparison.OrdinalIgnoreCase);
        return session.AuthorizeObserver(mode, observerId, hasDeveloperHeader);
    }

    private static SectorAddress? SectorHint(int? x, int? y, int? z) =>
        x.HasValue && y.HasValue && z.HasValue ? new SectorAddress(x.Value, y.Value, z.Value) : null;

    private static SystemKnowledgeLevel ParseLevel(string? text) =>
        (text?.Trim().ToLowerInvariant()) switch
        {
            "detected" => SystemKnowledgeLevel.Detected,
            "visited" => SystemKnowledgeLevel.Visited,
            "surveyed" => SystemKnowledgeLevel.Surveyed,
            _ => throw new ArgumentException("Survey level must be 'detected', 'visited', or 'surveyed'.")
        };

    private static void RequireVersion(string? expected, GeographyDescription definition)
    {
        if (expected is not null && expected != definition.Version)
            throw new InvalidOperationException("The planetary geography changed. Refresh the world definition.");
    }

    private static IResult Handle(Func<IResult> operation)
    {
        try { return operation(); }
        catch (UniverseForbiddenException error) { return Results.Json(new { code = "forbidden", error = error.Message }, statusCode: StatusCodes.Status403Forbidden); }
        catch (CampaignUnavailableException error) { return CampaignEndpoints.Unavailable(error); }
        catch (KeyNotFoundException error) { return Results.NotFound(new { code = "not_found", error = error.Message }); }
        catch (CheckpointConflictException error) { return Results.Conflict(new { code = "checkpoint_conflict", error = error.Message }); }
        catch (InvalidOperationException error) { return Results.Conflict(new { code = "conflict", error = error.Message }); }
        catch (InvalidDataException error) { return Results.Json(new { code = "invalid_data", error = error.Message }, statusCode: StatusCodes.Status422UnprocessableEntity); }
        catch (Exception error) when (error is ArgumentException or ArithmeticException or FormatException)
        { return Results.BadRequest(new { code = "invalid_request", error = error.Message }); }
    }

    private static async Task<IResult> HandleAsync(Func<Task<IResult>> operation)
    {
        try { return await operation(); }
        catch (UniverseForbiddenException error) { return Results.Json(new { code = "forbidden", error = error.Message }, statusCode: StatusCodes.Status403Forbidden); }
        catch (CampaignUnavailableException error) { return CampaignEndpoints.Unavailable(error); }
        catch (KeyNotFoundException error) { return Results.NotFound(new { code = "not_found", error = error.Message }); }
        catch (Exception error) when (error is GeographyBusyException or PlanetaryLocalGeographyBusyException)
        { return Results.Json(new { code = "busy", error = error.Message }, statusCode: StatusCodes.Status429TooManyRequests); }
        catch (InvalidOperationException error) { return Results.Conflict(new { code = "conflict", error = error.Message }); }
        catch (InvalidDataException error) { return Results.Json(new { code = "invalid_data", error = error.Message }, statusCode: StatusCodes.Status422UnprocessableEntity); }
        catch (Exception error) when (error is ArgumentException or ArithmeticException or FormatException)
        { return Results.BadRequest(new { code = "invalid_request", error = error.Message }); }
    }

    private sealed record CreateSeededRequest(string DisplayName, string? SeedHex = null, string? PresetId = null, bool? ActivateSol = true);

    private sealed record SaveSeededRequest(string InstanceId, long Revision, string Label)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record SaveAsSeededRequest(string InstanceId, long Revision, string DisplayName)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record LoadSeededRequest(string InstanceId, long Revision, Guid CampaignId, Guid? CheckpointId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record AdvanceUniverseRequest(string InstanceId, long Revision, long DeltaSeconds)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record ClockCommandRequest(string InstanceId, long Revision, string Operation,
        int? DurationSeconds = null, string? Mode = null, bool RealTime = false)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record SpawnVesselRequest(string InstanceId, long Revision, string SystemId, string VesselClass,
        string? AnchorBodyId = null, string? DisplayName = null, string? ObserverId = null,
        int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record SpacecraftCommandRequest(string InstanceId, long Revision, string SystemId, string Operation,
        string? ShipId = null, string? PreviewId = null, string? BurnDirection = null, int? BurnSeconds = null,
        FusionTorchDesign? TorchDesign = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record ActivateSystemRequest(string InstanceId, long Revision, string? SystemId = null,
        string? TargetScopeSystemId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null,
        bool? IncludeScoutShip = true)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record DeactivateSystemRequest(string InstanceId, long Revision, string? SystemId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record RecordSurveyRequest(string InstanceId, long Revision, string SystemId, string Level,
        string? ObserverId = null, string? LocalBodyId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record ValidatePlanetaryPlacementRequest(string SystemId, string BodyId, string Kind,
        double LatitudeDegrees, double LongitudeDegrees, double? HeadingDegrees = null, double? DepthMetres = null,
        string? ExcludeEntityId = null, string? Mode = null, string? ObserverId = null,
        int? SectorX = null, int? SectorY = null, int? SectorZ = null,
        double? AltitudeKm = null, PlanetaryMobilityProfile? MobilityProfile = null);

    private sealed record PlacePlanetaryEntityRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string Kind, double LatitudeDegrees, double LongitudeDegrees, double? HeadingDegrees = null,
        double? DepthMetres = null, string? Label = null, string? Mode = null, string? ObserverId = null,
        int? SectorX = null, int? SectorY = null, int? SectorZ = null,
        int? Quantity = null, double? AltitudeKm = null, PlanetaryMobilityProfile? MobilityProfile = null,
        string? ParentOrganizationId = null, PlanetaryNotificationPreferences? Notifications = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record ConfigurePlanetaryEntityRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string EntityId, string? Label = null, int? Quantity = null, PlanetaryMobilityProfile? MobilityProfile = null,
        string? ParentOrganizationId = null, PlanetaryNotificationPreferences? Notifications = null,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record PreviewPlanetaryRouteRequest(string SystemId, string BodyId, string EntityId,
        IReadOnlyList<PlanetaryWaypoint>? Waypoints = null, string? RouteMode = null,
        double? OrderedSpeedMps = null, double? TargetDepthMetres = null, double? TargetAltitudeKm = null,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null);

    private sealed record PlanetaryOrderRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string EntityId, string Operation, double? HeadingDegrees = null, double? OrderedSpeedMps = null,
        double? TargetDepthMetres = null, double? TargetAltitudeKm = null,
        IReadOnlyList<PlanetaryWaypoint>? Waypoints = null, string? RouteMode = null,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record RepositionPlanetaryEntityRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string EntityId, double LatitudeDegrees, double LongitudeDegrees, double? HeadingDegrees = null,
        double? DepthMetres = null, string? Mode = null, string? ObserverId = null,
        int? SectorX = null, int? SectorY = null, int? SectorZ = null, double? AltitudeKm = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record RemovePlanetaryEntityRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string EntityId, string? Mode = null, string? ObserverId = null,
        int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record StartResourceSurveyRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string Kind, double? LatitudeDegrees = null, double? LongitudeDegrees = null, string? TargetDepositId = null,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record ConfigureExtractorRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string EntityId, string ModeKind, string CommodityId, double NominalRateKgPerHour, double StorageCapacityKg,
        string? TargetDepositId = null, bool? Enabled = true,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record InitializeFacilityRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string? EntityId = null, string? Name = null, IReadOnlyList<string>? StarterModuleBlueprints = null,
        double? SeedWorkforceCapacity = null, bool? StartOperational = true,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record QueueFacilityModuleRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string FacilityId, string BlueprintId, double? Scale = 1.0,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record SetFacilityOrderRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string FacilityId, string RecipeId, int? Priority = 5, string? OrderMode = "Continuous",
        double? TargetBatches = null, bool? Enabled = true, string? ExistingOrderId = null,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record RemoveFacilityOrderRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string FacilityId, string OrderId,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record TransferFacilityStockRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string FromFacilityId, string ToFacilityId, string CommodityId, double MassKg, bool? AllowPartial = false,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record AssignHaulOrderRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string CarrierEntityId, string OriginFacilityId, string DestinationFacilityId, string CommodityId,
        double TargetMassKg, bool? Repeat = false,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record CancelHaulOrderRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string OrderId,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record BuildInfrastructureRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string Kind, string FromFacilityId, string ToFacilityId, string? CommodityId = null,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record SurfaceToOrbitTransferRequest(string InstanceId, long Revision, string SystemId,
        string SurfaceBodyId, string SurfaceFacilityId, string OrbitalBodyId, string OrbitalFacilityId,
        bool IsAscent, string CommodityId, double MassKg,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record DockSpacecraftRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string ShipId, string OrbitalFacilityId,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record UndockSpacecraftRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string ShipId,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record TransferSpacecraftCargoRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string ShipId, string CommodityId, double MassKg, bool LoadOntoShip,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record RefuelSpacecraftFromDockRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string ShipId, double? RequestedMassKg = null,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record SetResupplyPolicyRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string SourceFacilityId, string DestinationFacilityId, string CommodityId, double MinStockKg, double TargetStockKg,
        string Domain, string? PreferredCarrierEntityId = null, bool? Enabled = true,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record RemoveResupplyPolicyRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string PolicyId,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record CreateCorridorServiceRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string Domain, string OriginFacilityId, string DestinationFacilityId, string CommodityId, int VehicleCount,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record ToggleCorridorServiceRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string ServiceId, bool Active,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record RemoveCorridorServiceRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string ServiceId,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record SetWorkforcePriorityRequest(string InstanceId, long Revision, string SystemId, string BodyId,
        string FacilityId, int Priority,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record RelocatePopulationRequest(string InstanceId, long Revision, string SystemId,
        string OriginBodyId, string OriginFacilityId, string DestinationBodyId, string DestinationFacilityId,
        string SkillTier, int Count,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record PreviewComponentDesignRequest(string Family, string? Name,
        Dictionary<string, double>? Parameters, string? Mode = null, string? ObserverId = null);

    private sealed record SaveComponentDesignRequest(string InstanceId, long Revision, string Family, string Name,
        Dictionary<string, double>? Parameters, string? ExistingDesignId = null, bool? RequireValidated = true,
        string? Mode = null, string? ObserverId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record SaveAssemblyDesignRequest(string InstanceId, long Revision, string Kind, string Name,
        List<DesignSlotReference>? Components, string? ExistingAssemblyId = null,
        string? Mode = null, string? ObserverId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record ManufactureDesignRequest(string InstanceId, long Revision, string FacilityId,
        string DesignId, int DesignRevision, string? Mode = null, string? ObserverId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record InstallHardwareRequest(string InstanceId, long Revision, string HardwareItemId,
        string TargetId, string? Mode = null, string? ObserverId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record StartResearchRequest(string InstanceId, long Revision, string LabFacilityId,
        string TechId, string? Mode = null, string? ObserverId = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }

    private sealed record RefitSeededTorchRequest(string InstanceId, long Revision, string SystemId,
        string ShipId, FusionTorchDesign Design,
        string? Mode = null, string? ObserverId = null, int? SectorX = null, int? SectorY = null, int? SectorZ = null)
    {
        public SessionVersion Version => new(InstanceId, Revision);
    }
}
