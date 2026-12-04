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
        Assert.Equal("alpha", Assert.Single(first.Events).Id.SystemId);
        Assert.Equal(1, first.ContextCommits);
        Assert.Equal(Ticks(2500), campaign.MaterializedTick("alpha"));
        Assert.Equal(0, campaign.MaterializedTick("beta"));
        Assert.Equal(0, campaign.MaterializedTick("quiet"));
        Assert.Equal(2, first.ContextProbes);
        Assert.NotEqual(Initial, campaign.SpacecraftState("beta", "ship"));

        var second = campaign.AdvanceTo(Ticks(6000));
        Assert.True(second.Interrupted);
        Assert.Equal(Ticks(4500), second.AtTicks);
        Assert.Equal("beta", Assert.Single(second.Events).Id.SystemId);
        Assert.Equal(1, second.ContextProbes);
        Assert.Equal(1, second.ContextCommits);
        Assert.Equal(Ticks(2500), campaign.MaterializedTick("alpha"));
        Assert.Equal(2, campaign.EventsAfter(0, 100).Length);
    }

    [Fact]
    public void SimultaneousArrivalsAreCommittedBeforePolicyInterrupts()
    {
        var campaign = Create(CampaignInterruption.PauseOnArrival, simultaneous: true);
        var first = campaign.AdvanceTo(Ticks(6000));
        Assert.True(first.Interrupted);
        Assert.Equal(Ticks(2500), first.AtTicks);
        Assert.Equal(new[] { "alpha", "beta" }, first.Events.Select(e => e.Id.SystemId));
        Assert.Equal(new long[] { 1, 2 }, first.Events.Select(e => e.Sequence));
        Assert.Equal(campaign.AtTicks, campaign.MaterializedTick("alpha"));
        Assert.Equal(campaign.AtTicks, campaign.MaterializedTick("beta"));
        Assert.Equal("beta", Assert.Single(campaign.EventsAfter(1, 1)).Id.SystemId);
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
            _ = inspected.SpacecraftState("beta", "ship");
            _ = inspected.BodyState("quiet", "target");
            _ = inspected.BodyState("alpha", "target");
        }
        var saved = inspected.Save();
        var restored = MultiSystemCampaign.Restore(saved);
        Assert.Equal(saved, restored.Save());
        Assert.Equal(Ticks(2750), restored.AtTicks);
        Assert.Equal(0, restored.MaterializedTick("beta"));

        var late = restored.AdvanceTo(Ticks(6000));
        Assert.False(late.Interrupted);
        Assert.Equal(direct.Events.ToArray(), early.Events.Concat(late.Events).ToArray());
        Assert.Equal(headless.Save(), restored.Save());
        Assert.Equal(headless.SpacecraftState("beta", "ship"), restored.SpacecraftState("beta", "ship"));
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
        var campaign = new MultiSystemCampaign([new("nested", movement.ExportState())]);
        var result = campaign.AdvanceTo(Ticks(1));
        Assert.Equal(2, result.Events.Length);
        Assert.All(result.Events, change =>
        {
            Assert.Equal("primary-change", change.Kind);
            Assert.Equal(0, change.AtTicks);
        });
        Assert.Equal(result.Events[0].Id, result.Events[1].Cause);
        Assert.Equal(Ticks(1), campaign.AtTicks);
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
        var campaign = new MultiSystemCampaign([new("coast", movement.ExportState())]);
        var result = campaign.AdvanceTo(TimeSpan.FromDays(60).Ticks);
        Assert.Equal(0, result.ContextCommits);
        Assert.Equal(0, campaign.MaterializedTick("coast"));
        Assert.NotEqual(Initial, campaign.SpacecraftState("coast", "ship"));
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
        return new(id, movement.ExportState());
    }

    private static long Ticks(int seconds) => seconds * TimeSpan.TicksPerSecond;
}
