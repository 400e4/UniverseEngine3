using System.Numerics;

namespace Universe.Generation;

public enum BiomeId
{
    BarrenRock, TemperatePlain, Forest, Dryland, Alpine, Frozen,
    DryGrasslands, AridDesert, RockyHighlands, AlpineTerrain, FrozenPlains,
    PolarIce, Volcanic, AlienBiological
}

public enum EnvironmentalView
{
    Default, Temperature, Moisture, Elevation, Slope, GeologicalComposition,
    BiologicalSuitability, PrimaryBiome, BiomeBlend, VegetationSuitability, RockSuitability
}

public readonly record struct BiomeDefinition(BiomeId Id, double TemperatureCenter, double TemperatureWidth,
    double MoistureCenter, double MoistureWidth, double MinimumPressure, bool RequiresBiology,
    Vector3 Palette, Vector3 MaterialWeights, double VegetationDensity, double RockDensity,
    double ObjectScaleVariation, double TransitionWidth);

public static class BiomeCatalog
{
    private static readonly BiomeDefinition[] Definitions =
    [
        new(BiomeId.BarrenRock, 300, 180, .30, .70, 0, false, new(.43f,.39f,.25f), new(.85f,.12f,.03f), 0, .85, .32, .18),
        new(BiomeId.TemperatePlain, 292, 48, .52, .34, 8_000, true, new(.58f,.56f,.28f), new(.28f,.64f,.08f), .48, .30, .24, .14),
        new(BiomeId.Forest, 286, 38, .64, .23, 18_000, true, new(.11f,.34f,.13f), new(.16f,.80f,.04f), .86, .16, .30, .16),
        new(BiomeId.Dryland, 305, 62, .28, .34, 0, false, new(.79f,.53f,.24f), new(.65f,.33f,.02f), .10, .65, .38, .18),
        new(BiomeId.Alpine, 255, 100, .42, .48, 0, false, new(.46f,.43f,.38f), new(.78f,.14f,.08f), .08, .76, .42, .14),
        new(BiomeId.Frozen, 205, 90, .54, .52, 0, false, new(.77f,.83f,.89f), new(.20f,.15f,.65f), .04, .56, .26, .16),
        new(BiomeId.DryGrasslands, 303, 58, .37, .25, 8_000, true, new(.70f,.60f,.27f), new(.38f,.57f,.05f), .24, .36, .34, .16),
        new(BiomeId.AridDesert, 315, 72, .12, .20, 0, false, new(.87f,.48f,.18f), new(.88f,.10f,.02f), .01, .92, .48, .14),
        new(BiomeId.RockyHighlands, 272, 115, .38, .42, 0, false, new(.51f,.46f,.40f), new(.90f,.09f,.01f), .05, .84, .42, .13),
        new(BiomeId.AlpineTerrain, 245, 85, .46, .45, 0, false, new(.48f,.45f,.42f), new(.80f,.12f,.08f), .03, .88, .44, .12),
        new(BiomeId.FrozenPlains, 245, 72, .52, .44, 0, false, new(.60f,.72f,.79f), new(.30f,.20f,.50f), .02, .55, .22, .15),
        new(BiomeId.PolarIce, 175, 70, .50, .50, 0, false, new(.84f,.90f,.96f), new(.08f,.02f,.90f), 0, .66, .12, .12),
        new(BiomeId.Volcanic, 850, 500, .10, .55, 0, false, new(.62f,.16f,.075f), new(.94f,.05f,.01f), 0, .95, .50, .12),
        new(BiomeId.AlienBiological, 205, 95, .62, .35, 12_000, true, new(.23f,.40f,.49f), new(.18f,.79f,.03f), .52, .25, .34, .20)
    ];

    private static readonly BiomeId[] PrimaryIds =
    [BiomeId.BarrenRock, BiomeId.TemperatePlain, BiomeId.Forest, BiomeId.DryGrasslands,
     BiomeId.AridDesert, BiomeId.RockyHighlands, BiomeId.AlpineTerrain, BiomeId.FrozenPlains,
     BiomeId.PolarIce, BiomeId.Volcanic, BiomeId.AlienBiological];

    public static ReadOnlySpan<BiomeDefinition> All => Definitions;
    public static BiomeDefinition Get(BiomeId id) => Definitions[(int)id];
    internal static ReadOnlySpan<BiomeId> Primary => PrimaryIds;
}

/// <summary>Deterministic surface conditions with normalized continuous biome contributions.</summary>
public readonly record struct EnvironmentalSample(double TemperatureKelvin, double Moisture,
    double Elevation, double Slope, double BiologicalSuitability, BiomeId PrimaryBiome,
    double BarrenWeight, double PlainsWeight, double ForestWeight, double DryGrasslandsWeight,
    double AridDesertWeight, double RockyHighlandsWeight, double AlpineTerrainWeight,
    double FrozenPlainsWeight, double PolarIceWeight, double VolcanicWeight, double AlienWeight)
{
    public double PressurePascals { get; init; }
    public double OxygenFraction { get; init; }
    public double CarbonDioxideFraction { get; init; }
    public double MethaneFraction { get; init; }
    public double WaterVapourFraction { get; init; }
    public double SolarExposure { get; init; }
    public double SurfaceRoughness { get; init; }
    public double GeologicalActivity { get; init; }
    public double SoilFertility { get; init; }
    public double IceCoveragePotential { get; init; }
    public Vector3 SurfaceMaterialWeights { get; init; }
    public double ObjectScaleVariation { get; init; }
    public double DrylandWeight => DryGrasslandsWeight + AridDesertWeight;
    public double AlpineWeight => RockyHighlandsWeight + AlpineTerrainWeight;
    public double FrozenWeight => FrozenPlainsWeight + PolarIceWeight;
    public double VegetationSuitability => BiologicalSuitability * Math.Clamp(
        Weight(BiomeId.TemperatePlain) * BiomeCatalog.Get(BiomeId.TemperatePlain).VegetationDensity +
        Weight(BiomeId.Forest) * BiomeCatalog.Get(BiomeId.Forest).VegetationDensity +
        Weight(BiomeId.DryGrasslands) * BiomeCatalog.Get(BiomeId.DryGrasslands).VegetationDensity +
        Weight(BiomeId.AlienBiological) * BiomeCatalog.Get(BiomeId.AlienBiological).VegetationDensity, 0, 1) *
        Math.Clamp(Moisture * 1.15, .15, 1);
    public double RockSuitability => Math.Clamp(
        Weight(BiomeId.BarrenRock) * BiomeCatalog.Get(BiomeId.BarrenRock).RockDensity +
        Weight(BiomeId.RockyHighlands) * BiomeCatalog.Get(BiomeId.RockyHighlands).RockDensity +
        Weight(BiomeId.AlpineTerrain) * BiomeCatalog.Get(BiomeId.AlpineTerrain).RockDensity +
        Weight(BiomeId.Volcanic) * BiomeCatalog.Get(BiomeId.Volcanic).RockDensity, 0, 1);
    public double Weight(BiomeId biome) => biome switch
    {
        BiomeId.BarrenRock => BarrenWeight, BiomeId.TemperatePlain => PlainsWeight,
        BiomeId.Forest => ForestWeight, BiomeId.Dryland => DrylandWeight,
        BiomeId.Alpine => AlpineWeight, BiomeId.Frozen => FrozenWeight,
        BiomeId.DryGrasslands => DryGrasslandsWeight, BiomeId.AridDesert => AridDesertWeight,
        BiomeId.RockyHighlands => RockyHighlandsWeight, BiomeId.AlpineTerrain => AlpineTerrainWeight,
        BiomeId.FrozenPlains => FrozenPlainsWeight, BiomeId.PolarIce => PolarIceWeight,
        BiomeId.Volcanic => VolcanicWeight, BiomeId.AlienBiological => AlienWeight, _ => 0
    };
}

public static class PlanetEnvironment
{
    public static EnvironmentalSample Sample(Planet planet, Double3 direction)
    {
        var up = direction.Unit;
        var terrain = planet.EnvironmentalTerrainAt(up);
        double elevation = terrain?.Elevation ?? planet.Height(up);
        var atmosphere = planet.Profile.Air;
        double referenceTemperature = planet.Profile.Air.ReferenceTemperature;
        double terrainTemperature = terrain?.Temperature ?? referenceTemperature;
        double regionalClimate = Noise.Value(up * 1.55, planet.Seed + 0x510e527f);
        double pressure = atmosphere.ReferencePressure;
        double oxygen = 0, carbonDioxide = 0, methane = 0, waterVapour = 0;
        foreach (var gas in atmosphere.Gases)
        {
            switch (gas.Species)
            {
                case Gas.O2: oxygen += gas.MoleFraction; break;
                case Gas.CO2: carbonDioxide += gas.MoleFraction; break;
                case Gas.CH4: methane += gas.MoleFraction; break;
                case Gas.H2O: waterVapour += gas.MoleFraction; break;
            }
        }
        bool locked = planet.Geology?.Inputs.Locked ?? false;
        double solarExposure = locked ? Math.Clamp(.5 + up.X * .5, 0, 1) : Math.Clamp(.78 - .28 * Math.Abs(up.Y), 0, 1);
        double greenhouseProxy = Math.Clamp(carbonDioxide * 8 + methane * 18 + waterVapour * 2, 0, 14);
        double temperature = referenceTemperature + (terrainTemperature - referenceTemperature) * .62 + regionalClimate * 9 +
            (locked ? 0 : (solarExposure - .5) * 14) + greenhouseProxy;
        double sedimentMoisture = Math.Clamp((terrain?.Sediment ?? 0) / Math.Max(1, planet.Relief * .16), 0, 1);
        double volatileInventory = planet.Geology?.Inputs.VolatileFraction ?? (planet.Class switch
        {
            PlanetClass.Ocean or PlanetClass.Ice => .12,
            PlanetClass.Terran => .035,
            PlanetClass.Rocky => .012,
            PlanetClass.SteamWorld => .02,
            _ => .001
        });
        double waterInventory = Math.Clamp(volatileInventory / .04, 0, 1);
        double moisture = Math.Clamp(.08 + waterInventory * .22 + sedimentMoisture * .26 + regionalClimate * .34 +
            (terrain?.Liquid == SurfaceLiquid.Water ? .22 : 0) + Math.Clamp(waterVapour * .8, 0, .12) -
            Math.Max(0, temperature - 315) / 260, 0, 1);
        double surfaceRoughness = Math.Clamp(terrain?.Roughness ?? 0, 0, 1);
        double slope = surfaceRoughness * .32;
        double activity = planet.Geology?.Activity ?? (planet.Class == PlanetClass.Lava ? .95 : 0);
        double iceInventory = Math.Clamp(volatileInventory / .04, 0, 1);
        double iceCoverage = Math.Clamp((273.16 - temperature) / 95, 0, 1) * iceInventory * (1 - activity * .75);
        double gasSuitability = Math.Clamp((oxygen * 1.4 + waterVapour * .5 + methane * .6 + .04) / .30, .15, 1);
        double viability = planet.Profile.Solid && pressure >= 8_000 &&
            planet.Class is not (PlanetClass.Airless or PlanetClass.Lava or PlanetClass.Iron or PlanetClass.Carbon) ?
            Math.Clamp((1 - Math.Abs(temperature - 292) / 155) * Math.Clamp(pressure / 45_000, 0, 1) *
                Math.Clamp(moisture * 1.5, 0, 1) * Math.Clamp(1 - slope * 1.4, .15, 1) * gasSuitability, 0, 1) : 0;
        double soilFertility = Math.Clamp(sedimentMoisture * .34 + moisture * .24 +
            iceInventory * .08 + viability * .34, 0, 1) * (1 - activity * .32);

        Span<double> weights = stackalloc double[11];
        double upland = Math.Clamp((terrain?.Uplift ?? 0) / Math.Max(1, planet.Relief) * .72 + slope * .10, 0, 1);
        weights[0] = .08 + (1 - viability) * .42;
        weights[1] = viability * Fit(BiomeId.TemperatePlain);
        weights[2] = viability * Fit(BiomeId.Forest);
        // Evaluate one climate envelope per related family, then split it by
        // the continuous climate variable that distinguishes the sub-biomes.
        double dryland = Fit(BiomeId.Dryland);
        var dryDefinition = BiomeCatalog.Get(BiomeId.Dryland);
        double desertShare = SmoothStep((dryDefinition.MoistureCenter - moisture + .10) / .20);
        weights[3] = viability * dryland * (1 - desertShare);
        weights[4] = planet.Profile.Solid ? dryland * desertShare : 0;

        double alpine = upland * Fit(BiomeId.Alpine);
        var alpineDefinition = BiomeCatalog.Get(BiomeId.Alpine);
        double alpineShare = SmoothStep((alpineDefinition.TemperatureCenter + 25 - temperature) / 80);
        weights[5] = alpine * (1 - alpineShare);
        weights[6] = alpine * alpineShare;

        double frozen = Fit(BiomeId.Frozen);
        var frozenDefinition = BiomeCatalog.Get(BiomeId.Frozen);
        double polarShare = SmoothStep((frozenDefinition.TemperatureCenter - 15 - temperature) / 70);
        weights[7] = frozen * (1 - polarShare);
        weights[8] = frozen * polarShare;
        weights[9] = planet.Class == PlanetClass.Lava ? .45 + .45 * activity :
            activity > .75 && planet.Profile.Solid ? .12 * (activity - .75) / .25 : 0;
        weights[8] *= .2 + .8 * iceCoverage;
        weights[7] *= .35 + .65 * iceCoverage;
        weights[10] = viability > .05 && planet.Class is PlanetClass.Ice or PlanetClass.SteamWorld ?
            viability * Fit(BiomeId.AlienBiological) : 0;
        double total = 0;
        for (int i = 0; i < weights.Length; i++) { weights[i] = Math.Max(0, weights[i]); total += weights[i]; }
        total = Math.Max(total, 1e-9);
        double highest = -1;
        BiomeId primary = BiomeId.BarrenRock;
        var ids = BiomeCatalog.Primary;
        for (int i = 0; i < weights.Length; i++)
        {
            weights[i] /= total;
            if (weights[i] <= highest) continue;
            highest = weights[i];
            primary = ids[i];
        }
        Vector3 materialWeights = Vector3.Zero;
        double objectScaleVariation = 0;
        for (int i = 0; i < weights.Length; i++)
        {
            var definition = BiomeCatalog.Get(ids[i]);
            materialWeights += definition.MaterialWeights * (float)weights[i];
            objectScaleVariation += definition.ObjectScaleVariation * weights[i];
        }
        float materialTotal = materialWeights.X + materialWeights.Y + materialWeights.Z;
        materialWeights = materialTotal > 0 ? materialWeights / materialTotal : new(1, 0, 0);
        return new EnvironmentalSample(temperature, moisture, elevation, slope, viability, primary,
            weights[0], weights[1], weights[2], weights[3], weights[4], weights[5], weights[6],
            weights[7], weights[8], weights[9], weights[10])
        {
            PressurePascals = pressure,
            OxygenFraction = oxygen,
            CarbonDioxideFraction = carbonDioxide,
            MethaneFraction = methane,
            WaterVapourFraction = waterVapour,
            SolarExposure = solarExposure,
            SurfaceRoughness = surfaceRoughness,
            GeologicalActivity = activity,
            SoilFertility = soilFertility,
            IceCoveragePotential = iceCoverage,
            SurfaceMaterialWeights = materialWeights,
            ObjectScaleVariation = objectScaleVariation
        };

        static double SmoothStep(double value)
        {
            double x = Math.Clamp(value, 0, 1);
            return x * x * (3 - 2 * x);
        }

        double Fit(BiomeId id)
        {
            var definition = BiomeCatalog.Get(id);
            if (definition.RequiresBiology && viability <= 0) return 0;
            double temp = (temperature - definition.TemperatureCenter) /
                (definition.TemperatureWidth + definition.TransitionWidth * 60);
            double water = (moisture - definition.MoistureCenter) /
                (definition.MoistureWidth + definition.TransitionWidth * .25);
            double pressure = definition.MinimumPressure > 0 ?
                Math.Clamp(planet.Profile.Air.ReferencePressure / definition.MinimumPressure, 0, 1) : 1;
            return Math.Exp(-.5 * temp * temp - .5 * water * water) * pressure;
        }
    }
}
