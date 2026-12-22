using Universe.Generation;
using Universe.Simulation;

namespace Universe.Rendering;

internal static class InlandLiquidMesh
{
    internal static void Build(Planet planet, TileKey key, int grid, Double3[] ups, double[] heights, TerrainEdit[] edits,
        Action<Double3, Double3, Double3, float> emit)
    {
        var patch = key.Patch;
        double width = patch.Width;
        double a = -1 + patch.X * width, b = -1 + patch.Y * width;
        if (planet.Hydrology is { } hydrology)
        {
            if (hydrology.HasLakesIn(patch.Face, a, b, width))
                Lakes(planet, hydrology, key, ups, heights, edits, grid, emit);
            Rivers(planet, hydrology, patch, a, b, emit);
        }
        if (edits.Length > 0) Excavations(planet, patch, edits, emit);
    }

    private readonly record struct LakePoint(Double3 Direction, double Height, int Basin);

    private static void Lakes(Planet planet, PlanetHydrology hydrology, TileKey key, Double3[] ups,
        double[] heights, TerrainEdit[] edits, int grid, Action<Double3, Double3, Double3, float> emit)
    {
        var points = new LakePoint[ups.Length];
        for (int i = 0; i < ups.Length; i++) points[i] = Point(ups[i], heights[i]);
        int stride = grid + 1;
        Span<LakePoint> rim = stackalloc LakePoint[8];
        for (int y = 0; y < grid; y++)
        for (int x = 0; x < grid; x++)
        {
            int i = y * stride + x;
            bool bottom = y == 0 && key.EdgeStitches.BottomAt(x);
            bool top = y == grid - 1 && key.EdgeStitches.TopAt(x);
            bool left = x == 0 && key.EdgeStitches.LeftAt(y);
            bool right = x == grid - 1 && key.EdgeStitches.RightAt(y);
            if (!bottom && !top && !left && !right)
            {
                Fill(points[i], points[i + 1], points[i + stride + 1]);
                Fill(points[i], points[i + stride + 1], points[i + stride]);
                continue;
            }
            int count = 0;
            rim[count++] = points[i];
            if (bottom) rim[count++] = At(x + .5, y);
            rim[count++] = points[i + 1];
            if (right) rim[count++] = At(x + 1, y + .5);
            rim[count++] = points[i + stride + 1];
            if (top) rim[count++] = At(x + .5, y + 1);
            rim[count++] = points[i + stride];
            if (left) rim[count++] = At(x, y + .5);
            var center = At(x + .5, y + .5);
            for (int j = 0; j < count; j++) Fill(center, rim[j], rim[(j + 1) % count]);
        }

        LakePoint At(double x, double y)
        {
            var up = key.Patch.Direction(x / grid, y / grid);
            return Point(up, planet.Height(up));
        }

        LakePoint Point(Double3 up, double height)
        {
            int basin = hydrology.LakeAt(up);
            if (basin >= 0 && edits.Length != 0)
                height = TerrainState.ExcavatedSurface(up, planet.Radius + height, edits) - planet.Radius;
            return new(up, height, basin);
        }

        void Fill(LakePoint a, LakePoint b, LakePoint c)
        {
            Span<LakePoint> corners = stackalloc LakePoint[] { a, b, c };
            if (a.Basin >= 0) FillBasin(corners, a.Basin);
            if (b.Basin >= 0 && b.Basin != a.Basin) FillBasin(corners, b.Basin);
            if (c.Basin >= 0 && c.Basin != a.Basin && c.Basin != b.Basin) FillBasin(corners, c.Basin);
        }

        void FillBasin(ReadOnlySpan<LakePoint> corners, int basin)
        {
            var lake = hydrology.Basins[basin];
            double radius = planet.Radius + lake.Level;
            Span<Double3> clipped = stackalloc Double3[4];
            int count = 0;
            var from = corners[2];
            double prior = Depth(from);
            foreach (var to in corners)
            {
                double next = Depth(to);
                if (prior < 0 && next > 0 || prior > 0 && next < 0)
                    clipped[count++] = Double3.Lerp(from.Direction, to.Direction, prior / (prior - next)).Unit * radius;
                if (next >= 0) clipped[count++] = to.Direction * radius;
                from = to;
                prior = next;
            }
            for (int i = 1; i + 1 < count; i++)
                emit(clipped[0], clipped[i], clipped[i + 1], Material(lake.Liquid, false));

            double Depth(LakePoint point)
            {
                double margin = hydrology.LakeWeight(point.Direction, basin) * planet.Relief;
                return Math.Min(margin, lake.Level - point.Height);
            }
        }
    }

    private static void Excavations(Planet planet, Patch patch, TerrainEdit[] edits,
        Action<Double3, Double3, Double3, float> emit)
    {
        Span<Double3> planes = stackalloc Double3[4];
        PatchPlanes(patch, planes);
        foreach (var edit in edits)
        {
            // The sea shell already spans its entire footprint, including excavated ground.
            if (edit.Flood is not { Landform: not LiquidLandform.Sea } liquid) continue;
            double centerRadius = edit.Center.Length;
            double vertical = liquid.Radius - centerRadius;
            if (Math.Abs(vertical) >= edit.Radius) continue;
            double span = Math.Sqrt(edit.Radius * edit.Radius - vertical * vertical);
            var up = edit.Center.Unit;
            var tangent = Double3.Cross(up, Math.Abs(up.Y) > .9 ? Double3.XAxis : Double3.YAxis).Unit;
            var across = Double3.Cross(up, tangent);
            var center = up * liquid.Radius;
            var previous = Rim(0);
            const int sides = 20;
            for (int side = 1; side <= sides; side++)
            {
                var next = Rim(side * Math.Tau / sides);
                var sample = (center + previous + next).Unit;
                // Avoid drawing a second free surface where the unedited body already covers the opening.
                if (planet.LiquidAt(sample) is not { Radius: var baseLevel } || baseLevel + .015 < liquid.Radius ||
                    planet.Radius + planet.Height(sample) >= baseLevel)
                    ClipStrip(center, previous, next, default, planes, Material(liquid.Species, false), emit, 3);
                previous = next;
            }

            Double3 Rim(double angle) => (center + (tangent * Math.Cos(angle) + across * Math.Sin(angle)) * span).Unit
                * liquid.Radius;
        }
    }

    private static void PatchPlanes(Patch patch, Span<Double3> planes)
    {
        var inside = patch.Direction(.5, .5);
        Span<Double3> corners = [patch.Direction(0, 0), patch.Direction(1, 0),
            patch.Direction(1, 1), patch.Direction(0, 1)];
        for (int i = 0; i < corners.Length; i++)
        {
            var normal = Double3.Cross(corners[i], corners[(i + 1) % corners.Length]).Unit;
            planes[i] = Double3.Dot(normal, inside) < 0 ? -normal : normal;
        }
    }

    private static void Rivers(Planet planet, PlanetHydrology hydrology, Patch patch, double a, double b,
        Action<Double3, Double3, Double3, float> emit)
    {
        double width = patch.Width;
        Span<Double3> planes = stackalloc Double3[4];
        PatchPlanes(patch, planes);
        foreach (var reach in hydrology.ReachesIn(patch.Face, a, b, width))
        {
            // At this patch's display scale, narrower strips are subpixel.
            if (reach.Width * (reach.Delta ? 2.2 : 1) < width / 2400) continue;
            double enter = 0, exit = 1;
            foreach (var plane in planes)
            {
                double margin = reach.Bounds;
                double start = Double3.Dot(plane, reach.Start) + margin, end = Double3.Dot(plane, reach.End) + margin;
                if (start < 0 && end < 0) { enter = 1; exit = 0; break; }
                if (start < 0) enter = Math.Max(enter, start / (start - end));
                else if (end < 0) exit = Math.Min(exit, start / (start - end));
            }
            if (exit <= enter) continue;

            // Keep the radius lost to each chord below the local water depth.
            double sag = Math.Min(1, reach.Depth * .2);
            int steps = Math.Clamp((int)Math.Ceiling(Math.Max(reach.Bends * (reach.TightBends && reach.Width < width / 700 ? 8 : 10),
                (reach.End - reach.Start).Length * Math.Sqrt(planet.Radius / (8 * sag)))), 24, 8192);
            int begin = (int)(enter * steps), last = Math.Min(steps, (int)Math.Ceiling(exit * steps));
            var across = reach.Across;
            double from = begin / (double)steps;
            var previous = Row(from);
            for (int i = begin; i < last; i++)
            {
                double to = (i + 1) / (double)steps;
                if (reach.Cascade)
                {
                    SliceAt(.5 - reach.StepWidth, planes);
                    SliceAt(.5, planes);
                    SliceAt(.5 + reach.StepWidth, planes);
                }
                SliceAt(to, planes);

                void SliceAt(double position, ReadOnlySpan<Double3> boundaries)
                {
                    if (position <= from || position > to) return;
                    var next = Row(position);
                    float material = Material(reach.Liquid, reach.IsCascade((from + position) / 2));
                    ClipStrip(previous.Left, previous.Center, next.Center, next.Left, boundaries, material, emit);
                    ClipStrip(previous.Center, previous.Right, next.Right, next.Center, boundaries, material, emit);
                    previous = next;
                    from = position;
                }
            }

            if (enter <= 0) Cap(0, -(reach.End - reach.Start), planes);
            if (exit >= 1) Cap(1, reach.End - reach.Start, planes);

            void Cap(double t, Double3 fwd, ReadOnlySpan<Double3> boundaries)
            {
                var up = reach.Center(t);
                var tangent = (fwd - up * Double3.Dot(fwd, up)).Unit;
                double radius = planet.Radius + reach.Level(t);
                double spread = reach.HalfWidth(t);
                var center = up * radius;
                var prior = (up + across * spread).Unit * radius;
                for (int i = 1; i <= 8; i++)
                {
                    double angle = Math.PI * i / 8;
                    var next = (up + (across * Math.Cos(angle) + tangent * Math.Sin(angle)) * spread).Unit * radius;
                    ClipStrip(center, prior, next, center, boundaries, Material(reach.Liquid, false), emit, 3);
                    prior = next;
                }
            }

            (Double3 Left, Double3 Center, Double3 Right) Row(double t)
            {
                var middle = reach.Center(t);
                double tangentStep = Math.Clamp(1 / Math.Max(1, reach.Bends * 32), 1e-6, .02);
                var previous = reach.Center(Math.Max(0, t - tangentStep));
                var next = reach.Center(Math.Min(1, t + tangentStep));
                var tangent = next - previous;
                tangent = (tangent - middle * Double3.Dot(tangent, middle)).Unit;
                var across = Double3.Cross(middle, tangent).Unit;
                if (Double3.Dot(across, reach.Across) < 0) across = -across;
                double spread = reach.HalfWidth(t);
                double radius = planet.Radius + reach.Level(t);
                return ((middle + across * spread).Unit * radius, middle * radius,
                    (middle - across * spread).Unit * radius);
            }
        }

    }

    private static void ClipStrip(Double3 a, Double3 b, Double3 c, Double3 d, ReadOnlySpan<Double3> planes,
        float material, Action<Double3, Double3, Double3, float> emit, int count = 4)
    {
        Span<Double3> input = stackalloc Double3[8];
        Span<Double3> output = stackalloc Double3[8];
        input[0] = a; input[1] = b; input[2] = c; input[3] = d;
        foreach (var plane in planes)
        {
            if (count < 3) return;
            int written = 0;
            var from = input[count - 1];
            double previous = Double3.Dot(plane, from);
            for (int i = 0; i < count; i++)
            {
                var to = input[i];
                double next = Double3.Dot(plane, to);
                if (previous < 0 && next > 0 || previous > 0 && next < 0)
                    output[written++] = Double3.Lerp(from, to, previous / (previous - next));
                if (next >= 0) output[written++] = to;
                from = to;
                previous = next;
            }
            var swap = input;
            input = output;
            output = swap;
            count = written;
        }
        for (int i = 1; i + 1 < count; i++) emit(input[0], input[i], input[i + 1], material);
    }

    private static float Material(SurfaceLiquid liquid, bool cascade) => liquid == SurfaceLiquid.Methane ? 4 : cascade ? 5 : 3;
}
