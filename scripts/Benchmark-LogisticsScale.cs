#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
// Phase D2 A/B Logistics Scale Benchmark:
// Compares (A) 100 individual looping CargoRovers vs (B) 10 ScheduledCorridorServices representing 100 vehicles
// plus 50 continuous analytical Pipelines/Conveyors over a 30-day jump.
// Run via: . .\scripts\Use-DevEnvironment.ps1; dotnet run -c Release .\scripts\Benchmark-LogisticsScale.cs

using System.Diagnostics;
using Quasar.Simulation;

Console.WriteLine("Quasar Economy V1 Phase D2 — A/B Logistics Scale Benchmark (30-Day Jump)");
Console.WriteLine("========================================================================");

var sol = GalacticSectorRegistry.AuthoredSol;

// -------------------------------------------------------------------------
// Workload A: 100 individual looping CargoRovers across 10 Luna corridors (10/corridor) over 30 days
// -------------------------------------------------------------------------
{
    var manifest = UniversePresets.CreateManifest(new UniverseSeed("d20a000000000000000000000000000a"), UniversePresets.DevSmall);
    var campaign = SeededCampaign.Create(manifest);
    var luna = campaign.InspectBodyGeography(sol, "moon-moon");

    var origins = new List<string>();
    var dests = new List<string>();
    for (var c = 0; c < 10; c++)
    {
        var baseLat = 8.0 + c * 0.45;
        var baseLon = 31.0;
        var oLoc = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(baseLat), double.DegreesToRadians(baseLon), 0));
        var dLoc = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(baseLat), double.DegreesToRadians(baseLon + 0.35), 0));
        var oEnt = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", luna, PlanetaryEntityKind.SurfaceFacility, oLoc, 0, label: $"Mine-{c}");
        var dEnt = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", luna, PlanetaryEntityKind.SurfaceFacility, dLoc, 0, label: $"Hub-{c}");
        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-moon", oEnt.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard"],
            initialStock: [new(EconomyMaterials.TitaniumIlmenite, 450_000)],
            seedWorkforceCapacity: 12, startOperational: true);
        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-moon", dEnt.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard"],
            seedWorkforceCapacity: 12, startOperational: true);
        origins.Add(oEnt.Id);
        dests.Add(dEnt.Id);

        for (var r = 0; r < 10; r++)
        {
            var rLoc = PlanetaryCoordinates.Normalize(new(
                double.DegreesToRadians(baseLat + (r - 5) * 0.008),
                double.DegreesToRadians(baseLon + 0.015), 0));
            var rover = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", luna, PlanetaryEntityKind.CargoRover, rLoc, 0, label: $"R-{c}-{r}");
            campaign.AssignPlanetaryHaulOrder("civ-sol", sol, "moon-moon", rover.Id, oEnt.Id, dEnt.Id,
                EconomyMaterials.TitaniumIlmenite, 15_000, repeat: true);
        }
    }

    GC.Collect();
    GC.WaitForPendingFinalizers();
    var allocBefore = GC.GetAllocatedBytesForCurrentThread();
    var sw = Stopwatch.StartNew();
    var adv = campaign.AdvanceTo(30L * TimeSpan.TicksPerDay);
    sw.Stop();
    var allocKb = (GC.GetAllocatedBytesForCurrentThread() - allocBefore) / 1024.0;
    var orders = campaign.GetBodyTransportOrders(sol.Id, "moon-moon");
    var trips = orders.Sum(o => o.TripsCompleted);
    var deliveredTons = orders.Sum(o => o.TotalDeliveredKg) / 1_000.0;
    Console.WriteLine($"[A] 100 Individual Rovers (30d): {sw.Elapsed.TotalMilliseconds,8:F1} ms | {trips,6:N0} trips | {deliveredTons,8:F1} t | {campaign.LogisticsAutoRouteComputations,3} A* | {allocKb / 1024.0,6:F1} MiB alloc | {adv.Events.Length,6:N0} events");
}

// -------------------------------------------------------------------------
// Workload B: 10 ScheduledCorridorServices (10 vehicles each = 100 fleet) + 50 Pipelines/Conveyors over 30 days
// -------------------------------------------------------------------------
{
    var manifest = UniversePresets.CreateManifest(new UniverseSeed("d20b000000000000000000000000000b"), UniversePresets.DevSmall);
    var campaign = SeededCampaign.Create(manifest);
    var luna = campaign.InspectBodyGeography(sol, "moon-moon");

    for (var c = 0; c < 10; c++)
    {
        var baseLat = 8.0 + c * 0.45;
        var baseLon = 31.0;
        var oLoc = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(baseLat), double.DegreesToRadians(baseLon), 0));
        var dLoc = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(baseLat), double.DegreesToRadians(baseLon + 0.35), 0));
        var oEnt = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", luna, PlanetaryEntityKind.SurfaceFacility, oLoc, 0, label: $"Mine-{c}");
        var dEnt = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", luna, PlanetaryEntityKind.SurfaceFacility, dLoc, 0, label: $"Hub-{c}");
        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-moon", oEnt.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard"],
            initialStock:
            [
                new(EconomyMaterials.TitaniumIlmenite, 450_000),
                new(EconomyMaterials.Water, 80_000),
                new(EconomyMaterials.IronOxideOre, 40_000),
            ],
            seedWorkforceCapacity: 12, startOperational: true);
        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-moon", dEnt.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard"],
            seedWorkforceCapacity: 12, startOperational: true);

        campaign.CreateScheduledCorridorService("civ-sol", sol, "moon-moon", TransportDomain.LandSurface,
            oEnt.Id, dEnt.Id, EconomyMaterials.TitaniumIlmenite, vehicleCount: 10);

        // Add 5 continuous links per corridor (50 total across 10 corridors!).
        for (var p = 0; p < 3; p++)
            campaign.BuildInfrastructureLink("civ-sol", sol, "moon-moon", InfrastructureLinkKind.Pipeline,
                oEnt.Id, dEnt.Id, skipMaterialCost: true, commodityId: EconomyMaterials.Water);
        for (var k = 0; k < 2; k++)
            campaign.BuildInfrastructureLink("civ-sol", sol, "moon-moon", InfrastructureLinkKind.Conveyor,
                oEnt.Id, dEnt.Id, skipMaterialCost: true, commodityId: EconomyMaterials.IronOxideOre);
    }

    GC.Collect();
    GC.WaitForPendingFinalizers();
    var allocBefore = GC.GetAllocatedBytesForCurrentThread();
    var sw = Stopwatch.StartNew();
    var adv = campaign.AdvanceTo(30L * TimeSpan.TicksPerDay);
    sw.Stop();
    var allocKb = (GC.GetAllocatedBytesForCurrentThread() - allocBefore) / 1024.0;
    var corridors = campaign.GetBodyCorridorServices(sol.Id, "moon-moon");
    var links = campaign.GetBodyInfrastructureLinks(sol.Id, "moon-moon");
    var trips = corridors.Sum(c => c.TripsCompleted);
    var corridorTons = corridors.Sum(c => c.TotalDeliveredKg) / 1_000.0;
    var linkTons = links.Sum(l => l.TotalTransferredKg) / 1_000.0;
    Console.WriteLine($"[B] 10 Corridors (100 fleet) + 50 Pipes/Conveyors (30d): {sw.Elapsed.TotalMilliseconds,6:F1} ms | {trips,6:N0} trips | {corridorTons,7:F1} t + {linkTons,6:F1} t pipes | {campaign.LogisticsAutoRouteComputations,2} A* | {allocKb / 1024.0,5:F2} MiB alloc | {adv.Events.Length,4:N0} events");
}
