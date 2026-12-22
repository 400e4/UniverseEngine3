using Universe.Generation;

namespace Universe.Simulation;

public sealed class TerrainState(Planet planet)
{
    private readonly TerrainEditIndex _edits = new();
    private HydraulicState? _hydraulics;
    public HydraulicState Hydraulics => _hydraulics ??= new(this);
    public int LiquidRevision => _hydraulics?.Revision ?? 0;
    public Planet Planet { get; } = planet;
    public int Revision { get; private set; }
    public SerializableExcavation[] Edits => _edits.Edits.Select(edit => edit.Serialize()).ToArray();

    public void Restore(IEnumerable<SerializableExcavation> edits, HydraulicSave? liquids = null)
    {
        bool restoreLiquid = Revision == 0 && liquids is not null;
        foreach (var serialized in edits.OrderBy(edit => edit.Revision))
        {
            if (serialized.Revision <= Revision || _edits.Contains(serialized.Revision)) continue;
            var point = new Double3(serialized.X, serialized.Y, serialized.Z);
            Double3? end = serialized is { EndX: double x, EndY: double y, EndZ: double z } ? new(x, y, z) : null;
            if (!ValidEdit(point, end, serialized.Radius, serialized.Operation)) continue;
            Revision = serialized.Revision;
            var edit = new TerrainEdit(point, serialized.Radius, serialized.Revision, serialized.Operation, end);
            if (restoreLiquid) _edits.Add(edit);
            else Add(edit);
        }
        if (restoreLiquid) Hydraulics.Restore(liquids!);
    }

    public TerrainEdit Edit(TerrainOperation operation, Double3 start, double radius, Double3? end = null)
    {
        if (!ValidEdit(start, end, radius, operation))
            throw new ArgumentException("Invalid terrain brush or non-solid planet.");
        var edit = new TerrainEdit(start, radius, checked(Revision + 1), operation, end);
        Add(edit);
        Revision = edit.Revision;
        return edit;
    }

    private bool ValidEdit(Double3 start, Double3? end, double radius, TerrainOperation operation) =>
        Planet.Profile.Solid && operation is TerrainOperation.Excavate or TerrainOperation.Deposit &&
        radius > 0 && radius <= Planet.Radius * 2 && start.Length <= Planet.Radius * 4 &&
        (end is null || end.Value.Length <= Planet.Radius * 4);

    public double Sample(Double3 point) => _edits.Sample(Planet, point);
    internal double SampleAtAltitude(Double3 point, double altitude) => _edits.Sample(Planet, point, altitude);

    internal LiquidReservoir? ProceduralReservoir(Double3 point) => TerrainField.ProceduralReservoir(Planet, point);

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
        return new(field, Planet.GroundColor(up, altitude, depth), deposit, geology?.Province,
            geology?.Resistance ?? Planet.Geology?.Resistance);
    }

    public PlanetLiquid? LiquidAt(Double3 point)
    {
        if (_hydraulics is not null && _hydraulics.TrySample(LiquidCellId.At(point), out var cell))
        {
            return cell.Volume > 0 && point.Length < cell.Surface && Sample(point) > 0
                ? new(cell.Species, cell.Surface, LiquidLandform.Local) : null;
        }
        return ProceduralReservoir(point) is { Liquid: var liquid } && Sample(point) > 0 ? liquid : null;
    }

    public void AdvanceLiquid(double seconds) => _hydraulics?.Advance(seconds);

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
        var affected = Planet.HasLiquidReservoirs ? Hydraulics.PrepareEdit(edit) : [];
        _edits.Add(edit);
        if (affected.Length > 0) Hydraulics.ApplyEdit(affected);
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

    public TerrainSnapshot Capture() =>
        new(Planet, _edits.Edits.ToArray(), _hydraulics?.Capture() ?? HydraulicSnapshot.Empty);

    public HydraulicSave? SaveLiquid() => _hydraulics is { CellCount: > 0 } state ? state.Save() : null;
}
