namespace Quasar.Simulation;

/// <summary>
/// A named system and its validated local catalogue. An authored legacy system can have a
/// local frame without a known Galactic placement.
/// </summary>
public sealed class SystemDefinition
{
    public string Id { get; }
    public CelestialPositionService Catalogue { get; }
    public string? PrimaryBodyId { get; }
    public SystemReferenceFrame? Frame { get; }
    public string? ReferenceEpoch { get; }

    public SystemDefinition(string id, CelestialPositionService catalogue, string? primaryBodyId = null,
        SystemReferenceFrame? frame = null, string? referenceEpoch = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(catalogue);
        if (primaryBodyId is not null && (!catalogue.Bodies.TryGetValue(primaryBodyId, out var primary)
            || primary.GravitationalParameterKm3PerSecond2 <= 0))
            throw new ArgumentException("A primary body must be present in the local catalogue with positive GM.", nameof(primaryBodyId));
        Id = id;
        Catalogue = catalogue;
        PrimaryBodyId = primaryBodyId;
        Frame = frame;
        ReferenceEpoch = referenceEpoch;
    }

    /// <summary>Uses the existing body-fixed rotation, including surface velocity, before the system transform.</summary>
    public GalacticState BodyFixedToGalactic(string bodyId, CelestialState bodyFixed, long atTicks) =>
        RequireFrame().ToGalactic(Catalogue.ToInertial(bodyId, atTicks, bodyFixed), atTicks);

    public CelestialState GalacticToBodyFixed(string bodyId, GalacticState galactic, long atTicks) =>
        Catalogue.ToBodyFixed(bodyId, atTicks, RequireFrame().ToSystem(galactic, atTicks));

    private SystemReferenceFrame RequireFrame() =>
        Frame ?? throw new InvalidOperationException("The system has no declared Galactic placement.");
}
