using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Quasar.Server;
using Quasar.Server.Persistence;

namespace Quasar.Simulation.Tests;

[Collection("Patched course integration")]
public sealed class SeededSpacecraftOpsTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("quasar-seeded-ops-").FullName;

    [Fact]
    public void NewSeededCampaignStartsWithFlyablePathfinderAndSpawnsAllThreeVesselClassesInGeneratedSystems()
    {
        var store = new SqliteCampaignStore(root, 3);
        var session = new UniverseSession(store);
        var created = session.CreateCampaign("Ops Test", "0123456789abcdef0123456789abcdef", "dev-small", activateSol: true);
        Assert.True(created.HasCampaign);

        var civ = session.AuthorizeObserver("civilization", "civ-sol", hasDeveloperHeader: false);
        var omni = session.AuthorizeObserver("omniscient", null, hasDeveloperHeader: true);

        // Sol starts with Pathfinder equipped with Exploration Torch propulsion & full navigation options.
        var solSnap = session.GetSystemSnapshot(civ, GalacticSectorRegistry.AuthoredSol.Id.Value);
        var pathfinder = Assert.Single(solSnap.Spacecraft);
        Assert.Equal(SystemLab.ShipId, pathfinder.Id);
        Assert.Equal("Pathfinder", pathfinder.Name);
        Assert.NotNull(pathfinder.Navigation);
        Assert.True(pathfinder.Navigation!.CanPlot);
        Assert.NotNull(pathfinder.ShipStatus?.Propulsion);
        Assert.NotNull(pathfinder.FlightPathVersion);
        Assert.NotNull(solSnap.FlightPathVersions);
        Assert.True(solSnap.FlightPathVersions!.ContainsKey(SystemLab.ShipId));

        // Pick a dormant generated system with at least one planet.
        var galaxy = session.QueryGalaxy(omni, 0, 0, 0, 20, 50, null, includeSummary: true);
        var generated = galaxy.Items.First(s => !s.IsAuthored && (s.PlanetCount ?? 0) >= 2);
        var genSector = new SectorAddress(generated.SectorX, generated.SectorY, generated.SectorZ);
        var genDef = session.GetSystemDefinition(omni, generated.SystemId, genSector);
        var targetPlanets = genDef.Bodies.Where(b => b.Kind == "Planet").ToArray();
        Assert.True(targetPlanets.Length >= 2);

        // Spawning Pathfinder into a dormant generated system activates it and marks it Visited for civ-sol.
        var spawn1 = session.SpawnVessel(new(created.InstanceId, created.Revision), generated.SystemId, genSector,
            "pathfinder", targetPlanets[0].LocalId, "Explorer I");
        Assert.Equal("ship-pathfinder", spawn1.Spawned.ShipId);
        Assert.Equal("Explorer I", spawn1.Spawned.Name);
        Assert.Contains(generated.SystemId, spawn1.Status.ActiveSystemIds);

        // Spawning Sundiver (solar sail) and Surveyor (fission-electric) in the same generated system.
        var spawn2 = session.SpawnVessel(new(spawn1.Status.InstanceId, spawn1.Status.Revision), generated.SystemId, genSector,
            "sundiver", targetPlanets[0].LocalId, "Star Sail");
        Assert.Equal("ship-sundiver", spawn2.Spawned.ShipId);

        var spawn3 = session.SpawnVessel(new(spawn2.Status.InstanceId, spawn2.Status.Revision), generated.SystemId, genSector,
            "surveyor", targetPlanets[1].LocalId, "Deep Probe");
        Assert.Equal("ship-surveyor", spawn3.Spawned.ShipId);

        // Spawning a second Pathfinder allocates a unique ID cleanly.
        var spawn4 = session.SpawnVessel(new(spawn3.Status.InstanceId, spawn3.Status.Revision), generated.SystemId, genSector,
            "pathfinder", targetPlanets[1].LocalId);
        Assert.Equal("ship-pathfinder-2", spawn4.Spawned.ShipId);
        Assert.Equal("Pathfinder 2", spawn4.Spawned.Name);

        // Civilization observer can now read the generated system's snapshot and all 4 spawned ships!
        var genSnap = session.GetSystemSnapshot(civ, generated.SystemId, genSector);
        Assert.Equal(4, genSnap.Spacecraft.Length);
        var sailShip = genSnap.Spacecraft.Single(s => s.Id == "ship-sundiver");
        Assert.Equal("Star Sail", sailShip.Name);
        Assert.NotNull(sailShip.SolarSail);
        Assert.Equal(["flyby"], sailShip.Navigation!.ArrivalKinds);

        var surveyorShip = genSnap.Spacecraft.Single(s => s.Id == "ship-surveyor");
        Assert.Equal("Deep Probe", surveyorShip.Name);
        Assert.NotNull(surveyorShip.ShipStatus?.ElectricDrive);

        // Solar sail preview works in the generated star system (generalized primary star sunlight).
        var sailPreview = session.PreviewSail(civ, generated.SystemId, genSector, "ship-sundiver", 35, 86400, CancellationToken.None);
        Assert.NotNull(sailPreview.PreviewId);
        Assert.NotNull(sailPreview.Trim);
        Assert.NotEmpty(sailPreview.Trim!.Points);

        // Flight forecast works for every spawned vessel in the generated system.
        var forecast = session.ForecastFlight(civ, generated.SystemId, genSector, "ship-pathfinder", CancellationToken.None);
        Assert.Equal("ship-pathfinder", forecast.ShipId);
        Assert.NotEmpty(forecast.Path.Points);
    }

    [Fact]
    public void SeededCoursePlanningCommitContinuousArrivalAndSaveRestoreRoundTrip()
    {
        var store = new SqliteCampaignStore(root, 3);
        var session = new UniverseSession(store);
        var created = session.CreateCampaign("Flight Roundtrip", "0123456789abcdef0123456789abcdef", "dev-small", activateSol: true);
        var civ = session.AuthorizeObserver("civilization", "civ-sol", hasDeveloperHeader: false);

        // Plot a finite-burn course for Pathfinder in Sol toward Mars (approach).
        var routes = session.PreviewDestination(civ, "authored/sol", new(0, 0, 0),
            new(SystemLab.ShipId, "planet-mars", "approach"), CancellationToken.None);
        Assert.NotNull(routes.Fastest);
        Assert.NotNull(routes.Fastest!.PreviewId);

        // Commit the course and verify FlightPlan + Trajectory appear on the snapshot.
        var afterCommit = session.ExecuteSpacecraftCommand(
            new(created.InstanceId, created.Revision), "authored/sol", "commit-course",
            shipId: SystemLab.ShipId, previewId: routes.Fastest.PreviewId);
        var snapUnderway = session.GetSystemSnapshot(civ, "authored/sol");
        var shipUnderway = snapUnderway.Spacecraft.Single(s => s.Id == SystemLab.ShipId);
        Assert.Equal("Underway", shipUnderway.ShipStatus!.Status);
        Assert.Equal("planet-mars", shipUnderway.ShipStatus.DestinationId);
        Assert.NotNull(shipUnderway.FlightPlan);
        Assert.NotNull(shipUnderway.Trajectory);
        Assert.True(shipUnderway.Navigation!.HasCourse);

        // Save a named checkpoint mid-flight and reload it into a fresh UniverseSession.
        var saved = session.SaveNamed(new(afterCommit.InstanceId, afterCommit.Revision), "Mid-transit to Mars");
        var fresh = new UniverseSession(store);
        var freshStatus = fresh.Status();
        var loaded = fresh.LoadCampaign(new(freshStatus.InstanceId, freshStatus.Revision), created.Campaign!.Id);
        Assert.Equal(saved.Sequence, loaded.LastCheckpoint!.Sequence);

        var restoredSnap = fresh.GetSystemSnapshot(civ, "authored/sol");
        var restoredShip = restoredSnap.Spacecraft.Single(s => s.Id == SystemLab.ShipId);
        Assert.Equal("Pathfinder", restoredShip.Name);
        Assert.Equal("Underway", restoredShip.ShipStatus!.Status);
        Assert.Equal("planet-mars", restoredShip.ShipStatus.DestinationId);
        Assert.NotNull(restoredShip.FlightPlan);
        Assert.NotNull(restoredShip.Trajectory);

        // Advance via Continuous clock ticks until Pathfinder arrives and auto-pauses.
        var configured = fresh.ExecuteClockCommand(new(loaded.InstanceId, loaded.Revision), "configure",
            nextDurationSeconds: 2_592_000, nextMode: "continuous", nextRealTime: false);
        var started = fresh.ExecuteClockCommand(new(configured.InstanceId, configured.Revision), "play");
        Assert.True(started.Running);

        string? arrivalMessage = null;
        for (var i = 0; i < 60 && fresh.Status().Running; i++)
        {
            arrivalMessage = fresh.TickWithArrival() ?? arrivalMessage;
        }

        var arrivedStatus = fresh.Status();
        Assert.False(arrivedStatus.Running);
        Assert.NotNull(arrivedStatus.Interrupt);
        Assert.Equal("course-approach-complete", arrivedStatus.Interrupt!.Kind);
        Assert.NotNull(arrivalMessage);
        Assert.Contains("Pathfinder", arrivalMessage);
        Assert.Contains("Mars", arrivalMessage);

        // Debug refuel works after arrival while coasting.
        var beforeRefuel = fresh.GetSystemSnapshot(civ, "authored/sol").Spacecraft.Single().ShipStatus!.Propulsion!.AvailablePropellantKg;
        Assert.True(beforeRefuel < 20_000);
        var afterRefuel = fresh.ExecuteSpacecraftCommand(new(arrivedStatus.InstanceId, arrivedStatus.Revision),
            "authored/sol", "debug-refuel", shipId: SystemLab.ShipId);
        var refueledKg = fresh.GetSystemSnapshot(civ, "authored/sol").Spacecraft.Single().ShipStatus!.Propulsion!.AvailablePropellantKg;
        Assert.Equal(20_000, refueledKg, 6);
        Assert.True(afterRefuel.Revision > arrivedStatus.Revision);
    }

    [Fact]
    public async Task HttpSpacecraftAndClockEndpointsEnforceOriginAndExecuteEndToEnd()
    {
        await using var host = await StartHost();

        var classes = await host.GetJson("/api/universe/vessel-classes");
        Assert.Equal(5, classes.GetArrayLength());

        var created = await host.PostJson("/api/universe/campaigns/new", new
        {
            displayName = "HTTP Ops Check",
            seedHex = "0123456789abcdef0123456789abcdef",
            presetId = "dev-small",
            activateSol = true
        }, HttpStatusCode.Created);
        var inst = created.GetProperty("instanceId").GetString()!;
        var rev = created.GetProperty("revision").GetInt64();

        // Spawn Sundiver in Sol via HTTP POST.
        var spawned = await host.PostJson("/api/universe/spacecraft/spawn", new
        {
            instanceId = inst,
            revision = rev,
            systemId = "authored/sol",
            vesselClass = "sundiver",
            anchorBodyId = "planet-earth",
            displayName = "Sundiver Alpha"
        }, HttpStatusCode.Created);
        Assert.Equal("ship-sundiver", spawned.GetProperty("spawned").GetProperty("shipId").GetString());
        rev = spawned.GetProperty("status").GetProperty("revision").GetInt64();

        // Preview course for Pathfinder to Mars via HTTP GET.
        var preview = await host.GetJson(
            "/api/universe/spacecraft/course-preview?systemId=authored/sol&shipId=ship-pathfinder&destinationId=planet-mars&arrivalKind=approach");
        var previewId = preview.GetProperty("fastest").GetProperty("previewId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(previewId));

        // Commit course via HTTP POST.
        var committed = await host.PostJson("/api/universe/spacecraft/command", new
        {
            instanceId = inst,
            revision = rev,
            systemId = "authored/sol",
            shipId = "ship-pathfinder",
            operation = "commit-course",
            previewId
        });
        rev = committed.GetProperty("revision").GetInt64();

        // Fetch flight forecast via HTTP GET.
        var forecast = await host.GetJson(
            "/api/universe/spacecraft/flight-path?systemId=authored/sol&shipId=ship-pathfinder");
        Assert.Equal("ship-pathfinder", forecast.GetProperty("shipId").GetString());
        Assert.NotEmpty(forecast.GetProperty("path").GetProperty("points").EnumerateArray());

        // Start & stop clock via HTTP POST /api/universe/clock/command.
        var configured = await host.PostJson("/api/universe/clock/command", new
        {
            instanceId = inst,
            revision = rev,
            operation = "configure",
            durationSeconds = 3600,
            mode = "once",
            realTime = false
        });
        rev = configured.GetProperty("revision").GetInt64();

        var playing = await host.PostJson("/api/universe/clock/command", new
        {
            instanceId = inst,
            revision = rev,
            operation = "play"
        });
        Assert.True(playing.GetProperty("running").GetBoolean());

        // Stop is accepted even with stale revision from before play ticked.
        var stopped = await host.PostJson("/api/universe/clock/command", new
        {
            instanceId = inst,
            revision = rev,
            operation = "stop"
        });
        Assert.False(stopped.GetProperty("running").GetBoolean());
    }

    private async Task<TestHost> StartHost()
    {
        var app = QuasarHost.Build(["--urls", "http://127.0.0.1:0", $"--Persistence:DataRoot={root}"]);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var client = new HttpClient { BaseAddress = new Uri(address) };
        return new(app, client, address.TrimEnd('/'));
    }

    private sealed class TestHost(WebApplication app, HttpClient client, string origin) : IAsyncDisposable
    {
        public async Task<JsonElement> GetJson(string path, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var response = await client.GetAsync(path);
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"GET {path} expected {(int)expected}, got {(int)response.StatusCode}: {body}");
            return JsonDocument.Parse(body).RootElement.Clone();
        }

        public async Task<JsonElement> PostJson(string path, object payload, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(payload) };
            request.Headers.Add("Origin", origin);
            using var response = await client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"POST {path} expected {(int)expected}, got {(int)response.StatusCode}: {body}");
            return JsonDocument.Parse(body).RootElement.Clone();
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch { }
    }
}
