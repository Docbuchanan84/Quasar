using Quasar.Simulation;
using Xunit;

namespace Quasar.Simulation.Tests;

public sealed class EconomyEngineeringAndTechTests
{
    [Fact]
    public void ResearchToDesignToManufactureToInstall_MeasurablyBoostsLunarExtraction()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("f1010000000000000000000000000001"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;
        campaign.SeedSolIndustrializationLunaBootstrap();

        var lunaFacs = campaign.GetBodyFacilities(sol.Id, "moon-moon");
        var hub = lunaFacs.Single(f => f.ProjectedFacility.Name == "Lunar Base Alpha").ProjectedFacility;
        var mine = lunaFacs.Single(f => f.ProjectedFacility.Name == "Tranquillitatis Mine").ProjectedFacility;

        Assert.Equal(new ResearchLab(hub.FacilityId, "Lunar Base Alpha", Busy: false),
            Assert.Single(campaign.GetResearchLabs("civ-sol")));
        Assert.Empty(campaign.GetResearchLabs("another-civilization"));

        // 1. Tech-gated validation: 2.2m titanium drill requires 'deep-drilling' -> rejected before unlock!
        var drillParams = new Dictionary<string, double>
        {
            ["boreDiameterM"] = 2.2,
            ["drivePowerKw"] = 320.0,
            ["alloyTier"] = 2.0,
        };
        var previewLocked = campaign.PreviewComponentDesign("civ-sol", ComponentDesignFamily.ExcavationDrill, "Mk-2 Deep Drill", drillParams);
        Assert.Equal(DesignStatus.Draft, previewLocked.Status);
        Assert.Contains(previewLocked.ValidationIssues, m => m.Contains("deep-drilling", StringComparison.OrdinalIgnoreCase));
        Assert.Throws<InvalidOperationException>(() =>
            campaign.SaveComponentDesign("civ-sol", ComponentDesignFamily.ExcavationDrill, "Mk-2 Deep Drill", drillParams, requireValidated: true));

        // Prerequisite gating: Tier 3 high-efficiency-solar cannot start before Tier 2 deep-drilling!
        Assert.Throws<InvalidOperationException>(() =>
            campaign.StartTechnologyResearch("civ-sol", hub.FacilityId, TechnologyCatalog.HighEfficiencySolar));

        // 2. Start analytical research for 'deep-drilling' in Lunar Base Alpha's Research Lab -> advance to completion!
        var researchOrder = campaign.StartTechnologyResearch("civ-sol", hub.FacilityId, TechnologyCatalog.DeepDrilling);
        Assert.True(researchOrder.RatePointsPerHour >= 16.0); // 8 base + 8 engineers * 1.25 = 18 RP/hr
        Assert.NotNull(researchOrder.CompletesAtTicks);
        Assert.True(Assert.Single(campaign.GetResearchLabs("civ-sol")).Busy);
        Assert.True(Assert.Single(SeededCampaign.Restore(campaign.Save()).GetResearchLabs("civ-sol")).Busy);

        var advTech = campaign.AdvanceTo(researchOrder.CompletesAtTicks!.Value + TimeSpan.TicksPerMinute);
        Assert.Contains(advTech.Events, e => e.Kind == SeededCampaign.EventTechUnlocked);
        Assert.Contains(TechnologyCatalog.DeepDrilling, campaign.GetUnlockedTechnologies("civ-sol"));
        Assert.False(Assert.Single(campaign.GetResearchLabs("civ-sol")).Busy);

        // 3. Validate & save Revision 1 upgraded drill now that 'deep-drilling' is unlocked!
        var rev1 = campaign.SaveComponentDesign("civ-sol", ComponentDesignFamily.ExcavationDrill, "Mk-2 Deep Drill", drillParams);
        Assert.Equal(DesignStatus.Validated, rev1.Status);
        Assert.Equal(1, rev1.Revision);
        var rev1Rate = rev1.DerivedMetrics["excavationRateKgPerHour"];
        Assert.True(rev1Rate > 6_000.0, $"Expected engineered 2.2m titanium drill > 6,000 kg/h (got {rev1Rate:F1}).");

        // Top up Lunar Base Alpha with enough titanium/frames/parts from mining/refining to manufacture the heavy drill,
        // and verify exact BOM deduction!
        foreach (var item in rev1.BillOfMaterials)
            campaign.DepositFacilityStock(hub.FacilityId, item.CommodityId, item.MassKg);
        var framesBefore = campaign.TryGetFacilityState(hub.FacilityId)!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.StructuralFrames);
        var expectedFramesCost = rev1.BillOfMaterials.Single(b => b.CommodityId == EconomyMaterials.StructuralFrames).MassKg;

        var hw = campaign.ManufactureComponentDesign("civ-sol", hub.FacilityId, rev1.DesignId, rev1.Revision);
        Assert.Equal(rev1.DesignId, hw.DesignId);
        Assert.Equal(1, hw.Revision);
        Assert.Equal(framesBefore - expectedFramesCost,
            campaign.TryGetFacilityState(hub.FacilityId)!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.StructuralFrames), 2);

        // 4. Measure baseline extraction vs upgraded extraction!
        var baselineSite = campaign.GetBodyExtractionSites(sol, "moon-moon").Single(s => s.Site.EntityId == mine.FacilityId);
        Assert.Equal(1_500.0, baselineSite.Site.Config.NominalRateKgPerHour, 2);

        var installedHw = campaign.InstallManufacturedHardware(hw.ItemId, mine.FacilityId);
        Assert.Equal(mine.FacilityId, installedHw.InstalledOnId);

        var upgradedSite = campaign.GetBodyExtractionSites(sol, "moon-moon").Single(s => s.Site.EntityId == mine.FacilityId);
        Assert.Equal(rev1Rate, upgradedSite.Site.Config.NominalRateKgPerHour, 2);
        Assert.Equal(rev1.DesignId, upgradedSite.Site.Config.InstalledDesignId);
        Assert.Equal(1, upgradedSite.Site.Config.InstalledDesignRevision);

        var oreBefore = campaign.TryGetFacilityState(mine.FacilityId)!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.TitaniumIlmenite);
        campaign.AdvanceTo(campaign.AtTicks + 2L * TimeSpan.TicksPerHour);
        var oreAfter = campaign.TryGetFacilityState(mine.FacilityId)!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.TitaniumIlmenite);
        var siteAfter = campaign.GetBodyExtractionSites(sol, "moon-moon").Single(s => s.Site.EntityId == mine.FacilityId);
        var mined2h = (oreAfter - oreBefore) + siteAfter.ProjectedStoredOutputKg;
        Assert.True(mined2h > 4_000.0, $"Upgraded drill must extract measurably more than 1,500 kg/h baseline (got {mined2h:F1} kg in 2h).");

        // 5. Revision immutability: editing the design into Revision 2 NEVER mutates Revision 1's installed drill!
        var rev2 = campaign.SaveComponentDesign("civ-sol", ComponentDesignFamily.ExcavationDrill, "Mk-2 Compact Drill",
            new Dictionary<string, double> { ["boreDiameterM"] = 0.6, ["drivePowerKw"] = 60.0, ["alloyTier"] = 1.0 },
            existingDesignId: rev1.DesignId);
        Assert.Equal(2, rev2.Revision);
        Assert.True(rev2.DerivedMetrics["excavationRateKgPerHour"] < 1_000.0);

        // Save & restore checkpoint -> verify Revision 1 pinned rate and both design revisions persist identically!
        var restored = SeededCampaign.Restore(campaign.Save());
        var restoredSite = restored.GetBodyExtractionSites(sol, "moon-moon").Single(s => s.Site.EntityId == mine.FacilityId);
        Assert.Equal(rev1Rate, restoredSite.Site.Config.NominalRateKgPerHour, 2);
        Assert.Equal(1, restoredSite.Site.Config.InstalledDesignRevision);
        var (_, _, designs, _, hardware) = restored.GetEngineeringState("civ-sol");
        Assert.Equal(2, designs.Count(d => d.DesignId == rev1.DesignId));
        Assert.Single(hardware);
    }

    [Fact]
    public void CargoModulePowerGeneratorAssemblyAndSeededTorchRefit_ApplyRealPerformanceChanges()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("f1020000000000000000000000000002"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;
        campaign.SeedSolIndustrializationLunaBootstrap();

        var hub = campaign.GetBodyFacilities(sol.Id, "moon-moon").Single(f => f.ProjectedFacility.Name == "Lunar Base Alpha").ProjectedFacility;
        var rover = campaign.GetPlanetaryEntities(sol.Id, "moon-moon").Single(e => e.Kind == PlanetaryEntityKind.CargoRover);

        // 1. Design, manufacture & install upgraded 55 m³ CargoModule (39.6 t capacity) onto Rover-1!
        var cargoDesign = campaign.SaveComponentDesign("civ-sol", ComponentDesignFamily.CargoModule, "Heavy 55m3 Lunar Hold",
            new Dictionary<string, double> { ["volumeM3"] = 55.0, ["alloyTier"] = 1.0, ["cryoInsulated"] = 0.0 });
        foreach (var item in cargoDesign.BillOfMaterials)
            campaign.DepositFacilityStock(hub.FacilityId, item.CommodityId, item.MassKg);
        var cargoHw = campaign.ManufactureComponentDesign("civ-sol", hub.FacilityId, cargoDesign.DesignId, cargoDesign.Revision);
        campaign.InstallManufacturedHardware(cargoHw.ItemId, rover.Id);

        var upgradedRover = campaign.GetPlanetaryEntities(sol.Id, "moon-moon").Single(e => e.Id == rover.Id);
        Assert.Equal(cargoDesign.DerivedMetrics["maxPayloadMassKg"],
            upgradedRover.CargoHold!.GetPoolUsage(StorageForm.BulkSolid).MaxMassKg, 1);

        // 2. Design, manufacture & install engineered Solar PowerGenerator (1,000 m² @ 24% = 326.6 kW) onto Lunar Base Alpha!
        var powerBefore = campaign.TryGetFacilityState(hub.FacilityId)!.Flow.PowerGeneratedKw;
        var powerDesign = campaign.SaveComponentDesign("civ-sol", ComponentDesignFamily.PowerGenerator, "1000m2 Solar Wing",
            new Dictionary<string, double> { ["generatorMode"] = 0.0, ["scaleMetric"] = 1_000.0, ["efficiencyPct"] = 24.0 });
        foreach (var item in powerDesign.BillOfMaterials)
            campaign.DepositFacilityStock(hub.FacilityId, item.CommodityId, item.MassKg);
        var powerHw = campaign.ManufactureComponentDesign("civ-sol", hub.FacilityId, powerDesign.DesignId, powerDesign.Revision);
        campaign.InstallManufacturedHardware(powerHw.ItemId, hub.FacilityId);

        var powerAfter = campaign.TryGetFacilityState(hub.FacilityId)!.Flow.PowerGeneratedKw;
        Assert.True(powerAfter > powerBefore + 300.0,
            $"Installing engineered 326 kW solar array must raise facility power ({powerBefore:F1} -> {powerAfter:F1} kW).");

        // 3. Component-up AssemblyDesign rollup combining CargoModule + PowerGenerator.
        var assembly = campaign.SaveAssemblyDesign("civ-sol", AssemblyKind.CivilianVehicle, "Solar Heavy Hauler Mk-1",
            [
                new("CargoHold", cargoDesign.DesignId, cargoDesign.Revision),
                new("PowerPack", powerDesign.DesignId, powerDesign.Revision),
            ]);
        Assert.Equal(cargoDesign.DerivedMetrics["maxPayloadMassKg"], assembly.PayloadCapacityKg, 1);
        Assert.True(assembly.DryMassKg > 4_500.0);
        Assert.NotEmpty(assembly.TotalBom);

        // 4. Unified Seeded Fusion Torch Refit on Cislunar Clipper ('ship-freighter')!
        var refitPerf = campaign.RefitSeededSpacecraftTorch("civ-sol", sol, "ship-freighter", new FusionTorchDesign(240, 800, 2));
        Assert.Equal(0.75, refitPerf.RatedMassFlowKgPerSecond, 4);
        Assert.True(refitPerf.TheoreticalDeltaVMPerSecond > 100_000.0);
    }
}
