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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SurveyPinsPostDatumAndSamplingIsIndependentOfDisplaySpacing(bool compact)
    {
        using var directory = new TestMarsPack(compact: compact);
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
        Assert.Equal(GeographyEvidence.SurveyDerived, coarseMap.Evidence);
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

    private static GeodeticPosition Degrees(double latitude, double longitude) =>
        new(double.DegreesToRadians(latitude), double.DegreesToRadians(longitude), 0);

    internal sealed class TestMarsPack : IDisposable
    {
        internal string ContentHash { get; private set; } = string.Empty;
        public string Root { get; } = Directory.CreateTempSubdirectory("quasar-geography-test-").FullName;
        private readonly string checksum;
        private string DirectoryPath => Path.Combine(Root, MarsPack);
        private string TilePath => Path.Combine(DirectoryPath, "0-0.bin.gz");

        public TestMarsPack(bool compact = false)
        {
            Directory.CreateDirectory(DirectoryPath);
            var bytes = new byte[256 * 256 * 9];
            for (var row = 0; row < 4; row++)
                for (var column = 0; column < 8; column++)
                {
                    var offset = (row * 256 + column) * 9;
                    var relief = 10_000 + column * 500 + row * 300;
                    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), relief);
                    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset + 4), relief + 3000);
                    bytes[offset + 8] = 1;
                }
            checksum = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var path = compact ? Path.ChangeExtension(TilePath, "delta.gz") : TilePath;
            using (var stream = new GZipStream(File.Create(path), CompressionLevel.Fastest))
                stream.Write(compact ? EncodeTestBlock(bytes) : bytes);
            UpdateManifest("Test surveyed DEM");
        }

        private static byte[] EncodeTestBlock(byte[] raw)
        {
            const int width = 256;
            const int count = width * width;
            var packed = new byte[raw.Length];
            for (var i = 0; i < count; i++)
            {
                var x = i % width;
                var y = i / width;
                packed[8 * count + i] = raw[i * 9 + 8];
                for (var field = 0; field < 8; field += 4)
                {
                    var delta = Residual(i, field);
                    if (x > 0) delta -= Residual(i - 1, field);
                    if (y > 0) delta -= Residual(i - width, field);
                    if (x > 0 && y > 0) delta += Residual(i - width - 1, field);
                    for (var b = 0; b < 4; b++)
                        packed[(field + b) * count + i] = unchecked((byte)(delta >> (8 * b)));
                }
            }
            return packed;

            int Residual(int i, int field)
            {
                var height = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(i * 9 + field));
                return field == 0 ? height : height - BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(i * 9));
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
