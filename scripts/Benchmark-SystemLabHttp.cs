#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:project ../src/Quasar.Server/Quasar.Server.csproj
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Quasar.Server;
using Quasar.Simulation;

var samples = args.Length == 1 ? int.Parse(args[0]) : 100;
if (args.Length > 1 || samples < 1)
    throw new ArgumentException("Usage: Benchmark-SystemLabHttp.cs [samples]");

var root = Directory.CreateTempSubdirectory("quasar-http-baseline-");
try
{
    var settings = Path.Combine(root.FullName, "settings.json");
    var data = Path.Combine(root.FullName, "data");
    File.WriteAllText(settings, """{"autosave":{"enabled":false},"saveOnShutdown":false}""");
    Directory.CreateDirectory(Path.Combine(root.FullName, "wwwroot"));
    await Run(settings, data);
}
finally
{
    SqliteConnection.ClearAllPools();
    root.Delete(recursive: true);
}

async Task Run(string settings, string data)
{
    await using var app = QuasarHost.Build(["--urls", "http://127.0.0.1:0", "--contentRoot", root.FullName,
        "--Persistence:DataRoot", data, "--Persistence:SettingsFile", settings,
        "--Quasar:Geography:DataRoot", Path.Combine(root.FullName, "empty-geography"),
        "--Logging:LogLevel:Default", "Warning"]);
    await app.StartAsync();
    try
    {
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        await MeasureBaseline(address, data);
    }
    finally
    {
        await app.StopAsync();
    }
}

async Task MeasureBaseline(string address, string data)
{
    using var client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None })
    {
        BaseAddress = new(address),
        Timeout = TimeSpan.FromSeconds(15),
    };
    var status = await client.GetFromJsonAsync<JsonElement>("api/campaigns/status");
    using var request = new HttpRequestMessage(HttpMethod.Post, "api/campaigns/new");
    request.Headers.Add("Origin", address);
    request.Content = JsonContent.Create(new
    {
        displayName = "Fresh Sol benchmark",
        instanceId = status.GetProperty("instanceId"),
        revision = status.GetProperty("revision"),
    });
    var started = Stopwatch.GetTimestamp();
    using var created = await client.SendAsync(request);
    created.EnsureSuccessStatusCode();
    var createMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}; {samples} warm loopback samples per route.");
    Console.WriteLine($"New Sol campaign POST, including first SQLite checkpoint: {createMs:F3} ms wall (single cold observation).");
    var campaignPath = Directory.GetFiles(data, "*.db").Single();
    using (var database = new SqliteConnection(new SqliteConnectionStringBuilder
           { DataSource = campaignPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
    {
        database.Open();
        using var command = database.CreateCommand();
        command.CommandText = "SELECT length(payload) FROM checkpoints ORDER BY sequence DESC LIMIT 1";
        var wal = new FileInfo(campaignPath + "-wal");
        Console.WriteLine($"First checkpoint: {command.ExecuteScalar()} payload bytes, "
            + $"{new FileInfo(campaignPath).Length} SQLite bytes, {(wal.Exists ? wal.Length : 0)} WAL bytes.");
    }

    const string snapshot = "api/lab";
    var tile = $"api/lab/planets/{PlanetaryGeography.ShowcaseId}/geography/tiles/0/0/0";
    await Measure(snapshot, "identity");
    await Measure(tile, "identity");
    await Measure(tile, "gzip");

    async Task Measure(string route, string encoding)
    {
        var observations = new (double Milliseconds, int Bytes, string Encoding)[samples];
        for (var index = -12; index < observations.Length; index++)
        {
            using var read = new HttpRequestMessage(HttpMethod.Get, route);
            read.Headers.AcceptEncoding.ParseAdd(encoding);
            var time = Stopwatch.GetTimestamp();
            using var response = await client.SendAsync(read);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync();
            if (index >= 0)
                observations[index] = (Stopwatch.GetElapsedTime(time).TotalMilliseconds, bytes.Length,
                    string.Join(",", response.Content.Headers.ContentEncoding.DefaultIfEmpty("identity")));
        }
        var times = observations.Select(observation => observation.Milliseconds).Order().ToArray();
        if (observations.Any(observation => observation.Bytes != observations[0].Bytes || observation.Encoding != encoding))
            throw new InvalidOperationException($"Unexpected response size or compression for {route}.");
        Console.WriteLine($"{route} {encoding}: {observations[0].Bytes} response body bytes, "
            + $"p50 {Percentile(.5):F3} ms, p95 {Percentile(.95):F3} ms, p99 {Percentile(.99):F3} ms wall.");

        double Percentile(double quantile) => times[(int)Math.Ceiling(times.Length * quantile) - 1];
    }
}
