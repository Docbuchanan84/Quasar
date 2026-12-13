using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using ModelContextProtocol.Protocol;

namespace Quasar.Mcp;

internal sealed partial class QuasarGame(HttpClient api, ICollection<EndpointDataSource> endpoints, bool live) : IDisposable
{
    private const int MaxOutputCharacters = 24_000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim writes = new(1);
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

    public string[] Routes(string? prefix) =>
        [.. endpoints.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .SelectMany(endpoint =>
            {
                var path = endpoint.RoutePattern.RawText;
                var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
                return path is not null && IsGameRoute(path) && methods is not null
                    && (prefix is null || path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    ? methods.Where(method => method is "GET" or "POST").Select(method => $"{method} {path}")
                    : [];
            })
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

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

    public static CallToolResult Result(GameResponse response, string[]? select = null)
    {
        var value = response.Data;
        if (response.Succeeded && value is { } document && select is { Length: > 0 })
        {
            var selected = new Dictionary<string, JsonElement?>();
            foreach (var pointer in select)
                selected[pointer] = ValueAt(document, pointer);
            return Text(new
            {
                status = response.Status,
                data = selected,
                missingPointers = selected.Where(entry => entry.Value is null).Select(entry => entry.Key).ToArray()
            });
        }
        var result = JsonSerializer.Serialize(new { status = response.Status, data = value }, Json);
        return result.Length <= MaxOutputCharacters
            ? Content(result, !response.Succeeded)
            : Text(new
            {
                status = response.Status,
                responseOmitted = true,
                keys = value is { ValueKind: JsonValueKind.Object } obj
                    ? obj.EnumerateObject().Select(property => property.Name).Take(50).ToArray() : null,
                count = value is { ValueKind: JsonValueKind.Array } array ? array.GetArrayLength() : (int?)null,
                detail = "Response is larger than the tool output limit. Read selected JSON pointers or request a smaller page. "
                    + "If this was a POST, check the resulting state before issuing any further command."
            }, !response.Succeeded);
    }

    public static CallToolResult Text(object value, bool isError = false)
    {
        var result = JsonSerializer.Serialize(value, Json);
        return result.Length <= MaxOutputCharacters
            ? Content(result, isError)
            : Content("""{"responseOmitted":true,"detail":"Use fewer or narrower JSON pointers or a smaller page. If this was a POST, inspect state before issuing another command."}""", isError);
    }

    private static CallToolResult Content(string text, bool isError) =>
        new() { IsError = isError, Content = [new TextContentBlock { Text = text }] };

    private static JsonElement? ValueAt(JsonElement value, string pointer)
    {
        if (pointer.Length == 0) return value;
        if (!pointer.StartsWith('/')) return null;
        foreach (var token in pointer[1..].Split('/'))
        {
            var key = token.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var property))
                value = property;
            else if (value.ValueKind == JsonValueKind.Array
                && int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                && index < value.GetArrayLength())
                value = value[index];
            else return null;
        }
        return value;
    }

    private bool IsGameRoute(string path)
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
