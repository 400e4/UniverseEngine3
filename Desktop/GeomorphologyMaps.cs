using System.Numerics;
using System.Text;
using Universe.Generation;

internal static class GeomorphologyMaps
{
    public static void Write(Planet body, string folder)
    {
        if (!body.Geology.HasValue)
            throw new ArgumentException("Geomorphology maps require a solid v5 world with a radius above 8,192 m.");

        const int width = 768, height = 384;
        var samples = new GeomorphologySample[width * height];
        var inland = new Vector3[width * height];
        for (int y = 0; y < height; y++)
        {
            double latitude = Math.PI * (.5 - (y + .5) / height);
            var (sinLat, cosLat) = Math.SinCos(latitude);
            for (int x = 0; x < width; x++)
            {
                double longitude = Math.Tau * ((x + .5) / width - .5);
                var (sinLon, cosLon) = Math.SinCos(longitude);
                var up = new Double3(cosLat * cosLon, sinLat, cosLat * sinLon);
                var sample = body.InspectGeomorphology(up)!.Value;
                samples[y * width + x] = sample;
                if (body.LiquidAt(up) is { Landform: LiquidLandform.Lake } lake &&
                    lake.Radius - body.Radius > sample.Elevation)
                    inland[y * width + x] = RiverColor(lake.Species, 75, 0);
            }
        }

        var runoff = new Vector3[width * height];
        foreach (var (start, end, liquid, flow, ice) in body.RunoffSegments())
        {
            var color = RiverColor(liquid, flow, ice);
            // Sample the same great-circle path as the channel field, including the longitude wrap.
            int steps = Math.Max(24, (int)((end - start).Length * width * 8));
            for (int i = 0; i <= steps; i++)
            {
                var up = Double3.Lerp(start, end, (double)i / steps).Unit;
                int x = (int)(width * (.5 + Math.Atan2(up.Z, up.X) / Math.Tau)) % width;
                int y = Math.Clamp((int)(height * (.5 - Math.Asin(Math.Clamp(up.Y, -1, 1)) / Math.PI)), 0, height - 1);
                runoff[y * width + x] = Vector3.Max(runoff[y * width + x], color);
            }
        }

        if (body.Hydrology is { } hydro)
        {
            foreach (var reach in hydro.Reaches)
            {
                var color = RiverColor(reach.Liquid, 90, 0) * .70f;
                for (int i = 0; i <= 96; i++)
                {
                    double t = i / 96d;
                    var up = reach.Center(t);
                    int x = (int)(width * (.5 + Math.Atan2(up.Z, up.X) / Math.Tau)) % width;
                    int y = Math.Clamp((int)(height * (.5 - Math.Asin(Math.Clamp(up.Y, -1, 1)) / Math.PI)), 0, height - 1);
                    inland[y * width + x] = Vector3.Max(inland[y * width + x],
                        reach.Cascade && i == 48 ? Vector3.One : color);
                }
            }
        }

        double relief = body.Relief;
        (string Name, Func<GeomorphologySample, Vector3> Color)[] layers =
        [
            ("base-elevation", s => Signed(s.BaseElevation, relief)),
            ("final-elevation", s => Signed(s.Elevation, relief)),
            ("provinces", s => Palette(s.Province)),
            ("uplift", s => Signed(s.Uplift, relief * .38)),
            ("activity", s => Tone(body.Geology.Value.Activity * (.20 + .8 * Math.Clamp(
                (Math.Abs(s.Uplift) + s.Volcanism) / (relief * .4), 0, 1)))),
            ("resistance", s => Tone((s.Resistance - .35) / 1.15)),
            ("ridges", s => Tone(s.Ridges / (relief * .42))),
            ("slope", s => Tone(Math.Atan(s.Slope) / (.25 * Math.PI))),
            ("curvature", s => Signed(s.Curvature, .014)),
            ("drainage-direction", s => s.Downstream < 0 ? Vector3.Zero :
                new Vector3(.5f) + .5f * s.DrainageDirection.Float),
            ("accumulation", s => Tone(Math.Log(1 + s.Accumulation) / Math.Log(180))),
            ("erosion", s => Tone(s.Erosion / (relief * .13))),
            ("sediment", s => Tone(s.Sediment / (relief * .14))),
            ("glaciation", s => Tone(s.Glaciation)),
            ("volcanism", s => Signed(s.Volcanism, relief * .24)),
            ("impact", s => Signed(s.Impact, relief * .3))
        ];
        Directory.CreateDirectory(folder);
        foreach (var (name, color) in layers)
            WriteLayer(name, i => color(samples[i]));
        WriteLayer("runoff", i => runoff[i]);
        if (body.TerrainVersion >= Planet.InlandTerrainVersion) WriteLayer("inland-liquid", i => inland[i]);
        int count = layers.Length + (body.TerrainVersion >= Planet.InlandTerrainVersion ? 2 : 1);
        Console.WriteLine($"Wrote {count} geomorphology maps to {Path.GetFullPath(folder)}");

        void WriteLayer(string name, Func<int, Vector3> color)
        {
            using var stream = File.Create(Path.Combine(folder, name + ".ppm"));
            stream.Write(Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n"));
            var row = new byte[width * 3];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    var rgb = Vector3.Clamp(color(y * width + x), Vector3.Zero, Vector3.One);
                    row[x * 3] = (byte)(rgb.X * 255);
                    row[x * 3 + 1] = (byte)(rgb.Y * 255);
                    row[x * 3 + 2] = (byte)(rgb.Z * 255);
                }
                stream.Write(row);
            }
        }
    }

    private static Vector3 Tone(double level) => new((float)level);

    private static Vector3 Signed(double value, double scale)
    {
        float weight = (float)Math.Clamp(value / scale, -1, 1);
        return Vector3.Lerp(new(.15f), weight < 0 ? new(.20f, .58f, .91f) : new(.97f, .68f, .32f), Math.Abs(weight));
    }

    private static Vector3 Palette(int province)
    {
        var (s, c) = Math.SinCos(province * 2.3999632297);
        return new(.53f + .28f * (float)s, .53f + .28f * (float)c, .75f - .18f * (float)(s * c));
    }

    private static Vector3 RiverColor(SurfaceLiquid liquid, double accumulation, double ice)
    {
        float flow = (float)Math.Clamp((Math.Log(1 + accumulation) - 1.1) / 3.7, .12, 1);
        return flow * (liquid switch
        {
            SurfaceLiquid.Water => new Vector3(.28f, .73f, 1),
            SurfaceLiquid.Methane => new Vector3(.96f, .71f, .31f),
            _ when ice > .15 => new Vector3(.81f, .93f, 1),
            _ => new Vector3(.63f, .48f, .37f)
        });
    }
}
