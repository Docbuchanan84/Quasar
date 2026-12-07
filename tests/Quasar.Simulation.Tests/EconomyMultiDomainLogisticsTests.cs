using System.Collections.Immutable;
using Quasar.Simulation;
using Xunit;

namespace Quasar.Simulation.Tests;

public sealed class EconomyMultiDomainLogisticsTests
{
    [Fact]
    public void MaritimeAndAerialCarriers_EnforceTerminals_AndOperateAcrossTitanAndMars()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("d2010000000000000000000000000001"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;

        // ---------------------------------------------------------------------
        // 1. Titan Cryogenic Hydrocarbon Ocean — CargoShip requires SeaportTerminal
        // ---------------------------------------------------------------------
        var titanWorld = campaign.InspectBodyGeography(sol, "moon-titan");
        var (coastA, coastB, seaLoc) = FindCoastalPairAndSea(campaign, sol.Id, "moon-titan", titanWorld);

        var portEntA = campaign.PlacePlanetaryEntity(sol.Id, "moon-titan", titanWorld,
            PlanetaryEntityKind.SurfaceFacility, coastA, 0, label: "Kraken North Terminal");
        var portEntB = campaign.PlacePlanetaryEntity(sol.Id, "moon-titan", titanWorld,
            PlanetaryEntityKind.SurfaceFacility, coastB, 0, label: "Kraken South Terminal");

        // Start WITHOUT seaport-terminal to verify explicit terminal blocking!
        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-titan", portEntA.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard"],
            initialStock: [new(EconomyMaterials.LiquidMethane, 40_000)],
            seedWorkforceCapacity: 12, startOperational: true);
        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-titan", portEntB.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard"],
            seedWorkforceCapacity: 12, startOperational: true);

        var tanker = campaign.PlacePlanetaryEntity(sol.Id, "moon-titan", titanWorld,
            PlanetaryEntityKind.CargoShip, seaLoc, 0, label: "Cryo Tanker-1");

        var blockedSeaOrder = campaign.AssignPlanetaryHaulOrder("civ-sol", sol, "moon-titan",
            tanker.Id, portEntA.Id, portEntB.Id, EconomyMaterials.LiquidMethane, 25_000, repeat: false);
        // Advance enough for tanker to reach port A if not already within 30 km coastal apron.
        campaign.AdvanceTo(campaign.AtTicks + 8L * TimeSpan.TicksPerHour);
        var blockedSeaState = campaign.GetBodyTransportOrders(sol.Id, "moon-titan").Single(o => o.OrderId == blockedSeaOrder.OrderId);
        Assert.Equal(TransportOrderState.Blocked, blockedSeaState.State);
        Assert.Contains("seaport-terminal", blockedSeaState.StatusMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        campaign.CancelTransportOrder(blockedSeaOrder.OrderId);

        // Now initialize terminals WITH seaport-terminal and verify real conserved cryogenic delivery!
        var portEntA2 = campaign.PlacePlanetaryEntity(sol.Id, "moon-titan", titanWorld,
            PlanetaryEntityKind.SurfaceFacility, OffsetLand(campaign, sol.Id, "moon-titan", titanWorld, coastA), 0, label: "Kraken Seaport A");
        var portEntB2 = campaign.PlacePlanetaryEntity(sol.Id, "moon-titan", titanWorld,
            PlanetaryEntityKind.SurfaceFacility, OffsetLand(campaign, sol.Id, "moon-titan", titanWorld, coastB), 0, label: "Kraken Seaport B");
        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-titan", portEntA2.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "seaport-terminal"],
            initialStock: [new(EconomyMaterials.LiquidMethane, 40_000)],
            seedWorkforceCapacity: 12, startOperational: true);
        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-titan", portEntB2.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "seaport-terminal"],
            seedWorkforceCapacity: 12, startOperational: true);

        var activeSeaOrder = campaign.AssignPlanetaryHaulOrder("civ-sol", sol, "moon-titan",
            tanker.Id, portEntA2.Id, portEntB2.Id, EconomyMaterials.LiquidMethane, 20_000, repeat: false);
        campaign.AdvanceTo(campaign.AtTicks + 12L * TimeSpan.TicksPerHour);
        var seaDone = campaign.GetBodyTransportOrders(sol.Id, "moon-titan").Single(o => o.OrderId == activeSeaOrder.OrderId);
        Assert.Equal(TransportOrderState.Delivered, seaDone.State);
        Assert.Equal(20_000, seaDone.TotalDeliveredKg, 2);

        var portAFinal = campaign.TryGetFacilityState(portEntA2.Id)!.ProjectedFacility;
        var portBFinal = campaign.TryGetFacilityState(portEntB2.Id)!.ProjectedFacility;
        Assert.Equal(40_000, portAFinal.Inventory.StoredKg(EconomyMaterials.LiquidMethane)
            + portBFinal.Inventory.StoredKg(EconomyMaterials.LiquidMethane), 2);

        // ---------------------------------------------------------------------
        // 2. Mars Thin Atmosphere — CargoAircraft requires AirfieldTerminal
        // ---------------------------------------------------------------------
        var marsWorld = campaign.InspectBodyGeography(sol, "planet-mars");
        var marsA = FindValidLand(campaign, sol.Id, "planet-mars", marsWorld, 10.0, 20.0);
        var marsB = FindValidLand(campaign, sol.Id, "planet-mars", marsWorld, 10.7, 20.0); // ~41 km north
        var airOrigin = campaign.PlacePlanetaryEntity(sol.Id, "planet-mars", marsWorld,
            PlanetaryEntityKind.SurfaceFacility, marsA, 0, label: "Jezero Strip");
        var airDest = campaign.PlacePlanetaryEntity(sol.Id, "planet-mars", marsWorld,
            PlanetaryEntityKind.SurfaceFacility, marsB, 0, label: "Syrtis Outpost");

        campaign.InitializeEconomicFacility("civ-sol", sol, "planet-mars", airOrigin.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard"],
            initialStock: [new(EconomyMaterials.ElectronicComponents, 6_000)],
            seedWorkforceCapacity: 12, startOperational: true);
        campaign.InitializeEconomicFacility("civ-sol", sol, "planet-mars", airDest.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "airfield-terminal"],
            seedWorkforceCapacity: 12, startOperational: true);

        var aircraft = campaign.PlacePlanetaryEntity(sol.Id, "planet-mars", marsWorld,
            PlanetaryEntityKind.CargoAircraft, marsA with { HeightKm = 2.5 }, 0, altitudeKm: 2.5, label: "Ares Freighter-1");

        // Origin lacks airfield-terminal -> Blocked!
        var blockedAir = campaign.AssignPlanetaryHaulOrder("civ-sol", sol, "planet-mars",
            aircraft.Id, airOrigin.Id, airDest.Id, EconomyMaterials.ElectronicComponents, 5_000, repeat: false);
        Assert.Equal(TransportOrderState.Blocked, blockedAir.State);
        Assert.Contains("airfield-terminal", blockedAir.StatusMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        campaign.CancelTransportOrder(blockedAir.OrderId);

        // Place certified origin with airfield-terminal -> delivers cleanly across Martian thin atmosphere!
        var airOrigin2 = campaign.PlacePlanetaryEntity(sol.Id, "planet-mars", marsWorld,
            PlanetaryEntityKind.SurfaceFacility, OffsetLand(campaign, sol.Id, "planet-mars", marsWorld, marsA), 0, label: "Jezero Airfield");
        campaign.InitializeEconomicFacility("civ-sol", sol, "planet-mars", airOrigin2.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard", "airfield-terminal"],
            initialStock: [new(EconomyMaterials.ElectronicComponents, 6_000)],
            seedWorkforceCapacity: 12, startOperational: true);

        var activeAir = campaign.AssignPlanetaryHaulOrder("civ-sol", sol, "planet-mars",
            aircraft.Id, airOrigin2.Id, airDest.Id, EconomyMaterials.ElectronicComponents, 5_000, repeat: false);
        campaign.AdvanceTo(campaign.AtTicks + 4L * TimeSpan.TicksPerHour);
        var airDone = campaign.GetBodyTransportOrders(sol.Id, "planet-mars").Single(o => o.OrderId == activeAir.OrderId);
        Assert.Equal(TransportOrderState.Delivered, airDone.State);
        Assert.Equal(5_000, campaign.TryGetFacilityState(airDest.Id)!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.ElectronicComponents), 2);
        Assert.Equal(1_000, campaign.TryGetFacilityState(airOrigin2.Id)!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.ElectronicComponents), 2);
    }

    [Fact]
    public void PipelinesAndConveyors_TransferAnalytically_WithStrictMassConservation()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("d2020000000000000000000000000002"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;
        var lunaWorld = campaign.InspectBodyGeography(sol, "moon-moon");

        var ptA = FindValidLand(campaign, sol.Id, "moon-moon", lunaWorld, 8.5, 31.4);
        var ptB = FindValidLand(campaign, sol.Id, "moon-moon", lunaWorld, 8.7, 31.5);
        var entA = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld, PlanetaryEntityKind.SurfaceFacility, ptA, 0, label: "Source Depot");
        var entB = campaign.PlacePlanetaryEntity(sol.Id, "moon-moon", lunaWorld, PlanetaryEntityKind.SurfaceFacility, ptB, 0, label: "Sink Refinery");

        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-moon", entA.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard"],
            initialStock:
            [
                new(EconomyMaterials.TitaniumIlmenite, 50_000),
                new(EconomyMaterials.Water, 20_000),
                new(EconomyMaterials.SteelAlloy, 5_000),
                new(EconomyMaterials.StructuralFrames, 5_000),
                new(EconomyMaterials.MachineryParts, 3_000),
            ],
            seedWorkforceCapacity: 12, startOperational: true);
        campaign.InitializeEconomicFacility("civ-sol", sol, "moon-moon", entB.Id,
            starterModuleBlueprints: ["fission-reactor-small", "bulk-storage-yard"],
            seedWorkforceCapacity: 12, startOperational: true);

        // StorageForm validation: Pipeline rejects BulkSolid; Conveyor rejects LiquidTank.
        Assert.Throws<ArgumentException>(() => campaign.BuildInfrastructureLink("civ-sol", sol, "moon-moon",
            InfrastructureLinkKind.Pipeline, entA.Id, entB.Id, skipMaterialCost: false, commodityId: EconomyMaterials.TitaniumIlmenite));
        Assert.Throws<ArgumentException>(() => campaign.BuildInfrastructureLink("civ-sol", sol, "moon-moon",
            InfrastructureLinkKind.Conveyor, entA.Id, entB.Id, skipMaterialCost: false, commodityId: EconomyMaterials.Water));

        var pipe = campaign.BuildInfrastructureLink("civ-sol", sol, "moon-moon",
            InfrastructureLinkKind.Pipeline, entA.Id, entB.Id, skipMaterialCost: false, commodityId: EconomyMaterials.Water);
        var conv = campaign.BuildInfrastructureLink("civ-sol", sol, "moon-moon",
            InfrastructureLinkKind.Conveyor, entA.Id, entB.Id, skipMaterialCost: false, commodityId: EconomyMaterials.TitaniumIlmenite);

        // Advance 2 hours (20 kg/s * 7200s > 20t water; 30 kg/s * 7200s > 50t ore).
        campaign.AdvanceTo(campaign.AtTicks + 2L * TimeSpan.TicksPerHour);
        campaign.FlushBodyContinuousLinks(sol.Id, "moon-moon");

        var facA = campaign.TryGetFacilityState(entA.Id)!.ProjectedFacility;
        var facB = campaign.TryGetFacilityState(entB.Id)!.ProjectedFacility;
        Assert.Equal(20_000, facB.Inventory.StoredKg(EconomyMaterials.Water), 2);
        Assert.Equal(0, facA.Inventory.StoredKg(EconomyMaterials.Water), 2);
        Assert.Equal(50_000, facB.Inventory.StoredKg(EconomyMaterials.TitaniumIlmenite), 2);
        Assert.Equal(0, facA.Inventory.StoredKg(EconomyMaterials.TitaniumIlmenite), 2);
        Assert.Equal(20_000, campaign.GetBodyInfrastructureLinks(sol.Id, "moon-moon").Single(l => l.LinkId == pipe.LinkId).TotalTransferredKg, 2);
        Assert.Equal(50_000, campaign.GetBodyInfrastructureLinks(sol.Id, "moon-moon").Single(l => l.LinkId == conv.LinkId).TotalTransferredKg, 2);
    }

    [Fact]
    public void SurfaceToOrbitAndOrbitalFreighter_CoupleDeltaV_ConsumePropellant_AndPersistRoundTrip()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("d2030000000000000000000000000003"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;
        campaign.SeedSolIndustrializationLunaBootstrap();

        // 1. Physics sanity: Earth ascent Δv & propellant >> Luna ascent Δv & propellant; oversize payload rejected.
        var lunaEst = campaign.EstimateSurfaceToOrbitTransfer(sol, "moon-moon", 5_000, isAscent: true);
        var earthEst = campaign.EstimateSurfaceToOrbitTransfer(sol, "planet-earth", 5_000, isAscent: true);
        var oversize = campaign.EstimateSurfaceToOrbitTransfer(sol, "moon-moon", 50_000, isAscent: true);
        Assert.True(lunaEst.IsFeasible);
        Assert.True(earthEst.IsFeasible);
        Assert.False(oversize.IsFeasible);
        Assert.True(earthEst.RequiredDeltaVMps > lunaEst.RequiredDeltaVMps * 3.0);
        Assert.True(earthEst.RequiredPropellantKg > lunaEst.RequiredPropellantKg * 4.0);

        // 2. Launch 1,500 kg structural frames from Lunar Base Alpha -> Earth Staryard!
        var lunaBase = campaign.GetBodyFacilities(sol.Id, "moon-moon").Single(f => f.ProjectedFacility.Name == "Lunar Base Alpha").ProjectedFacility;
        var staryardId = SeededCampaign.OrbitalFacilityId(sol.Id, "station-staryard");
        var staryardBefore = campaign.TryGetFacilityState(staryardId)!.ProjectedFacility;
        var initialFramesLuna = lunaBase.Inventory.StoredKg(EconomyMaterials.StructuralFrames);
        var initialFramesYard = staryardBefore.Inventory.StoredKg(EconomyMaterials.StructuralFrames);
        var initialPropLuna = lunaBase.Inventory.StoredKg(EconomyMaterials.RefinedPropellant);

        var transfer = campaign.LaunchSurfaceToOrbitTransfer(
            "civ-sol", sol, "moon-moon", lunaBase.FacilityId,
            "station-staryard", staryardId, isAscent: true,
            EconomyMaterials.StructuralFrames, 1_500);

        Assert.Equal(SurfaceToOrbitTransferState.InTransit, transfer.State);
        Assert.True(transfer.PropellantConsumedKg > 5_000);
        Assert.Equal(initialPropLuna - transfer.PropellantConsumedKg,
            campaign.TryGetFacilityState(lunaBase.FacilityId)!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.RefinedPropellant), 2);
        Assert.Equal(initialFramesLuna - 1_500,
            campaign.TryGetFacilityState(lunaBase.FacilityId)!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.StructuralFrames), 2);

        // 3. Save & restore MID-ASCENT, then advance past arrival and verify exact conserved delivery!
        var restored = SeededCampaign.Restore(campaign.Save());
        restored.AdvanceTo(transfer.ArrivesAtTicks + TimeSpan.TicksPerMinute);
        var trDone = restored.GetSystemSurfaceToOrbitTransfers(sol.Id).Single(t => t.TransferId == transfer.TransferId);
        Assert.Equal(SurfaceToOrbitTransferState.Delivered, trDone.State);
        Assert.Equal(initialFramesYard + 1_500,
            restored.TryGetFacilityState(staryardId)!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.StructuralFrames), 2);

        // 4. Dock Orbital Freighter ("ship-freighter") at Earth Staryard -> load 4,000 kg -> assert real Tsiolkovsky Δv drop!
        var docked = restored.DockSpacecraftAtFacility("civ-sol", sol, "ship-freighter", staryardId);
        Assert.Equal(staryardId, docked.DockedFacilityId);

        var perfEmpty = restored.Simulation.MutateSystem(sol.Id, (_, movement) => movement.View("ship-freighter").Propulsion)!;
        Assert.NotNull(perfEmpty);

        var (loadedRec, movedKg, perfLoaded) = restored.TransferSpacecraftCargo(
            "civ-sol", sol, "ship-freighter", EconomyMaterials.StructuralFrames, 4_000, loadOntoShip: true);
        Assert.Equal(4_000, movedKg, 2);
        Assert.NotNull(perfLoaded);
        Assert.Equal(perfEmpty.DryMassKg + 4_000, perfLoaded!.DryMassKg, 2);
        Assert.True(perfLoaded.TheoreticalDeltaVMPerSecond < perfEmpty.TheoreticalDeltaVMPerSecond,
            $"Loading 4 t cargo must reduce orbital freighter Δv ({perfEmpty.TheoreticalDeltaVMPerSecond:F1} -> {perfLoaded.TheoreticalDeltaVMPerSecond:F1}).");
        Assert.True(perfLoaded.InitialAccelerationMPerSecond2 < perfEmpty.InitialAccelerationMPerSecond2);
        Assert.Equal(4_000, loadedRec.CargoHold.StoredKg(EconomyMaterials.StructuralFrames), 2);

        // 5. Real tank refueling from facility inventory (drain 10 t via refit then refuel from Earth Staryard tanks).
        var capKg = restored.Simulation.MutateSystem(sol.Id, (_, movement) =>
        {
            var curProp = movement.PropulsionOf("ship-freighter")!;
            movement.RefitCoastingSpacecraft("ship-freighter", curProp with { Tank = curProp.Tank with { QuantityKg = curProp.Tank.CapacityKg - 10_000 } });
            return curProp.Tank.CapacityKg;
        });
        var yardPropBefore = restored.TryGetFacilityState(staryardId)!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.RefinedPropellant);

        var (refueledKg, perfRefueled) = restored.RefuelSpacecraftFromFacility("civ-sol", sol, "ship-freighter", 10_000);
        Assert.Equal(10_000, refueledKg, 2);
        Assert.Equal(capKg, perfRefueled.AvailablePropellantKg, 2);
        Assert.Equal(yardPropBefore - 10_000,
            restored.TryGetFacilityState(staryardId)!.ProjectedFacility.Inventory.StoredKg(EconomyMaterials.RefinedPropellant), 2);
    }

    [Fact]
    public void AutomatedResupplyAndScheduledCorridorService_ConserveMass_AndRunHandsFree()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("d2040000000000000000000000000004"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;
        campaign.SeedSolIndustrializationLunaBootstrap();

        var lunaFacilities = campaign.GetBodyFacilities(sol.Id, "moon-moon");
        var hub = lunaFacilities.Single(f => f.ProjectedFacility.Name == "Lunar Base Alpha").ProjectedFacility;
        var mine = lunaFacilities.Single(f => f.ProjectedFacility.Name == "Tranquillitatis Mine").ProjectedFacility;

        // Let Tranquillitatis Mine build up initial ilmenite stock over 8 hours.
        campaign.AdvanceTo(campaign.AtTicks + 8L * TimeSpan.TicksPerHour);

        // 1. Automated Demand-Driven Resupply Policy (NO manual AssignHaulOrder calls!).
        var policy = campaign.ConfigureResupplyPolicy(
            "civ-sol", sol, "moon-moon",
            sourceFacilityId: mine.FacilityId,
            destinationFacilityId: hub.FacilityId,
            commodityId: EconomyMaterials.TitaniumIlmenite,
            minStockKg: 5_000,
            targetStockKg: 14_000,
            domain: TransportDomain.LandSurface);
        Assert.True(policy.Enabled);

        campaign.AdvanceTo(campaign.AtTicks + 12L * TimeSpan.TicksPerHour);
        var hubAfterResupply = campaign.TryGetFacilityState(hub.FacilityId)!.ProjectedFacility;
        Assert.True(hubAfterResupply.Inventory.StoredKg(EconomyMaterials.TitaniumIlmenite) >= 5_000,
            $"Resupply policy should automatically dispatch Rover-1 and deliver ilmenite (got {hubAfterResupply.Inventory.StoredKg(EconomyMaterials.TitaniumIlmenite):F1} kg).");
        campaign.RemoveResupplyPolicy(policy.PolicyId);

        // 2. Opt-in Analytical ScheduledCorridorService: verify conserved batch transfers & pause/resume.
        var mineNow = campaign.TryGetFacilityState(mine.FacilityId)!.ProjectedFacility;
        var hubNow = campaign.TryGetFacilityState(hub.FacilityId)!.ProjectedFacility;
        // Disable extractor briefly so we can verify exact zero-drift conservation across corridor transfers!
        campaign.ConfigureExtractor("civ-sol", isOmniscient: false, sol, "moon-moon", mine.FacilityId,
            new ExtractorConfiguration(ExtractionMode.SolidExcavation, EconomyMaterials.TitaniumIlmenite, "moon-moon-dep-001", 1_500, 25_000, Enabled: false));
        var totalOreBefore = mineNow.Inventory.StoredKg(EconomyMaterials.TitaniumIlmenite)
            + hubNow.Inventory.StoredKg(EconomyMaterials.TitaniumIlmenite);

        // Cancel any lingering active rover order so only the corridor service moves ore.
        foreach (var o in campaign.GetBodyTransportOrders(sol.Id, "moon-moon"))
            if (o.State is not (TransportOrderState.Delivered or TransportOrderState.Cancelled))
                campaign.CancelTransportOrder(o.OrderId);
        var roverOnboard = campaign.GetPlanetaryEntities(sol.Id, "moon-moon")
            .Where(e => e.Kind == PlanetaryEntityKind.CargoRover)
            .Sum(e => e.CargoHold?.StoredKg(EconomyMaterials.TitaniumIlmenite) ?? 0.0);

        var corridor = campaign.CreateScheduledCorridorService(
            "civ-sol", sol, "moon-moon", TransportDomain.LandSurface,
            mine.FacilityId, hub.FacilityId, EconomyMaterials.TitaniumIlmenite, vehicleCount: 4);

        campaign.AdvanceTo(campaign.AtTicks + 6L * TimeSpan.TicksPerHour);
        var corridorAfter = campaign.GetBodyCorridorServices(sol.Id, "moon-moon").Single(c => c.ServiceId == corridor.ServiceId);
        Assert.True(corridorAfter.TripsCompleted >= 1);

        var mineAfter = campaign.TryGetFacilityState(mine.FacilityId)!.ProjectedFacility;
        var hubAfter = campaign.TryGetFacilityState(hub.FacilityId)!.ProjectedFacility;
        var totalOreAfter = mineAfter.Inventory.StoredKg(EconomyMaterials.TitaniumIlmenite)
            + hubAfter.Inventory.StoredKg(EconomyMaterials.TitaniumIlmenite);
        Assert.Equal(totalOreBefore + roverOnboard, totalOreAfter + roverOnboard, 2);

        // Pause corridor and verify zero further transfers.
        campaign.SetCorridorServiceActive(corridor.ServiceId, active: false);
        var deliveredAtPause = corridorAfter.TotalDeliveredKg;
        campaign.AdvanceTo(campaign.AtTicks + 6L * TimeSpan.TicksPerHour);
        Assert.Equal(deliveredAtPause,
            campaign.GetBodyCorridorServices(sol.Id, "moon-moon").Single(c => c.ServiceId == corridor.ServiceId).TotalDeliveredKg, 2);
    }

    private static (GeodeticPosition CoastA, GeodeticPosition CoastB, GeodeticPosition SeaLoc) FindCoastalPairAndSea(
        SeededCampaign campaign, SystemId sysId, string bodyId, PlanetaryGeography.PlanetaryWorld world)
    {
        // Scan Titan latitudes/longitudes deterministically to locate an ocean tile adjacent to solid coastline.
        for (double lat = 82.0; lat >= -70.0; lat -= 2.0)
        {
            for (double lon = -170.0; lon <= 170.0; lon += 4.0)
            {
                var seaCand = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(lat), double.DegreesToRadians(lon), 0));
                if (!campaign.ValidatePlanetaryPlacement(sysId, bodyId, world, PlanetaryEntityKind.CargoShip, seaCand, 0).IsValid)
                    continue;

                var landPoints = new List<GeodeticPosition>();
                for (double dLat = -0.45; dLat <= 0.45; dLat += 0.15)
                {
                    for (double dLon = -0.60; dLon <= 0.60; dLon += 0.20)
                    {
                        var lCand = PlanetaryCoordinates.Normalize(new(
                            double.DegreesToRadians(Math.Clamp(lat + dLat, -88.0, 88.0)),
                            double.DegreesToRadians(lon + dLon), 0));
                        if (!campaign.ValidatePlanetaryPlacement(sysId, bodyId, world, PlanetaryEntityKind.SurfaceFacility, lCand, 0).IsValid)
                            continue;
                        if (landPoints.All(p => PlanetaryGeodesics.GreatCircleDistanceKm(p, lCand, world.Body.RadiusKm) >= 8.0))
                            landPoints.Add(lCand);
                        if (landPoints.Count >= 2)
                            return (landPoints[0], landPoints[1], seaCand);
                    }
                }
            }
        }
        throw new InvalidOperationException($"Unable to find coastal sea pair on '{bodyId}'.");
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
        throw new InvalidOperationException($"Unable to find valid land placement on '{bodyId}'.");
    }

    private static GeodeticPosition OffsetLand(SeededCampaign campaign, SystemId sysId, string bodyId,
        PlanetaryGeography.PlanetaryWorld world, GeodeticPosition baseLoc)
    {
        var baseLat = double.RadiansToDegrees(baseLoc.LatitudeRadians);
        var baseLon = double.RadiansToDegrees(baseLoc.LongitudeRadians);
        for (var i = 1; i <= 32; i++)
        {
            var angle = i * (2.0 * Math.PI / 16.0);
            var step = i <= 16 ? 0.08 : 0.16;
            var cand = PlanetaryCoordinates.Normalize(new(
                double.DegreesToRadians(Math.Clamp(baseLat + Math.Sin(angle) * step, -88.0, 88.0)),
                double.DegreesToRadians(baseLon + Math.Cos(angle) * step), 0));
            if (campaign.ValidatePlanetaryPlacement(sysId, bodyId, world, PlanetaryEntityKind.SurfaceFacility, cand, 0).IsValid)
                return cand;
        }
        return baseLoc;
    }
}
