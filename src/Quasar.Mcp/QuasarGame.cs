using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Quasar.Mcp;

internal sealed partial class QuasarGame(
    HttpClient api,
    ICollection<EndpointDataSource> endpoints,
    IServiceProviderIsService serviceCheck,
    bool live) : IDisposable
{
    public const int DefaultMaxOutputCharacters = 12_000;
    public const int HardMaxOutputCharacters = 24_000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions JsonOmitNulls = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly SemaphoreSlim writes = new(1);
    private readonly RouteInspector inspector = new(endpoints, serviceCheck);

    public string ClientId { get; } = Guid.NewGuid().ToString();
    public bool Live { get; } = live;
    public string Target => Live ? "live" : "disposable";

    public static bool TryLiveOrigin(string input, out Uri? origin)
    {
        origin = null;
        if (!Uri.TryCreate(input, UriKind.Absolute, out var parsed) || parsed.Scheme != Uri.UriSchemeHttps
            || !parsed.IdnHost.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase)
            || parsed.AbsolutePath != "/" || parsed.UserInfo.Length != 0 || parsed.Query.Length != 0 || parsed.Fragment.Length != 0)
            return false;
        origin = parsed;
        return true;
    }

    public string[] Routes(string? prefix) => inspector.ListRoutes(prefix, IsGameRoute);

    public object[] GroupedRoutes(string? prefix) => inspector.GroupRoutes(prefix, IsGameRoute);

    public object[] DescribeRoutes(string? path, string? prefix, int maxResults = 12) =>
        inspector.DescribeRoutes(path, prefix, IsGameRoute, maxResults);

    public async Task<CallToolResult> Mutate(Func<Task<CallToolResult>> action, CancellationToken cancellationToken)
    {
        await writes.WaitAsync(cancellationToken);
        try { return await action(); }
        finally { writes.Release(); }
    }

    public async Task<GameResponse> Send(HttpMethod method, string path, object? body, Dictionary<string, string?>? query,
        CancellationToken cancellationToken)
    {
        if (!ApiPath().IsMatch(path) || path.Split('/').Any(segment => segment is "." or "..") || !IsGameRoute(path))
            return new(400, JsonSerializer.SerializeToElement(new
            {
                error = "Use a Quasar game API path from quasar_routes. Put query parameters in query."
            }, Json));

        using var request = new HttpRequestMessage(method, query is null ? path : QueryHelpers.AddQueryString(path, query));
        if (method == HttpMethod.Post)
        {
            request.Headers.Add("Origin", api.BaseAddress!.GetLeftPart(UriPartial.Authority));
            request.Content = JsonContent.Create(body, options: Json);
        }
        using var response = await api.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        JsonElement? data = null;
        if (buffer.Length > 0 && response.Content.Headers.ContentType?.MediaType is "application/json" or "application/problem+json")
        {
            buffer.Position = 0;
            using var parsed = await JsonDocument.ParseAsync(buffer, cancellationToken: cancellationToken);
            data = parsed.RootElement.Clone();
        }
        return new((int)response.StatusCode, data);
    }

    public static CallToolResult Result(
        GameResponse response,
        string[]? select = null,
        bool shape = false,
        bool omitNulls = false,
        int? maxChars = null,
        object? extraDelta = null)
    {
        var limit = ClampLimit(maxChars);
        var value = response.Data;

        if (response.Succeeded && value is { } document)
        {
            if (shape)
            {
                return Text(new
                {
                    status = response.Status,
                    shape = JsonQuery.Outline(document, maxDepth: 3)
                }, maxChars: limit);
            }

            if (select is { Length: > 0 })
            {
                var (selected, missingPointers) = JsonQuery.Select(document, select, omitNulls);
                if (extraDelta is not null)
                {
                    return Text(new
                    {
                        status = response.Status,
                        data = selected,
                        missingPointers,
                        delta = extraDelta
                    }, maxChars: limit);
                }

                return Text(new
                {
                    status = response.Status,
                    data = selected,
                    missingPointers
                }, maxChars: limit);
            }
        }

        object? payloadData = value is { } doc && omitNulls ? JsonQuery.ToNode(doc, omitNulls: true) : value;
        var envelope = extraDelta is null
            ? (object)new { status = response.Status, data = payloadData }
            : new { status = response.Status, data = payloadData, delta = extraDelta };

        var result = JsonSerializer.Serialize(envelope, Json);
        if (result.Length <= limit)
            return Content(result, !response.Succeeded);

        var outline = value is { } largeDoc ? JsonQuery.Outline(largeDoc, maxDepth: 2) : null;
        var omittedPayload = new
        {
            status = response.Status,
            responseOmitted = true,
            chars = result.Length,
            keys = value is { ValueKind: JsonValueKind.Object } obj
                ? obj.EnumerateObject().Select(property => property.Name).Take(50).ToArray() : null,
            count = value is { ValueKind: JsonValueKind.Array } array ? array.GetArrayLength() : (int?)null,
            shape = outline,
            detail = $"Response ({result.Length} chars) exceeds output limit ({limit} chars). Use select (pointers, /*/{{a,b}}, [k=v], [-5:]) or shape:true. "
                + "If this was a POST, inspect resulting state before issuing another command."
        };
        var omittedJson = JsonSerializer.Serialize(omittedPayload, JsonOmitNulls);
        if (omittedJson.Length <= HardMaxOutputCharacters)
            return Content(omittedJson, !response.Succeeded);

        return Text(new
        {
            status = response.Status,
            responseOmitted = true,
            chars = result.Length,
            keys = value is { ValueKind: JsonValueKind.Object } objFallback
                ? objFallback.EnumerateObject().Select(property => property.Name).Take(50).ToArray() : null,
            count = value is { ValueKind: JsonValueKind.Array } arrFallback ? arrFallback.GetArrayLength() : (int?)null,
            shape = value is { } dFallback ? JsonQuery.Outline(dFallback, maxDepth: 1) : null,
            detail = "Response exceeds the tool output limit. Narrow your select pointers or page size."
        }, !response.Succeeded, omitNulls: true, maxChars: HardMaxOutputCharacters);
    }

    public static CallToolResult Text(object value, bool isError = false, bool omitNulls = false, int? maxChars = null)
    {
        var limit = ClampLimit(maxChars);
        var result = JsonSerializer.Serialize(value, omitNulls ? JsonOmitNulls : Json);
        return result.Length <= limit
            ? Content(result, isError)
            : Content("""{"responseOmitted":true,"detail":"Use fewer or narrower select expressions or a smaller page. If this was a POST, inspect state before issuing another command."}""", isError);
    }

    public static int ClampLimit(int? maxChars) =>
        maxChars is { } requested
            ? Math.Clamp(requested, 1_000, HardMaxOutputCharacters)
            : DefaultMaxOutputCharacters;

    private static CallToolResult Content(string text, bool isError) =>
        new() { IsError = isError, Content = [new TextContentBlock { Text = text }] };

    public bool IsGameRoute(string path)
    {
        var route = new Microsoft.AspNetCore.Http.PathString(path);
        return route == "/api/health"
            || route.StartsWithSegments("/api/lab")
            || route.StartsWithSegments("/api/campaigns")
            || route.StartsWithSegments("/api/universe")
            || route.StartsWithSegments("/api/shell")
            || route.StartsWithSegments("/api/torch-designer")
            || (!Live && route.StartsWithSegments("/api/graph-studio")
                && !path.Split('/').Contains("publish", StringComparer.OrdinalIgnoreCase));
    }

    [GeneratedRegex(@"\A/api/[a-zA-Z0-9/_:.\-]+\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ApiPath();

    public void Dispose() => writes.Dispose();
}

internal sealed record GameResponse(int Status, JsonElement? Data)
{
    public bool Succeeded => Status is >= 200 and < 300;
}
