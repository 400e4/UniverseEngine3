using System.Text.Json;
using Universe.Generation;
using Universe.Simulation;

internal static partial class Verify
{
    private static void VerifyTerrainAuthority()
    {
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
        }
        Console.WriteLine("Verified ordered sphere and capsule CSG, material queries and persistence at three radii");
    }
}
