using System.Collections.Immutable;
using System.Globalization;

namespace Universe.Generation;

public readonly record struct GalacticCoordinates(long X, long Y, long Z)
{
    public override string ToString() => FormattableString.Invariant($"{X},{Y},{Z}");

    public static bool TryParse(string text, out GalacticCoordinates coordinates)
    {
        coordinates = default;
        var parts = text.AsSpan();
        int first = parts.IndexOf(',');
        if (first < 0) return false;
        int second = parts.LastIndexOf(',');
        if (second == first ||
            !long.TryParse(parts[..first], NumberStyles.Integer, CultureInfo.InvariantCulture, out long x) ||
            !long.TryParse(parts[(first + 1)..second], NumberStyles.Integer, CultureInfo.InvariantCulture, out long y) ||
            !long.TryParse(parts[(second + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out long z))
            return false;
        coordinates = new(x, y, z);
        return true;
    }
}

public readonly record struct StellarSystemLocation(GalacticCoordinates Coordinates, ulong GalaxySeed = 0)
{
    public ulong Seed
    {
        get
        {
            ulong hash = Noise.Mix(GalaxySeed ^ 0xa0761d6478bd642fUL);
            hash = Noise.Mix(hash ^ unchecked((ulong)Coordinates.X));
            hash = Noise.Mix(hash ^ unchecked((ulong)Coordinates.Y) ^ 0xe7037ed1a0b428dbUL);
            return Noise.Mix(hash ^ unchecked((ulong)Coordinates.Z) ^ 0x8ebc6af09c88c6e3UL);
        }
    }
}

public enum SpectralClass { O, B, A, F, G, K, M }
public enum PlanetFamily { Rocky, SuperEarth, GasGiant, IceGiant }
public enum AtmosphereKind { None, Secondary, Steam, HydrogenHelium }
public enum BeltComposition { Rocky, IceRich }

public readonly record struct StarProperties(SpectralClass SpectralClass, double MassSolar, double LuminositySolar,
    double TemperatureKelvin, double MetallicityFeH, double RadiusSolar, double AgeGyr)
{
    public double RotationPeriodSeconds => 86400 * (SpectralClass switch
    {
        SpectralClass.O or SpectralClass.B or SpectralClass.A => 3,
        SpectralClass.F => 11,
        _ => Math.Clamp(25 * Math.Sqrt(AgeGyr / 4.6) * (SpectralClass == SpectralClass.M ? 1.3 : 1), 2, 80)
    });
}

public readonly record struct ThermalZones(double SublimationRadiusAu, double HabitableInnerAu, double HabitableOuterAu,
    double FrostLineAu)
{
    public bool ContainsHabitableOrbit(KeplerianOrbit orbit) =>
        orbit.PeriapsisMetres >= HabitableInnerAu * StellarUnits.AstronomicalUnitMetres &&
        orbit.ApoapsisMetres <= HabitableOuterAu * StellarUnits.AstronomicalUnitMetres;
}

// A null parent denotes the star. All orbital distances use metres, including moons.
public readonly record struct KeplerianOrbit(uint? ParentBody, double SemiMajorAxisMetres, double Eccentricity,
    double PeriodSeconds, double InclinationRadians, double AscendingNodeRadians,
    double ArgumentOfPeriapsisRadians, double MeanAnomalyAtEpochRadians)
{
    public double SemiMajorAxisAu => SemiMajorAxisMetres / StellarUnits.AstronomicalUnitMetres;
    public double PeriapsisMetres => SemiMajorAxisMetres * (1 - Eccentricity);
    public double ApoapsisMetres => SemiMajorAxisMetres * (1 + Eccentricity);

    // Right-handed coordinates with Y normal to the reference plane.
    public Double3 PositionAtEccentricAnomaly(double anomalyRadians)
    {
        var (sinNode, cosNode) = Math.SinCos(AscendingNodeRadians);
        var (sinInclination, cosInclination) = Math.SinCos(InclinationRadians);
        var (sinPeriapsis, cosPeriapsis) = Math.SinCos(ArgumentOfPeriapsisRadians);
        var node = new Double3(cosNode, 0, -sinNode);
        var across = new Double3(-sinNode * cosInclination, sinInclination, -cosNode * cosInclination);
        var periapsis = node * cosPeriapsis + across * sinPeriapsis;
        var transverse = across * cosPeriapsis - node * sinPeriapsis;
        var (sinAnomaly, cosAnomaly) = Math.SinCos(anomalyRadians);
        return (periapsis * (cosAnomaly - Eccentricity) +
            transverse * (Math.Sqrt(1 - Eccentricity * Eccentricity) * sinAnomaly)) * SemiMajorAxisMetres;
    }

    public Double3 PositionAtTime(double secondsSinceEpoch)
    {
        double fraction = Math.IEEERemainder(secondsSinceEpoch, PeriodSeconds) / PeriodSeconds;
        double mean = Math.IEEERemainder(MeanAnomalyAtEpochRadians + Math.Tau * fraction, Math.Tau);
        double anomaly = mean;
        if (Eccentricity < .8)
        {
            for (int i = 0; i < 12; i++)
            {
                var (sin, cos) = Math.SinCos(anomaly);
                double correction = (anomaly - Eccentricity * sin - mean) / (1 - Eccentricity * cos);
                anomaly -= correction;
                if (Math.Abs(correction) < 1e-13) break;
            }
        }
        else
        {
            double low = -Math.PI, high = Math.PI;
            for (int i = 0; i < 52; i++)
            {
                anomaly = (low + high) * .5;
                if (anomaly - Eccentricity * Math.Sin(anomaly) < mean) low = anomaly;
                else high = anomaly;
            }
        }
        return PositionAtEccentricAnomaly(anomaly);
    }
}

public readonly record struct BodyAtmosphere(AtmosphereKind Kind, double ReferencePressurePascals,
    double ReferenceTemperatureKelvin)
{
    public bool IsPresent => Kind != AtmosphereKind.None;
}

public readonly record struct PlanetGenerationParams(PlanetId Id, ulong Seed, PlanetFamily Family,
    PlanetClass SurfaceClass, KeplerianOrbit Orbit, double FormationDistanceAu, double MassKg, double RadiusMetres,
    double CoreDensityKgPerCubicMetre, double EquilibriumTemperatureKelvin, double BondAlbedo,
    BodyAtmosphere Atmosphere, double VolatileMassFraction, bool TidallyLocked, double RotationPeriodSeconds)
{
    public double? SystemAgeGyr { get; init; }
    public double TideRaiserMassKg { get; init; }
    public bool IsMoon => Orbit.ParentBody.HasValue;
    public bool IsHotJupiter => SurfaceClass == PlanetClass.HotJupiter;
    public bool HasVolatiles => VolatileMassFraction > 0;
    public double MassEarth => MassKg / StellarUnits.EarthMassKg;
    public double Gravity => StellarUnits.GravitationalConstant * MassKg / (RadiusMetres * RadiusMetres);
}

public readonly record struct AsteroidBelt(uint Id, ulong Seed, double InnerRadiusAu, double OuterRadiusAu,
    double MassKg, BeltComposition Composition);

public static class StellarUnits
{
    public const double AstronomicalUnitMetres = 149_597_870_700;
    public const double SolarMassKg = 1.98847e30;
    public const double EarthMassKg = 5.9722e24;
    public const double EarthRadiusMetres = 6_371_000;
    public const double GravitationalConstant = 6.67430e-11;
}

public sealed class StellarSystem
{
    public StellarSystemLocation Location { get; }
    public ulong Seed { get; }
    public int GeneratorVersion => StellarSystemGenerator.Version;
    public StarProperties Star { get; }
    public ThermalZones Zones { get; }
    public double FormationSpacing { get; }
    public ImmutableArray<PlanetGenerationParams> Planets { get; }
    public ImmutableArray<PlanetGenerationParams> Moons { get; }
    public ImmutableArray<AsteroidBelt> Belts { get; }

    internal StellarSystem(StellarSystemLocation location, ulong seed, StarProperties star, ThermalZones zones,
        double formationSpacing, ImmutableArray<PlanetGenerationParams> planets,
        ImmutableArray<PlanetGenerationParams> moons, ImmutableArray<AsteroidBelt> belts)
    {
        Location = location;
        Seed = seed;
        Star = star;
        Zones = zones;
        FormationSpacing = formationSpacing;
        Planets = planets;
        Moons = moons;
        Belts = belts;
    }

    public bool TryGetBody(uint bodyId, out PlanetGenerationParams body)
    {
        foreach (var planet in Planets)
            if (planet.Id.Body == bodyId) { body = planet; return true; }
        foreach (var moon in Moons)
            if (moon.Id.Body == bodyId) { body = moon; return true; }
        body = default;
        return false;
    }

    // Stellar-frame position in metres. Moon positions include the movement of their parent planet.
    public bool TryGetPosition(uint bodyId, double secondsSinceEpoch, out Double3 position)
    {
        position = default;
        if (!TryGetBody(bodyId, out var body)) return false;
        position = body.Orbit.PositionAtTime(secondsSinceEpoch);
        if (body.Orbit.ParentBody is uint parent && TryGetBody(parent, out var planet))
            position += planet.Orbit.PositionAtTime(secondsSinceEpoch);
        return true;
    }
}
