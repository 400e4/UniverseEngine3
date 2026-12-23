using System.Text.Json;
using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;

internal static class TerrainDiagnostics
{
    public static void Write(string path, TerrainState terrain, PlanetCamera camera, Double3 center)
    {
        const int columns = 65, rows = 81;
        const double spacing = .2;
        var planet = terrain.Planet;
        var up = center.Unit;
        var side = Double3.Cross(up, Math.Abs(up.Y) < .95 ? Double3.YAxis : Double3.XAxis).Unit;
        var tiles = PatchStream.Select(terrain, camera);
        var lookup = tiles.ToDictionary(tile => tile.Key.Patch, tile => tile.Key);
        int deepest = lookup.Keys.Max(patch => patch.Level);
        var samples = new List<SliceSample>(columns * rows);
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < columns; x++)
        {
            var point = center + side * ((x - columns / 2) * spacing) + up * ((rows / 2 - y) * spacing);
            var coordinate = CubeSphere.Project(point);
            TileKey key = default;
            for (int level = deepest; level >= 0; level--)
                if (lookup.TryGetValue(Patch.AtDirection(point, level), out key)) break;
            double field = terrain.Sample(point);
            samples.Add(new(x, y, point.X, point.Y, point.Z, coordinate.Face, coordinate.A, coordinate.B,
                key.Patch.Level, key.Patch.X, key.Patch.Y, key.Volume, field, field <= 0,
                terrain.LiquidAt(point)?.Species ?? SurfaceLiquid.None));
        }

        using var output = File.Create(path);
        JsonSerializer.Serialize(output, new
        {
            planet.Seed,
            planet.TerrainVersion,
            planet.Radius,
            planet.Gravity,
            SpacingMetres = spacing,
            SliceColumns = columns,
            SliceRows = rows,
            TerrainRevision = terrain.Revision,
            Edits = terrain.Edits,
            Patches = tiles.Where(tile => tile.Key.Volume || !tile.Key.EdgeStitches.IsEmpty).Select(tile => tile.Key),
            Samples = samples
        });
        Console.WriteLine($"Terrain slice written to {path}");
    }

    private readonly record struct SliceSample(int Column, int Row, double X, double Y, double Z,
        int CubeFace, double U, double V, int Lod, int PatchX, int PatchY, bool VolumeMesh,
        double Field, bool Solid, SurfaceLiquid Species);
}
