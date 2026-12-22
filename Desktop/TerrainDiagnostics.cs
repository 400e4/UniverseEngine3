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
        var hydro = terrain.Hydraulics;
        var cell = LiquidCellId.At(center);
        var component = hydro.Connectivity(cell);
        var samples = new List<SliceSample>(columns * rows);
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < columns; x++)
        {
            var point = center + side * ((x - columns / 2) * spacing) + up * ((rows / 2 - y) * spacing);
            var coordinate = CubeSphere.Project(point);
            var id = LiquidCellId.At(point);
            bool owned = hydro.TrySample(id, out var liquid);
            TileKey key = default;
            for (int level = deepest; level >= 0; level--)
                if (lookup.TryGetValue(Patch.AtDirection(point, level), out key)) break;
            double field = terrain.Sample(point);
            samples.Add(new(x, y, point.X, point.Y, point.Z, coordinate.Face, coordinate.A, coordinate.B,
                key.Patch.Level, key.Patch.X, key.Patch.Y, key.Volume, field, field <= 0,
                terrain.LiquidAt(point)?.Species ?? SurfaceLiquid.None, owned, liquid.Capacity, liquid.Volume,
                owned ? liquid.Head - planet.Radius : null, liquid.Flow.X, liquid.Flow.Y, liquid.Flow.Z));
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
            LiquidRevision = terrain.LiquidRevision,
            CenterCell = cell,
            ComponentCells = component.Cells,
            component.ReservoirConnected,
            Hydraulics = hydro.Inspect(),
            ReservoirExchanges = hydro.Save().Reservoirs,
            ReferenceReservoirs = EstimateInventory(planet),
            Edits = terrain.Edits,
            Patches = tiles.Where(tile => tile.Key.Volume || !tile.Key.EdgeStitches.IsEmpty).Select(tile => tile.Key),
            Samples = samples
        });
        Console.WriteLine($"Terrain slice written to {path}");
    }

    private static IEnumerable<object> EstimateInventory(Planet planet)
    {
        const int grid = 32;
        const double width = 2.0 / grid;
        var volumes = new Dictionary<LiquidReservoirId, double>();
        if (!planet.HasLiquidReservoirs) return [];
        for (int face = 0; face < 6; face++)
        for (int y = 0; y < grid; y++)
        for (int x = 0; x < grid; x++)
        {
            var cube = CubeSphere.Point(face, -1 + (x + .5) * width, -1 + (y + .5) * width);
            var up = cube.Unit;
            if (planet.ReservoirAt(up) is not { } reservoir) continue;
            double ground = planet.Surface(up).Length, level = reservoir.Liquid.Radius;
            if (level <= ground) continue;
            double solidAngle = width * width / (cube.LengthSquared * cube.Length);
            double volume = (level - ground) * (level * level + level * ground + ground * ground) * solidAngle / 3;
            volumes[reservoir.Id] = volumes.GetValueOrDefault(reservoir.Id) + volume;
        }
        return volumes.Select(pair => (object)new { Reservoir = pair.Key, EstimatedCubicMetres = pair.Value });
    }

    private readonly record struct SliceSample(int Column, int Row, double X, double Y, double Z,
        int CubeFace, double U, double V, int Lod, int PatchX, int PatchY, bool VolumeMesh,
        double Field, bool Solid, SurfaceLiquid Species, bool Owned, double OpenVolume, double LiquidVolume,
        double? HeadAboveDatum, double FlowX, double FlowY, double FlowZ);
}
