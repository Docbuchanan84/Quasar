#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
using System.Diagnostics;
using Quasar.Simulation;

Console.WriteLine("Economy V1 Phase C — Unified Analytical Heap Scheduler Benchmark");
Console.WriteLine("-------------------------------------------------------------------------------");

var seed = new UniverseSeed("c9990000000000000000000000000999");
var manifest = UniversePresets.CreateManifest(seed, UniversePresets.DevMedium); // 150-300 dormant systems

foreach (var (facilityCount, bodyCount) in new[] { (10, 1), (100, 5), (1_000, 20) })
{
    var campaign = SeededCampaign.Create(manifest);
    var sol = GalacticSectorRegistry.AuthoredSol;

    // Pick solid Sol bodies + generated solid bodies up to bodyCount while leaving 100+ systems dormant.
    var bodyTargets = new List<(SystemSummary Summary, string BodyId, PlanetaryGeography.PlanetaryWorld World)>
    {
        (sol, "moon-moon", campaign.InspectBodyGeography(sol, "moon-moon")),
    };
    if (bodyCount > 1)
    {
        var solCat = campaign.InspectSystem(sol);
        foreach (var desc in solCat.Descriptors.Values)
        {
            if (bodyTargets.Count >= bodyCount) break;
            if (desc.LocalId == "moon-moon") continue;
            if (desc.EnvironmentClass is PlanetaryEnvironmentClass.GasGiantAtmosphere
                or PlanetaryEnvironmentClass.IceGiantAtmosphere or PlanetaryEnvironmentClass.SubNeptuneEnvelope)
                continue;
            bodyTargets.Add((sol, desc.LocalId, campaign.InspectBodyGeography(sol, desc.LocalId)));
        }
    }
    if (bodyTargets.Count < bodyCount)
    {
        var genSystems = campaign.Sectors.FindInSphere(new(default, campaign.Sectors.GenerationRadiusParsecs), limit: 150).Items
            .Where(s => !s.IsAuthored).ToArray();
        foreach (var sys in genSystems)
        {
            if (bodyTargets.Count >= bodyCount) break;
            var cat = campaign.InspectSystem(sys);
            foreach (var desc in cat.Descriptors.Values)
            {
                if (bodyTargets.Count >= bodyCount) break;
                if (desc.EnvironmentClass is PlanetaryEnvironmentClass.GasGiantAtmosphere
                    or PlanetaryEnvironmentClass.IceGiantAtmosphere or PlanetaryEnvironmentClass.SubNeptuneEnvelope)
                    continue;
                bodyTargets.Add((sys, desc.LocalId, campaign.InspectBodyGeography(sys, desc.LocalId)));
            }
        }
    }

    var facilityIds = new List<string>(facilityCount);
    for (var i = 0; i < facilityCount; i++)
    {
        var (summary, bodyId, world) = bodyTargets[i % bodyTargets.Count];
        // Space facilities across grid so zero placement overlaps occur.
        var idxOnBody = i / bodyTargets.Count;
        var latDeg = -55.0 + ((idxOnBody % 12) * 9.0);
        var lonDeg = -165.0 + ((idxOnBody / 12) * 18.0);
        var pt = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(latDeg), double.DegreesToRadians(lonDeg), 0));

        // Find valid dry land spot on this body if the initial grid point landed on ocean/steep slope.
        var eval = campaign.ValidatePlanetaryPlacement(summary.Id, bodyId, world, PlanetaryEntityKind.SurfaceFacility, pt, 0);
        if (!eval.IsValid)
        {
            var found = false;
            for (var probe = 0; probe < 180 && !found; probe++)
            {
                var pLat = -70.0 + ((probe * 13 + i * 7) % 140);
                var pLon = -175.0 + ((probe * 29 + i * 11) % 350);
                var candidate = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(pLat), double.DegreesToRadians(pLon), 0));
                if (campaign.ValidatePlanetaryPlacement(summary.Id, bodyId, world, PlanetaryEntityKind.SurfaceFacility, candidate, 0).IsValid)
                {
                    pt = candidate;
                    found = true;
                }
            }
            if (!found)
            {
                // Fallback to Luna if a generated ocean world has negligible dry land.
                summary = bodyTargets[0].Summary;
                bodyId = bodyTargets[0].BodyId;
                world = bodyTargets[0].World;
                pt = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(-60 + (i % 120)), double.DegreesToRadians(-170 + ((i * 19) % 340)), 0));
            }
        }

        var ent = campaign.PlacePlanetaryEntity(summary.Id, bodyId, world, PlanetaryEntityKind.SurfaceFacility, pt, 0, label: $"Complex-{i:0000}");
        var fac = campaign.InitializeEconomicFacility(
            "civ-sol", summary, bodyId, ent.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "ore-smelter-line", "parts-fabricator-line"],
            initialStock:
            [
                new(EconomyMaterials.TitaniumIlmenite, 50_000),
                new(EconomyMaterials.IronOxideOre, 40_000),
            ],
            seedWorkforceCapacity: 24);
        campaign.UpsertProductionOrder(fac.FacilityId, "reduce-ilmenite-titanium", priority: 1, ProductionOrderMode.Continuous);
        campaign.UpsertProductionOrder(fac.FacilityId, "fabricate-structural-frames", priority: 2, ProductionOrderMode.FixedBatches, targetBatches: 20);
        facilityIds.Add(fac.FacilityId);
    }

    // Measure 1s, 1h, 1d, and 30d advances cleanly on cloned snapshots so every horizon starts identically.
    var baseBytes = campaign.Save();
    Console.WriteLine($"Scenario: {facilityCount,4} facilities across {bodyTargets.Count,2} bodies (checkpoint={baseBytes.Length / 1024.0:F1} KiB)");

    foreach (var (horizonLabel, deltaTicks) in new[]
    {
        ("1 sec", TimeSpan.TicksPerSecond),
        ("1 hour", TimeSpan.TicksPerHour),
        ("1 day", TimeSpan.TicksPerDay),
        ("30 days", 30L * TimeSpan.TicksPerDay),
    })
    {
        var copy = SeededCampaign.Restore(baseBytes);
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        var adv = copy.AdvanceTo(deltaTicks);
        sw.Stop();
        var allocKb = (GC.GetAllocatedBytesForCurrentThread() - allocBefore) / 1024.0;
        Console.WriteLine($"  {horizonLabel,-8} wall={sw.Elapsed.TotalMilliseconds,7:F2} ms  alloc={allocKb,8:F1} KiB  events={adv.Events.Length,5}");
    }

    // Verify 30 × 1-day vs 1 × 30-day equivalence on first facility.
    var stepped = SeededCampaign.Restore(baseBytes);
    for (var d = 1; d <= 30; d++)
        stepped.AdvanceTo(d * TimeSpan.TicksPerDay);
    var jumped = SeededCampaign.Restore(baseBytes);
    jumped.AdvanceTo(30L * TimeSpan.TicksPerDay);

    var aFrames = stepped.TryGetFacilityState(facilityIds[0])!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.StructuralFrames);
    var bFrames = jumped.TryGetFacilityState(facilityIds[0])!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.StructuralFrames);
    var diff = Math.Abs(aFrames - bFrames);
    Console.WriteLine($"  30x1d vs 1x30d equivalence check (frames): diff={diff:E2} kg");
    if (diff > 1e-4)
        throw new InvalidOperationException($"Equivalence mismatch: {diff} kg");
}
