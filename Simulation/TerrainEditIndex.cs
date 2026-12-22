using System.Runtime.InteropServices;
using Universe.Generation;

namespace Universe.Simulation;

internal sealed class TerrainEditIndex
{
    private const int MinimumCellWidth = 16;
    private readonly SortedDictionary<int, TerrainEdit> _edits = [];
    private readonly SortedDictionary<int, Dictionary<(long X, long Y, long Z), List<TerrainEdit>>> _levels = [];

    public IEnumerable<TerrainEdit> Edits => _edits.Values;
    public bool Contains(int revision) => _edits.ContainsKey(revision);

    public void Add(TerrainEdit edit)
    {
        _edits.Add(edit.Revision, edit);
        double radius = edit.BoundsRadius;
        int level = Math.Max(0, Math.ILogB(2 * radius / MinimumCellWidth) + 1);
        if (!_levels.TryGetValue(level, out var cells)) _levels.Add(level, cells = []);
        foreach (var cell in Cells(edit.BoundsCenter, radius, Width(level)))
        {
            if (!cells.TryGetValue(cell, out var list)) cells[cell] = list = [];
            list.Add(edit);
        }
    }

    public double Sample(Planet planet, Double3 point, double? altitude = null)
    {
        List<TerrainEdit>? single = null;
        List<TerrainEdit>? merged = null;
        foreach (var (level, cells) in _levels)
        {
            if (!cells.TryGetValue(Cell(point, Width(level)), out var list)) continue;
            if (single is null) single = list;
            else
            {
                merged ??= new(single);
                merged.AddRange(list);
            }
        }
        merged?.Sort(CompareRevision);
        var edits = CollectionsMarshal.AsSpan(merged ?? single);
        return altitude is double height ? TerrainField.SampleAtAltitude(planet, point, height, edits) :
            TerrainField.Sample(planet, point, edits);
    }

    public TerrainEdit[] Query(Double3 center, double extent)
    {
        var hits = new HashSet<TerrainEdit>();
        foreach (var (level, cells) in _levels)
        {
            double width = Width(level);
            double dimension = 2 + extent * 2 / width;
            if (dimension * dimension * dimension > cells.Count)
            {
                foreach (var list in cells.Values)
                    foreach (var edit in list) AddIfIntersecting(edit);
            }
            else
            {
                foreach (var cell in Cells(center, extent, width))
                    if (cells.TryGetValue(cell, out var list))
                        foreach (var edit in list) AddIfIntersecting(edit);
            }
        }
        var ordered = hits.ToArray();
        Array.Sort(ordered, CompareRevision);
        return ordered;

        void AddIfIntersecting(TerrainEdit edit)
        {
            double distance = extent + edit.BoundsRadius;
            if ((edit.BoundsCenter - center).LengthSquared <= distance * distance) hits.Add(edit);
        }
    }

    private static int CompareRevision(TerrainEdit a, TerrainEdit b) => a.Revision.CompareTo(b.Revision);
    private static double Width(int level) => Math.ScaleB(MinimumCellWidth, level);
    private static (long X, long Y, long Z) Cell(Double3 p, double width) =>
        ((long)Math.Floor(p.X / width), (long)Math.Floor(p.Y / width), (long)Math.Floor(p.Z / width));

    private static IEnumerable<(long, long, long)> Cells(Double3 point, double extent, double width)
    {
        var bounds = new Double3(extent, extent, extent);
        var a = Cell(point - bounds, width);
        var b = Cell(point + bounds, width);
        for (long z = a.Z; z <= b.Z; z++)
        for (long y = a.Y; y <= b.Y; y++)
        for (long x = a.X; x <= b.X; x++)
            yield return (x, y, z);
    }
}
