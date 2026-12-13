using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Quasar.Simulation.Tests;

public sealed class PlanetaryGeographyTests
{
    private const string Mars = "planet-mars";
    private const string MarsPack = "mars-mola16-v1";
    private static readonly GeodeticPosition SurveyPost = Degrees(22.5, -112.5);
    private static readonly GeodeticPosition BetweenPosts = Degrees(12.25, -105.75);

    [Fact]
    public void IdenticalShowcaseCoordinatesSurviveOrderReloadAndCheckpoint()
    {
        var lab = new SystemLab();
        var world = lab.Geography.Resolve(PlanetaryGeography.ShowcaseId);
        var points = new[] { Degrees(19.56, 33.5), Degrees(0, 180), Degrees(-32.75, 110.126), Degrees(90, 18), Degrees(90, -125) };
        var expected = points.Select(point => world.SampleSurface(point)).ToArray();
        Assert.All(expected, point => Assert.Equal(GeographyEvidence.Synthetic, point.Evidence));
        Assert.Equal(expected[^1], expected[^2]);
        Assert.Equal(expected[1], world.SampleSurface(Degrees(0, -180)));

        var saved = SimulationStateJson.Deserialize(SimulationStateJson.Serialize(lab.ExportState()));
        var reopened = SystemLab.RestoreState(saved).Geography.Resolve(PlanetaryGeography.ShowcaseId);
        Assert.Equal(expected.Reverse(), points.Reverse().Select(point => reopened.SampleSurface(point)));
        Assert.Equal(expected.Select((point, index) => (point, index)),
            points.AsParallel().AsOrdered().Select((point, index) => (reopened.SampleSurface(point), index)));
        Assert.Equal(world.Describe().Version, reopened.Describe().Version);
    }

    [Fact]
    public void ShowcaseRiverConnectsLakeAndOceanWithShallowDownstreamFlow()
    {
        var world = new SystemLab().Geography.Resolve(PlanetaryGeography.ShowcaseId);
        var estuary = OnChannel(-0.4);
        var lower = OnChannel(-0.36);
        var upper = OnChannel(0.37);
        Assert.Equal(PlanetaryWaterCoverage.Ocean, estuary.Coverage);
        Assert.Equal(PlanetaryWaterCoverage.River, lower.Coverage);
        Assert.Equal(PlanetaryWaterCoverage.River, upper.Coverage);
        Assert.InRange(lower.LiquidDepthKm!.Value, 0.007, 0.009);
        Assert.InRange(upper.LiquidDepthKm!.Value, 0.007, 0.009);
        Assert.Equal(0.8, upper.LiquidSurfaceHeightKm);
        Assert.True(lower.LiquidSurfaceHeightKm < upper.LiquidSurfaceHeightKm);

        PlanetaryWaterSample OnChannel(double latitude)
        {
            var point = new GeodeticPosition(latitude, 0.35 + 0.16 * Math.Sin(5 * latitude), 0);
            return PlanetaryHydrology.At(world.Body.Id, point, world.SampleSurface(point));
        }
    }

    [Fact]
    public void SurveyPinsPostDatumAndGeneratedRefinementAcrossColdPacks()
    {
        using var directory = new TestMarsPack();
        var lab = new SystemLab();
        var pack = new PlanetarySurveyPacks(directory.Root);
        Assert.Equal(0, pack.ReservedBlockBytes);
        Assert.False(lab.Geography.Resolve(Mars).Describe().HasTerrain);
        lab.ConfigureGeography(pack);
        var world = lab.Geography.Resolve(Mars);
        Assert.Equal("Test areoid", world.Describe().VerticalDatum);

        var anchor = world.SampleSurface(SurveyPost);
        Assert.Equal(GeographyEvidence.SurveyDerived, anchor.Evidence);
        Assert.Equal(1.08, anchor.NamedElevationKm);
        Assert.Equal(1.38, anchor.EllipsoidHeightKm);
        var detail = world.SampleSurface(BetweenPosts);
        Assert.Equal(GeographyEvidence.SurveyDerived, detail.Evidence);
        Assert.Equal(0.3, (detail.EllipsoidHeightKm - detail.NamedElevationKm)!.Value, 10);
        var coarseMap = world.SampleSurface(BetweenPosts, displaySpacingKm: 50);
        Assert.Equal(detail, coarseMap);
        Assert.Equal(world.SampleSurface(Degrees(0, 180)), world.SampleSurface(Degrees(0, -180)));
        Assert.Equal(world.SampleSurface(Degrees(90, 18)), world.SampleSurface(Degrees(90, -125)));

        var state = lab.ExportState();
        Assert.Equal(directory.ContentHash, state.Geography.Single(entry => entry.BodyId == Mars).SurveyContentHash);
        var reloaded = SystemLab.RestoreState(state);
        Assert.False(reloaded.Geography.Resolve(Mars).Describe().HasTerrain);
        Assert.Equal(GeographyEvidence.Unavailable, reloaded.Geography.Resolve(Mars).SampleSurface(SurveyPost).Evidence);
        reloaded.ConfigureGeography(new(directory.Root));
        Assert.Equal(anchor, reloaded.Geography.Resolve(Mars).SampleSurface(SurveyPost));
        Assert.Equal(detail, reloaded.Geography.Resolve(Mars).SampleSurface(BetweenPosts));
        Assert.True(pack.ReservedBlockBytes > 0);

        directory.UpdateManifest("A separately built survey pack");
        reloaded.ConfigureGeography(new(directory.Root));
        Assert.False(reloaded.Geography.Resolve(Mars).Describe().HasTerrain);

        directory.UpdateManifest("Test surveyed DEM");
        directory.CorruptManifest();
        var corrupt = new SystemLab();
        corrupt.ConfigureGeography(new(directory.Root));
        Assert.False(corrupt.Geography.Resolve(Mars).Describe().HasTerrain);
    }

    [Fact]
    public void BlockWithWrongBytesAndGiantGroundAreExplicitlyUnavailable()
    {
        using var directory = new TestMarsPack();
        directory.CorruptBlock();
        var lab = new SystemLab();
        lab.ConfigureGeography(new(directory.Root));
        Assert.Equal(GeographyEvidence.Unavailable, lab.Geography.Resolve(Mars).SampleSurface(SurveyPost).Evidence);
        var giant = lab.Geography.Resolve("planet-jupiter");
        var sample = PlanetaryEnvironment.At(giant, default);
        Assert.False(giant.Describe().HasTerrain);
        Assert.Equal(GeographyEvidence.NotApplicable, sample.Surface.Evidence);
        Assert.Equal(100000, sample.Atmosphere.PressurePa);
        Assert.Null(sample.ClearanceKm);
        var referenceQuery = lab.PlanetaryEnvironment.GetSurfaceEnvironment("planet-jupiter", default, 0);
        Assert.Equal(PhysicalAvailability.NotApplicable, referenceQuery.TerrainHeightKm.Availability);
        Assert.Equal(100000, referenceQuery.PressurePa.Observation!.Value);
    }

    [Fact]
    public void TerrainLegReplaysWithoutPacksAndLegacyLegKeepsItsReferenceHeight()
    {
        using var directory = new TestMarsPack();
        var lab = new SystemLab();
        lab.ConfigureGeography(new(directory.Root));
        var world = lab.Geography.Resolve(Mars);
        var start = SystemLab.ResolveTerrainPlacement(world, PlanetaryEntityKind.GroundVehicle, BetweenPosts);
        var rover = lab.PlacePlanetaryEntity(Mars, PlanetaryEntityKind.GroundVehicle, start, 0, terrainRelative: true);
        var legacy = lab.PlacePlanetaryEntity(Mars, PlanetaryEntityKind.GroundVehicle, BetweenPosts, 0);
        var startSample = lab.PlanetaryEntityStateAt(Mars, rover, 0).Entity;
        var destination = Degrees(12.29, -105.6);
        var profile = SystemLab.ResolveTerrainMovement(world, startSample, destination, 0.005, 0);
        Assert.True(profile.Length >= 8);
        Assert.Equal(start.HeightKm, profile[0]);
        Assert.NotEqual(profile[0], profile[^1]);
        lab.OrderPlanetaryMovement(Mars, rover, destination.LatitudeRadians, destination.LongitudeRadians, 0.005, profile);
        lab.OrderPlanetaryMovement(Mars, legacy, destination.LatitudeRadians, destination.LongitudeRadians, 0.005);
        var end = lab.PlanetaryEntityStateAt(Mars, rover, 0).Entity.ArrivalTicks!.Value;
        var ticks = (long)(end * 0.371);
        var moving = lab.PlanetaryEntityStateAt(Mars, rover, ticks);
        Assert.NotEqual(start.HeightKm, moving.Entity.Location.HeightKm);
        Assert.Equal(0, lab.PlanetaryEntityStateAt(Mars, legacy, ticks).Entity.Location.HeightKm);
        var past = lab.PlanetaryEntityStateAt(Mars, rover, ticks - 10000).Entity.BodyFixedState.PositionKm;
        var next = lab.PlanetaryEntityStateAt(Mars, rover, ticks + 10000).Entity.BodyFixedState.PositionKm;
        var derivative = (Vector3d.From(next) - Vector3d.From(past)) / 0.002;
        Assert.InRange((derivative - Vector3d.From(moving.Entity.BodyFixedState.VelocityKmPerSecond)).Length, 0, 1e-8);

        var payload = SimulationStateJson.Serialize(lab.ExportState());
        var restored = SystemLab.RestoreState(SimulationStateJson.Deserialize(payload));
        Assert.False(restored.Geography.Resolve(Mars).Describe().HasTerrain);
        var replayed = restored.PlanetaryEntityStateAt(Mars, rover, ticks);
        Assert.Equal(moving.Entity.Location, replayed.Entity.Location);
        Assert.Equal(moving.Entity.BodyFixedState, replayed.Entity.BodyFixedState);
        Assert.Equal(moving.InertialState, replayed.InertialState);
        Assert.Equal(profile[^1], restored.PlanetaryEntityStateAt(Mars, rover, end + 1).Entity.Location.HeightKm);
        Assert.Equal(payload, SimulationStateJson.Serialize(restored.ExportState()));
    }

    [Fact]
    public void AVersion13ReferenceFixtureAndOrbitsAreRestoredAtIdenticalPositions()
    {
        var lab = new SystemLab();
        var rover = lab.PlacePlanetaryEntity(Mars, PlanetaryEntityKind.GroundVehicle, BetweenPosts, 0);
        lab.OrderPlanetaryMovement(Mars, rover, BetweenPosts.LatitudeRadians, BetweenPosts.LongitudeRadians + 0.03, 0.005);
        var exported = lab.ExportState();
        var prior = exported with { Simulation = exported.Simulation with { FormatVersion = 13 }, Geography = default };
        Assert.Throws<InvalidDataException>(() => SimulationStateJson.Serialize(exported with { Simulation = prior.Simulation }));
        var restored = SystemLab.RestoreState(SimulationStateJson.Deserialize(SimulationStateJson.Serialize(prior)));
        Assert.Equal(lab.PlanetaryEntityStateAt(Mars, rover, 3000), restored.PlanetaryEntityStateAt(Mars, rover, 3000));
        Assert.Equal(lab.ShipStateAt(3000), restored.ShipStateAt(3000));
    }

    [Fact]
    public void SurveyRiverStraddlesTheSeamAndRetainsIndependentWaterCoverage()
    {
        using var directory = new TestMarsPack();
        var rivers = "[{\"name\":\"Survey river\",\"coordinates\":[[179,0],[-179,0]]}]"u8.ToArray();
        var path = Path.Combine(directory.Root, "rivers.bin.gz");
        using (var stream = new GZipStream(File.Create(path), CompressionLevel.Fastest))
            stream.Write(rivers);
        var source = PlanetarySurveyRivers.Read(path, Convert.ToHexStringLower(SHA256.HashData(rivers)));
        Assert.NotNull(source);
        Assert.Equal("Survey river", source.NameNear(179.5, 0, 5));
        Assert.Equal("Survey river", source.NameNear(-179.5, 0, 5));
        Assert.Null(source.NameNear(179.5, 1, 5));
        var east = Assert.Single(source.Lines(175, -5, 180, 5));
        var west = Assert.Single(source.Lines(-180, -5, -175, 5));
        Assert.Equal([1.0, 0.5], east[^1]);
        Assert.Equal([0.0, 0.5], west[0]);
        Assert.Null(PlanetarySurveyRivers.Read(path, new string('e', 64)));
    }

    [Fact]
    public void CompactDeltaBlocksDecodeLosslesslyWithAndWithoutBedrockAndHydrology()
    {
        using var compactMars = new TestMarsPack(compact: true);
        using var legacyMars = new TestMarsPack(compact: false);
        Assert.Equal(legacyMars.ContentHash, compactMars.ContentHash);

        var labCompact = new SystemLab();
        var labLegacy = new SystemLab();
        labCompact.ConfigureGeography(new PlanetarySurveyPacks(compactMars.Root));
        labLegacy.ConfigureGeography(new PlanetarySurveyPacks(legacyMars.Root));
        var worldCompact = labCompact.Geography.Resolve(Mars);
        var worldLegacy = labLegacy.Geography.Resolve(Mars);
        Assert.Equal(worldLegacy.SampleSurface(SurveyPost), worldCompact.SampleSurface(SurveyPost));
        Assert.Equal(worldLegacy.SampleSurface(BetweenPosts), worldCompact.SampleSurface(BetweenPosts));

        // Verify 14-byte stride (HasBedrock + HasHydrology, as used by earth-etopo60-v1).
        var manifest = new PlanetarySurveyPacks.SurveyManifest(
            "earth-test", "planet-earth", "Test ETOPO", "EGM2008", 8, 4, 256, 9.28,
            new string('0', 64), new Dictionary<string, string>(), HasBedrock: true, HasHydrology: true);
        var raw = new byte[256 * 256 * manifest.Stride];
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
            {
                var offset = (y * 256 + x) * manifest.Stride;
                var named = (x * 400 - y * 250) * 10;
                var ellipsoid = named - 1800;
                var bedrock = ellipsoid - 500;
                BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(offset, 4), named);
                BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(offset + 4, 4), ellipsoid);
                raw[offset + 8] = 1;
                BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(offset + 9, 4), bedrock);
                raw[offset + 13] = (byte)(named < 0 ? 2 : 1);
            }
        var packed = TestMarsPack.EncodeDeltaBlock(raw, 256, hasBedrock: true, hasHydrology: true);
        var decoded = new byte[raw.Length];
        PlanetarySurveyPacks.DecodeBlock(packed, decoded, manifest);
        Assert.Equal(raw, decoded);
    }

    [Fact]
    public void SurveyTerrainUsesSmoothMonotoneBicubicWithoutOvershootOrGridKinks()
    {
        using var directory = new TestMarsPack(compact: true, reliefAt: (col, row) =>
        {
            // Sharp mesa ridge at col >= 3 to verify both C1 smoothness and zero overshoot.
            var ridge = col < 3 ? 0 : col == 3 ? 40_000 : 80_000;
            return ridge + row * 5_000;
        });
        var lab = new SystemLab();
        lab.ConfigureGeography(new PlanetarySurveyPacks(directory.Root));
        var world = lab.Geography.Resolve(Mars);

        // Sample across the post boundary at col=3 (longitude = -180 + 3.5/8*360 = -22.5°) along row=1 (lat = 22.5°).
        const double postLon = -22.5;
        const double postLat = 22.5;
        var atPost = world.SampleSurface(Degrees(postLat, postLon));
        Assert.Equal(4.5, atPost.NamedElevationKm!.Value, 10);

        const double eps = 0.05;
        var leftSample = world.SampleSurface(Degrees(postLat, postLon - eps)).NamedElevationKm!.Value;
        var rightSample = world.SampleSurface(Degrees(postLat, postLon + eps)).NamedElevationKm!.Value;
        var leftSlope = (atPost.NamedElevationKm.Value - leftSample) / eps;
        var rightSlope = (rightSample - atPost.NamedElevationKm.Value) / eps;
        Assert.InRange(Math.Abs(leftSlope - rightSlope), 0, 0.02);

        // Strictly monotone across [col=2, col=3] (0.5 km to 4.5 km): no ringing below 0.5 km or above 4.5 km.
        var previous = 0.5;
        for (var step = 1; step < 20; step++)
        {
            var lon = -67.5 + step * (45.0 / 20.0);
            var h = world.SampleSurface(Degrees(postLat, lon)).NamedElevationKm!.Value;
            Assert.InRange(h, previous - 1e-9, 4.5 + 1e-9);
            previous = h;
        }
    }

    private static GeodeticPosition Degrees(double latitude, double longitude) =>
        new(double.DegreesToRadians(latitude), double.DegreesToRadians(longitude), 0);

    internal sealed class TestMarsPack : IDisposable
    {
        internal string ContentHash { get; private set; } = string.Empty;
        public string Root { get; } = Directory.CreateTempSubdirectory("quasar-geography-test-").FullName;
        private readonly string checksum;
        private readonly bool compact;
        private string DirectoryPath => Path.Combine(Root, MarsPack);
        private string TilePath => Path.Combine(DirectoryPath, compact ? "0-0.bin.delta.gz" : "0-0.bin.gz");

        public TestMarsPack(bool compact = false, Func<int, int, int>? reliefAt = null)
        {
            this.compact = compact;
            Directory.CreateDirectory(DirectoryPath);
            var bytes = new byte[256 * 256 * 9];
            for (var row = 0; row < 4; row++)
                for (var column = 0; column < 8; column++)
                {
                    var offset = (row * 256 + column) * 9;
                    var relief = reliefAt is not null ? reliefAt(column, row) : 10_000 + column * 500 + row * 300;
                    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), relief);
                    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset + 4), relief + 3000);
                    bytes[offset + 8] = 1;
                }
            checksum = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var payload = compact ? EncodeDeltaBlock(bytes, 256, hasBedrock: false, hasHydrology: false) : bytes;
            using (var stream = new GZipStream(File.Create(TilePath), CompressionLevel.Fastest))
                stream.Write(payload);
            UpdateManifest("Test surveyed DEM");
        }

        internal static byte[] EncodeDeltaBlock(byte[] raw, int width, bool hasBedrock, bool hasHydrology)
        {
            var stride = 9 + (hasBedrock ? 4 : 0) + (hasHydrology ? 1 : 0);
            var count = width * width;
            var packed = new byte[raw.Length];
            EncodeHeight(0, -1);
            EncodeHeight(4, 0);
            if (hasBedrock) EncodeHeight(9, 4);
            for (var i = 0; i < count; i++)
            {
                packed[8 * count + i] = raw[i * stride + 8];
                if (hasHydrology)
                    packed[(stride - 1) * count + i] = raw[i * stride + stride - 1];
            }
            return packed;

            void EncodeHeight(int field, int reference)
            {
                var above = new int[width];
                for (var y = 0; y < width; y++)
                {
                    var left = 0;
                    var aboveLeft = 0;
                    for (var x = 0; x < width; x++)
                    {
                        var i = y * width + x;
                        var offset = i * stride;
                        var height = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(offset + field, 4));
                        var residual = reference < 0 ? height
                            : unchecked(height - BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(offset + reference, 4)));
                        var delta = unchecked(residual - left - above[x] + aboveLeft);
                        aboveLeft = above[x];
                        above[x] = left = residual;
                        packed[field * count + i] = (byte)delta;
                        packed[(field + 1) * count + i] = (byte)(delta >> 8);
                        packed[(field + 2) * count + i] = (byte)(delta >> 16);
                        packed[(field + 3) * count + i] = (byte)(delta >> 24);
                    }
                }
            }
        }

        public void UpdateManifest(string source)
        {
            var data = new
            {
                Id = MarsPack,
                BodyId = Mars,
                Source = source,
                Datum = "Test areoid",
                Width = 8,
                Height = 4,
                TileSize = 256,
                EffectiveResolutionKm = 4,
                VerticalUncertaintyMetres = 10,
                TileHashes = new Dictionary<string, string> { ["0-0.bin.gz"] = checksum },
            };
            var manifest = JsonSerializer.SerializeToNode(data, JsonSerializerOptions.Web)!.AsObject();
            ContentHash = PlanetarySurveyPacks.ManifestDigest(JsonSerializer.SerializeToElement(manifest));
            manifest["contentHash"] = ContentHash;
            File.WriteAllText(Path.Combine(DirectoryPath, "manifest.json"), manifest.ToJsonString());
        }

        public void CorruptBlock() => File.WriteAllText(TilePath, "bad stream");

        public void CorruptManifest()
        {
            var path = Path.Combine(DirectoryPath, "manifest.json");
            File.WriteAllText(path, File.ReadAllText(path).Replace("Test surveyed DEM", "tampered source"));
        }
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
