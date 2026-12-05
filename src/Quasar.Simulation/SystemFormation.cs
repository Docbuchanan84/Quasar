using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

[JsonConverter(typeof(JsonStringEnumConverter<PlanetFormationFamily>))]
public enum PlanetFormationFamily { Terrestrial, IceWorld, SuperEarth, SubNeptune, IceGiant, GasGiant }

[JsonConverter(typeof(JsonStringEnumConverter<SmallBodyFieldKind>))]
public enum SmallBodyFieldKind { RockyBelt, KuiperBelt, DebrisDisk }

/// <summary>Aggregate small-body belt or debris field envelope (individual minor bodies remain unmaterialized).</summary>
public sealed record AggregateSmallBodyField(
    ScopedBodyId Id,
    uint Slot,
    string Name,
    SmallBodyFieldKind Kind,
    double InnerAu,
    double OuterAu,
    double InclinationSpreadRadians,
    double EstimatedTotalMassEarth,
    double VolatileFraction,
    string Provenance);

/// <summary>Formation candidate for a natural satellite orbiting a planet candidate.</summary>
public sealed record MoonCandidate(
    ScopedBodyId Id,
    ScopedBodyId ParentId,
    uint Slot,
    string Name,
    PlanetFormationFamily Family,
    double SemiMajorAxisKm,
    double Eccentricity,
    double InclinationRadians,
    double LongitudeOfAscendingNodeRadians,
    double ArgumentOfPeriapsisRadians,
    double MeanAnomalyAtEpochRadians,
    double MassEarth,
    double VolatileFraction);

/// <summary>Formation candidate for a planet orbiting the host star, with stable slot identity and moon candidates.</summary>
public sealed record PlanetCandidate(
    ScopedBodyId Id,
    uint Slot,
    string Name,
    PlanetFormationFamily Family,
    double SemiMajorAxisAu,
    double Eccentricity,
    double InclinationRadians,
    double LongitudeOfAscendingNodeRadians,
    double ArgumentOfPeriapsisRadians,
    double MeanAnomalyAtEpochRadians,
    double MassEarth,
    double VolatileFraction,
    double CoreMassFraction,
    ImmutableArray<MoonCandidate> Moons);

/// <summary>Bounded formation blueprint feeding Phase G2 physical descriptor derivation and catalogue finalization.</summary>
public sealed record SystemFormationBlueprint(
    StellarDescriptor Star,
    double DiskSolidBudgetEarth,
    double DiskVolatileBudgetEarth,
    double UsedSolidMassEarth,
    double UsedVolatileMassEarth,
    int CandidateProposals,
    int RejectedProposals,
    ImmutableArray<PlanetCandidate> Planets,
    ImmutableArray<AggregateSmallBodyField> SmallBodyFields);

/// <summary>
/// Deterministic system formation candidate and aggregate small-body generator (stage: system-formation v1).
/// Uses correlated solid/volatile disk budgets, stable pre-rejection candidate slots, bounded proposal counts,
/// and separate random streams for planets, moons, and aggregate belts.
/// </summary>
public sealed class SystemFormationGenerator
{
    public const string StageName = "system-formation";
    public const uint StageVersion = 1;
    public const double KilometresPerAu = 149_597_870.7;
    public const double SolarMassInEarthMasses = 332_946.0487;
    public const int MaxPlanetSlots = 12;
    public const int MaxMoonSlotsPerPlanet = 4;
    public const int MaxSmallBodyFields = 3;

    private const double MinMutualHillFactor = 8.0;
    private const string ProvenanceText = "Quasar bounded disk formation model v1";

    public SystemFormationGenerator(UniverseManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        manifest.RequireStage(StageName, StageVersion);
        Manifest = manifest;
    }

    public UniverseManifest Manifest { get; }

    public SystemFormationBlueprint Generate(StellarDescriptor star)
    {
        ArgumentNullException.ThrowIfNull(star);
        var systemId = star.SystemId;

        var diskRng = Manifest.RandomFor(systemId, StageName, "formation-disk");
        var planetRng = Manifest.RandomFor(systemId, StageName, "formation-planets");
        var beltRng = Manifest.RandomFor(systemId, StageName, "formation-belts");

        var metallicityFactor = Math.Pow(10.0, Math.Clamp(star.MetallicityFeH, -1.0, 0.5));
        var diskScatter = 0.55 + 1.15 * diskRng.UnitInterval(0);
        var solidBudget = Math.Clamp(45.0 * Math.Pow(star.MassSolar, 1.1) * metallicityFactor * diskScatter, 0.5, 450.0);
        var volatileBudget = solidBudget * (1.8 + 1.4 * diskRng.UnitInterval(1));

        // Empty-system probability is higher for metal-poor disks and bounded overall (~6%–18%).
        var emptyProbability = Math.Clamp(0.10 - 0.06 * star.MetallicityFeH, 0.04, 0.20);
        var emptySystem = diskRng.UnitInterval(2) < emptyProbability;

        var planets = ImmutableArray.CreateBuilder<PlanetCandidate>();
        var proposals = 0;
        var rejected = 0;
        var usedSolids = 0.0;
        var usedVolatiles = 0.0;

        var minAu = Math.Max(0.03 * Math.Pow(star.MassSolar, 1.0 / 3.0), 8.0 * star.RadiusKm / KilometresPerAu);
        var maxAu = Math.Clamp(35.0 * Math.Pow(star.MassSolar, 0.65), 4.0, 65.0);
        var snowLineAu = Math.Max(minAu * 1.5, star.SnowLineAu);

        if (!emptySystem)
        {
            var cursorAu = minAu * (1.0 + 2.8 * diskRng.UnitInterval(3));
            var lastAcceptedAu = 0.0;
            var lastAcceptedMassEarth = 0.0;
            var lastApoapsisAu = 0.0;

            for (uint slot = 0; slot < MaxPlanetSlots; slot++)
            {
                if (cursorAu > maxAu) break;
                proposals++;

                // Assign stable candidate identity before acceptance or rejection.
                var planetId = Manifest.BodyIdAt(new(systemId, "planet", slot));
                var b = (ulong)slot * 12;

                var spacingStep = 1.48 + 0.95 * planetRng.UnitInterval(b + 0);
                var aAu = slot == 0 ? cursorAu : cursorAu * spacingStep;
                cursorAu = aAu;
                if (aAu > maxAu)
                {
                    rejected++;
                    break;
                }

                // Skip slot probabilistically to create realistic architectural gaps (e.g. asteroid belts).
                if (planetRng.UnitInterval(b + 1) < 0.22)
                {
                    rejected++;
                    continue;
                }

                var beyondSnowLine = aAu >= snowLineAu;
                var familyDraw = planetRng.UnitInterval(b + 2);
                var migrated = !beyondSnowLine && planetRng.UnitInterval(b + 3) < 0.08 * Math.Min(1.5, metallicityFactor);
                var (family, rawMassEarth, solidShare, volatileShare, cmf) =
                    ChoosePlanetFamily(beyondSnowLine, migrated, familyDraw, planetRng.UnitInterval(b + 4),
                        planetRng.UnitInterval(b + 5), metallicityFactor);

                var requiredSolids = rawMassEarth * solidShare;
                var requiredVolatiles = rawMassEarth * volatileShare;
                if (usedSolids + requiredSolids > solidBudget || usedVolatiles + requiredVolatiles > volatileBudget)
                {
                    // Try downscaling a rocky/ice candidate into remaining budget; reject giants that exceed budget.
                    if (family is PlanetFormationFamily.GasGiant or PlanetFormationFamily.IceGiant)
                    {
                        rejected++;
                        continue;
                    }
                    var solidScale = requiredSolids > 0 ? Math.Max(0.0, (solidBudget - usedSolids) / requiredSolids) : 1.0;
                    var volScale = requiredVolatiles > 0 ? Math.Max(0.0, (volatileBudget - usedVolatiles) / requiredVolatiles) : 1.0;
                    var scale = Math.Min(solidScale, volScale);
                    if (scale < 0.20 || rawMassEarth * scale < 0.03)
                    {
                        rejected++;
                        continue;
                    }
                    rawMassEarth *= scale;
                    requiredSolids *= scale;
                    requiredVolatiles *= scale;
                }

                var maxEcc = family is PlanetFormationFamily.GasGiant ? 0.14 : 0.09;
                var eccentricity = Math.Pow(planetRng.UnitInterval(b + 6), 2.0) * maxEcc;
                var periapsisAu = aAu * (1.0 - eccentricity);
                if (periapsisAu <= minAu * 0.95)
                {
                    rejected++;
                    continue;
                }

                if (lastAcceptedAu > 0)
                {
                    var mutualHillAu = MutualHillRadiusAu(aAu, lastAcceptedAu, rawMassEarth, lastAcceptedMassEarth, star.MassSolar);
                    if (periapsisAu <= lastApoapsisAu * 1.06 || aAu - lastAcceptedAu < MinMutualHillFactor * mutualHillAu)
                    {
                        rejected++;
                        continue;
                    }
                }

                var inclination = Math.Pow(planetRng.UnitInterval(b + 7), 1.8) * double.DegreesToRadians(7.0);
                var lan = planetRng.UnitInterval(b + 8) * Math.Tau;
                var argP = planetRng.UnitInterval(b + 9) * Math.Tau;
                var meanAnom = planetRng.UnitInterval(b + 10) * Math.Tau;
                var moons = GenerateMoons(systemId, planetId, family, aAu, eccentricity, rawMassEarth, star.MassSolar, beyondSnowLine);
                var romanIndex = planets.Count + 1;
                var name = FormattableString.Invariant($"{star.Name} {RomanNumeral(romanIndex)}");

                planets.Add(new(planetId, slot, name, family, aAu, eccentricity, inclination, lan, argP, meanAnom,
                    rawMassEarth, volatileShare, cmf, moons));
                usedSolids += requiredSolids;
                usedVolatiles += requiredVolatiles;
                lastAcceptedAu = aAu;
                lastAcceptedMassEarth = rawMassEarth;
                lastApoapsisAu = aAu * (1.0 + eccentricity);
            }
        }

        var fields = GenerateSmallBodyFields(systemId, star, planets, beltRng, minAu, maxAu, snowLineAu,
            Math.Max(0.0, solidBudget - usedSolids), Math.Max(0.0, volatileBudget - usedVolatiles));

        return new(star, solidBudget, volatileBudget, usedSolids, usedVolatiles,
            proposals, rejected, planets.ToImmutable(), fields);
    }

    private ImmutableArray<MoonCandidate> GenerateMoons(SystemId systemId, ScopedBodyId planetId,
        PlanetFormationFamily planetFamily, double planetAu, double planetEccentricity, double planetMassEarth,
        double starMassSolar, bool beyondSnowLine)
    {
        if (planetMassEarth < 0.25)
            return [];

        var moonRng = Manifest.RandomFor(planetId, StageName, "formation-moons");
        var periapsisKm = planetAu * (1.0 - planetEccentricity) * KilometresPerAu;
        var hillKm = periapsisKm * Math.Cbrt(planetMassEarth / (3.0 * starMassSolar * SolarMassInEarthMasses));
        var approxPlanetRadiusKm = ApproximatePlanetRadiusKm(planetFamily, planetMassEarth);
        var minMoonKm = Math.Max(approxPlanetRadiusKm * 3.5, 25_000.0);
        var maxMoonKm = hillKm * 0.35; // Conservative prograde Hill stability region.
        if (maxMoonKm <= minMoonKm * 1.35)
            return [];

        var moons = ImmutableArray.CreateBuilder<MoonCandidate>();
        var maxBudget = planetFamily is PlanetFormationFamily.GasGiant or PlanetFormationFamily.IceGiant
            ? planetMassEarth * 3e-4
            : planetMassEarth * 0.02;
        var usedMoonMass = 0.0;
        var cursorKm = minMoonKm * (1.1 + 1.2 * moonRng.UnitInterval(0));
        var prevApoKm = 0.0;

        for (uint slot = 0; slot < MaxMoonSlotsPerPlanet; slot++)
        {
            if (cursorKm > maxMoonKm) break;
            var moonId = Manifest.BodyIdAt(new(systemId, "moon", slot, planetId));
            var b = 1 + (ulong)slot * 9;

            var spawnChance = planetFamily is PlanetFormationFamily.GasGiant or PlanetFormationFamily.IceGiant ? 0.65 : 0.22;
            if (moonRng.UnitInterval(b + 0) > spawnChance)
                continue;

            var aKm = slot == 0 ? cursorKm : cursorKm * (1.55 + 0.85 * moonRng.UnitInterval(b + 1));
            cursorKm = aKm;
            if (aKm > maxMoonKm) break;

            var ecc = Math.Pow(moonRng.UnitInterval(b + 2), 2.5) * 0.05;
            if (aKm * (1.0 - ecc) <= Math.Max(minMoonKm, prevApoKm * 1.15))
                continue;

            var massFraction = 1e-5 + 0.25 * Math.Pow(moonRng.UnitInterval(b + 3), 2.0);
            var massEarth = Math.Clamp(maxBudget * massFraction, 1e-6, Math.Max(1e-6, maxBudget - usedMoonMass));
            if (usedMoonMass + massEarth > maxBudget * 1.0001 || massEarth < 1e-6)
                continue;

            var family = beyondSnowLine || planetFamily is PlanetFormationFamily.IceGiant
                ? PlanetFormationFamily.IceWorld
                : PlanetFormationFamily.Terrestrial;
            var volatileFrac = family == PlanetFormationFamily.IceWorld
                ? 0.25 + 0.45 * moonRng.UnitInterval(b + 4)
                : 0.001 + 0.02 * moonRng.UnitInterval(b + 4);
            var inc = Math.Pow(moonRng.UnitInterval(b + 5), 2.0) * double.DegreesToRadians(5.0);
            var lan = moonRng.UnitInterval(b + 6) * Math.Tau;
            var argP = moonRng.UnitInterval(b + 7) * Math.Tau;
            var meanAnom = moonRng.UnitInterval(b + 8) * Math.Tau;

            var moonName = FormattableString.Invariant($"Moon {slot + 1}");
            moons.Add(new(moonId, planetId, slot, moonName, family, aKm, ecc, inc, lan, argP, meanAnom, massEarth, volatileFrac));
            usedMoonMass += massEarth;
            prevApoKm = aKm * (1.0 + ecc);
        }

        return moons.ToImmutable();
    }

    private ImmutableArray<AggregateSmallBodyField> GenerateSmallBodyFields(SystemId systemId, StellarDescriptor star,
        ImmutableArray<PlanetCandidate>.Builder planets, UniverseRandom beltRng, double minAu, double maxAu,
        double snowLineAu, double remainingSolidsEarth, double remainingVolatilesEarth)
    {
        var fields = ImmutableArray.CreateBuilder<AggregateSmallBodyField>();
        var planetList = planets;

        // Slot 0: inner/snow-line rocky belt when a clear gap exists or when few planets formed.
        if (beltRng.UnitInterval(0) < 0.70)
        {
            var inner = Math.Max(minAu * 1.4, snowLineAu * (0.65 + 0.25 * beltRng.UnitInterval(1)));
            var outer = Math.Min(maxAu * 0.9, inner * (1.28 + 0.25 * beltRng.UnitInterval(2)));
            if (outer > inner * 1.08 && !OverlapsPlanet(planetList, inner, outer))
            {
                var id = Manifest.BodyIdAt(new(systemId, "belt", 0));
                var mass = Math.Clamp(remainingSolidsEarth * (0.002 + 0.015 * beltRng.UnitInterval(3)), 1e-4, 0.25);
                fields.Add(new(id, 0, $"{star.Name} Main Belt", SmallBodyFieldKind.RockyBelt, inner, outer,
                    double.DegreesToRadians(4.0 + 10.0 * beltRng.UnitInterval(4)), mass, 0.04 + 0.08 * beltRng.UnitInterval(5), ProvenanceText));
            }
        }

        // Slot 1: outer Kuiper-like volatile belt beyond outermost planet or snow line.
        if (beltRng.UnitInterval(10) < 0.80)
        {
            var outerPlanetEdge = planetList.Count > 0 ? planetList[^1].SemiMajorAxisAu * (1.0 + planetList[^1].Eccentricity) * 1.25 : snowLineAu * 2.5;
            var inner = Math.Min(maxAu * 1.1, Math.Max(snowLineAu * 1.8, outerPlanetEdge));
            var outer = inner * (1.35 + 0.35 * beltRng.UnitInterval(11));
            var id = Manifest.BodyIdAt(new(systemId, "belt", 1));
            var mass = Math.Clamp((remainingSolidsEarth + remainingVolatilesEarth) * (0.005 + 0.025 * beltRng.UnitInterval(12)), 1e-3, 2.0);
            fields.Add(new(id, 1, $"{star.Name} Outer Belt", SmallBodyFieldKind.KuiperBelt, inner, outer,
                double.DegreesToRadians(6.0 + 14.0 * beltRng.UnitInterval(13)), mass, 0.45 + 0.35 * beltRng.UnitInterval(14), ProvenanceText));
        }

        // Slot 2: tenuous debris disk if no planets formed and no belt was placed yet.
        if (planetList.Count == 0 && fields.Count == 0 && beltRng.UnitInterval(20) < 0.60)
        {
            var inner = Math.Max(minAu * 2.0, snowLineAu * 0.8);
            var outer = inner * 2.4;
            var id = Manifest.BodyIdAt(new(systemId, "belt", 2));
            fields.Add(new(id, 2, $"{star.Name} Debris Disk", SmallBodyFieldKind.DebrisDisk, inner, outer,
                double.DegreesToRadians(8.0), Math.Clamp(remainingSolidsEarth * 0.02, 1e-3, 1.5), 0.25, ProvenanceText));
        }

        return fields.ToImmutable();
    }

    private static (PlanetFormationFamily Family, double MassEarth, double SolidShare, double VolatileShare, double CoreMassFraction)
        ChoosePlanetFamily(bool beyondSnowLine, bool migrated, double familyDraw, double massDraw, double detailDraw, double metallicityFactor)
    {
        if (migrated)
        {
            var giant = familyDraw < 0.45;
            return giant
                ? (PlanetFormationFamily.GasGiant, 40.0 + 320.0 * Math.Pow(massDraw, 1.5), 0.08, 0.12, 0.08)
                : (PlanetFormationFamily.SubNeptune, 3.0 + 10.0 * massDraw, 0.55, 0.30, 0.25);
        }

        if (!beyondSnowLine)
        {
            if (familyDraw < 0.58)
                return (PlanetFormationFamily.Terrestrial, 0.08 + 1.8 * Math.Pow(massDraw, 1.4), 0.98, 0.02, 0.22 + 0.16 * detailDraw);
            if (familyDraw < 0.84)
                return (PlanetFormationFamily.SuperEarth, 1.8 + 6.0 * Math.Pow(massDraw, 1.3), 0.94, 0.06, 0.24 + 0.14 * detailDraw);
            return (PlanetFormationFamily.SubNeptune, 3.5 + 11.0 * Math.Pow(massDraw, 1.2), 0.58, 0.28, 0.22 + 0.10 * detailDraw);
        }

        var giantThreshold = Math.Clamp(0.28 * Math.Sqrt(metallicityFactor), 0.12, 0.45);
        if (familyDraw < giantThreshold)
            return (PlanetFormationFamily.GasGiant, 50.0 + 450.0 * Math.Pow(massDraw, 1.6), 0.07, 0.10, 0.07);
        if (familyDraw < giantThreshold + 0.28)
            return (PlanetFormationFamily.IceGiant, 10.0 + 22.0 * Math.Pow(massDraw, 1.2), 0.25, 0.55, 0.18);
        if (familyDraw < giantThreshold + 0.50)
            return (PlanetFormationFamily.SubNeptune, 4.0 + 9.0 * massDraw, 0.45, 0.42, 0.20);
        return (PlanetFormationFamily.IceWorld, 0.05 + 2.5 * Math.Pow(massDraw, 1.5), 0.52, 0.48, 0.18 + 0.12 * detailDraw);
    }

    private static double MutualHillRadiusAu(double a1, double a2, double m1Earth, double m2Earth, double starMassSolar) =>
        Math.Cbrt((m1Earth + m2Earth) / (3.0 * starMassSolar * SolarMassInEarthMasses)) * 0.5 * (a1 + a2);

    private static double ApproximatePlanetRadiusKm(PlanetFormationFamily family, double massEarth) => family switch
    {
        PlanetFormationFamily.GasGiant => 68_000.0 * Math.Pow(Math.Clamp(massEarth / 317.8, 0.1, 3.0), 0.10),
        PlanetFormationFamily.IceGiant => 25_000.0 * Math.Pow(Math.Clamp(massEarth / 17.0, 0.3, 3.0), 0.28),
        PlanetFormationFamily.SubNeptune => 15_000.0 * Math.Pow(Math.Clamp(massEarth / 6.0, 0.3, 3.0), 0.30),
        _ => 6_371.0 * Math.Pow(Math.Max(0.02, massEarth), 0.27),
    };

    private static bool OverlapsPlanet(ImmutableArray<PlanetCandidate>.Builder planets, double innerAu, double outerAu)
    {
        foreach (var planet in planets)
        {
            var pIn = planet.SemiMajorAxisAu * (1.0 - planet.Eccentricity) * 0.90;
            var pOut = planet.SemiMajorAxisAu * (1.0 + planet.Eccentricity) * 1.10;
            if (pIn <= outerAu && pOut >= innerAu)
                return true;
        }
        return false;
    }

    private static string RomanNumeral(int index) => index switch
    {
        1 => "I",
        2 => "II",
        3 => "III",
        4 => "IV",
        5 => "V",
        6 => "VI",
        7 => "VII",
        8 => "VIII",
        9 => "IX",
        10 => "X",
        11 => "XI",
        12 => "XII",
        _ => index.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };
}
