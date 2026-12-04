using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;

namespace Quasar.Simulation;

/// <summary>A keyed generator with explicit sample positions. Sharing a stream never changes later draws.</summary>
public sealed class UniverseRandom
{
    private readonly byte[] key;

    internal UniverseRandom(byte[] key) => this.key = key;

    public ulong UInt64(ulong index)
    {
        Span<byte> message = stackalloc byte[SHA256.HashSizeInBytes + sizeof(ulong)];
        key.CopyTo(message);
        BinaryPrimitives.WriteUInt64LittleEndian(message[SHA256.HashSizeInBytes..], index);
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(message, digest);
        return BinaryPrimitives.ReadUInt64LittleEndian(digest);
    }

    public double UnitInterval(ulong index) => (UInt64(index) >> 11) * (1.0 / (1UL << 53));
}

internal static class UniverseEncoding
{
    private const string EncodingDomain = "quasar.universe.v1";
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

    internal static void RequireToken(string value, string paramName)
    {
        ArgumentException.ThrowIfNullOrEmpty(value, paramName);
        if (value.Length > 64 || !char.IsAsciiLetterOrDigit(value[0])
            || value.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.')))
            throw new ArgumentException("Expected a lower-case ASCII token, up to 64 characters.", paramName);
    }

    internal static void RequireDigest(string value, string paramName)
    {
        if (value.Length != SHA256.HashSizeInBytes * 2 || !value.All(char.IsAsciiHexDigitLower))
            throw new ArgumentException("Expected a lower-case SHA-256 digest.", paramName);
    }

    internal static ImmutableArray<T> OrderPins<T>(ImmutableArray<T> pins, Func<T, string> name) where T : class
    {
        if (pins.IsDefaultOrEmpty)
            return [];
        if (pins.Any(pin => pin is null))
            throw new ArgumentException("Generation pins cannot be null.", nameof(pins));
        var ordered = pins.OrderBy(name, StringComparer.Ordinal).ToImmutableArray();
        for (var index = 1; index < ordered.Length; index++)
            if (name(ordered[index - 1]) == name(ordered[index]))
                throw new ArgumentException($"Duplicate generation pin '{name(ordered[index])}'.", nameof(pins));
        return ordered;
    }

    internal static string Hash(string domain, Action<BinaryWriter> write) =>
        Convert.ToHexStringLower(HashBytes(domain, write));

    internal static byte[] HashBytes(string domain, Action<BinaryWriter> write)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        WriteText(writer, EncodingDomain);
        WriteText(writer, domain);
        write(writer);
        writer.Flush();
        return SHA256.HashData(bytes.GetBuffer().AsSpan(0, checked((int)bytes.Length)));
    }

    internal static void WriteText(BinaryWriter writer, string value)
    {
        var bytes = StrictUtf8.GetBytes(value);
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    internal static void WriteDigest(BinaryWriter writer, string sha256) => writer.Write(Convert.FromHexString(sha256));

    internal static void WriteSector(BinaryWriter writer, SectorAddress sector)
    {
        writer.Write(sector.X);
        writer.Write(sector.Y);
        writer.Write(sector.Z);
    }

    internal static void WritePins(BinaryWriter writer, ImmutableArray<GenerationInputPin> pins)
    {
        writer.Write(pins.Length);
        foreach (var pin in pins)
        {
            WriteText(writer, pin.Name);
            writer.Write(pin.Sha256 is not null);
            if (pin.Sha256 is { } fingerprint)
                WriteDigest(writer, fingerprint);
        }
    }
}
