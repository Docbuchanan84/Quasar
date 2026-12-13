using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Quasar.Mcp;

/// <summary>
/// Evaluates RFC 6901 JSON pointers plus compact token-saving query extensions:
/// array wildcards (*), equality filters ([field=val], [field!=val]),
/// array slices ([start:end], [-5:]), multi-field projections ({a,b,nested/c}),
/// null-property stripping, and structural outlines.
/// </summary>
internal static class JsonQuery
{
    public static (Dictionary<string, JsonNode?> Selected, string[] MissingPointers) Select(
        JsonElement root,
        string[] expressions,
        bool omitNulls = true)
    {
        var selected = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var raw in expressions)
        {
            if (string.IsNullOrEmpty(raw))
            {
                selected[raw ?? string.Empty] = ToNode(root, omitNulls);
                continue;
            }

            if (TryEvaluate(root, raw, omitNulls, out var node))
            {
                selected[raw] = node;
            }
            else
            {
                selected[raw] = null;
                missing.Add(raw);
            }
        }

        return (selected, [.. missing]);
    }

    public static JsonNode? ToNode(JsonElement element, bool omitNulls)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return null;
            case JsonValueKind.Object:
                var obj = new JsonObject();
                foreach (var prop in element.EnumerateObject())
                {
                    if (omitNulls && prop.Value.ValueKind == JsonValueKind.Null)
                        continue;
                    obj[prop.Name] = ToNode(prop.Value, omitNulls);
                }
                return obj;
            case JsonValueKind.Array:
                var arr = new JsonArray();
                foreach (var item in element.EnumerateArray())
                    arr.Add(ToNode(item, omitNulls));
                return arr;
            default:
                return JsonNode.Parse(element.GetRawText());
        }
    }

    public static JsonNode Outline(JsonElement element, int maxDepth = 2)
    {
        var clampedDepth = Math.Clamp(maxDepth, 1, 5);
        return BuildOutline(element, clampedDepth, depth: 0);
    }

    private static JsonNode BuildOutline(JsonElement element, int maxDepth, int depth)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                {
                    var props = element.EnumerateObject().ToList();
                    if (depth >= maxDepth)
                    {
                        var sampleKeys = props.Take(10).Select(p => p.Name);
                        var suffix = props.Count > 10 ? ", ..." : string.Empty;
                        return JsonValue.Create($"obj({props.Count} keys: {string.Join(", ", sampleKeys)}{suffix})");
                    }

                    var node = new JsonObject();
                    var rawLen = element.GetRawText().Length;
                    if (depth == 0 || rawLen >= 500)
                        node["_chars"] = rawLen;

                    const int maxKeys = 40;
                    foreach (var prop in props.Take(maxKeys))
                        node[prop.Name] = BuildOutline(prop.Value, maxDepth, depth + 1);
                    if (props.Count > maxKeys)
                        node["_moreKeys"] = props.Count - maxKeys;
                    return node;
                }
            case JsonValueKind.Array:
                {
                    var count = element.GetArrayLength();
                    var rawLen = element.GetRawText().Length;
                    var sizePart = rawLen >= 250 ? $", ~{rawLen}ch" : string.Empty;
                    if (count == 0)
                        return JsonValue.Create("arr(0)");

                    var first = element[0];
                    var itemSummary = DescribeItemSample(first);
                    return JsonValue.Create($"arr({count}{sizePart}) [{itemSummary}]");
                }
            case JsonValueKind.String:
                {
                    var len = element.GetString()?.Length ?? 0;
                    return JsonValue.Create(len > 80 ? $"str({len}ch)" : "str");
                }
            case JsonValueKind.Number:
                return JsonValue.Create("num");
            case JsonValueKind.True:
            case JsonValueKind.False:
                return JsonValue.Create("bool");
            case JsonValueKind.Null:
                return JsonValue.Create("null");
            default:
                return JsonValue.Create("unknown");
        }
    }

    private static string DescribeItemSample(JsonElement item)
    {
        return item.ValueKind switch
        {
            JsonValueKind.Object => DescribeObjectKeys(item, maxKeys: 10),
            JsonValueKind.Array => $"arr({item.GetArrayLength()})",
            JsonValueKind.String => "str",
            JsonValueKind.Number => "num",
            JsonValueKind.True or JsonValueKind.False => "bool",
            JsonValueKind.Null => "null",
            _ => "any"
        };
    }

    private static string DescribeObjectKeys(JsonElement obj, int maxKeys)
    {
        var entries = new List<string>();
        var total = 0;
        foreach (var prop in obj.EnumerateObject())
        {
            total++;
            if (entries.Count < maxKeys)
            {
                var tag = prop.Value.ValueKind switch
                {
                    JsonValueKind.Object => "obj",
                    JsonValueKind.Array => $"arr({prop.Value.GetArrayLength()})",
                    JsonValueKind.String => "str",
                    JsonValueKind.Number => "num",
                    JsonValueKind.True or JsonValueKind.False => "bool",
                    JsonValueKind.Null => "null",
                    _ => "any"
                };
                entries.Add($"{prop.Name}:{tag}");
            }
        }

        var more = total > maxKeys ? $", +{total - maxKeys} more" : string.Empty;
        return "{" + string.Join(", ", entries) + more + "}";
    }

    private static bool TryEvaluate(JsonElement root, string expression, bool omitNulls, out JsonNode? result)
    {
        result = null;
        if (!expression.StartsWith('/'))
            return false;

        var segments = SplitSegments(expression[1..]);
        if (segments.Count == 0)
        {
            result = ToNode(root, omitNulls);
            return true;
        }

        return TryEvaluateSegments(root, segments, 0, omitNulls, out result);
    }

    private static bool TryEvaluateSegments(
        JsonElement current,
        List<string> segments,
        int index,
        bool omitNulls,
        out JsonNode? result)
    {
        if (index >= segments.Count)
        {
            result = ToNode(current, omitNulls);
            return true;
        }

        var segment = segments[index];

        // Multi-field projection on a single object: /{a,b,nested/c}
        if (segment.StartsWith('{') && segment.EndsWith('}') && segment.Length >= 2)
        {
            if (index != segments.Count - 1)
            {
                result = null;
                return false;
            }
            var fields = ParseProjectionFields(segment[1..^1]);
            if (fields.Length == 0 || current.ValueKind != JsonValueKind.Object)
            {
                result = null;
                return false;
            }

            var projected = new JsonObject();
            foreach (var field in fields)
            {
                if (TryResolveRelative(current, field, out var fieldVal))
                {
                    if (!omitNulls || fieldVal.ValueKind != JsonValueKind.Null)
                        projected[field] = ToNode(fieldVal, omitNulls);
                }
                else if (!omitNulls)
                {
                    projected[field] = null;
                }
            }
            result = projected;
            return true;
        }

        // Wildcard over array: /*/...
        if (segment == "*")
        {
            if (current.ValueKind != JsonValueKind.Array)
            {
                result = null;
                return false;
            }

            var items = new List<JsonElement>(current.GetArrayLength());
            foreach (var item in current.EnumerateArray())
                items.Add(item);
            result = EvaluateOverCollection(items, segments, index + 1, omitNulls);
            return true;
        }

        // Bracket filter or slice: prop[field=val], prop[0:10], [field=val], [-5:]
        var bracketStart = segment.IndexOf('[');
        if (bracketStart >= 0 && segment.EndsWith(']'))
        {
            var propertyPart = segment[..bracketStart];
            var predicate = segment[(bracketStart + 1)..^1];

            var target = current;
            if (propertyPart.Length > 0)
            {
                if (!TryStepPropertyOrIndex(current, UnescapePointerToken(propertyPart), out target))
                {
                    result = null;
                    return false;
                }
            }

            if (target.ValueKind != JsonValueKind.Array)
            {
                result = null;
                return false;
            }

            if (!TryFilterOrSlice(target, predicate, out var filtered))
            {
                result = null;
                return false;
            }

            // If next segment is a numeric index, index directly into the filtered array.
            if (index + 1 < segments.Count
                && int.TryParse(segments[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var elemIndex))
            {
                if (elemIndex < 0 || elemIndex >= filtered.Count)
                {
                    result = null;
                    return false;
                }
                return TryEvaluateSegments(filtered[elemIndex], segments, index + 2, omitNulls, out result);
            }

            result = EvaluateOverCollection(filtered, segments, index + 1, omitNulls);
            return true;
        }

        // Standard RFC 6901 property or array index step.
        if (!TryStepPropertyOrIndex(current, UnescapePointerToken(segment), out var next))
        {
            result = null;
            return false;
        }

        return TryEvaluateSegments(next, segments, index + 1, omitNulls, out result);
    }

    private static JsonNode EvaluateOverCollection(
        List<JsonElement> items,
        List<string> segments,
        int nextIndex,
        bool omitNulls)
    {
        // Compact tabular format when projecting multiple fields across a collection:
        // e.g. /objects/*/{id,name,kind} or /items[-5:]/{sequence,kind,message}
        if (nextIndex == segments.Count - 1
            && segments[nextIndex].StartsWith('{')
            && segments[nextIndex].EndsWith('}')
            && segments[nextIndex].Length >= 2)
        {
            var fields = ParseProjectionFields(segments[nextIndex][1..^1]);
            if (fields.Length > 0)
                return BuildTable(items, fields, omitNulls);
        }

        // Allow optional redundant '*' immediately after a slice/filter (e.g. /items[kind=ship]/*/{id,name})
        if (nextIndex < segments.Count && segments[nextIndex] == "*")
            return EvaluateOverCollection(items, segments, nextIndex + 1, omitNulls);

        var output = new JsonArray();
        foreach (var item in items)
        {
            if (TryEvaluateSegments(item, segments, nextIndex, omitNulls, out var itemNode))
                output.Add(itemNode);
        }
        return output;
    }

    private static JsonObject BuildTable(List<JsonElement> items, string[] fields, bool omitNulls)
    {
        var columns = new JsonArray();
        foreach (var field in fields)
            columns.Add(JsonValue.Create(field));

        var rows = new JsonArray();
        foreach (var item in items)
        {
            var row = new JsonArray();
            foreach (var field in fields)
            {
                if (TryResolveRelative(item, field, out var cell))
                    row.Add(ToNode(cell, omitNulls));
                else
                    row.Add(null);
            }
            rows.Add(row);
        }

        return new JsonObject
        {
            ["columns"] = columns,
            ["rows"] = rows
        };
    }

    private static bool TryFilterOrSlice(JsonElement array, string predicate, out List<JsonElement> result)
    {
        result = [];
        var len = array.GetArrayLength();

        // Slice syntax: [start:end], [:end], [start:], [-5:]
        var colon = predicate.IndexOf(':');
        if (colon >= 0 && !predicate.Contains('='))
        {
            var startPart = predicate[..colon].Trim();
            var endPart = predicate[(colon + 1)..].Trim();

            var start = 0;
            var end = len;
            if (startPart.Length > 0)
            {
                if (!int.TryParse(startPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out start))
                    return false;
                if (start < 0) start = Math.Max(0, len + start);
            }
            if (endPart.Length > 0)
            {
                if (!int.TryParse(endPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out end))
                    return false;
                if (end < 0) end = Math.Max(0, len + end);
            }

            start = Math.Clamp(start, 0, len);
            end = Math.Clamp(end, start, len);
            for (var i = start; i < end; i++)
                result.Add(array[i]);
            return true;
        }

        // Equality / inequality filter: [field=value] or [field!=value]
        var notEquals = predicate.IndexOf("!=", StringComparison.Ordinal);
        var opIndex = notEquals >= 0 ? notEquals : predicate.IndexOf('=');
        if (opIndex <= 0)
            return false;

        var negate = notEquals >= 0;
        var fieldPath = predicate[..opIndex].Trim();
        var expected = predicate[(opIndex + (negate ? 2 : 1))..].Trim();
        if (expected.Length >= 2
            && ((expected[0] == '"' && expected[^1] == '"') || (expected[0] == '\'' && expected[^1] == '\'')))
            expected = expected[1..^1];

        foreach (var item in array.EnumerateArray())
        {
            var matched = TryResolveRelative(item, fieldPath, out var actual) && MatchesValue(actual, expected);
            if (negate ? !matched : matched)
                result.Add(item);
        }

        return true;
    }

    private static bool MatchesValue(JsonElement actual, string expected)
    {
        return actual.ValueKind switch
        {
            JsonValueKind.String => string.Equals(actual.GetString(), expected, StringComparison.OrdinalIgnoreCase),
            JsonValueKind.True => string.Equals(expected, "true", StringComparison.OrdinalIgnoreCase),
            JsonValueKind.False => string.Equals(expected, "false", StringComparison.OrdinalIgnoreCase),
            JsonValueKind.Null => string.Equals(expected, "null", StringComparison.OrdinalIgnoreCase),
            JsonValueKind.Number => string.Equals(actual.GetRawText(), expected, StringComparison.OrdinalIgnoreCase)
                || (double.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    && actual.TryGetDouble(out var actualNum)
                    && Math.Abs(actualNum - parsed) <= 1e-9),
            _ => false
        };
    }

    private static bool TryResolveRelative(JsonElement element, string relativePath, out JsonElement value)
    {
        value = element;
        var parts = relativePath.Split(['/', '.'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return false;

        foreach (var rawPart in parts)
        {
            var part = UnescapePointerToken(rawPart);
            if (!TryStepPropertyOrIndex(value, part, out value))
                return false;
        }
        return true;
    }

    private static bool TryStepPropertyOrIndex(JsonElement current, string key, out JsonElement next)
    {
        if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(key, out next))
            return true;
        if (current.ValueKind == JsonValueKind.Array
            && int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var idx)
            && idx < current.GetArrayLength())
        {
            next = current[idx];
            return true;
        }

        next = default;
        return false;
    }

    private static List<string> SplitSegments(string path)
    {
        var segments = new List<string>();
        var braceDepth = 0;
        var bracketDepth = 0;
        var start = 0;
        for (var i = 0; i < path.Length; i++)
        {
            var c = path[i];
            if (c == '{') braceDepth++;
            else if (c == '}' && braceDepth > 0) braceDepth--;
            else if (c == '[') bracketDepth++;
            else if (c == ']' && bracketDepth > 0) bracketDepth--;
            else if (c == '/' && braceDepth == 0 && bracketDepth == 0)
            {
                segments.Add(path[start..i]);
                start = i + 1;
            }
        }
        segments.Add(path[start..]);
        return segments;
    }

    private static string[] ParseProjectionFields(string inner) =>
        [.. inner.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(field => field.Length > 0)];

    private static string UnescapePointerToken(string token) =>
        token.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
}
