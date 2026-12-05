using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Quasar.Server.Persistence;
using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class UniverseMilestoneGateTests
{
    private static readonly UniverseSeed SeedA = new("0123456789abcdef0123456789abcdef");
    private static readonly UniverseSeed SeedB = new("fedcba9876543210fedcba9876543210");

    [Fact]
    public void DeterminismAndDistinctSeedVarianceHoldAcrossOrderParallelismEvictionAndReload()
    {
        var manifestA = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var manifestB = UniversePresets.CreateManifest(SeedB, UniversePresets.DevMedium);

        var c1 = SeededCampaign.Create(manifestA, maxCachedCatalogues: 8);
        var c2 = SeededCampaign.Create(manifestA, maxCachedCatalogues: 8);
        var cOther = SeededCampaign.Create(manifestB, maxCachedCatalogues: 8);

        var pageA = c1.Sectors.FindInSphere(new(default, c1.Sectors.GenerationRadiusParsecs), limit: 30).Items;
        var pageB = cOther.Sectors.FindInSphere(new(default, cOther.Sectors.GenerationRadiusParsecs), limit: 30).Items;
        Assert.NotEqual(pageA.Select(s => s.Id.Value), pageB.Select(s => s.Id.Value));

        // Forward order under LRU eviction.
        var forwardHashes = pageA.Select(s => SystemFingerprint(c1, s)).ToArray();

        // Reverse + parallel order on a fresh campaign under heavy LRU eviction.
        var parallelHashes = new string[pageA.Length];
        Parallel.For(0, pageA.Length, i =>
        {
            var idx = pageA.Length - 1 - i;
            parallelHashes[idx] = SystemFingerprint(c2, pageA[idx]);
        });
        Assert.Equal(forwardHashes, parallelHashes);

        // Save, detached reload, and re-verify fingerprints identically.
        var reloaded = SeededCampaign.Restore(c1.Save(), maxCachedCatalogues: 8);
        var reloadedHashes = pageA.Select(s => SystemFingerprint(reloaded, s)).ToArray();
        Assert.Equal(forwardHashes, reloadedHashes);
    }

    [Fact]
    public void InterstellarPositionsWithoutSystemMembershipPreservePrecisionAndViewInvariance()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var campaignA = SeededCampaign.Create(manifest);
        var campaignB = SeededCampaign.Create(manifest);

        // Genuine interstellar coordinate with no owning star system (e.g. midway between Sol and outer shell).
        var deepSpace = new GalacticPosition(new(12.345678, -9.876543, 4.567891), new(12_500.0, -4_200.0, 910.0));
        var nearby = campaignA.Sectors.FindInSphere(new(deepSpace.AnchorParsecs, 0.25), limit: 10);
        Assert.Empty(nearby.Items);

        // Displacement round-trip at galactic offset retains sub-metre local accuracy.
        var shifted = deepSpace with { OffsetKm = new(deepSpace.OffsetKm.X + 1_000.0, deepSpace.OffsetKm.Y - 250.0, deepSpace.OffsetKm.Z + 42.5) };
        var deltaKm = shifted.DisplacementFrom(deepSpace);
        Assert.InRange(Math.Abs(deltaKm.X - 1_000.0), 0.0, 1e-6);
        Assert.InRange(Math.Abs(deltaKm.Y + 250.0), 0.0, 1e-6);
        Assert.InRange(Math.Abs(deltaKm.Z - 42.5), 0.0, 1e-6);

        // Two active systems advance identically regardless of whether/which dormant systems are viewed.
        var gen = campaignA.Sectors.FindInSphere(new(default, campaignA.Sectors.GenerationRadiusParsecs), limit: 50)
            .Items.First(s => !s.IsAuthored);
        ActivatePair(campaignA, gen);
        ActivatePair(campaignB, gen);

        // View unrelated dormant systems and terrain only on campaignB before advancing.
        var dormant = campaignB.Sectors.FindInSphere(new(default, campaignB.Sectors.GenerationRadiusParsecs), limit: 15)
            .Items.Where(s => !s.IsAuthored && s.Id != gen.Id).Take(5);
        foreach (var d in dormant)
            campaignB.InspectSystem(d);

        var targetTicks = 7L * 86_400L * TimeSpan.TicksPerSecond;
        var advA = campaignA.AdvanceTo(targetTicks);
        var advB = campaignB.AdvanceTo(targetTicks);

        Assert.Equal(advA.AtTicks, advB.AtTicks);
        Assert.Equal(advA.ContextProbes, advB.ContextProbes);
        Assert.Equal(advA.ContextCommits, advB.ContextCommits);
        Assert.Equal(campaignA.Simulation.SpacecraftState(GalacticSectorRegistry.AuthoredSol.Id, "sol-probe"),
            campaignB.Simulation.SpacecraftState(GalacticSectorRegistry.AuthoredSol.Id, "sol-probe"));
        Assert.Equal(campaignA.Simulation.SpacecraftState(gen.Id, "gen-probe"),
            campaignB.Simulation.SpacecraftState(gen.Id, "gen-probe"));
    }

    [Fact]
    public void ScientificInvariantsHoldAcrossGeneratedPopulationCorpus()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);
        var page = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 120);

        var checkedSystems = 0;
        var checkedWet = 0;
        var checkedGiants = 0;

        foreach (var summary in page.Items)
        {
            if (summary.IsAuthored) continue;
            var cat = builder.Build(summary);
            checkedSystems++;

            // Exact SI Stefan-Boltzmann closure on every generated star.
            var rMetres = cat.Star.RadiusSolar * StellarGenerator.SolarRadiusKm * 1_000.0;
            var recomputedLumWatts = 4.0 * Math.PI * rMetres * rMetres
                * StellarGenerator.StefanBoltzmannSi * Math.Pow(cat.Star.EffectiveTemperatureK, 4.0);
            var expectedLumWatts = cat.Star.LuminositySolar * StellarGenerator.SolarLuminosityWatts;
            Assert.InRange(recomputedLumWatts / expectedLumWatts, 1.0 - 1e-12, 1.0 + 1e-12);

            // Every body has positive finite GM, radius, and valid orbital bounds.
            foreach (var body in cat.Definition.Catalogue.Bodies.Values)
            {
                Assert.True(body.RadiusKm > 0 && double.IsFinite(body.RadiusKm));
                Assert.True(body.GravitationalParameterKm3PerSecond2 > 0 && double.IsFinite(body.GravitationalParameterKm3PerSecond2));
                if (body.Orbit is { } orbit)
                {
                    Assert.True(orbit.SemiMajorAxisKm > 0);
                    Assert.InRange(orbit.Eccentricity, 0.0, 0.95);
                }
            }

            foreach (var desc in cat.Descriptors.Values)
            {
                if (desc.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial && checkedWet < 5)
                {
                    var bb = PlanetaryBackboneBuilder.Build(manifest, desc, BackboneTopologyKind.CubedSphere, 32);
                    Assert.True(bb.VerifyAcyclicDrainage());
                    checkedWet++;
                }
                else if (desc.EnvironmentClass is PlanetaryEnvironmentClass.GasGiantAtmosphere or PlanetaryEnvironmentClass.IceGiantAtmosphere
                    && checkedGiants < 5)
                {
                    var body = cat.Definition.Catalogue.Bodies[desc.LocalId];
                    Assert.Equal(ReferenceSurfaceKind.AtmosphericPressureLevel, body.Physical?.Shape?.Observation?.Value?.Kind);
                    checkedGiants++;
                }
            }
        }

        Assert.True(checkedSystems >= 50);
        Assert.True(checkedWet >= 1);
        Assert.True(checkedGiants >= 1);
    }

    [Fact]
    public void DisposableBackupAndRollbackExerciseRecoversBothLegacySolAndSeededCampaigns()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"quasar-phase-k-rollback-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var store = new SqliteCampaignStore(dir);

            // 1. Legacy Sol campaign backup + corruption + verified rollback.
            var legacy = new SystemLab();
            legacy.Advance(TimeSpan.FromHours(1));
            var legacyInfo = store.CreateCampaign("Legacy Sol Gate", "phase-k", legacy.ExportState());
            var legacyBackup = store.CreateBackup(legacyInfo.Id);

            CorruptLatestPayload(Path.Combine(dir, $"{legacyInfo.Id:N}.db"));
            Assert.Null(store.LoadLatestValidCheckpoint(legacyInfo.Id).Checkpoint);

            var legacyRestored = store.RestoreBackup(legacyInfo.Id, legacyBackup.Id, "Legacy Sol Recovered");
            var legacyLoaded = store.LoadLatestValidCheckpoint(legacyRestored.Id);
            Assert.NotNull(legacyLoaded.Checkpoint);
            Assert.Equal(legacy.ElapsedTicks, legacyLoaded.Checkpoint!.World.ElapsedTicks);
            Assert.Equal(legacy.Snapshot().Ship, legacyLoaded.Checkpoint.World.Snapshot().Ship);

            // 2. Seeded multi-system campaign backup + corruption + verified rollback.
            var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevSmall);
            var seeded = SeededCampaign.Create(manifest);
            var gen = seeded.Sectors.FindInSphere(new(default, seeded.Sectors.GenerationRadiusParsecs), limit: 20)
                .Items.First(s => !s.IsAuthored);
            ActivatePair(seeded, gen);
            seeded.AdvanceTo(3600L * TimeSpan.TicksPerSecond);

            var seededInfo = store.CreateSeededCampaign("Seeded Gate", "phase-k", seeded);
            var seededBackup = store.CreateBackup(seededInfo.Id);

            CorruptLatestPayload(Path.Combine(dir, $"{seededInfo.Id:N}.db"));
            Assert.Null(store.LoadLatestValidSeededCheckpoint(seededInfo.Id).Checkpoint);

            var seededRestored = store.RestoreBackup(seededInfo.Id, seededBackup.Id, "Seeded Gate Recovered");
            var seededLoaded = store.LoadLatestValidSeededCheckpoint(seededRestored.Id);
            Assert.NotNull(seededLoaded.Checkpoint);
            Assert.Equal(seeded.AtTicks, seededLoaded.Checkpoint!.Campaign.AtTicks);
            Assert.Equal(seeded.Simulation.SpacecraftState(gen.Id, "gen-probe"),
                seededLoaded.Checkpoint.Campaign.Simulation.SpacecraftState(gen.Id, "gen-probe"));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    private static string SystemFingerprint(SeededCampaign campaign, SystemSummary summary)
    {
        var cat = campaign.InspectSystem(summary);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"{summary.Id.Value}|{cat.Star.SpectralClass}|{cat.Star.MassSolar:R}|");
        foreach (var body in cat.Definition.Catalogue.Bodies.Values.OrderBy(b => b.Id, StringComparer.Ordinal))
            sb.Append(CultureInfo.InvariantCulture, $"{body.Id}:{body.RadiusKm:R}:{body.GravitationalParameterKm3PerSecond2:R};");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private static void ActivatePair(SeededCampaign campaign, SystemSummary gen)
    {
        var solMu = AuthoredSystems.CreateSol().Catalogue.Bodies["planet-earth"].GravitationalParameterKm3PerSecond2;
        var solShip = new SpacecraftState("sol-probe", "planet-earth",
            new CoastState(0, new KinematicState(new(10_000, 0, 0), new(0, Math.Sqrt(solMu / 10_000), 0)), false), null, null);
        campaign.ActivateSystem(GalacticSectorRegistry.AuthoredSol, [solShip]);

        var cat = campaign.InspectSystem(gen);
        var primary = cat.Definition.Catalogue.Bodies[cat.Definition.PrimaryBodyId!];
        var anchor = cat.Definition.Catalogue.Bodies.Values.FirstOrDefault(b => b.ParentId == primary.Id) ?? primary;
        var r = Math.Max(anchor.RadiusKm * 3.0, anchor.Kind == CelestialBodyKind.Star ? 1.5e8 : 10_000.0);
        var genShip = new SpacecraftState("gen-probe", anchor.Id,
            new CoastState(0, new KinematicState(new(r, 0, 0), new(0, Math.Sqrt(anchor.GravitationalParameterKm3PerSecond2 / r), 0)), false), null, null);
        campaign.ActivateSystem(gen, [genShip]);
    }

    private static void CorruptLatestPayload(string dbPath)
    {
        using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE checkpoints SET payload = X'DEADBEEF' WHERE sequence = (SELECT MAX(sequence) FROM checkpoints);";
        cmd.ExecuteNonQuery();
    }
}
