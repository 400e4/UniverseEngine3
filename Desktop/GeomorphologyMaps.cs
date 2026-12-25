using System.Numerics;
using System.Text;
using Universe.Generation;

internal static class GeomorphologyMaps
{
    public static void Write(Planet body, string folder)
    {
        if (!body.Geology.HasValue)
            throw new ArgumentException("Geomorphology maps require a solid world with a radius above 8,192 m.");

        const int width = 768, height = 384;
        var samples = new GeomorphologySample[width * height];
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
            }
        }

        double relief = body.Relief;
        (string Name, Func<GeomorphologySample, Vector3> Color)[] layers =
        [
            ("base-elevation", s => Signed(s.BaseElevation, relief)),
            ("final-elevation", s => Signed(s.Elevation, relief)),
            ("provinces", s => Palette(s.Province)),
            ("province-families", s => ProvinceFamilyPalette(s.ProvinceFamily)),
            ("uplift", s => Signed(s.Uplift, relief * .38)),
            ("fluvial-relief", s => Tone(s.FluvialRelief / (relief * .18))),
            ("meso-relief", s => Signed(s.MesoRelief, relief * .22)),
            ("micro-relief", s => Signed(s.MicroRelief, relief * .075)),
            ("activity", s => Tone(body.Geology.Value.Activity * (.20 + .8 * Math.Clamp(
                (Math.Abs(s.Uplift) + s.Volcanism) / (relief * .4), 0, 1)))),
            ("resistance", s => Tone((s.Resistance - .35) / 1.15)),
            ("ridges", s => Tone(s.Ridges / (relief * .42))),
            ("slope", s => Tone(Math.Atan(s.Slope) / (.25 * Math.PI))),
            ("curvature", s => Signed(s.Curvature, .014)),
            ("erosion", s => Tone(s.Erosion / (relief * .13))),
            ("sediment", s => Tone(s.Sediment / (relief * .14))),
            ("glaciation", s => Tone(s.Glaciation)),
            ("volcanism", s => Signed(s.Volcanism, relief * .24)),
            ("impact", s => Signed(s.Impact, relief * .3))
        ];
        var environmental = new EnvironmentalSample[width * height];
        for (int y = 0; y < height; y++)
        {
            double latitude = Math.PI * (.5 - (y + .5) / height);
            var (sinLat, cosLat) = Math.SinCos(latitude);
            for (int x = 0; x < width; x++)
            {
                double longitude = Math.Tau * ((x + .5) / width - .5);
                var (sinLon, cosLon) = Math.SinCos(longitude);
                environmental[y * width + x] = PlanetEnvironment.Sample(body,
                    new(cosLat * cosLon, sinLat, cosLat * sinLon));
            }
        }
        (string Name, Func<EnvironmentalSample, Vector3> Color)[] environmentLayers =
        [
            ("environment-temperature", e => e.TemperatureKelvin < 180 ? new(.28f,.42f,.92f) :
                e.TemperatureKelvin < 240 ? new(.42f,.76f,.88f) : e.TemperatureKelvin < 273 ? new(.47f,.67f,.39f) :
                e.TemperatureKelvin < 315 ? new(.91f,.72f,.32f) : new(.88f,.32f,.16f)),
            ("environment-solar-exposure", e => new((float)e.SolarExposure)),
            ("environment-atmosphere-o2-co2-ch4", e => new((float)e.OxygenFraction,
                (float)e.CarbonDioxideFraction, (float)e.MethaneFraction)),
            ("environment-moisture", e => new((float)e.Moisture)),
            ("environment-suitability", e => new((float)e.BiologicalSuitability)),
            ("environment-vegetation", e => new((float)e.VegetationSuitability)),
            ("environment-rock", e => new((float)e.RockSuitability)),
            ("environment-ice", e => new((float)e.IceCoveragePotential)),
            ("environment-fertility", e => new((float)e.SoilFertility)),
            ("environment-material-rock-soil-ice", e => e.SurfaceMaterialWeights),
            ("environment-biome-blend", e =>
            {
                Vector3 color = Vector3.Zero;
                foreach (var biome in BiomeCatalog.Primary)
                    color += BiomeCatalog.Get(biome).Palette * (float)e.Weight(biome);
                return color;
            }),
            ("environment-biome", e => e.PrimaryBiome switch
            {
                BiomeId.TemperatePlain => new(.72f,.66f,.30f), BiomeId.Forest => new(.12f,.46f,.16f),
                BiomeId.DryGrasslands => new(.70f,.60f,.27f), BiomeId.AridDesert => new(.87f,.48f,.18f),
                BiomeId.Dryland => new(.82f,.52f,.22f), BiomeId.RockyHighlands => new(.51f,.46f,.40f),
                BiomeId.Alpine or BiomeId.AlpineTerrain => new(.48f,.45f,.42f),
                BiomeId.FrozenPlains => new(.60f,.72f,.79f), BiomeId.PolarIce or BiomeId.Frozen => new(.84f,.90f,.96f),
                BiomeId.Volcanic => new(.64f,.16f,.06f), BiomeId.AlienBiological => new(.22f,.39f,.54f),
                _ => new(.29f,.30f,.32f)
            })
        ];
        Directory.CreateDirectory(folder);
        foreach (var (name, color) in environmentLayers)
            WriteEnvironmentalLayer(name, i => color(environmental[i]));
        foreach (var (name, color) in layers)
            WriteLayer(name, i => color(samples[i]));
        Console.WriteLine($"Wrote {layers.Length + environmentLayers.Length} geomorphology and environment maps to {Path.GetFullPath(folder)}");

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

        void WriteEnvironmentalLayer(string name, Func<int, Vector3> color)
        {
            using var stream = File.Create(Path.Combine(folder, name + ".ppm"));
            stream.Write(Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n"));
            var row = new byte[width * 3];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    var rgb = Vector3.Clamp(color(y * width + x), Vector3.Zero, Vector3.One);
                    row[x * 3] = (byte)(rgb.X * 255); row[x * 3 + 1] = (byte)(rgb.Y * 255); row[x * 3 + 2] = (byte)(rgb.Z * 255);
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

    private static Vector3 ProvinceFamilyPalette(GeologicalProvinceFamily family) => family switch
    {
        GeologicalProvinceFamily.Craton => new(.48f, .48f, .50f),
        GeologicalProvinceFamily.Orogenic => new(.78f, .38f, .20f),
        GeologicalProvinceFamily.Volcanic => new(.95f, .18f, .10f),
        GeologicalProvinceFamily.Impact => new(.58f, .65f, .76f),
        GeologicalProvinceFamily.Extensional => new(.78f, .58f, .20f),
        GeologicalProvinceFamily.Aeolian => new(.96f, .78f, .35f),
        GeologicalProvinceFamily.Cryogenic => new(.55f, .82f, .95f),
        GeologicalProvinceFamily.FluvialResidual => new(.28f, .55f, .78f),
        GeologicalProvinceFamily.Sedimentary => new(.72f, .66f, .43f),
        _ => Vector3.Zero
    };

}
