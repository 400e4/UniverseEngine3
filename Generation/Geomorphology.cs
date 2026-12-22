namespace Universe.Generation;

internal sealed class Geomorphology
{
    internal const int Divisions = 64;
    internal PlanetHydrology? Hydrology { get; }
    private const int Side = Divisions + 1;
    private const int FaceSize = Side * Side;
    private readonly Node[] _nodes;
    private readonly int[] _faces = new int[6 * FaceSize];
    private readonly int[] _channelOffsets = new int[6 * Divisions * Divisions + 1];
    private readonly int[] _channelIds;
    private readonly Channel[] _channels;
    private readonly Planet _planet;
    private readonly double _scale;
    private readonly double _sea;
    private readonly TerrainGeology _geology;
    private readonly bool _refined;

    private readonly record struct Channel(Double3 Start, Double3 Axis, double InvLengthSquared,
        double InvWidthSquared, double Depth, double Ice, double Moraine, double Lava);
    private readonly record struct Province(Double3 Center, Double3 Motion, double Level, double Strength);
    private readonly record struct Impact(Double3 Center, double WidthSquared, double Depth, double Age);
    private struct Node
    {
        public Double3 Direction;
        public float Base, Delta, Uplift, Ridges, Strength, Volcano, Impact, Ice, Wind, Erosion, Sediment;
        public float Runoff, Temperature, Accumulation, Roughness, Sand, Scarp;
        public SurfaceLiquid Liquid;
        public int Province, Downstream;
    }

    internal Geomorphology(Planet planet, TerrainGeology geology, double weight)
    {
        _planet = planet;
        _scale = planet.Relief * weight;
        _sea = planet.LiquidRadius is double liquid ? liquid - planet.Radius : double.NegativeInfinity;
        _geology = geology;
        _refined = planet.TerrainVersion >= Planet.InlandTerrainVersion;
        var provinces = Enumerable.Range(0, 15).Select(i => new Province(SeedDirection(i, 271, 15),
            new(2 * Roll(i, 281) - 1, 2 * Roll(i, 282) - 1, 2 * Roll(i, 283) - 1),
            Roll(i, 272) * 2 - 1, Math.Clamp(geology.Resistance * (.68 + .62 * Roll(i, 273)), .35, 1.5))).ToArray();
        var impacts = Enumerable.Range(0, 62).Select(i =>
        {
            double width = (.032 + .21 * Math.Pow(Roll(i, 294), 4)) *
                Math.Clamp(Math.Pow(9.81 / planet.Gravity, .13), .7, 1.47);
            return new Impact(SeedDirection(i, 292, 62), width * width, .36 + width * 1.8, Roll(i, 295));
        }).ToArray();
        int nodeCount = 6 * Divisions * Divisions + 2;
        var ids = new Dictionary<Double3, int>(nodeCount);
        _nodes = new Node[nodeCount];
        for (int face = 0; face < 6; face++)
        for (int y = 0; y < Side; y++)
        for (int x = 0; x < Side; x++)
        {
            var point = CubeSphere.Point(face, 2d * x / Divisions - 1, 2d * y / Divisions - 1);
            if (!ids.TryGetValue(point, out int id))
            {
                id = ids.Count;
                ids.Add(point, id);
                _nodes[id] = BuildNode(point.Unit, provinces, impacts);
            }
            _faces[Index(face, x, y)] = id;
        }
        BuildDrainage();
        if (_refined && _nodes.Any(node => node.Liquid != SurfaceLiquid.None))
            Hydrology = new(_faces, _nodes.Select(node => new DrainageVertex(node.Direction,
                (float)(node.Base + CoastAdjustment(node.Base, node.Delta)), node.Liquid, node.Runoff))
                .ToArray(), planet.Radius, _scale, _sea, planet.TerrainVersion >= Planet.GeneratorVersion);
        (_channels, _channelIds) = BuildChannels();

        double CoastAdjustment(double height, double delta)
        {
            if (!planet.Profile.SparseIslands || !double.IsFinite(_sea)) return delta;
            double allowance = .8 * Math.Abs(height - _sea);
            return Math.Clamp(delta, -allowance, allowance);
        }
    }

    private Node BuildNode(Double3 up, Province[] provinces, Impact[] impacts)
    {
        var seed = _planet.Seed;
        double baseHeight = _planet.BaseHeight(up, regionalOnly: true);
        double land = Ramp(-.48, .42, baseHeight / _planet.Relief);
        double warp = Noise.Value(up * 8, seed + 312);
        var query = (up + new Double3(warp, Noise.Value(up * 8, seed + 313),
            Noise.Value(up * 8, seed + 314)) * .033).Unit;
        int nearest = 0, second = 0;
        double firstDot = -2, secondDot = -2;
        for (int i = 0; i < provinces.Length; i++)
        {
            double dot = Double3.Dot(query, provinces[i].Center);
            if (dot > firstDot)
            {
                (second, secondDot) = (nearest, firstDot);
                (nearest, firstDot) = (i, dot);
            }
            else if (dot > secondDot) (second, secondDot) = (i, dot);
        }

        var a = provinces[nearest];
        var b = provinces[second];
        double border = firstDot - secondDot;
        double interior = Ramp(0, .2, border);
        double strength = Mix((a.Strength + b.Strength) * .5, a.Strength, interior);
        double level = Mix((a.Level + b.Level) * .5, a.Level, interior);
        var normal = (a.Center - b.Center).Unit;
        double fault = 1 - Ramp(.008, .12, border);
        // Relative motion across the boundary is symmetric under a province swap.
        // Its low-frequency variation partitions each boundary into compressed, stable and extended stretches.
        double stress = Double3.Dot(b.Motion - a.Motion, normal) * .54 +
            Noise.Value(query * 6, seed + 318) * .48;
        double compression = Ramp(.02, .67, stress);
        double extension = Ramp(.03, .73, -stress);
        double mobile = _geology.Regime switch
        {
            CrustRegime.Mobile => 1,
            CrustRegime.Volcanic => .64,
            CrustRegime.Icy => .42,
            CrustRegime.StagnantLid => .25,
            _ => .15
        };
        double gravity = Math.Max(.05, _planet.Gravity);
        double support = Math.Clamp(Math.Pow(9.81 * strength / gravity, .43), .43, 1.9);
        double mature = Ramp(.3, 7, _geology.Inputs.AgeGyr);
        double relief = Math.Min(1.45, support * (1 - .36 * mature * _geology.WindPotential));
        double uplift = relief * (.22 * level + mobile * fault * (compression * .53 - extension * .29));
        double fold = 1 - Math.Abs(Noise.Value(query * 15 + normal * (Double3.Dot(query, normal) * 39), seed + 319));
        double ridge = relief * fault * mobile * compression * (.20 + .30 * fold * fold);
        double plain = Ramp(.02, .38, -level) * (1 - fault);
        double plateau = Ramp(.08, .65, level) * (1 - fault);
        uplift += .11 * plateau - .13 * plain;
        double temperature = _geology.Temperature(up, baseHeight + (uplift + ridge) * _scale, land);
        var liquid = _geology.Liquid(temperature);
        double ice = Ramp(.008, .07, _geology.Inputs.VolatileFraction) * (1 - Ramp(228, 273, temperature));
        double wind = _geology.WindPotential * (liquid == SurfaceLiquid.None ? 1 : .24) * (1 - ice);
        double volcanicField = Ramp(.35, .78, .55 * fault * extension + .76 * Noise.Value(query * 9, seed + 337));
        double vent = Ramp(.12, .8, Noise.Value(query * 22, seed + 338));
        double volcano = _geology.Activity * _geology.Activity * volcanicField *
            (.12 + relief * (.49 * vent - .34 * Ramp(.71, .96, vent)));
        double crater = 0;
        foreach (var impact in impacts)
        {
            double distanceSquared = (up - impact.Center).LengthSquared / impact.WidthSquared;
            if (distanceSquared >= 1.96) continue;
            double r = Math.Sqrt(distanceSquared);
            double bowl = -(1 - Ramp(.12, .92, r));
            double rim = (1 - Ramp(.055, .32 + .17 * impact.Age, Math.Abs(.96 - r))) * .43;
            double central = (1 - Ramp(.02, .28, r)) * Ramp(.05, .19, Math.Sqrt(impact.WidthSquared) * gravity / 9.81) * .37;
            crater += (bowl + rim + central) * impact.Depth * (1 - .55 * impact.Age);
        }
        crater *= _geology.ImpactPreservation * Math.Clamp(support, .6, 1.4);
        double erosion = (ridge + Math.Max(0, uplift)) * (.14 + .32 * mature) / strength *
            Math.Clamp(wind + ice + (liquid != SurfaceLiquid.None ? .65 : 0), 0, 1);
        double glacial = ice * (.13 * plain + .16 * (Noise.Value(query * 17, seed + 358) - ridge));
        double rotation = Math.Clamp(86400 / Math.Max(3600, _geology.Inputs.RotationSeconds), .1, 3);
        double jet = (_geology.Inputs.Locked ? up.X : up.Y) * (6 + 6 * rotation) + warp * 2.2;
        double dunes = wind * plain * .095 * Math.Sin(jet * Math.Tau);
        double sediment = plain * (.08 * wind + .09 * mature);
        double delta = (uplift + ridge + volcano + crater + glacial + dunes + sediment - erosion) * _scale;
        return new()
        {
            Direction = up, Base = (float)baseHeight, Delta = (float)delta, Uplift = (float)(uplift * _scale),
            Ridges = (float)(ridge * _scale), Strength = (float)strength, Volcano = (float)(volcano * _scale),
            Impact = (float)(crater * _scale), Ice = (float)ice, Wind = (float)wind,
            Erosion = (float)(erosion * _scale), Sediment = (float)(sediment * _scale),
            Roughness = (float)(Math.Clamp(_scale / _planet.Relief, 0, 1) *
                Math.Clamp(.13 * plateau + .74 * ridge + .20 * volcano + .26 * crater -
                    .47 * plain - .48 * ice - .32 * mature * wind, -.72, .52)),
            Sand = (float)(wind * plain),
            Scarp = (float)(relief * mobile * fault * (.48 * extension + .30 * compression) * strength),
            Temperature = (float)temperature, Liquid = liquid, Province = nearest, Downstream = -1,
            Runoff = liquid != SurfaceLiquid.None ? (float)(.55 + .45 * land) :
                (float)(ice * .13 + _geology.WindPotential * mature * Ramp(.002, .04, _geology.Inputs.VolatileFraction) * .11)
        };
    }

    private void BuildDrainage()
    {
        // Shared edge and corner IDs allow drops and flow accumulation across every face.
        var raw = _nodes.Select(n => n.Base + n.Delta).ToArray();
        var grades = new double[_nodes.Length];
        for (int face = 0; face < 6; face++)
        for (int y = 0; y < Side; y++)
        for (int x = 0; x < Side; x++)
        {
            int id = _faces[Index(face, x, y)];
            if (raw[id] <= _sea) continue;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if ((dx == 0 && dy == 0) || x + dx < 0 || x + dx >= Side || y + dy < 0 || y + dy >= Side)
                    continue;
                int next = _faces[Index(face, x + dx, y + dy)];
                double drop = raw[id] - raw[next];
                if (drop <= 0) continue;
                double grade = drop / (_nodes[next].Direction - _nodes[id].Direction).Length;
                if (grade <= grades[id]) continue;
                grades[id] = grade;
                _nodes[id].Downstream = next;
            }
        }

        var order = Enumerable.Range(0, raw.Length).ToArray();
        Array.Sort(order, (a, b) => raw[b].CompareTo(raw[a]));
        foreach (int id in order)
        {
            ref var node = ref _nodes[id];
            if (raw[id] > _sea) node.Accumulation += node.Runoff;
            if (node.Downstream >= 0) _nodes[node.Downstream].Accumulation += node.Accumulation;
        }

        // Resolve incision from sinks upstream to retain a downhill bed at graph nodes.
        for (int i = order.Length - 1; i >= 0; i--)
        {
            ref var node = ref _nodes[order[i]];
            if (node.Downstream < 0) continue;
            var next = _nodes[node.Downstream];
            double flow = Ramp(1.8, 22, node.Accumulation);
            double slope = grades[order[i]] / _planet.Radius;
            double deposition = flow * (1 - Ramp(.001, .016, slope)) * .028 * _scale;
            double depth = flow * (.026 + .11 * Ramp(.001, .035, slope) + .035 * node.Ice) * _scale / node.Strength;
            double incision = Math.Min(depth, Math.Max(0, node.Base + node.Delta - next.Base - next.Delta - .01));
            node.Erosion += (float)incision;
            node.Sediment += (float)deposition;
            node.Delta += (float)(deposition - incision);
            // Downstream deposition at a confluence can consume the original drop.
            node.Delta = Math.Max(node.Delta, MathF.BitIncrement(next.Base + next.Delta + .01f) - node.Base);
        }
    }

    private (Channel[] Channels, int[] CellChannels) BuildChannels()
    {
        var incident = new List<int>?[_nodes.Length];
        var channels = new List<Channel>();
        for (int id = 0; id < _nodes.Length; id++)
        {
            ref var node = ref _nodes[id];
            if (node.Downstream < 0) continue;
            var next = _nodes[node.Downstream];
            double ice = _refined ? Ramp(.22, .78, Math.Min(node.Ice, next.Ice)) * Ramp(1.3, 12, node.Accumulation) : 0;
            double lava = _refined ? Ramp(.63, .93, _geology.Activity) *
                Ramp(.036, .15, node.Volcano / _scale) * (node.Liquid == SurfaceLiquid.None ? 1 : .55) : 0;
            if (node.Accumulation < 3.2 && ice <= 0 && lava <= 0) continue;
            double flow = Ramp(3.2, 36, node.Accumulation);
            double width = .000035 + .00035 * Math.Sqrt(flow) + .00065 * ice + .00016 * lava;
            double depth = flow * (.015 + .035 * node.Ice + .023 * Ramp(.6, 1.45, node.Strength)) * _scale;
            // Hydrology.Shape carves active liquid rivers along the same meandering path as the mesh.
            if (Hydrology is not null && node.Accumulation >= 5.5 &&
                node.Liquid is SurfaceLiquid.Water or SurfaceLiquid.Methane)
                depth = 0;
            var axis = next.Direction - node.Direction;
            double slope = (node.Base + node.Delta - next.Base - next.Delta) / (axis.Length * _planet.Radius);
            double moraine = ice * (1 - Ramp(.003, .019, slope)) * _scale * .017;
            int channel = channels.Count;
            channels.Add(new(node.Direction, axis, 1 / axis.LengthSquared, 1 / (width * width), depth, ice, moraine, lava));
            (incident[id] ??= []).Add(channel);
            (incident[node.Downstream] ??= []).Add(channel);
        }

        // Corridors are much narrower than a cell. Any corridor intersecting a cell has
        // an endpoint on one of its corners. The shared corner IDs cover cube seams too.
        var cellChannels = new List<int>();
        int cell = 0;
        for (int face = 0; face < 6; face++)
        for (int y = 0; y < Divisions; y++)
        for (int x = 0; x < Divisions; x++)
        {
            int i = Index(face, x, y);
            _channelOffsets[cell++] = cellChannels.Count;
            Append(_faces[i]);
            Append(_faces[i + 1]);
            Append(_faces[i + Side]);
            Append(_faces[i + Side + 1]);
        }
        _channelOffsets[cell] = cellChannels.Count;
        return (channels.ToArray(), cellChannels.ToArray());

        void Append(int node)
        {
            if (incident[node] is not { } connections) return;
            int start = _channelOffsets[cell - 1];
            foreach (int channel in connections)
            {
                if (cellChannels.IndexOf(channel, start, cellChannels.Count - start) < 0)
                    cellChannels.Add(channel);
            }
        }
    }

    private double ChannelIncision(Double3 up, int cell)
    {
        double incision = 0, ridge = 0;
        for (int i = _channelOffsets[cell]; i < _channelOffsets[cell + 1]; i++)
        {
            var channel = _channels[_channelIds[i]];
            var offset = up - channel.Start;
            double t = Double3.Dot(offset, channel.Axis) * channel.InvLengthSquared;
            if (t <= 0 || t >= 1) continue;
            // Use the normalized chord to follow a great-circle arc even at the narrowest widths.
            var center = (channel.Start + channel.Axis * t).Unit;
            double crossSection = 1 - (up - center).LengthSquared * channel.InvWidthSquared;
            if (crossSection <= 0) continue;
            double envelope = 4 * t * (1 - t);
            double cut = channel.Depth * crossSection * crossSection * envelope;
            if (channel.Ice > 0)
            {
                // Wider flat floors and steep shoulders replace the pointier fluvial section.
                double trough = Ramp(0, .64, crossSection) * envelope;
                double cirque = (1 - Ramp(0, .22, Math.Abs(t - .24))) * Ramp(0, .6, crossSection);
                cut += _scale * .038 * channel.Ice * (trough + .50 * cirque);
                double terminal = Ramp(.69, .79, t) * (1 - Ramp(.80, .94, t));
                ridge = Math.Max(ridge, channel.Moraine * terminal * Ramp(0, .65, crossSection));
            }
            if (channel.Lava > 0)
            {
                double levee = Ramp(.20, .36, crossSection) * (1 - Ramp(.38, .62, crossSection));
                ridge = Math.Max(ridge, _scale * .013 * channel.Lava * envelope * levee);
                cut += _scale * .009 * channel.Lava * envelope * crossSection * crossSection;
            }
            incision = Math.Max(incision, cut);
        }
        return incision - ridge;
    }

    internal (double Delta, double Roughness) HeightAdjustment(Double3 up)
    {
        var (a, b, c, d, x, y, cell) = Cell(up);
        double delta = Mix(Mix(_nodes[a].Delta, _nodes[b].Delta, x), Mix(_nodes[c].Delta, _nodes[d].Delta, x), y);
        if (_refined)
        {
            double sand = Mix(Mix(_nodes[a].Sand, _nodes[b].Sand, x), Mix(_nodes[c].Sand, _nodes[d].Sand, x), y);
            double scarp = Mix(Mix(_nodes[a].Scarp, _nodes[b].Scarp, x), Mix(_nodes[c].Scarp, _nodes[d].Scarp, x), y);
            delta += LocalRelief(up, sand, scarp);
        }
        return (delta - ChannelIncision(up, cell),
            Mix(Mix(_nodes[a].Roughness, _nodes[b].Roughness, x), Mix(_nodes[c].Roughness, _nodes[d].Roughness, x), y));
    }

    private double LocalRelief(Double3 up, double sand, double scarp)
    {
        double height = 0;
        if (sand > .065)
        {
            double meters = _planet.Radius;
            var windAxis = _geology.Inputs.Locked ? Double3.XAxis : new Double3(.22, .97, -.11);
            double drift = Double3.Dot(up, windAxis) * meters / 145;
            double warp = Noise.Value(up * (meters / 980), _planet.Seed + 489);
            double dunes = Math.Sin(Math.Tau * (drift + warp * .7));
            height += Math.Min(22, _scale * .006) * Ramp(.065, .5, sand) *
                (dunes * (.54 + .35 * dunes) - .17);
        }
        if (scarp > .095)
        {
            double strata = Noise.Value(up * (_planet.Radius / 2450), _planet.Seed + 514);
            double terrace = Math.Floor(strata * 3);
            double step = (terrace + Ramp(.48, .68, strata * 3 - terrace)) / 3;
            height += Math.Min(55, _scale * .017) * Ramp(.095, .48, scarp) * step;
        }
        return height;
    }

    internal GeomorphologySample Inspect(Double3 up)
    {
        var (a, b, c, d, x, y, cell) = Cell(up);
        var node = _nodes[y < .5 ? x < .5 ? a : b : x < .5 ? c : d];
        var direction = node.Downstream < 0 ? default : (_nodes[node.Downstream].Direction - node.Direction).Unit;
        double height = _planet.Height(up);
        double step = Math.Clamp(_planet.Radius / 1000, 2, 50);
        var tangent = Double3.Cross(up, Math.Abs(up.Y) > .9 ? Double3.XAxis : Double3.YAxis).Unit;
        var across = Double3.Cross(up, tangent);
        double left = HeightAt(-tangent), right = HeightAt(tangent), down = HeightAt(-across), north = HeightAt(across);
        double slopeX = (right - left) / (2 * step), slopeY = (north - down) / (2 * step);
        double incision = ChannelIncision(up, cell);
        return new(_planet.BaseHeight(up), height, node.Uplift, node.Ridges, node.Strength, node.Volcano, node.Impact,
            node.Ice, node.Wind, node.Erosion + Math.Max(0, incision), node.Sediment + Math.Max(0, -incision), node.Accumulation, node.Temperature, node.Liquid,
            node.Province, node.Downstream, direction, Math.Sqrt(slopeX * slopeX + slopeY * slopeY),
            (left + right + down + north - 4 * height) / (step * step));

        double HeightAt(Double3 offset) => _planet.Height((up + offset * (step / _planet.Radius)).Unit);
    }

    internal IEnumerable<(Double3 Start, Double3 End, SurfaceLiquid Liquid, double Flow, double Ice)> RunoffSegments()
    {
        foreach (var node in _nodes)
        {
            if (node.Downstream < 0 || node.Accumulation < 3.2) continue;
            yield return (node.Direction, _nodes[node.Downstream].Direction, node.Liquid, node.Accumulation, node.Ice);
        }
    }

    internal double InspectChannelIncision(Double3 up) => ChannelIncision(up, Cell(up).Id);

    internal IEnumerable<(double From, double To, double Flow, double NextFlow, bool CrossesFace)> DrainageEdges()
    {
        foreach (var node in _nodes)
        {
            if (node.Downstream < 0) continue;
            var next = _nodes[node.Downstream];
            yield return (node.Base + node.Delta, next.Base + next.Delta, node.Accumulation, next.Accumulation,
                CubeSphere.Project(node.Direction).Face != CubeSphere.Project(next.Direction).Face);
        }
    }

    private (int A, int B, int C, int D, double X, double Y, int Id) Cell(Double3 up)
    {
        var (face, a, b) = CubeSphere.Project(up);
        double u = (a + 1) * (.5 * Divisions), v = (b + 1) * (.5 * Divisions);
        int x = Math.Min(Divisions - 1, (int)u), y = Math.Min(Divisions - 1, (int)v);
        int i = Index(face, x, y);
        return (_faces[i], _faces[i + 1], _faces[i + Side], _faces[i + Side + 1], u - x, v - y, (face * Divisions + y) * Divisions + x);
    }

    private Double3 SeedDirection(int i, int channel, int count)
    {
        double y = 2 * (i + .1 + .8 * Roll(i, channel)) / count - 1;
        double angle = i * 2.399963229728653 + Roll(0, channel + 9) * Math.Tau + .7 * Roll(i, channel + 1);
        double radius = Math.Sqrt(1 - y * y);
        return new(radius * Math.Cos(angle), y, radius * Math.Sin(angle));
    }

    private double Roll(int i, int channel) => Noise.Hash(i, channel, 0, _planet.Seed);
    private static int Index(int face, int x, int y) => face * FaceSize + y * Side + x;
    private static double Mix(double a, double b, double t) => a + (b - a) * t;
    private static double Ramp(double a, double b, double value)
    {
        double t = Math.Clamp((value - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
