using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Quasar.Simulation.Graphs;

/// <summary>
/// Deterministic, human-readable JSON serializer and deserializer for Graph Studio V1 documents.
/// Canonicalizes ordering, undirected edge endpoints, sparse default metadata, and nested JSON keys
/// so round-trips produce stable, reviewable Git diffs without losing unknown extensions.
/// </summary>
public static class GraphStudioCodec
{
    private static readonly JsonSerializerOptions ReadOptions = CreateReadOptions();
    private static readonly JsonSerializerOptions WriteOptions = CreateWriteOptions();

    private static JsonSerializerOptions CreateReadOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            ReadCommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
            NumberHandling = JsonNumberHandling.Strict,
        };
        AddEnumConverters(options);
        return options;
    }

    private static JsonSerializerOptions CreateWriteOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        AddEnumConverters(options);
        return options;
    }

    private static void AddEnumConverters(JsonSerializerOptions options)
    {
        options.Converters.Add(new JsonStringEnumConverter<GraphEntityTargetKind>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<GraphPropertyValueType>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<GraphEdgeDirectionality>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<GraphEdgeScope>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<GraphBehaviorBindingKind>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<GraphValidationSeverity>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
    }

    public static JsonElement ToJsonElement<T>(T value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, WriteOptions);
        using var doc = JsonDocument.Parse(bytes);
        return doc.RootElement.Clone();
    }

    public static string Serialize(GraphProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var canonical = Canonicalize(document);
        var raw = JsonSerializer.SerializeToUtf8Bytes(canonical, WriteOptions);
        using var parsed = JsonDocument.Parse(raw);

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
        {
            Indented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }))
        {
            WriteCanonicalElement(writer, parsed.RootElement);
        }

        // Normalize to LF with a single trailing newline for cross-platform Git stability.
        var text = Encoding.UTF8.GetString(buffer.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal);
        return text.EndsWith('\n') ? text : text + "\n";
    }

    public static string ComputeCanonicalSha256Hex(GraphProjectDocument document)
    {
        var canonicalJson = Serialize(document);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));
        return Convert.ToHexStringLower(hash);
    }

    public static GraphProjectDocument Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("Graph Studio JSON payload is empty.");

        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow,
        });

        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Graph Studio document root must be a JSON object.");

        if (!doc.RootElement.TryGetProperty("pack", out var packEl) || packEl.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Graph Studio document is missing required 'pack' header.");

        if (!packEl.TryGetProperty("formatVersion", out var versionEl)
            || versionEl.ValueKind != JsonValueKind.Number
            || !versionEl.TryGetInt32(out var formatVersion))
        {
            throw new InvalidDataException("Graph Studio 'pack.formatVersion' must be an integer.");
        }

        if (formatVersion != GraphStudioFormat.CurrentFormatVersion)
        {
            throw new NotSupportedException(
                $"Unsupported Graph Studio formatVersion '{formatVersion}'. Expected {GraphStudioFormat.CurrentFormatVersion}.");
        }

        var result = JsonSerializer.Deserialize<GraphProjectDocument>(json, ReadOptions)
            ?? throw new InvalidDataException("Graph Studio document could not be deserialized.");

        if (result.Pack is null || result.Schema is null || result.Presentation is null)
            throw new InvalidDataException("Graph Studio document is missing required top-level sections (pack, schema, presentation).");

        return CloneDetachedElements(result);
    }

    /// <summary>
    /// Returns a canonically ordered copy of the document with normalized undirected endpoints and
    /// default-equal sparse metadata stripped. Does not invent or alter semantic IDs.
    /// </summary>
    public static GraphProjectDocument Canonicalize(GraphProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var propDefaults = BuildDefaultMap(document.Schema);
        var edgeTypeMap = SafeArray(document.Schema.EdgeTypes)
            .GroupBy(et => et.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var edgeAnchors = (document.Presentation.EdgeAnchors ?? ImmutableDictionary<string, GraphEdgeAnchor>.Empty)
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

        var canonicalGraphs = SafeArray(document.Graphs)
            .OrderBy(g => g.Id, StringComparer.Ordinal)
            .Select(g =>
            {
                var layers = SafeArray(g.Layers)
                    .OrderBy(l => l.Id, StringComparer.Ordinal)
                    .Select(l => l with
                    {
                        Tags = SafeArray(l.Tags),
                        Metadata = NormalizeMetadata(l.Metadata, GraphEntityTargetKind.Layer, propDefaults),
                    })
                    .ToImmutableArray();

                var nodes = SafeArray(g.Nodes)
                    .OrderBy(n => n.Id, StringComparer.Ordinal)
                    .Select(n => n with
                    {
                        Tags = SafeArray(n.Tags),
                        Sources = SafeArray(n.Sources),
                        Metadata = NormalizeMetadata(n.Metadata, GraphEntityTargetKind.Node, propDefaults),
                    })
                    .ToImmutableArray();

                var edges = SafeArray(g.Edges)
                    .OrderBy(e => e.Id, StringComparer.Ordinal)
                    .Select(e =>
                    {
                        var src = e.SourceNodeId;
                        var dst = e.TargetNodeId;
                        if (edgeTypeMap.TryGetValue(e.EdgeTypeId, out var et)
                            && et.Directionality == GraphEdgeDirectionality.Undirected
                            && StringComparer.Ordinal.Compare(src, dst) > 0)
                        {
                            (src, dst) = (dst, src);
                            if (edgeAnchors.TryGetValue(e.Id, out var anchor))
                            {
                                edgeAnchors[e.Id] = anchor with
                                {
                                    SourceReferenceId = anchor.TargetReferenceId,
                                    TargetReferenceId = anchor.SourceReferenceId,
                                };
                            }
                        }

                        return e with
                        {
                            SourceNodeId = src,
                            TargetNodeId = dst,
                            Metadata = NormalizeMetadata(e.Metadata, GraphEntityTargetKind.Edge, propDefaults),
                        };
                    })
                    .ToImmutableArray();

                return g with
                {
                    Tags = SafeArray(g.Tags),
                    Metadata = NormalizeMetadata(g.Metadata, GraphEntityTargetKind.Graph, propDefaults),
                    Layers = layers,
                    Nodes = nodes,
                    Edges = edges,
                };
            })
            .ToImmutableArray();

        var canonicalSchema = new GraphSchema(
            NodeTypes: SafeArray(document.Schema.NodeTypes)
                .OrderBy(nt => nt.Id, StringComparer.Ordinal)
                .Select(nt => nt with { PropertyIds = SafeArray(nt.PropertyIds).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToImmutableArray() })
                .ToImmutableArray(),
            EdgeTypes: SafeArray(document.Schema.EdgeTypes)
                .OrderBy(et => et.Id, StringComparer.Ordinal)
                .Select(et => et with
                {
                    AllowedSourceNodeTypeIds = SafeArray(et.AllowedSourceNodeTypeIds).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToImmutableArray(),
                    AllowedTargetNodeTypeIds = SafeArray(et.AllowedTargetNodeTypeIds).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToImmutableArray(),
                    PropertyIds = SafeArray(et.PropertyIds).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToImmutableArray(),
                })
                .ToImmutableArray(),
            PropertyDefinitions: SafeArray(document.Schema.PropertyDefinitions)
                .OrderBy(p => p.Id, StringComparer.Ordinal)
                .Select(p => p with
                {
                    DefaultValue = p.DefaultValue.HasValue ? p.DefaultValue.Value.Clone() : null,
                    Constraints = p.Constraints is null
                        ? null
                        : p.Constraints with
                        {
                            AllowedValues = SafeArray(p.Constraints.AllowedValues),
                            TargetNodeTypeIds = SafeArray(p.Constraints.TargetNodeTypeIds).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToImmutableArray(),
                        },
                })
                .ToImmutableArray());

        var canonicalPack = document.Pack with
        {
            Dependencies = SafeArray(document.Pack.Dependencies)
                .OrderBy(d => d.Namespace, StringComparer.Ordinal)
                .ThenBy(d => d.MinVersion, StringComparer.Ordinal)
                .ToImmutableArray(),
            TombstonedIds = SafeArray(document.Pack.TombstonedIds)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToImmutableArray(),
            Metadata = NormalizeMetadata(document.Pack.Metadata, GraphEntityTargetKind.Project, propDefaults),
        };

        var canonicalPresentation = new GraphPresentation(
            Layers: SortDictionary(document.Presentation.Layers),
            Nodes: SortDictionary(document.Presentation.Nodes),
            References: SafeArray(document.Presentation.References)
                .OrderBy(r => r.Id, StringComparer.Ordinal)
                .Select(r => r with
                {
                    Metadata = NormalizeMetadata(r.Metadata, GraphEntityTargetKind.Reference, propDefaults),
                })
                .ToImmutableArray(),
            EdgeAnchors: SortDictionary(edgeAnchors.ToImmutableDictionary(StringComparer.Ordinal)),
            SavedViews: SafeArray(document.Presentation.SavedViews)
                .OrderBy(v => v.Id, StringComparer.Ordinal)
                .Select(v => v with
                {
                    HiddenLayerIds = SafeArray(v.HiddenLayerIds).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToImmutableArray(),
                    HiddenEdgeTypeIds = SafeArray(v.HiddenEdgeTypeIds).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToImmutableArray(),
                })
                .ToImmutableArray());

        var extensions = document.Extensions is { Count: > 0 }
            ? document.Extensions.ToImmutableDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.Ordinal)
            : null;

        return new GraphProjectDocument(canonicalPack, canonicalSchema, canonicalGraphs, canonicalPresentation, extensions);
    }

    public static bool JsonElementsEqual(JsonElement left, JsonElement right)
    {
        return string.Equals(CanonicalCompactJson(left), CanonicalCompactJson(right), StringComparison.Ordinal);
    }

    public static string CanonicalCompactJson(JsonElement element)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
        {
            Indented = false,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }))
        {
            WriteCanonicalElement(writer, element);
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static Dictionary<(GraphEntityTargetKind TargetKind, string PropertyId), string> BuildDefaultMap(GraphSchema schema)
    {
        var map = new Dictionary<(GraphEntityTargetKind, string), string>();
        foreach (var prop in SafeArray(schema.PropertyDefinitions))
        {
            if (prop.DefaultValue.HasValue && prop.DefaultValue.Value.ValueKind != JsonValueKind.Undefined)
            {
                map[(prop.TargetKind, prop.Id)] = CanonicalCompactJson(prop.DefaultValue.Value);
            }
        }
        return map;
    }

    private static ImmutableDictionary<string, JsonElement>? NormalizeMetadata(
        ImmutableDictionary<string, JsonElement>? metadata,
        GraphEntityTargetKind targetKind,
        Dictionary<(GraphEntityTargetKind TargetKind, string PropertyId), string> propDefaults)
    {
        if (metadata is null || metadata.Count == 0)
            return null;

        var builder = ImmutableDictionary.CreateBuilder<string, JsonElement>(StringComparer.Ordinal);
        foreach (var kv in metadata.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (kv.Value.ValueKind == JsonValueKind.Undefined)
                continue;
            if (propDefaults.TryGetValue((targetKind, kv.Key), out var defaultJson)
                && string.Equals(CanonicalCompactJson(kv.Value), defaultJson, StringComparison.Ordinal))
            {
                // Store sparse overrides only when the value differs from the schema default.
                continue;
            }
            builder[kv.Key] = kv.Value.Clone();
        }
        return builder.Count == 0 ? null : builder.ToImmutable();
    }

    private static ImmutableDictionary<string, T>? SortDictionary<T>(ImmutableDictionary<string, T>? dict)
    {
        if (dict is null || dict.Count == 0)
            return null;
        return dict.ToImmutableDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
    }

    private static ImmutableArray<T> SafeArray<T>(ImmutableArray<T> arr) =>
        arr.IsDefault ? ImmutableArray<T>.Empty : arr;

    private static GraphProjectDocument CloneDetachedElements(GraphProjectDocument doc)
    {
        static ImmutableDictionary<string, JsonElement>? CloneDict(ImmutableDictionary<string, JsonElement>? dict) =>
            dict is null ? null : dict.ToImmutableDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.Ordinal);

        return doc with
        {
            Pack = doc.Pack with { Metadata = CloneDict(doc.Pack.Metadata) },
            Schema = doc.Schema with
            {
                PropertyDefinitions = SafeArray(doc.Schema.PropertyDefinitions)
                    .Select(p => p with { DefaultValue = p.DefaultValue.HasValue ? p.DefaultValue.Value.Clone() : null })
                    .ToImmutableArray(),
            },
            Graphs = SafeArray(doc.Graphs)
                .Select(g => g with
                {
                    Metadata = CloneDict(g.Metadata),
                    Layers = SafeArray(g.Layers).Select(l => l with { Metadata = CloneDict(l.Metadata) }).ToImmutableArray(),
                    Nodes = SafeArray(g.Nodes).Select(n => n with { Metadata = CloneDict(n.Metadata) }).ToImmutableArray(),
                    Edges = SafeArray(g.Edges).Select(e => e with { Metadata = CloneDict(e.Metadata) }).ToImmutableArray(),
                })
                .ToImmutableArray(),
            Presentation = doc.Presentation with
            {
                References = SafeArray(doc.Presentation.References)
                    .Select(r => r with { Metadata = CloneDict(r.Metadata) })
                    .ToImmutableArray(),
            },
            Extensions = CloneDict(doc.Extensions),
        };
    }

    private static void WriteCanonicalElement(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var prop in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(prop.Name);
                    WriteCanonicalElement(writer, prop.Value);
                }
                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonicalElement(writer, item);
                }
                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }
}
