using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class AuthoredSystemTests
{
    [Fact]
    public void SolAndHeliosEnterTheLabThroughTheirAuthoredCatalogues()
    {
        var sol = new SystemLab();
        var helios = SystemLab.CreateLegacyFixture();

        Assert.Equal(SystemId.Authored("sol"), sol.Definition.Id);
        Assert.Equal(SolarSystem.Sun, sol.Definition.PrimaryBodyId);
        Assert.Equal(SolarSystem.Epoch, sol.Definition.ReferenceEpoch);
        Assert.NotNull(sol.Definition.Frame);
        Assert.Same(sol.CelestialPositions, sol.Definition.Catalogue);
        Assert.Equal(SystemId.Authored("helios"), helios.Definition.Id);
        Assert.Equal(AuthoredSystems.HeliosPrimary, helios.Definition.PrimaryBodyId);
        Assert.Null(helios.Definition.Frame);
        Assert.Same(helios.CelestialPositions, helios.Definition.Catalogue);

        var stock = SolarSystem.CreateCatalogue();
        foreach (var ticks in new[] { -TimeSpan.TicksPerDay, 0L, 365 * TimeSpan.TicksPerDay })
        {
            foreach (var body in sol.Definition.Catalogue.Bodies.Values)
                Assert.Equal(stock.GetState(body.Id, ticks), sol.CelestialPositions.GetState(body.Id, ticks));
            Assert.Equal(new Position3(1_200_000, 400_000, 200_000), helios.CelestialPositions.GetState("planet-iris", ticks).PositionKm);
        }
    }

    [Fact]
    public void LegacySolAndHeliosRestoreWithoutAnEnvelopeOrFrameChange()
    {
        var sol = new SystemLab();
        var helios = SystemLab.CreateLegacyFixture();
        var solState = sol.ExportState();
        var heliosState = helios.ExportState();
        var restoredSol = SystemLab.RestoreState(solState with
        {
            Simulation = solState.Simulation.ForLegacyCheckpoint(12),
            PlanetaryEntities = default,
            Geography = default
        });
        var restoredHelios = SystemLab.RestoreState(heliosState with
        {
            Simulation = heliosState.Simulation.ForLegacyCheckpoint(1),
            PlanetaryEntities = default,
            Geography = default
        });

        Assert.Equal(SystemId.Authored("sol"), restoredSol.Definition.Id);
        Assert.NotNull(restoredSol.Definition.Frame);
        Assert.Equal(sol.ShipStateAt(0), restoredSol.ShipStateAt(0));
        Assert.Equal(sol.CelestialPositions.GetState("moon-moon", -TimeSpan.TicksPerDay),
            restoredSol.CelestialPositions.GetState("moon-moon", -TimeSpan.TicksPerDay));
        Assert.Equal(sol.Geography.Resolve(SolarSystem.Earth).Describe(), restoredSol.Geography.Resolve(SolarSystem.Earth).Describe());
        Assert.Equal(SystemId.Authored("helios"), restoredHelios.Definition.Id);
        Assert.Null(restoredHelios.Definition.Frame);
        Assert.Equal(helios.ShipStateAt(0), restoredHelios.ShipStateAt(0));
    }

    [Fact]
    public void ModifiedSolCheckpointKeepsSavedBaselineWithoutClaimingStockGalacticAxes()
    {
        var stock = new SystemLab().ExportState();
        var altered = stock with
        {
            Simulation = stock.Simulation with
            {
                Bodies = [.. stock.Simulation.Bodies.Select(body => body.Id == SolarSystem.Earth
                    ? body with { Orbit = body.Orbit! with { EpochTicks = 7 * TimeSpan.TicksPerDay } }
                    : body)]
            }
        };

        var restored = SystemLab.RestoreState(SimulationStateJson.Deserialize(SimulationStateJson.Serialize(altered)));
        Assert.Equal(SystemId.Authored("legacy-custom"), restored.Definition.Id);
        Assert.Equal(SolarSystem.Sun, restored.Definition.PrimaryBodyId);
        Assert.Null(restored.Definition.Frame);
        Assert.Equal(7 * TimeSpan.TicksPerDay, restored.Definition.Catalogue.Bodies[SolarSystem.Earth].Orbit!.EpochTicks);
        Assert.Equal(SimulationStateJson.Serialize(altered), SimulationStateJson.Serialize(restored.ExportState()));
    }

    [Fact]
    public void TwoSystemScopesCanUseTheSameLocalBodyIds()
    {
        var first = AuthoredSystems.CreateHelios(SystemReferenceFrame.Aligned(new(new(-4, 3, 12))));
        var customCatalogue = new CelestialPositionService(
            first.Catalogue.Bodies.Values.Select(body => body.Id == "planet-iris"
                ? body with { ReferenceState = new(new(10, 20, 30), default) }
                : body));
        var second = new SystemDefinition(SystemId.Authored("second"), customCatalogue, AuthoredSystems.HeliosPrimary,
            SystemReferenceFrame.Aligned(new(new(-4, 3, -12))));

        Assert.NotEqual(first.Id, second.Id);
        Assert.Same(customCatalogue, second.Catalogue);
        var firstIris = new ScopedBodyId(first.Id, "planet-iris");
        var secondIris = new ScopedBodyId(second.Id, "planet-iris");
        Assert.NotEqual(first.BodyStateAt(firstIris, 0), second.BodyStateAt(secondIris, 0));
        Assert.Throws<ArgumentException>(() => first.BodyStateAt(secondIris, 0));
        Assert.Equal(24 * GalacticPosition.KilometresPerParsec, first.Frame!.OriginAtEpoch.DisplacementFrom(second.Frame!.OriginAtEpoch).Z);
        Assert.Throws<ArgumentException>(() => new SystemDefinition(SystemId.Authored("invalid"), customCatalogue, "missing-root"));
    }

    [Fact]
    public void MovingAndRotatedFramePreservesFineOffsetsAndVelocityAtGalacticDistances()
    {
        var anchor = new Position3(8_500, -2, 400);
        var frame = new SystemReferenceFrame(new(anchor, new(4, 5, 6)),
            new(0, 1, 0), new(-1, 0, 0), new(0, 0, 1), new(3, 4, 5), epochTicks: 5 * TimeSpan.TicksPerSecond);
        var at = 3 * TimeSpan.TicksPerSecond;
        var local = new CelestialState(new(.001, .002, .003), new(6, 7, 8));

        var galactic = frame.ToGalactic(local, at);

        Assert.Equal(anchor, galactic.Position.AnchorParsecs);
        Assert.Equal(-2.002, galactic.Position.OffsetKm.X, 12);
        Assert.Equal(-2.999, galactic.Position.OffsetKm.Y, 12);
        Assert.Equal(-3.997, galactic.Position.OffsetKm.Z, 12);
        Assert.Equal(new Velocity3(-4, 10, 13), galactic.VelocityKmPerSecond);
        var roundTrip = frame.ToSystem(galactic, at);
        Assert.True(roundTrip.PositionKm.DistanceTo(local.PositionKm) < 1e-12);
        Assert.Equal(local.VelocityKmPerSecond, roundTrip.VelocityKmPerSecond);

        // A position outside the stellar generation region stands on its own without a system ID.
        var interstellar = new GalacticPosition(new(-310, 220, 45), new(.25, .5, 1));
        Assert.Equal(new Position3(.25, .5, 1), interstellar.DisplacementFrom(new(interstellar.AnchorParsecs)));
        Assert.Throws<ArgumentException>(() => new SystemReferenceFrame(default, new(1, 0, 0), new(0, -1, 0), new(0, 0, 1)));
    }

    [Fact]
    public void SolBodyFixedRoundTripUsesExistingSpinAndOrbitalVelocity()
    {
        var sol = AuthoredSystems.CreateSol();
        var ticks = 49 * TimeSpan.TicksPerDay;
        var point = new CelestialState(new(6378, 10, 5), new(.1, -.2, .3));
        var localInertial = sol.Catalogue.GetPlanetaryFrame(SolarSystem.Earth, ticks).ToInertial(point);
        var earth = new ScopedBodyId(sol.Id, SolarSystem.Earth);
        var galactic = sol.BodyFixedToGalactic(earth, point, ticks);

        Assert.Equal(default, galactic.Position.AnchorParsecs);
        Assert.Equal(sol.Frame!.ToGalactic(localInertial, ticks), galactic);
        Assert.Equal(-0.8676661490190047, sol.Frame.XAxis.Z);
        var bodyFixed = sol.GalacticToBodyFixed(earth, galactic, ticks);
        Assert.True(bodyFixed.PositionKm.DistanceTo(point.PositionKm) < 1e-6);
        Assert.Equal(point.VelocityKmPerSecond.X, bodyFixed.VelocityKmPerSecond.X, 11);
        Assert.Equal(point.VelocityKmPerSecond.Y, bodyFixed.VelocityKmPerSecond.Y, 11);
        Assert.Equal(point.VelocityKmPerSecond.Z, bodyFixed.VelocityKmPerSecond.Z, 11);
        var helios = AuthoredSystems.CreateHelios();
        Assert.Throws<InvalidOperationException>(() => helios.BodyFixedToGalactic(new(helios.Id, "planet-iris"), point, ticks));
    }
}
