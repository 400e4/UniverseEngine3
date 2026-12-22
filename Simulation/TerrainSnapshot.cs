using Universe.Generation;

namespace Universe.Simulation;

/// <summary>Terrain and liquid inputs captured together on the simulation thread.</summary>
public sealed class TerrainSnapshot
{
    private readonly TerrainEdit[] _edits;
    public Planet Planet { get; }
    public HydraulicSnapshot Liquids { get; }

    internal TerrainSnapshot(Planet planet, TerrainEdit[] edits, HydraulicSnapshot liquids)
    {
        Planet = planet;
        _edits = edits;
        Liquids = liquids;
    }

    public static TerrainSnapshot Unmodified(Planet planet) => new(planet, [], HydraulicSnapshot.Empty);

    public PlanetLiquid? LiquidAt(Double3 point)
    {
        double radius = point.Length;
        if (Liquids.TrySample(LiquidCellId.At(point), out var cell))
        {
            var sample = Liquids.SurfaceSample(Planet, cell.Id, point);
            return sample.Field > 0 && sample.Species != SurfaceLiquid.None &&
                TerrainField.Sample(Planet, point, _edits) > 0
                ? new(sample.Species, radius + sample.Field, LiquidLandform.Local) : null;
        }
        return TerrainField.Sample(Planet, point, _edits) > 0
            ? TerrainField.ProceduralReservoir(Planet, point)?.Liquid : null;
    }
}

/// <summary>Read-only surface reconstruction inputs. Heights are quantized in metres relative to the datum.</summary>
public sealed class HydraulicSnapshot
{
    private readonly Dictionary<LiquidCellId, LiquidCellSample> _cells;
    public ReadOnlyMemory<LiquidCellSample> Cells { get; }
    public bool IsEmpty => _cells.Count == 0;
    internal static HydraulicSnapshot Empty { get; } = new([]);

    internal HydraulicSnapshot(LiquidCellSample[] cells)
    {
        Cells = cells;
        _cells = cells.ToDictionary(cell => cell.Id);
    }

    public bool TrySample(LiquidCellId id, out LiquidCellSample sample) => _cells.TryGetValue(id, out sample);

    public (double Field, SurfaceLiquid Species) SurfaceCorner(Planet planet, LiquidCellId vertex)
    {
        double sum = 0;
        int count = 0;
        var point = vertex.Origin;
        double radius = point.Length;
        SurfaceLiquid species = SurfaceLiquid.None;
        double highest = 0;
        for (int z = -1; z <= 0; z++)
        for (int y = -1; y <= 0; y++)
        for (int x = -1; x <= 0; x++)
        {
            var id = new LiquidCellId(vertex.X + x, vertex.Y + y, vertex.Z + z);
            double field;
            SurfaceLiquid liquid;
            if (_cells.TryGetValue(id, out var cell))
            {
                if (cell.Capacity == 0) continue;
                field = cell.Volume > 0 ? cell.Surface - radius : -.34;
                liquid = cell.Species;
            }
            else
            {
                var center = id.Center;
                double ground = planet.Surface(center.Unit).Length;
                if (center.Length < ground) continue;
                var reservoir = planet.ReservoirAt(center.Unit);
                field = reservoir is { Liquid.Radius: var level } && level > ground ? level - radius : -.34;
                liquid = reservoir?.Liquid.Species ?? SurfaceLiquid.None;
            }
            sum += Math.Clamp(field, -.65, .65);
            count++;
            if (field > highest)
            {
                highest = field;
                species = liquid;
            }
        }
        return count > 0 ? (sum / count, species) : (-.34, SurfaceLiquid.None);
    }

    internal (double Field, SurfaceLiquid Species) SurfaceSample(Planet planet, LiquidCellId id, Double3 point)
    {
        var offset = point - id.Origin;
        Span<double> fractions = [offset.X, offset.Y, offset.Z];
        Span<int> axes = [0, 1, 2];
        fractions.Sort(axes);
        int x = 0, y = 0, z = 0;
        var first = SurfaceCorner(planet, id);
        Advance(axes[2]);
        var second = SurfaceCorner(planet, new(id.X + x, id.Y + y, id.Z + z));
        Advance(axes[1]);
        var third = SurfaceCorner(planet, new(id.X + x, id.Y + y, id.Z + z));
        var last = SurfaceCorner(planet, new(id.X + 1, id.Y + 1, id.Z + 1));
        double field = first.Field * (1 - fractions[2]) + second.Field * (fractions[2] - fractions[1]) +
            third.Field * (fractions[1] - fractions[0]) + last.Field * fractions[0];
        var species = first.Field >= second.Field ? first : second;
        if (third.Field > species.Field) species = third;
        if (last.Field > species.Field) species = last;
        return (field, species.Species);

        void Advance(int axis)
        {
            if (axis == 0) x = 1;
            else if (axis == 1) y = 1;
            else z = 1;
        }
    }
}
