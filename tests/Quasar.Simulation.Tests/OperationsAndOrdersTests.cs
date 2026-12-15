using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Quasar.Server;
using Quasar.Simulation;
using Xunit;

namespace Quasar.Simulation.Tests;

[Collection("EconomyV1")]
public sealed class OperationsAndOrdersTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    [Fact]
    public async Task OperationsWorkspaceBootstrapInboxFidelityInterruptAndDryRunWorkEndToEnd()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quasar-ops-e2e-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            await using var app = QuasarHost.Build([
                "--urls=http://127.0.0.1:0",
                $"--Persistence:DataRoot={tempDir}",
                "--Quasar:Universe:AllowDeveloperOmniscient=true",
            ]);
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            client.DefaultRequestHeaders.Add("Origin", address);

            // 1. Create Sol Industrialization campaign with Luna facilities & rover.
            var createRes = await client.PostAsJsonAsync("/api/universe/campaigns/new", new
            {
                displayName = "Operations Test Campaign",
                presetId = "sol-industrialization",
                seedHex = "a1010000000000000000000000000001",
                activateSol = true,
            });
            Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
            var created = await createRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            var instanceId = created.GetProperty("instanceId").GetString()!;
            var revision = created.GetProperty("revision").GetInt64();
            var campaignId = created.GetProperty("campaign").GetProperty("id").GetString()!;

            // 2. Deploy sample Luna Operation via one-click endpoint.
            var bootRes = await client.PostAsJsonAsync("/api/universe/operations/bootstrap-demo", new
            {
                instanceId,
                revision,
                mode = "civilization",
                observerId = "civ-sol",
            });
            Assert.Equal(HttpStatusCode.OK, bootRes.StatusCode);
            var bootBody = await bootRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            revision = bootBody.GetProperty("revision").GetInt64();
            var ws = bootBody.GetProperty("workspace");

            Assert.True(ws.GetProperty("operations").GetArrayLength() >= 1);
            Assert.True(ws.GetProperty("missions").GetArrayLength() >= 3);
            Assert.True(ws.GetProperty("orderQueues").GetArrayLength() >= 1);
            Assert.True(ws.GetProperty("pendingInboxCount").GetInt32() >= 1);
            Assert.True(ws.GetProperty("templates").GetArrayLength() >= 6);
            Assert.True(ws.GetProperty("registerEntries").GetArrayLength() >= 5);

            // 3. Approve a pending Command Inbox proposal (Corridor Escalation or Request Claim).
            var pendingProp = ws.GetProperty("commandInbox").EnumerateArray()
                .First(p => p.GetProperty("state").GetString() == "Pending");
            var propId = pendingProp.GetProperty("proposalId").GetString()!;

            var decideRes = await client.PostAsJsonAsync("/api/universe/operations/inbox/decide", new
            {
                instanceId,
                revision,
                mode = "civilization",
                observerId = "civ-sol",
                proposalId = propId,
                approve = true,
                note = "Approved in automated verification",
            });
            Assert.Equal(HttpStatusCode.OK, decideRes.StatusCode);
            var decideBody = await decideRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            revision = decideBody.GetProperty("revision").GetInt64();
            ws = decideBody.GetProperty("workspace");

            var decidedProp = ws.GetProperty("commandInbox").EnumerateArray()
                .Single(p => p.GetProperty("proposalId").GetString() == propId);
            Assert.Equal("Approved", decidedProp.GetProperty("state").GetString());

            // 4. Test Aurora Shadow-State Queue Preview overload warning!
            var queue = ws.GetProperty("orderQueues")[0];
            var queueId = queue.GetProperty("queueId").GetString()!;
            var assetId = queue.GetProperty("assetId").GetString()!;
            var previewRes = await client.PostAsJsonAsync("/api/universe/operations/queue/preview", new
            {
                mode = "civilization",
                observerId = "civ-sol",
                systemId = "authored/sol",
                bodyId = "moon-moon",
                assetId,
                steps = new object[]
                {
                    new { action = "LoadCargo", label = "Overload Test", commodityId = "water-ice", quantityKg = 99_000.0 },
                },
            });
            Assert.Equal(HttpStatusCode.OK, previewRes.StatusCode);
            var previewBody = await previewRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            var firstProj = previewBody.GetProperty("projections")[0];
            Assert.False(firstProj.GetProperty("feasible").GetBoolean());

            // 5. Test Lossless 3-Slot Interrupt Stack: Divert -> Verify Preserved -> Resume!
            var divertRes = await client.PostAsJsonAsync("/api/universe/operations/queue", new
            {
                instanceId,
                revision,
                mode = "civilization",
                observerId = "civ-sol",
                action = "divert",
                queueId,
                diversionReason = "Scheduled solar storm shelter",
                interruptSlot = "EmergencyOverride",
                diversionAction = "HoldStandby",
                waitDurationSeconds = 1800,
            });
            Assert.Equal(HttpStatusCode.OK, divertRes.StatusCode);
            var divertBody = await divertRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
            revision = divertBody.GetProperty("revision").GetInt64();
            var divertedQueue = divertBody.GetProperty("workspace").GetProperty("orderQueues").EnumerateArray()
                .Single(q => q.GetProperty("queueId").GetString() == queueId);
            Assert.Equal("EmergencyOverride", divertedQueue.GetProperty("activeInterrupt").GetProperty("slot").GetString());

            // Advance 1 hour on the campaign clock -> diversion completes automatically and resumes base step!
            var advRes = await client.PostAsJsonAsync("/api/universe/clock/advance", new
            {
                instanceId,
                revision,
                deltaSeconds = 3600,
            });
            Assert.Equal(HttpStatusCode.OK, advRes.StatusCode);
            revision = (await advRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("status").GetProperty("revision").GetInt64();

            var afterWs = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/operations/workspace?mode=civilization&observerId=civ-sol", JsonOptions);
            var resumedQueue = afterWs.GetProperty("orderQueues").EnumerateArray()
                .Single(q => q.GetProperty("queueId").GetString() == queueId);
            Assert.False(resumedQueue.TryGetProperty("activeInterrupt", out var intr) && intr.ValueKind != JsonValueKind.Null);

            // 6. Test Dry-Run Asset Conflict Detection by assigning two overlapping missions to the same rover!
            var conflictMsnRes = await client.PostAsJsonAsync("/api/universe/operations/mission", new
            {
                instanceId,
                revision,
                mode = "civilization",
                observerId = "civ-sol",
                action = "create",
                name = "Competing Emergency Supply",
                kind = "LogisticsSupply",
                systemId = "authored/sol",
                bodyId = "moon-moon",
                commodityId = "water-ice",
                assignedAssetIds = new[] { assetId },
            });
            Assert.Equal(HttpStatusCode.OK, conflictMsnRes.StatusCode);
            var conflictWs = (await conflictMsnRes.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("workspace");
            Assert.True(conflictWs.GetProperty("globalForecast").GetProperty("conflictCount").GetInt32() >= 1);

            // 7. Save checkpoint and verify Operations state survives full save/load persistence!
            revision = (await client.GetFromJsonAsync<JsonElement>("/api/universe/status", JsonOptions)).GetProperty("revision").GetInt64();
            var saveRes = await client.PostAsJsonAsync("/api/universe/campaigns/save", new
            {
                instanceId,
                revision,
                label = "Operations Persistence Checkpoint",
            });
            var saveText = await saveRes.Content.ReadAsStringAsync();
            Assert.True(saveRes.StatusCode == HttpStatusCode.Created, $"Save failed ({saveRes.StatusCode}): {saveText}");
            revision = (await client.GetFromJsonAsync<JsonElement>("/api/universe/status", JsonOptions)).GetProperty("revision").GetInt64();

            var loadRes = await client.PostAsJsonAsync("/api/universe/campaigns/load", new
            {
                instanceId,
                revision,
                campaignId,
            });
            Assert.Equal(HttpStatusCode.OK, loadRes.StatusCode);

            var reloadedWs = await client.GetFromJsonAsync<JsonElement>(
                "/api/universe/operations/workspace?mode=civilization&observerId=civ-sol", JsonOptions);
            Assert.True(reloadedWs.GetProperty("operations").GetArrayLength() >= 1);
            Assert.True(reloadedWs.GetProperty("missions").GetArrayLength() >= 4);
            Assert.True(reloadedWs.GetProperty("orderQueues").GetArrayLength() >= 1);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ReusableTemplatesInstantiateAndSaveCleanly()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("c0fe0000000000000000000000000001"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);

        var deployed = campaign.InstantiateTemplate(
            ownerId: "civ-sol",
            templateId: "tpl-resource-survey-sweep",
            customName: "Europa Deep Survey",
            systemId: "authored/sol",
            bodyId: "moon-europa",
            operationId: null,
            originFacilityId: null,
            destinationFacilityId: null,
            orbitalDestinationFacilityId: null,
            commodityId: null,
            recipeId: null);

        Assert.Equal("Europa Deep Survey", deployed.Name);
        Assert.Equal(OperationMissionKind.ResourceSurvey, deployed.Kind);

        var saved = campaign.SaveMissionAsTemplate(deployed.MissionId, "Outer Moon Survey SOP", "Exploration");
        Assert.False(saved.IsBuiltIn);
        Assert.Equal("Outer Moon Survey SOP", saved.Name);

        var snap = campaign.GetOperationsWorkspace("civ-sol", isOmniscient: false);
        Assert.Contains(snap.Templates, t => t.TemplateId == saved.TemplateId);
    }

    [Fact]
    public void EntityCapabilitiesAndContextualExecutorsMatchRealPhysicsAndModules()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("c0fe0000000000000000000000000002"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        campaign.SeedSolIndustrializationLunaBootstrap();

        var sol = GalacticSectorRegistry.AuthoredSol;
        var lunaFacs = campaign.GetBodyFacilities(sol.Id, "moon-moon");
        var hub = lunaFacs.Single(f => f.ProjectedFacility.Name == "Lunar Base Alpha").ProjectedFacility;
        var mine = lunaFacs.Single(f => f.ProjectedFacility.Name == "Tranquillitatis Mine").ProjectedFacility;
        var rover = campaign.GetPlanetaryEntities(sol.Id, "moon-moon")
            .First(e => e.Kind == PlanetaryEntityKind.CargoRover);

        // 1. Spacecraft capabilities: Pathfinder can plot orbital courses & surveys, cannot haul/load without cargo hold.
        var initialWs = campaign.GetOperationsWorkspace("civ-sol", isOmniscient: false);
        var shipAsset = initialWs.Catalog.Assets.First(a => a.Kind == "Spacecraft");
        var shipCaps = campaign.GetEntityCapabilityProfile("civ-sol", false, shipAsset.AssetId);
        Assert.Contains(shipCaps.ContextualActions, a => a.Action == OrderStepActionKind.OrbitalCourseTransit && a.Available);
        Assert.Contains(shipCaps.ContextualActions, a => a.Action == OrderStepActionKind.SurveyBody && a.Available);
        Assert.Contains(shipCaps.ContextualActions, a => a.Action == OrderStepActionKind.LoadCargo && !a.Available);

        // 2. Cargo Rover capabilities: can Move and Haul between facilities.
        var roverCaps = campaign.GetEntityCapabilityProfile("civ-sol", false, rover.Id);
        Assert.Contains(roverCaps.ContextualActions, a => a.Action == OrderStepActionKind.HaulCommodity && a.Available);
        Assert.Contains(roverCaps.ContextualActions, a => a.Action == OrderStepActionKind.MoveToCoordinates && a.Available);

        // 3. Economic Facility capabilities: production recipes match installed operational modules.
        var hubCaps = campaign.GetEntityCapabilityProfile("civ-sol", false, hub.FacilityId);
        var prodAct = hubCaps.ContextualActions.Single(a => a.Action == OrderStepActionKind.RunProductionBatch);
        Assert.True(prodAct.Available);
        Assert.NotEmpty(prodAct.AllowedRecipeIds);

        // 4. Real MoveToCoordinates execution routes the actual planetary entity onto terrain!
        var queue = campaign.CreateOrderQueue(
            ownerId: "civ-sol",
            assetId: rover.Id,
            systemId: sol.Id.Value,
            bodyId: "moon-moon",
            parentMissionId: null,
            organizationName: "Surface Ops",
            repeatQueue: false,
            notificationPolicy: OperationNotificationPolicy.Notify,
            steps:
            [
                new QueuedOrderStep(
                    StepId: "",
                    Action: OrderStepActionKind.MoveToCoordinates,
                    Label: "Drive to Mine",
                    SystemId: sol.Id.Value,
                    BodyId: "moon-moon",
                    DestinationFacilityId: mine.FacilityId),
            ]);
        Assert.StartsWith("move:", queue.Steps[0].BoundDomainRef);

        // 5. Unified Register includes live spacecraft!
        var ws = campaign.GetOperationsWorkspace("civ-sol", isOmniscient: false);
        Assert.Contains(ws.RegisterEntries, r => r.EntityId == shipAsset.AssetId);
    }

    [Fact]
    public void FutureShadowStateUnlocksDockedSpacecraftActionsAndMultiLegReorderWorks()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("c0fe0000000000000000000000000003"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        campaign.SeedSolIndustrializationLunaBootstrap();

        var sol = GalacticSectorRegistry.AuthoredSol;
        var ws = campaign.GetOperationsWorkspace("civ-sol", isOmniscient: false);
        var freighter = ws.Catalog.Assets.First(a => a.Kind == "Spacecraft" && a.IsCargoCarrier);
        var staryard = ws.Catalog.Facilities.First(f => string.Equals(f.EnvironmentKind, "Orbital", StringComparison.OrdinalIgnoreCase));

        // Initially undocked: Refuel, LoadCargo, and Undock are locked.
        var initialProfile = campaign.GetEntityCapabilityProfile("civ-sol", false, freighter.AssetId);
        Assert.Contains(initialProfile.ContextualActions, a => a.Action == OrderStepActionKind.DockAtFacility && a.Available);
        Assert.Contains(initialProfile.ContextualActions, a => a.Action == OrderStepActionKind.RefuelAndService && !a.Available);
        Assert.Contains(initialProfile.ContextualActions, a => a.Action == OrderStepActionKind.LoadCargo && !a.Available);

        // Pass Aurora Future Shadow-State draft: Step 1 Fly -> Staryard, Step 2 Dock at Staryard.
        var draft = new List<QueuedOrderStep>
        {
            new("", OrderStepActionKind.OrbitalCourseTransit, "Fly to Staryard", sol.Id.Value, BodyId: staryard.BodyId, RoutePreference: CourseRoutePreference.Fastest),
            new("", OrderStepActionKind.DockAtFacility, "Dock at Staryard", sol.Id.Value, DestinationFacilityId: staryard.FacilityId),
        };
        var shadowProfile = campaign.GetEntityCapabilityProfile("civ-sol", false, freighter.AssetId, draftSteps: draft);
        Assert.Equal(staryard.FacilityId, shadowProfile.ProjectedDockedFacilityId);
        Assert.Equal(2, shadowProfile.StepProjections.Length);
        Assert.Contains(shadowProfile.ContextualActions, a => a.Action == OrderStepActionKind.RefuelAndService && a.Available && a.UnlockedByShadowState);
        Assert.Contains(shadowProfile.ContextualActions, a => a.Action == OrderStepActionKind.LoadCargo && a.Available && a.UnlockedByShadowState);
        Assert.Contains(shadowProfile.ContextualActions, a => a.Action == OrderStepActionKind.UndockFromFacility && a.Available && a.UnlockedByShadowState);

        // Commit a 3-step sequence and verify ReorderQueueStep swaps pending steps cleanly.
        var queue = campaign.CreateOrderQueue(
            ownerId: "civ-sol",
            assetId: freighter.AssetId,
            systemId: sol.Id.Value,
            bodyId: null,
            parentMissionId: null,
            organizationName: "Orbital Fleet",
            repeatQueue: false,
            notificationPolicy: OperationNotificationPolicy.Notify,
            steps:
            [
                new("", OrderStepActionKind.WaitDuration, "Standby 1", sol.Id.Value, WaitDurationSeconds: 1_800),
                new("", OrderStepActionKind.WaitDuration, "Standby 2", sol.Id.Value, WaitDurationSeconds: 1_800),
                new("", OrderStepActionKind.WaitDuration, "Standby 3", sol.Id.Value, WaitDurationSeconds: 1_800),
            ]);
        var step2Id = queue.Steps[1].StepId;
        var reordered = campaign.ReorderQueueStep(queue.QueueId, step2Id, +1);
        Assert.Equal(step2Id, reordered.Steps[2].StepId);
    }

    [Fact]
    public void SystemSurveySweepAndFastestRouteAndV2CheckpointRoundTripWork()
    {
        var manifest = UniversePresets.CreateManifest(new UniverseSeed("c0fe0000000000000000000000000004"), UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var sol = GalacticSectorRegistry.AuthoredSol;

        // 1. Standing SystemSurveySweep mission auto-dispatches the high-Δv explorer to unsurveyed Europa from Jupiter orbit
        // (verified CI-fast departure pair matching PatchedCourseTests).
        var explorer = campaign.SpawnVessel(sol, "torch", anchorBodyId: "planet-jupiter", customName: "Pathfinder", observerIdToMarkVisited: "civ-sol");
        var sweep = campaign.InstantiateTemplate(
            ownerId: "civ-sol",
            templateId: "tpl-system-survey-sweep",
            customName: "Jovian Deep Survey Sweep",
            systemId: sol.Id.Value,
            bodyId: "moon-europa",
            operationId: null,
            originFacilityId: null,
            destinationFacilityId: null,
            orbitalDestinationFacilityId: null,
            commodityId: null,
            recipeId: null);
        Assert.Equal(OperationMissionKind.SystemSurveySweep, sweep.Kind);

        var afterSweep = campaign.GetOperationsWorkspace("civ-sol", isOmniscient: false);
        var sweepQueue = afterSweep.OrderQueues.FirstOrDefault(q => q.ParentMissionId == sweep.MissionId);
        Assert.NotNull(sweepQueue);
        Assert.Equal(explorer.ShipId, sweepQueue.AssetId);
        Assert.Equal(2, sweepQueue.Steps.Length);
        Assert.Equal("moon-europa", sweepQueue.Steps[0].BodyId);
        Assert.Equal(OrderStepActionKind.OrbitalCourseTransit, sweepQueue.Steps[0].Action);
        Assert.Equal(OrderStepActionKind.SurveyBody, sweepQueue.Steps[1].Action);
        Assert.True(
            sweepQueue.Steps[0].BoundDomainRef?.StartsWith("course:", StringComparison.Ordinal) == true,
            $"Expected course ref; got ref='{sweepQueue.Steps[0].BoundDomainRef}' status='{sweepQueue.Steps[0].StatusMessage}' ship='{sweepQueue.AssetId}' body='{sweepQueue.Steps[0].BodyId}'");

        // 2. Seed Luna facilities and verify catalog, research action, and PropellantLowPercent rule.
        campaign.SeedSolIndustrializationLunaBootstrap();
        var ws = campaign.GetOperationsWorkspace("civ-sol", isOmniscient: false);
        Assert.NotEmpty(ws.Catalog.Bodies);
        Assert.NotEmpty(ws.Catalog.Technologies);
        Assert.Contains(ws.Templates, t => t.TemplateId == "tpl-system-survey-sweep");
        Assert.Contains(ws.Templates, t => t.TemplateId == "tpl-orbital-freight-line");

        var alpha = ws.Catalog.Facilities.First(f => f.Name == "Lunar Base Alpha");
        var alphaCaps = campaign.GetEntityCapabilityProfile("civ-sol", false, alpha.FacilityId);
        var researchAct = alphaCaps.ContextualActions.Single(a => a.Action == OrderStepActionKind.StartResearchProject);
        Assert.True(researchAct.Available);
        Assert.NotEmpty(researchAct.AllowedTechIds);

        var facQueue = campaign.CreateOrderQueue(
            ownerId: "civ-sol",
            assetId: alpha.FacilityId,
            systemId: sol.Id.Value,
            bodyId: "moon-moon",
            parentMissionId: null,
            organizationName: "Lunar R&D",
            repeatQueue: false,
            notificationPolicy: OperationNotificationPolicy.Notify,
            steps:
            [
                new("", OrderStepActionKind.StartResearchProject, "Research Tech", sol.Id.Value, BodyId: "moon-moon", DestinationFacilityId: alpha.FacilityId, TechId: researchAct.AllowedTechIds[0]),
            ],
            rules:
            [
                new("", "Low Propellant Guard", ConditionalRuleMetric.PropellantLowPercent, 25, 80, 3_600, OrderStepActionKind.RefuelAndService),
            ]);
        Assert.StartsWith("research:", facQueue.Steps[0].BoundDomainRef);

        // 3. Strict Checkpoint JSON round-trip preserves all V2 fields with zero unmapped/missing parameter errors!
        var checkpoint = campaign.ExportCheckpoint();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(checkpoint, SimulationStateJson.Options);
        var restoredCheckpoint = SeededCampaign.ParseCheckpoint(bytes);
        var restored = SeededCampaign.RestoreCheckpoint(restoredCheckpoint);
        var restoredWs = restored.GetOperationsWorkspace("civ-sol", isOmniscient: false);
        Assert.Contains(restoredWs.Missions, m => m.MissionId == sweep.MissionId && m.Kind == OperationMissionKind.SystemSurveySweep);
        Assert.Contains(restoredWs.OrderQueues, q => q.QueueId == facQueue.QueueId && q.ConditionalRules.Any(r => r.Metric == ConditionalRuleMetric.PropellantLowPercent));

        // 4. High-water-mark sequence restore: creating new queues after reload never overwrites existing persisted queues.
        var priorIds = restoredWs.OrderQueues.Select(q => q.QueueId).ToHashSet(StringComparer.Ordinal);
        var postRestoreQueue = restored.CreateOrderQueue(
            ownerId: "civ-sol",
            assetId: alpha.FacilityId,
            systemId: sol.Id.Value,
            bodyId: "moon-moon",
            parentMissionId: null,
            organizationName: "Lunar R&D",
            repeatQueue: false,
            notificationPolicy: OperationNotificationPolicy.Notify,
            steps: [new("", OrderStepActionKind.WaitDuration, "Standby", sol.Id.Value, WaitDurationSeconds: 600)]);
        Assert.DoesNotContain(postRestoreQueue.QueueId, priorIds);
        var afterCreateWs = restored.GetOperationsWorkspace("civ-sol", isOmniscient: false);
        Assert.Equal(priorIds.Count + 1, afterCreateWs.OrderQueues.Length);

        // 5. Planetary LoadCargo enforces proximity and keeps failed actions Blocked (retryable) instead of silently completing.
        var rover = restored.GetPlanetaryEntities(sol.Id, "moon-moon").First(e => e.Kind == PlanetaryEntityKind.CargoRover);
        var distantLoadQueue = restored.CreateOrderQueue(
            ownerId: "civ-sol",
            assetId: rover.Id,
            systemId: sol.Id.Value,
            bodyId: "moon-moon",
            parentMissionId: null,
            organizationName: "Surface Ops",
            repeatQueue: false,
            notificationPolicy: OperationNotificationPolicy.Notify,
            steps:
            [
                new("", OrderStepActionKind.LoadCargo, "Load at Distant Base", sol.Id.Value,
                    BodyId: "moon-moon", OriginFacilityId: alpha.FacilityId, CommodityId: "titanium-ilmenite", QuantityKg: 1000),
            ]);
        Assert.Equal(OrderStepState.Blocked, distantLoadQueue.Steps[0].State);
        Assert.StartsWith("retry:", distantLoadQueue.Steps[0].BoundDomainRef);

        // Advancing past the 1-hour retry window re-attempts and remains Blocked (never falsely completes!).
        restored.AdvanceTo(checked(restored.AtTicks + 2 * TimeSpan.TicksPerHour));
        var afterAdvanceQ = restored.GetOperationsWorkspace("civ-sol", isOmniscient: false)
            .OrderQueues.Single(q => q.QueueId == distantLoadQueue.QueueId);
        Assert.Equal(OperationLifecycleState.Active, afterAdvanceQ.State);
        Assert.Equal(OrderStepState.Blocked, afterAdvanceQ.Steps[0].State);
    }
}
