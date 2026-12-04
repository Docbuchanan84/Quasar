namespace Quasar.Simulation;

/// <summary>Canonical 128-bit universe seed. Exactly 32 hexadecimal digits.</summary>
public sealed record UniverseSeed
{
    public UniverseSeed(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length != 32 || !value.All(char.IsAsciiHexDigit))
            throw new FormatException("A universe seed requires exactly 32 hexadecimal digits.");
        Value = value.ToLowerInvariant();
    }

    public string Value { get; }
    public override string ToString() => Value;
}

/// <summary>A fixed lattice address used for procedural lookup, independent of a frame or a location.</summary>
public readonly record struct SectorAddress(int X, int Y, int Z);

/// <summary>Slot is assigned before filtering, sorting or naming system candidates.</summary>
public readonly record struct SystemAddress(SectorAddress Sector, uint Slot);

/// <summary>Stable catalogue identity. Authored and generated identities have disjoint encodings.</summary>
public readonly record struct SystemId
{
    private const string AuthoredPrefix = "authored/";
    private const string GeneratedPrefix = "generated/";

    private SystemId(string value) => Value = value;

    public string Value { get; }

    public static SystemId Authored(string key) => Parse(AuthoredPrefix + key);

    public static SystemId Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.StartsWith(AuthoredPrefix, StringComparison.Ordinal))
            UniverseEncoding.RequireToken(value[AuthoredPrefix.Length..], nameof(value));
        else if (value.StartsWith(GeneratedPrefix, StringComparison.Ordinal))
            UniverseEncoding.RequireDigest(value[GeneratedPrefix.Length..], nameof(value));
        else
            throw new FormatException("Unknown system ID namespace.");
        return new(value);
    }

    internal static SystemId Generated(string hash) => Parse(GeneratedPrefix + hash);

    public override string ToString() => Value;
}

/// <summary>Retains existing local catalogue labels while disambiguating them across systems.</summary>
public readonly record struct ScopedBodyId
{
    public ScopedBodyId(SystemId system, string localId)
    {
        ArgumentException.ThrowIfNullOrEmpty(system.Value, nameof(system));
        ArgumentException.ThrowIfNullOrEmpty(localId);
        System = system;
        LocalId = localId;
    }

    public SystemId System { get; }
    public string LocalId { get; }
}

/// <summary>Identity of a body candidate before any generation or stability filtering.</summary>
public readonly record struct BodyFormationAddress
{
    public BodyFormationAddress(SystemId system, string kind, uint slot, ScopedBodyId? parent = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(system.Value, nameof(system));
        UniverseEncoding.RequireToken(kind, nameof(kind));
        if (parent is { } scopedParent && (scopedParent.System != system || string.IsNullOrEmpty(scopedParent.LocalId)))
            throw new ArgumentException("A formation parent must identify a body in the same system.", nameof(parent));
        System = system;
        Kind = kind;
        Slot = slot;
        Parent = parent;
    }

    public SystemId System { get; }
    public string Kind { get; }
    public uint Slot { get; }
    public ScopedBodyId? Parent { get; }
}
