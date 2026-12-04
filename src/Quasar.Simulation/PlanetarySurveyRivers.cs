using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Quasar.Simulation;

/// <summary>Index of mapped river centrelines. Lines imply approximate location, independent of liquid width or depth.</summary>
internal sealed class PlanetarySurveyRivers
{
    private const int DegreesPerBin = 5;
    private const int Columns = 360 / DegreesPerBin;
    private const int Rows = 180 / DegreesPerBin;
    private readonly Dictionary<int, List<int>> bins = new();
    private readonly List<Segment> segments = new();
    private readonly Lazy<PlanetarySurveyRivers>? overview;
    private readonly Lazy<PlanetarySurveyRivers>? regional;

    private PlanetarySurveyRivers(Feature[] features, bool prepareOverviews = true)
    {
        if (prepareOverviews)
        {
            overview = new(() => Generalize(features, 0.5));
            regional = new(() => Generalize(features, 0.12));
        }
        foreach (var feature in features)
        {
            if (string.IsNullOrWhiteSpace(feature.Name) || feature.Coordinates is not { Length: > 1 }) continue;
            for (var index = 1; index < feature.Coordinates.Length; index++)
            {
                if (!IsCoordinate(feature.Coordinates[index - 1]) || !IsCoordinate(feature.Coordinates[index])) continue;
                var start = feature.Coordinates[index - 1];
                var end = feature.Coordinates[index];
                var longitude = end[0];
                if (longitude - start[0] > 180) longitude -= 360;
                if (start[0] - longitude > 180) longitude += 360;
                var segment = new Segment(feature.Name, start[0], start[1], longitude, end[1]);
                Add(segment);
                if (longitude > 180 || longitude < -180)
                {
                    var shift = longitude > 180 ? -360 : 360;
                    Add(segment with { West = segment.West + shift, East = segment.East + shift });
                }
            }
        }
    }

    public static PlanetarySurveyRivers? Read(string path, string expected)
    {
        try
        {
            using var stream = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int bytes;
            while ((bytes = stream.Read(buffer)) > 0)
            {
                if (output.Length + bytes > 8 * 1024 * 1024) return null;
                output.Write(buffer, 0, bytes);
            }
            var contents = output.GetBuffer().AsSpan(0, (int)output.Length);
            if (Convert.ToHexStringLower(SHA256.HashData(contents)) != expected) return null;
            var features = JsonSerializer.Deserialize<Feature[]>(contents, JsonSerializerOptions.Web);
            return features is null ? null : new PlanetarySurveyRivers(features);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return null;
        }
    }

    public double[][][] Lines(double west, double south, double east, double north)
    {
        var width = east - west;
        if (width >= 45 && overview is not null) return overview.Value.Lines(west, south, east, north);
        if (width >= 11.25 && regional is not null) return regional.Value.Lines(west, south, east, north);
        var lines = new List<double[][]>();
        foreach (var index in Indices(west, south, east, north).Order())
        {
            var segment = segments[index];
            var first = 0d;
            var last = 1d;
            var dx = segment.East - segment.West;
            var dy = segment.North - segment.South;
            if (!Clip(-dx, segment.West - west, ref first, ref last)
                || !Clip(dx, east - segment.West, ref first, ref last)
                || !Clip(-dy, segment.South - south, ref first, ref last)
                || !Clip(dy, north - segment.South, ref first, ref last))
                continue;
            lines.Add([Point(first), Point(last)]);
            if (lines.Count == 1400) break;

            double[] Point(double station) =>
            [
                (segment.West + station * dx - west) / (east - west),
                (north - (segment.South + station * dy)) / (north - south),
            ];
        }
        return [.. lines];
    }

    public string? NameNear(double longitude, double latitude, double radiusKm)
    {
        const double kilometresPerDegree = 111.2;
        var northSouth = radiusKm / kilometresPerDegree;
        var widthScale = Math.Max(0.04, Math.Cos(double.DegreesToRadians(latitude)));
        var eastWest = northSouth / widthScale;
        string? best = null;
        var bestDistance = northSouth;
        foreach (var index in Indices(longitude - eastWest, latitude - northSouth, longitude + eastWest, latitude + northSouth))
        {
            var segment = segments[index];
            var x = (segment.West - longitude) * widthScale;
            var y = segment.South - latitude;
            var dx = (segment.East - segment.West) * widthScale;
            var dy = segment.North - segment.South;
            var norm = dx * dx + dy * dy;
            var station = norm == 0 ? 0 : Math.Clamp(-(x * dx + y * dy) / norm, 0, 1);
            var distance = double.Hypot(x + station * dx, y + station * dy);
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = segment.Name;
        }
        return best;
    }

    private static PlanetarySurveyRivers Generalize(Feature[] features, double tolerance) =>
        new([.. features.Select(feature => feature with { Coordinates = Simplify(feature.Coordinates, tolerance) })],
            prepareOverviews: false);

    private static double[][] Simplify(double[][] points, double tolerance)
    {
        if (points is not { Length: > 2 } || points.Any(point => !IsCoordinate(point))) return points;
        var keep = new bool[points.Length];
        keep[0] = keep[^1] = true;
        var remaining = new Stack<(int Start, int End)>();
        remaining.Push((0, points.Length - 1));
        while (remaining.TryPop(out var span))
        {
            var start = points[span.Start];
            var end = points[span.End];
            var dx = Math.IEEERemainder(end[0] - start[0], 360);
            var dy = end[1] - start[1];
            var norm = dx * dx + dy * dy;
            var largest = tolerance * tolerance;
            var best = -1;
            for (var index = span.Start + 1; index < span.End; index++)
            {
                var x = Math.IEEERemainder(points[index][0] - start[0], 360);
                var y = points[index][1] - start[1];
                var station = norm == 0 ? 0 : Math.Clamp((x * dx + y * dy) / norm, 0, 1);
                x -= station * dx;
                y -= station * dy;
                var error = x * x + y * y;
                if (error <= largest) continue;
                largest = error;
                best = index;
            }
            if (best < 0) continue;
            keep[best] = true;
            remaining.Push((span.Start, best));
            remaining.Push((best, span.End));
        }
        return [.. points.Where((point, index) => keep[index])];
    }

    private void Add(Segment segment)
    {
        var index = segments.Count;
        segments.Add(segment);
        for (var y = Y(Math.Min(segment.South, segment.North)); y <= Y(Math.Max(segment.South, segment.North)); y++)
        {
            for (var x = X(Math.Min(segment.West, segment.East)); x <= X(Math.Max(segment.West, segment.East)); x++)
            {
                var key = y * Columns + x;
                if (!bins.TryGetValue(key, out var list)) bins[key] = list = [];
                list.Add(index);
            }
        }
    }

    private HashSet<int> Indices(double west, double south, double east, double north)
    {
        var found = new HashSet<int>();
        for (var y = Y(south); y <= Y(north); y++)
            for (var x = X(west); x <= X(east); x++)
                if (bins.TryGetValue(y * Columns + x, out var entries)) found.UnionWith(entries);
        return found;
    }

    private static bool Clip(double p, double q, ref double low, ref double high)
    {
        if (p == 0) return q >= 0;
        var distance = q / p;
        if (p < 0) low = Math.Max(low, distance);
        else high = Math.Min(high, distance);
        return low <= high;
    }

    private static int X(double longitude) => Math.Clamp((int)((longitude + 180) / DegreesPerBin), 0, Columns - 1);
    private static int Y(double latitude) => Math.Clamp((int)((latitude + 90) / DegreesPerBin), 0, Rows - 1);
    private static bool IsCoordinate(double[]? point) => point is [>= -180 and <= 180, >= -90 and <= 90];
    private sealed record Feature(string Name, double[][] Coordinates);
    private sealed record Segment(string Name, double West, double South, double East, double North);
}
