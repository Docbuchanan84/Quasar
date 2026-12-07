#:project ../src/Quasar.Simulation/Quasar.Simulation.csproj
#:property PublishAot=false
// Phase E Population Cohort Scale Benchmark:
// 50 populated settlements (500,000+ inhabitants across 150 skill-tier cohorts) advancing 30 days.
// Verifies analytical O(1)-when-healthy scheduling (< 10 ms overhead).
// Run via: . .\scripts\Use-DevEnvironment.ps1; dotnet run -c Release .\scripts\Benchmark-PopulationScale.cs

using System.Diagnostics;
using Quasar.Simulation;

Console.WriteLine("Quasar Economy V1 Phase E — Population Cohort Scale Benchmark (500,000+ Inhabitants / 30d)");
Console.WriteLine("=========================================================================================");

var manifest = UniversePresets.CreateManifest(new UniverseSeed("e5000000000000000000000000000500"), UniversePresets.DevSmall);
var campaign = SeededCampaign.Create(manifest);
var sol = GalacticSectorRegistry.AuthoredSol;
var luna = campaign.InspectBodyGeography(sol, "moon-moon");

var totalPop = 0;
var cohortCount = 0;
for (var i = 0; i < 50; i++)
{
    var lat = -20.0 + (i / 10) * 8.0;
    var lon = -40.0 + (i % 10) * 8.0;
    var loc = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(lat), double.DegreesToRadians(lon), 0));
    var ent = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", luna, PlanetaryEntityKind.SurfaceFacility, loc, 0, label: $"Settlement-{i:00}");

    // Each settlement holds 10,000 inhabitants (250× habitat scale via 3 cohorts = 500,000 total inhabitants!)
    // Stock 120+ days of water, oxygen, and consumables (scaled warehouse capacity via bulk-storage-yard).
    var fac = campaign.InitializeEconomicFacility("civ-sol", sol, "moon-moon", ent.Id,
        starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard", "bulk-storage-yard"],
        initialStock:
        [
            new(EconomyMaterials.Water, 300_000),
            new(EconomyMaterials.Oxygen, 200_000),
            new(EconomyMaterials.LifeSupportConsumables, 400_000),
        ],
        seedWorkforceCapacity: 0, startOperational: true);
    campaign.AddPopulationCohort("civ-sol", sol, "moon-moon", fac.FacilityId, WorkforceSkillTier.General, 5_000, enforceBedCapacity: false);
    campaign.AddPopulationCohort("civ-sol", sol, "moon-moon", fac.FacilityId, WorkforceSkillTier.Technician, 3_500, enforceBedCapacity: false);
    campaign.AddPopulationCohort("civ-sol", sol, "moon-moon", fac.FacilityId, WorkforceSkillTier.Engineer, 1_500, enforceBedCapacity: false);
    totalPop += 10_000;
    cohortCount += 3;
}

GC.Collect();
GC.WaitForPendingFinalizers();
var allocBefore = GC.GetAllocatedBytesForCurrentThread();
var sw = Stopwatch.StartNew();
var adv = campaign.AdvanceTo(30L * TimeSpan.TicksPerDay);
sw.Stop();
var allocKb = (GC.GetAllocatedBytesForCurrentThread() - allocBefore) / 1024.0;
var saveBytes = campaign.Save().Length;

Console.WriteLine($"Settlements: 50 | Cohorts: {cohortCount} | Total Inhabitants: {totalPop:N0}");
Console.WriteLine($"30-Day Advance: {sw.Elapsed.TotalMilliseconds:F2} ms | Alloc: {allocKb:F1} KiB | Events: {adv.Events.Length} | Checkpoint: {saveBytes / 1024.0:F1} KiB");
