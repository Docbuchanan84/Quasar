using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Quasar.Mcp;

/// <summary>
/// Reflects on ASP.NET Minimal API route endpoints in-process so agents can inspect
/// query parameters, route parameters, JSON request body contracts, and grouped prefixes
/// without reading server C# source files.
/// </summary>
internal sealed class RouteInspector(
    ICollection<EndpointDataSource> endpoints,
    IServiceProviderIsService serviceCheck)
{
    private static readonly HashSet<Type> FrameworkTypes =
    [
        typeof(HttpContext),
        typeof(HttpRequest),
        typeof(HttpResponse),
        typeof(CancellationToken),
        typeof(Stream),
        typeof(System.IO.Pipelines.PipeReader),
        typeof(System.Security.Claims.ClaimsPrincipal)
    ];

    public string[] ListRoutes(string? prefix, Func<string, bool> isGameRoute) =>
        [.. CollectEndpoints(isGameRoute)
            .Where(item => prefix is null || item.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(item => $"{item.Method} {item.Path}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    public object[] GroupRoutes(string? prefix, Func<string, bool> isGameRoute)
    {
        var routes = CollectEndpoints(isGameRoute)
            .Where(item => prefix is null || item.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();

        return [.. routes
            .GroupBy(item => PrefixBucket(item.Path), StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => (object)new
            {
                prefix = group.Key,
                count = group.Select(entry => $"{entry.Method} {entry.Path}").Distinct(StringComparer.Ordinal).Count(),
                methods = group.Select(entry => entry.Method).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()
            })];
    }

    public object[] DescribeRoutes(string? path, string? prefix, Func<string, bool> isGameRoute, int maxResults = 12)
    {
        string? filterMethod = null;
        string? filterPath = null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            var trimmed = path.Trim();
            var space = trimmed.IndexOf(' ');
            if (space > 0)
            {
                filterMethod = trimmed[..space].Trim().ToUpperInvariant();
                filterPath = trimmed[(space + 1)..].Trim().TrimEnd('/');
            }
            else
            {
                filterPath = trimmed.TrimEnd('/');
            }
        }

        var matched = CollectEndpoints(isGameRoute)
            .Where(item =>
            {
                if (filterMethod is not null && !string.Equals(item.Method, filterMethod, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (filterPath is not null)
                {
                    var normalized = item.Path.TrimEnd('/');
                    return string.Equals(normalized, filterPath, StringComparison.OrdinalIgnoreCase);
                }
                return prefix is null || item.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
            })
            .OrderBy(item => item.Path, StringComparer.Ordinal)
            .ThenBy(item => item.Method, StringComparer.Ordinal)
            .Take(Math.Clamp(maxResults, 1, 20))
            .ToList();

        var nullability = new NullabilityInfoContext();
        return [.. matched.Select(item => DescribeEndpoint(item.Method, item.Path, item.Endpoint, nullability))];
    }

    private IEnumerable<(string Method, string Path, RouteEndpoint Endpoint)> CollectEndpoints(Func<string, bool> isGameRoute)
    {
        foreach (var source in endpoints)
        {
            foreach (var endpoint in source.Endpoints.OfType<RouteEndpoint>())
            {
                var rawPath = endpoint.RoutePattern.RawText;
                var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
                if (rawPath is null || methods is null || !isGameRoute(rawPath))
                    continue;

                foreach (var method in methods)
                {
                    if (method is "GET" or "POST")
                        yield return (method, rawPath, endpoint);
                }
            }
        }
    }

    private object DescribeEndpoint(string method, string path, RouteEndpoint endpoint, NullabilityInfoContext nullability)
    {
        var routeParamNames = endpoint.RoutePattern.Parameters
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var handler = endpoint.Metadata.GetMetadata<MethodInfo>();
        if (handler is null)
            return new { method, path, note = "No handler metadata available." };

        var routeParams = new List<object>();
        var queryParams = new List<object>();
        object? bodySchema = null;

        foreach (var param in handler.GetParameters())
        {
            if (IsInjectedServiceOrFramework(param))
                continue;

            var name = param.Name ?? "arg";
            var isRequired = IsRequiredParameter(param, nullability);
            var typeLabel = FormatTypeName(param.ParameterType);

            if (param.GetCustomAttribute<FromBodyAttribute>() is not null
                || (method == "POST" && !IsSimpleType(param.ParameterType) && !routeParamNames.Contains(name)))
            {
                bodySchema = DescribeObjectType(param.ParameterType, nullability, depth: 0);
                continue;
            }

            if (routeParamNames.Contains(name) || param.GetCustomAttribute<FromRouteAttribute>() is not null)
            {
                routeParams.Add(new { name, type = typeLabel });
                continue;
            }

            var queryName = param.GetCustomAttribute<FromQueryAttribute>()?.Name ?? name;
            var enumValues = GetEnumValues(param.ParameterType);
            var entry = new Dictionary<string, object?>
            {
                ["name"] = queryName,
                ["type"] = typeLabel,
                ["required"] = isRequired
            };
            if (param.HasDefaultValue && param.DefaultValue is not null)
                entry["default"] = param.DefaultValue;
            if (enumValues is not null)
                entry["values"] = enumValues;
            queryParams.Add(entry);
        }

        var responseSchema = DescribeReturnType(handler.ReturnType, nullability);

        var result = new Dictionary<string, object?>
        {
            ["method"] = method,
            ["path"] = path
        };
        if (routeParams.Count > 0) result["routeParams"] = routeParams;
        if (queryParams.Count > 0) result["queryParams"] = queryParams;
        if (bodySchema is not null) result["body"] = bodySchema;
        if (responseSchema is not null) result["response"] = responseSchema;
        return result;
    }

    private bool IsInjectedServiceOrFramework(ParameterInfo param)
    {
        if (param.GetCustomAttribute<FromServicesAttribute>() is not null)
            return true;

        var type = param.ParameterType;
        if (FrameworkTypes.Contains(type))
            return true;

        if (!IsSimpleType(type) && serviceCheck.IsService(type))
            return true;

        return false;
    }

    private static object? DescribeReturnType(Type returnType, NullabilityInfoContext nullability)
    {
        var unwrapped = UnwrapTaskType(returnType);
        if (unwrapped == typeof(void) || typeof(IResult).IsAssignableFrom(unwrapped))
            return null;

        if (IsSimpleType(unwrapped))
            return FormatTypeName(unwrapped);

        return DescribeObjectType(unwrapped, nullability, depth: 1);
    }

    private static Type UnwrapTaskType(Type type)
    {
        if (type == typeof(Task) || type == typeof(ValueTask))
            return typeof(void);
        if (type.IsGenericType)
        {
            var def = type.GetGenericTypeDefinition();
            if (def == typeof(Task<>) || def == typeof(ValueTask<>))
                return type.GetGenericArguments()[0];
        }
        return type;
    }

    private static object DescribeObjectType(Type type, NullabilityInfoContext nullability, int depth)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (IsSimpleType(underlying))
            return FormatTypeName(type);

        if (TryGetDictionaryTypes(underlying, out var keyType, out var valType))
            return $"map<{FormatTypeName(keyType)}, {FormatTypeName(valType)}>";

        if (TryGetElementType(underlying, out var elementType))
        {
            if (depth >= 2 || IsSimpleType(elementType))
                return $"array<{FormatTypeName(elementType)}>";
            return new { arrayOf = DescribeObjectType(elementType, nullability, depth + 1) };
        }

        if (depth >= 3)
            return underlying.Name;

        // For C# records (like UniverseEndpoints' private sealed records), prefer the primary
        // constructor parameters + writable properties so computed get-only properties (like Version)
        // are omitted from the JSON request schema.
        var ctorParams = SelectPrimaryConstructorParameters(underlying);
        var fields = new Dictionary<string, object?>(StringComparer.Ordinal);

        if (ctorParams.Count > 0)
        {
            foreach (var p in ctorParams)
            {
                var prop = underlying.GetProperty(p.Name ?? string.Empty,
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (prop?.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition == JsonIgnoreCondition.Always)
                    continue;

                var jsonName = prop?.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                    ?? JsonNamingPolicy.CamelCase.ConvertName(p.Name ?? "field");
                var required = !p.HasDefaultValue && IsRequiredParameter(p, nullability);
                fields[jsonName] = FormatFieldSchema(p.ParameterType, required, p.HasDefaultValue ? p.DefaultValue : null, nullability, depth);
            }
        }
        else
        {
            foreach (var prop in underlying.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!prop.CanRead) continue;
                if (depth == 0 && !prop.CanWrite) continue;
                if (prop.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition == JsonIgnoreCondition.Always)
                    continue;

                var jsonName = prop.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                    ?? JsonNamingPolicy.CamelCase.ConvertName(prop.Name);
                var required = IsRequiredProperty(prop, nullability);
                fields[jsonName] = FormatFieldSchema(prop.PropertyType, required, defaultValue: null, nullability, depth);
            }
        }

        return fields;
    }

    private static object FormatFieldSchema(
        Type type,
        bool required,
        object? defaultValue,
        NullabilityInfoContext nullability,
        int depth)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        var enumValues = GetEnumValues(underlying);

        if (IsSimpleType(underlying))
        {
            var suffix = required ? string.Empty : "?";
            var typeStr = FormatTypeName(underlying) + suffix;
            if (enumValues is not null)
                return $"{typeStr} ({string.Join("|", enumValues)})";
            if (defaultValue is not null)
                return $"{typeStr} = {FormatDefault(defaultValue)}";
            return typeStr;
        }

        if (TryGetDictionaryTypes(underlying, out var keyType, out var valType))
            return $"map<{FormatTypeName(keyType)}, {FormatTypeName(valType)}>{(required ? string.Empty : "?")}";

        if (TryGetElementType(underlying, out var elemType))
        {
            if (depth >= 2 || IsSimpleType(elemType))
                return $"array<{FormatTypeName(elemType)}>{(required ? string.Empty : "?")}";
            return new { arrayOf = DescribeObjectType(elemType, nullability, depth + 1), required };
        }

        if (depth >= 2)
            return underlying.Name + (required ? string.Empty : "?");

        return DescribeObjectType(underlying, nullability, depth + 1);
    }

    private static IReadOnlyList<ParameterInfo> SelectPrimaryConstructorParameters(Type type)
    {
        var ctors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (ctors.Length == 0) return [];
        var best = ctors.OrderByDescending(c => c.GetParameters().Length).First();
        var parameters = best.GetParameters();
        if (parameters.Length == 0) return [];

        // Confirm it matches record/DTO constructor pattern (parameters map to public properties).
        var propNames = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return parameters.All(p => p.Name is not null && propNames.Contains(p.Name))
            ? parameters
            : [];
    }

    private static bool IsRequiredParameter(ParameterInfo param, NullabilityInfoContext nullability)
    {
        if (param.HasDefaultValue) return false;
        if (Nullable.GetUnderlyingType(param.ParameterType) is not null) return false;
        if (param.ParameterType.IsValueType) return true;
        var info = nullability.Create(param);
        return info.ReadState != NullabilityState.Nullable;
    }

    private static bool IsRequiredProperty(PropertyInfo prop, NullabilityInfoContext nullability)
    {
        if (Nullable.GetUnderlyingType(prop.PropertyType) is not null) return false;
        if (prop.PropertyType.IsValueType) return true;
        var info = nullability.Create(prop);
        return info.ReadState != NullabilityState.Nullable;
    }

    private static bool IsSimpleType(Type type)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        return t.IsPrimitive
            || t.IsEnum
            || t == typeof(string)
            || t == typeof(decimal)
            || t == typeof(Guid)
            || t == typeof(DateTime)
            || t == typeof(DateTimeOffset)
            || t == typeof(TimeSpan)
            || t == typeof(Uri);
    }

    private static bool TryGetDictionaryTypes(Type type, out Type keyType, out Type valType)
    {
        keyType = typeof(object);
        valType = typeof(object);
        if (type.IsGenericType)
        {
            var def = type.GetGenericTypeDefinition();
            if (def == typeof(Dictionary<,>) || def == typeof(IDictionary<,>) || def == typeof(IReadOnlyDictionary<,>))
            {
                var args = type.GetGenericArguments();
                keyType = args[0];
                valType = args[1];
                return true;
            }
        }
        return false;
    }

    private static bool TryGetElementType(Type type, out Type elementType)
    {
        elementType = typeof(object);
        if (type == typeof(string)) return false;
        if (type.IsArray)
        {
            elementType = type.GetElementType()!;
            return true;
        }
        if (type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type))
        {
            var args = type.GetGenericArguments();
            if (args.Length == 1)
            {
                elementType = args[0];
                return true;
            }
        }
        return false;
    }

    private static string[]? GetEnumValues(Type type)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        return t.IsEnum ? Enum.GetNames(t) : null;
    }

    private static string FormatTypeName(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type);
        var t = underlying ?? type;
        if (t == typeof(string)) return "string";
        if (t == typeof(int) || t == typeof(short) || t == typeof(byte)) return "int";
        if (t == typeof(long)) return "long";
        if (t == typeof(double) || t == typeof(float) || t == typeof(decimal)) return "number";
        if (t == typeof(bool)) return "bool";
        if (t == typeof(Guid)) return "uuid";
        if (t == typeof(DateTimeOffset) || t == typeof(DateTime)) return "datetime";
        if (t.IsEnum) return "enum:" + t.Name;
        if (TryGetElementType(t, out var elem)) return $"array<{FormatTypeName(elem)}>";
        return t.Name;
    }

    private static string FormatDefault(object value) => value switch
    {
        bool b => b ? "true" : "false",
        string s => $"\"{s}\"",
        _ => value.ToString() ?? string.Empty
    };

    private static string PrefixBucket(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 2)
            return "/" + string.Join('/', parts);
        if (parts[0].Equals("api", StringComparison.OrdinalIgnoreCase)
            && parts[1].Equals("universe", StringComparison.OrdinalIgnoreCase)
            && parts.Length >= 3)
            return $"/{parts[0]}/{parts[1]}/{parts[2]}";
        return $"/{parts[0]}/{parts[1]}";
    }
}
