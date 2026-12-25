namespace Universe.Generation;

internal sealed class Geomorphology
{
    internal readonly record struct LandformPreview(Double3 Center, double RadiusMetres, double HeightMetres);
    internal const int Divisions = 64;
    private const int Side = Divisions + 1;
    private const int FaceSize = Side * Side;
    private readonly Node[] _nodes;
    private readonly int[] _faces = new int[6 * FaceSize];
    private readonly Planet _planet;
    private readonly double _scale;
    private readonly TerrainGeology _geology;

    private readonly record struct Province(Double3 Center, Double3 Motion, double Level, double Strength);
    private readonly record struct Impact(Double3 Center, double WidthSquared, double Depth, double Age);
    private readonly record struct Landform(Double3 Center, double RadiusMetres, double HeightMetres, double CalderaMetres);
    private readonly Landform[] _cones;
    private readonly Landform[] _mesas;

    internal LandformPreview? LargestVolcano
    {
        get
        {
            if (_cones.Length == 0) return null;
            var cone = _cones.MaxBy(item => item.HeightMetres);
            return new(cone.Center, cone.RadiusMetres, cone.HeightMetres);
        }
    }

    private struct Node
    {
        public Double3 Direction;
        public float Base, Delta, Uplift, Ridges, Strength, Volcano, Impact, Ice, Wind, Erosion, Sediment;
        public float Temperature, Roughness, Sand, Scarp;
        public float Meso, Micro, Fluvial;
        public ushort ConeMask;
        public SurfaceLiquid Liquid;
        public int Province;
        public GeologicalProvinceFamily ProvinceFamily;
    }

    internal Geomorphology(Planet planet, TerrainGeology geology, double weight)
    {
        _planet = planet;
        _scale = planet.Relief * weight;
        _geology = geology;
        var provinces = Enumerable.Range(0, 15).Select(i => new Province(SeedDirection(i, 271, 15),
            new(2 * Roll(i, 281) - 1, 2 * Roll(i, 282) - 1, 2 * Roll(i, 283) - 1),
            Roll(i, 272) * 2 - 1, Math.Clamp(geology.Resistance * (.68 + .62 * Roll(i, 273)), .35, 1.5))).ToArray();
        var impacts = Enumerable.Range(0, 62).Select(i =>
        {
            double width = (.032 + .21 * Math.Pow(Roll(i, 294), 4)) *
                Math.Clamp(Math.Pow(9.81 / planet.Gravity, .13), .7, 1.47);
            return new Impact(SeedDirection(i, 292, 62), width * width, .36 + width * 1.8, Roll(i, 295));
        }).ToArray();
        double scale = Math.Clamp(Math.Sqrt(planet.Radius / 6_371_000), .08, 8);
        double support = Math.Clamp(Math.Pow(9.81 * geology.Resistance / Math.Max(.05, planet.Gravity), .43), .43, 1.9);
        double coneChance = Math.Clamp(.08 + .72 * geology.Activity * geology.Activity +
            .16 * geology.Profile.TidalHeating + (planet.Class == PlanetClass.Lava ? .16 : 0), 0, .92);
        _cones = planet.TerrainVersion >= Planet.LandscapeTerrainVersion
            ? Enumerable.Range(0, 13).Where(i => Roll(i, 701) < coneChance).Select(i =>
        {
            double radius = Math.Min(planet.Radius * .035,
                Math.Max(planet.Radius * .001, (18_000 + 24_000 * Roll(i, 702)) * scale));
            double height = Math.Min(planet.Radius * .01,
                (2_200 + 5_500 * Roll(i, 703)) * scale * support * geology.Activity);
            return new Landform(SeedDirection(i, 700, 13), radius, height,
                height * (.08 + .20 * Roll(i, 704)));
        }).ToArray() : [];
        double mesaChance = Math.Clamp(.10 + .30 * geology.WindPotential +
            .28 * geology.Profile.SedimentAvailability + .14 * geology.Profile.HistoricalWater +
            (planet.Class == PlanetClass.Desert ? .20 : 0), 0, .78);
        _mesas = planet.TerrainVersion >= Planet.LandscapeTerrainVersion
            ? Enumerable.Range(0, 17).Where(i => Roll(i, 711) < mesaChance).Select(i =>
        {
            double radius = Math.Min(planet.Radius * .16,
                Math.Max(planet.Radius * .045, (220_000 + 330_000 * Roll(i, 712)) * scale));
            double height = (180 + 820 * Roll(i, 713)) * scale * support;
            return new Landform(SeedDirection(i, 710, 17), radius, height, 0);
        }).ToArray() : [];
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
        const double nodeSearchMargin = .055;
        for (int nodeIndex = 0; nodeIndex < _nodes.Length; nodeIndex++)
        {
            ushort coneMask = 0;
            for (int coneIndex = 0; coneIndex < _cones.Length; coneIndex++)
            {
                var cone = _cones[coneIndex];
                double searchRadius = cone.RadiusMetres / planet.Radius + nodeSearchMargin;
                if ((_nodes[nodeIndex].Direction - cone.Center).LengthSquared < searchRadius * searchRadius)
                    coneMask |= (ushort)(1 << coneIndex);
            }
            _nodes[nodeIndex].ConeMask = coneMask;
        }
    }

    private Node BuildNode(Double3 up, Province[] provinces, Impact[] impacts)
    {
        var seed = _planet.Seed;
        var earlyEpoch = _geology.History[0];
        var middleEpoch = _geology.History[1];
        double ancientVolcanism = earlyEpoch.DominantFamily == GeologicalProvinceFamily.Volcanic
            ? earlyEpoch.Intensity : 0;
        double ancientImpact = earlyEpoch.DominantFamily == GeologicalProvinceFamily.Impact
            ? earlyEpoch.Intensity : 0;
        double wetEpoch = middleEpoch.DominantFamily == GeologicalProvinceFamily.FluvialResidual
            ? middleEpoch.Intensity : 0;
        double sedimentEpoch = middleEpoch.DominantFamily == GeologicalProvinceFamily.Sedimentary
            ? middleEpoch.Intensity : 0;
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
        if (_planet.Class == PlanetClass.Terran) ridge *= 1.24;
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
            (.12 + relief * (.49 * vent - .34 * Ramp(.71, .96, vent))) *
            (.88 + .24 * ancientVolcanism) * (_planet.Class == PlanetClass.Lava ? 1.55 : 1);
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
        crater *= _geology.ImpactPreservation * Math.Clamp(support, .6, 1.4) *
            (.90 + .20 * ancientImpact) * (_planet.Class == PlanetClass.Airless ? 1.45 : 1);
        double erosion = (ridge + Math.Max(0, uplift)) * (.14 + .32 * mature) / strength *
            Math.Clamp(wind + ice + (liquid != SurfaceLiquid.None ? .65 : 0), 0, 1);
        double glacial = ice * (.13 * plain + .16 * (Noise.Value(query * 17, seed + 358) - ridge));
        double glacialValley = 0;
        if (_planet.Class == PlanetClass.Ice && ice > .08)
        {
            double valleyWarp = Noise.Value(query * 5, seed + 359) * .04;
            var valleyDomain = query * (_planet.Radius / 320_000) +
                new Double3(valleyWarp, -valleyWarp * .7, valleyWarp * .4) * (_planet.Radius / 320_000);
            double valley = 1 - Ramp(.035, .22, Math.Abs(Noise.Value(valleyDomain, seed + 360)));
            glacialValley = valley * ice * Ramp(-.25, .35, land) * Math.Min(_scale * .16, 900);
        }
        double channelWarp = Noise.Value(query * 4, seed + 632) * .075;
        var channelDomain = query * (_planet.Radius / 520_000) +
            new Double3(channelWarp, -channelWarp * .61, channelWarp * .37) * (_planet.Radius / 520_000);
        double mainChannels = 1 - Ramp(.035, .24, Math.Abs(Noise.Value(channelDomain, seed + 631)));
        double tributaries = 1 - Ramp(.025, .14,
            Math.Abs(Noise.Value(query * (_planet.Radius / 175_000) +
                new Double3(-channelWarp, channelWarp * .43, channelWarp * .77) * (_planet.Radius / 175_000),
                seed + 633)));
        double drainage = Math.Clamp(Math.Max(mainChannels, tributaries * .48), 0, 1);
        double transport = Math.Clamp(.35 + .65 * (Math.Max(0, uplift) + ridge), .35, 1) / strength;
        double fluvialPotential = Math.Max(_geology.Profile.FluvialErosion, wetEpoch * .65);
        double fluvial = fluvialPotential * plain * drainage * transport *
            Math.Min(_scale * .028, 145);
        double meso = (.42 * plateau + .68 * ridge + .54 * volcano - .26 * plain) *
            Ramp(.015, .75, _scale / Math.Max(1, _planet.Relief));
        double micro = (.22 * ridge + .18 * volcano + .16 * extension - .12 * plain) *
            (1 - .35 * mature);
        double rotation = Math.Clamp(86400 / Math.Max(3600, _geology.Inputs.RotationSeconds), .1, 3);
        double jet = (_geology.Inputs.Locked ? up.X : up.Y) * (6 + 6 * rotation) + warp * 2.2;
        double duneWarp = Noise.Value(query * 13, seed + 640) * 1.6;
        double duneStrength = _planet.Class == PlanetClass.Desert ? .24 : .095;
        double dunes = wind * plain * duneStrength * Math.Sin(jet * Math.Tau + duneWarp);
        double sediment = plain * (.08 * wind + .09 * mature + .10 * sedimentEpoch);
        double delta = (uplift + ridge + volcano + crater + glacial + dunes + sediment) * _scale -
            erosion * _scale - fluvial * .72 - glacialValley;
        double mesaWeight = 0, mesaTarget = delta;
        foreach (var mesa in _mesas)
        {
            double distance = Math.Sqrt((up - mesa.Center).LengthSquared) * _planet.Radius / mesa.RadiusMetres;
            double mask = 1 - Ramp(.72, 1, distance);
            if (mask <= mesaWeight) continue;
            mesaWeight = mask;
            mesaTarget = _planet.BaseHeight(mesa.Center, regionalOnly: true) + mesa.HeightMetres - baseHeight;
        }
        delta = Mix(delta, mesaTarget, mesaWeight);
        GeologicalProvinceFamily provinceFamily;
        if (ice > .55) provinceFamily = GeologicalProvinceFamily.Cryogenic;
        else if (Math.Abs(crater) > .16 && crater < 0 && _geology.Profile.ImpactRetention > .35)
            provinceFamily = GeologicalProvinceFamily.Impact;
        else if (volcano > .12) provinceFamily = GeologicalProvinceFamily.Volcanic;
        else if (ridge > .10 && mobile * compression > extension)
            provinceFamily = GeologicalProvinceFamily.Orogenic;
        else if (fault * extension > .18)
            provinceFamily = GeologicalProvinceFamily.Extensional;
        else if (dunes > .006) provinceFamily = GeologicalProvinceFamily.Aeolian;
        else if (sediment > .04) provinceFamily = GeologicalProvinceFamily.Sedimentary;
        else if (liquid == SurfaceLiquid.None && _geology.Profile.HistoricalWater > .30 &&
            plain > .18) provinceFamily = GeologicalProvinceFamily.FluvialResidual;
        else provinceFamily = GeologicalProvinceFamily.Craton;
        return new()
        {
            Direction = up, Base = (float)baseHeight, Delta = (float)delta, Uplift = (float)(uplift * _scale),
            Ridges = (float)(ridge * _scale), Strength = (float)strength, Volcano = (float)(volcano * _scale),
            Impact = (float)(crater * _scale), Ice = (float)ice, Wind = (float)wind,
            Erosion = (float)(erosion * _scale), Sediment = (float)(sediment * _scale),
            Meso = (float)(meso * _scale), Micro = (float)(micro * _scale),
            Fluvial = (float)fluvial,
            Roughness = (float)(Math.Clamp(_scale / _planet.Relief, 0, 1) *
                Math.Clamp(.13 * plateau + .74 * ridge + .20 * volcano + .26 * crater -
                    .47 * plain - .48 * ice - .32 * mature * wind, -.72, .52)),
            Sand = (float)(wind * plain),
            Scarp = (float)(relief * mobile * fault * (.48 * extension + .30 * compression) * strength),
            Temperature = (float)temperature, Liquid = liquid, Province = nearest,
            ProvinceFamily = provinceFamily
        };
    }

    internal (double Delta, double Roughness) HeightAdjustment(Double3 up)
    {
        var (a, b, c, d, x, y) = Cell(up);
        double delta = Mix(Mix(_nodes[a].Delta, _nodes[b].Delta, x), Mix(_nodes[c].Delta, _nodes[d].Delta, x), y);
        double sand = Mix(Mix(_nodes[a].Sand, _nodes[b].Sand, x), Mix(_nodes[c].Sand, _nodes[d].Sand, x), y);
        double scarp = Mix(Mix(_nodes[a].Scarp, _nodes[b].Scarp, x), Mix(_nodes[c].Scarp, _nodes[d].Scarp, x), y);
        double meso = Mix(Mix(_nodes[a].Meso, _nodes[b].Meso, x), Mix(_nodes[c].Meso, _nodes[d].Meso, x), y);
        double micro = Mix(Mix(_nodes[a].Micro, _nodes[b].Micro, x), Mix(_nodes[c].Micro, _nodes[d].Micro, x), y);
        double fluvial = Mix(Mix(_nodes[a].Fluvial, _nodes[b].Fluvial, x), Mix(_nodes[c].Fluvial, _nodes[d].Fluvial, x), y);
        ushort coneMask = (ushort)(_nodes[a].ConeMask | _nodes[b].ConeMask | _nodes[c].ConeMask | _nodes[d].ConeMask);
        return (delta + VolcanicRelief(up, coneMask) + LocalRelief(up, sand, scarp, meso, micro, fluvial),
            Mix(Mix(_nodes[a].Roughness, _nodes[b].Roughness, x), Mix(_nodes[c].Roughness, _nodes[d].Roughness, x), y));
    }

    private double VolcanicRelief(Double3 up, ushort candidateMask = ushort.MaxValue)
    {
        // Landscape-scale cones can be narrower than a province node, so evaluate
        // them at the query direction rather than letting interpolation erase them.
        double height = 0;
        for (int coneIndex = 0; coneIndex < _cones.Length; coneIndex++)
        {
            if ((candidateMask & (1 << coneIndex)) == 0) continue;
            var cone = _cones[coneIndex];
            double angularRadius = cone.RadiusMetres / _planet.Radius;
            double distanceSquared = (up - cone.Center).LengthSquared;
            if (distanceSquared >= angularRadius * angularRadius) continue;
            double distance = Math.Sqrt(distanceSquared) / angularRadius;
            double flank = distance < .88 ? 1 - distance : .12 * (1 - Ramp(.88, 1, distance));
            double caldera = 1 - Ramp(.02, .24, distance);
            double rimDistance = Math.Abs(distance - .27) / .075;
            double calderaRim = Math.Exp(-rimDistance * rimDistance);
            height += cone.HeightMetres * flank - cone.CalderaMetres * caldera +
                cone.CalderaMetres * .34 * calderaRim;
        }
        return height;
    }

    internal double VolcanicReliefAt(Double3 direction) => VolcanicRelief(direction.Unit);

    private double LocalRelief(Double3 up, double sand, double scarp, double meso, double micro, double fluvial)
    {
        double height = 0;
        if (meso != 0)
        {
            double warp = Noise.Value(up * (_planet.Radius / 12_000), _planet.Seed + 607);
            double ridges = 1 - Math.Abs(Noise.Value(up * (_planet.Radius / 2_600), _planet.Seed + 608));
            double contribution = meso * (.52 * warp + .48 * (ridges - .5));
            height += Math.Clamp(contribution, -180, 180);
        }
        if (micro != 0)
        {
            double grain = Noise.Value(up * (_planet.Radius / 180), _planet.Seed + 617);
            double fine = Noise.Value(up * (_planet.Radius / 52), _planet.Seed + 619);
            double contribution = micro * (.67 * grain + .33 * fine);
            height += Math.Clamp(contribution, -12, 12);
        }
        if (fluvial > 0)
        {
            double channelWarp = Noise.Value(up * 5, _planet.Seed + 634) * .045;
            var channelDomain = up * (_planet.Radius / 1150) +
                new Double3(channelWarp, -channelWarp * .61, channelWarp * .37) * (_planet.Radius / 1150);
            double channel = Math.Abs(Noise.Value(channelDomain, _planet.Seed + 635));
            double profile = 1 - Ramp(.02, .16, channel);
            height -= Math.Min(18, fluvial * profile * .12);
        }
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
        var (a, b, c, d, x, y) = Cell(up);
        var node = _nodes[y < .5 ? x < .5 ? a : b : x < .5 ? c : d];
        double height = _planet.Height(up);
        double step = Math.Clamp(_planet.Radius / 1000, 2, 50);
        var tangent = Double3.Cross(up, Math.Abs(up.Y) > .9 ? Double3.XAxis : Double3.YAxis).Unit;
        var across = Double3.Cross(up, tangent);
        double left = HeightAt(-tangent), right = HeightAt(tangent), down = HeightAt(-across), north = HeightAt(across);
        double slopeX = (right - left) / (2 * step), slopeY = (north - down) / (2 * step);
        return new(_planet.BaseHeight(up), height, node.Uplift, node.Ridges, node.Strength, node.Volcano, node.Impact,
            node.Ice, node.Wind, node.Erosion, node.Sediment, node.Temperature, node.Liquid,
            node.Province, Math.Sqrt(slopeX * slopeX + slopeY * slopeY),
            (left + right + down + north - 4 * height) / (step * step), node.ProvinceFamily,
            node.Meso, node.Micro, node.Fluvial);

        double HeightAt(Double3 offset) => _planet.Height((up + offset * (step / _planet.Radius)).Unit);
    }

    internal EnvironmentalTerrain EnvironmentAt(Double3 up)
    {
        var (a, b, c, d, x, y) = Cell(up);
        double Blend(float one, float two, float three, float four) => Mix(Mix(one, two, x), Mix(three, four, x), y);
        var nearest = _nodes[y < .5 ? x < .5 ? a : b : x < .5 ? c : d];
        return new(_planet.Height(up), Blend(_nodes[a].Uplift,_nodes[b].Uplift,_nodes[c].Uplift,_nodes[d].Uplift),
            Blend(_nodes[a].Sediment,_nodes[b].Sediment,_nodes[c].Sediment,_nodes[d].Sediment),
            Blend(_nodes[a].Temperature,_nodes[b].Temperature,_nodes[c].Temperature,_nodes[d].Temperature), nearest.Liquid,
            Blend(_nodes[a].Roughness,_nodes[b].Roughness,_nodes[c].Roughness,_nodes[d].Roughness));
    }

    internal GeologicalProvinceFamily ProvinceFamilyAt(Double3 up)
    {
        var (a, b, c, d, x, y) = Cell(up);
        var node = _nodes[y < .5 ? x < .5 ? a : b : x < .5 ? c : d];
        return node.ProvinceFamily;
    }

    private (int A, int B, int C, int D, double X, double Y) Cell(Double3 up)
    {
        var (face, a, b) = CubeSphere.Project(up);
        double u = (a + 1) * (.5 * Divisions), v = (b + 1) * (.5 * Divisions);
        int x = Math.Min(Divisions - 1, (int)u), y = Math.Min(Divisions - 1, (int)v);
        int i = Index(face, x, y);
        return (_faces[i], _faces[i + 1], _faces[i + Side], _faces[i + Side + 1], u - x, v - y);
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
