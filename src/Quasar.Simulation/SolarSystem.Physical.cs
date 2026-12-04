namespace Quasar.Simulation;

internal static partial class SolarSystem
{
    private const string PlanetaryConstantsUrl = "https://naif.jpl.nasa.gov/pub/naif/generic_kernels/pck/pck00011.tpc";
    private const string EarthOrientationUrl = "https://naif.jpl.nasa.gov/pub/naif/generic_kernels/pck/earth_000101_270228_261202.bpc";
    private const string SolarNominalsUrl = "https://www.iau.org/static/resolutions/IAU2015_English.pdf";
    private const string Wgs84Url = "https://earth-info.nga.mil/?action=wgs84&dir=wgs84";
    private const string FactSheetsUrl = "https://nssdc.gsfc.nasa.gov/planetary/factsheet/";
    private const double OneBarPa = 100_000;

    /// <summary>
    /// Enrich only legacy catalogues whose complete orbital definitions match the shipped Sol fixture.
    /// A matching ID alone cannot establish that a checkpoint uses the Sol reference frame and epoch.
    /// </summary>
    internal static IEnumerable<CelestialBody> EnrichLegacyCatalogue(IEnumerable<CelestialBody> bodies)
    {
        var saved = bodies.ToArray();
        var stockById = OrbitalBodies.ToDictionary(body => body.Id, StringComparer.Ordinal);
        if (saved.Length != stockById.Count
            || saved.Any(body => !stockById.Remove(body.Id, out var stock) || body != stock))
            return saved;

        return saved.Select(AttachPhysicalDefinition);
    }

    internal static bool HasStockOrbits(IReadOnlyDictionary<string, CelestialBody> catalogue) =>
        catalogue.Count == OrbitalBodies.Length && OrbitalBodies.All(stock =>
            catalogue.TryGetValue(stock.Id, out var body) &&
            (body.Physical is null ? body : body with { Physical = null }) == stock);

    private static CelestialBody AttachPhysicalDefinition(CelestialBody body) =>
        PhysicalDefinitions.TryGetValue(body.Id, out var physical) ? body with { Physical = physical } : body;

    // Supplement the existing body definitions by ID. Source shape and rotation affect only planetary queries.
    // Basis vectors are columns Z and X of the source frame-to-ECLIPJ2000 transform at JD 2461353.5 TDB.
    private static readonly Dictionary<string, BodyPhysicalDefinition> PhysicalDefinitions = new(StringComparer.Ordinal)
    {
        [Sun] = new(
            Classification: CompositionClass(BodyCompositionClass.Stellar, CelestialClassificationSource("star-sun")),
            Shape: PhysicalValue<BodyReferenceShape>.Known(new(695700, 695700, ReferenceSurfaceKind.Photosphere),
                new("IAU Resolution B3 (2015)", SolarNominalsUrl, PhysicalEvidence.Nominal, "Nominal photospheric radius.")),
            Rotation: PckRotation("IAU_SUN", 14.1844,
                new(0.122353493472328, -0.031037870245067, 0.992001145788536),
                new(-0.061997704612759, -0.99779788774272, -0.023572438119854)),
            Environment: ReferenceEnvironment(Sun)),

        ["planet-mercury"] = new(
            Classification: CompositionClass(BodyCompositionClass.Terrestrial, CelestialClassificationSource("planet-mercury")),
            Shape: PckShape(199, 2440.53, 2438.26, kind: ReferenceSurfaceKind.SolidSurface),
            Rotation: PckRotation("IAU_MERCURY", 6.1385108,
                new(0.091309465906673, -0.081635366548458, 0.99247077960227),
                new(0.358999559161643, 0.93231606300741, 0.043658620913966)),
            Environment: ReferenceEnvironment("planet-mercury")),

        ["planet-venus"] = new(
            Classification: CompositionClass(BodyCompositionClass.Terrestrial, CelestialClassificationSource("planet-venus")),
            Shape: PckShape(299, 6051.8, 6051.8, kind: ReferenceSurfaceKind.SolidSurface),
            Rotation: PckRotation("IAU_VENUS", -1.4813688,
                new(0.018690814168902, 0.01087252286146, 0.999766193523431),
                new(0.84100520011768, 0.540595613475839, -0.02160176070836)),
            Environment: ReferenceEnvironment("planet-venus")),

        [Earth] = new(
            Classification: CompositionClass(BodyCompositionClass.Terrestrial, CelestialClassificationSource("planet-earth")),
            Shape: PhysicalValue<BodyReferenceShape>.Known(new(6378.137, 6378.137 * (1 - 1 / 298.257223563),
                ReferenceSurfaceKind.SolidSurface, DatumId: "earth-wgs84"),
                new("NGA WGS 84", Wgs84Url, PhysicalEvidence.Nominal, "WGS 84 defining semi-major axis and inverse flattening.")),
            Rotation: EarthRotation(
                new(0.002622936268609, 0.397802537820434, 0.917467307923804),
                new(0.674951564246376, 0.676260420495933, -0.295147809736128)),
            Environment: ReferenceEnvironment(Earth),
            Placement: BodyPlacementCapabilities.Ground | BodyPlacementCapabilities.Atmospheric),

        ["planet-mars"] = new(
            Classification: CompositionClass(BodyCompositionClass.Terrestrial, CelestialClassificationSource("planet-mars")),
            Shape: PckShape(499, 3396.19, 3376.2, kind: ReferenceSurfaceKind.SolidSurface, datumId: "mars-iau2015"),
            Rotation: PckRotation("IAU_MARS", 350.891982443297,
                new(0.446122983923873, -0.055935579519091, 0.893221973620624),
                new(0.850285022910338, -0.284938801630324, -0.442521478732774)),
            Environment: ReferenceEnvironment("planet-mars"),
            Placement: BodyPlacementCapabilities.Ground | BodyPlacementCapabilities.Atmospheric),

        ["planet-jupiter"] = new(
            Classification: CompositionClass(BodyCompositionClass.GasGiant, CelestialClassificationSource("planet-jupiter")),
            Shape: PckShape(599, 71492, 66854, kind: ReferenceSurfaceKind.AtmosphericPressureLevel, pressurePa: OneBarPa),
            Rotation: PckRotation("IAU_JUPITER", 870.536,
                new(-0.014593490894844, -0.035789621994172, 0.999252787327119),
                new(-0.096752473736086, 0.994720233304474, 0.034214270131637)),
            Environment: ReferenceEnvironment("planet-jupiter")),

        ["planet-saturn"] = new(
            Classification: CompositionClass(BodyCompositionClass.GasGiant, CelestialClassificationSource("planet-saturn")),
            Shape: PckShape(699, 60268, 54364, kind: ReferenceSurfaceKind.AtmosphericPressureLevel, pressurePa: OneBarPa),
            Rotation: PckRotation("IAU_SATURN", 810.7939024,
                new(0.08550533625165, 0.462438722416019, 0.882518705457699),
                new(0.1446595224676, 0.870614628086144, -0.470216749937591)),
            Environment: ReferenceEnvironment("planet-saturn")),

        ["planet-uranus"] = new(
            Classification: CompositionClass(BodyCompositionClass.IceGiant, CelestialClassificationSource("planet-uranus")),
            Shape: PckShape(799, 25559, 24973, kind: ReferenceSurfaceKind.AtmosphericPressureLevel, pressurePa: OneBarPa),
            Rotation: PckRotation("IAU_URANUS", -501.1600928,
                new(-0.211999581537799, -0.967989001879952, 0.1343632005694),
                new(0.92723870215435, -0.155808824940209, 0.340517252570067)),
            Environment: ReferenceEnvironment("planet-uranus")),

        ["planet-neptune"] = new(
            Classification: CompositionClass(BodyCompositionClass.IceGiant, CelestialClassificationSource("planet-neptune")),
            Shape: PckShape(899, 24764, 24341, kind: ReferenceSurfaceKind.AtmosphericPressureLevel, pressurePa: OneBarPa),
            Rotation: PckRotation("IAU_NEPTUNE", 541.1397757,
                new(0.360412697393627, -0.313272950869957, 0.878614105173983),
                new(-0.873962026574626, -0.442623736098969, 0.200685336652587)),
            Environment: ReferenceEnvironment("planet-neptune")),

        ["dwarfplanet-pluto"] = new(
            Shape: PckShape(999, 1188.3, 1188.3),
            Rotation: PckRotation("IAU_PLUTO", 56.3625225,
                new(-0.677967909916917, 0.624497537629506, -0.387765829615724),
                new(0.721045323511152, 0.667590752584351, -0.185516113873047)),
            Environment: ReferenceEnvironment("dwarfplanet-pluto")),

        ["moon-moon"] = new(
            Classification: CompositionClass(BodyCompositionClass.Rocky, CelestialClassificationSource("moon-moon")),
            Shape: PckShape(301, 1737.4, 1737.4),
            Rotation: PckRotation("IAU_MOON", 13.17635815,
                new(0.015848960559944, 0.0223520227168, 0.99962452827531),
                new(0.781254252284719, 0.623657294786459, -0.026331956757532)),
            Environment: ReferenceEnvironment("moon-moon")),

        ["moon-phobos"] = new(
            Shape: PckShape(401, 13, 9.1, intermediateKm: 11.4),
            Rotation: PckRotation("IAU_PHOBOS", 1128.84475928,
                new(0.429587420327909, -0.051994205933262, 0.901527176986574),
                new(-0.885507433926858, -0.219944470328764, 0.409268877917769))),

        ["moon-deimos"] = new(
            Shape: PckShape(402, 7.8, 5.1, intermediateKm: 6),
            Rotation: PckRotation("IAU_DEIMOS", 285.16188899,
                new(0.404132280804777, -0.05966572050404, 0.912752486388431),
                new(0.314555994005651, -0.927944821451536, -0.199932325991557))),

        ["moon-io"] = new(
            Shape: PckShape(501, 1829.4, 1815.7, intermediateKm: 1819.4),
            Rotation: PckRotation("IAU_IO", 203.4889538,
                new(-0.014416716679534, -0.036167566993898, 0.999241745213801),
                new(0.174171642568544, -0.984158549286993, -0.033108741901446))),

        ["moon-europa"] = new(
            Shape: PckShape(502, 1562.6, 1559.5, intermediateKm: 1560.3),
            Rotation: PckRotation("IAU_EUROPA", 101.3747235,
                new(-0.020149379959478, -0.029980449850733, 0.99934737459704),
                new(0.665672771796317, 0.745385350672806, 0.035783234780938))),

        ["moon-ganymede"] = new(
            Shape: PckShape(503, 2631.2, 2631.2),
            Rotation: PckRotation("IAU_GANYMEDE", 50.3176081,
                new(-0.014627999275737, -0.038153297660761, 0.999164824998758),
                new(0.922451067559834, 0.385082149443173, 0.028209327144552))),

        ["moon-callisto"] = new(
            Shape: PckShape(504, 2410.3, 2410.3),
            Rotation: PckRotation("IAU_CALLISTO", 21.5710715,
                new(-0.013558402103232, -0.031257305067285, 0.999419406761915),
                new(-0.928427576803881, 0.371512155755137, -0.000976092334002))),

        ["moon-titan"] = new(
            Classification: CompositionClass(BodyCompositionClass.MixedRockAndIce, CelestialClassificationSource("moon-titan")),
            Shape: PckShape(606, 2575.15, 2574.47, intermediateKm: 2574.78),
            Rotation: PckRotation("IAU_TITAN", 22.5769768,
                new(0.088337048062939, 0.461932651479113, 0.882504839327809),
                new(0.995119203334045, -0.001807171359112, -0.098663596566793)),
            Environment: ReferenceEnvironment("moon-titan")),

        ["moon-enceladus"] = new(
            Shape: PckShape(602, 256.6, 248.3, intermediateKm: 251.4),
            Rotation: PckRotation("IAU_ENCELADUS", 262.7318996,
                new(0.085638196670939, 0.462698786323871, 0.882369498795922),
                new(-0.121607972310334, -0.874147078706337, 0.470189733894463))),

        ["moon-rhea"] = new(
            Shape: PckShape(605, 765, 762.4, intermediateKm: 763.1),
            Rotation: PckRotation("IAU_RHEA", 79.6900478,
                new(0.083081275462543, 0.467064532078275, 0.88031143610771),
                new(0.076956939048155, 0.877720483586167, -0.472952832981898))),

        ["moon-iapetus"] = new(
            Shape: PckShape(608, 745.7, 712.1),
            Rotation: PckRotation("IAU_IAPETUS", 4.5379572,
                new(0.193012498812904, 0.219160384282744, 0.956407288378251),
                new(0.031226160982548, -0.975614199614704, 0.217259891329379))),

        ["moon-miranda"] = new(
            Shape: PckShape(705, 240.4, 232.9, intermediateKm: 234.2),
            Rotation: PckRotation("IAU_MIRANDA", -254.6906892,
                new(-0.281832986824202, -0.949186437759043, 0.140054539062639),
                new(0.482686480267843, -0.266420350238376, -0.83428649680161))),

        ["moon-ariel"] = new(
            Shape: PckShape(701, 581.1, 577.7, intermediateKm: 577.9),
            Rotation: PckRotation("IAU_ARIEL", -142.8356681,
                new(-0.214692488708854, -0.967013773393163, 0.13708208256339),
                new(0.100000614815634, -0.161381658655775, -0.981812526547714))),

        ["moon-umbriel"] = new(
            Shape: PckShape(702, 584.7, 584.7),
            Rotation: PckRotation("IAU_UMBRIEL", -86.8688923,
                new(-0.213519829697841, -0.967377581355503, 0.136344774071404),
                new(-0.976233389374764, 0.216579906710387, 0.007843052924705))),

        ["moon-titania"] = new(
            Shape: PckShape(703, 788.9, 788.9),
            Rotation: PckRotation("IAU_TITANIA", -41.3514316,
                new(-0.21336031490982, -0.966993907844626, 0.139284450722116),
                new(-0.881803411112766, 0.129232699781068, -0.45356548971145))),

        ["moon-oberon"] = new(
            Shape: PckShape(704, 761.4, 761.4),
            Rotation: PckRotation("IAU_OBERON", -26.7394932,
                new(-0.207838095982517, -0.968872273949624, 0.134498485605033),
                new(-0.975525233436166, 0.215400384574622, 0.044194946028011))),

        ["moon-triton"] = new(
            Shape: PckShape(801, 1352.6, 1352.6),
            Rotation: PckRotation("IAU_TRITON", -61.2572637,
                new(0.528064161830843, -0.568262219715569, 0.631051733722223),
                new(0.493458749901289, -0.399440536104817, -0.772622624741312))),

        ["moon-charon"] = new(
            Shape: PckShape(901, 606, 606),
            Rotation: PckRotation("IAU_CHARON", 56.3625225,
                new(-0.677967909916917, 0.624497537629506, -0.387765829615724),
                new(-0.7210453235112, -0.667590752584217, 0.185516113873346))),

        ["dwarfplanet-ceres"] = new(
            Shape: PckShape(2000001, 487.3, 446),
            Rotation: PckRotation("IAU_CERES", 952.1532,
                new(0.144066338433912, 0.028544941742829, 0.989156244701081),
                new(-0.08395021634, -0.995627815683699, 0.040958684224163))),

        ["asteroid-pallas"] = new(
            Classification: CompositionClass(BodyCompositionClass.SmallBody, CelestialClassificationSource("asteroid-pallas")),
            Shape: ObservedShape(284, 224, "Marsset et al. (2020)", "https://doi.org/10.1038/s41550-019-1007-5",
                "SPHERE triaxial fit. Semi-axes 284 × 266 × 224 km (±6 km).", intermediateKm: 266),
            Rotation: PckRotation("IAU_PALLAS", 1105.8036,
                new(0.837521199079693, 0.478193680353576, -0.264365363014928),
                new(0.29584666419397, -0.80363157455698, -0.516382652361957))),

        ["asteroid-vesta"] = new(
            Classification: CompositionClass(BodyCompositionClass.SmallBody, CelestialClassificationSource("asteroid-vesta")),
            Shape: PckShape(2000004, 289, 229, intermediateKm: 280),
            Rotation: PckRotation("IAU_VESTA", 1617.3329428,
                new(0.466256371810675, -0.260307516770297, 0.845485063415568),
                new(-0.850999206476117, 0.129112699626537, 0.509048388045936))),

        ["asteroid-hygiea"] = new(
            Classification: CompositionClass(BodyCompositionClass.SmallBody, CelestialClassificationSource("asteroid-hygiea")),
            Shape: ObservedShape(217, 217, "Vernazza et al. (2019)",
                "https://www.eso.org/public/archives/releases/sciencepapers/eso1918/eso1918a.pdf",
                "Volume-equivalent radius 217 ± 7 km, represented by an approximate sphere."),
            Rotation: PhysicalValue<BodyRotation>.Unavailable),

        ["asteroid-eros"] = new(
            Classification: CompositionClass(BodyCompositionClass.SmallBody, CelestialClassificationSource("asteroid-eros")),
            Shape: PckShape(2000433, 17, 5.5, intermediateKm: 5.5),
            Rotation: PckRotation("IAU_EROS", 1639.38864745,
                new(0.936495000172318, 0.290226994946179, 0.196838527876938),
                new(0.022980070436766, -0.610886385742255, 0.791384697904556))),

        ["asteroid-bennu"] = new(
            Classification: CompositionClass(BodyCompositionClass.SmallBody, CelestialClassificationSource("asteroid-bennu")),
            Shape: ObservedShape(.246, .246, "NASA OSIRIS-REx", "https://science.nasa.gov/blogs/osiris-rex/2016/09/08/why-visit-bennu/",
                "Approximate effective diameter 492 m. The actual body is top-shaped and this is not a placement datum."),
            Rotation: PhysicalValue<BodyRotation>.Unavailable),

        ["dwarfplanet-eris"] = new(
            Shape: ObservedShape(1163, 1163, "Sicardy et al. (2011)", "https://doi.org/10.1038/nature10550",
                "Occultation radius 1163 ± 6 km under the spherical limb fit."),
            Rotation: PhysicalValue<BodyRotation>.Unavailable),

        ["dwarfplanet-haumea"] = new(
            Shape: ObservedShape(1161, 513, "Ortiz et al. (2017)", "https://doi.org/10.1038/nature24051",
                "Occultation and light-curve triaxial fit. Semi-axis uncertainties ±30, ±4 and ±16 km.", intermediateKm: 852),
            Rotation: PhysicalValue<BodyRotation>.Unavailable),

        ["dwarfplanet-makemake"] = new(
            Shape: ObservedShape(714, 714, "JPL Solar System Dynamics", "https://ssd.jpl.nasa.gov/planets/phys_par.html",
                "Mean radius represented by an approximate sphere. Mass remains unknown in the Sol simulation."),
            Rotation: PhysicalValue<BodyRotation>.Unavailable),

        ["comet-halley"] = new(
            Classification: CompositionClass(BodyCompositionClass.SmallBody, CelestialClassificationSource("comet-halley")),
            Shape: PckShape(1000036, 8, 4, intermediateKm: 4),
            Rotation: PhysicalValue<BodyRotation>.Unavailable),
    };

    private static PhysicalValue<BodyReferenceShape> PckShape(int naifId, double equatorialKm, double polarKm,
        ReferenceSurfaceKind kind = ReferenceSurfaceKind.ApproximateFigure, double? intermediateKm = null,
        double? pressurePa = null, string? datumId = null)
    {
        var reference = kind == ReferenceSurfaceKind.AtmosphericPressureLevel
            ? "Reference figure at 1 bar (100,000 Pa)."
            : "Conventional reference radii.";
        return PhysicalValue<BodyReferenceShape>.Known(new(equatorialKm, polarKm, kind, intermediateKm, pressurePa, datumId),
            new("NASA/JPL NAIF pck00011.tpc", PlanetaryConstantsUrl, PhysicalEvidence.Nominal,
                $"BODY{naifId}_RADII in kilometres. {reference}"));
    }

    private static PhysicalValue<BodyReferenceShape> ObservedShape(double equatorialKm, double polarKm,
        string source, string url, string notes, double? intermediateKm = null) =>
        PhysicalValue<BodyReferenceShape>.Known(
            new(equatorialKm, polarKm, ReferenceSurfaceKind.ApproximateFigure, intermediateKm),
            new(source, url, PhysicalEvidence.Estimated, notes));

    private static PhysicalValue<BodyRotation> PckRotation(string frame, double degreesPerDay,
        Position3 pole, Position3 primeMeridian) =>
        PhysicalValue<BodyRotation>.Known(new(pole, primeMeridian, degreesPerDay * (Math.PI / 180 / 86400)),
            new("NASA/JPL NAIF pck00011.tpc", PlanetaryConstantsUrl, PhysicalEvidence.Model,
                $"{frame} basis sampled into ECLIPJ2000 at JD 2461353.5 TDB. Linear prime-meridian coefficient and fixed pole thereafter."));

    private static PhysicalValue<BodyRotation> EarthRotation(Position3 pole, Position3 primeMeridian) =>
        PhysicalValue<BodyRotation>.Known(new(pole, primeMeridian, 7.292115e-5),
            new("NASA/JPL NAIF Earth PCK and NGA WGS 84", EarthOrientationUrl, PhysicalEvidence.Model,
                "ITRF93 basis sampled into ECLIPJ2000 at JD 2461353.5 TDB. WGS 84 nominal angular rate and fixed pole thereafter."));

    private static PhysicalValue<BodyCompositionClass> CompositionClass(BodyCompositionClass value, string source) =>
        PhysicalValue<BodyCompositionClass>.Known(value, new("NASA/JPL", source, PhysicalEvidence.Nominal,
            "Broad body classification."));

    private static string CelestialClassificationSource(string bodyId) => bodyId switch
    {
        "moon-moon" => "https://science.nasa.gov/moon/facts/",
        "moon-titan" => "https://science.nasa.gov/saturn/moons/titan/facts/",
        _ when bodyId.StartsWith("asteroid-", StringComparison.Ordinal) || bodyId.StartsWith("comet-", StringComparison.Ordinal)
            => "https://ssd.jpl.nasa.gov/sb/",
        _ => "https://science.nasa.gov/solar-system/solar-system-facts/",
    };
}
