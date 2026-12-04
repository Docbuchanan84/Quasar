using System.Text.Json.Nodes;

namespace Quasar.Simulation.Tests;

public sealed class MultiSystemCampaignTests
{
    private const double PrimaryMu = 398600.435;
    private static readonly CelestialState Initial = new(new(7000, 0, 0), new(0, Math.Sqrt(PrimaryMu / 7000), 0));

    [Fact]
    public void EarlierArrivalPausesCampaignAndUnrelatedContextRetainsItsAnchor()
    {
        var campaign = Create(CampaignInterruption.PauseOnArrival);
        var first = campaign.AdvanceTo(Ticks(6000));
        Assert.True(first.Interrupted);
        Assert.Equal(Ticks(2500), first.AtTicks);
        Assert.Equal("authored/alpha", Assert.Single(first.Events).Id.SystemId);
        Assert.Equal(1, first.ContextCommits);
        Assert.Equal(Ticks(2500), campaign.MaterializedTick(SystemId.Authored("alpha")));
        Assert.Equal(0, campaign.MaterializedTick(SystemId.Authored("beta")));
        Assert.Equal(0, campaign.MaterializedTick(SystemId.Authored("quiet")));
        Assert.Equal(2, first.ContextProbes);
        Assert.NotEqual(Initial, campaign.SpacecraftState(SystemId.Authored("beta"), "ship"));

        var second = campaign.AdvanceTo(Ticks(6000));
        Assert.True(second.Interrupted);
        Assert.Equal(Ticks(4500), second.AtTicks);
        Assert.Equal("authored/beta", Assert.Single(second.Events).Id.SystemId);
        Assert.Equal(1, second.ContextProbes);
        Assert.Equal(1, second.ContextCommits);
        Assert.Equal(Ticks(2500), campaign.MaterializedTick(SystemId.Authored("alpha")));
        Assert.Equal(2, campaign.EventsAfter(0, 100).Length);
    }

    [Fact]
    public void SimultaneousArrivalsAreCommittedBeforePolicyInterrupts()
    {
        var campaign = Create(CampaignInterruption.PauseOnArrival, simultaneous: true);
        var first = campaign.AdvanceTo(Ticks(6000));
        Assert.True(first.Interrupted);
        Assert.Equal(Ticks(2500), first.AtTicks);
        Assert.Equal(new[] { "authored/alpha", "authored/beta" }, first.Events.Select(e => e.Id.SystemId));
        Assert.Equal(new long[] { 1, 2 }, first.Events.Select(e => e.Sequence));
        Assert.Equal(campaign.AtTicks, campaign.MaterializedTick(SystemId.Authored("alpha")));
        Assert.Equal(campaign.AtTicks, campaign.MaterializedTick(SystemId.Authored("beta")));
        Assert.Equal("authored/beta", Assert.Single(campaign.EventsAfter(1, 1)).Id.SystemId);
    }

    [Fact]
    public void ScopeReadsIntervalPartitionAndDetachedRestartLeaveIdenticalState()
    {
        var headless = Create(CampaignInterruption.Continue);
        var inspected = Create(CampaignInterruption.Continue);
        var direct = headless.AdvanceTo(Ticks(6000));

        var early = inspected.AdvanceTo(Ticks(2750));
        for (var i = 0; i < 10; i++)
        {
            _ = inspected.SpacecraftState(SystemId.Authored("beta"), "ship");
            _ = inspected.BodyState(new(SystemId.Authored("quiet"), "target"));
            _ = inspected.BodyState(new(SystemId.Authored("alpha"), "target"));
        }
        var saved = inspected.Save();
        var restored = MultiSystemCampaign.Restore(saved);
        Assert.Equal(saved, restored.Save());
        Assert.Equal(new Position3(4, 2, -1), restored.SystemFrame(SystemId.Authored("beta"))!.OriginAtEpoch.AnchorParsecs);
        Assert.Equal(Ticks(2750), restored.AtTicks);
        Assert.Equal(0, restored.MaterializedTick(SystemId.Authored("beta")));

        var late = restored.AdvanceTo(Ticks(6000));
        Assert.False(late.Interrupted);
        Assert.Equal(direct.Events.ToArray(), early.Events.Concat(late.Events).ToArray());
        Assert.Equal(headless.Save(), restored.Save());
        Assert.Equal(headless.SpacecraftState(SystemId.Authored("beta"), "ship"), restored.SpacecraftState(SystemId.Authored("beta"), "ship"));
    }

    [Fact]
    public void SameTickResolverUsesCausalityThenStableIdentityAndRejectsConflicts()
    {
        var lateKeyCause = new CampaignEventId("z", "ship", 0);
        var dependent = new CampaignEventId("a", "ship", 1);
        var independent = new CampaignEventId("b", "ship", 0);
        var root = new PendingCampaignEvent(lateKeyCause, null, "arrival");
        var child = new PendingCampaignEvent(dependent, lateKeyCause, "primary-change");
        var unrelated = new PendingCampaignEvent(independent, null, "arrival");
        Assert.Equal(new[] { unrelated, root, child }, CampaignEventChain.Resolve([child, root, unrelated, root]));
        Assert.Throws<InvalidOperationException>(() => CampaignEventChain.Resolve([child]));
        Assert.Throws<InvalidOperationException>(() => CampaignEventChain.Resolve([root, root with { Kind = "other" }]));
        Assert.Throws<InvalidOperationException>(() => CampaignEventChain.Resolve([child, root with { Cause = dependent }]));
    }

    [Fact]
    public void NestedAutomaticHandoffsResolveBeforeCampaignPublishesTheTick()
    {
        var catalogue = new CelestialPositionService([
            new("primary", "Primary", CelestialBodyKind.Planet, PrimaryMu),
            new("outer", "Outer", CelestialBodyKind.Moon, 5000, "primary", new(30000, 0)),
            new("inner", "Inner", CelestialBodyKind.Moon, 5, "outer", new(400, 0))
        ]);
        var inner = catalogue.GetState("inner", 0);
        var movement = new MovementExecution(catalogue);
        movement.AddSpacecraft("ship", new(inner.PositionKm with { X = inner.PositionKm.X + 10 },
            inner.VelocityKmPerSecond with { Y = inner.VelocityKmPerSecond.Y + 0.6 }), "primary", automaticPrimary: true);
        var campaign = new MultiSystemCampaign([Context("planned", 2500), new(SystemId.Authored("nested").Value, movement.ExportState())]);
        var result = campaign.AdvanceTo(Ticks(3000));
        Assert.Equal(3, result.Events.Length);
        Assert.All(result.Events.Take(2), change =>
        {
            Assert.Equal("primary-change", change.Kind);
            Assert.Equal(0, change.AtTicks);
        });
        Assert.Equal(result.Events[0].Id, result.Events[1].Cause);
        Assert.Equal("authored/planned", result.Events[2].Id.SystemId);
        Assert.Equal(Ticks(2500), campaign.AtTicks);
        Assert.Equal(campaign.Save(), MultiSystemCampaign.Restore(campaign.Save()).Save());
    }

    [Fact]
    public void DetachedRestoreRejectsPartialTickAndInvalidVersion()
    {
        var campaign = Create(CampaignInterruption.Continue);
        var json = JsonNode.Parse(campaign.Save())!.AsObject();
        json["formatVersion"] = 2;
        Assert.Throws<InvalidDataException>(() => MultiSystemCampaign.Restore(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString())));
        json["formatVersion"] = 1;
        json["atTicks"] = Ticks(2500).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Throws<InvalidDataException>(() => MultiSystemCampaign.Restore(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString())));
        Assert.Equal(0, campaign.AtTicks);
        Assert.Empty(campaign.EventsAfter(0, 100));
    }

    [Fact]
    public void LongAutomaticCoastCanBeReadWithoutMaterializingItsContext()
    {
        var catalogue = new CelestialPositionService([new("primary", "Primary", CelestialBodyKind.Planet, PrimaryMu)]);
        var movement = new MovementExecution(catalogue);
        movement.AddSpacecraft("ship", Initial, "primary", automaticPrimary: true);
        var campaign = new MultiSystemCampaign([new(SystemId.Authored("coast").Value, movement.ExportState())]);
        var result = campaign.AdvanceTo(TimeSpan.FromDays(60).Ticks);
        Assert.Equal(0, result.ContextCommits);
        Assert.Equal(0, campaign.MaterializedTick(SystemId.Authored("coast")));
        Assert.NotEqual(Initial, campaign.SpacecraftState(SystemId.Authored("coast"), "ship"));
    }

    [Fact]
    public void DetachedRestoreRejectsReorderedEventsAndUnknownSpacecraft()
    {
        var campaign = Create(CampaignInterruption.Continue, simultaneous: true);
        campaign.AdvanceTo(Ticks(6000));
        var bytes = campaign.Save();
        var json = JsonNode.Parse(bytes)!.AsObject();
        var alpha = json["events"]![0]!.DeepClone();
        var beta = json["events"]![1]!.DeepClone();
        alpha["sequence"] = "2";
        beta["sequence"] = "1";
        json["events"] = new JsonArray(beta, alpha);
        Assert.Throws<InvalidDataException>(() => MultiSystemCampaign.Restore(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString())));
        json = JsonNode.Parse(bytes)!.AsObject();
        json["events"]![0]!["id"]!["spacecraftId"] = "missing";
        Assert.Throws<InvalidDataException>(() => MultiSystemCampaign.Restore(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString())));
        Assert.Equal(bytes, campaign.Save());
    }

    [Fact]
    public void AbandonedBoundaryPreparationLeavesMovementAndFutureQueueIntact()
    {
        var state = Context("alpha", 2500).Movement;
        var movement = MovementExecution.RestoreState(state);
        var before = System.Text.Json.JsonSerializer.Serialize(state);
        var next = movement.PrepareAdvance(0, Ticks(6000));
        var abandoned = movement.StageBoundary(next);
        Assert.Equal("arrival", Assert.Single(abandoned.ApplyAdvance(next)).Kind);
        Assert.Equal(0, movement.ElapsedTicks);
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(movement.ExportState()));
        Assert.Equal("arrival", Assert.Single(movement.Advance(TimeSpan.FromSeconds(6000))).Kind);
        Assert.Equal(Ticks(2500), movement.ElapsedTicks);
    }

    [Fact]
    public void NonzeroAutomaticCrossingsMatchLocalPhysicsAcrossLookaheadAndRestart()
    {
        var sol = AuthoredSystems.CreateSol();
        var catalogue = sol.Catalogue;
        var radius = catalogue.GetEnvironment(SolarSystem.Earth).SphereOfInfluenceRadiusKm!.Value * .99;
        var midpoint = Ticks(30);
        var nearEarth = OrbitalNavigation.ToSystem(catalogue, SolarSystem.Earth, midpoint,
            new(new(0, 0, radius - .01), new(500, 0, 0)));
        var initial = new TwoBodyTrajectory(nearEarth, midpoint,
            catalogue.GetEnvironment(SolarSystem.Sun).GravitationalParameterKm3PerSecond2).StateAt(0);
        var movement = new MovementExecution(catalogue);
        movement.AddSpacecraft("flyby", initial, SolarSystem.Sun, automaticPrimary: true);
        var first = Assert.Single(MovementExecution.RestoreState(movement.ExportState()).Advance(TimeSpan.FromMinutes(1)));
        Assert.InRange(first.AtTicks, Ticks(29), Ticks(30));
        var contexts = new[] { CampaignContextState.Capture(sol, movement), Context("alpha", 2500) };
        var direct = new MultiSystemCampaign(contexts);
        var partitioned = new MultiSystemCampaign(contexts);
        Assert.Empty(partitioned.AdvanceTo(Ticks(20)).Events);
        Assert.Equal(0, partitioned.MaterializedTick(sol.Id));
        var restarted = MultiSystemCampaign.Restore(partitioned.Save());
        var expected = direct.AdvanceTo(Ticks(3000));
        var actual = restarted.AdvanceTo(Ticks(3000));
        Assert.True(actual.Interrupted);
        Assert.Equal(first.AtTicks, actual.Events[0].AtTicks);
        Assert.Equal("primary-change", actual.Events[0].Kind);
        Assert.Equal(Ticks(2500), actual.AtTicks);
        Assert.Equal(expected.Events.ToArray(), actual.Events.ToArray());
        Assert.Equal(direct.Save(), restarted.Save());
    }

    private static MultiSystemCampaign Create(CampaignInterruption interruption, bool simultaneous = false) =>
        new([Context("beta", simultaneous ? 2500 : 4500), Context("quiet", null), Context("alpha", 2500)], interruption);

    private static CampaignContextState Context(string id, int? arrival)
    {
        var catalogue = new CelestialPositionService([
            new("primary", "Primary", CelestialBodyKind.Planet, PrimaryMu),
            new("target", "Target", CelestialBodyKind.Moon, 0, "primary", new(12000, .1, .2, .3, .4, 1))
        ]);
        var movement = new MovementExecution(catalogue);
        if (arrival is { } seconds)
        {
            movement.AddSpacecraft("ship", Initial, "primary");
            var order = new TrajectoryPlanner(catalogue).Plan(new(Initial, 0,
                new("primary", Ticks(seconds), new("target"))));
            movement.Commit("ship", order);
        }
        var frame = new SystemReferenceFrame(new(new(id == "alpha" ? 0 : 4, 2, -1)), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1));
        var definition = new SystemDefinition(SystemId.Authored(id), catalogue, "primary", frame);
        return CampaignContextState.Capture(definition, movement);
    }

    private static long Ticks(int seconds) => seconds * TimeSpan.TicksPerSecond;
}
