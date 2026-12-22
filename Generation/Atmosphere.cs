using System.Collections.Immutable;
using System.Numerics;

namespace Universe.Generation;

public enum AtmosphereReference { Earth, Mars, Venus, Titan, Jupiter, Neptune }
public enum Gas { N2, O2, Ar, CO2, H2O, H2, He, CH4, SO2 }
public enum Aerosol { None, MineralDust, OrganicHaze, VolcanicAsh, TemperateAerosol }
public enum Condensate { None, Water, WaterIce, CarbonDioxideIce, SulfuricAcid, Methane, MethaneIce, AmmoniaIce, Silicate }

public readonly record struct GasFraction(Gas Species, double MoleFraction);
public readonly record struct AerosolLayer(Aerosol Species, float OpticalDepth, float ScaleHeightRatio);
public readonly record struct CloudLayer(Condensate Species, float BasePressureFraction, float TopPressureFraction,
    float Coverage, float MassPath, float ParticleRadiusMicrometres, bool Banded = false)
{
    // Large-particle visible extinction efficiency approaches two. Ice is represented by equivalent spheres.
    public float OpticalDepth => Species == Condensate.None ? 0 :
        1.5e6f * MassPath / (MaterialDensity * ParticleRadiusMicrometres);

    private float MaterialDensity => Species switch
    {
        Condensate.Water => 1000,
        Condensate.WaterIce => 920,
        Condensate.CarbonDioxideIce => 1560,
        Condensate.SulfuricAcid => 1650,
        Condensate.Methane => 450,
        Condensate.MethaneIce => 520,
        Condensate.AmmoniaIce => 820,
        Condensate.Silicate => 3200,
        _ => 1
    };
}

public sealed record Atmosphere(double ReferencePressure, double ReferenceTemperature,
    ImmutableArray<GasFraction> Gases, AerosolLayer Aerosols, CloudLayer LowCloud, CloudLayer HighCloud, ulong WeatherSeed)
{
    public static Atmosphere Vacuum { get; } = new(0, 0, [], default, default, default, 0);
    private const double GasConstant = 8.314462618;
    private const double Avogadro = 6.02214076e23;

    public double MolarMass => Gases.Sum(g => g.MoleFraction * Properties(g.Species).Mass) * .001;
    public double ReferenceDensity => ReferencePressure == 0 ? 0 : ReferencePressure * MolarMass / (GasConstant * ReferenceTemperature);
    public double? ColumnTemperature { get; init; }
    public double ScaleHeight(double gravity) => ReferencePressure == 0 ? 0 :
        GasConstant * (ColumnTemperature ?? ReferenceTemperature) / (MolarMass * gravity);
    public double ColumnMass(double gravity) => ReferencePressure / gravity;

    // Broad visible wavelength samples (680, 550, and 440 nm). Absorption uses effective band cross sections.
    public (Vector3 Rayleigh, Vector3 Absorption) VerticalGasOptics(double gravity)
    {
        if (ReferencePressure == 0) return default;
        // Columns beyond this bound are already opaque in the model's visible bands.
        double columnInCrossSectionUnits = Math.Min(1e8,ColumnMass(gravity) / MolarMass * Avogadro * 1e-31);
        float scatter = 0;
        Vector3 absorption = default;
        foreach (var gas in Gases)
        {
            var properties = Properties(gas.Species);
            scatter += (float)(gas.MoleFraction * properties.Rayleigh * columnInCrossSectionUnits);
            absorption += properties.Absorption * (float)(gas.MoleFraction * columnInCrossSectionUnits);
        }
        return (new Vector3(.428f, 1, 2.44f) * scatter, absorption);
    }

    private static (double Mass, double Rayleigh, Vector3 Absorption) Properties(Gas gas) => gas switch
    {
        Gas.N2 => (28.0134, 4.64, default),
        Gas.O2 => (31.9988, 4.00, default),
        Gas.Ar => (39.948, 4.08, default),
        Gas.CO2 => (44.0095, 11.7, default),
        Gas.H2O => (18.0153, 2.55, new(.30f,.04f,0)),
        Gas.H2 => (2.01588, .83, default),
        Gas.He => (4.00260, .057, default),
        Gas.CH4 => (16.0425, 10.5, new(85,9,.25f)),
        Gas.SO2 => (64.066, 23, default),
        _ => throw new ArgumentOutOfRangeException(nameof(gas))
    };

    internal static Atmosphere Generate(PlanetClass type, ulong seed, AtmosphereReference? reference,
        BodyAtmosphere? physical = null)
    {
        ulong weather = Noise.Mix(seed ^ 0xd5a33c6f02ce3981UL);
        if (type == PlanetClass.Airless || physical is { IsPresent: false }) return Vacuum;
        double pressure = Noise.Hash(0,0,0,weather);
        double warmth = Noise.Hash(1,0,0,weather);
        float moisture = (float)Noise.Hash(2,0,0,weather);
        if (reference is { } analog) return Reference(analog, weather);

        return type switch
        {
            PlanetClass.Iron when physical is null && pressure < .65 => Vacuum,
            PlanetClass.Iron => Dry(Spread(2,150), 205 + 90*warmth, .003f),
            PlanetClass.Rocky when pressure < .38 => Dry(Spread(180,4200), 190 + 42*warmth, .15f + .40f*moisture),
            PlanetClass.Rocky => Temperate(Spread(20_000,140_000), 251 + 45*warmth, .16f + .38f*moisture),
            PlanetClass.Desert => Dry(Spread(300,85_000), 207 + 95*warmth, .09f + .72f*moisture),
            PlanetClass.Terran => Temperate(Spread(62_000,170_000), 272 + 33*warmth, .36f + .35f*moisture),
            PlanetClass.Ocean => Temperate(Spread(70_000,205_000), 280 + 27*warmth, .57f + .28f*moisture),
            PlanetClass.Ice when physical is null && pressure < .18 => Vacuum,
            PlanetClass.Ice when (physical?.ReferenceTemperatureKelvin ?? (warmth < .45 ? 95 : 165)) < 120 =>
                Titan(Spread(12_000,155_000), Temp(87 + 11*warmth), .25f + 1.2f*moisture, weather),
            PlanetClass.Ice => Dry(Spread(180,18_000), 165 + 52*warmth, .02f + .08f*moisture),
            PlanetClass.Carbon => Titan(Spread(28_000,240_000), 89 + 12*warmth, .4f + 2*moisture, weather),
            PlanetClass.Lava => Make(Spread(3500,440_000), Temp(620 + 600*warmth),
                Mix((Gas.CO2,.64),(Gas.N2,.26),(Gas.SO2,.10)), weather, new(Aerosol.VolcanicAsh,.3f + 2*moisture,.42f)),
            PlanetClass.SteamWorld => Steam(Spread(230_000,9_200_000),Temp(480 + 245*warmth),moisture,weather),
            PlanetClass.GasGiant => Giant(Temp(153 + 35*warmth), .001 + .003*moisture, .85f + .14f*moisture, weather, Condensate.AmmoniaIce),
            PlanetClass.IceGiant => Giant(Temp(66 + 18*warmth), .014 + .027*moisture, .76f + .22f*moisture, weather, Condensate.MethaneIce),
            PlanetClass.SubNeptune => Giant(145 + 100*warmth, .009 + .023*moisture, .62f + .34f*moisture, weather, Condensate.WaterIce),
            PlanetClass.HotJupiter => Giant(Temp(1120 + 450*warmth), .00001, .62f + .31f*moisture, weather, Condensate.Silicate),
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };

        double Spread(double min, double max) => physical?.ReferencePressurePascals ?? min * Math.Pow(max / min, pressure);
        double Temp(double fallback) => physical?.ReferenceTemperatureKelvin ?? fallback;
        Atmosphere Dry(double p, double temperature, float dust)
        {
            temperature = Temp(temperature);
            double vapor = Math.Min(.0002,.28*WaterSaturation(temperature)/p);
            var cloud = CondensationLayer(p,temperature,vapor,55,WaterSaturation,273.16,
                Condensate.Water,Condensate.WaterIce,.08f + .23f*moisture,.008f,3,.12f,.62f);
            return Make(p, temperature, Mix((Gas.CO2,.935 + .033*moisture-vapor),
                (Gas.N2,.045 - .023*moisture),(Gas.Ar,.020 - .010*moisture),(Gas.H2O,vapor)), weather,
                new(Aerosol.MineralDust,dust,.60f),low: cloud);
        }
        Atmosphere Temperate(double p, double temperature, float coverage)
        {
            temperature = Temp(temperature);
            double vapor = Math.Min(.055, (.46 + .38*moisture) * WaterSaturation(temperature) / p);
            return Make(p, temperature, Mix((Gas.N2,.781*(1-vapor)),(Gas.O2,.209*(1-vapor)),(Gas.Ar,.01*(1-vapor)),(Gas.H2O,vapor)),
                weather, new(Aerosol.TemperateAerosol,.018f + .035f*(1-moisture),.19f),
                WaterCloud(p, temperature, vapor, coverage, .06f + .10f*moisture),
                new(Condensate.WaterIce,.41f,.28f,coverage*.40f,.019f,22));
        }
    }

    private static Atmosphere Reference(AtmosphereReference reference, ulong weather) => reference switch
    {
        AtmosphereReference.Earth => Make(101325,288, Mix((Gas.N2,.775),(Gas.O2,.208),(Gas.Ar,.009),(Gas.H2O,.0076),(Gas.CO2,.0004)),
            weather, new(Aerosol.TemperateAerosol,.025f,.19f), WaterCloud(101325,288,.0076,.59f,.11f),
            new(Condensate.WaterIce,.41f,.28f,.23f,.025f,23)),
        AtmosphereReference.Mars => Make(690,210, Mix((Gas.CO2,.953),(Gas.N2,.027),(Gas.Ar,.0198),(Gas.H2O,.0002)), weather,
            new(Aerosol.MineralDust,.38f,.72f), new(Condensate.WaterIce,.44f,.24f,.09f,.002f,3),
            new(Condensate.CarbonDioxideIce,.035f,.012f,.03f,.0005f,2)),
        AtmosphereReference.Venus => Make(9_200_000,735, Mix((Gas.CO2,.965),(Gas.N2,.035)), weather, low:
            new(Condensate.SulfuricAcid,.012f,.003f,1,.047f,1), high: new(Condensate.SulfuricAcid,.003f,.0015f,1,.010f,.85f))
            with { ColumnTemperature = 520 },
        AtmosphereReference.Titan => Make(146700,94,Mix((Gas.N2,.95),(Gas.CH4,.05)),weather,
            new(Aerosol.OrganicHaze,3.2f,1.5f), new(Condensate.Methane,.69f,.36f,.23f,.034f,10)),
        AtmosphereReference.Jupiter => Giant(165,.0023,.98f,weather,Condensate.AmmoniaIce),
        AtmosphereReference.Neptune => Giant(72,.025,.87f,weather,Condensate.MethaneIce),
        _ => throw new ArgumentOutOfRangeException(nameof(reference))
    };

    private static Atmosphere Titan(double p, double t, float haze, ulong weather)
    {
        double methane = Math.Min(.05,.6*MethaneSaturation(t)/p);
        var cloud = CondensationLayer(p,t,methane,23,MethaneSaturation,90.69,
            Condensate.Methane,Condensate.MethaneIce,.23f,.034f,10,.28f,.60f);
        return Make(p,t,Mix((Gas.N2,1-methane),(Gas.CH4,methane)),weather,new(Aerosol.OrganicHaze,haze,1.5f),cloud);
    }

    private static Atmosphere Steam(double p, double t, float moisture, ulong weather)
    {
        double vapor = .83 + .14*moisture;
        while (t < 647.096 && vapor*p > SteamSaturation(t)*.88) t += 3;
        var cloud = CondensationLayer(p,t,vapor,105,SteamSaturation,273.16,
            Condensate.Water,Condensate.WaterIce,.89f,.6f+moisture,12,.017f,.31f);
        return Make(p,t,Mix((Gas.H2O,vapor),(Gas.CO2,1-vapor)),weather,low: cloud) with { ColumnTemperature = .77*t };
    }

    private static Atmosphere Giant(double t, double methane, float coverage, ulong weather, Condensate species) => Make(100_000,t,
        Mix((Gas.H2,.86-methane),(Gas.He,.14),(Gas.CH4,methane)), weather,
        new(species == Condensate.Silicate ? Aerosol.None : Aerosol.OrganicHaze,
            species == Condensate.Silicate ? 0 : .105f,.76f),
        new(species,.97f,.43f,coverage,.46f,18,true), new(species,.36f,.19f,.22f,.04f,10,true));

    private static CloudLayer WaterCloud(double pressure, double temperature, double vapor, float coverage, float mass) =>
        CondensationLayer(pressure,temperature,vapor,42,WaterSaturation,273.16,
            Condensate.Water,Condensate.WaterIce,coverage,mass,12,.54f,.79f);

    private static CloudLayer CondensationLayer(double pressure, double surfaceTemperature, double vapor, double lapse,
        Func<double,double> saturationPressure, double freezingTemperature, Condensate liquid, Condensate ice,
        float coverage, float mass, float radius, float minimumPressureFraction, float cloudTopRatio)
    {
        for (float fraction = .99f; fraction >= minimumPressureFraction; fraction *= .97f)
        {
            double temperature = surfaceTemperature + lapse*Math.Log(fraction);
            if (vapor*pressure*fraction < saturationPressure(temperature)) continue;
            return new(temperature < freezingTemperature ? ice : liquid,fraction,fraction*cloudTopRatio,coverage,mass,radius);
        }
        return default;
    }

    private static double WaterSaturation(double kelvin)
    {
        double celsius = kelvin - 273.15;
        // Magnus approximations for vapor over liquid water and over ice.
        return celsius >= 0 ? 610.94*Math.Exp(17.625*celsius/(243.04+celsius)) :
            610.94*Math.Exp(22.587*celsius/(273.86+celsius));
    }

    private static double SteamSaturation(double kelvin)
    {
        // IAPWS saturation-pressure correlation for ordinary water.
        const double criticalTemperature = 647.096;
        if (kelvin >= criticalTemperature) return double.PositiveInfinity;
        if (kelvin < 273.16) return WaterSaturation(kelvin);
        double tau = 1-kelvin/criticalTemperature;
        return 22_064_000*Math.Exp(criticalTemperature/kelvin*(-7.85951783*tau + 1.84408259*Math.Pow(tau,1.5)
            - 11.7866497*Math.Pow(tau,3) + 22.6807411*Math.Pow(tau,3.5)
            - 15.9618719*Math.Pow(tau,4) + 1.80122502*Math.Pow(tau,7.5)));
    }

    private static double MethaneSaturation(double kelvin) => 11_696 * Math.Exp(
        (kelvin >= 90.69 ? 8200 : 9700)/GasConstant * (1.0/90.69-1.0/kelvin));

    private static ImmutableArray<GasFraction> Mix(params (Gas Gas, double Fraction)[] components) =>
        [..components.OrderByDescending(c => c.Fraction).Select(c => new GasFraction(c.Gas,c.Fraction))];

    private static Atmosphere Make(double p, double temperature, ImmutableArray<GasFraction> gases, ulong weather,
        AerosolLayer aerosols = default, CloudLayer low = default, CloudLayer high = default) =>
        new(p,temperature,gases,aerosols,low,high,weather);
}
