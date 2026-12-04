using System.Buffers;
using System.Buffers.Binary;
using System.Text.Encodings.Web;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Quasar.Simulation;

/// <summary>Local, immutable survey blocks. The byte limit includes all installed worlds.</summary>
public sealed class PlanetarySurveyPacks
{
    private const int ByteBudget = 64 * 1024 * 1024;
    private readonly Dictionary<string, SurveyManifest> manifests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Lazy<PlanetarySurveyRivers?>> rivers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LinkedListNode<CachedBlock>> blocks = new(StringComparer.Ordinal);
    private readonly LinkedList<CachedBlock> recent = new();
    private readonly object gate = new();
    private readonly string root;
    private int cachedBytes;

    public PlanetarySurveyPacks(string root, Action<string>? report = null)
    {
        this.root = Path.GetFullPath(root);
        if (!Directory.Exists(this.root)) return;
        foreach (var directory in Directory.EnumerateDirectories(this.root))
        {
            var name = Path.GetFileName(directory);
            var path = Path.Combine(directory, "manifest.json");
            if (!File.Exists(path)) continue;
            try
            {
                if (new FileInfo(path).Length > 4 * 1024 * 1024)
                    throw new InvalidDataException("Manifest exceeds the supported size.");
                using var json = JsonDocument.Parse(File.ReadAllBytes(path));
                var manifest = json.RootElement.Deserialize<SurveyManifest>(JsonSerializerOptions.Web)
                    ?? throw new InvalidDataException("Manifest is empty.");
                manifest.Validate(name);
                if (ManifestDigest(json.RootElement) != manifest.ContentHash)
                    throw new InvalidDataException("Manifest content checksum does not match.");
                manifests.Add(name, manifest);
                if (manifest.RiversHash is { } hash)
                    rivers.Add(name, new(() => PlanetarySurveyRivers.Read(Path.Combine(directory, "rivers.json.gz"), hash)));
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                report?.Invoke($"Geography pack {name} is unavailable. {error.Message}");
            }
        }
    }

    public int ReservedBlockBytes
    {
        get { lock (gate) return cachedBytes; }
    }

    internal SurveyManifest? Find(GeographyWorldDefinition definition)
    {
        if (definition.SurveyPackId is not { } id || !manifests.TryGetValue(id, out var manifest)
            || definition.BodyId != manifest.BodyId
            || definition.SurveyContentHash is { } expected && expected != manifest.ContentHash)
            return null;
        return manifest;
    }

    internal PlanetarySurveyRivers? Rivers(SurveyManifest manifest) => rivers.GetValueOrDefault(manifest.Id)?.Value;

    internal GeographySurface Read(SurveyManifest manifest, int x, int y)
    {
        x = (x % manifest.Width + manifest.Width) % manifest.Width;
        y = Math.Clamp(y, 0, manifest.Height - 1);
        var blockName = FormattableString.Invariant($"{x / manifest.TileSize}-{y / manifest.TileSize}.bin.gz");
        if (!manifest.TileHashes.TryGetValue(blockName, out var hash)) return default;

        var key = manifest.Id + "/" + blockName;
        var byteCount = checked(manifest.TileSize * manifest.TileSize * manifest.Stride);
        Lazy<byte[]?> data;
        lock (gate)
        {
            if (blocks.TryGetValue(key, out var entry))
            {
                recent.Remove(entry);
                recent.AddFirst(entry);
                data = entry.Value.Data;
            }
            else
            {
                while (cachedBytes + byteCount > ByteBudget && recent.Last is { } oldest)
                {
                    blocks.Remove(oldest.Value.Key);
                    recent.RemoveLast();
                    cachedBytes -= oldest.Value.ByteCount;
                }
                data = new(() => ReadBlock(Path.Combine(root, manifest.Id, blockName), byteCount, hash));
                blocks.Add(key, recent.AddFirst(new CachedBlock(key, byteCount, data)));
                cachedBytes += byteCount;
            }
        }

        if (data.Value is not { } bytes) return default;
        var offset = (y % manifest.TileSize * manifest.TileSize + x % manifest.TileSize) * manifest.Stride;
        var named = ReadHeight(bytes.AsSpan(offset, 4));
        var ellipsoid = ReadHeight(bytes.AsSpan(offset + 4, 4));
        var evidence = bytes[offset + 8] switch
        {
            1 when named.HasValue && ellipsoid.HasValue => GeographyEvidence.SurveyDerived,
            2 when named.HasValue && ellipsoid.HasValue => GeographyEvidence.Interpolated,
            _ => GeographyEvidence.Unavailable
        };
        var bedrock = manifest.HasBedrock ? ReadHeight(bytes.AsSpan(offset + 9, 4)) : null;
        var hydro = manifest.HasHydrology ? bytes[offset + 9 + (manifest.HasBedrock ? 4 : 0)] : (byte)0;
        return new(named, ellipsoid, evidence, bedrock, hydro);
    }

    internal static string ManifestDigest(JsonElement manifest)
    {
        var bytes = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(bytes, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        Write(manifest, root: true);
        writer.Flush();
        return Convert.ToHexStringLower(SHA256.HashData(bytes.WrittenSpan));

        void Write(JsonElement value, bool root = false)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                writer.WriteStartObject();
                string? previous = null;
                foreach (var item in value.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal))
                {
                    if (previous == item.Name) throw new InvalidDataException("Duplicate manifest field.");
                    previous = item.Name;
                    if (root && item.Name == "contentHash") continue;
                    writer.WritePropertyName(item.Name);
                    Write(item.Value);
                }
                writer.WriteEndObject();
            }
            else if (value.ValueKind == JsonValueKind.Array)
            {
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray()) Write(item);
                writer.WriteEndArray();
            }
            else
                writer.WriteRawValue(value.GetRawText());
        }
    }

    internal static bool IsHash(string? hash) => hash is { Length: 64 } && hash.All(character =>
        character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static double? ReadHeight(ReadOnlySpan<byte> buffer)
    {
        var value = BinaryPrimitives.ReadInt32LittleEndian(buffer);
        return value == int.MinValue ? null : value / 10000d;
    }

    private static byte[]? ReadBlock(string path, int size, string hash)
    {
        try
        {
            using var reader = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
            var bytes = new byte[size];
            reader.ReadExactly(bytes);
            return reader.ReadByte() == -1 && Convert.ToHexStringLower(SHA256.HashData(bytes)) == hash ? bytes : null;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private sealed record CachedBlock(string Key, int ByteCount, Lazy<byte[]?> Data);

    internal sealed record SurveyManifest(string Id, string BodyId, string Source, string Datum, int Width, int Height,
        int TileSize, double EffectiveResolutionKm, string ContentHash, Dictionary<string, string> TileHashes,
        double? VerticalUncertaintyMetres = null, double? InterpolationUncertaintyMetres = null,
        bool HasBedrock = false, bool HasHydrology = false, string? RiversHash = null)
    {
        internal int Stride => 9 + (HasBedrock ? 4 : 0) + (HasHydrology ? 1 : 0);

        internal void Validate(string directory)
        {
            if (Id != directory || string.IsNullOrWhiteSpace(BodyId) || string.IsNullOrWhiteSpace(Source)
                || string.IsNullOrWhiteSpace(Datum) || !IsHash(ContentHash) || TileSize != 256
                || Width is < 4 or > 24000 || Height is < 2 or > 12000
                || !double.IsFinite(EffectiveResolutionKm) || EffectiveResolutionKm <= 0
                || !ValidUncertainty(VerticalUncertaintyMetres) || !ValidUncertainty(InterpolationUncertaintyMetres)
                || RiversHash is not null && !IsHash(RiversHash)
                || TileHashes is null || TileHashes.Count == 0 || TileHashes.Any(entry => !IsHash(entry.Value)))
                throw new InvalidDataException("Unsupported geography manifest.");
        }

        private static bool ValidUncertainty(double? value) => value is null || double.IsFinite(value.Value) && value >= 0;
    }
}
