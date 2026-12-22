namespace Universe.Generation;

internal readonly record struct DrainageVertex(Double3 Up, float Bed, SurfaceLiquid Liquid, float Runoff);
internal readonly record struct LakeBasin(double Level, SurfaceLiquid Liquid, int Outlet, int Area, double Supply,
    Double3 Center, double Minimum, Double3 SpillDirection, double SpillBed);
internal readonly record struct RiverReach(Double3 Start, Double3 End, double StartLevel, double EndLevel,
    double Width, double Depth, SurfaceLiquid Liquid, double Drop, double StepWidth, bool Delta,
    Double3 Across, double Bends, double Phase, double Sinuosity, bool TightBends)
{
    public bool Cascade => Drop > 0;
    public bool IsCascade(double t) => Cascade && Math.Abs(t - .5) <= StepWidth * 1.1;
    public Double3 Center(double t)
    {
        double phase = Math.Tau * Bends * t + Phase;
        double envelope = PlanetHydrology.Ramp(0, .08, t) * PlanetHydrology.Ramp(0, .08, 1 - t);
        double restraint = Cascade
            ? TightBends ? PlanetHydrology.Ramp(StepWidth, StepWidth * 7, Math.Abs(t - .5))
                : PlanetHydrology.Ramp(.005, .06, Math.Abs(t - .5))
            : 1;
        double waveform = Math.Sin(phase) + .16 * Math.Sin(phase * 2.03 + Phase * .7) +
            .08 * Math.Sin(phase * .43 + Phase * 1.1);
        if (TightBends)
            waveform += .06 * Math.Sin(phase * 2.73 + Phase);
        double amplitude = Math.Clamp(Sinuosity * .4, 1, 2.4);
        double shift = Width * amplitude * envelope * restraint * waveform;
        return (Double3.Lerp(Start, End, t).Unit + Across * shift).Unit;
    }
    public double Level(double t)
    {
        // A resistant, steep reach drops over a short central step with a plunge pool.
        return StartLevel - (StartLevel - EndLevel - Drop) * t -
            (Cascade ? Drop * PlanetHydrology.Ramp(.5 - StepWidth, .5 + StepWidth, t) : 0);
    }

    public double HalfWidth(double t)
    {
        double banks = 1 + .22 * Math.Sin(Math.Tau * (Bends * t + .37) + Phase) * 4 * t * (1 - t);
        return Width * banks * (Delta ? 1 + 2.6 * PlanetHydrology.Ramp(.44, 1, t) : 1);
    }

    public double Bounds => Width * ((Delta ? 4.5 : 1.3) + 1.3 * Math.Clamp(Sinuosity * .4, 1, 2.4));
}

internal sealed class PlanetHydrology
{
    private const int Side = Geomorphology.Divisions + 1;
    private const int Divisions = Geomorphology.Divisions;
    private readonly int[] _faces;
    private readonly int[] _nodeBasin;
    private readonly int[] _offsets = new int[6 * Divisions * Divisions + 1];
    private readonly int[] _reachIds;
    private readonly RiverReach[] _reaches;
    private readonly LakeBasin[] _basins;
    private readonly double _radius;
    internal IReadOnlyList<LakeBasin> Basins => _basins;
    internal IReadOnlyList<RiverReach> Reaches => _reaches;

    internal PlanetHydrology(int[] faces, DrainageVertex[] nodes, double radius, double relief, double ocean, bool tightBends = false)
    {
        _faces = faces;
        _radius = radius;
        int count = nodes.Length;
        var neighbors = new int[count * 8];
        var degrees = new byte[count];
        for (int face = 0; face < 6; face++)
        for (int y = 0; y < Side; y++)
        for (int x = 0; x < Side; x++)
        {
            int id = Vertex(face, x, y);
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if ((dx == 0 && dy == 0) || (uint)(x + dx) >= Side || (uint)(y + dy) >= Side) continue;
                int next = Vertex(face, x + dx, y + dy);
                var row = neighbors.AsSpan(id * 8, 8);
                if (!row[..degrees[id]].Contains(next)) row[degrees[id]++] = next;
            }
        }

        var level = new float[count];
        Array.Fill(level, float.PositiveInfinity);
        var receiver = new int[count];
        Array.Fill(receiver, -1);
        var order = new int[count];
        var queue = new PriorityQueue<int, (float Level, int Id)>();
        int low = 0;
        for (int i = 0; i < count; i++)
        {
            if (nodes[i].Bed < nodes[low].Bed) low = i;
            if (nodes[i].Bed <= ocean) Seed(i);
        }
        if (queue.Count == 0) Seed(low);

        int visited = 0;
        while (queue.TryDequeue(out int id, out _))
        {
            order[visited++] = id;
            foreach (int next in neighbors.AsSpan(id * 8, degrees[id]))
            {
                if (float.IsFinite(level[next])) continue;
                level[next] = Math.Max(level[id], nodes[next].Bed);
                receiver[next] = id;
                queue.Enqueue(next, (level[next], next));
            }
        }

        // Follow a lower neighbor wherever possible and retain the flood parent on flats.
        // Lower filled elevations were finalized earlier, so every receiver precedes its source.
        for (int i = 0; i < count; i++)
        {
            if (receiver[i] < 0) continue;
            double best = 0;
            foreach (int next in neighbors.AsSpan(i * 8, degrees[i]))
            {
                if (level[next] >= level[i]) continue;
                double grade = (level[i] - level[next]) / (nodes[i].Up - nodes[next].Up).Length;
                if (grade <= best) continue;
                best = grade;
                receiver[i] = next;
            }
        }

        var water = new float[count];
        var methane = new float[count];
        for (int i = count - 1; i >= 0; i--)
        {
            int id = order[i];
            if (nodes[id].Liquid == SurfaceLiquid.Water && nodes[id].Bed > ocean) water[id] += nodes[id].Runoff;
            if (nodes[id].Liquid == SurfaceLiquid.Methane && nodes[id].Bed > ocean) methane[id] += nodes[id].Runoff;
            int next = receiver[id];
            if (next < 0) continue;
            water[next] += water[id];
            methane[next] += methane[id];
        }

        _nodeBasin = new int[count];
        Array.Fill(_nodeBasin, -1);
        var candidates = new List<LakeBasin>();
        var outlets = new Dictionary<(int Outlet, float Level, SurfaceLiquid Liquid), int>();
        foreach (int id in order)
        {
            var liquid = nodes[id].Liquid;
            int next = receiver[id];
            if (liquid is not (SurfaceLiquid.Water or SurfaceLiquid.Methane) || next < 0 ||
                level[id] - nodes[id].Bed <= 1 || level[id] <= ocean + 1) continue;
            int basin = _nodeBasin[next];
            if (basin < 0 || candidates[basin].Level != level[id] || candidates[basin].Liquid != liquid)
            {
                var key = (next, level[id], liquid);
                if (!outlets.TryGetValue(key, out basin))
                {
                    basin = candidates.Count;
                    outlets.Add(key, basin);
                    candidates.Add(new(level[id], liquid, next, 0, 0, nodes[id].Up, nodes[id].Bed, nodes[next].Up, nodes[next].Bed));
                }
            }
            var lake = candidates[basin];
            _nodeBasin[id] = basin;
            candidates[basin] = lake with
            {
                Area = lake.Area + 1,
                Supply = Math.Max(lake.Supply, liquid == SurfaceLiquid.Water ? water[id] : methane[id]),
                Center = nodes[id].Bed < lake.Minimum ? nodes[id].Up : lake.Center,
                Minimum = Math.Min(lake.Minimum, nodes[id].Bed)
            };
        }
        for (int i = 0; i < count; i++)
        {
            int basin = _nodeBasin[i];
            if (basin >= 0 && candidates[basin].Supply < 2.8) _nodeBasin[i] = -1;
        }
        _basins = candidates.ToArray();

        var reaches = new List<RiverReach>();
        for (int id = 0; id < count; id++)
        {
            int next = receiver[id];
            var liquid = nodes[id].Liquid;
            if (next < 0 || liquid is not (SurfaceLiquid.Water or SurfaceLiquid.Methane) ||
                (nodes[next].Liquid != liquid && nodes[next].Bed > ocean) ||
                (_nodeBasin[id] >= 0 && _nodeBasin[id] == _nodeBasin[next])) continue;
            double flow = liquid == SurfaceLiquid.Water ? water[id] : methane[id];
            if (flow < 5.5) continue;
            double start = Math.Max(nodes[id].Bed, level[id]);
            double end = Math.Max(ocean, Math.Max(nodes[next].Bed, level[next]));
            double length = (nodes[id].Up - nodes[next].Up).Length * radius;
            double slope = (start - end) / length;
            bool delta = nodes[next].Bed <= ocean && flow >= 13 && slope < .015;
            // A knickpoint uses only part of the segment's total head and leaves its endpoints intact.
            double drop = !delta && slope > .0025 && start - end > 22 && (id + next) % 4 == 0
                ? Math.Clamp((start - end) * .16, 5, 48) : 0;
            double stepWidth = Math.Clamp((6 + drop * .23) / length, .000012, .06);
            double runoff = Math.Sqrt(Ramp(5.5, 90, flow));
            double depth = Math.Clamp((1.2 + 10 * runoff) * relief / 3900, .35, 19);
            double width = Math.Min(.00019, (4 + 92 * runoff) / radius + .000037 * runoff);
            double steep = Ramp(.0016, .017, slope);
            double wavelength = Math.Max(52, width * radius * (24 + 16 * steep));
            double bends = Math.Clamp(length / wavelength, 1.5, 512);
            double phase = Math.Tau * Noise.Hash(id, next, 15, 7919);
            double sinuosity = 4.8 * (1 - Ramp(.0012, .012, slope)) + 1.4;
            if (tightBends)
            {
                sinuosity = 6.2 - 3.0 * steep;
                if (delta) sinuosity *= .65;
            }
            reaches.Add(new(nodes[id].Up, nodes[next].Up, start, end, width, depth, liquid, drop, stepWidth, delta,
                Double3.Cross(nodes[id].Up, nodes[next].Up).Unit, bends, phase, sinuosity, tightBends));
        }

        _reaches = reaches.ToArray();
        var ids = new List<int>();
        var cells = new List<int>?[_offsets.Length - 1];
        for (int id = 0; id < _reaches.Length; id++)
        {
            var reach = _reaches[id];
            var touched = new HashSet<int>();
            int steps = Math.Clamp((int)Math.Ceiling(Math.Max(16,
                Math.Max(reach.Bends * 8, (reach.End - reach.Start).Length * Divisions * 2))), 16, 8192);
            for (int sample = 0; sample <= steps; sample++)
            {
                var center = reach.Center(sample / (double)steps);
                var across = (reach.Across - center * Double3.Dot(reach.Across, center)).Unit;
                var tangent = Double3.Cross(center, across).Unit;
                for (int direction = 0; direction < 8; direction++)
                {
                    double angle = direction * (Math.Tau / 8);
                    var radial = across * Math.Cos(angle) + tangent * Math.Sin(angle);
                    AddCell((center + radial * reach.Bounds).Unit);
                }
            }

            void AddCell(Double3 up)
            {
                var (face, a, b) = CubeSphere.Project(up);
                int cell = Index(face, Grid(a), Grid(b));
                if (!touched.Add(cell)) return;
                (cells[cell] ??= []).Add(id);
            }
        }
        for (int cell = 0; cell < cells.Length; cell++)
        {
            _offsets[cell] = ids.Count;
            if (cells[cell] is { } reachIds) ids.AddRange(reachIds);
        }
        _offsets[^1] = ids.Count;
        _reachIds = ids.ToArray();

        void Seed(int index)
        {
            level[index] = nodes[index].Bed;
            queue.Enqueue(index, (level[index], index));
        }
    }

    internal LiquidReservoir? ReservoirAt(Double3 up)
    {
        var (face, x, y, u, v) = Locate(up);
        int basin = LakeAt(face, x, y, u, v);
        LiquidReservoir? liquid = basin < 0 ? null : new(new(_basins[basin].Liquid, LiquidLandform.Lake, basin),
            new(_basins[basin].Liquid, _radius + _basins[basin].Level, LiquidLandform.Lake));
        foreach (int id in CellReaches(face, x, y))
        {
            var reach = _reaches[id];
            var (t, offset) = Coordinates(reach, up);
            if (offset > reach.HalfWidth(t)) continue;
            double height = _radius + reach.Level(t);
            if (liquid is { Liquid.Radius: var existing } && existing >= height) continue;
            var form = reach.IsCascade(t) ? LiquidLandform.Cascade : LiquidLandform.River;
            liquid = new(new(reach.Liquid, LiquidLandform.River, id), new(reach.Liquid, height, form));
        }
        return liquid;
    }

    internal double Shape(Double3 up, double terrain)
    {
        var (face, x, y, _, _) = Locate(up);
        double erosion = 0, sediment = 0, channelFloor = double.NegativeInfinity;
        foreach (int id in CellReaches(face, x, y))
        {
            var reach = _reaches[id];
            var (t, offset) = Coordinates(reach, up);
            double width = reach.HalfWidth(t);
            if (offset > width * 2.6) continue;
            double level = reach.Level(t);
            double influence = 1 - Ramp(1, 2.6, offset / width);
            double channelDepth = reach.Depth * (1 + .95 *
                (reach.Cascade ? Ramp(.5, .5 + reach.StepWidth, t) *
                    (1 - Ramp(.5 + reach.StepWidth, .5 + 5 * reach.StepWidth, t)) : 0));
            double floor = 1 - Ramp(0, 1, offset / width);
            double bottom = level - channelDepth * floor;
            if (!reach.Delta && offset <= width * 1.02) channelFloor = Math.Max(channelFloor, bottom);
            erosion = Math.Max(erosion, Math.Max(terrain - bottom, 0) * influence);
            if (reach.Delta)
            {
                double fan = Ramp(.42, .88, t) * Ramp(.65, 1.1, offset / width) * (1 - Ramp(1.0, 2.6, offset / width));
                double bar = level + reach.Depth * (.14 - .84 * Math.Pow(Math.Cos(5 * offset / width), 2));
                sediment = Math.Max(sediment, Math.Max(0, bar - terrain) * fan);
            }
        }
        double shaped = terrain - erosion + sediment;
        return double.IsNegativeInfinity(channelFloor) ? shaped : channelFloor;
    }

    internal IEnumerable<RiverReach> ReachesIn(int face, double a, double b, double width)
    {
        var ids = new HashSet<int>();
        for (int y = Grid(b); y <= Grid(b + width); y++)
        for (int x = Grid(a); x <= Grid(a + width); x++)
        {
            int cell = Index(face, x, y);
            for (int i = _offsets[cell]; i < _offsets[cell + 1]; i++)
                if (ids.Add(_reachIds[i])) yield return _reaches[_reachIds[i]];
        }
    }

    internal bool HasLakesIn(int face, double a, double b, double width)
    {
        for (int y = Grid(b); y <= Grid(b + width) + 1; y++)
        for (int x = Grid(a); x <= Grid(a + width) + 1; x++)
            if (_nodeBasin[Vertex(face, x, y)] >= 0) return true;
        return false;
    }

    internal int LakeAt(Double3 up)
    {
        var (face, x, y, u, v) = Locate(up);
        return LakeAt(face, x, y, u, v);
    }

    internal double LakeWeight(Double3 up, int basin)
    {
        var (face, x, y, u, v) = Locate(up);
        double competition = .38;
        Span<int> corners = stackalloc int[] { _nodeBasin[Vertex(face, x, y)], _nodeBasin[Vertex(face, x + 1, y)],
            _nodeBasin[Vertex(face, x, y + 1)], _nodeBasin[Vertex(face, x + 1, y + 1)] };
        foreach (int other in corners)
            if (other >= 0 && other != basin) competition = Math.Max(competition, Weight(face, x, y, u, v, other));
        return Weight(face, x, y, u, v, basin) - competition;
    }

    private int LakeAt(int face, int x, int y, double u, double v)
    {
        int a = _nodeBasin[Vertex(face, x, y)], b = _nodeBasin[Vertex(face, x + 1, y)];
        int c = _nodeBasin[Vertex(face, x, y + 1)], d = _nodeBasin[Vertex(face, x + 1, y + 1)];
        if (a < 0 && b < 0 && c < 0 && d < 0) return -1;
        Span<int> candidates = stackalloc int[] { a, b, c, d };
        double best = .38;
        int basin = -1;
        foreach (int id in candidates)
        {
            if (id < 0) continue;
            double weight = Weight(face, x, y, u, v, id);
            if (weight < best || weight == best && id > basin) continue;
            basin = id;
            best = weight;
        }
        return basin;
    }

    private double Weight(int face, int x, int y, double u, double v, int basin) =>
        (_nodeBasin[Vertex(face, x, y)] == basin ? (1-u)*(1-v) : 0) +
        (_nodeBasin[Vertex(face, x+1, y)] == basin ? u*(1-v) : 0) +
        (_nodeBasin[Vertex(face, x, y+1)] == basin ? (1-u)*v : 0) +
        (_nodeBasin[Vertex(face, x+1, y+1)] == basin ? u*v : 0);

    private ReadOnlySpan<int> CellReaches(int face, int x, int y)
    {
        int cell = Index(face, x, y);
        return _reachIds.AsSpan(_offsets[cell], _offsets[cell + 1] - _offsets[cell]);
    }

    private int Vertex(int face, int x, int y) => _faces[(face * Side + y) * Side + x];
    private static int Index(int face, int x, int y) => (face * Divisions + y) * Divisions + x;
    private static int Grid(double coordinate) => Math.Clamp((int)((coordinate + 1) * (.5 * Divisions)), 0, Divisions - 1);
    private static (int Face, int X, int Y, double U, double V) Locate(Double3 up)
    {
        var (face, a, b) = CubeSphere.Project(up);
        int x = Grid(a), y = Grid(b);
        return (face, x, y, (a + 1) * (.5 * Divisions) - x, (b + 1) * (.5 * Divisions) - y);
    }

    internal static (double T, double Distance) Coordinates(RiverReach reach, Double3 up)
    {
        double lateral = Math.Abs(Double3.Dot(up, reach.Across));
        if (lateral > reach.Bounds + reach.Width * 6) return (0, double.PositiveInfinity);
        var axis = reach.End - reach.Start;
        var middle = reach.End + reach.Start;
        double t = Math.Clamp(.5 + .5 * Double3.Dot(up, axis) * middle.LengthSquared /
            (Double3.Dot(up, middle) * axis.LengthSquared), 0, 1);
        if (reach.Bends > 8)
        {
            double estimate = t;
            double range = (reach.Bounds + reach.Width * 2) / axis.Length;
            double bestDistance = double.PositiveInfinity;
            int bestSample = 0;
            for (int sample = 0; sample <= 8; sample++)
            {
                double candidate = Math.Clamp(estimate + (sample / 4d - 1) * range, 0, 1);
                double candidateDistance = (up - reach.Center(candidate)).LengthSquared;
                if (candidateDistance >= bestDistance) continue;
                t = candidate;
                bestDistance = candidateDistance;
                bestSample = sample;
            }

            double low = Math.Max(0, estimate + (bestSample / 4d - 1.25) * range);
            double high = Math.Min(1, estimate + (bestSample / 4d - .75) * range);
            for (int iteration = 0; iteration < 16; iteration++)
            {
                double first = low + (high - low) / 3;
                double second = high - (high - low) / 3;
                double firstDistance = (up - reach.Center(first)).LengthSquared;
                double secondDistance = (up - reach.Center(second)).LengthSquared;
                if (firstDistance <= secondDistance) high = second;
                else low = first;
            }
            t = (low + high) * .5;
        }
        else
        {
            double step = 1 / (Math.Max(1, reach.Bends) * 8);
            double limit = 1 / (Math.Max(1, reach.Bends) * 4);
            for (int iteration = 0; iteration < 3; iteration++)
            {
                double before = Math.Max(0, t - step), after = Math.Min(1, t + step);
                if (after <= before) break;
                var center = reach.Center(t);
                var tangent = (reach.Center(after) - reach.Center(before)) / (after - before);
                double speed = tangent.LengthSquared;
                if (speed < 1e-18) break;
                double correction = Math.Clamp(Double3.Dot(up - center, tangent) / speed, -limit, limit);
                t = Math.Clamp(t + correction, 0, 1);
            }
        }
        double distance = (up - reach.Center(t)).Length;
        return (t, distance);
    }

    internal static double Ramp(double from, double to, double value)
    {
        double t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
