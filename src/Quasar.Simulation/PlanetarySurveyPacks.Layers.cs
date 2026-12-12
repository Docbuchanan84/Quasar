using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Quasar.Simulation;

public sealed partial class PlanetarySurveyPacks
{
    private const int MarsCapWidth = 1_440;
    private const int MarsCapHeight = 720;
    private readonly Lazy<PlanetaryBodyDepositIndex> earthResources;
    private readonly Lazy<byte[]?> marsPolarCaps;

    internal PlanetaryBodyDepositIndex Deposits(string bodyId) => bodyId == "planet-earth"
        ? earthResources.Value
        : PlanetaryResourceCatalog.SurveyedIndex(bodyId);

    internal bool? IsMarsPolarCap(GeodeticPosition location)
    {
        if (marsPolarCaps.Value is not { } mask) return null;
        location = PlanetaryCoordinates.Normalize(location);
        var x = (int)((location.LongitudeRadians / Math.Tau + 0.5) * MarsCapWidth) % MarsCapWidth;
        var y = Math.Clamp((int)((0.5 - location.LatitudeRadians / Math.PI) * MarsCapHeight), 0, MarsCapHeight - 1);
        var sample = y * MarsCapWidth + x;
        return (mask[sample / 8] & 1 << (sample % 8)) != 0;
    }

    private PlanetaryBodyDepositIndex ReadEarthResources(Action<string>? report)
    {
        const string earth = "planet-earth";
        var baseline = PlanetaryResourceCatalog.SurveyedIndex(earth);
        var data = ReadLayer("earth-iron-mrds-v1.tsv.gz", 20_735,
            "9e58770373d3060f2e47e0217d49e09dd44dbc19329822ba4ba62a9e19f15565", report);
        if (data is null) return baseline;
        var regions = baseline.Deposits.ToBuilder();
        using var lines = new StringReader(Encoding.UTF8.GetString(data));
        while (lines.ReadLine() is { } line)
        {
            var fields = line.Split('\t', 4);
            var id = int.Parse(fields[0], CultureInfo.InvariantCulture);
            var latitude = double.Parse(fields[1], CultureInfo.InvariantCulture);
            var longitude = double.Parse(fields[2], CultureInfo.InvariantCulture);
            regions.Add(PlanetaryResourceCatalog.EarthIronSite(id, fields[3], latitude, longitude));
        }
        return new(6_378.137, regions.ToImmutable());
    }

    private byte[]? ReadLayer(string file, int length, string hash, Action<string>? report)
    {
        var path = Path.Combine(root, file);
        if (!File.Exists(path)) return null;
        try
        {
            using var gzip = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
            var data = new byte[length];
            gzip.ReadExactly(data);
            if (gzip.ReadByte() != -1 || Convert.ToHexStringLower(SHA256.HashData(data)) != hash)
                throw new InvalidDataException("Layer checksum does not match.");
            return data;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            report?.Invoke($"Geography layer {file} is unavailable. {error.Message}");
            return null;
        }
    }
}
