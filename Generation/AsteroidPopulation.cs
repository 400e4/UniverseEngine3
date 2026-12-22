using System.Collections.Immutable;

namespace Universe.Generation;

public readonly record struct AsteroidDescriptor(
    uint BeltId,
    uint Index,
    ulong Seed,
    double RadiusMetres,
    KeplerianOrbit Orbit);

public static class AsteroidPopulation
{
    public const int DefaultSampleCount = 128;
    public const int MaximumSampleCount = 512;

    public static ImmutableArray<AsteroidDescriptor> Generate(AsteroidBelt belt, double starMassKg,
        int count = DefaultSampleCount)
    {
        if (!double.IsFinite(starMassKg) || starMassKg <= 0)
            throw new ArgumentOutOfRangeException(nameof(starMassKg));
        if (count < 0 || count > MaximumSampleCount)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (!double.IsFinite(belt.InnerRadiusAu) || !double.IsFinite(belt.OuterRadiusAu) ||
            belt.InnerRadiusAu <= 0 || belt.OuterRadiusAu <= belt.InnerRadiusAu)
            throw new ArgumentOutOfRangeException(nameof(belt));

        var asteroids = ImmutableArray.CreateBuilder<AsteroidDescriptor>(count);
        double inner = belt.InnerRadiusAu * StellarUnits.AstronomicalUnitMetres;
        double outer = belt.OuterRadiusAu * StellarUnits.AstronomicalUnitMetres;
        for (uint index = 0; index < count; index++)
        {
            ulong seed = Noise.Mix(belt.Seed ^ ((ulong)index + 0x9e3779b97f4a7c15UL));
            double radius = Math.Sqrt(inner * inner + Unit(seed,0) * (outer * outer - inner * inner));
            double inclination = (Unit(seed,1) - .5) * .035;
            double node = Unit(seed,2) * Math.Tau;
            double phase = Unit(seed,3) * Math.Tau;
            double period = Math.Tau * Math.Sqrt(radius * radius * radius /
                (StellarUnits.GravitationalConstant * starMassKg));
            var orbit = new KeplerianOrbit(null,radius,0,period,inclination,node,0,phase);
            double size = 8 + Math.Pow(Unit(seed,4),3) * 192;
            asteroids.Add(new(belt.Id,index,seed,size,orbit));
        }
        return asteroids.ToImmutable();
    }

    private static double Unit(ulong seed, int lane) =>
        (Noise.Mix(seed ^ ((ulong)lane * 0xd1b54a32d192ed03UL)) >> 11) * (1.0 / (1UL << 53));
}
