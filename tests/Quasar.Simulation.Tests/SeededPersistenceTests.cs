using System.Collections.Immutable;
using System.Text.Json;
using Quasar.Server.Persistence;
using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class SeededPersistenceTests
{
    private static readonly UniverseSeed SeedA = new("0123456789abcdef0123456789abcdef");

    [Fact]
    public void ManifestOnlySaveIsBoundedAcrossScaleAndNeverSerializesDormantCatalogues()
    {
        var smallManifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall);
        var largeRegion = new UniverseGenerationRegion("benchmark-10k", 30.6601, 5.0, 0.085);
        var largeManifest = UniversePresets.CreateManifest(SeedA, largeRegion);

        var small = SeededCampaign.Create(smallManifest);
        var large = SeededCampaign.Create(largeManifest);

        // Inspecting dormant systems lazily must NOT activate contexts or bloat saves.
        var samplePage = large.Sectors.FindInSphere(new(default, 15.0), limit: 5);
        foreach (var summary in samplePage.Items)
            large.InspectSystem(summary);
        Assert.Equal(0, large.ActiveContextCount);
        Assert.Equal(0, large.LoadedContextCount);

        var smallBytes = small.Save();
        var largeBytes = large.Save();

        // Both manifest-only checkpoints stay tiny (< 4 KiB) with zero dormant system entries.
        Assert.InRange(smallBytes.Length, 200, 4096);
        Assert.InRange(largeBytes.Length, 200, 4096);
        Assert.True(Math.Abs(largeBytes.Length - smallBytes.Length) < 256,
            $"Manifest-only payload should not scale with dormant systems (small={smallBytes.Length}, large={largeBytes.Length}).");

        // Detached restore materializes 0 dormant catalogues and advances with 0 probes.
        var restored = SeededCampaign.Restore(largeBytes);
        Assert.Equal(0, restored.CataloguesMaterialized);
        Assert.Equal(0, restored.ActiveContextCount);
        var advance = restored.AdvanceTo(30L * 86_400L * TimeSpan.TicksPerSecond);
        Assert.Equal(0, advance.ContextProbes);
        Assert.Equal(0, advance.ContextCommits);
        Assert.Equal(0, restored.CataloguesMaterialized);
    }

    [Fact]
    public void ActiveSeededCampaignRestoresIdenticallyAndSupportsDynamicActivationDeactivation()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var campaign = SeededCampaign.Create(manifest);

        // Pick Sol + one generated system with at least one planet.
        var sol = GalacticSectorRegistry.AuthoredSol;
        var generated = campaign.Sectors.FindInSphere(new(default, campaign.Sectors.GenerationRadiusParsecs), limit: 100)
            .Items.First(s => !s.IsAuthored && campaign.InspectSystem(s).Definition.Catalogue.Bodies.Count >= 3);
        var genCat = campaign.InspectSystem(generated);
        var genStar = genCat.Definition.Catalogue.Bodies[genCat.Definition.PrimaryBodyId!];
        var genPlanet = genCat.Definition.Catalogue.Bodies.Values.First(b => b.ParentId == genStar.Id);

        // Create one orbiting ship in Sol and one orbiting ship in the generated system.
        var solShip = OrbitingShip("sol-scout", "planet-earth", radiusKm: 10_000, mu: SolarSystem.CreateCatalogue().Bodies["planet-earth"].GravitationalParameterKm3PerSecond2);
        var genShip = OrbitingShip("gen-probe", genPlanet.Id, radiusKm: Math.Max(genPlanet.RadiusKm * 3.0, 8_000), mu: genPlanet.GravitationalParameterKm3PerSecond2);

        campaign.ActivateSystem(sol, [solShip]);
        campaign.ActivateSystem(generated, [genShip]);
        Assert.Equal(2, campaign.ActiveContextCount);

        // Dynamically activate an empty third system and then deactivate it cleanly.
        var third = campaign.Sectors.FindInSphere(new(default, campaign.Sectors.GenerationRadiusParsecs), limit: 100)
            .Items.First(s => !s.IsAuthored && s.Id != generated.Id);
        campaign.ActivateSystem(third);
        Assert.Equal(3, campaign.LoadedContextCount);
        Assert.Equal(2, campaign.ActiveContextCount);
        Assert.True(campaign.DeactivateSystem(third.Id));
        Assert.Equal(2, campaign.LoadedContextCount);

        // Active system with spacecraft cannot be deactivated.
        Assert.Throws<InvalidOperationException>(() => campaign.DeactivateSystem(generated.Id));

        // Record sparse civilization knowledge and advance shared clock.
        campaign.RecordKnowledge("civ-sol", generated.Id, SystemKnowledgeLevel.Surveyed, new ScopedBodyId(generated.Id, genPlanet.Id));
        campaign.AdvanceTo(3600L * TimeSpan.TicksPerSecond);

        var checkpoint = campaign.ExportCheckpoint();
        // Generated system delta omits body catalogues completely (sparse mutable state only).
        Assert.Equal(2, checkpoint.ActiveContexts.Length);
        Assert.All(checkpoint.ActiveContexts, delta => Assert.True(delta.AuthoredBodies.IsDefaultOrEmpty));

        var bytes = campaign.Save();
        var restored = SeededCampaign.Restore(bytes);

        // Restore built ONLY the 2 active catalogues (zero dormant catalogues).
        Assert.Equal(2, restored.CataloguesMaterialized);
        Assert.Equal(campaign.AtTicks, restored.AtTicks);
        Assert.Equal(campaign.ActiveContextCount, restored.ActiveContextCount);
        Assert.Equal(campaign.Simulation.SpacecraftState(sol.Id, "sol-scout"),
            restored.Simulation.SpacecraftState(sol.Id, "sol-scout"));
        Assert.Equal(campaign.Simulation.SpacecraftState(generated.Id, "gen-probe"),
            restored.Simulation.SpacecraftState(generated.Id, "gen-probe"));
        Assert.Equal(SystemKnowledgeLevel.Surveyed, restored.GetKnowledge("civ-sol").SystemLevel(generated.Id));
        Assert.True(restored.GetKnowledge("civ-sol").IsBodySurveyed(new ScopedBodyId(generated.Id, genPlanet.Id)));

        // Advance both further and confirm bit-for-bit parity.
        campaign.AdvanceTo(7200L * TimeSpan.TicksPerSecond);
        restored.AdvanceTo(7200L * TimeSpan.TicksPerSecond);
        Assert.Equal(campaign.Simulation.SpacecraftState(generated.Id, "gen-probe"),
            restored.Simulation.SpacecraftState(generated.Id, "gen-probe"));
    }

    [Fact]
    public void MissingIncompatibleOrFuturePinsAndFormatsAreRejectedCleanly()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall);
        var campaign = SeededCampaign.Create(manifest);
        var validCheckpoint = campaign.ExportCheckpoint();

        // Missing required stage pin.
        var missingPinManifest = new UniverseManifest(manifest.Seed, manifest.Region, manifest.GenerationEpochTicks,
            manifest.IdentityVersion, [.. manifest.Stages.Where(s => s.Name != SystemCatalogueBuilder.StageName)]);
        Assert.Throws<InvalidDataException>(() => SeededCampaign.Create(missingPinManifest));
        var missingPinBytes = JsonSerializer.SerializeToUtf8Bytes(validCheckpoint with { Manifest = missingPinManifest }, SimulationStateJson.Options);
        var missingErr = Assert.Throws<InvalidDataException>(() => SeededCampaign.Restore(missingPinBytes));
        Assert.Contains(SystemCatalogueBuilder.StageName, missingErr.Message);

        // Incompatible stage pin version.
        var incompatibleManifest = new UniverseManifest(manifest.Seed, manifest.Region, manifest.GenerationEpochTicks,
            manifest.IdentityVersion, [.. manifest.Stages.Select(s => s.Name == PlanetaryBackboneBuilder.StageName ? new GenerationStagePin(s.Name, 99u, s.Inputs) : s)]);
        var incompatBytes = JsonSerializer.SerializeToUtf8Bytes(validCheckpoint with { Manifest = incompatibleManifest }, SimulationStateJson.Options);
        var incompatErr = Assert.Throws<InvalidDataException>(() => SeededCampaign.Restore(incompatBytes));
        Assert.Contains("99", incompatErr.Message);

        // Future checkpoint format version rejected explicitly.
        var futureBytes = JsonSerializer.SerializeToUtf8Bytes(validCheckpoint with { FormatVersion = 99 }, SimulationStateJson.Options);
        Assert.Throws<InvalidDataException>(() => SeededCampaign.Restore(futureBytes));

        // Corrupted JSON rejected without side effects.
        Assert.Throws<InvalidDataException>(() => SeededCampaign.Restore("{not valid json"u8));
    }

    [Fact]
    public void SqliteStoreSavesBacksUpRollsBackSeededCampaignsWithoutAffectingLegacySol()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"quasar-seeded-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var store = new SqliteCampaignStore(dir);
            var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall);
            var seeded = SeededCampaign.Create(manifest);
            seeded.ActivateSystem(GalacticSectorRegistry.AuthoredSol, [OrbitingShip("sol-1", "planet-earth", 10_000, SolarSystem.CreateCatalogue().Bodies["planet-earth"].GravitationalParameterKm3PerSecond2)]);

            var info = store.CreateSeededCampaign("Seeded Alpha", "test-build", seeded);
            Assert.True(store.IsSeededCampaign(info.Id));
            Assert.Equal(1, info.HeadSequence);

            // Legacy reader explicitly rejects seeded storage format (old-reader rejection).
            var firstCp = store.ListCheckpoints(info.Id)[0];
            Assert.Equal(SeededCampaignCheckpoint.CurrentStorageFormatVersion, firstCp.StateFormatVersion);
            Assert.Throws<InvalidDataException>(() => store.LoadCheckpoint(info.Id, firstCp.Id));

            // Advance and save named checkpoint with CAS protection.
            seeded.AdvanceTo(1800L * TimeSpan.TicksPerSecond);
            Assert.Throws<CheckpointConflictException>(() => store.SaveSeededNamed(info.Id, 0, "Stale", "test-build", seeded));
            var named = store.SaveSeededNamed(info.Id, 1, "Half Hour", "test-build", seeded);
            Assert.Equal(2, named.Sequence);

            // Create verified backup, then restore backup into a rolled-back campaign.
            var backup = store.CreateBackup(info.Id);
            var rolledBack = store.RestoreBackup(info.Id, backup.Id, "Seeded Alpha Rollback");
            var recovered = store.LoadLatestValidSeededCheckpoint(rolledBack.Id);
            Assert.NotNull(recovered.Checkpoint);
            Assert.Equal(0, recovered.RejectedCount);
            Assert.Equal(seeded.AtTicks, recovered.Checkpoint!.Campaign.AtTicks);
            Assert.Equal(seeded.Simulation.SpacecraftState(GalacticSectorRegistry.AuthoredSol.Id, "sol-1"),
                recovered.Checkpoint.Campaign.Simulation.SpacecraftState(GalacticSectorRegistry.AuthoredSol.Id, "sol-1"));

            // Campaign kind isolation: legacy Sol campaign stays single-system and rejects seeded writes without migration.
            var legacyLab = new SystemLab();
            var legacyInfo = store.CreateCampaign("Legacy Sol", "test-build", legacyLab.ExportState());
            Assert.False(store.IsSeededCampaign(legacyInfo.Id));
            Assert.Throws<InvalidDataException>(() => store.SaveSeededNamed(legacyInfo.Id, 1, "Illegal mix", "test-build", seeded));
            Assert.Throws<InvalidDataException>(() => store.SaveNamed(info.Id, 2, "Illegal mix", "test-build", legacyLab.ExportState()));

            var loadedLegacy = store.LoadLatestValidCheckpoint(legacyInfo.Id);
            Assert.NotNull(loadedLegacy.Checkpoint);
            Assert.Equal(SimulationState.CurrentFormatVersion, loadedLegacy.Checkpoint!.Info.StateFormatVersion);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    private static SpacecraftState OrbitingShip(string id, string primaryBodyId, double radiusKm, double mu)
    {
        var speed = Math.Sqrt(mu / radiusKm);
        var state = new KinematicState(new(radiusKm, 0, 0), new(0, speed, 0));
        return new SpacecraftState(id, primaryBodyId, new CoastState(0, state, AutomaticPrimary: false), null, null);
    }
}
