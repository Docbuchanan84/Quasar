using System.Collections.Immutable;

namespace Quasar.Simulation;

public enum GeographyEvidence { Unavailable, SurveyDerived, Interpolated, Modelled, Synthetic, NotApplicable }

public readonly record struct GeographySurface(double? NamedElevationKm, double? EllipsoidHeightKm,
    GeographyEvidence Evidence, double? BedrockHeightKm = null, byte HydroClass = 0,
    double? LiquidSurfaceHeightKm = null);

public sealed record GeographyWorldDefinition(string BodyId, ulong Seed, int GeneratorVersion,
    string? SurveyPackId = null, string? SurveyContentHash = null);

public sealed record GeographyDescription(string WorldId, string Version, bool HasTerrain, string Source,
    string? VerticalDatum, double? EffectiveResolutionKm, double? VerticalUncertaintyMetres, int MaxTileLevel,
    string? Status = null);

/// <summary>Map-independent geography for a catalogue. No relief is generated when a catalogue is opened.</summary>
public sealed class PlanetaryGeography : IPlanetaryEnvironmentQueries
{
    public const string ShowcaseId = "planet-geography-test";
    internal const int CurrentVersion = 1;
    private const int Version = CurrentVersion;
    private const string GeneratedSource = "Quasar fictional geography";

    private readonly IReadOnlyDictionary<string, CelestialBody> bodies;
    private readonly Dictionary<string, GeographyWorldDefinition> definitions;
    private readonly PlanetarySurveyPacks? packs;
    private readonly IPlanetaryEnvironmentProviderRegistry providers;

    public PlanetaryGeography(IReadOnlyDictionary<string, CelestialBody> bodies,
        ImmutableArray<GeographyWorldDefinition> definitions = default, PlanetarySurveyPacks? packs = null,
        IPlanetaryEnvironmentProviderRegistry? providers = null)
    {
        this.bodies = bodies;
        this.packs = packs;
        this.providers = providers ?? AuthoredPlanetaryEnvironmentRegistry.Default;
        this.definitions = new(StringComparer.Ordinal);
        if (definitions.IsDefault)
            foreach (var definition in this.providers.DefaultDefinitions(bodies)) Add(definition);
        else
            foreach (var definition in definitions) Add(definition);
    }

    public ImmutableArray<GeographyWorldDefinition> Definitions =>
        [.. definitions.Values.OrderBy(definition => definition.BodyId, StringComparer.Ordinal)];

    public PlanetaryGeography WithPacks(PlanetarySurveyPacks? repository)
    {
        var current = Definitions;
        // Legacy Sol checkpoints predate a lunar survey definition.
        if (providers is AuthoredPlanetaryEnvironmentRegistry && bodies.ContainsKey("moon-moon")
            && !definitions.ContainsKey("moon-moon")
            && providers.DefaultDefinitions(bodies).FirstOrDefault(definition => definition.BodyId == "moon-moon") is { } luna
            && repository?.Find(luna) is not null)
            current = current.Add(luna);
        return new(bodies, current, repository, providers);
    }

    public BodyProperties ShowcaseProperties() =>
        new(AuthoredPlanetaryEnvironmentRegistry.ShowcaseBody, new(0, null, null, null), new(null, null, null, null));

    public PlanetaryWorld Resolve(string bodyId)
    {
        var body = providers.TryGetVirtualBody(bodyId)
            ?? (bodies.TryGetValue(bodyId, out var found) ? found : throw new KeyNotFoundException("Unknown celestial body."));
        definitions.TryGetValue(bodyId, out var definition);
        var manifest = definition is null ? null : packs?.Find(definition);
        var recipe = providers.ResolveRecipe(body, definition);
        return new(body, definition, manifest, packs, recipe);
    }

    public BodySurfaceEnvironment GetSurfaceEnvironment(string bodyId, GeodeticPosition location, long atTicks)
    {
        var world = Resolve(bodyId);
        location = PlanetaryCoordinates.Normalize(location);
        Position3? reference = null;
        LocalTangentAxes? tangent = null;
        if (world.Shape is { } shape && shape.SupportsGeodeticCoordinates())
        {
            reference = PlanetaryCoordinates.ToBodyFixed(shape, location with { HeightKm = 0 });
            tangent = PlanetaryCoordinates.LocalTangentFrame(location);
        }
        var surface = world.SampleSurface(location);
        var atmosphere = world.SampleAtmosphere(location, surface);
        var metadata = world.Describe();
        return new(bodyId, location, atTicks, world.Body.Physical?.Shape ?? PhysicalValue<BodyReferenceShape>.Unknown,
            reference, tangent, Fact(surface.EllipsoidHeightKm, metadata.Source, surface.Evidence),
            Fact(atmosphere.PressurePa, atmosphere.Source ?? metadata.Source, atmosphere.Evidence),
            Fact(atmosphere.TemperatureK, atmosphere.Source ?? metadata.Source, atmosphere.Evidence));

        PhysicalValue<double> Fact(double? value, string source, GeographyEvidence evidence) => value is { } number
            ? PhysicalValue<double>.Known(number, new(source, metadata.Version,
                evidence == GeographyEvidence.SurveyDerived ? PhysicalEvidence.Measured : PhysicalEvidence.Model))
            : evidence == GeographyEvidence.NotApplicable ? PhysicalValue<double>.NotApplicable : PhysicalValue<double>.Unavailable;
    }

    public static string? InspectionDatum(string bodyId, BodyReferenceShape shape) =>
        AuthoredPlanetaryEnvironmentRegistry.Default.InspectionDatum(bodyId, shape);

    public string? InspectionDatumFor(string bodyId, BodyReferenceShape shape) =>
        providers.InspectionDatum(bodyId, shape);

    private void Add(GeographyWorldDefinition? definition)
    {
        if (definition is null || string.IsNullOrWhiteSpace(definition.BodyId) || definition.GeneratorVersion != Version
            || definition.SurveyPackId != providers.ExpectedSurveyPackId(definition.BodyId)
            || definition.SurveyContentHash is { } hash
                && (definition.SurveyPackId is null || !PlanetarySurveyPacks.IsHash(hash))
            || providers.TryGetVirtualBody(definition.BodyId) is null && (!bodies.TryGetValue(definition.BodyId, out var body)
                || body.Physical?.Shape?.Observation?.Value is not { } shape || !shape.SupportsGeodeticCoordinates())
            || !definitions.TryAdd(definition.BodyId, definition))
            throw new InvalidDataException("Invalid or unsupported planetary geography definition.");
        if (definition.SurveyContentHash is null && packs?.Find(definition) is { } manifest)
            definitions[definition.BodyId] = definition with { SurveyContentHash = manifest.ContentHash };
    }

    internal static ulong StableSeed(string id)
    {
        var hash = 14695981039346656037UL;
        foreach (var character in id)
            hash = unchecked((hash ^ character) * 1099511628211UL);
        return hash;
    }

    public sealed class PlanetaryWorld
    {
        private readonly GeographyWorldDefinition? definition;
        private readonly PlanetarySurveyPacks.SurveyManifest? manifest;
        private readonly PlanetarySurveyPacks? packs;

        internal PlanetaryWorld(CelestialBody body, GeographyWorldDefinition? definition,
            PlanetarySurveyPacks.SurveyManifest? manifest, PlanetarySurveyPacks? packs, PlanetaryEnvironmentRecipe recipe)
        {
            Body = body;
            this.definition = definition;
            this.manifest = manifest;
            this.packs = packs;
            Recipe = recipe;
            Shape = body.Physical?.Shape?.Observation?.Value;
        }

        public CelestialBody Body { get; }
        public BodyReferenceShape? Shape { get; }
        public ulong Seed => definition?.Seed ?? 0;
        public PlanetaryEnvironmentRecipe Recipe { get; }
        internal PlanetaryBodyDepositIndex? SurveyedDeposits => manifest is not null ? packs!.Deposits(Body.Id) : null;
        private bool IsGeneratedOnly => Recipe.CustomSurface is null && definition is { SurveyPackId: null }
            && Shape?.Kind == ReferenceSurfaceKind.SolidSurface;

        public GeographyDescription Describe()
        {
            var version = FormattableString.Invariant($"{Body.Id}-g{definition?.GeneratorVersion ?? Version}-{Seed:x16}-{definition?.SurveyContentHash ?? "reference"}");
            if (Recipe.CustomSurface is { } custom)
                return custom.Describe(Body, definition, version);
            if (manifest is { } source)
                return new(Body.Id, version + "-survey-v2", true, source.Source, source.Datum, source.EffectiveResolutionKm,
                    source.VerticalUncertaintyMetres, 12);
            if (IsGeneratedOnly)
                return new(Body.Id, version, true, GeneratedSource, "Generated mean sea level", null, null, 12);
            if (Shape?.Kind == ReferenceSurfaceKind.AtmosphericPressureLevel)
                return new(Body.Id, version, false, "Representative atmospheric reference", "1 bar", null, null, 0,
                    "Solid terrain is inapplicable at this pressure reference.");
            return new(Body.Id, version, false, definition?.SurveyPackId ?? "Reference figure",
                null, null, null, 0, definition?.SurveyPackId is null ? "No geography model is configured."
                    : "The campaign’s survey pack is unavailable.");
        }

        public GeographySurface SampleSurface(GeodeticPosition location, double? displaySpacingKm = null)
        {
            location = PlanetaryCoordinates.Normalize(location);
            if (Recipe.CustomSurface is { } custom) return custom.SampleSurface(Body, Seed, location, displaySpacingKm);
            if (IsGeneratedOnly) return GeneratedTerrain(location, Seed, Shape!.EquatorialRadiusKm, displaySpacingKm);
            if (manifest is not null) return SurveyTerrain(location, manifest);
            return new(null, null, Shape?.Kind is ReferenceSurfaceKind.AtmosphericPressureLevel or ReferenceSurfaceKind.Photosphere
                ? GeographyEvidence.NotApplicable : GeographyEvidence.Unavailable);
        }

        public PlanetaryWaterSample SampleWater(GeodeticPosition location, GeographySurface surface)
        {
            if (manifest?.BodyId == "planet-mars" && packs!.IsMarsPolarCap(location) is { } ice)
                return PlanetaryHydrology.MappedMarsWater(ice);
            return Recipe.Hydrology.Sample(location, surface);
        }

        public PlanetaryGeologicUnit? SampleGeologyUnit(GeodeticPosition location, GeographySurface surface,
            PlanetaryWaterSample water) =>
            Recipe.Geology.SurfaceUnit(Body.Id, Seed, location, surface, water);

        public PlanetaryGeologyProfile SampleGeologyProfile(GeodeticPosition location, GeographySurface surface,
            PlanetaryWaterSample water, double maximumDepthKm = 5)
        {
            var geology = Recipe.Geology.Profile(Body.Id, Seed, location, surface, water, maximumDepthKm, Shape?.EquatorialRadiusKm);
            if (maximumDepthKm <= 0 || SurveyedDeposits is not { } index) return geology;
            location = PlanetaryCoordinates.Normalize(location);
            var deposits = index.QueryAt(
                double.RadiansToDegrees(location.LatitudeRadians), double.RadiansToDegrees(location.LongitudeRadians), maximumDepthKm);
            return deposits.IsEmpty ? geology : geology with { Occurrences = [.. geology.Occurrences, .. deposits.Select(deposit => deposit.ToOccurrence())] };
        }

        public string? SampleTileResource(GeodeticPosition location, GeographySurface surface, PlanetaryWaterSample water)
        {
            if (SurveyedDeposits is not { } index)
                return Recipe.Geology.TileResource(Body.Id, Seed, location, surface, water, Shape?.EquatorialRadiusKm);
            location = PlanetaryCoordinates.Normalize(location);
            return index.PrimaryAt(
                double.RadiansToDegrees(location.LatitudeRadians), double.RadiansToDegrees(location.LongitudeRadians))?.CommodityId;
        }

        public PlanetaryAtmosphereSample SampleAtmosphere(GeodeticPosition location, GeographySurface surface) =>
            Recipe.Atmosphere.Sample(location, surface, Body.Physical?.Environment, Recipe.Hydrology);

        public double? SlopeDegrees(GeodeticPosition location)
        {
            if (Shape is not { } shape || !Describe().HasTerrain) return null;
            location = PlanetaryCoordinates.Normalize(location);
            var radius = Math.Sqrt(shape.EquatorialRadiusKm * shape.PolarRadiusKm);
            var distance = SlopeSpacingKm / 2;
            var offset = distance / radius;
            var direction = Direction(location);
            var tangent = PlanetaryCoordinates.LocalTangentFrame(location);
            var east = Gradient(Vector3d.From(tangent.East));
            var north = Gradient(Vector3d.From(tangent.North));
            return east is { } e && north is { } n ? double.RadiansToDegrees(Math.Atan(double.Hypot(e, n))) : null;

            double? Gradient(Vector3d axis)
            {
                var lowerLocation = Angles(direction - axis * offset);
                var upperLocation = Angles(direction + axis * offset);
                var lower = SampleSurface(lowerLocation).EllipsoidHeightKm;
                var upper = SampleSurface(upperLocation).EllipsoidHeightKm;
                if (lower is null || upper is null) return null;
                var lowerReference = Vector3d.From(PlanetaryCoordinates.ToBodyFixed(shape, lowerLocation));
                var upperReference = Vector3d.From(PlanetaryCoordinates.ToBodyFixed(shape, upperLocation));
                return (upper.Value - lower.Value) / (upperReference - lowerReference).Length;
            }
        }

        public double? VerticalUncertaintyMetres(GeographyEvidence evidence) => Recipe.CustomSurface is { } custom
            ? custom.VerticalUncertaintyMetres(evidence)
            : evidence switch
            {
                GeographyEvidence.SurveyDerived => manifest?.VerticalUncertaintyMetres,
                GeographyEvidence.Interpolated => manifest?.InterpolationUncertaintyMetres,
                _ => null,
            };

        public double[][][]? MappedRiverLines(double west, double south, double east, double north) =>
            Recipe.CustomSurface is { } custom
                ? custom.MappedRiverLines(west, south, east, north)
                : manifest is { } source ? packs?.Rivers(source)?.Lines(west, south, east, north) : null;

        public (double[][][]? Lines, int[]? Orders, double[]? WidthsKm) MappedRiverFeatures(double west, double south, double east, double north) =>
            Recipe.CustomSurface is { } custom
                ? custom.MappedRiverFeatures(west, south, east, north)
                : (manifest is { } source ? packs?.Rivers(source)?.Lines(west, south, east, north) : null, null, null);

        public string? MappedRiverNear(GeodeticPosition location)
        {
            location = PlanetaryCoordinates.Normalize(location);
            if (Recipe.CustomSurface is { } custom) return custom.MappedRiverNear(location);
            if (manifest is not { } source || packs?.Rivers(source) is not { } riverIndex) return null;
            return riverIndex.NameNear(double.RadiansToDegrees(location.LongitudeRadians),
                double.RadiansToDegrees(location.LatitudeRadians), 5);
        }

        public double SlopeSpacingKm => Recipe.CustomSurface is { } custom
            ? custom.SlopeSpacingKm(Body, definition)
            : IsGeneratedOnly ? 0.4 : manifest is { } source
                ? Math.Clamp(source.EffectiveResolutionKm / 4, 0.15, 2) : 1;

        private GeographySurface SurveyTerrain(GeodeticPosition location, PlanetarySurveyPacks.SurveyManifest source)
        {
            var column = (location.LongitudeRadians / Math.Tau + 0.5) * source.Width - 0.5;
            var row = (0.5 - location.LatitudeRadians / Math.PI) * source.Height - 0.5;
            var capWeight = 1d;
            if (row < 0)
            {
                capWeight = 1 + 2 * row;
                row = 0;
            }
            else if (row > source.Height - 1)
            {
                capWeight = 1 - 2 * (row - (source.Height - 1));
                row = source.Height - 1;
            }
            capWeight = Math.Clamp(capWeight, 0, 1);

            var regular = Interpolate(column, row);
            if (capWeight < 1)
                regular = Blend(Interpolate(source.Width / 2d - 0.5, row), regular, capWeight);
            return regular;

            GeographySurface Interpolate(double columnIndex, double rowIndex)
            {
                var left = (int)Math.Floor(columnIndex);
                var top = (int)Math.Floor(rowIndex);
                var first = Blend(packs!.Read(source, left, top), packs.Read(source, left + 1, top), columnIndex - left);
                var second = Blend(packs.Read(source, left, top + 1), packs.Read(source, left + 1, top + 1), columnIndex - left);
                return Blend(first, second, rowIndex - top);
            }
        }

        private static GeographySurface Blend(GeographySurface left, GeographySurface right, double ratio)
        {
            if (ratio <= 0.000000001) return left;
            if (ratio >= 0.999999999) return right;
            if (!left.EllipsoidHeightKm.HasValue || !right.EllipsoidHeightKm.HasValue)
                return new(null, null, GeographyEvidence.Unavailable, null, ratio < 0.5 ? left.HydroClass : right.HydroClass);
            return new(Mix(left.NamedElevationKm, right.NamedElevationKm), Mix(left.EllipsoidHeightKm, right.EllipsoidHeightKm),
                left.Evidence == GeographyEvidence.SurveyDerived && right.Evidence == GeographyEvidence.SurveyDerived
                    ? GeographyEvidence.SurveyDerived : GeographyEvidence.Interpolated,
                Mix(left.BedrockHeightKm, right.BedrockHeightKm), ratio < 0.5 ? left.HydroClass : right.HydroClass);

            double? Mix(double? a, double? b) => a + (b - a) * ratio;
        }
    }

    private static GeographySurface GeneratedTerrain(GeodeticPosition location, ulong seed, double radiusKm, double? displaySpacingKm)
    {
        var direction = Direction(location);
        var latitude = location.LatitudeRadians;
        var longitude = location.LongitudeRadians;
        var baseHeight = 1.25 + 2.4 * Noise(direction * 3.1, seed) + 0.8 * Noise(direction * 9.3, seed ^ 473);
        var interior = Smooth((latitude + 0.52) / 0.46);
        var oceanFloor = -1.4 + 0.6 * Noise(direction * 5.2, seed ^ 728);
        var fine = 0.75 * Detail(direction, radiusKm, 100, seed, displaySpacingKm);
        var height = oceanFloor * (1 - interior) + (baseHeight + fine) * interior;
        var riverLongitude = 0.35 + 0.16 * Math.Sin(5 * latitude);
        var channelDistance = Math.Abs(longitude - riverLongitude);
        var lakeLongitude = 0.35 + 0.16 * Math.Sin(5 * 0.42);
        var lakeDistance = double.Hypot((longitude - lakeLongitude) / 0.055, (latitude - 0.42) / 0.035);
        if (lakeDistance < 1.3)
        {
            var bed = 0.8 - 0.24 * (1 - lakeDistance * lakeDistance);
            height = bed + (height - bed) * Smooth((lakeDistance - 1) / 0.3);
            if (lakeDistance < 1) return new(height, height, GeographyEvidence.Synthetic, height, 3, 0.8);
        }
        const double mouth = -0.365;
        const double lakeOutlet = 0.365;
        if (latitude is > -0.42 and < 0.42 && channelDistance < 0.09)
        {
            var stream = 0.8 * Math.Clamp((latitude - mouth) / (lakeOutlet - mouth), 0, 1);
            var bed = stream - 0.008;
            var trench = bed + (Math.Max(height, stream + 0.01) - bed) * Smooth(channelDistance / 0.09);
            height = Lerp(height, trench, Smooth((latitude + 0.42) / (mouth + 0.42)));
            if (latitude > mouth && channelDistance < 0.0013)
                return new(height, height, GeographyEvidence.Synthetic, height, 6, stream);
        }
        var ocean = height < 0 && latitude < -0.12;
        return new(height, height, GeographyEvidence.Synthetic, height, ocean ? (byte)2 : (byte)1);
    }

    private static double Detail(Vector3d direction, double radius, double span, ulong seed, double? spacing)
    {
        var value = 0d;
        var amplitude = 0.52;
        for (var octave = 0; octave < 5; octave++)
        {
            if (spacing is { } sampleSpacing && sampleSpacing * 1.2 > span) break;
            value += amplitude * Noise(direction * (radius / span), seed + (ulong)octave * 5279);
            amplitude *= 0.46;
            span *= 0.32;
            if (span < 0.075) break;
        }
        return value;
    }

    private static Vector3d Direction(GeodeticPosition location)
    {
        var (sinLatitude, cosLatitude) = Math.SinCos(location.LatitudeRadians);
        var (sinLongitude, cosLongitude) = Math.SinCos(location.LongitudeRadians);
        return new(cosLatitude * cosLongitude, cosLatitude * sinLongitude, sinLatitude);
    }

    private static GeodeticPosition Angles(Vector3d direction) =>
        new(Math.Atan2(direction.Z, double.Hypot(direction.X, direction.Y)), Math.Atan2(direction.Y, direction.X), 0);

    private static double Noise(Vector3d p, ulong seed)
    {
        var x = (long)Math.Floor(p.X);
        var y = (long)Math.Floor(p.Y);
        var z = (long)Math.Floor(p.Z);
        var u = Smooth(p.X - x);
        var v = Smooth(p.Y - y);
        var w = Smooth(p.Z - z);
        var lower = Lerp(Lerp(Knot(x, y, z), Knot(x + 1, y, z), u), Lerp(Knot(x, y + 1, z), Knot(x + 1, y + 1, z), u), v);
        var upper = Lerp(Lerp(Knot(x, y, z + 1), Knot(x + 1, y, z + 1), u),
            Lerp(Knot(x, y + 1, z + 1), Knot(x + 1, y + 1, z + 1), u), v);
        return Lerp(lower, upper, w);

        double Knot(long i, long j, long k)
        {
            unchecked
            {
                var n = seed ^ (ulong)i * 0x9e3779b185ebca87 ^ (ulong)j * 0xc2b2ae3d27d4eb4f ^ (ulong)k * 0x165667b19e3779f9;
                n = (n ^ (n >> 30)) * 0xbf58476d1ce4e5b9;
                n = (n ^ (n >> 27)) * 0x94d049bb133111eb;
                return ((n ^ (n >> 31)) >> 11) * (1d / (1UL << 52)) - 1;
            }
        }
    }

    private static double Lerp(double a, double b, double quantity) => a + (b - a) * quantity;

    private static double Smooth(double quantity)
    {
        quantity = Math.Clamp(quantity, 0, 1);
        return quantity * quantity * (3 - 2 * quantity);
    }
}
