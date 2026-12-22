using Universe.Generation;
using Universe.Simulation;

namespace Universe.Rendering;

internal static class LocalLiquidMesh
{
    // The lattice face diagonal is independent of which cell or planetary patch emits it.
    private static readonly int[,] Tetrahedra =
    {
        { 0, 1, 3, 7 }, { 0, 3, 2, 7 }, { 0, 2, 6, 7 },
        { 0, 6, 4, 7 }, { 0, 4, 5, 7 }, { 0, 5, 1, 7 }
    };

    private readonly record struct Sample(Double3 Point, double Field);

    public static void Build(Planet planet, Patch patch, LiquidPatch liquid,
        Action<Double3, Double3, Double3, Double3, float, double> emit)
    {
        Span<Double3> planes = stackalloc Double3[4];
        patch.Planes(planes);
        Span<Sample> corners = stackalloc Sample[8];
        var samples = new Dictionary<LiquidCellId, (double Field, SurfaceLiquid Species)>();
        foreach (var cell in liquid.Cells)
        {
            if (cell.Capacity == 0 || !Intersects(planes, cell.Id.Center)) continue;
            int wet = 0;
            SurfaceLiquid species = cell.Volume > 0 ? cell.Species : SurfaceLiquid.None;
            for (int i = 0; i < 8; i++)
            {
                var id = new LiquidCellId(cell.Id.X + (i & 1), cell.Id.Y + ((i >> 1) & 1), cell.Id.Z + (i >> 2));
                if (!samples.TryGetValue(id, out var value))
                {
                    value = liquid.Snapshot.SurfaceCorner(planet, id);
                    samples.Add(id, value);
                }

                corners[i] = new(id.Origin, value.Field);
                if (value.Field > 0)
                {
                    wet++;
                    if (species == SurfaceLiquid.None) species = value.Species;
                }
            }
            if (wet is 0 or 8 || species == SurfaceLiquid.None) continue;
            float material = species == SurfaceLiquid.Methane ? 7 : species == SurfaceLiquid.Lava ? 8 : 6;
            double depth = Math.Max(.02, cell.Surface - cell.Bottom);
            for (int i = 0; i < 6; i++)
                Tetra(corners[Tetrahedra[i, 0]], corners[Tetrahedra[i, 1]],
                    corners[Tetrahedra[i, 2]], corners[Tetrahedra[i, 3]], planes, material, depth, emit);
        }
    }

    private static bool Intersects(ReadOnlySpan<Double3> planes, Double3 center)
    {
        foreach (var plane in planes)
            if (Double3.Dot(plane, center) < -.867) return false;
        return true;
    }

    private static void Tetra(Sample a, Sample b, Sample c, Sample d, ReadOnlySpan<Double3> planes,
        float material, double depth, Action<Double3, Double3, Double3, Double3, float, double> emit)
    {
        Span<Sample> inside = stackalloc Sample[4];
        Span<Sample> outside = stackalloc Sample[4];
        Span<Sample> corners = [a, b, c, d];
        int n = 0, m = 0;
        foreach (var point in corners)
        {
            if (point.Field > 0) inside[n++] = point;
            else outside[m++] = point;
        }
        if (n is 0 or 4) return;

        var facing = outside[0].Point - inside[0].Point;
        if (n == 1)
            Emit(Cut(inside[0], outside[0]), Cut(inside[0], outside[1]), Cut(inside[0], outside[2]),
                planes, facing, material, depth, emit);
        else if (n == 3)
            Emit(Cut(inside[0], outside[0]), Cut(inside[1], outside[0]), Cut(inside[2], outside[0]),
                planes, facing, material, depth, emit);
        else
        {
            var p = Cut(inside[0], outside[0]);
            var q = Cut(inside[0], outside[1]);
            var r = Cut(inside[1], outside[0]);
            var s = Cut(inside[1], outside[1]);
            Emit(p, q, s, planes, facing, material, depth, emit);
            Emit(p, s, r, planes, facing, material, depth, emit);
        }
    }

    private static Double3 Cut(Sample inside, Sample outside) =>
        Double3.Lerp(inside.Point, outside.Point, inside.Field / (inside.Field - outside.Field));

    private static void Emit(Double3 a, Double3 b, Double3 c, ReadOnlySpan<Double3> planes, Double3 normal,
        float material, double depth, Action<Double3, Double3, Double3, Double3, float, double> emit)
    {
        Span<Double3> input = stackalloc Double3[8] { a, b, c, default, default, default, default, default };
        Span<Double3> output = stackalloc Double3[8];
        int count = 3;
        foreach (var plane in planes)
        {
            int written = 0;
            var from = input[count - 1];
            double prior = Double3.Dot(plane, from);
            foreach (var to in input[..count])
            {
                double next = Double3.Dot(plane, to);
                if (prior < 0 && next >= 0 || prior >= 0 && next < 0)
                    output[written++] = Double3.Lerp(from, to, prior / (prior - next));
                if (next >= 0) output[written++] = to;
                from = to;
                prior = next;
            }
            if (written < 3) return;
            output[..written].CopyTo(input);
            count = written;
        }
        for (int i = 1; i + 1 < count; i++) emit(input[0], input[i], input[i + 1], normal, material, depth);
    }
}
