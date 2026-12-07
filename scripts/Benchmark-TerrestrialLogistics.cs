#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
using System.Diagnostics;
using Quasar.Simulation;

Console.WriteLine("Economy V1 Phase D1 — Terrestrial Cargo Logistics & Route Reuse Benchmark");
Console.WriteLine("-------------------------------------------------------------------------------");

var seed = new UniverseSeed("d1990000000000000000000000000999");
var manifest = UniversePresets.CreateManifest(seed, UniversePresets.DevSmall);

foreach (var haulerCount in new[] { 20, 50 })
{
    var campaign = SeededCampaign.Create(manifest);
    campaign.SeedSolIndustrializationLunaBootstrap();
    var sol = GalacticSectorRegistry.AuthoredSol;
    var lunaWorld = campaign.InspectBodyGeography(sol, "moon-moon");
    var facs = campaign.GetBodyFacilities(sol.Id, "moon-moon");
    var hubId = facs.Single(f => f.ProjectedFacility.Name == "Lunar Base Alpha").ProjectedFacility.FacilityId;
    var mineId = facs.Single(f => f.ProjectedFacility.Name == "Tranquillitatis Mine").ProjectedFacility.FacilityId;
    var mineEnt = campaign.GetPlanetaryEntities(sol.Id, "moon-moon").Single(e => e.Id == mineId);

    // Give mine ample stock and expand hub bulk pool so haulers run uninterrupted for 7 days.
    campaign.DepositFacilityStock(mineId, EconomyMaterials.TitaniumIlmenite, 120_000.0);
    campaign.UpsertProductionOrder(hubId, "reduce-ilmenite-titanium", priority: 1);

    var rovers = new List<string>();
    var existingRover = campaign.GetPlanetaryEntities(sol.Id, "moon-moon").Single(e => e.Kind == PlanetaryEntityKind.CargoRover);
    rovers.Add(existingRover.Id);

    for (var i = 1; i < haulerCount; i++)
    {
        var offsetLat = double.RadiansToDegrees(mineEnt.Location.LatitudeRadians) + ((i % 7) - 3) * 0.015;
        var offsetLon = double.RadiansToDegrees(mineEnt.Location.LongitudeRadians) + ((i / 7) - 3) * 0.015;
        var pt = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(offsetLat), double.DegreesToRadians(offsetLon), 0));
        var r = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld, PlanetaryEntityKind.CargoRover, pt, 0, label: $"Hauler-{i + 1:00}");
        rovers.Add(r.Id);
    }

    var setupSw = Stopwatch.StartNew();
    foreach (var rId in rovers)
    {
        campaign.AssignTerrestrialHaulOrder("civ-sol", sol, "moon-moon", rId, mineId, hubId,
            EconomyMaterials.TitaniumIlmenite, 2_000, repeat: true);
    }
    setupSw.Stop();

    var allocBefore = GC.GetAllocatedBytesForCurrentThread();
    var sw = Stopwatch.StartNew();
    var adv = campaign.AdvanceTo(7L * TimeSpan.TicksPerDay);
    sw.Stop();
    var allocKb = (GC.GetAllocatedBytesForCurrentThread() - allocBefore) / 1024.0;
    var orders = campaign.GetBodyTransportOrders(sol.Id, "moon-moon");
    var totalTrips = orders.Sum(o => o.TripsCompleted);
    var totalDelivered = orders.Sum(o => o.TotalDeliveredKg);

    Console.WriteLine(
        $"haulers={haulerCount,3}  7d-wall={sw.Elapsed.TotalMilliseconds,7:F1} ms  alloc={allocKb,9:F1} KiB  " +
        $"trips={totalTrips,4}  autoA*={campaign.LogisticsAutoRouteComputations,3}  delivered={totalDelivered / 1_000.0:F1} t  events={adv.Events.Length}");
    if (campaign.LogisticsAutoRouteComputations > haulerCount)
        throw new InvalidOperationException($"Expected <= {haulerCount} Auto A* searches across repeat trips, got {campaign.LogisticsAutoRouteComputations}!");
}
