using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

namespace Quasar.Simulation.Tests;

public sealed class UniverseManifestTests
{
    private const string SeedText = "9ABCDEF012345678fedcba9876543210";
    private static readonly UniverseGenerationRegion Region = new("local-reference", 100, 0.065, 8);
    private static readonly SystemAddress Address = new(new(-4, 0, 9), 7);
    private static readonly GenerationInputPin SolPin = new("sol-data", new('a', 64));
    private static readonly GenerationInputPin StarsPin = new("stars", new('b', 64));

    [Fact]
    public void AddressAndIndexedSamplesMatchIndependentEncodingVectors()
    {
        var manifest = CreateManifest();
        var system = manifest.SystemIdAt(Address);
        var parent = manifest.BodyIdAt(new(system, "planet", 14));
        var moon = manifest.BodyIdAt(new(system, "moon", 29, parent));
        var random = manifest.RandomFor(moon, "formation", "bulk");

        Assert.Equal("9abcdef012345678fedcba9876543210", manifest.Seed.Value);
        Assert.Equal("18e47108c5099055d0c58699d6b172026ab45ed3175464403d8fc10fb6598169", manifest.WorldNamespace);
        Assert.Equal("generated/33afc382c325e91cab733a02527b25e385c5da9b8d095266bfc912a12767ea98", system.Value);
        Assert.Equal("generated/5b60e4ba6e695f5f8d48b1be54fbe6eb78cf4582c4e297f177c69cdfe2747d25", parent.LocalId);
        Assert.Equal("generated/56b030cf522cc5af35e0d368fad78af46a0d19f5c22374ffcad4e5cbbc1c9d05", moon.LocalId);
        Assert.Equal("e0f75ff1421b5b2bba0b70a65a35ad364a34ade3d802fcab157aaa03693df0a7",
            manifest.StageFingerprint("formation", [StarsPin]));
        Assert.Equal(0x73ac4ef4c212a2e2UL, random.UInt64(0));
        Assert.Equal(0x08c11ec66dde9cbaUL, random.UInt64(1));
        Assert.Equal(0x80024c6b94b00423UL, random.UInt64(4096));
        Assert.Equal(0xf8c2d527003e854cUL, random.UInt64(ulong.MaxValue));
        Assert.Equal(0.4518479678682277, random.UnitInterval(0));
        Assert.Equal(0.9717229099480793, random.UnitInterval(ulong.MaxValue));
    }

    [Fact]
    public void EncounterOrderCultureAndConcurrentRequestsDoNotChangeIdentitiesOrDraws()
    {
        var manifest = CreateManifest();
        var addresses = Enumerable.Range(-32, 65)
            .Select(x => new SystemAddress(new(x, -x, x % 3), 11)).ToArray();
        var expected = addresses.Select(address => manifest.SystemIdAt(address)).ToArray();
        var expectedDraws = expected.Select(system => manifest.RandomFor(system, "formation", "orbit").UInt64(123)).ToArray();

        var actual = new SystemId[addresses.Length];
        var actualDraws = new ulong[addresses.Length];
        Parallel.For(0, addresses.Length, index =>
        {
            var originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(index % 2 == 0 ? "fr-FR" : "tr-TR");
                var slot = addresses.Length - 1 - index;
                var system = manifest.SystemIdAt(addresses[slot]);
                var unrelated = manifest.RandomFor(system, "formation", "naming");
                for (var draw = 0; draw < index; draw++)
                    _ = unrelated.UnitInterval((ulong)draw);
                actual[slot] = system;
                actualDraws[slot] = manifest.RandomFor(system, "formation", "orbit").UInt64(123);
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        });

        Assert.Equal(expected, actual);
        Assert.Equal(expectedDraws, actualDraws);
        Assert.Equal(actual.Length, actual.Distinct().Count());
    }

    [Fact]
    public void ReconstructedManifestAndReorderedPinsProduceTheSameResults()
    {
        var manifest = CreateManifest();
        var reversed = new UniverseManifest(manifest.Seed, Region, manifest.GenerationEpochTicks, manifest.IdentityVersion,
        [
            new("geography", 2, []),
            new("formation", 3, [SolPin, new("alpha", null)]),
        ]);
        var restored = JsonSerializer.Deserialize<UniverseManifest>(JsonSerializer.Serialize(reversed))!;
        var system = manifest.SystemIdAt(Address);
        Assert.Equal(manifest.WorldNamespace, restored.WorldNamespace);
        Assert.Equal(system, restored.SystemIdAt(Address));
        Assert.Equal(system, SystemId.Parse(system.Value));
        Assert.Equal(manifest.StageFingerprint("formation", [StarsPin, new("unused-pack", null)]),
            restored.StageFingerprint("formation", [new("unused-pack", null), StarsPin]));
        Assert.Equal(manifest.RandomFor(Address.Sector, "formation", "bulk").UInt64(6),
            restored.RandomFor(Address.Sector, "formation", "bulk").UInt64(6));
    }

    [Fact]
    public void StagesVersionsInputsFeaturesAndAddressScopesHaveExplicitIsolation()
    {
        var manifest = CreateManifest();
        var newGeography = CreateManifest(geographyVersion: 4);
        var newFormation = CreateManifest(formationVersion: 4);
        var system = manifest.SystemIdAt(Address);
        var body = new ScopedBodyId(system, "planet-earth");
        var formation = manifest.RandomFor(system, "formation", "bulk").UInt64(92);
        Assert.Equal(system, newFormation.SystemIdAt(Address));
        Assert.Equal(formation, newGeography.RandomFor(system, "formation", "bulk").UInt64(92));
        Assert.Equal(manifest.StageFingerprint("formation"), newGeography.StageFingerprint("formation"));
        Assert.NotEqual(manifest.StageFingerprint("geography"), newGeography.StageFingerprint("geography"));
        Assert.NotEqual(formation, newFormation.RandomFor(system, "formation", "bulk").UInt64(92));
        Assert.NotEqual(formation, manifest.RandomFor(body, "formation", "bulk").UInt64(92));
        Assert.NotEqual(formation, manifest.RandomFor(system, "formation", "orbit").UInt64(92));
        Assert.NotEqual(manifest.StageFingerprint("formation", [new("optional", null)]), manifest.StageFingerprint("formation"));
        Assert.NotEqual(manifest.StageFingerprint("formation", [StarsPin]), manifest.StageFingerprint("formation"));
        Assert.NotEqual(manifest.StageFingerprint("formation"), CreateManifest(epochTicks: 0).StageFingerprint("formation"));
        Assert.Equal(system, CreateManifest(epochTicks: 0).SystemIdAt(Address));
        Assert.NotEqual(system, CreateManifest(seed: new("00000000000000000000000000000000")).SystemIdAt(Address));
        Assert.NotEqual(system, manifest.SystemIdAt(Address with { Slot = Address.Slot + 1 }));
    }

    [Fact]
    public void AuthoredAndGeneratedScopesKeepLegacyLocalNamesIndependent()
    {
        var manifest = CreateManifest();
        var sol = SystemId.Authored("sol");
        var second = SystemId.Authored("another");
        Assert.Equal("authored/sol", sol.Value);
        Assert.Equal(sol, SystemId.Parse(sol.Value));
        Assert.NotEqual(sol, manifest.SystemIdAt(Address));
        Assert.NotEqual(new ScopedBodyId(sol, "planet-earth"), new ScopedBodyId(second, "planet-earth"));

        var firstParent = new ScopedBodyId(sol, "planet-one");
        var anotherParent = new ScopedBodyId(sol, "planet-two");
        Assert.NotEqual(manifest.BodyIdAt(new(sol, "moon", 0, firstParent)),
            manifest.BodyIdAt(new(sol, "moon", 0, anotherParent)));
        Assert.Throws<ArgumentException>(() => new BodyFormationAddress(second, "moon", 0, firstParent));
    }

    [Fact]
    public void InvalidSettingsAndUnavailableVersionsAreRejected()
    {
        var manifest = CreateManifest();
        Assert.Throws<FormatException>(() => new UniverseSeed("0xff"));
        Assert.Throws<FormatException>(() => SystemId.Parse("sol"));
        Assert.Throws<ArgumentException>(() => SystemId.Authored("SOL"));
        Assert.Throws<ArgumentException>(() => new GenerationInputPin("invalid", "F"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UniverseGenerationRegion("invalid", double.NaN, 0, 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UniverseGenerationRegion("invalid", 100, -1, 8));
        Assert.Throws<ArgumentException>(() => new GenerationStagePin("formation", 1, [SolPin, SolPin]));
        Assert.Throws<ArgumentException>(() => new UniverseManifest(manifest.Seed, Region, 0, 1,
            [new("duplicate", 1, []), new("duplicate", 2, [])]));
        Assert.Throws<InvalidDataException>(() => new UniverseManifest(manifest.Seed, Region, 0, 2, []));
        Assert.Throws<InvalidDataException>(() => manifest.RequireStage("formation", 4));
        Assert.Throws<InvalidDataException>(() => manifest.RequireStage("missing", 1));
        Assert.Equal((uint)3, manifest.RequireStage("formation", 3).Version);
    }

    [Fact]
    public void PinsAndPresetFieldsArePartOfTheirRespectiveIdentities()
    {
        var manifest = CreateManifest();
        var changedPack = new UniverseManifest(manifest.Seed, Region, manifest.GenerationEpochTicks, 1,
            [new("formation", 3, [new("alpha", null), new("sol-data", new('c', 64))]), new("geography", 2, [])]);
        var smallerRegion = new UniverseManifest(manifest.Seed, new("local-reference", 10, 0.065, 8),
            manifest.GenerationEpochTicks, 1, manifest.Stages);
        Assert.Equal(manifest.WorldNamespace, changedPack.WorldNamespace);
        Assert.NotEqual(manifest.StageFingerprint("formation"), changedPack.StageFingerprint("formation"));
        Assert.Equal(manifest.StageFingerprint("geography"), changedPack.StageFingerprint("geography"));
        Assert.NotEqual(manifest.WorldNamespace, smallerRegion.WorldNamespace);
        Assert.NotEqual(manifest.SystemIdAt(Address), smallerRegion.SystemIdAt(Address));
    }

    private static UniverseManifest CreateManifest(uint formationVersion = 3, uint geographyVersion = 2,
        long epochTicks = -12345, UniverseSeed? seed = null) =>
        new(seed ?? new(SeedText), Region, epochTicks, UniverseManifest.CurrentIdentityVersion,
        [
            new("formation", formationVersion, [new("alpha", null), SolPin]),
            new("geography", geographyVersion, []),
        ]);
}
