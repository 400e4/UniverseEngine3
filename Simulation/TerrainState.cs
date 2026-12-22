using Universe.Generation;

namespace Universe.Simulation;

public readonly record struct Excavation(Double3 Center, double Radius, int Revision,
    PlanetLiquid? Flood = null, int FloodRevision = 0)
{
    private const double InterpolationMargin = 3;
    public double InfluenceRadius => Radius + InterpolationMargin;

    public double Apply(Double3 p, double density)
    {
        var distanceSquared = (p-Center).LengthSquared;
        if (distanceSquared >= InfluenceRadius*InfluenceRadius) return density;
        return Math.Max(density, Radius-Math.Sqrt(distanceSquared));
    }
}

public sealed class TerrainState(Planet planet)
{
    public const double EditableDepth = 31;
    private const int CellSize = 16;
    private readonly Dictionary<(int X, int Y, int Z), List<Excavation>> _cells = [];
    private readonly HashSet<int> _knownEdits = [];
    private readonly Dictionary<int, (PlanetLiquid Liquid, int Revision)> _flooded = [];
    public Planet Planet { get; } = planet;
    public int Revision { get; private set; }
    public SerializableExcavation[] Edits =>
        _cells.Values
            .SelectMany(edits => edits)
            .Distinct()
            .OrderBy(edit => edit.Revision)
            .Select(edit => new SerializableExcavation(edit.Center.X, edit.Center.Y, edit.Center.Z, edit.Radius, edit.Revision))
            .ToArray();

    public void Restore(IEnumerable<SerializableExcavation> edits)
    {
        foreach (var serialized in edits.OrderBy(edit => edit.Revision))
        {
            var edit = new Excavation(
                new Double3(serialized.X, serialized.Y, serialized.Z),
                serialized.Radius,
                serialized.Revision);
            if (!_knownEdits.Add(edit.Revision)) continue;
            Revision = Math.Max(Revision, serialized.Revision);
            Add(edit);
        }
    }

    public double Sample(Double3 p)
    {
        double density = Planet.Density(p);
        if (_cells.TryGetValue(Cell(p), out var edits))
            foreach (var edit in edits) density = edit.Apply(p, density);
        return density;
    }

    public PlanetLiquid? LiquidAt(Double3 point)
    {
        var up = point.Unit;
        var liquid = Planet.LiquidAt(up);
        double radius = point.Length;
        if (liquid is { Radius: var level } && radius < level &&
            radius < Planet.Radius + Planet.Height(up))
            liquid = null;

        if (!_cells.TryGetValue(Cell(point), out var edits)) return liquid;
        foreach (var edit in edits)
        {
            if (!_flooded.TryGetValue(edit.Revision, out var flood) ||
                radius >= flood.Liquid.Radius || (point - edit.Center).LengthSquared >= edit.Radius * edit.Radius)
                continue;
            if (liquid is null || flood.Liquid.Radius > liquid.Value.Radius) liquid = flood.Liquid;
        }
        return liquid;
    }

    public static double ExcavatedSurface(Double3 up, double ground, ReadOnlySpan<Excavation> edits)
    {
        double open = ground;
        bool extended;
        do
        {
            extended = false;
            foreach (var edit in edits)
            {
                double center = Double3.Dot(up, edit.Center);
                double lateral = (edit.Center - up * center).LengthSquared;
                double section = edit.Radius * edit.Radius - lateral;
                if (section <= 0) continue;
                double half = Math.Sqrt(section);
                if (center + half < open || center - half >= open) continue;
                open = center - half;
                extended = true;
            }
        } while (extended);
        return open;
    }

    public bool Mine(Double3 origin, Double3 direction, double reach = 8)
    {
        if (!Planet.Profile.Solid || !Raycast(origin, direction, reach, out var hit)) return false;
        const double radius = 1.8;
        var center = hit + direction.Unit * .65;
        if (Planet.Radius + Planet.Height(center.Unit) - center.Length > EditableDepth - radius)
            return false;

        var edit = new Excavation(center, radius, ++Revision);
        _knownEdits.Add(edit.Revision);
        Add(edit);
        return true;
    }

    private void Add(Excavation edit)
    {
        foreach (var cell in Cells(edit.Center, edit.InfluenceRadius))
        {
            if (!_cells.TryGetValue(cell, out var list)) _cells[cell] = list = [];
            list.Add(edit);
        }

        PlanetLiquid? source = FindSource(edit);
        foreach (var neighbor in Neighbors(edit))
        {
            if (!_flooded.TryGetValue(neighbor.Revision, out var flood) || !Connected(edit, neighbor, flood.Liquid.Radius))
                continue;
            if (source is null || flood.Liquid.Radius > source.Value.Radius) source = flood.Liquid;
        }
        if (source is not { } liquid) return;

        var pending = new Queue<Excavation>();
        Wet(edit);
        while (pending.TryDequeue(out var current))
        {
            foreach (var neighbor in Neighbors(current))
                if (Connected(current, neighbor, liquid.Radius)) Wet(neighbor);
        }

        void Wet(Excavation hole)
        {
            if (_flooded.TryGetValue(hole.Revision, out var prior) && prior.Liquid.Radius >= liquid.Radius) return;
            _flooded[hole.Revision] = (liquid, Revision);
            pending.Enqueue(hole);
        }
    }

    private PlanetLiquid? FindSource(Excavation edit)
    {
        if (Planet.LiquidRadius is null && Planet.Geology is null) return null;
        var radial = edit.Center.Unit;
        var east = Double3.Cross(radial, Math.Abs(radial.Y) < .9 ? Double3.YAxis : Double3.XAxis).Unit;
        var north = Double3.Cross(radial, east);
        PlanetLiquid? result = SourceAt(radial);
        for (int ring = 1; ring <= 2; ring++)
        for (int i = 0; i < 12; i++)
        {
            double angle = i * Math.Tau / 12;
            var side = east * Math.Cos(angle) + north * Math.Sin(angle);
            var source = SourceAt((edit.Center + side * (edit.Radius * ring * .48)).Unit);
            if (source is { } water && (result is null || water.Radius > result.Value.Radius)) result = water;
        }
        return result;

        PlanetLiquid? SourceAt(Double3 up)
        {
            if (Planet.LiquidAt(up) is not { } water) return null;
            double ground = Planet.Radius + Planet.Height(up);
            if (water.Radius <= ground) return null;
            double along = Double3.Dot(edit.Center, up);
            double depth = edit.Radius * edit.Radius - (edit.Center - up * along).LengthSquared;
            if (depth <= 0) return null;
            double half = Math.Sqrt(depth);
            return along + half >= ground && along - half < water.Radius ? water : null;
        }
    }

    private IEnumerable<Excavation> Neighbors(Excavation excavation)
    {
        var seen = new HashSet<int>();
        foreach (var cell in Cells(excavation.Center, excavation.Radius))
        {
            if (!_cells.TryGetValue(cell, out var edits)) continue;
            foreach (var edit in edits)
                if (edit.Revision != excavation.Revision && seen.Add(edit.Revision)) yield return edit;
        }
    }

    private static bool Connected(Excavation a, Excavation b, double level)
    {
        var axis = b.Center - a.Center;
        double distance = axis.Length;
        if (distance >= a.Radius + b.Radius) return false;
        if (distance <= Math.Abs(a.Radius - b.Radius))
        {
            var inner = a.Radius < b.Radius ? a : b;
            return inner.Center.Length - inner.Radius < level;
        }
        var along = axis / distance;
        double split = (distance * distance + a.Radius * a.Radius - b.Radius * b.Radius) / (2 * distance);
        var middle = a.Center + along * split;
        var radial = middle.Unit;
        var down = radial - along * Double3.Dot(radial, along);
        double width = Math.Sqrt(Math.Max(0, a.Radius * a.Radius - split * split));
        return (down.LengthSquared > 1e-20 ? (middle - down.Unit * width).Length : middle.Length) < level;
    }

    public bool Raycast(Double3 origin, Double3 direction, double reach, out Double3 hit)
    {
        direction = direction.Unit;
        double previous = 0;
        for (double d = 0; d <= reach; d += .2)
        {
            if (Sample(origin + direction * d) <= 0)
            {
                double low = previous, high = d;
                for (int i = 0; i < 8; i++)
                {
                    double mid = (low + high) * .5;
                    if (Sample(origin + direction * mid) > 0) low = mid;
                    else high = mid;
                }
                hit = origin + direction * high;
                return true;
            }
            previous = d;
        }
        hit = default;
        return false;
    }

    public Excavation[] Snapshot(Double3 center, double extent)
    {
        var edits = new HashSet<Excavation>();
        foreach (var cell in Cells(center, extent))
            if (_cells.TryGetValue(cell, out var list))
                foreach (var edit in list)
                    if ((edit.Center-center).LengthSquared <= Math.Pow(extent + edit.InfluenceRadius, 2))
                        edits.Add(edit);
        return edits.OrderBy(edit => edit.Revision).Select(edit =>
            _flooded.TryGetValue(edit.Revision, out var flood)
                ? edit with { Flood = flood.Liquid, FloodRevision = flood.Revision }
                : edit).ToArray();
    }

    private static (int X, int Y, int Z) Cell(Double3 p) =>
        ((int)Math.Floor(p.X/CellSize), (int)Math.Floor(p.Y/CellSize), (int)Math.Floor(p.Z/CellSize));

    private static IEnumerable<(int, int, int)> Cells(Double3 p, double extent)
    {
        var bounds = new Double3(extent, extent, extent);
        var a = Cell(p-bounds);
        var b = Cell(p+bounds);
        for (int z = a.Z; z <= b.Z; z++)
        for (int y = a.Y; y <= b.Y; y++)
        for (int x = a.X; x <= b.X; x++)
            yield return (x,y,z);
    }
}
