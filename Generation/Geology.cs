namespace Universe.Generation;

public enum SurfaceLiquid { None, Water, Methane, Lava }
public enum LiquidLandform { Sea }
public readonly record struct PlanetLiquid(SurfaceLiquid Species, double Radius, LiquidLandform Landform);
public enum CrustRegime { Stable, StagnantLid, Mobile, Volcanic, Icy }

public enum GeologicalProvinceFamily
{
    Craton,
    Orogenic,
    Volcanic,
    Impact,
    Extensional,
    Aeolian,
    Cryogenic,
    FluvialResidual,
    Sedimentary
}

public enum GeologicalMaterialType
{
    Crust,
    Basalt,
    Granite,
    Sediment,
    Ice,
    Regolith,
    ImpactBreccia,
    Volcanic
}

public readonly record struct GeologicalEpoch(double EndAgeGyr, double Intensity,
    GeologicalProvinceFamily DominantFamily);
public readonly record struct GeologicalStratum(GeologicalMaterialType Material, double TopDepth,
    double BottomDepth, double Resistance);

public readonly record struct GeologicalProfile
{
    public GeologicalProfile(double crustalMobility, double internalActivity, double tidalHeating,
        double crustalStrength, double impactRetention, double surfaceRenewal,
        double historicalWater, double fluvialErosion, double aeolianErosion,
        double glacialErosion, double sedimentAvailability, double cryogenicActivity)
    {
        CrustalMobility = crustalMobility;
        InternalActivity = internalActivity;
        TidalHeating = tidalHeating;
        CrustalStrength = crustalStrength;
        ImpactRetention = impactRetention;
        SurfaceRenewal = surfaceRenewal;
        HistoricalWater = historicalWater;
        FluvialErosion = fluvialErosion;
        AeolianErosion = aeolianErosion;
        GlacialErosion = glacialErosion;
        SedimentAvailability = sedimentAvailability;
        CryogenicActivity = cryogenicActivity;
    }

    public double CrustalMobility { get; }
    public double InternalActivity { get; }
    public double TidalHeating { get; }
    public double CrustalStrength { get; }
    public double ImpactRetention { get; }
    public double SurfaceRenewal { get; }
    public double HistoricalWater { get; }
    public double FluvialErosion { get; }
    public double AeolianErosion { get; }
    public double GlacialErosion { get; }
    public double SedimentAvailability { get; }
    public double CryogenicActivity { get; }
}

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
    double MethaneFraction, GeologicalProfile Profile, GeologicalEpoch[] History)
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
        double methaneFraction = air.Gases.Where(g => g.Species == Gas.CH4).Sum(g => g.MoleFraction);
        double mobility = regime switch
        {
            CrustRegime.Mobile => Math.Clamp(.55 + activity * .45, 0, 1),
            CrustRegime.Volcanic => Math.Clamp(.70 + activity * .30, 0, 1),
            CrustRegime.Icy => .42,
            CrustRegime.StagnantLid => .25,
            _ => .12
        };
        double tidalHeating = Math.Clamp(inputs.TidalHeatFlux / (1 + inputs.TidalHeatFlux), 0, 1);
        double historicalWater = Math.Clamp(inputs.VolatileFraction / .035, 0, 1);
        double temperatureErosion = 1 - Math.Clamp(Math.Abs(inputs.Temperature - 288) / 300, 0, 1);
        double fluvial = historicalWater * temperatureErosion * Math.Clamp(air.ReferencePressure / 100_000, 0, 1);
        double glacial = Math.Clamp((1 - Ramp(235, 273, inputs.Temperature)) * (inputs.VolatileFraction / .04), 0, 1);
        double sediment = Math.Clamp(.20 * historicalWater + .35 * wind + .25 * mobility, 0, 1);
        double cryogenic = Math.Clamp((1 - Ramp(180, 273, inputs.Temperature)) *
            (inputs.VolatileFraction / .025), 0, 1);
        var profile = new GeologicalProfile(mobility, activity, tidalHeating, strength, preservation,
            activity, historicalWater, fluvial, wind, glacial, sediment, cryogenic);
        var earlyFamily = activity > .69 ? GeologicalProvinceFamily.Volcanic :
            historicalWater > .45 ? GeologicalProvinceFamily.Sedimentary :
            geologicalImpactPreset(inputs) ? GeologicalProvinceFamily.Impact :
            GeologicalProvinceFamily.Craton;
        var middleFamily = cryogenic > .55 ? GeologicalProvinceFamily.Cryogenic :
            historicalWater > .50 ? GeologicalProvinceFamily.FluvialResidual :
            mobility > .55 ? GeologicalProvinceFamily.Orogenic :
            GeologicalProvinceFamily.Sedimentary;
        var presentFamily = regime == CrustRegime.Icy ? GeologicalProvinceFamily.Cryogenic :
            wind > .35 ? GeologicalProvinceFamily.Aeolian :
            activity > .69 ? GeologicalProvinceFamily.Volcanic :
            mobility > .55 ? GeologicalProvinceFamily.Extensional :
            earlyFamily == GeologicalProvinceFamily.Impact ? GeologicalProvinceFamily.Impact :
            GeologicalProvinceFamily.Craton;
        var history = new[]
        {
            new GeologicalEpoch(inputs.AgeGyr * .75, Math.Clamp(activity + .20, 0, 1), earlyFamily),
            new GeologicalEpoch(inputs.AgeGyr * .45, Math.Clamp(.55 + historicalWater * .35, 0, 1), middleFamily),
            new GeologicalEpoch(0, Math.Clamp(activity * .55 + wind * .25 + cryogenic * .20, 0, 1), presentFamily)
        };
        return new(inputs, regime, activity, strength, gravity, air.ReferencePressure, wind, preservation,
            methaneFraction, profile, history);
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

    private static bool geologicalImpactPreset(GeologyInputs inputs) =>
        inputs.AgeGyr > 3 && inputs.TidalHeatFlux < .1 && inputs.VolatileFraction < .01;

    private static double Ramp(double a, double b, double value)
    {
        double t = Math.Clamp((value - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }
}

public readonly record struct GeomorphologySample(double BaseElevation, double Elevation, double Uplift,
    double Ridges, double Resistance, double Volcanism, double Impact, double Glaciation, double Wind,
    double Erosion, double Sediment, double Temperature, SurfaceLiquid Liquid, int Province,
    double Slope, double Curvature, GeologicalProvinceFamily ProvinceFamily,
    double MesoRelief, double MicroRelief, double FluvialRelief);

internal readonly record struct EnvironmentalTerrain(double Elevation, double Uplift, double Sediment,
    double Temperature, SurfaceLiquid Liquid, double Roughness);

