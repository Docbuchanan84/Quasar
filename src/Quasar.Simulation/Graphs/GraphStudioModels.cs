using System.Collections.Immutable;
using System.Text.Json;

namespace Quasar.Simulation.Graphs;

/// <summary>Version constants and well-known supported C# behavior bindings for Graph Studio V2.</summary>
public static class GraphStudioFormat
{
    public const int MinimumSupportedFormatVersion = 1;
    public const int CurrentFormatVersion = 2;

    /// <summary>Supported C# behavior binding key for prerequisite edges in the technology DAG.</summary>
    public const string BindingTechPrerequisite = "tech.prerequisite";

    /// <summary>Supported C# behavior binding key for civilian technology nodes.</summary>
    public const string BindingCivilianTechnology = "tech.civilian-node";

    public static ImmutableHashSet<string> SupportedCSharpBindings { get; } = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        BindingTechPrerequisite,
        BindingCivilianTechnology);
}

public enum GraphEntityTargetKind
{
    Project,
    Graph,
    Layer,
    Board,
    Node,
    Edge,
    Reference,
}

public enum GraphPropertyValueType
{
    Text,
    Integer,
    Decimal,
    Boolean,
    Enum,
    Reference,
    Range,
    List,
}

public enum GraphEdgeDirectionality
{
    Directed,
    Undirected,
    Reciprocal,
}

/// <summary>
/// Semantic board-membership scope constraint for an edge type, evaluated strictly by canonical
/// home-board identity (never by numeric Z elevation).
/// V1 'local-only' migrates to SameBoardOnly; V1 'cross-layer-only' migrates to CrossBoardOnly.
/// </summary>
public enum GraphEdgeScope
{
    SameBoardOnly,
    CrossBoardOnly,
    Both,
}

/// <summary>Derived topological location of an edge relative to its endpoints' boards and layers.</summary>
public enum GraphEdgeLocationKind
{
    IntraBoard,
    SameLayerCrossBoard,
    CrossLayer,
}

public enum GraphBehaviorBindingKind
{
    Informational,
    SupportedCSharp,
    FutureUnimplemented,
}

public enum GraphValidationSeverity
{
    Error,
    Warning,
}

public sealed record GraphPackDependency(
    string Namespace,
    string MinVersion);

public sealed record GraphPackHeader(
    int FormatVersion,
    string ProjectId,
    string Name,
    string Description,
    string Namespace,
    string PackVersion,
    long ContentRevision,
    ImmutableArray<GraphPackDependency> Dependencies = default,
    ImmutableArray<string> TombstonedIds = default,
    ImmutableDictionary<string, JsonElement>? Metadata = null);

public sealed record GraphBehaviorBinding(
    GraphBehaviorBindingKind Kind,
    string? BindingKey = null,
    string? Notes = null);

public sealed record GraphNodeStyle(
    string Color,
    string Shape,
    double Size);

public sealed record GraphNodeStyleOverride(
    string? Color = null,
    string? Shape = null,
    double? Size = null);

public sealed record GraphEdgeStyle(
    string Color,
    string LineStyle,
    double Thickness,
    string ArrowHead);

public sealed record GraphEdgeStyleOverride(
    string? Color = null,
    string? LineStyle = null,
    double? Thickness = null,
    string? ArrowHead = null);

public sealed record GraphPropertyConstraints(
    double? Min = null,
    double? Max = null,
    int? MinLength = null,
    int? MaxLength = null,
    string? Pattern = null,
    ImmutableArray<string> AllowedValues = default,
    GraphPropertyValueType? ListItemType = null,
    ImmutableArray<string> TargetNodeTypeIds = default);

public sealed record GraphPropertyDefinition(
    string Id,
    string Name,
    string Description,
    GraphEntityTargetKind TargetKind,
    GraphPropertyValueType ValueType,
    string? Unit = null,
    bool Required = false,
    JsonElement? DefaultValue = null,
    GraphPropertyConstraints? Constraints = null);

public sealed record GraphNodeType(
    string Id,
    string Name,
    string Description,
    GraphNodeStyle DefaultStyle,
    ImmutableArray<string> PropertyIds = default,
    GraphBehaviorBinding? BehaviorBinding = null);

public sealed record GraphEdgeType(
    string Id,
    string Name,
    string Description,
    GraphEdgeDirectionality Directionality,
    GraphEdgeScope Scope,
    bool ParticipatesInProgression,
    bool AllowCycles,
    GraphBehaviorBinding BehaviorBinding,
    GraphEdgeStyle DefaultStyle,
    ImmutableArray<string> AllowedSourceNodeTypeIds = default,
    ImmutableArray<string> AllowedTargetNodeTypeIds = default,
    ImmutableArray<string> PropertyIds = default);

public sealed record GraphSchema(
    ImmutableArray<GraphNodeType> NodeTypes = default,
    ImmutableArray<GraphEdgeType> EdgeTypes = default,
    ImmutableArray<GraphPropertyDefinition> PropertyDefinitions = default);

/// <summary>
/// Named elevation level in the 3D layer cake. Owns shared vertical stack elevation (via
/// GraphLayerPresentation) and groups any number of coplanar GraphBoard rectangles.
/// </summary>
public sealed record GraphLayer(
    string Id,
    string Name,
    string Description = "",
    ImmutableArray<string> Tags = default,
    ImmutableDictionary<string, JsonElement>? Metadata = null);

/// <summary>
/// Independently positioned rectangular board belonging to exactly one parent GraphLayer,
/// optionally nested inside another coplanar GraphBoard on the same layer via ParentBoardId.
/// Holds canonical nodes and shortcut references in board-local XY coordinates.
/// </summary>
public sealed record GraphBoard(
    string Id,
    string LayerId,
    string Name,
    string Description = "",
    ImmutableArray<string> Tags = default,
    ImmutableDictionary<string, JsonElement>? Metadata = null,
    string? ParentBoardId = null);

public sealed record GraphNode(
    string Id,
    string HomeBoardId,
    string NodeTypeId,
    string Name,
    string Summary = "",
    string Description = "",
    ImmutableArray<string> Tags = default,
    ImmutableArray<string> Sources = default,
    string Notes = "",
    ImmutableDictionary<string, JsonElement>? Metadata = null);

public sealed record GraphEdge(
    string Id,
    string SourceNodeId,
    string TargetNodeId,
    string EdgeTypeId,
    string? Label = null,
    string Description = "",
    ImmutableDictionary<string, JsonElement>? Metadata = null);

public sealed record GraphDefinition(
    string Id,
    string Name,
    string Description = "",
    ImmutableArray<string> Tags = default,
    ImmutableDictionary<string, JsonElement>? Metadata = null,
    ImmutableArray<GraphLayer> Layers = default,
    ImmutableArray<GraphBoard> Boards = default,
    ImmutableArray<GraphNode> Nodes = default,
    ImmutableArray<GraphEdge> Edges = default);

/// <summary>Authoritative vertical stack presentation for a GraphLayer and its child boards.</summary>
public sealed record GraphLayerPresentation(
    int StackIndex,
    double StackZ,
    string Color = "#38bdf8",
    bool Visible = true,
    bool Locked = false);

/// <summary>Planar footprint and visual presentation for a coplanar GraphBoard.</summary>
public sealed record GraphBoardPresentation(
    double OriginX,
    double OriginY,
    double Width,
    double Height,
    string Color,
    double Opacity,
    bool Visible = true,
    bool Locked = false);

public sealed record GraphNodePresentation(
    double X,
    double Y,
    GraphNodeStyleOverride? StyleOverride = null);

/// <summary>
/// Shortcut placement of a canonical node onto another board (either on a sibling coplanar board
/// or on a different layer). Carries presentation placement and optional overrides only.
/// </summary>
public sealed record GraphNodeReference(
    string Id,
    string GraphId,
    string CanonicalNodeId,
    string HostBoardId,
    double X,
    double Y,
    GraphNodeStyleOverride? StyleOverride = null,
    ImmutableDictionary<string, JsonElement>? Metadata = null);

/// <summary>
/// Optional visual anchor associating an edge with specific shortcut reference placements while
/// the semantic GraphEdge retains canonical node IDs.
/// </summary>
public sealed record GraphEdgeAnchor(
    string? SourceReferenceId = null,
    string? TargetReferenceId = null,
    GraphEdgeStyleOverride? StyleOverride = null);

public sealed record GraphSavedView(
    string Id,
    string Name,
    string GraphId,
    string Mode,
    string? IsolatedLayerId,
    string? IsolatedBoardId,
    double CameraTargetX,
    double CameraTargetY,
    double CameraTargetZ,
    double CameraAlpha,
    double CameraBeta,
    double CameraRadius,
    ImmutableArray<string> HiddenLayerIds = default,
    ImmutableArray<string> HiddenBoardIds = default,
    ImmutableArray<string> HiddenEdgeTypeIds = default);

public sealed record GraphPresentation(
    ImmutableDictionary<string, GraphLayerPresentation>? Layers = null,
    ImmutableDictionary<string, GraphBoardPresentation>? Boards = null,
    ImmutableDictionary<string, GraphNodePresentation>? Nodes = null,
    ImmutableArray<GraphNodeReference> References = default,
    ImmutableDictionary<string, GraphEdgeAnchor>? EdgeAnchors = null,
    ImmutableArray<GraphSavedView> SavedViews = default);

public sealed record GraphProjectDocument(
    GraphPackHeader Pack,
    GraphSchema Schema,
    ImmutableArray<GraphDefinition> Graphs,
    GraphPresentation Presentation,
    ImmutableDictionary<string, JsonElement>? Extensions = null);

public sealed record GraphValidationIssue(
    GraphValidationSeverity Severity,
    string Code,
    string Message,
    string? GraphId = null,
    string? EntityId = null,
    string? PropertyId = null);

public sealed record GraphValidationReport(
    ImmutableArray<GraphValidationIssue> Issues)
{
    public bool HasErrors => !Issues.IsDefaultOrEmpty && Issues.Any(i => i.Severity == GraphValidationSeverity.Error);
    public bool HasWarnings => !Issues.IsDefaultOrEmpty && Issues.Any(i => i.Severity == GraphValidationSeverity.Warning);
    public bool IsValidForDraft => !HasErrors;
    public bool RequiresDeveloperReview => !Issues.IsDefaultOrEmpty && Issues.Any(i => i.Code == "future-binding-review");
}

public sealed record GraphDeletionImpact(
    string TargetKind,
    string TargetId,
    ImmutableArray<string> AffectedBoardIds,
    ImmutableArray<string> AffectedNodeIds,
    ImmutableArray<string> AffectedEdgeIds,
    ImmutableArray<string> AffectedReferenceIds,
    ImmutableArray<string> AffectedMetadataOwners,
    ImmutableArray<string> AffectedSavedViewIds = default)
{
    public bool HasImpact =>
        !AffectedBoardIds.IsDefaultOrEmpty
        || !AffectedNodeIds.IsDefaultOrEmpty
        || !AffectedEdgeIds.IsDefaultOrEmpty
        || !AffectedReferenceIds.IsDefaultOrEmpty
        || !AffectedMetadataOwners.IsDefaultOrEmpty
        || !AffectedSavedViewIds.IsDefaultOrEmpty;
}

public sealed record GraphSchemaChangeImpact(
    string SchemaElementKind,
    string SchemaElementId,
    ImmutableArray<string> AffectedEntityIds,
    string Summary)
{
    public bool HasImpact => !AffectedEntityIds.IsDefaultOrEmpty;
}
