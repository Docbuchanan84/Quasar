using System.Collections.Immutable;
using Quasar.Simulation;

namespace Quasar.Simulation.Tests;

public sealed class PlanetarySpatialHierarchyTests
{
    private static readonly BodyReferenceShape EarthShape =
        new(6_378.137, 6_356.752, ReferenceSurfaceKind.SolidSurface, DatumId: "test-wgs84");

    private static readonly double EarthRadiusKm =
        Math.Sqrt(EarthShape.EquatorialRadiusKm * EarthShape.PolarRadiusKm);

    [Theory]
    [InlineData(0, 12)]   // Small-N linear fast path (<= 48)
    [InlineData(0, 64)]   // Just above default threshold
    [InlineData(0, 500)]  // Uniform hierarchical
    [InlineData(1, 500)]  // Clustered around poles, antimeridian, seams
    [InlineData(2, 400)]  // Heavily overlapping cluster
    [InlineData(3, 500)]  // Multi-scale (tanks + 800 km weather/biome systems)
    public void TreeMatchesBruteForceReferenceAcrossAllQueryTypesAndDistributions(int distributionKind, int count)
    {
        var entries = GenerateEntries(EarthShape, count, distributionKind, seed: 1000 + distributionKind * 97 + count);
        var tree = PlanetarySpatialTree.Create(EarthShape, entries);

        Assert.Equal(count, tree.Count);
        Assert.Equal(count > PlanetarySpatialTree.DefaultLinearThreshold, tree.IsTreeMaterialized);

        var rng = new Random(9001 + distributionKind * 31 + count);
        for (var q = 0; q < 60; q++)
        {
            GeodeticPosition pt;
            double? minH = null;
            double? maxH = null;
            if (q % 3 == 0)
            {
                var target = entries[rng.Next(entries.Length)].Region;
                pt = new(double.DegreesToRadians(target.CenterLatitudeDegrees),
                    double.DegreesToRadians(target.CenterLongitudeDegrees),
                    target.CenterHeightKm);
                if (q % 6 == 0)
                {
                    minH = target.BottomHeightKm - 0.5;
                    maxH = target.TopHeightKm + 0.5;
                }
            }
            else if (q % 9 == 1)
            {
                pt = new(Math.PI / 2 * (q % 2 == 0 ? 1 : -1), (rng.NextDouble() * 2 - 1) * Math.PI, 0);
            }
            else if (q % 9 == 2)
            {
                pt = new((rng.NextDouble() - 0.5) * Math.PI * 0.9, Math.PI - 1e-4, 0);
            }
            else
            {
                pt = new(Math.Asin(2 * rng.NextDouble() - 1), (rng.NextDouble() * 2 - 1) * Math.PI, rng.NextDouble() * 12 - 3);
            }

            // 1. Point query (2D and 3D)
            AssertSameIds(
                PlanetarySpatialIndex.QueryPoint(entries, EarthRadiusKm, pt, checkVertical: false).Select(e => e.EntityId),
                tree.QueryPoint(pt, checkVertical: false).Select(e => e.EntityId));
            AssertSameIds(
                PlanetarySpatialIndex.QueryPoint(entries, EarthRadiusKm, pt, checkVertical: true).Select(e => e.EntityId),
                tree.QueryPoint(pt, checkVertical: true).Select(e => e.EntityId));

            // 2. Radius query (small 5 km, medium 150 km, large 2500 km)
            var searchRadiusKm = (q % 3) switch { 0 => 5.0, 1 => 150.0, _ => 2_500.0 };
            AssertSameIds(
                PlanetarySpatialIndex.QueryRadiusKm(entries, EarthRadiusKm, pt, searchRadiusKm, minH, maxH).Select(e => e.EntityId),
                tree.QueryRadiusKm(pt, searchRadiusKm, minH, maxH).Select(e => e.EntityId));

            // 3. Footprint (2D OBB), Volume (3D OBB), and Combined FindOverlaps
            var probeRegion = PlanetarySpatialIndex.RegionForEntity(
                EarthShape, PlanetaryEntityKind.SurfaceFacility, pt, rng.NextDouble() * Math.Tau,
                new(600, 400, 50));
            var excludeId = q % 4 == 0 ? entries[q % entries.Length].EntityId : null;

            AssertSameIds(
                PlanetarySpatialIndex.QueryFootprint(entries, EarthRadiusKm, probeRegion, excludeId).Select(e => e.EntityId),
                tree.QueryFootprint(probeRegion, excludeId).Select(e => e.EntityId));
            AssertSameIds(
                PlanetarySpatialIndex.QueryVolume(entries, EarthRadiusKm, probeRegion, excludeId).Select(e => e.EntityId),
                tree.QueryVolume(probeRegion, excludeId).Select(e => e.EntityId));

            var (ref2d, ref3d) = PlanetarySpatialIndex.FindOverlaps(entries, EarthRadiusKm, probeRegion, excludeId);
            var (act2d, act3d) = tree.FindOverlaps(probeRegion, excludeId);
            AssertSameIds(ref2d, act2d);
            AssertSameIds(ref3d, act3d);

            // Verify deterministic Ordinal sort order on ImmutableArray returns
            Assert.True(act2d.SequenceEqual(act2d.OrderBy(id => id, StringComparer.Ordinal)));
            Assert.True(act3d.SequenceEqual(act3d.OrderBy(id => id, StringComparer.Ordinal)));

            // 4. True 3D spherical volume query in body-fixed ECEF km
            var sphereRadiusKm = (q % 3) switch { 0 => 2.0, 1 => 80.0, _ => 600.0 };
            AssertSameIds(
                PlanetarySpatialIndex.QuerySphericalVolumeKm(entries, EarthShape, pt, sphereRadiusKm).Select(e => e.EntityId),
                tree.QuerySphericalVolumeKm(EarthShape, pt, sphereRadiusKm).Select(e => e.EntityId));
        }
    }

    [Fact]
    public void HandlesPolesAntimeridianCubeSeamsAndOblateMoonsWithoutFalseNegatives()
    {
        var oblateMoon = new BodyReferenceShape(220.0, 165.0, ReferenceSurfaceKind.SolidSurface, DatumId: "oblate-moon");
        var radiusKm = Math.Sqrt(oblateMoon.EquatorialRadiusKm * oblateMoon.PolarRadiusKm);
        var entries = new List<PlanetarySpatialEntry>();

        // Entities bracketing the antimeridian ±180°, North/South poles, and cubed-sphere face seams (±45°, ±135°, ±35.264°)
        var specialSites = new (double LatDeg, double LonDeg, double HeightKm)[]
        {
            (89.98, 0.0, 0.0),
            (89.98, 180.0, 0.0),
            (89.99, -90.0, -0.5),
            (-89.98, 45.0, 2.0),
            (-89.99, -135.0, 0.0),
            (0.0, 179.95, 0.0),
            (0.0, -179.95, 0.0),
            (35.264, 45.0, 0.0),
            (35.264, -135.0, -2.0),
            (-35.264, -45.0, 12.0),
            (0.0, 45.0, 0.0),
            (0.0, -45.0, 0.0),
            (0.0, 135.0, 0.0),
            (0.0, -135.0, 0.0),
        };

        var id = 0;
        foreach (var (latDeg, lonDeg, hKm) in specialSites)
        {
            // Place 5 entities around each special coordinate so we exceed small-N threshold and split across seams
            for (var k = 0; k < 5; k++)
            {
                var pt = PlanetaryCoordinates.Normalize(new(
                    double.DegreesToRadians(Math.Clamp(latDeg + (k - 2) * 0.005, -89.999, 89.999)),
                    double.DegreesToRadians(lonDeg + (k - 2) * 0.01),
                    hKm));
                var kind = (k % 3) switch
                {
                    0 => PlanetaryEntityKind.SurfaceFacility,
                    1 => PlanetaryEntityKind.SubterraneanFacility,
                    _ => PlanetaryEntityKind.AtmosphericVehicle,
                };
                var dims = new PlanetaryDimensions(500 + k * 200, 400 + k * 150, 40);
                var region = PlanetarySpatialIndex.RegionForEntity(oblateMoon, kind, pt, k * 0.6, dims);
                entries.Add(new($"edge-{id++}", kind, region));
            }
        }

        // Force hierarchical tree even at low threshold to exercise face-root & seam traversal directly
        var tree = PlanetarySpatialTree.Create(oblateMoon, entries, linearThreshold: 8);
        Assert.True(tree.IsTreeMaterialized);
        Assert.Equal(6, tree.GetStats().PopulatedFaces);

        foreach (var (latDeg, lonDeg, hKm) in specialSites)
        {
            var probe = PlanetaryCoordinates.Normalize(new(double.DegreesToRadians(latDeg), double.DegreesToRadians(lonDeg), hKm));
            AssertSameIds(
                PlanetarySpatialIndex.QueryRadiusKm(entries, radiusKm, probe, 5.0).Select(e => e.EntityId),
                tree.QueryRadiusKm(probe, 5.0).Select(e => e.EntityId));
            AssertSameIds(
                PlanetarySpatialIndex.QuerySphericalVolumeKm(entries, oblateMoon, probe, 6.0).Select(e => e.EntityId),
                tree.QuerySphericalVolumeKm(oblateMoon, probe, 6.0).Select(e => e.EntityId));
            AssertSameIds(
                PlanetarySpatialIndex.QueryPoint(entries, radiusKm, probe, checkVertical: false).Select(e => e.EntityId),
                tree.QueryPoint(probe, checkVertical: false).Select(e => e.EntityId));
        }

        // Verify antimeridian crossing specifically catches both +179.95° and -179.95°
        var seamProbe = new GeodeticPosition(0, Math.PI, 0);
        var seamHits = tree.QueryRadiusKm(seamProbe, 2.0);
        Assert.Contains(seamHits, e => e.Region.CenterLongitudeDegrees > 179.0);
        Assert.Contains(seamHits, e => e.Region.CenterLongitudeDegrees < -179.0);
    }

    [Fact]
    public void AdaptiveVerticalSplittingIsolatesSubterraneanAquaticSurfaceAndAtmosphericLayers()
    {
        var entries = new List<PlanetarySpatialEntry>();
        var baseLat = double.DegreesToRadians(28.5);
        var baseLon = double.DegreesToRadians(-80.6);

        // Stack 120 entities tightly horizontally across 4 distinct vertical domains
        for (var i = 0; i < 120; i++)
        {
            var (kind, heightKm) = (i % 4) switch
            {
                0 => (PlanetaryEntityKind.SubterraneanFacility, -1.5 - (i / 4) * 0.1),
                1 => (PlanetaryEntityKind.Submarine, -0.08 - (i / 4) * 0.01),
                2 => (PlanetaryEntityKind.SurfaceFacility, 0.01),
                _ => (PlanetaryEntityKind.AtmosphericVehicle, 5.0 + (i / 4) * 0.5),
            };
            var loc = new GeodeticPosition(baseLat + (i % 5) * 1e-7, baseLon + (i % 7) * 1e-7, heightKm);
            var region = PlanetarySpatialIndex.RegionForEntity(EarthShape, kind, loc, 0,
                PlanetaryEntityArchetypes.Get(kind).DefaultDimensions);
            entries.Add(new($"layer-{i}", kind, region));
        }

        var tree = PlanetarySpatialTree.Create(EarthShape, entries, linearThreshold: 16);
        var stats = tree.GetStats();
        Assert.True(stats.IsTreeMaterialized);
        Assert.Equal(1, stats.PopulatedFaces); // Only 1 cube face materialized — empty faces stay unallocated!
        Assert.True(stats.MaxDepth >= 4);

        var center = new GeodeticPosition(baseLat, baseLon, 0);
        var deepHits = tree.QueryRadiusKm(center, 2.0, minHeightKm: -5.0, maxHeightKm: -1.2);
        var subHits = tree.QueryRadiusKm(center, 2.0, minHeightKm: -0.5, maxHeightKm: -0.05);
        var surfaceHits = tree.QueryRadiusKm(center, 2.0, minHeightKm: -0.01, maxHeightKm: 0.1);
        var airHits = tree.QueryRadiusKm(center, 2.0, minHeightKm: 4.5, maxHeightKm: 25.0);

        Assert.Equal(30, deepHits.Length);
        Assert.Equal(30, subHits.Length);
        Assert.Equal(30, surfaceHits.Length);
        Assert.Equal(30, airHits.Length);
        Assert.All(deepHits, e => Assert.Equal(PlanetaryEntityKind.SubterraneanFacility, e.Kind));
        Assert.All(subHits, e => Assert.Equal(PlanetaryEntityKind.Submarine, e.Kind));
        Assert.All(surfaceHits, e => Assert.Equal(PlanetaryEntityKind.SurfaceFacility, e.Kind));
        Assert.All(airHits, e => Assert.Equal(PlanetaryEntityKind.AtmosphericVehicle, e.Kind));

        AssertSameIds(
            PlanetarySpatialIndex.QueryRadiusKm(entries, EarthRadiusKm, center, 2.0, -5.0, -1.2).Select(e => e.EntityId),
            deepHits.Select(e => e.EntityId));
        AssertSameIds(
            PlanetarySpatialIndex.QueryRadiusKm(entries, EarthRadiusKm, center, 2.0, 4.5, 25.0).Select(e => e.EntityId),
            airHits.Select(e => e.EntityId));
    }

    [Fact]
    public void SupportsDynamicRelocationResizingRemovalIdenticalClustersAndRebuildLifecycle()
    {
        var entries = GenerateEntries(EarthShape, 300, distributionKind: 0, seed: 4242).ToDictionary(e => e.EntityId, StringComparer.Ordinal);
        var tree = PlanetarySpatialTree.Create(EarthShape, entries.Values, linearThreshold: 32);
        Assert.True(tree.IsTreeMaterialized);

        var rng = new Random(7777);

        // 1. Relocate 150 entities (mix of tiny in-cell moves, cross-face teleports, and altitude jumps)
        var ids = entries.Keys.ToArray();
        for (var i = 0; i < 150; i++)
        {
            var id = ids[i];
            var cur = entries[id];
            GeodeticPosition nextLoc;
            PlanetaryDimensions nextDims = new(cur.Region.LengthMetres, cur.Region.WidthMetres, cur.Region.HeightMetres);

            if (i < 60)
            {
                // Tiny in-cell movement
                nextLoc = PlanetaryCoordinates.Normalize(new(
                    double.DegreesToRadians(Math.Clamp(cur.Region.CenterLatitudeDegrees + 0.0005, -89.9, 89.9)),
                    double.DegreesToRadians(cur.Region.CenterLongitudeDegrees + 0.0005),
                    cur.Region.CenterHeightKm));
            }
            else if (i < 110)
            {
                // Cross-face / antimeridian relocation + altitude change
                nextLoc = PlanetaryCoordinates.Normalize(new(
                    Math.Asin(2 * rng.NextDouble() - 1),
                    (rng.NextDouble() * 2 - 1) * Math.PI,
                    rng.NextDouble() * 20 - 5));
            }
            else
            {
                // Significant resize (growing excavation / storm front from small to 200 km and shrinking back)
                nextLoc = PlanetaryCoordinates.Normalize(new(
                    double.DegreesToRadians(cur.Region.CenterLatitudeDegrees),
                    double.DegreesToRadians(cur.Region.CenterLongitudeDegrees),
                    cur.Region.CenterHeightKm));
                nextDims = i % 2 == 0 ? new(220_000, 180_000, 8_000) : new(20, 20, 4);
            }

            var updated = cur with { Region = PlanetarySpatialIndex.RegionForEntity(EarthShape, cur.Kind, nextLoc, i * 0.2, nextDims) };
            entries[id] = updated;
            tree.Upsert(updated);
        }

        // 2. Remove 100 entities
        for (var i = 150; i < 250; i++)
        {
            Assert.True(tree.Remove(ids[i]));
            Assert.False(tree.Remove(ids[i]));
            entries.Remove(ids[i]);
        }

        // 3. Insert 40 identical-coordinate entities to verify unsplittable-leaf protection
        var sameLoc = new GeodeticPosition(0.3, -1.1, 0.2);
        var sameRegion = PlanetarySpatialIndex.RegionForEntity(EarthShape, PlanetaryEntityKind.TankCompany, sameLoc, 0,
            PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.TankCompany).DefaultDimensions);
        for (var i = 0; i < 40; i++)
        {
            var e = new PlanetarySpatialEntry($"same-{i}", PlanetaryEntityKind.TankCompany, sameRegion);
            entries[e.EntityId] = e;
            tree.Upsert(e);
        }

        // Verify accuracy before and after RefitBounds() and Rebuild()
        VerifySampleQueriesAgainstDictionary(tree, entries, seed: 11);
        tree.RefitBounds();
        Assert.Equal(0, tree.GetStats().StaleBoundUpdates);
        VerifySampleQueriesAgainstDictionary(tree, entries, seed: 12);
        tree.Rebuild();
        Assert.Equal(1, tree.GetStats().RebuildCount);
        VerifySampleQueriesAgainstDictionary(tree, entries, seed: 13);

        // 4. Remove down below linearThreshold and verify Rebuild() demotes cleanly back to 0 nodes
        foreach (var id in entries.Keys.Skip(20).ToArray())
        {
            Assert.True(tree.Remove(id));
            entries.Remove(id);
        }
        tree.Rebuild();
        Assert.False(tree.IsTreeMaterialized);
        Assert.Equal(0, tree.GetStats().NodeCount);
        Assert.Equal(entries.Count, tree.Count);
        VerifySampleQueriesAgainstDictionary(tree, entries, seed: 14);

        // 5. Clear resets completely
        tree.Clear();
        Assert.Equal(0, tree.Count);
        Assert.False(tree.IsTreeMaterialized);
        Assert.Empty(tree.QueryRadiusKm(new(0, 0, 0), 20_000));
    }

    [Fact]
    public void SupportsConcurrentLockFreeReadersWithDeterministicResultsAndZeroQueryAllocations()
    {
        var entries = GenerateEntries(EarthShape, 1_500, distributionKind: 3, seed: 8888);
        var tree = PlanetarySpatialTree.Create(EarthShape, entries);

        var probes = Enumerable.Range(0, 40).Select(i =>
        {
            var r = entries[i * 37 % entries.Length].Region;
            var pt = new GeodeticPosition(double.DegreesToRadians(r.CenterLatitudeDegrees),
                double.DegreesToRadians(r.CenterLongitudeDegrees), r.CenterHeightKm);
            return (Point: pt, Region: r);
        }).ToArray();

        // Capture authoritative single-threaded reference answers
        var expectedRadius = probes.Select(p => tree.QueryRadiusKm(p.Point, 100.0).Select(e => e.EntityId).ToArray()).ToArray();
        var expectedOverlaps = probes.Select(p => tree.FindOverlaps(p.Region).Overlaps2d.ToArray()).ToArray();

        // Execute 8 parallel threads querying the same PlanetarySpatialTree concurrently without external locks
        Parallel.For(0, 8 * 250, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var idx = i % probes.Length;
            var actualRadius = tree.QueryRadiusKm(probes[idx].Point, 100.0).Select(e => e.EntityId).ToArray();
            var actualOverlaps = tree.FindOverlaps(probes[idx].Region).Overlaps2d.ToArray();
            Assert.Equal(expectedRadius[idx], actualRadius);
            Assert.Equal(expectedOverlaps[idx], actualOverlaps);
        });

        // Verify zero-allocation buffer-reusing hot query path
        var entryBuf = new List<PlanetarySpatialEntry>(256);
        var o2 = new List<string>(64);
        var o3 = new List<string>(64);

        // Warmup so List capacities are established
        for (var i = 0; i < probes.Length; i++)
        {
            entryBuf.Clear();
            tree.QueryPoint(probes[i].Point, true, entryBuf);
            entryBuf.Clear();
            tree.QueryRadiusKm(probes[i].Point, 25.0, null, null, entryBuf);
            entryBuf.Clear();
            tree.QueryFootprint(probes[i].Region, null, entryBuf);
            entryBuf.Clear();
            tree.QueryVolume(probes[i].Region, null, entryBuf);
            o2.Clear();
            o3.Clear();
            tree.FindOverlaps(probes[i].Region, null, o2, o3);
        }

        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var rep = 0; rep < 5; rep++)
        {
            for (var i = 0; i < probes.Length; i++)
            {
                entryBuf.Clear();
                tree.QueryPoint(probes[i].Point, true, entryBuf);
                entryBuf.Clear();
                tree.QueryRadiusKm(probes[i].Point, 25.0, null, null, entryBuf);
                entryBuf.Clear();
                tree.QueryFootprint(probes[i].Region, null, entryBuf);
                entryBuf.Clear();
                tree.QueryVolume(probes[i].Region, null, entryBuf);
                o2.Clear();
                o3.Clear();
                tree.FindOverlaps(probes[i].Region, null, o2, o3);
            }
        }
        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        Assert.Equal(0L, allocatedBytes);
    }

    [Fact]
    public void SharedPlanetaryGridTopologyReducesBackboneMemoryAndBridgesBackboneCellQueries()
    {
        var manifest = UniversePresets.CreateManifest(new("0123456789abcdef0123456789abcdef"), UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);

        var solidDescriptors = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 300).Items
            .Where(s => !s.IsAuthored)
            .SelectMany(s => builder.Build(s).Descriptors.Values)
            .Where(d => d.Family is PlanetFormationFamily.Terrestrial or PlanetFormationFamily.SuperEarth or PlanetFormationFamily.IceWorld)
            .Take(2)
            .ToArray();

        Assert.Equal(2, solidDescriptors.Length);
        var b1 = PlanetaryBackboneBuilder.Build(manifest, solidDescriptors[0], BackboneTopologyKind.CubedSphere, 32);
        var b2 = PlanetaryBackboneBuilder.Build(manifest, solidDescriptors[1], BackboneTopologyKind.CubedSphere, 32);

        // Immutable cubed-sphere topology (directions + 4-neighbor adjacency) is shared across planets!
        Assert.Same(b1.GridTopology, b2.GridTopology);
        // Retained per-planet memory no longer includes the 96 KiB neighbor array
        Assert.True(b1.EstimatedRetainedBytes < 180 * 1024, $"Expected <180 KiB per-planet backbone, got {b1.EstimatedRetainedBytes} B.");

        // Place entities inside and near a specific backbone cell and query via QueryBackboneCell
        var entries = GenerateEntries(EarthShape, 300, distributionKind: 0, seed: 555);
        var targetCellIdx = b1.CellIndexAt(new(0.25, -0.8, 0));
        var n = b1.Resolution;
        var face = targetCellIdx / (n * n);
        var rem = targetCellIdx - face * n * n;
        var cellJ = rem / n;
        var cellI = rem % n;
        var cellCenter = b1.CellCenterGeodetic(targetCellIdx) with { HeightKm = 0.1 };

        var insideEntity = new PlanetarySpatialEntry("cell-center-entity", PlanetaryEntityKind.SurfaceFacility,
            PlanetarySpatialIndex.RegionForEntity(EarthShape, PlanetaryEntityKind.SurfaceFacility, cellCenter, 0, new(420, 320, 36)));
        var deepEntity = new PlanetarySpatialEntry("cell-deep-entity", PlanetaryEntityKind.SubterraneanFacility,
            PlanetarySpatialIndex.RegionForEntity(EarthShape, PlanetaryEntityKind.SubterraneanFacility, cellCenter with { HeightKm = -2.0 }, 0, new(360, 280, 28), 2_000));

        var tree = PlanetarySpatialTree.Create(EarthShape, entries.Append(insideEntity).Append(deepEntity));
        var allInCell = tree.QueryBackboneCell(face, n, cellI, cellJ);
        var surfaceOnlyInCell = tree.QueryBackboneCell(face, n, cellI, cellJ, minHeightKm: -0.2, maxHeightKm: 1.0);

        Assert.Contains(allInCell, e => e.EntityId == "cell-center-entity");
        Assert.Contains(allInCell, e => e.EntityId == "cell-deep-entity");
        Assert.Contains(surfaceOnlyInCell, e => e.EntityId == "cell-center-entity");
        Assert.DoesNotContain(surfaceOnlyInCell, e => e.EntityId == "cell-deep-entity");
    }

    [Fact]
    public void SeededCampaignAndSystemLabIntegrateHierarchicalIndexAcrossStationaryMovingAndSaveRestore()
    {
        // 1. SeededCampaign sparse lazy index + save/restore compatibility
        var manifest = UniversePresets.CreateManifest(new("0123456789abcdef0123456789abcdef"), UniversePresets.DevMedium);
        var campaign = SeededCampaign.Create(manifest);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);

        var targetSummary = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 300).Items
            .Where(s => !s.IsAuthored)
            .First(s => builder.Build(s).Descriptors.Values.Any(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial));
        var cat = campaign.InspectSystem(targetSummary);
        var wetDesc = cat.Descriptors.Values.First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial);
        var world = campaign.InspectBodyGeography(targetSummary, wetDesc.LocalId);
        var backbone = campaign.Backbones.GetOrBuild(manifest, wetDesc);

        // Untouched body materializes zero spatial index state
        Assert.Null(campaign.GetPlanetarySpatialIndexStats(targetSummary.Id, wetDesc.LocalId));

        GeodeticPosition? landPt = null;
        for (var i = 0; i < backbone.CellCount; i++)
        {
            var pt = backbone.CellCenterGeodetic(i) with { HeightKm = 0 };
            if (PlanetaryEnvironment.At(world, pt).Water.Coverage == PlanetaryWaterCoverage.Dry)
            {
                landPt = pt;
                break;
            }
        }
        Assert.NotNull(landPt);

        var placedFac = campaign.PlacePlanetaryEntity(targetSummary.Id, wetDesc.LocalId, world,
            PlanetaryEntityKind.SurfaceFacility, landPt.Value, 0, null, "HQ");
        var placedBunker = campaign.PlacePlanetaryEntity(targetSummary.Id, wetDesc.LocalId, world,
            PlanetaryEntityKind.SubterraneanFacility, landPt.Value, 0, 120, "Vault");

        var eval = campaign.ValidatePlanetaryPlacement(targetSummary.Id, wetDesc.LocalId, world,
            PlanetaryEntityKind.TankCompany, landPt.Value, 0);
        Assert.True(eval.IsValid);
        Assert.Contains(placedFac.Id, eval.Overlapping2dEntityIds);
        Assert.Contains(placedFac.Id, eval.Overlapping3dEntityIds);
        Assert.Contains(placedBunker.Id, eval.Overlapping2dEntityIds);
        Assert.DoesNotContain(placedBunker.Id, eval.Overlapping3dEntityIds);

        // Round-trip save & restore preserves identical hierarchical overlap results
        var restored = SeededCampaign.Restore(campaign.Save());
        var restoredWorld = restored.InspectBodyGeography(targetSummary, wetDesc.LocalId);
        var restoredEval = restored.ValidatePlanetaryPlacement(targetSummary.Id, wetDesc.LocalId, restoredWorld,
            PlanetaryEntityKind.TankCompany, landPt.Value, 0);
        Assert.Equal<string>(eval.Overlapping2dEntityIds, restoredEval.Overlapping2dEntityIds);
        Assert.Equal<string>(eval.Overlapping3dEntityIds, restoredEval.Overlapping3dEntityIds);

        // Removing all entities releases the per-body spatial index cleanly
        Assert.True(restored.RemovePlanetaryEntity(targetSummary.Id, wetDesc.LocalId, placedFac.Id));
        Assert.True(restored.RemovePlanetaryEntity(targetSummary.Id, wetDesc.LocalId, placedBunker.Id));
        Assert.Null(restored.GetPlanetarySpatialIndexStats(targetSummary.Id, wetDesc.LocalId));

        // 2. SystemLab stationary + moving fixture spatial index synchronization across clock ticks
        var lab = new SystemLab();
        var startPt = new GeodeticPosition(0.1, 0.1, 0);
        var destPt = new GeodeticPosition(0.1, 0.15, 0);
        var stationaryId = lab.PlacePlanetaryEntity("planet-earth", PlanetaryEntityKind.Installation, destPt, 0);
        var roverId = lab.PlacePlanetaryEntity("planet-earth", PlanetaryEntityKind.GroundVehicle, startPt, 0);
        lab.OrderPlanetaryMovement("planet-earth", roverId, destPt.LatitudeRadians, destPt.LongitudeRadians, 0.5);

        // At t=0 rover is far from destination installation
        var tree0 = lab.GetPlanetarySpatialIndex("planet-earth", lab.ElapsedTicks)!;
        var hitsAtDest0 = tree0.QueryRadiusKm(destPt, 1.0);
        Assert.Contains(hitsAtDest0, e => e.EntityId == stationaryId);
        Assert.DoesNotContain(hitsAtDest0, e => e.EntityId == roverId);

        // Advance until rover arrives at destPt — index automatically relocates moving rover without rebuilding stationary installation!
        lab.Advance(TimeSpan.FromHours(1));
        var treeLater = lab.GetPlanetarySpatialIndex("planet-earth", lab.ElapsedTicks)!;
        var hitsAtDestLater = treeLater.QueryRadiusKm(destPt, 1.0);
        Assert.Contains(hitsAtDestLater, e => e.EntityId == stationaryId);
        Assert.Contains(hitsAtDestLater, e => e.EntityId == roverId);
    }

    private static void VerifySampleQueriesAgainstDictionary(
        PlanetarySpatialTree tree,
        Dictionary<string, PlanetarySpatialEntry> entries,
        int seed)
    {
        var all = entries.Values.ToArray();
        var rng = new Random(seed);
        for (var q = 0; q < 30; q++)
        {
            var e = all[rng.Next(all.Length)];
            var pt = new GeodeticPosition(
                double.DegreesToRadians(e.Region.CenterLatitudeDegrees),
                double.DegreesToRadians(e.Region.CenterLongitudeDegrees),
                e.Region.CenterHeightKm);

            AssertSameIds(
                PlanetarySpatialIndex.QueryPoint(all, EarthRadiusKm, pt, checkVertical: true).Select(x => x.EntityId),
                tree.QueryPoint(pt, checkVertical: true).Select(x => x.EntityId));
            AssertSameIds(
                PlanetarySpatialIndex.QueryRadiusKm(all, EarthRadiusKm, pt, 100.0).Select(x => x.EntityId),
                tree.QueryRadiusKm(pt, 100.0).Select(x => x.EntityId));

            var (r2, r3) = PlanetarySpatialIndex.FindOverlaps(all, EarthRadiusKm, e.Region, e.EntityId);
            var (a2, a3) = tree.FindOverlaps(e.Region, e.EntityId);
            AssertSameIds(r2, a2);
            AssertSameIds(r3, a3);
        }
    }

    private static void AssertSameIds(IEnumerable<string> expected, IEnumerable<string> actual)
    {
        var expSet = new HashSet<string>(expected, StringComparer.Ordinal);
        var actSet = new HashSet<string>(actual, StringComparer.Ordinal);
        Assert.True(expSet.SetEquals(actSet),
            $"Spatial query mismatch: expected [{string.Join(", ", expSet.Order())}], actual [{string.Join(", ", actSet.Order())}].");
    }

    private static PlanetarySpatialEntry[] GenerateEntries(BodyReferenceShape shape, int count, int distributionKind, int seed)
    {
        var rng = new Random(seed);
        var entries = new PlanetarySpatialEntry[count];
        var kinds = new[]
        {
            PlanetaryEntityKind.TankCompany,
            PlanetaryEntityKind.NavalShip,
            PlanetaryEntityKind.Submarine,
            PlanetaryEntityKind.SurfaceFacility,
            PlanetaryEntityKind.SubterraneanFacility,
            PlanetaryEntityKind.AtmosphericVehicle,
        };
        var clusters = new (double Lat, double Lon)[]
        {
            (0.55, -1.9), (0.85, 0.2), (-0.4, 2.5),
            (1.568, 0.0), (0.05, Math.PI - 0.002), (-1.568, -1.0),
        };

        for (var i = 0; i < count; i++)
        {
            var kind = kinds[i % kinds.Length];
            var dims = PlanetaryEntityArchetypes.Get(kind).DefaultDimensions;
            double lat, lon;
            switch (distributionKind)
            {
                case 0: // Uniform
                    lat = Math.Asin(2.0 * rng.NextDouble() - 1.0);
                    lon = (rng.NextDouble() * 2.0 - 1.0) * Math.PI;
                    break;
                case 1: // Clustered
                    var c = clusters[i % clusters.Length];
                    lat = Math.Clamp(c.Lat + (rng.NextDouble() - 0.5) * 0.04, -Math.PI * 0.4999, Math.PI * 0.4999);
                    lon = c.Lon + (rng.NextDouble() - 0.5) * 0.04;
                    break;
                case 2: // Overlapping
                    var oc = clusters[i % 2];
                    lat = Math.Clamp(oc.Lat + (rng.NextDouble() - 0.5) * 0.0006, -Math.PI * 0.4999, Math.PI * 0.4999);
                    lon = oc.Lon + (rng.NextDouble() - 0.5) * 0.0006;
                    break;
                default: // Multi-scale dispersed (small units + huge regional weather/biome/excavation volumes)
                    lat = Math.Asin(2.0 * rng.NextDouble() - 1.0);
                    lon = (rng.NextDouble() * 2.0 - 1.0) * Math.PI;
                    if (i % 40 == 0)
                        dims = new(250_000 + rng.NextDouble() * 600_000, 200_000 + rng.NextDouble() * 400_000, 14_000);
                    else if (i % 10 == 0)
                        dims = new(15_000 + rng.NextDouble() * 45_000, 12_000 + rng.NextDouble() * 30_000, 600);
                    break;
            }

            var hKm = kind switch
            {
                PlanetaryEntityKind.SubterraneanFacility => -(0.05 + rng.NextDouble() * 4.0),
                PlanetaryEntityKind.Submarine => -(0.03 + rng.NextDouble() * 2.5),
                PlanetaryEntityKind.AtmosphericVehicle => 1.0 + rng.NextDouble() * 25.0,
                _ => rng.NextDouble() * 1.5,
            };

            var loc = PlanetaryCoordinates.Normalize(new(lat, lon, hKm));
            entries[i] = new($"ent-{i}", kind, PlanetarySpatialIndex.RegionForEntity(shape, kind, loc, rng.NextDouble() * Math.Tau, dims));
        }

        return entries;
    }
}
