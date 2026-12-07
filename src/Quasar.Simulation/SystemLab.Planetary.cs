using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Quasar.Simulation;

public enum PlanetaryEntityKind
{
    Installation,
    GroundVehicle,
    AtmosphericVehicle,
    TankCompany,
    NavalShip,
    Submarine,
    SurfaceFacility,
    SubterraneanFacility,
    AtmosphericCraft,
    CargoRover,
    CargoShip,
    CargoAircraft,
}

public sealed record PlanetaryDimensions(double LengthMetres, double WidthMetres, double HeightMetres);

public sealed record PlanetaryMovementOrder(GeodeticPosition Destination, double ReferenceSpeedKmPerSecond,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<double> TerrainProfileKm = default)
{
    [JsonIgnore]
    public bool HasTerrainProfile => !TerrainProfileKm.IsDefault;
}

public sealed record PlanetaryEntityDefinition(string Id, string BodyId, string DatumId, PlanetaryEntityKind Kind,
    PlanetaryDimensions Dimensions, GeodeticPosition Anchor, double HeadingRadians, long AnchorAtTicks,
    PlanetaryMovementOrder? Order = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool TerrainRelative = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double DepthMetres = 0);

public sealed record PlanetaryEntitySample(string Id, string BodyId, PlanetaryEntityKind Kind, PlanetaryDimensions Dimensions,
    GeodeticPosition Location, double HeadingRadians, CelestialState BodyFixedState, PlanetaryMovementOrder? ActiveOrder,
    long? ArrivalTicks, bool TerrainRelative = false, double DepthMetres = 0, PlanetarySpatialRegion? SpatialRegion = null);

public sealed record PlanetaryEntityKinematics(PlanetaryEntitySample Entity, CelestialState InertialState);

public sealed partial class SystemLab
{
    // The same single writer that owns spacecraft orders owns these records. The clock only samples them on demand.
    private readonly Dictionary<string, Dictionary<string, PlanetaryFixture>> planetaryFixtures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BodySpatialIndexState> planetarySpatialIndexes = new(StringComparer.Ordinal);

    public IPlanetaryBodyQueries PlanetaryBodies => celestialPositions;
    public PlanetaryGeography Geography { get; private set; } = null!;
    public IPlanetaryEnvironmentQueries PlanetaryEnvironment => Geography;

    public void ConfigureGeography(PlanetarySurveyPacks? packs) => Geography = Geography.WithPacks(packs);

    public string PlacePlanetaryEntity(string bodyId, PlanetaryEntityKind kind, GeodeticPosition position, double headingRadians,
        bool terrainRelative = false, double depthMetres = 0)
    {
        var (shape, datum) = RequirePlanetaryPlacement(bodyId, kind);
        var dimensions = PlanetaryEntityArchetypes.Get(kind).DefaultDimensions;
        var id = $"planetary-{Guid.NewGuid():N}";
        var definition = new PlanetaryEntityDefinition(id, bodyId, datum, kind, dimensions,
            ValidateLocation(kind, position, terrainRelative), NormalizeHeading(headingRadians), ElapsedTicks,
            TerrainRelative: terrainRelative, DepthMetres: depthMetres);
        AddPlanetaryFixture(new(definition, shape));
        return id;
    }

    public void RepositionPlanetaryEntity(string bodyId, string entityId, GeodeticPosition position, double headingRadians,
        bool terrainRelative = false, double depthMetres = 0)
    {
        var current = RequirePlanetaryFixture(bodyId, entityId);
        var definition = current.Definition;
        var next = definition with
        {
            Anchor = ValidateLocation(definition.Kind, position, terrainRelative),
            HeadingRadians = NormalizeHeading(headingRadians),
            AnchorAtTicks = ElapsedTicks,
            Order = null,
            TerrainRelative = terrainRelative,
            DepthMetres = depthMetres,
        };
        var updated = new PlanetaryFixture(next, current.Shape);
        planetaryFixtures[bodyId][entityId] = updated;
        OnPlanetaryFixtureUpserted(bodyId, updated);
    }

    public bool RemovePlanetaryEntity(string bodyId, string entityId)
    {
        if (!planetaryFixtures.TryGetValue(bodyId, out var items) || !items.Remove(entityId))
            return false;
        OnPlanetaryFixtureRemoved(bodyId, entityId, items.Count == 0);
        return true;
    }

    public PlanetaryPlacementEvaluation ValidatePlanetaryPlacement(string bodyId, PlanetaryEntityKind kind,
        GeodeticPosition location, double headingRadians, double? depthMetres = null, string? excludeEntityId = null)
    {
        var world = Geography.Resolve(bodyId);
        var spatialIndex = GetPlanetarySpatialIndex(bodyId, ElapsedTicks);
        return PlanetaryPlacementValidator.Evaluate(world, kind, location, headingRadians, depthMetres, spatialIndex, excludeEntityId);
    }

    /// <summary>
    /// Returns a lazily materialized, incrementally maintained hierarchical spatial index for <paramref name="bodyId"/>
    /// synchronized to <paramref name="atTicks"/>. Returns <see langword="null"/> when the body has no placed fixtures.
    /// </summary>
    public PlanetarySpatialTree? GetPlanetarySpatialIndex(string bodyId, long atTicks)
    {
        if (!celestialPositions.Bodies.ContainsKey(bodyId) && bodyId != PlanetaryGeography.ShowcaseId)
            throw new KeyNotFoundException("Unknown celestial body.");
        if (!planetaryFixtures.TryGetValue(bodyId, out var items) || items.Count == 0)
            return null;

        if (!planetarySpatialIndexes.TryGetValue(bodyId, out var state))
        {
            var shape = items.Values.First().Shape;
            var tree = new PlanetarySpatialTree(shape, initialCapacity: items.Count);
            var moving = new HashSet<string>(StringComparer.Ordinal);
            foreach (var fixture in items.Values)
            {
                var sample = fixture.Sample(atTicks);
                if (sample.SpatialRegion is not null)
                    tree.Upsert(new(sample.Id, sample.Kind, sample.SpatialRegion));
                if (fixture.HasLeg)
                    moving.Add(fixture.Definition.Id);
            }
            state = new(tree, moving, atTicks);
            planetarySpatialIndexes[bodyId] = state;
            return tree;
        }

        if (state.SyncedTicks != atTicks)
        {
            // Only moving fixtures change position across ticks; stationary fixtures remain untouched in the tree.
            foreach (var movingId in state.MovingIds)
            {
                if (items.TryGetValue(movingId, out var fixture))
                {
                    var sample = fixture.Sample(atTicks);
                    if (sample.SpatialRegion is not null)
                        state.Tree.Upsert(new(sample.Id, sample.Kind, sample.SpatialRegion));
                }
            }
            state.SyncedTicks = atTicks;
        }

        return state.Tree;
    }

    public void OrderPlanetaryMovement(string bodyId, string entityId, double latitudeRadians, double longitudeRadians,
        double referenceSpeedKmPerSecond, ImmutableArray<double> terrainProfileKm = default)
    {
        var current = RequirePlanetaryFixture(bodyId, entityId);
        if (!PlanetaryEntityArchetypes.Get(current.Definition.Kind).CanMove)
            throw new ArgumentException("This fixture cannot move.");
        var sample = current.Sample(ElapsedTicks);
        if (sample.Kind == PlanetaryEntityKind.GroundVehicle && sample.TerrainRelative && terrainProfileKm.IsDefault)
            throw new ArgumentException("A terrain-relative ground vehicle requires a prepared terrain profile.");
        var destination = PlanetaryCoordinates.Normalize(new(latitudeRadians, longitudeRadians,
            terrainProfileKm.IsDefaultOrEmpty ? sample.Location.HeightKm : terrainProfileKm[^1]));
        var next = current.Definition with
        {
            Anchor = sample.Location,
            HeadingRadians = sample.HeadingRadians,
            AnchorAtTicks = ElapsedTicks,
            Order = new(destination, referenceSpeedKmPerSecond, terrainProfileKm)
        };
        var fixture = new PlanetaryFixture(next, current.Shape);
        var stored = fixture.HasLeg ? fixture : new(next with { Order = null }, current.Shape);
        planetaryFixtures[bodyId][entityId] = stored;
        OnPlanetaryFixtureUpserted(bodyId, stored);
    }

    public PlanetaryEntitySample[] PlanetaryEntitiesAt(string bodyId, long atTicks)
    {
        if (!celestialPositions.Bodies.ContainsKey(bodyId) && bodyId != PlanetaryGeography.ShowcaseId)
            throw new KeyNotFoundException("Unknown celestial body.");
        return planetaryFixtures.TryGetValue(bodyId, out var items)
            ? [.. items.Values.Select(fixture => fixture.Sample(atTicks))]
            : [];
    }

    public PlanetaryEntityKinematics PlanetaryEntityStateAt(string bodyId, string entityId, long atTicks)
    {
        var sample = RequirePlanetaryFixture(bodyId, entityId).Sample(atTicks);
        return new(sample, celestialPositions.ToInertial(bodyId, atTicks, sample.BodyFixedState));
    }

    private (BodyReferenceShape Shape, string Datum) RequirePlanetaryPlacement(string bodyId, PlanetaryEntityKind kind)
    {
        if (!celestialPositions.Bodies.TryGetValue(bodyId, out var body)) throw new KeyNotFoundException("Unknown celestial body.");
        var capability = kind switch
        {
            PlanetaryEntityKind.AtmosphericVehicle => BodyPlacementCapabilities.Atmospheric,
            _ => BodyPlacementCapabilities.Ground,
        };
        if (body.Physical is not { } physical || (physical.Placement & capability) == 0
            || physical.Shape?.Observation?.Value is not { DatumId: { } datum } shape)
            throw new ArgumentException("This body does not support that fixture.");
        return (shape, datum);
    }

    private PlanetaryFixture RequirePlanetaryFixture(string bodyId, string entityId) =>
        planetaryFixtures.TryGetValue(bodyId, out var items) && items.TryGetValue(entityId, out var fixture)
            ? fixture
            : throw new KeyNotFoundException("This fixture is not on the selected body.");

    private void AddPlanetaryFixture(PlanetaryFixture fixture)
    {
        var definition = fixture.Definition;
        if (!planetaryFixtures.TryGetValue(definition.BodyId, out var items))
            planetaryFixtures.Add(definition.BodyId, items = new(StringComparer.Ordinal));
        items.Add(definition.Id, fixture);
        OnPlanetaryFixtureUpserted(definition.BodyId, fixture);
    }

    private void OnPlanetaryFixtureUpserted(string bodyId, PlanetaryFixture fixture)
    {
        if (!planetarySpatialIndexes.TryGetValue(bodyId, out var state))
            return;

        if (fixture.HasLeg)
            state.MovingIds.Add(fixture.Definition.Id);
        else
            state.MovingIds.Remove(fixture.Definition.Id);

        if (state.SyncedTicks >= fixture.Definition.AnchorAtTicks)
        {
            var sample = fixture.Sample(state.SyncedTicks);
            if (sample.SpatialRegion is not null)
                state.Tree.Upsert(new(sample.Id, sample.Kind, sample.SpatialRegion));
        }
        else
        {
            // Force lazy resync at next query time if the cached tick precedes the new anchor.
            planetarySpatialIndexes.Remove(bodyId);
        }
    }

    private void OnPlanetaryFixtureRemoved(string bodyId, string entityId, bool bodyEmpty)
    {
        if (!planetarySpatialIndexes.TryGetValue(bodyId, out var state))
            return;
        if (bodyEmpty)
        {
            planetarySpatialIndexes.Remove(bodyId);
            return;
        }
        state.MovingIds.Remove(entityId);
        state.Tree.Remove(entityId);
    }

    private sealed class BodySpatialIndexState(PlanetarySpatialTree tree, HashSet<string> movingIds, long syncedTicks)
    {
        public PlanetarySpatialTree Tree { get; } = tree;
        public HashSet<string> MovingIds { get; } = movingIds;
        public long SyncedTicks { get; set; } = syncedTicks;
    }

    private ImmutableArray<PlanetaryEntityDefinition> ExportPlanetaryEntities() =>
        planetaryFixtures.Count == 0
            ? default
            : [.. planetaryFixtures.Values.SelectMany(items => items.Values).Select(fixture => fixture.Definition)
                .OrderBy(definition => definition.Id, StringComparer.Ordinal)];

    private void RestorePlanetaryEntities(ImmutableArray<PlanetaryEntityDefinition> definitions)
    {
        if (definitions.IsDefaultOrEmpty) return;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var definition in definitions)
            {
                if (definition is null || string.IsNullOrWhiteSpace(definition.Id) || !ids.Add(definition.Id)
                    || celestialPositions.Bodies.ContainsKey(definition.Id) || movement.ContainsSpacecraft(definition.Id)
                    || string.IsNullOrWhiteSpace(definition.BodyId) || definition.AnchorAtTicks < 0
                    || definition.AnchorAtTicks > ElapsedTicks)
                    throw new ArgumentException("Invalid fixture identity or placement epoch.");
                var (shape, datum) = RequirePlanetaryPlacement(definition.BodyId, definition.Kind);
                if (definition.DatumId != datum || ValidateLocation(definition.Kind, definition.Anchor, definition.TerrainRelative) != definition.Anchor
                    || NormalizeHeading(definition.HeadingRadians) != definition.HeadingRadians)
                    throw new ArgumentException("Invalid fixture coordinates, datum, or heading.");
                var fixture = new PlanetaryFixture(definition, shape);
                if (definition.Order is not null && !fixture.HasLeg)
                    throw new ArgumentException("A stored movement order requires a destination away from the anchor.");
                AddPlanetaryFixture(fixture);
            }
        }
        catch (Exception error) when (error is ArgumentException or ArithmeticException or KeyNotFoundException)
        {
            throw new InvalidDataException("Invalid planetary fixture state.", error);
        }
    }

    private static GeodeticPosition ValidateLocation(PlanetaryEntityKind kind, GeodeticPosition position, bool terrainRelative)
    {
        var normalized = PlanetaryCoordinates.Normalize(position);
        if (!terrainRelative && (kind == PlanetaryEntityKind.AtmosphericVehicle ? normalized.HeightKm <= 0 : normalized.HeightKm != 0))
            throw new ArgumentException("Ground fixtures require zero height and atmospheric vehicles require positive ellipsoid height.");
        return normalized;
    }

    private static double NormalizeHeading(double heading)
    {
        if (!double.IsFinite(heading)) throw new ArgumentException("Heading must be finite.");
        var normalized = heading % Math.Tau;
        if (normalized < 0) normalized += Math.Tau;
        return normalized == Math.Tau ? 0 : normalized;
    }

    private sealed class PlanetaryFixture
    {
        private readonly Vector3d startNormal;
        private readonly Vector3d startTangent;
        private readonly double angle;
        private readonly double radiansPerSecond;
        private readonly long arrivalTicks;
        private readonly Position3 anchorPosition;
        private readonly PlanetarySpatialRegion anchorRegion;
        public PlanetaryEntityDefinition Definition { get; }
        public BodyReferenceShape Shape { get; }
        public bool HasLeg => angle > 0;

        public PlanetaryFixture(PlanetaryEntityDefinition definition, BodyReferenceShape shape)
        {
            Definition = definition;
            Shape = shape;
            var dimensions = definition.Dimensions;
            if (dimensions is null || !Positive(dimensions.LengthMetres) || !Positive(dimensions.WidthMetres)
                || !Positive(dimensions.HeightMetres))
                throw new ArgumentException("Fixture dimensions must be finite and positive.");
            anchorPosition = PlanetaryCoordinates.ToBodyFixed(shape, definition.Anchor);
            new CelestialState(anchorPosition, default).RequireFinite();
            anchorRegion = PlanetarySpatialIndex.RegionForEntity(shape, definition.Kind, definition.Anchor,
                definition.HeadingRadians, definition.Dimensions, definition.DepthMetres);
            if (definition.Order is not { } order) return;
            if (definition.Kind == PlanetaryEntityKind.Installation || !Positive(order.ReferenceSpeedKmPerSecond)
                || !double.IsFinite(order.ReferenceSpeedKmPerSecond * 2)
                || !IsValidVerticalOrder(order, definition)
                || PlanetaryCoordinates.Normalize(order.Destination) != order.Destination)
                throw new ArgumentException("Invalid fixture movement order.");
            startNormal = Normal(definition.Anchor);
            var destinationNormal = Normal(order.Destination);
            var cross = Vector3d.Cross(startNormal, destinationNormal);
            var separation = Math.Atan2(cross.Length, Vector3d.Dot(startNormal, destinationNormal));
            if (separation <= 1e-12) return;
            if (Math.PI - separation < 1e-8)
                throw new ArgumentException("Choose an intermediate destination for a nearly antipodal movement.");
            angle = separation;
            startTangent = Vector3d.Cross(cross / cross.Length, startNormal);
            // The path follows the ellipsoid. Its clock uses arc length on the volume-equivalent reference sphere.
            var referenceRadius = shape.EquatorialRadiusKm * Math.Cbrt(shape.PolarRadiusKm / shape.EquatorialRadiusKm)
                + definition.Anchor.HeightKm;
            radiansPerSecond = order.ReferenceSpeedKmPerSecond / referenceRadius;
            if (!Positive(radiansPerSecond)) throw new ArgumentException("Movement requires a finite positive angular speed.");
            var duration = Math.Ceiling(angle / radiansPerSecond * TimeSpan.TicksPerSecond);
            arrivalTicks = checked(definition.AnchorAtTicks + Math.Max(1, checked((long)duration)));
            StateOnLeg(angle, order.Destination, moving: false).State.RequireFinite();
            StateOnLeg(0, definition.Anchor, moving: true).State.RequireFinite();
        }

        public PlanetaryEntitySample Sample(long atTicks)
        {
            if (atTicks < Definition.AnchorAtTicks)
                throw new InvalidOperationException("This fixture has no retained placement or order at that time.");
            if (!HasLeg)
                return new(Definition.Id, Definition.BodyId, Definition.Kind, Definition.Dimensions, Definition.Anchor,
                    Definition.HeadingRadians, new(anchorPosition, default), null, null, Definition.TerrainRelative,
                    Definition.DepthMetres, anchorRegion);

            var moving = atTicks < arrivalTicks;
            var travelled = moving ? Math.Min(angle, (atTicks - Definition.AnchorAtTicks) / (double)TimeSpan.TicksPerSecond
                * radiansPerSecond) : angle;
            var location = !moving ? Definition.Order!.Destination : travelled == 0 ? Definition.Anchor : LocationOnLeg(travelled);
            var (state, heading) = StateOnLeg(travelled, location, moving);
            var region = PlanetarySpatialIndex.RegionForEntity(Shape, Definition.Kind, location, heading, Definition.Dimensions, Definition.DepthMetres);
            return new(Definition.Id, Definition.BodyId, Definition.Kind, Definition.Dimensions, location,
                heading, state, moving ? Definition.Order : null, moving ? arrivalTicks : null, Definition.TerrainRelative,
                Definition.DepthMetres, region);
        }

        public double ArcKm => angle * Math.Sqrt(Shape.EquatorialRadiusKm * Shape.PolarRadiusKm);
        public GeodeticPosition LocationAtFraction(double fraction) => LocationOnLeg(angle * fraction);

        private GeodeticPosition LocationOnLeg(double travelled)
        {
            var (sin, cos) = Math.SinCos(travelled);
            var normal = startNormal * cos + startTangent * sin;
            var height = HeightAt(travelled).HeightKm;
            var horizontal = double.Hypot(normal.X, normal.Y);
            // Values near the singularity represent the pole to working precision.
            if (horizontal < 1e-15)
                return new(Math.CopySign(Math.PI / 2, normal.Z), 0, height);
            return PlanetaryCoordinates.Normalize(new(Math.Atan2(normal.Z, horizontal),
                Math.Atan2(normal.Y, normal.X), height));
        }

        private (CelestialState State, double Heading) StateOnLeg(double travelled, GeodeticPosition location, bool moving)
        {
            var (sin, cos) = Math.SinCos(travelled);
            var normal = Normal(location);
            var tangent = startTangent * cos - startNormal * sin;
            // Differentiate p(n) = a Dn / sqrt(n · Dn) + h n. D is scaled by the equatorial radius.
            var ratio = Shape.PolarRadiusKm / Shape.EquatorialRadiusKm;
            var polarSquared = ratio * ratio;
            var scaledNormal = new Vector3d(normal.X, normal.Y, polarSquared * normal.Z);
            var scaledTangent = new Vector3d(tangent.X, tangent.Y, polarSquared * tangent.Z);
            var divisor = Math.Sqrt(Vector3d.Dot(normal, scaledNormal));
            var derivative = (scaledTangent - scaledNormal * (Vector3d.Dot(normal, scaledTangent) / (divisor * divisor)))
                * (Shape.EquatorialRadiusKm / divisor) + tangent * location.HeightKm + normal * HeightAt(travelled).GradientKmPerRadian;
            var axes = PlanetaryCoordinates.LocalTangentFrame(location);
            var heading = NormalizeHeading(Math.Atan2(Vector3d.Dot(derivative, Vector3d.From(axes.East)),
                Vector3d.Dot(derivative, Vector3d.From(axes.North))));
            var state = new CelestialState(PlanetaryCoordinates.ToBodyFixed(Shape, location),
                moving ? (derivative * radiansPerSecond).Velocity : default);
            state.RequireFinite();
            return (state, heading);
        }

        private (double HeightKm, double GradientKmPerRadian) HeightAt(double travelled)
        {
            if (Definition.Order is not { HasTerrainProfile: true } order || angle <= 0) return (Definition.Anchor.HeightKm, 0);
            var profile = order.TerrainProfileKm;
            var last = profile.Length - 1;
            var index = Math.Clamp(travelled / angle * last, 0, last);
            var lower = Math.Min((int)index, last - 1);
            var gradient = profile[lower + 1] - profile[lower];
            return (profile[lower] + (index - lower) * gradient, gradient * last / angle);
        }

        private static bool IsValidVerticalOrder(PlanetaryMovementOrder order, PlanetaryEntityDefinition definition)
        {
            if (!order.HasTerrainProfile) return order.Destination.HeightKm == definition.Anchor.HeightKm
                && definition is not { Kind: PlanetaryEntityKind.GroundVehicle, TerrainRelative: true };
            var profile = order.TerrainProfileKm;
            return definition is { Kind: PlanetaryEntityKind.GroundVehicle, TerrainRelative: true }
                && profile.Length is >= 2 and <= MaximumTerrainSamples && profile.All(height => double.IsFinite(height)
                    && Math.Abs(height) <= 100)
                && profile[0] == definition.Anchor.HeightKm && profile[^1] == order.Destination.HeightKm;
        }

        private static Vector3d Normal(GeodeticPosition location)
        {
            if (Math.Abs(location.LatitudeRadians) == Math.PI / 2)
                return new(0, 0, Math.CopySign(1, location.LatitudeRadians));
            var (sinLatitude, cosLatitude) = Math.SinCos(location.LatitudeRadians);
            var (sinLongitude, cosLongitude) = Math.SinCos(location.LongitudeRadians);
            return new(cosLatitude * cosLongitude, cosLatitude * sinLongitude, sinLatitude);
        }

        private static bool Positive(double value) => double.IsFinite(value) && value > 0;
    }
}
