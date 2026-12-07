namespace Quasar.Simulation;

/// <summary>Physics-grounded analytic estimate for an explicit surface-to-orbit shuttle transfer.</summary>
public sealed record SurfaceToOrbitEstimate(
    bool IsFeasible,
    string Reason,
    double SurfaceGravityMps2,
    double SurfacePressureBar,
    double OrbitalVelocityMps,
    double RequiredDeltaVMps,
    double RequiredPropellantKg,
    double DurationSeconds,
    double MaxPayloadKg);

/// <summary>
/// Simplified V1 analytic surface-to-orbit transfer model (Decision D2):
/// computes gravity-loss + atmospheric drag Δv, Tsiolkovsky propellant consumption, and realistic
/// ascent/descent flight duration without teleportation. Full atmospheric reentry aerodynamics are deferred to V2.
/// </summary>
public static class SpaceportTransferModel
{
    public const double MaxShuttlePayloadKg = 35_000.0;
    public const double ShuttleDryMassKg = 24_000.0;
    public const double ShuttleEffectiveExhaustVelocityMps = 6_200.0;
    public const double MaxSupportedSurfaceGravityMps2 = 25.0;
    public const double MaxSupportedSurfacePressureBar = 25.0;

    public static SurfaceToOrbitEstimate Evaluate(
        CelestialBody body,
        bool hasSolidSurface,
        double gravitationalParameterKm3PerS2,
        double surfacePressureBar,
        double payloadMassKg,
        bool isAscent)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!double.IsFinite(payloadMassKg) || payloadMassKg <= 0)
            return Infeasible("Payload mass must be positive.");
        if (payloadMassKg > MaxShuttlePayloadKg)
            return Infeasible($"Payload ({payloadMassKg:F0} kg) exceeds V1 shuttle capacity ({MaxShuttlePayloadKg:F0} kg).");
        if (!hasSolidSurface || body.Kind is CelestialBodyKind.Star or CelestialBodyKind.Station)
            return Infeasible($"Body '{body.Name}' does not have a solid launch surface.");

        var radiusKm = Math.Max(1.0, body.RadiusKm);
        var radiusM = radiusKm * 1_000.0;
        var muM3PerS2 = Math.Max(1e6, gravitationalParameterKm3PerS2 * 1e9);
        var gravity = muM3PerS2 / (radiusM * radiusM);
        var pressure = Math.Max(0.0, double.IsFinite(surfacePressureBar) ? surfacePressureBar : 0.0);

        if (gravity > MaxSupportedSurfaceGravityMps2)
            return Infeasible($"Surface gravity ({gravity:F1} m/s²) exceeds V1 shuttle rating ({MaxSupportedSurfaceGravityMps2:F0} m/s²).");
        if (pressure > MaxSupportedSurfacePressureBar)
            return Infeasible($"Surface pressure ({pressure:F1} bar) exceeds V1 shuttle rating ({MaxSupportedSurfacePressureBar:F0} bar).");

        // Low parking orbit altitude scales modestly with body radius (e.g. ~100 km Luna, ~200 km Earth).
        var lowOrbitAltKm = Math.Clamp(radiusKm * 0.035, 30.0, 250.0);
        var orbitRadiusM = (radiusKm + lowOrbitAltKm) * 1_000.0;
        var vOrb = Math.Sqrt(muM3PerS2 / orbitRadiusM);

        double deltaV;
        double durationSeconds;
        if (isAscent)
        {
            // Gravity losses + atmospheric drag losses.
            var dragMultiplier = 1.12 + 0.14 * Math.Min(3.0, pressure);
            deltaV = vOrb * dragMultiplier;
            // Realistic ascent + orbital phasing window (15 min Luna -> 45 min Earth).
            durationSeconds = Math.Clamp(600.0 + deltaV * 0.22, 900.0, 3_600.0);
        }
        else
        {
            // Descent: airless bodies require full propulsive deorbit + powered landing; atmospheres allow aerobraking.
            var descentFactor = pressure >= 0.05 ? 0.18 : 0.96;
            deltaV = vOrb * descentFactor;
            durationSeconds = Math.Clamp(600.0 + vOrb * 0.18, 900.0, 3_200.0);
        }

        // Tsiolkovsky rocket equation: m_prop = (m_dry + m_payload) * (exp(dV / ve) - 1)
        var dryPlusPayload = ShuttleDryMassKg + payloadMassKg;
        var massRatio = Math.Exp(deltaV / ShuttleEffectiveExhaustVelocityMps);
        var propellantKg = Math.Round(dryPlusPayload * (massRatio - 1.0), 1);

        if (!double.IsFinite(propellantKg) || propellantKg > 500_000.0)
            return Infeasible($"Required propellant ({propellantKg:F0} kg) exceeds V1 shuttle launch envelope.");

        return new SurfaceToOrbitEstimate(
            IsFeasible: true,
            Reason: isAscent
                ? $"Ascent from {body.Name}: Δv {deltaV:F0} m/s, propellant {propellantKg / 1_000.0:F2} t, flight {durationSeconds / 60.0:F0} min."
                : $"Descent to {body.Name}: Δv {deltaV:F0} m/s, propellant {propellantKg / 1_000.0:F2} t, flight {durationSeconds / 60.0:F0} min.",
            SurfaceGravityMps2: Math.Round(gravity, 3),
            SurfacePressureBar: Math.Round(pressure, 4),
            OrbitalVelocityMps: Math.Round(vOrb, 1),
            RequiredDeltaVMps: Math.Round(deltaV, 1),
            RequiredPropellantKg: propellantKg,
            DurationSeconds: Math.Round(durationSeconds, 0),
            MaxPayloadKg: MaxShuttlePayloadKg);
    }

    private static SurfaceToOrbitEstimate Infeasible(string reason) =>
        new(false, reason, 0, 0, 0, 0, 0, 0, MaxShuttlePayloadKg);
}
