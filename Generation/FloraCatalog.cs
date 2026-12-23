using System.Numerics;

namespace Universe.Generation;

public enum FloraMorphology { Conifer, BroadCanopy, Shrub, Fungus, Succulent }

/// <summary>Seed-stable reusable flora definitions for a planetary environmental catalog.</summary>
public readonly record struct FloraSpecies(ulong Id, FloraMorphology Morphology, double HeightScale,
    double CrownScale, int BranchLayers, Vector3 FoliageColor);

public static class FloraCatalog
{
    public static FloraSpecies Get(Planet planet, FloraMorphology morphology)
    {
        ulong seed = Noise.Mix(planet.Seed ^ (0x9e3779b97f4a7c15UL * ((ulong)morphology + 1)));
        double height = .72 + .62 * Noise.Hash((int)morphology, 1, 0, seed);
        double crown = .78 + .54 * Noise.Hash((int)morphology, 2, 0, seed);
        int layers = 2 + (int)(Noise.Hash((int)morphology, 3, 0, seed) * 4);
        Vector3 palette = morphology switch
        {
            FloraMorphology.Conifer => new(.12f,.34f,.16f),
            FloraMorphology.BroadCanopy => new(.17f,.46f,.19f),
            FloraMorphology.Shrub => new(.42f,.48f,.19f),
            FloraMorphology.Fungus => new(.62f,.34f,.56f),
            FloraMorphology.Succulent => new(.38f,.52f,.24f),
            _ => new(.2f,.4f,.18f)
        };
        var color = Vector3.Lerp(palette, new(.36f,.24f,.16f),
            (float)(Noise.Hash((int)morphology, 4, 0, seed) * .18));
        return new(seed, morphology, height, crown, layers, color);
    }

    public static FloraSpecies Select(Planet planet, EnvironmentalSample environment, double roll)
    {
        double forest = environment.Weight(BiomeId.Forest);
        double broad = Math.Max(.02, forest * (.35 + .65 * environment.Moisture));
        double conifer = Math.Max(.02, forest * (.30 + .55 * (1 - environment.TemperatureKelvin / 500)));
        double shrub = Math.Max(.02, environment.Weight(BiomeId.DryGrasslands) * .8 +
            environment.Weight(BiomeId.AridDesert) * .24 + environment.Weight(BiomeId.TemperatePlain) * .18);
        double fungus = Math.Max(.002, forest * environment.Moisture * .14);
        double succulent = environment.Weight(BiomeId.AridDesert) *
            Math.Clamp(environment.BiologicalSuitability, 0, 1) * .48;
        double total = broad + conifer + shrub + fungus + succulent;
        double pick = Math.Clamp(roll, 0, .999999) * total;
        return pick < broad ? Get(planet, FloraMorphology.BroadCanopy) :
            pick < broad + conifer ? Get(planet, FloraMorphology.Conifer) :
            pick < broad + conifer + shrub ? Get(planet, FloraMorphology.Shrub) :
            pick < broad + conifer + shrub + fungus ? Get(planet, FloraMorphology.Fungus) :
            Get(planet, FloraMorphology.Succulent);
    }
}
