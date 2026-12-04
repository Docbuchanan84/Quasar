using System.Text.Json.Serialization;

namespace Quasar.Simulation;

/// <summary>Coverage classes used by geography packs. Missing coverage is explicit.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PlanetaryWaterCoverage>))]
public enum PlanetaryWaterCoverage : byte
{
    Unknown = 0, Dry = 1, Ocean = 2, InlandLiquid = 3, GroundedIce = 4, FloatingIce = 5, River = 6, NotApplicable = 7,
}

[JsonConverter(typeof(JsonStringEnumConverter<PlanetaryLiquid>))]
public enum PlanetaryLiquid { Water, Brine, Methane, Ethane }

/// <summary>Surface and bed heights are measured along the reference ellipsoid normal, in km.</summary>
public sealed record PlanetaryWaterSample(PlanetaryWaterCoverage Coverage, PlanetaryLiquid? Liquid,
    double? LiquidSurfaceHeightKm, double? BedHeightKm, double? LiquidDepthKm, double? IceThicknessKm,
    GeographyEvidence Evidence, string? Source, string? Qualification);

public static class PlanetaryHydrology
{
    private const byte LakeErieClass = 8;
    private const string LakeErieSource = "https://ngs.noaa.gov/web/science_edu/presentations_library/files/cgu_poster.pdf";
    private const string EarthWaterSource = "https://www.naturalearthdata.com/downloads/10m-physical-vectors/";
    private const string MarsIceSource = "https://pubs.usgs.gov/publication/sim3292";

    public static PlanetaryWaterSample At(string bodyId, GeodeticPosition location, GeographySurface surface)
    {
        location = PlanetaryCoordinates.Normalize(location);
        if (bodyId is "planet-jupiter" or "planet-saturn" or "planet-uranus" or "planet-neptune")
            return Empty(PlanetaryWaterCoverage.NotApplicable, GeographyEvidence.NotApplicable, null,
                "This pressure-level atmosphere has no mapped solid surface or seabed.");
        if (bodyId is "planet-venus" or "planet-mercury")
            return Empty(PlanetaryWaterCoverage.Dry, GeographyEvidence.Modelled,
                $"https://science.nasa.gov/{bodyId[7..]}/facts/", "This surface model has no contemporary surface liquids.");
        if (bodyId == "planet-mars")
        {
            if (Math.Abs(location.LatitudeRadians) >= 86 * Math.PI / 180)
                return new(PlanetaryWaterCoverage.GroundedIce, null, null, surface.BedrockHeightKm, null, null,
                    GeographyEvidence.Modelled, MarsIceSource, "Generalized polar-cap occurrence. Local ice thickness and composition are unresolved.");
            return Empty(PlanetaryWaterCoverage.Dry, GeographyEvidence.Modelled, MarsIceSource,
                "The surface model is dry. Ancient drainage and subsurface ice are separate from present surface liquid.");
        }

        if (bodyId == "planet-earth" && surface.HydroClass == LakeErieClass)
            return LakeErie(surface);
        var coverage = (PlanetaryWaterCoverage)surface.HydroClass;
        var fictional = bodyId != "planet-earth" && surface.Evidence == GeographyEvidence.Synthetic;
        var evidence = fictional ? GeographyEvidence.Synthetic : GeographyEvidence.Modelled;
        var source = fictional ? "Quasar procedural geography" : bodyId == "planet-earth" ? EarthWaterSource : null;
        return coverage switch
        {
            PlanetaryWaterCoverage.Dry => Empty(coverage, evidence, source, null),
            PlanetaryWaterCoverage.Ocean => Ocean(surface, fictional, source),
            PlanetaryWaterCoverage.InlandLiquid or PlanetaryWaterCoverage.River => Inland(surface, coverage, evidence, source),
            PlanetaryWaterCoverage.GroundedIce => GroundedIce(surface, evidence, source),
            PlanetaryWaterCoverage.FloatingIce => new(coverage, PlanetaryLiquid.Water, null, surface.BedrockHeightKm,
                null, null, evidence, source, "The ice underside and water-column thickness are unresolved."),
            _ => Empty(PlanetaryWaterCoverage.Unknown, GeographyEvidence.Unavailable, source,
                "No applicable coverage sample is available."),
        };
    }

    private static PlanetaryWaterSample Ocean(GeographySurface surface, bool fictional, string? source)
    {
        double? level = surface.LiquidSurfaceHeightKm;
        if (level is null && fictional) level = 0;
        if (level is null && surface.NamedElevationKm is { } relief && surface.EllipsoidHeightKm is { } ellipsoid)
            level = ellipsoid - relief; // Earth ocean uses nominal EGM2008 zero transformed to ellipsoid height.
        var bed = surface.BedrockHeightKm ?? surface.EllipsoidHeightKm;
        var depth = Difference(level, bed);
        return new(PlanetaryWaterCoverage.Ocean, PlanetaryLiquid.Water, level, bed, depth, null,
            fictional ? GeographyEvidence.Synthetic : GeographyEvidence.Modelled, source,
            depth is null ? "Water coverage is known at this scale. Compatible bed and free-surface heights are unresolved."
            : fictional ? "Static generated mean sea level." : "Static mean sea level from EGM2008 and source relief.");
    }

    private static PlanetaryWaterSample LakeErie(GeographySurface surface)
    {
        // NOAA Table 2 reports December 2015 EGM2008 dynamic heights of 173.541 to 173.653 m.
        // Use their representative value as a planning-level orthometric height over the coarse ETOPO grid.
        const double lakeLevelKm = 0.1736;
        if (surface.NamedElevationKm is { } named && surface.EllipsoidHeightKm is { } ellipsoid)
            surface = surface with { LiquidSurfaceHeightKm = lakeLevelKm + ellipsoid - named };
        var lake = Inland(surface, PlanetaryWaterCoverage.InlandLiquid, GeographyEvidence.Modelled, LakeErieSource);
        return lake with
        {
            Qualification = lake.LiquidDepthKm is null ? lake.Qualification
                : "Representative December 2015 NOAA EGM2008 level and coarse survey bed. Dynamic height approximates the orthometric level.",
        };
    }

    private static PlanetaryWaterSample Inland(GeographySurface surface, PlanetaryWaterCoverage coverage,
        GeographyEvidence evidence, string? source)
    {
        // A lake or river footprint establishes coverage only. Its DEM surface can be the water itself.
        var depth = Difference(surface.LiquidSurfaceHeightKm, surface.BedrockHeightKm);
        return new(coverage, PlanetaryLiquid.Water, surface.LiquidSurfaceHeightKm, surface.BedrockHeightKm,
            depth, null, evidence, source,
            depth is null ? "Water coverage is known at this scale. Compatible bed and free-surface heights are unresolved." : null);
    }

    private static PlanetaryWaterSample GroundedIce(GeographySurface surface, GeographyEvidence evidence, string? source) =>
        new(PlanetaryWaterCoverage.GroundedIce, null, null, surface.BedrockHeightKm, null,
            Difference(surface.EllipsoidHeightKm, surface.BedrockHeightKm), evidence, source,
            "Grounded ice thickness uses the difference between the ice surface and bed when available.");

    private static PlanetaryWaterSample Empty(PlanetaryWaterCoverage coverage, GeographyEvidence evidence, string? source,
        string? qualification) => new(coverage, null, null, null, null, null, evidence, source, qualification);

    private static double? Difference(double? upper, double? lower) =>
        upper is { } top && lower is { } bottom && top >= bottom ? top - bottom : null;
}
