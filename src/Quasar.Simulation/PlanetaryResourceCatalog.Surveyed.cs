namespace Quasar.Simulation;

public static partial class PlanetaryResourceCatalog
{
    private const string LunarTitanium = "https://ntrs.nasa.gov/citations/20000040486";
    private static readonly IReadOnlyDictionary<string, PlanetaryBodyDepositIndex> SurveyedResources =
        new Dictionary<string, PlanetaryBodyDepositIndex>(StringComparer.Ordinal)
        {
            ["planet-earth"] = new(6_378.137,
            [
                Site("planet-earth", 0, "Hamersley iron province", EconomyMaterials.IronOxideOre,
                    -22.5, 118.5, 340, 0, 0.35, 0.56, 6_378.137,
                    "https://www.ga.gov.au/education/minerals-energy/australian-mineral-facts/iron"),
                Site("planet-earth", 1, "Permian Basin hydrocarbons", EconomyMaterials.Hydrocarbons,
                    31.8, -102.5, 280, 0.45, 0.55, 0.36, 6_378.137,
                    "https://www.usgs.gov/centers/central-energy-resources-science-center/science/permian-basin-oil-and-gas-assessments"),
                Site("planet-earth", 100, "Carajás iron province", EconomyMaterials.IronOxideOre,
                    -6.1, -50.2, 65, 0, 0.20, 0.55, 6_378.137,
                    "https://www.usgs.gov/programs/mineral-resources-program/mineral-resources-data"),
                Site("planet-earth", 101, "Kiruna iron district", EconomyMaterials.IronOxideOre,
                    67.85, 20.18, 25, 0.15, 0.30, 0.55, 6_378.137,
                    "https://lkab.com/en/community-development/lkab-in-kiruna/"),
            ]),
            ["moon-moon"] = new(1_737.4,
            [
                Site("moon-moon", 1, "Mare Tranquillitatis ilmenite province", EconomyMaterials.TitaniumIlmenite,
                    8.5, 31.4, 165, 0, 0.18, 0.18, 1_737.4, LunarTitanium),
                Site("moon-moon", 100, "Cabeus LCROSS water-ice site", EconomyMaterials.WaterIce,
                    -84.678, -48.722, 5, 0, 0.06, 0.056, 1_737.4,
                    "https://science.nasa.gov/mission/lcross/"),
            ]),
            ["planet-mars"] = new(3_396.19,
            [
                Site("planet-mars", 100, "Meridiani Planum hematite", EconomyMaterials.IronOxideOre,
                    -2.02, -2.5, 175, 0, 0.06, 0.15, 3_396.19,
                    "https://pubs.usgs.gov/publication/70022667"),
                Site("planet-mars", 101, "Phoenix subsurface water ice", EconomyMaterials.WaterIce,
                    68.458, -125.75, 8, 0, 0.06, 0.24, 3_396.19,
                    "https://science.nasa.gov/mission/mars-phoenix/"),
                Site("planet-mars", 102, "Northern midlatitude ice scarp", EconomyMaterials.WaterIce,
                    54.30, -147.20, 5, 0, 0.06, 0.24, 3_396.19,
                    "https://doi.org/10.3847/PSJ/ae7b38"),
            ]),
            ["planet-mercury"] = new(2_439.4,
            [
                Site("planet-mercury", 100, "Prokofiev cold-trap water ice", EconomyMaterials.WaterIce,
                    85.46, 63.79, 15, 0, 0.06, 0.20, 2_439.4,
                    "https://science.nasa.gov/photojournal/icy-view-of-prokofiev/"),
            ]),
            ["planet-venus"] = new(6_051.8, []),
        };

    internal static PlanetaryBodyDepositIndex SurveyedIndex(string bodyId) => SurveyedResources[bodyId];

    internal static ResourceDeposit EarthIronSite(int id, string name, double latitude, double longitude) =>
        Site("planet-earth", id, name, EconomyMaterials.IronOxideOre, latitude, longitude,
            5, 0, 0.06, 0.45, 6_378.137, $"https://mrdata.usgs.gov/mrds/show-mrds.php?dep_id={id}");

    private static ResourceDeposit Site(string bodyId, int index, string name, string commodityId,
        double latitude, double longitude, double radiusKm, double topDepthKm, double thicknessKm,
        double grade, double radiusOfBodyKm, string source) =>
        MakeDeposit(bodyId, index, name, commodityId, latitude, longitude, radiusKm, topDepthKm, thicknessKm,
            grade, radiusOfBodyKm, GeographyEvidence.Modelled,
            "Published occurrence or regional geologic evidence. The game's footprint, grade, depth and recoverable reserve are planning assumptions.",
            source, minimumRadiusKm: 1);
}
