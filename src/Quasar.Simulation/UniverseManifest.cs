using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Generation coverage around Sol. Density is for systems represented by this preset.</summary>
public sealed record UniverseGenerationRegion
{
    public UniverseGenerationRegion(string presetId, double radiusLightYears, double sampledSystemsPerCubicParsec,
        double sectorWidthLightYears)
    {
        UniverseEncoding.RequireToken(presetId, nameof(presetId));
        if (!double.IsFinite(radiusLightYears) || radiusLightYears <= 0)
            throw new ArgumentOutOfRangeException(nameof(radiusLightYears));
        if (!double.IsFinite(sampledSystemsPerCubicParsec) || sampledSystemsPerCubicParsec < 0)
            throw new ArgumentOutOfRangeException(nameof(sampledSystemsPerCubicParsec));
        if (!double.IsFinite(sectorWidthLightYears) || sectorWidthLightYears <= 0)
            throw new ArgumentOutOfRangeException(nameof(sectorWidthLightYears));
        PresetId = presetId;
        RadiusLightYears = radiusLightYears;
        SampledSystemsPerCubicParsec = sampledSystemsPerCubicParsec == 0 ? 0 : sampledSystemsPerCubicParsec;
        SectorWidthLightYears = sectorWidthLightYears;
    }

    public string PresetId { get; }
    public double RadiusLightYears { get; }
    public double SampledSystemsPerCubicParsec { get; }
    public double SectorWidthLightYears { get; }
}

/// <summary>A named, exact input artifact or a deliberate absence (null digest).</summary>
public sealed record GenerationInputPin
{
    public GenerationInputPin(string name, string? sha256)
    {
        UniverseEncoding.RequireToken(name, nameof(name));
        if (sha256 is not null)
            UniverseEncoding.RequireDigest(sha256, nameof(sha256));
        Name = name;
        Sha256 = sha256;
    }

    public string Name { get; }
    public string? Sha256 { get; }
}

/// <summary>The recipe and external inputs for one generation stage.</summary>
public sealed record GenerationStagePin
{
    public GenerationStagePin(string name, uint version, ImmutableArray<GenerationInputPin> inputs)
    {
        UniverseEncoding.RequireToken(name, nameof(name));
        ArgumentOutOfRangeException.ThrowIfZero(version);
        Name = name;
        Version = version;
        Inputs = UniverseEncoding.OrderPins(inputs, pin => pin.Name);
    }

    public string Name { get; }
    public uint Version { get; }
    public ImmutableArray<GenerationInputPin> Inputs { get; }
}

/// <summary>Immutable seed and recipe inputs. Mutable campaigns and running sessions own separate identities.</summary>
public sealed class UniverseManifest
{
    public const uint CurrentIdentityVersion = 1;

    public UniverseManifest(UniverseSeed seed, UniverseGenerationRegion region, long generationEpochTicks,
        uint identityVersion, ImmutableArray<GenerationStagePin> stages)
    {
        ArgumentNullException.ThrowIfNull(seed);
        ArgumentNullException.ThrowIfNull(region);
        if (identityVersion != CurrentIdentityVersion)
            throw new InvalidDataException($"Unsupported universe identity version {identityVersion}.");
        Seed = seed;
        Region = region;
        GenerationEpochTicks = generationEpochTicks;
        IdentityVersion = identityVersion;
        Stages = UniverseEncoding.OrderPins(stages, pin => pin.Name);
        WorldNamespace = UniverseEncoding.Hash("world-identity", writer =>
        {
            writer.Write(identityVersion);
            writer.Write(Convert.FromHexString(seed.Value));
            UniverseEncoding.WriteText(writer, region.PresetId);
            writer.Write(region.RadiusLightYears);
            writer.Write(region.SampledSystemsPerCubicParsec);
            writer.Write(region.SectorWidthLightYears);
        });
    }

    public UniverseSeed Seed { get; }
    public UniverseGenerationRegion Region { get; }
    public long GenerationEpochTicks { get; }
    public uint IdentityVersion { get; }
    public ImmutableArray<GenerationStagePin> Stages { get; }
    [JsonIgnore]
    public string WorldNamespace { get; }

    public SystemId SystemIdAt(SystemAddress address) => SystemId.Generated(UniverseEncoding.Hash("system-identity", writer =>
    {
        UniverseEncoding.WriteDigest(writer, WorldNamespace);
        UniverseEncoding.WriteSector(writer, address.Sector);
        writer.Write(address.Slot);
    }));

    public ScopedBodyId BodyIdAt(BodyFormationAddress address)
    {
        ArgumentException.ThrowIfNullOrEmpty(address.System.Value, nameof(address));
        return new(address.System, "generated/" + UniverseEncoding.Hash("body-identity", writer =>
        {
            UniverseEncoding.WriteDigest(writer, WorldNamespace);
            UniverseEncoding.WriteText(writer, address.System.Value);
            UniverseEncoding.WriteText(writer, address.Kind);
            writer.Write(address.Slot);
            writer.Write(address.Parent.HasValue);
            if (address.Parent is { } parent)
                UniverseEncoding.WriteText(writer, parent.LocalId);
        }));
    }

    /// <summary>Resolve an exact recipe. Callers provide an installed version or select an explicit archive path.</summary>
    public GenerationStagePin RequireStage(string stageName, uint supportedVersion)
    {
        var pin = FindStage(stageName);
        if (pin.Version != supportedVersion)
            throw new InvalidDataException($"Generation stage '{stageName}' requires version {pin.Version}, but version {supportedVersion} was requested.");
        return pin;
    }

    /// <summary>Fingerprint for one stage and the named, upstream outputs it consumes.</summary>
    public string StageFingerprint(string stageName, ImmutableArray<GenerationInputPin> upstream = default)
    {
        var pin = FindStage(stageName);
        var dependencies = UniverseEncoding.OrderPins(upstream, input => input.Name);
        return UniverseEncoding.Hash("stage-inputs", writer =>
        {
            UniverseEncoding.WriteDigest(writer, WorldNamespace);
            writer.Write(GenerationEpochTicks);
            UniverseEncoding.WriteText(writer, pin.Name);
            writer.Write(pin.Version);
            UniverseEncoding.WritePins(writer, pin.Inputs);
            UniverseEncoding.WritePins(writer, dependencies);
        });
    }

    public UniverseRandom RandomFor(SectorAddress sector, string stageName, string featureTag) =>
        RandomForScope(stageName, featureTag, 1, writer => UniverseEncoding.WriteSector(writer, sector));

    public UniverseRandom RandomFor(SystemId system, string stageName, string featureTag)
    {
        ArgumentException.ThrowIfNullOrEmpty(system.Value, nameof(system));
        return RandomForScope(stageName, featureTag, 2, writer => UniverseEncoding.WriteText(writer, system.Value));
    }

    public UniverseRandom RandomFor(ScopedBodyId body, string stageName, string featureTag)
    {
        ArgumentException.ThrowIfNullOrEmpty(body.System.Value, nameof(body));
        return RandomForScope(stageName, featureTag, 3, writer =>
        {
            UniverseEncoding.WriteText(writer, body.System.Value);
            UniverseEncoding.WriteText(writer, body.LocalId);
        });
    }

    private GenerationStagePin FindStage(string name)
    {
        UniverseEncoding.RequireToken(name, nameof(name));
        return Stages.FirstOrDefault(stage => stage.Name == name)
            ?? throw new InvalidDataException($"Generation stage '{name}' is missing from the manifest.");
    }

    private UniverseRandom RandomForScope(string stageName, string featureTag, byte scopeTag, Action<BinaryWriter> scope)
    {
        var pin = FindStage(stageName);
        UniverseEncoding.RequireToken(featureTag, nameof(featureTag));
        return new(UniverseEncoding.HashBytes("random-key", writer =>
        {
            UniverseEncoding.WriteDigest(writer, WorldNamespace);
            writer.Write(scopeTag);
            scope(writer);
            UniverseEncoding.WriteText(writer, pin.Name);
            writer.Write(pin.Version);
            UniverseEncoding.WriteText(writer, featureTag);
        }));
    }
}
