using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Quasar.Simulation.Graphs;

/// <summary>
/// Deterministic, human-readable JSON serializer, deserializer, and lossless V1->V2 migrator
/// for Graph Studio documents. Canonicalizes ordering, undirected edge endpoints, sparse default
/// metadata, and nested JSON keys so round-trips produce stable Git diffs without losing unknown
/// extensions.
/// </summary>
public static class GraphStudioCodec
{
    private static readonly JsonSerializerOptions ReadOptions = CreateReadOptions();
    private static readonly JsonSerializerOptions ReadV1Options = CreateReadV1Options();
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

    private static JsonSerializerOptions CreateReadV1Options()
    {
        var options = CreateReadOptions();
        options.Converters.Add(new JsonStringEnumConverter<GraphEdgeScopeV1>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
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
        options.Converters.Add(new JsonStringEnumConverter<GraphEdgeLocationKind>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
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

    public static bool TryReadFormatVersion(string? json, out int formatVersion)
    {
        formatVersion = 0;
        if (string.IsNullOrWhiteSpace(json))
            return false;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
            });
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("pack", out var packEl)
                && packEl.ValueKind == JsonValueKind.Object
                && packEl.TryGetProperty("formatVersion", out var versionEl)
                && versionEl.ValueKind == JsonValueKind.Number
                && versionEl.TryGetInt32(out formatVersion);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Deserializes a Graph Studio JSON document, transparently and deterministically migrating
    /// formatVersion 1 documents to formatVersion 2 in memory.
    /// </summary>
    public static GraphProjectDocument Deserialize(string json) => Deserialize(json, out _);

    /// <summary>
    /// Deserializes a Graph Studio JSON document and reports its original on-wire formatVersion.
    /// </summary>
    public static GraphProjectDocument Deserialize(string json, out int sourceFormatVersion)
    {
        sourceFormatVersion = ReadAndValidateFormatHeader(json);

        if (sourceFormatVersion == GraphStudioFormat.CurrentFormatVersion)
        {
            var result = JsonSerializer.Deserialize<GraphProjectDocument>(json, ReadOptions)
                ?? throw new InvalidDataException("Graph Studio document could not be deserialized.");
            if (result.Pack is null || result.Schema is null || result.Presentation is null)
                throw new InvalidDataException("Graph Studio document is missing required top-level sections (pack, schema, presentation).");
            return CloneDetachedElements(result);
        }

        if (sourceFormatVersion == 1)
        {
            var v1 = JsonSerializer.Deserialize<GraphProjectDocumentV1>(json, ReadV1Options)
                ?? throw new InvalidDataException("Graph Studio V1 document could not be deserialized.");
            if (v1.Pack is null || v1.Schema is null || v1.Presentation is null)
                throw new InvalidDataException("Graph Studio V1 document is missing required top-level sections (pack, schema, presentation).");
            return CloneDetachedElements(UpgradeV1ToV2(v1));
        }

        throw new NotSupportedException(
            $"Unsupported Graph Studio formatVersion '{sourceFormatVersion}'. Supported versions: {GraphStudioFormat.MinimumSupportedFormatVersion}..{GraphStudioFormat.CurrentFormatVersion}.");
    }

    /// <summary>
    /// Strictly deserializes a current-version (V2) document without accepting older format versions
    /// or V1-normalized payloads that echo formatVersion 2 while omitting V2 boards structures.
    /// Used by draft-save endpoints so stale V1 clients cannot silently strip V2 hierarchy/origin fields.
    /// </summary>
    public static GraphProjectDocument DeserializeStrictCurrent(string json)
    {
        var version = ReadAndValidateFormatHeader(json);
        if (version != GraphStudioFormat.CurrentFormatVersion)
        {
            throw new NotSupportedException(
                $"This Graph Studio host requires formatVersion {GraphStudioFormat.CurrentFormatVersion}, but received formatVersion '{version}'. Reload Graph Studio before saving so newer multi-board fields are not lost.");
        }

        using (var raw = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow,
        }))
        {
            var root = raw.RootElement;
            if (!root.TryGetProperty("presentation", out var presEl)
                || presEl.ValueKind != JsonValueKind.Object
                || !presEl.TryGetProperty("boards", out var presBoardsEl)
                || presBoardsEl.ValueKind != JsonValueKind.Object)
            {
                throw new NotSupportedException(
                    $"This Graph Studio host requires V{GraphStudioFormat.CurrentFormatVersion} multi-board presentation data ('presentation.boards'). Reload Graph Studio before saving so board origins, dimensions, and visibility are not lost.");
            }

            if (root.TryGetProperty("graphs", out var graphsEl) && graphsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var graphEl in graphsEl.EnumerateArray())
                {
                    if (graphEl.ValueKind != JsonValueKind.Object
                        || !graphEl.TryGetProperty("boards", out var graphBoardsEl)
                        || graphBoardsEl.ValueKind != JsonValueKind.Array)
                    {
                        throw new NotSupportedException(
                            $"This Graph Studio host requires V{GraphStudioFormat.CurrentFormatVersion} multi-board graph definitions ('graphs[*].boards'). Reload Graph Studio before saving so board hierarchy is not lost.");
                    }
                }
            }
        }

        return Deserialize(json, out _);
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

                var boards = SafeArray(g.Boards)
                    .OrderBy(b => b.Id, StringComparer.Ordinal)
                    .Select(b => b with
                    {
                        ParentBoardId = string.IsNullOrWhiteSpace(b.ParentBoardId) ? null : b.ParentBoardId,
                        Tags = SafeArray(b.Tags),
                        Metadata = NormalizeMetadata(b.Metadata, GraphEntityTargetKind.Board, propDefaults),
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
                    Boards = boards,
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
            Boards: SortDictionary(document.Presentation.Boards),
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
                    HiddenBoardIds = SafeArray(v.HiddenBoardIds).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToImmutableArray(),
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

    private static int ReadAndValidateFormatHeader(string json)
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

        return formatVersion;
    }

    private static GraphProjectDocument UpgradeV1ToV2(GraphProjectDocumentV1 v1)
    {
        var reservedIds = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(v1.Pack.ProjectId)) reservedIds.Add(v1.Pack.ProjectId);
        foreach (var id in SafeArray(v1.Pack.TombstonedIds))
            if (!string.IsNullOrWhiteSpace(id)) reservedIds.Add(id);
        foreach (var nt in SafeArray(v1.Schema.NodeTypes))
            if (!string.IsNullOrWhiteSpace(nt.Id)) reservedIds.Add(nt.Id);
        foreach (var et in SafeArray(v1.Schema.EdgeTypes))
            if (!string.IsNullOrWhiteSpace(et.Id)) reservedIds.Add(et.Id);
        foreach (var p in SafeArray(v1.Schema.PropertyDefinitions))
            if (!string.IsNullOrWhiteSpace(p.Id)) reservedIds.Add(p.Id);
        foreach (var g in SafeArray(v1.Graphs))
        {
            if (!string.IsNullOrWhiteSpace(g.Id)) reservedIds.Add(g.Id);
            foreach (var l in SafeArray(g.Layers))
                if (!string.IsNullOrWhiteSpace(l.Id)) reservedIds.Add(l.Id);
            foreach (var n in SafeArray(g.Nodes))
                if (!string.IsNullOrWhiteSpace(n.Id)) reservedIds.Add(n.Id);
            foreach (var e in SafeArray(g.Edges))
                if (!string.IsNullOrWhiteSpace(e.Id)) reservedIds.Add(e.Id);
        }
        foreach (var r in SafeArray(v1.Presentation.References))
            if (!string.IsNullOrWhiteSpace(r.Id)) reservedIds.Add(r.Id);
        foreach (var sv in SafeArray(v1.Presentation.SavedViews))
            if (!string.IsNullOrWhiteSpace(sv.Id)) reservedIds.Add(sv.Id);

        // Migrate V1 schema: layer-targeted properties now target the migrated Board entity;
        // legacy edge scopes map explicitly without reinterpreting them by Z.
        var migratedSchema = new GraphSchema(
            NodeTypes: SafeArray(v1.Schema.NodeTypes),
            EdgeTypes: SafeArray(v1.Schema.EdgeTypes)
                .Select(et => new GraphEdgeType(
                    et.Id,
                    et.Name,
                    et.Description,
                    et.Directionality,
                    et.Scope switch
                    {
                        GraphEdgeScopeV1.LocalOnly => GraphEdgeScope.SameBoardOnly,
                        GraphEdgeScopeV1.CrossLayerOnly => GraphEdgeScope.CrossBoardOnly,
                        _ => GraphEdgeScope.Both,
                    },
                    et.ParticipatesInProgression,
                    et.AllowCycles,
                    et.BehaviorBinding,
                    et.DefaultStyle,
                    et.AllowedSourceNodeTypeIds,
                    et.AllowedTargetNodeTypeIds,
                    et.PropertyIds))
                .ToImmutableArray(),
            PropertyDefinitions: SafeArray(v1.Schema.PropertyDefinitions)
                .Select(p => p.TargetKind == GraphEntityTargetKind.Layer
                    ? p with { TargetKind = GraphEntityTargetKind.Board }
                    : p)
                .ToImmutableArray());

        var v1LayerPres = v1.Presentation.Layers ?? ImmutableDictionary<string, GraphLayerPresentationV1>.Empty;
        var v2LayerPres = ImmutableDictionary.CreateBuilder<string, GraphLayerPresentation>(StringComparer.Ordinal);
        var v2BoardPres = ImmutableDictionary.CreateBuilder<string, GraphBoardPresentation>(StringComparer.Ordinal);
        var migratedBoardIds = new HashSet<string>(StringComparer.Ordinal);

        var migratedGraphs = ImmutableArray.CreateBuilder<GraphDefinition>();
        foreach (var g in SafeArray(v1.Graphs))
        {
            var layersBuilder = ImmutableArray.CreateBuilder<GraphLayer>();
            var boardsBuilder = ImmutableArray.CreateBuilder<GraphBoard>();

            var orderedV1Layers = SafeArray(g.Layers)
                .Select((layer, index) => (
                    Layer: layer,
                    OriginalIndex: index,
                    Pres: !string.IsNullOrEmpty(layer.Id) && v1LayerPres.TryGetValue(layer.Id, out var lp) ? lp : null))
                .OrderBy(item => item.Pres?.StackIndex ?? item.OriginalIndex)
                .ThenBy(item => item.Layer.Id, StringComparer.Ordinal)
                .ToArray();

            for (var i = 0; i < orderedV1Layers.Length; i++)
            {
                var item = orderedV1Layers[i];
                var oldLayer = item.Layer;
                var lp = item.Pres ?? new GraphLayerPresentationV1(i, i * 6.0, 24.0, 16.0, "#1e3a5f", 0.28, true, false);
                var baseGroupId = string.IsNullOrWhiteSpace(oldLayer.Id) ? $"elev-layer-{i + 1}" : $"elev-{oldLayer.Id}";
                var parentLayerId = DeriveCollisionSafeId(baseGroupId, reservedIds);

                layersBuilder.Add(new GraphLayer(
                    Id: parentLayerId,
                    Name: oldLayer.Name,
                    Description: "",
                    Tags: ImmutableArray<string>.Empty,
                    Metadata: null));

                boardsBuilder.Add(new GraphBoard(
                    Id: oldLayer.Id,
                    LayerId: parentLayerId,
                    Name: oldLayer.Name,
                    Description: oldLayer.Description,
                    Tags: oldLayer.Tags,
                    Metadata: oldLayer.Metadata));

                v2LayerPres[parentLayerId] = new GraphLayerPresentation(
                    StackIndex: lp.StackIndex,
                    StackZ: lp.StackZ,
                    Color: lp.Color,
                    Visible: true,
                    Locked: false);

                if (!string.IsNullOrEmpty(oldLayer.Id))
                {
                    migratedBoardIds.Add(oldLayer.Id);
                    v2BoardPres[oldLayer.Id] = new GraphBoardPresentation(
                        OriginX: 0.0,
                        OriginY: 0.0,
                        Width: lp.Width,
                        Height: lp.Height,
                        Color: lp.Color,
                        Opacity: lp.Opacity,
                        Visible: lp.Visible,
                        Locked: lp.Locked);
                }
            }

            var nodes = SafeArray(g.Nodes)
                .Select(n => new GraphNode(
                    n.Id,
                    n.HomeLayerId,
                    n.NodeTypeId,
                    n.Name,
                    n.Summary,
                    n.Description,
                    n.Tags,
                    n.Sources,
                    n.Notes,
                    n.Metadata))
                .ToImmutableArray();

            migratedGraphs.Add(new GraphDefinition(
                g.Id,
                g.Name,
                g.Description,
                g.Tags,
                g.Metadata,
                layersBuilder.ToImmutable(),
                boardsBuilder.ToImmutable(),
                nodes,
                SafeArray(g.Edges)));
        }

        // Preserve any orphaned V1 presentation.layers entries (e.g. from invalid WIP drafts) onto Boards.
        foreach (var (legacyId, lp) in v1LayerPres)
        {
            if (migratedBoardIds.Contains(legacyId))
                continue;
            v2BoardPres[legacyId] = new GraphBoardPresentation(
                OriginX: 0.0,
                OriginY: 0.0,
                Width: lp.Width,
                Height: lp.Height,
                Color: lp.Color,
                Opacity: lp.Opacity,
                Visible: lp.Visible,
                Locked: lp.Locked);
        }

        var migratedRefs = SafeArray(v1.Presentation.References)
            .Select(r => new GraphNodeReference(
                r.Id,
                r.GraphId,
                r.CanonicalNodeId,
                r.HostLayerId,
                r.X,
                r.Y,
                r.StyleOverride,
                r.Metadata))
            .ToImmutableArray();

        var migratedViews = SafeArray(v1.Presentation.SavedViews)
            .Select(v => new GraphSavedView(
                v.Id,
                v.Name,
                v.GraphId,
                v.Mode,
                IsolatedLayerId: null,
                IsolatedBoardId: v.IsolatedLayerId,
                v.CameraTargetX,
                v.CameraTargetY,
                v.CameraTargetZ,
                v.CameraAlpha,
                v.CameraBeta,
                v.CameraRadius,
                HiddenLayerIds: ImmutableArray<string>.Empty,
                HiddenBoardIds: SafeArray(v.HiddenLayerIds),
                HiddenEdgeTypeIds: SafeArray(v.HiddenEdgeTypeIds)))
            .ToImmutableArray();

        var migratedPack = v1.Pack with { FormatVersion = GraphStudioFormat.CurrentFormatVersion };
        var migratedPresentation = new GraphPresentation(
            Layers: v2LayerPres.ToImmutable(),
            Boards: v2BoardPres.ToImmutable(),
            Nodes: v1.Presentation.Nodes,
            References: migratedRefs,
            EdgeAnchors: v1.Presentation.EdgeAnchors,
            SavedViews: migratedViews);

        return new GraphProjectDocument(
            migratedPack,
            migratedSchema,
            migratedGraphs.ToImmutable(),
            migratedPresentation,
            v1.Extensions);
    }

    private static string DeriveCollisionSafeId(string baseId, HashSet<string> reservedIds)
    {
        if (reservedIds.Add(baseId))
            return baseId;
        var suffix = 2;
        while (true)
        {
            var candidate = $"{baseId}-{suffix++}";
            if (reservedIds.Add(candidate))
                return candidate;
        }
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
                    Boards = SafeArray(g.Boards).Select(b => b with { Metadata = CloneDict(b.Metadata) }).ToImmutableArray(),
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

    // Strict private V1 DTOs for deterministic lossless V1 -> V2 deserialization.
    private enum GraphEdgeScopeV1
    {
        LocalOnly,
        CrossLayerOnly,
        Both,
    }

    private sealed record GraphEdgeTypeV1(
        string Id,
        string Name,
        string Description,
        GraphEdgeDirectionality Directionality,
        GraphEdgeScopeV1 Scope,
        bool ParticipatesInProgression,
        bool AllowCycles,
        GraphBehaviorBinding BehaviorBinding,
        GraphEdgeStyle DefaultStyle,
        ImmutableArray<string> AllowedSourceNodeTypeIds = default,
        ImmutableArray<string> AllowedTargetNodeTypeIds = default,
        ImmutableArray<string> PropertyIds = default);

    private sealed record GraphSchemaV1(
        ImmutableArray<GraphNodeType> NodeTypes = default,
        ImmutableArray<GraphEdgeTypeV1> EdgeTypes = default,
        ImmutableArray<GraphPropertyDefinition> PropertyDefinitions = default);

    private sealed record GraphNodeV1(
        string Id,
        string HomeLayerId,
        string NodeTypeId,
        string Name,
        string Summary = "",
        string Description = "",
        ImmutableArray<string> Tags = default,
        ImmutableArray<string> Sources = default,
        string Notes = "",
        ImmutableDictionary<string, JsonElement>? Metadata = null);

    private sealed record GraphDefinitionV1(
        string Id,
        string Name,
        string Description = "",
        ImmutableArray<string> Tags = default,
        ImmutableDictionary<string, JsonElement>? Metadata = null,
        ImmutableArray<GraphLayer> Layers = default,
        ImmutableArray<GraphNodeV1> Nodes = default,
        ImmutableArray<GraphEdge> Edges = default);

    private sealed record GraphLayerPresentationV1(
        int StackIndex,
        double StackZ,
        double Width,
        double Height,
        string Color,
        double Opacity,
        bool Visible = true,
        bool Locked = false);

    private sealed record GraphNodeReferenceV1(
        string Id,
        string GraphId,
        string CanonicalNodeId,
        string HostLayerId,
        double X,
        double Y,
        GraphNodeStyleOverride? StyleOverride = null,
        ImmutableDictionary<string, JsonElement>? Metadata = null);

    private sealed record GraphSavedViewV1(
        string Id,
        string Name,
        string GraphId,
        string Mode,
        string? IsolatedLayerId,
        double CameraTargetX,
        double CameraTargetY,
        double CameraTargetZ,
        double CameraAlpha,
        double CameraBeta,
        double CameraRadius,
        ImmutableArray<string> HiddenLayerIds = default,
        ImmutableArray<string> HiddenEdgeTypeIds = default);

    private sealed record GraphPresentationV1(
        ImmutableDictionary<string, GraphLayerPresentationV1>? Layers = null,
        ImmutableDictionary<string, GraphNodePresentation>? Nodes = null,
        ImmutableArray<GraphNodeReferenceV1> References = default,
        ImmutableDictionary<string, GraphEdgeAnchor>? EdgeAnchors = null,
        ImmutableArray<GraphSavedViewV1> SavedViews = default);

    private sealed record GraphProjectDocumentV1(
        GraphPackHeader Pack,
        GraphSchemaV1 Schema,
        ImmutableArray<GraphDefinitionV1> Graphs,
        GraphPresentationV1 Presentation,
        ImmutableDictionary<string, JsonElement>? Extensions = null);
}
