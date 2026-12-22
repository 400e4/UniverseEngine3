using Universe.Generation;

namespace Universe.Simulation;

public sealed class TerrainState(Planet planet)
{
    public const double EditableDepth = 31;
    private readonly TerrainEditIndex _edits = new();
    private readonly Dictionary<int, (PlanetLiquid Liquid, int Revision)> _flooded = [];
    private HydraulicState? _hydraulics;
    public HydraulicState Hydraulics => _hydraulics ??= new(this);
    public Planet Planet { get; } = planet;
    public int Revision { get; private set; }
    public SerializableExcavation[] Edits => _edits.Edits.Select(edit => edit.Serialize()).ToArray();

    public void Restore(IEnumerable<SerializableExcavation> edits)
    {
        foreach (var serialized in edits.OrderBy(edit => edit.Revision))
        {
            if (serialized.Revision <= Revision || _edits.Contains(serialized.Revision)) continue;
            var point = new Double3(serialized.X, serialized.Y, serialized.Z);
            Double3? end = serialized is { EndX: double x, EndY: double y, EndZ: double z } ? new(x, y, z) : null;
            if (!ValidEdit(point, end, serialized.Radius, serialized.Operation)) continue;
            Revision = serialized.Revision;
            Add(new(point, serialized.Radius, serialized.Revision, serialized.Operation, end));
        }
    }

    public TerrainEdit Edit(TerrainOperation operation, Double3 start, double radius, Double3? end = null)
    {
        if (!ValidEdit(start, end, radius, operation))
            throw new ArgumentException("Invalid terrain brush or non-solid planet.");
        var edit = new TerrainEdit(start, radius, checked(++Revision), operation, end);
        Add(edit);
        return edit;
    }

    private bool ValidEdit(Double3 start, Double3? end, double radius, TerrainOperation operation) =>
        Planet.Profile.Solid && operation is TerrainOperation.Excavate or TerrainOperation.Deposit &&
        radius > 0 && radius <= Planet.Radius * 2 && start.Length <= Planet.Radius * 4 &&
        (end is null || end.Value.Length <= Planet.Radius * 4);

    public double Sample(Double3 point) => _edits.Sample(Planet, point);

    internal LiquidReservoir? ProceduralReservoir(Double3 point)
    {
        var up = point.Unit;
        double height = point.Length;
        if (Planet.ReservoirAt(up) is not { } reservoir || height >= reservoir.Liquid.Radius ||
            height < Planet.Radius + Planet.Height(up))
            return null;
        return reservoir;
    }

    public TerrainSample Inspect(Double3 point)
    {
        var up = point.Unit;
        double altitude = Planet.Height(up);
        double depth = Planet.Radius + altitude - point.Length;
        return new(Sample(point), Planet.GroundColor(up, altitude, depth));
    }

    public PlanetLiquid? LiquidAt(Double3 point)
    {
        var up = point.Unit;
        var liquid = Planet.LiquidAt(up);
        double radius = point.Length;
        if (liquid is { Radius: var level } && radius < level &&
            radius < Planet.Radius + Planet.Height(up))
            liquid = null;

        foreach (var edit in _edits.Query(point, 0))
        {
            if (!_flooded.TryGetValue(edit.Revision, out var flood) ||
                radius >= flood.Liquid.Radius || (point - edit.Center).LengthSquared >= edit.Radius * edit.Radius)
                continue;
            if (liquid is null || flood.Liquid.Radius > liquid.Value.Radius) liquid = flood.Liquid;
        }
        return liquid;
    }

    public static double ExcavatedSurface(Double3 up, double ground, ReadOnlySpan<TerrainEdit> edits)
    {
        double open = ground;
        bool extended;
        do
        {
            extended = false;
            foreach (var edit in edits)
            {
                if (edit.Operation != TerrainOperation.Excavate || edit.End.HasValue) continue;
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

        Edit(TerrainOperation.Excavate, center, radius);
        return true;
    }

    private void Add(TerrainEdit edit)
    {
        var affected = Planet.HasLiquidReservoirs ? Hydraulics.PrepareEdit(edit) : [];
        _edits.Add(edit);
        if (affected.Length > 0) Hydraulics.ApplyEdit(affected);
        if (edit.Operation != TerrainOperation.Excavate || edit.End.HasValue) return;

        PlanetLiquid? source = FindSource(edit);
        foreach (var neighbor in Neighbors(edit))
        {
            if (!_flooded.TryGetValue(neighbor.Revision, out var flood) || !Connected(edit, neighbor, flood.Liquid.Radius))
                continue;
            if (source is null || flood.Liquid.Radius > source.Value.Radius) source = flood.Liquid;
        }
        if (source is not { } liquid) return;

        var pending = new Queue<TerrainEdit>();
        Wet(edit);
        while (pending.TryDequeue(out var current))
        {
            foreach (var neighbor in Neighbors(current))
                if (Connected(current, neighbor, liquid.Radius)) Wet(neighbor);
        }

        void Wet(TerrainEdit hole)
        {
            if (_flooded.TryGetValue(hole.Revision, out var prior) && prior.Liquid.Radius >= liquid.Radius) return;
            _flooded[hole.Revision] = (liquid, Revision);
            pending.Enqueue(hole);
        }
    }

    private PlanetLiquid? FindSource(TerrainEdit edit)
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

    private IEnumerable<TerrainEdit> Neighbors(TerrainEdit excavation)
    {
        foreach (var edit in _edits.Query(excavation.Center, excavation.Radius))
            if (edit.Revision != excavation.Revision && edit.Operation == TerrainOperation.Excavate && !edit.End.HasValue)
                yield return edit;
    }

    private static bool Connected(TerrainEdit a, TerrainEdit b, double level)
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

    public TerrainEdit[] Snapshot(Double3 center, double extent) =>
        _edits.Query(center, extent).Select(edit =>
            _flooded.TryGetValue(edit.Revision, out var flood)
                ? edit with { Flood = flood.Liquid, FloodRevision = flood.Revision }
                : edit).ToArray();
}
