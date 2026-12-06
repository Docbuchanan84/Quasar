using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Broad ecological or abiotic surface regime for biome classification and presentation.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PlanetaryBiomeCategory>))]
public enum PlanetaryBiomeCategory
{
    Marine,
    Freshwater,
    ExoticLiquid,
    Cryospheric,
    Vegetated,
    Arid,
    Alpine,
    Volcanic,
    Barren,
    Atmospheric,
}

/// <summary>Authoritative surface biome sample derived from climate, relief, hydrology, and world regime.</summary>
public sealed record PlanetaryBiomeSample(
    string BiomeId,
    string Name,
    PlanetaryBiomeCategory Category,
    double? LocalTemperatureK,
    double? MoistureIndex,
    GeographyEvidence Evidence,
    string? Qualification = null);

/// <summary>
/// Extension hook for planetary biome classification. Separated from terrain relief, hydrography, and geology
/// so future climate circulation, rain-shadow, biosphere, and habitability models can replace or enrich this seam
/// without touching terrain storage or placement logic.
/// </summary>
public interface IPlanetaryBiomeProvider
{
    PlanetaryBiomeSample Classify(
        CelestialBody body,
        GeodeticPosition location,
        GeographySurface surface,
        PlanetaryWaterSample water,
        PlanetaryAtmosphereSample atmosphere,
        ulong seed);
}

/// <summary>
/// Cheap, deterministic, physically motivated biome classifier covering wet terrestrials,
/// cryo-hydrocarbon worlds, frozen ice shells, arid/volcanic worlds, airless bodies, and gas envelopes.
/// </summary>
public sealed class PlanetaryBiomeClassifier : IPlanetaryBiomeProvider
{
    public static PlanetaryBiomeClassifier Default { get; } = new();

    public PlanetaryBiomeSample Classify(
        CelestialBody body,
        GeodeticPosition location,
        GeographySurface surface,
        PlanetaryWaterSample water,
        PlanetaryAtmosphereSample atmosphere,
        ulong seed)
    {
        ArgumentNullException.ThrowIfNull(body);
        location = PlanetaryCoordinates.Normalize(location);

        var shapeKind = body.Physical?.Shape?.Observation?.Value.Kind;
        if (shapeKind is ReferenceSurfaceKind.AtmosphericPressureLevel or ReferenceSurfaceKind.Photosphere
            || water.Coverage == PlanetaryWaterCoverage.NotApplicable)
        {
            return new(
                "atmospheric-envelope",
                "Atmospheric Envelope",
                PlanetaryBiomeCategory.Atmospheric,
                atmosphere.TemperatureK,
                null,
                GeographyEvidence.NotApplicable,
                "Pressure-level gas envelope with no solid surface biome.");
        }

        var env = body.Physical?.Environment;
        var hasAtmosphere = env?.Atmosphere?.Observation?.Value == AtmosphereKind.Atmosphere
            || (atmosphere.PressurePa is > 100);
        var pressurePa = atmosphere.PressurePa ?? env?.ReferencePressurePa?.Observation?.Value ?? 0;
        var absLat = Math.Abs(location.LatitudeRadians);
        var latFrac = absLat / (Math.PI / 2.0);
        var elevKm = surface.NamedElevationKm ?? surface.EllipsoidHeightKm ?? 0.0;
        var seaKm = water.LiquidSurfaceHeightKm ?? 0.0;
        var relElevKm = elevKm - seaKm;
        var localTempK = EstimateLocalTemperatureK(atmosphere, env, latFrac, relElevKm);
        var evidence = surface.Evidence == GeographyEvidence.Synthetic
            ? GeographyEvidence.Synthetic
            : GeographyEvidence.Modelled;

        // 1. Liquid bodies & sea ice (fluid-type aware for future hydrography expansion)
        if (water.Coverage == PlanetaryWaterCoverage.FloatingIce)
        {
            return new("sea-ice", "Polar Sea Ice", PlanetaryBiomeCategory.Cryospheric, localTempK, 1.0, evidence,
                "Floating ice sheet over liquid ocean.");
        }

        if (water.Coverage == PlanetaryWaterCoverage.Ocean)
        {
            if (water.Liquid is PlanetaryLiquid.Methane or PlanetaryLiquid.Ethane)
            {
                return new("hydrocarbon-sea", "Cryogenic Hydrocarbon Sea", PlanetaryBiomeCategory.ExoticLiquid,
                    localTempK, 1.0, evidence, $"Liquid {water.Liquid.Value.ToString().ToLowerInvariant()} marine basin.");
            }
            if (water.Liquid == PlanetaryLiquid.Brine)
            {
                return new("brine-sea", "Saline Brine Ocean", PlanetaryBiomeCategory.ExoticLiquid,
                    localTempK, 1.0, evidence, "Hypersaline cold ocean remaining liquid below 273 K.");
            }
            if (water.LiquidDepthKm is > 3.2)
            {
                return new("abyssal-ocean", "Abyssal Ocean Basin", PlanetaryBiomeCategory.Marine,
                    localTempK, 1.0, evidence, "Deep marine basin (> 3.2 km depth).");
            }
            if (localTempK < 276.0 || latFrac > 0.72)
            {
                return new("polar-ocean", "Polar Ocean", PlanetaryBiomeCategory.Marine,
                    localTempK, 1.0, evidence, "Cold high-latitude marine waters.");
            }
            return new("temperate-ocean", "Temperate & Tropical Ocean", PlanetaryBiomeCategory.Marine,
                localTempK, 1.0, evidence, "Open liquid water ocean.");
        }

        if (water.Coverage == PlanetaryWaterCoverage.InlandLiquid)
        {
            var isHydrocarbon = water.Liquid is PlanetaryLiquid.Methane or PlanetaryLiquid.Ethane;
            return isHydrocarbon
                ? new("hydrocarbon-lake", "Hydrocarbon Lake", PlanetaryBiomeCategory.ExoticLiquid, localTempK, 1.0, evidence)
                : new("freshwater-lake", "Inland Lake & Basin", PlanetaryBiomeCategory.Freshwater, localTempK, 1.0, evidence);
        }

        if (water.Coverage == PlanetaryWaterCoverage.River)
        {
            var isHydrocarbon = water.Liquid is PlanetaryLiquid.Methane or PlanetaryLiquid.Ethane;
            return isHydrocarbon
                ? new("hydrocarbon-channel", "Hydrocarbon River Channel", PlanetaryBiomeCategory.ExoticLiquid, localTempK, 0.95, evidence)
                : new("river-corridor", "Riparian River Corridor", PlanetaryBiomeCategory.Freshwater, localTempK, 0.95, evidence);
        }

        // 2. Grounded ice & cryosphere
        if (water.Coverage == PlanetaryWaterCoverage.GroundedIce)
        {
            if (localTempK < 170.0)
            {
                return relElevKm > 0.9
                    ? new("tectonic-ice-ridges", "Cryo-Tectonic Ice Ridges", PlanetaryBiomeCategory.Cryospheric, localTempK, 0.15, evidence)
                    : new("cryo-ice-plains", "Cryogenic Ice Plains", PlanetaryBiomeCategory.Cryospheric, localTempK, 0.2, evidence);
            }
            return new("polar-ice-sheet", "Glaciated Ice Sheet", PlanetaryBiomeCategory.Cryospheric, localTempK, 0.45, evidence);
        }

        // 3. Airless & scorching/volcanic worlds
        if (localTempK >= 680.0)
        {
            return relElevKm < 0.0
                ? new("lava-plains", "Volcanic Basalt Plains", PlanetaryBiomeCategory.Volcanic, localTempK, 0.0, evidence)
                : new("volcanic-highlands", "Scorched Volcanic Highlands", PlanetaryBiomeCategory.Volcanic, localTempK, 0.0, evidence);
        }

        if (!hasAtmosphere || pressurePa < 1_000.0)
        {
            return elevKm > 0.8
                ? new("cratered-highlands", "Cratered Regolith Highlands", PlanetaryBiomeCategory.Barren, localTempK, 0.0, evidence)
                : new("regolith-barrens", "Airless Regolith Plains", PlanetaryBiomeCategory.Barren, localTempK, 0.0, evidence);
        }

        // 4. Thin / dry atmospheres (Mars-like or dry terrestrial)
        var isWetCapable = body.Id == "planet-earth"
            || (pressurePa >= 18_000.0 && localTempK is >= 230.0 and <= 345.0 && water.Evidence != GeographyEvidence.NotApplicable
                && (surface.Evidence == GeographyEvidence.Synthetic || body.Id == PlanetaryGeography.ShowcaseId));

        // Deterministic regional moisture variation (0..1) combining Hadley-cell bands + spherical noise
        var dir = PlanetaryBackbone.DirectionFromGeodetic(location);
        var noiseMoisture = 0.5 + 0.5 * BackboneNoise.ValueNoise(dir * 3.8, seed ^ 0x517cc1b727220a95UL);
        var hadleyDryness = Math.Exp(-Math.Pow((latFrac - 0.30) / 0.14, 2.0)) * 0.42; // Subtropical arid belt (~27° lat)
        var coastalBonus = relElevKm >= 0 && relElevKm < 0.45 ? (1.0 - relElevKm / 0.45) * 0.22 : 0.0;
        var moisture = Math.Clamp(0.45 + (noiseMoisture - 0.5) * 0.65 - hadleyDryness + coastalBonus, 0.0, 1.0);

        if (!isWetCapable || localTempK < 180.0)
        {
            if (localTempK < 180.0)
            {
                return new("cryo-barrens", "Cryogenic Barrens", PlanetaryBiomeCategory.Cryospheric, localTempK, 0.05, evidence);
            }
            if (relElevKm > 2.2)
            {
                return new("volcanic-basalt", "Basalt Uplands & Ridges", PlanetaryBiomeCategory.Volcanic, localTempK, 0.05, evidence);
            }
            return elevKm < -0.5
                ? new("dusty-lowlands", "Dusty Sedimentary Lowlands", PlanetaryBiomeCategory.Arid, localTempK, 0.05, evidence)
                : new("arid-barrens", "Arid Rocky Barrens", PlanetaryBiomeCategory.Arid, localTempK, 0.05, evidence);
        }

        // 5. Habitable / wet terrestrial climate biomes (Whittaker-inspired T × Moisture × Relief)
        if (relElevKm >= 2.3 || (relElevKm >= 1.7 && localTempK < 276.0))
        {
            return new("alpine-mountain", "Alpine Peaks & Ridges", PlanetaryBiomeCategory.Alpine, localTempK, moisture, evidence);
        }
        if (localTempK < 268.0)
        {
            return new("polar-ice-sheet", "Glaciated Highland Ice", PlanetaryBiomeCategory.Cryospheric, localTempK, moisture, evidence);
        }
        if (localTempK < 277.0)
        {
            return new("tundra", "Sub-Polar Tundra", PlanetaryBiomeCategory.Cryospheric, localTempK, moisture, evidence);
        }
        if (localTempK < 284.0)
        {
            return moisture >= 0.38
                ? new("boreal-forest", "Boreal Taiga Forest", PlanetaryBiomeCategory.Vegetated, localTempK, moisture, evidence)
                : new("cold-desert", "Cold Steppe & Desert", PlanetaryBiomeCategory.Arid, localTempK, moisture, evidence);
        }
        if (localTempK < 296.0)
        {
            if (moisture < 0.24)
                return new("hot-desert", "Arid Desert", PlanetaryBiomeCategory.Arid, localTempK, moisture, evidence);
            if (moisture < 0.44)
                return new("temperate-grassland", "Temperate Grassland & Steppe", PlanetaryBiomeCategory.Vegetated, localTempK, moisture, evidence);
            if (relElevKm < 0.12 && moisture > 0.72)
                return new("wetland-basin", "Coastal Wetland & Delta", PlanetaryBiomeCategory.Vegetated, localTempK, moisture, evidence);
            return new("temperate-forest", "Temperate Broadleaf Forest", PlanetaryBiomeCategory.Vegetated, localTempK, moisture, evidence);
        }

        // Warm tropical & subtropical belt (>= 296 K)
        if (moisture < 0.25)
            return new("hot-desert", "Subtropical Sand & Rock Desert", PlanetaryBiomeCategory.Arid, localTempK, moisture, evidence);
        if (moisture < 0.52)
            return new("savanna", "Tropical Savanna & Woodland", PlanetaryBiomeCategory.Vegetated, localTempK, moisture, evidence);
        return new("tropical-rainforest", "Tropical Rainforest", PlanetaryBiomeCategory.Vegetated, localTempK, moisture, evidence);
    }

    private static double EstimateLocalTemperatureK(
        PlanetaryAtmosphereSample atmosphere,
        BodyEnvironment? env,
        double latFrac,
        double relElevKm)
    {
        if (atmosphere.TemperatureK is { } atmoT && double.IsFinite(atmoT))
        {
            // Apply mild latitude variation on top of reference column temperature when column is globally uniform.
            return Math.Max(30.0, atmoT + 14.0 - 38.0 * latFrac - Math.Max(0.0, relElevKm) * 5.2);
        }
        var refT = env?.ReferenceTemperatureK?.Observation?.Value ?? 255.0;
        return Math.Max(30.0, refT + 16.0 - 44.0 * latFrac - Math.Max(0.0, relElevKm) * 5.2);
    }
}
