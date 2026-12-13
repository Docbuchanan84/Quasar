using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Quasar.Mcp;
using Quasar.Server;

Uri? liveUrl = null;
if (args.Length != 0)
{
    if (args.Length != 2 || args[0] != "--live-url" || !QuasarGame.TryLiveOrigin(args[1], out liveUrl))
    {
        Console.Error.WriteLine("Usage: Quasar.Mcp [--live-url https://host.tailnet.ts.net[:port]]");
        return 2;
    }
}

var sandbox = Directory.CreateTempSubdirectory("quasar-mcp-");
try
{
    var game = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        ApplicationName = typeof(QuasarHost).Assembly.GetName().Name,
        ContentRootPath = AppContext.BaseDirectory,
        EnvironmentName = Environments.Production
    });
    game.WebHost.UseTestServer();
    game.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Persistence:DataRoot"] = Path.Combine(sandbox.FullName, "saves"),
        ["Persistence:SettingsFile"] = Path.Combine(sandbox.FullName, "settings.json"),
        ["Quasar:GraphStudio:DataRoot"] = Path.Combine(sandbox.FullName, "graph-studio"),
        ["Quasar:Geography:DataRoot"] = Path.Combine(sandbox.FullName, "geography")
    });
    game.Logging.ClearProviders();
    await using var app = QuasarHost.Build(game);
    await app.StartAsync();
    try
    {
        using var api = liveUrl is null ? app.GetTestClient() : new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        })
        {
            BaseAddress = liveUrl
        };
        var serviceCheck = app.Services.GetRequiredService<IServiceProviderIsService>();
        using var quasarGame = new QuasarGame(api, ((IEndpointRouteBuilder)app).DataSources, serviceCheck, liveUrl is not null);
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSingleton(quasarGame);
        builder.Services.AddMcpServer(options =>
        {
            options.ServerInfo = new() { Name = liveUrl is null ? "quasar" : "quasar-live", Version = "1.1.0" };
            options.ServerInstructions = (liveUrl is null
                ? "Play and test a disposable Quasar campaign. Start with quasar_start or quasar_status. "
                : "This connection controls the owner's live Quasar campaign over Tailscale. Start with quasar_status. Apply gameplay actions requested by the owner. ")
                + "Prefer quasar_brief for campaign overviews, quasar_batch to combine reads, quasar_routes(path:..., describe:true) to inspect endpoint contracts, "
                + "and select expressions (/*/{a,b}, [k=v], [-5:]) or shape:true to minimize token use. Review course previews before committing.";
        }).WithStdioServerTransport().WithTools<QuasarTools>();
        using var host = builder.Build();
        await host.RunAsync();
    }
    finally
    {
        await app.StopAsync();
    }
}
finally
{
    try { sandbox.Delete(recursive: true); }
    catch (IOException error) { Console.Error.WriteLine($"Quasar sandbox cleanup failed: {error.Message}"); }
    catch (UnauthorizedAccessException error) { Console.Error.WriteLine($"Quasar sandbox cleanup failed: {error.Message}"); }
}
return 0;
