using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class PlanetaryLocalGeographyTests
{
    private static readonly UniverseSeed SeedA = new("0123456789abcdef0123456789abcdef");

    [Fact]
    public async Task CanonicalPointsAndViewTilesAgreeAcrossLodOrderCachePressureAndReload()
    {
        var manifest = UniversePresets.CreateManifest(SeedA, UniversePresets.DevMedium);
        var sectorRegistry = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);
        var catalogues = sectorRegistry.FindInSphere(new(default, sectorRegistry.GenerationRadiusParsecs), limit: 400).Items
            .Where(s => !s.IsAuthored).Select(builder.Build).ToArray();
        var (wetCat, wetDesc) = FindWorld(catalogues, PlanetaryEnvironmentClass.WetTerrestrial);
        var (frozenCat, frozenDesc) = FindWorld(catalogues, PlanetaryEnvironmentClass.FrozenWorld);
        var (dryCat, dryDesc) = FindWorld(catalogues, PlanetaryEnvironmentClass.DryTerrestrial);

        var backboneCache = new PlanetaryBackboneCache();
        var wetGeo = new PlanetaryGeography(wetCat.Definition.Catalogue.Bodies,
            providers: new GeneratedPlanetaryEnvironmentRegistry(manifest, wetCat, backboneCache));
        var frozenGeo = new PlanetaryGeography(frozenCat.Definition.Catalogue.Bodies,
            providers: new GeneratedPlanetaryEnvironmentRegistry(manifest, frozenCat, backboneCache));
        var dryGeo = new PlanetaryGeography(dryCat.Definition.Catalogue.Bodies,
            providers: new GeneratedPlanetaryEnvironmentRegistry(manifest, dryCat, backboneCache));

        var wetWorld = wetGeo.Resolve(wetDesc.LocalId);
        var frozenWorld = frozenGeo.Resolve(frozenDesc.LocalId);
        var dryWorld = dryGeo.Resolve(dryDesc.LocalId);

        using var service = new PlanetaryLocalGeographyService(new(MaxTileCacheBytes: 180 * 1024, MaxConcurrentWorkers: 4, MaxQueuedRequests: 24));

        // Cross-LOD consistency: tile vertices across levels 0, 2, 4 match canonical hydro/geology/resource identity
        // and stay within the documented 0.15 km fine-residual envelope of full-detail QueryPoint.
        foreach (var world in new[] { wetWorld, frozenWorld, dryWorld })
        {
            var desc = world.Describe();
            Assert.True(desc.HasTerrain);
            foreach (var level in new[] { 0, 2, 4 })
            {
                var tile = await service.GetTileAsync(world, level, x: 0, y: 0);
                Assert.Equal(desc.Version, tile.WorldVersion);
                Assert.Equal(desc.Source, tile.Source);
                Assert.Equal(desc.VerticalDatum, tile.VerticalDatum);
                Assert.True(tile.TileSpacingKm > 0);
                Assert.Equal(33 * 33, tile.HeightsMetres.Length);

                for (var row = 0; row < tile.Side; row += 8)
                {
                    for (var col = 0; col < tile.Side; col += 8)
                    {
                        var idx = row * tile.Side + col;
                        var pt = CanonicalGeographyTile.PointAtVertex(level, 0, 0, tile.Side, row, col);
                        var atTileSpacing = world.SampleSurface(pt, tile.TileSpacingKm);
                        var canonical = PlanetaryLocalGeographyService.QueryPoint(world, pt);

                        Assert.Equal(desc.Version, canonical.WorldVersion);
                        Assert.Equal(desc.Source, canonical.Source);
                        Assert.NotNull(tile.HeightsMetres[idx]);
                        Assert.NotNull(atTileSpacing.NamedElevationKm);
                        Assert.NotNull(canonical.Sample.Surface.NamedElevationKm);

                        // Exact rounding agreement (0.1 m) at tile spacing.
                        Assert.InRange(Math.Abs(tile.HeightsMetres[idx]!.Value - Math.Round(atTileSpacing.NamedElevationKm!.Value * 1000.0, 1)), 0.0, 0.05);
                        // Bounded representation tolerance vs full-detail canonical elevation (<= 150 m residual).
                        Assert.InRange(Math.Abs(tile.HeightsMetres[idx]!.Value - canonical.Sample.Surface.NamedElevationKm!.Value * 1000.0), 0.0, 150.1);
                        // Exact invariant classification across all display resolutions.
                        Assert.Equal(PlanetaryLocalGeographyService.HydroName(canonical.Sample.Water.Coverage), tile.HydrologyClasses[idx]);
                        Assert.Equal(canonical.Sample.Geology.SurfaceUnit?.Name, tile.GeologyUnits[idx]);
                    }
                }
            }
        }

        // Request-order, cache-pressure (eviction), and fresh reload produce bit-for-bit identical tiles and point facts.
        var addresses = new (int Level, int X, int Y)[]
        {
            (0, 0, 0), (0, 1, 0), (1, 0, 0), (1, 1, 0), (1, 2, 1), (1, 3, 1), (2, 0, 0), (2, 7, 3)
        };
        var forward = new List<CanonicalGeographyTile>(addresses.Length);
        foreach (var (l, x, y) in addresses)
            forward.Add(await service.GetTileAsync(wetWorld, l, x, y));

        var statsAfterForward = service.GetStats();
        Assert.True(statsAfterForward.Evictions > 0, "Tiny cache budget must exercise LRU eviction.");
        Assert.True(statsAfterForward.ResidentBytes <= statsAfterForward.MaxCacheBytes);

        // Fresh backbone cache + fresh tile service in reverse order simulates cold reload + reversed request order.
        var freshBackbones = new PlanetaryBackboneCache();
        var freshGeo = new PlanetaryGeography(wetCat.Definition.Catalogue.Bodies,
            providers: new GeneratedPlanetaryEnvironmentRegistry(manifest, wetCat, freshBackbones));
        var freshWorld = freshGeo.Resolve(wetDesc.LocalId);
        using var freshService = new PlanetaryLocalGeographyService(new(MaxTileCacheBytes: 180 * 1024));

        var reversed = new CanonicalGeographyTile[addresses.Length];
        for (var i = addresses.Length - 1; i >= 0; i--)
        {
            var (l, x, y) = addresses[i];
            reversed[i] = await freshService.GetTileAsync(freshWorld, l, x, y);
        }

        for (var i = 0; i < addresses.Length; i++)
        {
            Assert.Equal(forward[i].WorldVersion, reversed[i].WorldVersion);
            Assert.Equal(forward[i].HeightsMetres, reversed[i].HeightsMetres);
            Assert.Equal(forward[i].BedMetres, reversed[i].BedMetres);
            Assert.Equal(forward[i].LiquidSurfacesMetres, reversed[i].LiquidSurfacesMetres);
            Assert.Equal(forward[i].HydrologyClasses, reversed[i].HydrologyClasses);
            Assert.Equal(forward[i].GeologyUnits, reversed[i].GeologyUnits);
            Assert.Equal(forward[i].ResourceMaterials, reversed[i].ResourceMaterials);
        }
    }

    [Fact]
    public async Task SingleFlightCoalescingScopeKeysOverloadAndSolShowcaseWorkCleanly()
    {
        var sol = SolarSystem.CreateCatalogue();
        var solGeo = new PlanetaryGeography(sol.Bodies);
        var showcase = solGeo.Resolve(PlanetaryGeography.ShowcaseId);

        using var service = new PlanetaryLocalGeographyService(new(MaxTileCacheBytes: 4 * 1024 * 1024, MaxConcurrentWorkers: 2, MaxQueuedRequests: 4));

        // 16 concurrent misses for the exact same tile coalesce to a single build.
        var tasks = Enumerable.Range(0, 16)
            .Select(_ => service.GetTileAsync(showcase, level: 0, x: 0, y: 0, scopeKey: "observer:dev"))
            .ToArray();
        var results = await Task.WhenAll(tasks);
        Assert.All(results, t => Assert.Equal(results[0].HeightsMetres, t.HeightsMetres));
        var stats = service.GetStats();
        Assert.Equal(1, stats.CacheMisses);
        Assert.Equal(15, stats.InFlightCoalesced);
        Assert.True(stats.ResidentBytes <= stats.MaxCacheBytes);

        // Distinct scope keys do not cross-hit cached entries (prepares authority-aware caching for J1).
        var otherScope = await service.GetTileAsync(showcase, level: 0, x: 0, y: 0, scopeKey: "observer:civ-1");
        Assert.Equal(results[0].HeightsMetres, otherScope.HeightsMetres);
        Assert.Equal(2, service.GetStats().CacheMisses);

        // Antimeridian seam: right edge of rightmost tile (x = (2 << level) - 1, col = side - 1)
        // matches left edge of leftmost tile (x = 0, col = 0) at every row.
        var leftTile = await service.GetTileAsync(showcase, level: 1, x: 0, y: 0);
        var rightTile = await service.GetTileAsync(showcase, level: 1, x: 3, y: 0);
        for (var row = 0; row < leftTile.Side; row++)
        {
            var leftIdx = row * leftTile.Side;
            var rightIdx = row * rightTile.Side + (rightTile.Side - 1);
            Assert.Equal(leftTile.HeightsMetres[leftIdx], rightTile.HeightsMetres[rightIdx]);
            Assert.Equal(leftTile.HydrologyClasses[leftIdx], rightTile.HydrologyClasses[rightIdx]);
        }

        // Overload protection: blocking workers beyond MaxQueuedRequests cleanly throws PlanetaryLocalGeographyBusyException.
        using var gate = new ManualResetEventSlim(false);
        using var tight = new PlanetaryLocalGeographyService(new(MaxTileCacheBytes: 1024 * 1024, MaxConcurrentWorkers: 1, MaxQueuedRequests: 2));
        var blocker1 = tight.RunBoundedAsync(() => { gate.Wait(); return 1; });
        var blocker2 = tight.RunBoundedAsync(() => { gate.Wait(); return 2; });
        await Task.Delay(30);
        await Assert.ThrowsAsync<PlanetaryLocalGeographyBusyException>(() => tight.RunBoundedAsync(() => 3));
        Assert.True(tight.GetStats().RejectedOverload >= 1);
        gate.Set();
        await Task.WhenAll(blocker1, blocker2);
    }

    private static (GeneratedSystemCatalogue Catalogue, PlanetaryGenerationDescriptor Descriptor) FindWorld(
        GeneratedSystemCatalogue[] catalogues, PlanetaryEnvironmentClass targetClass)
    {
        foreach (var cat in catalogues)
        {
            var match = cat.Descriptors.Values.FirstOrDefault(d => d.EnvironmentClass == targetClass);
            if (match is not null)
                return (cat, match);
        }
        throw new InvalidOperationException($"No {targetClass} world found in preset.");
    }
}
