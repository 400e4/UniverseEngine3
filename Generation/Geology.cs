namespace Universe.Generation;

public enum SurfaceLiquid { None, Water, Methane, Lava }
public enum LiquidLandform { Sea, Lake, River, Cascade, Local }
public readonly record struct PlanetLiquid(SurfaceLiquid Species, double Radius, LiquidLandform Landform);
public readonly record struct LiquidReservoirId(SurfaceLiquid Species, LiquidLandform Landform, int Feature);
public readonly record struct LiquidReservoir(LiquidReservoirId Id, PlanetLiquid Liquid);
public enum CrustRegime { Stable, StagnantLid, Mobile, Volcanic, Icy }

public readonly record struct GeologyInputs(double AgeGyr, double VolatileFraction, double CoreDensity,
    double Temperature, double RotationSeconds, bool Locked, double TidalHeatFlux)
{
    internal static GeologyInputs For(ulong seed, PlanetClass? type, Atmosphere air)
    {
        double volatiles = type switch
        {
            PlanetClass.Ice or PlanetClass.Ocean => .12,
            PlanetClass.Terran => .035,
            PlanetClass.Rocky => .012,
            PlanetClass.SteamWorld => .02,
            _ => .001
        };
        double core = type == PlanetClass.Iron ? 7800 : type == PlanetClass.Ice ? 3000 : 5000;
        return new(.35 + 8 * Noise.Hash(13, 59, 31, seed), volatiles, core,
            air.ReferenceTemperature > 0 ? air.ReferenceTemperature : 220, 86400, false, 0);
    }
}

public readonly record struct TerrainGeology(GeologyInputs Inputs, CrustRegime Regime, double Activity,
    double Resistance, double Gravity, double Pressure, double WindPotential, double ImpactPreservation,
    double MethaneFraction)
{
    internal static TerrainGeology Create(GeologyInputs inputs, PlanetClass? type, Atmosphere air, double gravity)
    {
        double cooling = 1 / (1 + inputs.AgeGyr * .65);
        double activity = Math.Clamp(.12 + .7 * cooling + .75 * inputs.TidalHeatFlux / (1 + inputs.TidalHeatFlux)
            + (type == PlanetClass.Lava ? .52 : 0), 0, 1);
        double strength = Math.Clamp(.63 + (inputs.CoreDensity - 3000) / 6000, .45, 1.4);
        double shielding = air.ReferencePressure / (Math.Max(gravity, .1) * 2700);
        double preservation = Math.Clamp(inputs.AgeGyr / (1 + inputs.AgeGyr) *
            (1 - .8 * activity) / (1 + shielding), 0, 1);
        double wind = air.ReferencePressure == 0 ? 0 :
            Math.Clamp(air.ReferenceDensity / (.6 + air.ReferenceDensity), 0, 1);
        var regime = inputs.VolatileFraction > .025 && inputs.Temperature < 235 && activity < .69 ? CrustRegime.Icy
            : activity >= .69 ? CrustRegime.Volcanic
            : activity < .23 ? CrustRegime.Stable
            : inputs.VolatileFraction >= .015 && inputs.Temperature > 235 ? CrustRegime.Mobile
            : CrustRegime.StagnantLid;
        return new(inputs, regime, activity, strength, gravity, air.ReferencePressure, wind, preservation,
            air.Gases.Where(g => g.Species == Gas.CH4).Sum(g => g.MoleFraction));
    }

    internal double Temperature(Double3 up, double elevation, double continentality) =>
        Inputs.Temperature + 16 * (.4 - up.Y * up.Y) - Math.Max(0, elevation) * .003 +
        (Inputs.Locked ? up.X * (15 + 58 / (1 + Pressure / 22000)) : 0) - continentality * 3;

    internal SurfaceLiquid Liquid(double temperature)
    {
        // Saturation pressure from a constant latent heat approximation. Inventory is a bulk proxy.
        if (Inputs.VolatileFraction >= .018 && MethaneFraction >= .008 && temperature is >= 90.67 and < 155 &&
            Pressure >= 11696 * Math.Exp(986 * (1 / 90.67 - 1 / temperature)))
            return SurfaceLiquid.Methane;
        if (Inputs.VolatileFraction >= .006 && temperature is >= 273.16 and < 460 &&
            Pressure >= 612 * Math.Exp(5200 * (1 / 273.16 - 1 / temperature)))
            return SurfaceLiquid.Water;
        return SurfaceLiquid.None;
    }
}

public readonly record struct GeomorphologySample(double BaseElevation, double Elevation, double Uplift,
    double Ridges, double Resistance, double Volcanism, double Impact, double Glaciation, double Wind,
    double Erosion, double Sediment, double Accumulation, double Temperature, SurfaceLiquid Liquid,
    int Province, int Downstream, Double3 DrainageDirection, double Slope, double Curvature);

