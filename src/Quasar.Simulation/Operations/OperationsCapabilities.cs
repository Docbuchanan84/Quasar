using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Live physics-derived capability tag on an entity or facility (drives context-sensitive orders).</summary>
public sealed record EntityCapabilityTag(
    string Tag,
    string Label,
    string Detail);

/// <summary>Context-sensitive action returned by C# for a specific (Actor, Target) pair.</summary>
public sealed record ContextualOrderAction(
    OrderStepActionKind Action,
    string Label,
    string Description,
    string RequiredCapability,
    bool Available,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UnavailableReason = null,
    bool RequiresOriginFacility = false,
    bool RequiresDestinationFacility = false,
    bool RequiresDestinationBody = false,
    bool RequiresCommodity = false,
    bool RequiresQuantity = false,
    bool RequiresRecipe = false,
    bool RequiresCoordinates = false,
    bool RequiresDuration = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<string> AllowedRecipeIds = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<string> SuggestedDestinationIds = default,
    bool RequiresRoutePreference = false,
    bool RequiresTech = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<string> AllowedTechIds = default,
    bool UnlockedByShadowState = false);

/// <summary>Authoritative capability profile and valid contextual actions for one entity in the campaign.</summary>
public sealed record EntityCapabilityProfile(
    string AssetId,
    string AssetName,
    string AssetKind,
    string SystemId,
    string? BodyId,
    string CurrentStatus,
    double MaxCargoMassKg,
    double CurrentCargoMassKg,
    ImmutableArray<EntityCapabilityTag> Capabilities,
    ImmutableArray<ContextualOrderAction> ContextualActions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProjectedLocationLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProjectedDockedFacilityId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ProjectedPropellantKg = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ProjectedPropellantCapacityKg = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<OrderStepShadowProjection> StepProjections = default);
