namespace Quasar.Simulation;

/// <summary>
/// A named system and its validated local catalogue. An authored legacy system can have a
/// local frame without a known Galactic placement.
/// </summary>
public sealed class SystemDefinition
{
    public SystemId Id { get; }
    public CelestialPositionService Catalogue { get; }
    public string? PrimaryBodyId { get; }
    public SystemReferenceFrame? Frame { get; }
    public string? ReferenceEpoch { get; }

    public SystemDefinition(SystemId id, CelestialPositionService catalogue, string? primaryBodyId = null,
        SystemReferenceFrame? frame = null, string? referenceEpoch = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(id.Value, nameof(id));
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

    public CelestialState BodyStateAt(ScopedBodyId body, long atTicks) =>
        Catalogue.GetState(LocalId(body), atTicks);

    /// <summary>Uses the existing body-fixed rotation, including surface velocity, before the system transform.</summary>
    public GalacticState BodyFixedToGalactic(ScopedBodyId body, CelestialState bodyFixed, long atTicks)
    {
        var id = LocalId(body);
        return RequireFrame().ToGalactic(Catalogue.ToInertial(id, atTicks, bodyFixed), atTicks);
    }

    public CelestialState GalacticToBodyFixed(ScopedBodyId body, GalacticState galactic, long atTicks) =>
        Catalogue.ToBodyFixed(LocalId(body), atTicks, RequireFrame().ToSystem(galactic, atTicks));

    private string LocalId(ScopedBodyId body) =>
        body.System == Id ? body.LocalId : throw new ArgumentException("Body belongs to a different system.", nameof(body));

    private SystemReferenceFrame RequireFrame() =>
        Frame ?? throw new InvalidOperationException("The system has no declared Galactic placement.");
}
