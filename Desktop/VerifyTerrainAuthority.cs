using System.Text.Json;
using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;

internal static partial class Verify
{
    private static void VerifyTerrainAuthority()
    {
        var rocks = Planet.Create(new(7, 0), 12345, 180, classOverride: PlanetClass.Airless);
        var legacyRocks = Planet.Create(new(7, 0), 12345, 180, classOverride: PlanetClass.Airless,
            terrainVersion: Planet.PreLandscapeTerrainVersion);
        var direction = Enumerable.Range(0, 8192).Select(i =>
        {
            double y = 2 * (i + .5) / 8192 - 1;
            double r = Math.Sqrt(1 - y * y), a = i * 2.399963229728653;
            return new Double3(r * Math.Cos(a), y, r * Math.Sin(a));
        }).MaxBy(up => rocks.Height(up) - legacyRocks.Height(up));
        double rise = rocks.Height(direction) - legacyRocks.Height(direction);
        Require(rise > .5, "versioned rock outcrops rise above legacy terrain");
        var rockState = new TerrainState(rocks);
        var rockPoint = direction * (rocks.Radius + legacyRocks.Height(direction) + rise * .5);
        Require(rockState.Sample(rockPoint) < 0 && legacyRocks.Density(rockPoint) > 0,
            "outcrop participates in authoritative collision density");
        var rockPatch = Patch.AtDirection(direction, 5);
        var rockMesh = PlanetMesh.Build(rocks, new(rockPatch, false, 0, Props: true), []);
        Require(rockMesh.Vertices.All(vertex => vertex.Surface.W != 2), "new terrain emits no separate stone props");
        rockState.Edit(TerrainOperation.Excavate, rockPoint, 1.8);
        Require(rockState.Sample(rockPoint) > 0 &&
            TerrainField.Sample(rocks, rockPoint, rockState.Snapshot(rockPoint, 3)) > 0,
            "excavation removes outcrop from collision and worker snapshots");
        var restoredRock = new TerrainState(rocks);
        restoredRock.Restore(JsonSerializer.Deserialize<SerializableExcavation[]>(JsonSerializer.Serialize(rockState.Edits))!);
        Require(restoredRock.Sample(rockPoint) == rockState.Sample(rockPoint), "outcrop edits restore");
        foreach (double radius in new[] { 180, 6_371_000, 1_000_000_000 })
        {
            var planet = new Planet(new(1,0), 93, radius,
                PlanetProfile.For(PlanetClass.Airless) with { Caves = false });
            var terrain = new TerrainState(planet);
            var seam = new Double3(1, .1, 1).Unit;
            var start = planet.Surface(seam) - seam * 14;
            var axis = new Double3(1, 0, -1).Unit;
            var end = start + axis * 36;
            var middle = (start + end) * .5;
            Require(terrain.Inspect(middle).Solid, "tunnel location begins solid");
            terrain.Edit(TerrainOperation.Excavate, start, 2.5, end);
            var captured = terrain.Snapshot(middle, .5);
            Require(terrain.Sample(start) > 0 && terrain.Sample(end) > 0 && terrain.Sample(middle) > 0,
                "swept tunnel crosses index cells and the cube-face boundary");
            Require(terrain.Sample(middle + seam * 3) <= 0, "tunnel roof retained");
            terrain.Edit(TerrainOperation.Deposit, middle, 1.5);
            Require(terrain.Inspect(middle) is { Solid: true, DepositRevision: 2 } && terrain.Sample(middle + axis * 3) > 0,
                "later deposition plugs the tunnel locally and reports the deposited material");
            Require(TerrainField.Sample(planet, middle, captured) > 0, "immutable worker snapshot");
            terrain.Edit(TerrainOperation.Excavate, middle + seam * .5, .7);
            Require(!terrain.Inspect(middle + seam * .5).Solid, "excavation cuts into deposited material");

            var saved = JsonSerializer.SerializeToUtf8Bytes(terrain.Edits);
            var restored = new TerrainState(planet);
            restored.Restore(JsonSerializer.Deserialize<SerializableExcavation[]>(saved)!);
            var snapshot = terrain.Snapshot(middle, 32);
            for (int i = -24; i <= 24; i++)
            for (int j = -4; j <= 4; j++)
            {
                var point = middle + axis * i + seam * j;
                double live = terrain.Sample(point);
                Require(restored.Sample(point) == live && TerrainField.Sample(planet, point, snapshot) == live,
                    "serialized and worker field match the indexed field");
            }

            var legacy = JsonSerializer.Deserialize<SerializableExcavation>(
                FormattableString.Invariant($"{{\"X\":{start.X},\"Y\":{start.Y},\"Z\":{start.Z},\"Radius\":2,\"Revision\":1}}"));
            var migrated = new TerrainState(planet);
            migrated.Restore([legacy]);
            Require(migrated.Sample(start) == 2 && migrated.Revision == 1, "legacy spherical edit migration");

            var level = new TerrainState(planet);
            var surface = planet.Surface(seam);
            var plane = surface + seam;
            var below = surface + seam * .5;
            var above = surface + seam * 1.5;
            Require(level.Sample(below) > 0, "level fill starts in air");
            level.Level(surface, 4, plane, seam);
            Require(level.Sample(below) < 0 && level.Sample(above) > 0, "level brush fills to its plane");
            level.Level(surface, 4, surface - seam, seam);
            Require(level.Sample(surface) > 0 && level.Sample(surface - seam * 1.5) < 0,
                "later level brush cuts to a new plane");
            var levelRestored = new TerrainState(planet);
            levelRestored.Restore(JsonSerializer.Deserialize<SerializableExcavation[]>(JsonSerializer.Serialize(level.Edits))!);
            var levelSnapshot = level.Snapshot(surface, 5);
            foreach (var point in new[] { below, above, surface, surface - seam * 1.5 })
                Require(level.Sample(point) == levelRestored.Sample(point) &&
                    level.Sample(point) == TerrainField.Sample(planet, point, levelSnapshot),
                    "level persistence and worker snapshot agree");
        }
        Console.WriteLine("Verified ordered sphere and capsule CSG, material queries and persistence at three radii");
    }
}
