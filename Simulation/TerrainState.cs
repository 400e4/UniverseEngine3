using Universe.Generation;

namespace Universe.Simulation;

public sealed class TerrainState(Planet planet)
{
    private readonly TerrainEditIndex _edits = new();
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
            Double3? plane = serialized is { PlaneX: double px, PlaneY: double py, PlaneZ: double pz } ? new(px, py, pz) : null;
            Double3? normal = serialized is { NormalX: double nx, NormalY: double ny, NormalZ: double nz } ? new(nx, ny, nz) : null;
            if (!ValidEdit(point, end, serialized.Radius, serialized.Operation) ||
                serialized.Operation == TerrainOperation.Level && !ValidPlane(plane, normal)) continue;
            Revision = serialized.Revision;
            var edit = new TerrainEdit(point, serialized.Radius, serialized.Revision, serialized.Operation, end, plane, normal);
            Add(edit);
        }
    }

    public TerrainEdit Edit(TerrainOperation operation, Double3 start, double radius, Double3? end = null)
    {
        if (operation == TerrainOperation.Level || !ValidEdit(start, end, radius, operation))
            throw new ArgumentException("Invalid terrain brush or non-solid planet.");
        var edit = new TerrainEdit(start, radius, checked(Revision + 1), operation, end);
        Add(edit);
        Revision = edit.Revision;
        return edit;
    }

    private bool ValidEdit(Double3 start, Double3? end, double radius, TerrainOperation operation) =>
        Planet.Profile.Solid && operation is TerrainOperation.Excavate or TerrainOperation.Deposit or TerrainOperation.Level &&
        radius > 0 && radius <= Planet.Radius * 2 && start.Length <= Planet.Radius * 4 &&
        (end is null || end.Value.Length <= Planet.Radius * 4);

    private static bool ValidPlane(Double3? point, Double3? normal) => point is { } p && normal is { } n &&
        double.IsFinite(p.Length) && double.IsFinite(n.Length) && Math.Abs(n.Length - 1) < 1e-6;

    public TerrainEdit Level(Double3 center, double radius, Double3 planePoint, Double3 planeNormal)
    {
        planeNormal = planeNormal.Unit;
        if (!ValidEdit(center, null, radius, TerrainOperation.Level) || !ValidPlane(planePoint, planeNormal))
            throw new ArgumentException("Invalid level brush or plane.");
        var edit = new TerrainEdit(center, radius, checked(Revision + 1), TerrainOperation.Level, null, planePoint, planeNormal);
        Add(edit);
        Revision = edit.Revision;
        return edit;
    }

    public double Sample(Double3 point) => _edits.Sample(Planet, point);
    internal double SampleAtAltitude(Double3 point, double altitude) => _edits.Sample(Planet, point, altitude);

    public TerrainSample Inspect(Double3 point)
    {
        var up = point.Unit;
        double altitude = Planet.Height(up);
        double depth = Planet.Radius + altitude - point.Length;
        double field = Planet.DensityAtAltitude(point, point.Length - Planet.Radius - altitude);
        int? deposit = null;
        foreach (var edit in _edits.Query(point, 0))
        {
            double next = edit.Apply(point, field);
            if (field > 0 && next <= 0) deposit = edit.Revision;
            else if (next > 0) deposit = null;
            field = next;
        }
        var geology = Planet.InspectGeomorphology(up);
        var stratum = Planet.StratumAt(up, depth);
        return new(field, Planet.GroundColor(up, altitude, depth), deposit, geology?.Province,
            stratum.Resistance, geology?.ProvinceFamily, stratum.Material, depth);
    }

    public PlanetLiquid? LiquidAt(Double3 point)
    {
        return TerrainField.ProceduralLiquid(Planet, point) is { } liquid && Sample(point) > 0 ? liquid : null;
    }

    public bool Mine(Double3 origin, Double3 direction, double reach = 8)
    {
        if (!Planet.Profile.Solid || !Raycast(origin, direction, reach, out var hit)) return false;
        const double radius = 1.8;
        var center = hit + direction.Unit * .65;
        Edit(TerrainOperation.Excavate, center, radius);
        return true;
    }

    public bool Deposit(Double3 origin, Double3 direction, double reach = 8)
    {
        if (!Planet.Profile.Solid || !Raycast(origin, direction, reach, out var hit)) return false;
        const double radius = 1.1;
        var center = hit - direction.Unit * .45;
        if ((center - origin).Length < radius + 1.6) return false;

        Edit(TerrainOperation.Deposit, center, radius);
        return true;
    }

    private void Add(TerrainEdit edit)
    {
        _edits.Add(edit);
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

    public TerrainEdit[] Snapshot(Double3 center, double extent) => _edits.Query(center, extent);

}
