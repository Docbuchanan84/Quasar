using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class GalacticSectorTests
{
    private static readonly UniverseSeed SeedA = new("0123456789abcdef0123456789abcdef");
    private static readonly UniverseSeed SeedB = new("fedcba9876543210fedcba9876543210");

    [Fact]
    public void FloorSectorIndexingCoversNegativeAndPositiveCoordinatesWithoutGaps()
    {
        var registry = new GalacticSectorRegistry(UniversePresets.CreateManifest(SeedA, UniversePresets.Local100LightYears));
        var w = registry.SectorWidthParsecs;

        Assert.Equal(new SectorAddress(0, 0, 0), registry.SectorOf(new(0, 0, 0)));
        Assert.Equal(new SectorAddress(-1, -1, -1), registry.SectorOf(new(-1e-9, -1e-9, -1e-9)));
        Assert.Equal(new SectorAddress(-1, 0, 1), registry.SectorOf(new(-0.5 * w, 0.25 * w, 1.0 * w)));
        Assert.Equal(new SectorAddress(-2, -1, 0), registry.SectorOf(new(-1.0001 * w, -w, w - 1e-9)));

        var negBounds = registry.SectorBounds(new(-1, -2, -3));
        Assert.True(negBounds.Contains(new(-0.5 * w, -1.5 * w, -2.5 * w)));
        Assert.False(negBounds.Contains(new(0.1 * w, -1.5 * w, -2.5 * w)));
    }

    [Fact]
    public void LegacySolIsReservedAndExcludedFromProceduralCollisions()
    {
        var registry = new GalacticSectorRegistry(UniversePresets.CreateManifest(SeedA, UniversePresets.Local100LightYears));
        var originSector = registry.GetSector(new(0, 0, 0));
        var sol = Assert.Single(originSector, s => s.IsAuthored);
        Assert.Equal(SystemId.Authored("sol"), sol.Id);
        Assert.Equal(default, sol.Anchor.AnchorParsecs);
        Assert.Null(sol.Slot);

        var nearSol = registry.FindInSphere(new(default, UniversePresets.SolExclusionRadiusParsecs - 1e-6), limit: 50);
        Assert.Single(nearSol.Items);
        Assert.Equal(SystemId.Authored("sol"), nearSol.Items[0].Id);

        var devRegion = registry.FindInSphere(new(default, 10), limit: 500);
        Assert.All(devRegion.Items.Where(s => !s.IsAuthored), s =>
            Assert.True(Vector3d.From(s.Anchor.AnchorParsecs).Length >= UniversePresets.SolExclusionRadiusParsecs));
    }

    [Fact]
    public void SectorGenerationIsOrderAndCacheEvictionIndependent()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var largeCache = new GalacticSectorRegistry(manifest, maxCachedSectors: 512);
        var tinyCache = new GalacticSectorRegistry(manifest, maxCachedSectors: 2);

        var sectors = new[]
        {
            new SectorAddress(-2, -1, 0),
            new SectorAddress(0, 0, 0),
            new SectorAddress(1, -2, 2),
            new SectorAddress(-1, 2, -1),
            new SectorAddress(2, 1, -2),
        };

        var forward = sectors.Select(largeCache.GetSector).ToArray();
        var reversed = sectors.Reverse().Select(tinyCache.GetSector).Reverse().ToArray();
        var reRead = sectors.Select(tinyCache.GetSector).ToArray();

        for (var i = 0; i < sectors.Length; i++)
        {
            Assert.Equal(forward[i].ToArray(), reversed[i].ToArray());
            Assert.Equal(forward[i].ToArray(), reRead[i].ToArray());
        }
        Assert.True(tinyCache.CacheEvictions > 0);
        Assert.True(tinyCache.CachedSectorCount <= 2);
    }

    [Fact]
    public void DistinctSeedsProduceDistinctPopulationsWithinExpectedDensityBand()
    {
        var regA = new GalacticSectorRegistry(UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium));
        var regB = new GalacticSectorRegistry(UniversePresets.CreateManifest(SeedB, UniversePresets.DevMedium));
        var r = regA.GenerationRadiusParsecs;

        var allA = CollectAll(regA, new(default, r));
        var allB = CollectAll(regB, new(default, r));

        // 40 ly radius = 12.264 pc -> volume ~7,728 pc^3 * 0.04/pc^3 ~= 309 expected systems.
        Assert.InRange(allA.Count, 200, 440);
        Assert.InRange(allB.Count, 200, 440);
        Assert.NotEqual(
            allA.Where(s => !s.IsAuthored).Select(s => s.Id).ToHashSet(),
            allB.Where(s => !s.IsAuthored).Select(s => s.Id).ToHashSet());
        Assert.All(allA, s => Assert.True(Vector3d.From(s.Anchor.AnchorParsecs).Length <= r + 1e-9));
        Assert.True(allA.Any(s => s.Anchor.AnchorParsecs.Z > 3) && allA.Any(s => s.Anchor.AnchorParsecs.Z < -3));
    }

    [Fact]
    public void Local100LightYearPresetMatchesScaleExpectationAndKeepsPhysicalSpaceUnbounded()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.Local100LightYears);
        var registry = new GalacticSectorRegistry(manifest, maxCachedSectors: 128);
        Assert.InRange(registry.GenerationRadiusParsecs, 30.6, 30.7);

        // Far-out physical coordinates outside the generation sphere remain addressable without error or scan blowup.
        var farPoint = new Position3(50_000, -12_500, 4_200);
        var farSector = registry.SectorOf(farPoint);
        Assert.False(registry.IsWithinGenerationLattice(farSector));
        Assert.Empty(registry.GetSector(farSector));

        var farQuery = registry.FindInSphere(new(farPoint, 500), limit: 50);
        Assert.Empty(farQuery.Items);
        Assert.Equal(0, farQuery.SectorsScanned);
        Assert.False(farQuery.Truncated);
    }

    [Fact]
    public void RangePaginationAndNearestQueriesAreStableAndRespectCaps()
    {
        var registry = new GalacticSectorRegistry(UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium));
        var bounds = new GalacticBounds(new(-10, -10, -10), new(10, 10, 10));

        var full = registry.FindInBounds(bounds, limit: 1000);
        Assert.Null(full.NextCursor);
        Assert.True(full.Items.Length > 25);

        var paged = new List<SystemSummary>();
        string? cursor = null;
        do
        {
            var page = registry.FindInBounds(bounds, limit: 11, cursor: cursor);
            paged.AddRange(page.Items);
            cursor = page.NextCursor;
        } while (cursor is not null);

        Assert.Equal(full.Items.ToArray(), paged.ToArray());

        var capped = registry.FindInBounds(bounds, limit: 50, maxSectors: 2);
        Assert.Equal(2, capped.SectorsScanned);
        Assert.True(capped.Truncated);

        var nearest = registry.FindNearest(new(0, 0, 0), maxRadiusParsecs: 10, count: 5);
        Assert.Equal(5, nearest.Length);
        Assert.Equal(SystemId.Authored("sol"), nearest[0].Id);
        for (var i = 1; i < nearest.Length; i++)
            Assert.True(Vector3d.From(nearest[i - 1].Anchor.AnchorParsecs).Length
                <= Vector3d.From(nearest[i].Anchor.AnchorParsecs).Length);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    [InlineData(1000)]
    public void ExactCountFixtureProducesExactDeterministicUniqueAnchors(int count)
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.Local100LightYears);
        var first = GalacticExactCountFixture.Create(manifest, count);
        var second = GalacticExactCountFixture.Create(manifest, count);

        Assert.Equal(count, first.Length);
        Assert.Equal(first.ToArray(), second.ToArray());
        Assert.Equal(count, first.Select(s => s.Id).Distinct().Count());
        Assert.Single(first, s => s.Id == SystemId.Authored("sol"));
    }

    private static List<SystemSummary> CollectAll(GalacticSectorRegistry registry, GalacticSphere sphere)
    {
        var all = new List<SystemSummary>();
        string? cursor = null;
        do
        {
            var page = registry.FindInSphere(sphere, limit: 500, cursor: cursor, maxSectors: 50_000);
            Assert.False(page.Truncated);
            all.AddRange(page.Items);
            cursor = page.NextCursor;
        } while (cursor is not null);
        return all;
    }
}
