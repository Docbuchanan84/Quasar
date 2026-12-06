using System.Diagnostics;
using Quasar.Simulation;
using Xunit.Abstractions;

namespace Quasar.Simulation.Tests;

public sealed class TerrestrialWorkloadBenchmarkTests(ITestOutputHelper output)
{
    private const long TicksPerSecond = 10_000_000L;
    private static readonly UniverseSeed Seed = new("0123456789abcdef0123456789abcdef");

    [Fact]
    public void MultiBodyTerrestrialMovementAndRoutingScalesWithinInteractiveBudget()
    {
        var manifest = UniversePresets.CreateManifest(Seed, UniversePresets.DevMedium);
        var sectors = new GalacticSectorRegistry(manifest);
        var builder = new SystemCatalogueBuilder(manifest);

        var wetSystems = sectors.FindInSphere(new(default, sectors.GenerationRadiusParsecs), limit: 400).Items
            .Where(s => !s.IsAuthored)
            .Select(builder.Build)
            .Where(c => c.Descriptors.Values.Any(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial))
            .Take(3)
            .ToArray();
        Assert.Equal(3, wetSystems.Length);

        var campaign = SeededCampaign.Create(manifest);
        var cache = new PlanetaryBackboneCache();

        var totalPlaced = 0;
        var aStarRoutesPlanned = 0;
        var swRoute = new Stopwatch();

        foreach (var cat in wetSystems)
        {
            var desc = cat.Descriptors.Values.First(d => d.EnvironmentClass == PlanetaryEnvironmentClass.WetTerrestrial);
            var backbone = cache.GetOrBuild(manifest, desc);
            var geo = new PlanetaryGeography(cat.Definition.Catalogue.Bodies,
                providers: new GeneratedPlanetaryEnvironmentRegistry(manifest, cat, cache));
            var world = geo.Resolve(desc.LocalId);
            var radiusKm = world.Shape!.EquatorialRadiusKm;

            var landSites = new List<GeodeticPosition>(80);
            var oceanSites = new List<GeodeticPosition>(40);
            for (var i = 0; i < backbone.CellCount && (landSites.Count < 80 || oceanSites.Count < 40); i += 5)
            {
                var pt = backbone.CellCenterGeodetic(i) with { HeightKm = 0 };
                var env = PlanetaryEnvironment.At(world, pt);
                if (landSites.Count < 80 && env.Water.Coverage == PlanetaryWaterCoverage.Dry && env.Surface.EllipsoidHeightKm is > 0.1 and < 1.8)
                    landSites.Add(pt);
                else if (oceanSites.Count < 40 && env.Water.Coverage == PlanetaryWaterCoverage.Ocean
                    && env.Water.Liquid is PlanetaryLiquid.Water or PlanetaryLiquid.Brine
                    && env.Water.LiquidDepthKm is > 0.4)
                    oceanSites.Add(pt);
            }

            // Place up to 100 moving units per body across all 4 domains
            for (var i = 0; i < 40 && i < landSites.Count; i++)
            {
                var origin = landSites[i] with { HeightKm = 6.5 };
                var placed = campaign.PlacePlanetaryEntity(cat.Definition.Id, desc.LocalId, world,
                    PlanetaryEntityKind.AtmosphericCraft, origin, headingRadians: (i * 0.27) % Math.Tau, altitudeKm: 6.5, label: $"Air-{i}");
                var dest = PlanetaryGeodesics.DestinationPoint(origin, (i * 0.63) % Math.Tau, 240, radiusKm);
                campaign.IssuePlanetaryRouteOrder(cat.Definition.Id, desc.LocalId, placed.Id, world,
                    [new PlanetaryWaypoint("wp-1", double.RadiansToDegrees(dest.LatitudeRadians), double.RadiansToDegrees(dest.LongitudeRadians), true, AltitudeKm: 6.5)],
                    PlanetaryRouteMode.Manual, orderedSpeedMps: 210, targetAltitudeKm: 6.5);
                totalPlaced++;
            }
            for (var i = 0; i < 35 && i < landSites.Count; i++)
            {
                var origin = landSites[i];
                var hdgRad = (i * 0.41) % Math.Tau;
                var placed = campaign.PlacePlanetaryEntity(cat.Definition.Id, desc.LocalId, world,
                    PlanetaryEntityKind.TankCompany, origin, headingRadians: hdgRad, label: $"Armor-{i}");
                campaign.IssuePlanetaryDirectOrder(cat.Definition.Id, desc.LocalId, placed.Id, world, double.RadiansToDegrees(hdgRad), 11.0);
                totalPlaced++;
            }
            for (var i = 0; i < 25 && i < oceanSites.Count; i++)
            {
                var origin = oceanSites[i];
                var hdgRad = (i * 0.5) % Math.Tau;
                var kind = i % 2 == 0 ? PlanetaryEntityKind.NavalShip : PlanetaryEntityKind.Submarine;
                var placed = campaign.PlacePlanetaryEntity(cat.Definition.Id, desc.LocalId, world,
                    kind, origin, headingRadians: hdgRad, depthMetres: kind == PlanetaryEntityKind.Submarine ? 120 : null, label: $"Sea-{i}");
                campaign.IssuePlanetaryDirectOrder(cat.Definition.Id, desc.LocalId, placed.Id, world, double.RadiansToDegrees(hdgRad), 10.0);
                totalPlaced++;
            }

            if (landSites.Count >= 10)
            {
                swRoute.Start();
                for (var r = 0; r < 3; r++)
                {
                    var from = landSites[r];
                    var dest = PlanetaryGeodesics.DestinationPoint(from, 0.8 + r, 90.0, radiusKm);
                    _ = PlanetaryRouting.PlanRoute(world, PlanetaryMobilityProfile.TankCompanyDefault,
                        PlanetaryEntityArchetypes.Get(PlanetaryEntityKind.TankCompany).DefaultDimensions,
                        from, [new PlanetaryWaypoint("wp-a", double.RadiansToDegrees(dest.LatitudeRadians), double.RadiansToDegrees(dest.LongitudeRadians), true, SpeedMps: 12)],
                        PlanetaryRouteMode.Auto,
                        defaultDepthMetres: 0,
                        defaultAltitudeKm: null);
                    aStarRoutesPlanned++;
                }
                swRoute.Stop();
            }
        }

        Assert.True(totalPlaced >= 200, $"Expected at least 200 placed moving units, got {totalPlaced}.");

        var swAdvance = Stopwatch.StartNew();
        const long stepTicks = 900L * TicksPerSecond;
        for (var step = 0; step < 24; step++)
            campaign.AdvanceTo(campaign.AtTicks + stepTicks);
        swAdvance.Stop();

        var swSummary = Stopwatch.StartNew();
        var counted = 0;
        for (var i = 0; i < 100; i++)
        {
            foreach (var cat in wetSystems)
                counted += campaign.GetSystemTerrestrialSummary(cat.Definition.Id).TotalEntities;
        }
        swSummary.Stop();
        Assert.Equal(totalPlaced * 100, counted);

        output.WriteLine($"Terrestrial Workload Benchmark: {totalPlaced} moving units across {wetSystems.Length} bodies");
        output.WriteLine($"  24 x 15-min advances (6h total) + spatial tree sync: {swAdvance.Elapsed.TotalMilliseconds:F2} ms ({swAdvance.Elapsed.TotalMilliseconds / 24.0:F2} ms/step)");
        output.WriteLine($"  {aStarRoutesPlanned} bounded Auto A* route plans: {swRoute.Elapsed.TotalMilliseconds:F2} ms ({swRoute.Elapsed.TotalMilliseconds / Math.Max(1, aStarRoutesPlanned):F2} ms/route)");
        output.WriteLine($"  300 sparse system terrestrial summaries: {swSummary.Elapsed.TotalMilliseconds:F2} ms");

        Assert.True(swAdvance.Elapsed < TimeSpan.FromSeconds(15), $"Multi-body advance took {swAdvance.Elapsed.TotalMilliseconds:F1} ms");
    }
}
