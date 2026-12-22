using Universe.Generation;
using Universe.Simulation;

namespace Universe.Rendering;

internal readonly record struct LiquidPatch(HydraulicSnapshot Snapshot, LiquidCellSample[] Cells)
{
    internal bool IsEmpty => Cells is not { Length: > 0 };

    internal ulong MeshStamp(double datum)
    {
        if (IsEmpty) return 0;
        ulong value = 14695981039346656037UL;
        foreach (var cell in Cells)
        {
            Add(cell.Id.X); Add(cell.Id.Y); Add(cell.Id.Z);
            Add((long)Math.Round((cell.Surface - datum) * 256));
            Add((long)Math.Round(cell.Volume * 4096));
            Add((int)cell.Species);
        }
        return value;

        void Add(long number) => value = unchecked((value ^ (ulong)number) * 1099511628211UL);
    }

    internal static Dictionary<Patch, LiquidPatch> Partition(IEnumerable<Patch> leaves, HydraulicSnapshot snapshot)
    {
        var result = new Dictionary<Patch, LiquidPatch>();
        if (snapshot.IsEmpty) return result;
        var leafSet = leaves.ToHashSet();
        var cells = snapshot.Cells.ToArray();
        for (int face = 0; face < 6; face++) Visit(new(face, 0, 0, 0), cells);
        return result;

        void Visit(Patch patch, LiquidCellSample[] parent)
        {
            Span<Double3> planes = stackalloc Double3[4];
            patch.Planes(planes);
            var cells = new List<LiquidCellSample>();
            foreach (var cell in parent)
            {
                // One exterior cell is included for side faces whose neighbor lies in a different patch.
                var center = cell.Id.Center;
                bool intersects = true;
                foreach (var plane in planes)
                    if (Double3.Dot(center, plane) < -2) { intersects = false; break; }
                if (intersects) cells.Add(cell);
            }
            if (cells.Count == 0) return;
            var subset = cells.ToArray();
            if (leafSet.Contains(patch))
            {
                result.Add(patch, new(snapshot, subset));
                return;
            }
            for (int child = 0; child < 4; child++) Visit(patch.Child(child), subset);
        }
    }
}
