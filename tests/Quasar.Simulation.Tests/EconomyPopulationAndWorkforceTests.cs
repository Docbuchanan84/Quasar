using Quasar.Simulation;
using Xunit;

namespace Quasar.Simulation.Tests;

public sealed class EconomyPopulationAndWorkforceTests
{
    [Fact]
    public void WorkforceAllocator_NeverDoubleBooks_AndRespectsFacilityPriorities()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("e1010000000000000000000000000001"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;
        var luna = campaign.InspectBodyGeography(sol, "moon-moon");

        var locA = FindValidLand(campaign, sol.Id, "moon-moon", luna, 8.5, 31.4);
        var locB = FindValidLand(campaign, sol.Id, "moon-moon", luna, 8.65, 31.5);
        var entA = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", luna, PlanetaryEntityKind.SurfaceFacility, locA, 0, label: "Habitat & Smelter A");
        var entB = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", luna, PlanetaryEntityKind.SurfaceFacility, locB, 0, label: "Fabricator B");

        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-moon", entA.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "ore-smelter-line", "habitation-module", "civic-services-module"],
            initialStock:
            [
                new(EconomyMaterials.IronOxideOre, 20_000),
                new(EconomyMaterials.Water, 2_000),
                new(EconomyMaterials.Oxygen, 2_000),
                new(EconomyMaterials.LifeSupportConsumables, 2_000),
            ],
            seedWorkforceCapacity: 0, startOperational: true);
        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-moon", entB.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "parts-fabricator-line"],
            initialStock: [new(EconomyMaterials.SteelAlloy, 10_000)],
            seedWorkforceCapacity: 0, startOperational: true);

        campaign.UpsertProductionOrder(entA.Id, "smelt-iron-steel", priority: 1);
        campaign.UpsertProductionOrder(entB.Id, "fabricate-structural-frames", priority: 1);

        // Staff ONLY 10 General workers (10.0 labor total) against combined ~23 labor demand across A + B!
        campaign.AddPopulationCohort("civ-sol", sol, "moon-moon", entA.Id, WorkforceSkillTier.General, 10);

        // Priority 1 to A, Priority 8 to B -> A gets its labor first, B gets zero or remainder; total <= 10.0!
        campaign.SetFacilityWorkforcePriority(entA.Id, 1);
        campaign.SetFacilityWorkforcePriority(entB.Id, 8);
        var (_, settlements1, allocs1, _) = campaign.GetBodyPopulationState(sol.Id, "moon-moon");
        var totalLabor1 = settlements1.Sum(s => s.EffectiveLaborOutput);
        Assert.Equal(10.0, totalLabor1, 2);
        Assert.True(allocs1.Sum(a => a.LaborAllocated) <= totalLabor1 + 1e-3);
        var allocA1 = allocs1.Single(a => a.FacilityId == entA.Id);
        var allocB1 = allocs1.Single(a => a.FacilityId == entB.Id);
        Assert.True(allocA1.LaborAllocated > allocB1.LaborAllocated);

        // Flip priority (Priority 1 to B, Priority 8 to A) -> B now gets priority labor without double-booking!
        campaign.SetFacilityWorkforcePriority(entB.Id, 1);
        campaign.SetFacilityWorkforcePriority(entA.Id, 8);
        var (_, _, allocs2, _) = campaign.GetBodyPopulationState(sol.Id, "moon-moon");
        Assert.True(allocs2.Sum(a => a.LaborAllocated) <= totalLabor1 + 1e-3);
        var allocA2 = allocs2.Single(a => a.FacilityId == entA.Id);
        var allocB2 = allocs2.Single(a => a.FacilityId == entB.Id);
        Assert.True(allocB2.LaborAllocated > allocA2.LaborAllocated);
    }

    [Fact]
    public void EnvironmentAwareLifeSupport_DistinguishesEarthVsLuna_AndTriggersShortageInterrupt()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("e1020000000000000000000000000002"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;

        // 1. Earth breathable surface habitat -> ZERO bottled oxygen consumed!
        var earth = campaign.InspectBodyGeography(sol, "planet-earth");
        var earthLoc = FindValidLand(campaign, sol.Id, "planet-earth", earth, 35.0, -100.0);
        var earthEnt = campaign.PlacePlanetaryEntity(sol.Id, "planet-earth", earth, PlanetaryEntityKind.SurfaceFacility, earthLoc, 0, label: "Plains Base");
        campaign.InitializeEconomicFacility("civ-sol", sol, "planet-earth", earthEnt.Id,
            starterModuleBlueprints: ["solar-power-array", "bulk-storage-yard", "habitation-module", "civic-services-module"],
            initialStock:
            [
                new(EconomyMaterials.Water, 500),
                new(EconomyMaterials.LifeSupportConsumables, 500),
                // Note: ZERO bottled oxygen stocked on Earth!
            ],
            seedWorkforceCapacity: 0, startOperational: true);
        campaign.AddPopulationCohort("civ-sol", sol, "planet-earth", earthEnt.Id, WorkforceSkillTier.General, 20);

        var (_, earthSettlements, _, _) = campaign.GetBodyPopulationState(sol.Id, "planet-earth");
        var earthStatus = earthSettlements.Single(s => s.FacilityId == earthEnt.Id);
        Assert.Equal(HabitatEnvironmentMode.BreathableOpen, earthStatus.EnvironmentMode);
        Assert.Equal(0.0, earthStatus.OxygenConsumptionKgPerDay, 3);
        Assert.Equal("Healthy", earthStatus.PrimaryIssue);
        Assert.Equal(1.0, earthStatus.LifeSupportHealth, 3);

        // 2. Luna pressurized closed-loop habitat -> consumes O2, triggers urgent LifeSupportShortage interrupt when O2 empties!
        var luna = campaign.InspectBodyGeography(sol, "moon-moon");
        var lunaLoc = FindValidLand(campaign, sol.Id, "moon-moon", luna, 8.5, 31.4);
        var lunaEnt = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", luna, PlanetaryEntityKind.SurfaceFacility, lunaLoc, 0, label: "Tycho Outpost");
        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-moon", lunaEnt.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "habitation-module"],
            initialStock:
            [
                new(EconomyMaterials.Water, 1_000),
                new(EconomyMaterials.LifeSupportConsumables, 1_000),
                new(EconomyMaterials.Oxygen, 17.0), // Exact 1.0 day of O2 for 20 inhabitants (20 * 0.85 = 17 kg/day)!
            ],
            seedWorkforceCapacity: 0, startOperational: true);

        // Bed capacity check: 1 habitation-module has 40 beds -> adding 45 rejects overcrowding!
        Assert.Throws<InvalidOperationException>(() =>
            campaign.AddPopulationCohort("civ-sol", sol, "moon-moon", lunaEnt.Id, WorkforceSkillTier.General, 45));

        campaign.AddPopulationCohort("civ-sol", sol, "moon-moon", lunaEnt.Id, WorkforceSkillTier.General, 20);

        // Without civic-services-module -> efficiency degraded (0.70) due to LowServices!
        var (_, lunaBefore, _, _) = campaign.GetBodyPopulationState(sol.Id, "moon-moon");
        var lunaSt0 = lunaBefore.Single(s => s.FacilityId == lunaEnt.Id);
        Assert.Equal(HabitatEnvironmentMode.PressurizedClosedLoop, lunaSt0.EnvironmentMode);
        Assert.Equal(17.0, lunaSt0.OxygenConsumptionKgPerDay, 2);
        Assert.Equal(0.0, lunaSt0.ServiceSatisfaction, 3);
        Assert.Equal(0.70, lunaSt0.EffectiveWorkforceEfficiency, 2);

        // Advance 3 days -> should interrupt at ~1 day when O2 hits 0 with LifeSupportShortage!
        var adv = campaign.AdvanceTo(3L * TimeSpan.TicksPerDay);
        Assert.True(adv.Interrupted, "Life-support exhaustion must interrupt time advancement.");
        Assert.Contains(adv.Events, e => e.Kind == EconomicSimulationEngine.EventLifeSupportShortage);

        var (_, lunaDry, _, _) = campaign.GetBodyPopulationState(sol.Id, "moon-moon");
        var lunaStDry = lunaDry.Single(s => s.FacilityId == lunaEnt.Id);
        Assert.Equal(ProductionBottleneck.LifeSupportShortage, lunaStDry.BottleneckFlag);
        Assert.Equal(0.25, lunaStDry.LifeSupportHealth, 3);

        // Resupply O2 -> health immediately recovers!
        campaign.DepositFacilityStock(lunaEnt.Id, EconomyMaterials.Oxygen, 500.0);
        var (_, lunaRecovered, _, _) = campaign.GetBodyPopulationState(sol.Id, "moon-moon");
        Assert.Equal(1.0, lunaRecovered.Single(s => s.FacilityId == lunaEnt.Id).LifeSupportHealth, 3);
    }

    [Fact]
    public void PassengerCohortTransfer_ConservesHeadcountAcrossSaveRestore_AndRespectsBedCapacity()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("e1030000000000000000000000000003"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;
        campaign.SeedSolIndustrializationLunaBootstrap();

        // Initialize O'Neill Habitat with 1 habitation-module (40 beds) and 38 residents (only 2 beds free!).
        var oneillFac = campaign.InitializeEconomicFacility("civ-sol", sol, "station-oneill",
            entityId: null, nameOverride: "O'Neill Habitat",
            starterModuleBlueprints: ["solar-power-array", "bulk-storage-yard", "habitation-module", "civic-services-module"],
            initialStock:
            [
                new(EconomyMaterials.Water, 2_000),
                new(EconomyMaterials.Oxygen, 2_000),
                new(EconomyMaterials.LifeSupportConsumables, 2_000),
            ],
            seedWorkforceCapacity: 0, startOperational: true);
        campaign.AddPopulationCohort("civ-sol", sol, "station-oneill", oneillFac.FacilityId, WorkforceSkillTier.General, 38);

        var yardId = SeededCampaign.OrbitalFacilityId(sol.Id, "station-staryard");
        var yardBefore = campaign.GetBodyPopulationState(sol.Id, "station-staryard").Cohorts.Sum(c => c.Count);

        // Embark 4 Engineers from Earth Staryard -> O'Neill Habitat (only 2 beds free -> should arrive Blocked without losing anyone!).
        var transfer = campaign.RelocatePopulationCohort("civ-sol", sol, "station-staryard", yardId,
            "station-oneill", oneillFac.FacilityId, WorkforceSkillTier.Engineer, 4);
        Assert.Equal(PassengerTransferState.InTransit, transfer.State);
        Assert.Equal(yardBefore - 4, campaign.GetBodyPopulationState(sol.Id, "station-staryard").Cohorts.Sum(c => c.Count));

        // Save & restore MID-TRANSIT!
        var restored = SeededCampaign.Restore(campaign.Save());
        restored.AdvanceTo(transfer.ArrivesAtTicks + TimeSpan.TicksPerMinute);

        var blockedTr = restored.GetBodyPopulationState(sol.Id, "station-oneill").PassengerTransfers.Single(t => t.TransferId == transfer.TransferId);
        Assert.Equal(PassengerTransferState.Blocked, blockedTr.State);
        Assert.Equal(38, restored.GetBodyPopulationState(sol.Id, "station-oneill").Cohorts.Sum(c => c.Count));

        // Relocate 4 General workers out of O'Neill to free beds -> next retry tick disembarks the 4 Engineers cleanly!
        restored.RelocatePopulationCohort("civ-sol", sol, "station-oneill", oneillFac.FacilityId,
            "station-staryard", yardId, WorkforceSkillTier.General, 4);
        restored.AdvanceTo(restored.AtTicks + 14L * TimeSpan.TicksPerHour);

        var arrivedTr = restored.GetBodyPopulationState(sol.Id, "station-oneill").PassengerTransfers.Single(t => t.TransferId == transfer.TransferId);
        Assert.Equal(PassengerTransferState.Arrived, arrivedTr.State);
        var totalConserved = restored.GetBodyPopulationState(sol.Id, "station-staryard").Cohorts.Sum(c => c.Count)
            + restored.GetBodyPopulationState(sol.Id, "station-oneill").Cohorts.Sum(c => c.Count);
        Assert.Equal(yardBefore + 38, totalConserved);
    }

    private static GeodeticPosition FindValidLand(SeededCampaign campaign, SystemId sysId, string bodyId,
        PlanetaryGeography.PlanetaryWorld world, double latDeg, double lonDeg)
    {
        for (var i = 0; i <= 40; i++)
        {
            var cand = PlanetaryCoordinates.Normalize(new(
                double.DegreesToRadians(latDeg + (i / 8) * 0.25),
                double.DegreesToRadians(lonDeg + (i % 8) * 0.25), 0));
            if (campaign.ValidatePlanetaryPlacement(sysId, bodyId, world, PlanetaryEntityKind.SurfaceFacility, cand, 0).IsValid)
                return cand;
        }
        throw new InvalidOperationException($"Unable to find valid land on '{bodyId}'.");
    }
}
