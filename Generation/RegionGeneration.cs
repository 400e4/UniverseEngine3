using System.Collections.Immutable;

namespace Universe.Generation;

public readonly record struct RegionCoordinate(int X, int Y, int Z);

public enum RegionBiome
{
    Temperate,
    Alpine,
    Desert,
    Coastal,
    Ice,
    Volcanic,
    Crystal
}

public enum RegionFeatureKind
{
    Cave,
    Ruin,
    CrystalField,
    MineralDeposit,
    Landmark
}

public readonly record struct RegionFeature(RegionFeatureKind Kind, Double3 Offset, ulong Seed);

public readonly record struct ProceduralRegion(
    PlanetId Planet,
    RegionCoordinate Coordinate,
    RegionBiome Biome,
    ulong Seed,
    ImmutableArray<RegionFeature> Features);

public sealed class GalaxySystemCache
{
    private readonly Dictionary<StellarSystemLocation, StellarSystem> _systems = [];
    private readonly LinkedList<StellarSystemLocation> _order = [];
    public int Capacity { get; }
    public int Count => _systems.Count;

    public GalaxySystemCache(int capacity = 256)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        Capacity = capacity;
    }

    public StellarSystem Get(StellarSystemLocation location)
    {
        if (_systems.TryGetValue(location, out var existing))
        {
            _order.Remove(location);
            _order.AddFirst(location);
            return existing;
        }

        var system = StellarSystemGenerator.Generate(location);
        _systems.Add(location, system);
        _order.AddFirst(location);
        while (_systems.Count > Capacity)
        {
            var oldest = _order.Last!.Value;
            _order.RemoveLast();
            _systems.Remove(oldest);
        }
        return system;
    }
}

public static class RegionCatalog
{
    public const double RegionSizeMetres = 1024;

    public static RegionCoordinate CoordinateFor(Double3 point)
    {
        static int Coordinate(double value) =>
            unchecked((int)Math.Floor(value / RegionSizeMetres));
        return new(Coordinate(point.X), Coordinate(point.Y), Coordinate(point.Z));
    }

    public static ProceduralRegion Generate(Planet planet, RegionCoordinate coordinate)
    {
        ulong seed = Noise.Mix(planet.Id.System
            ^ Noise.Mix(planet.Id.Body)
            ^ unchecked((ulong)coordinate.X)
            ^ unchecked((ulong)coordinate.Y) << 32
            ^ unchecked((ulong)coordinate.Z) << 16);
        var random = new RegionRandom(seed);
        var biome = BiomeFor(planet.Profile, random.Unit());
        int count = 1 + (int)random.Range(0, 5);
        var features = ImmutableArray.CreateBuilder<RegionFeature>(count);
        for (int i = 0; i < count; i++)
        {
            var kind = (RegionFeatureKind)((int)(random.Unit() * 5) % 5);
            var angle = random.Unit() * Math.Tau;
            var radius = random.Range(32, RegionSizeMetres * .45);
            var offset = new Double3(Math.Cos(angle) * radius, random.Range(-32, 32), Math.Sin(angle) * radius);
            features.Add(new(kind, offset, Noise.Mix(seed ^ (ulong)i ^ 0x94d049bb133111ebUL)));
        }
        return new(planet.Id, coordinate, biome, seed, features.ToImmutable());
    }

    private static RegionBiome BiomeFor(PlanetProfile profile, double roll)
    {
        if (!profile.Solid) return RegionBiome.Crystal;
        if (profile.SeaLevel is double sea && sea >= 0 && roll < .45) return RegionBiome.Coastal;
        return profile.Low.Y > profile.High.Y ? RegionBiome.Crystal :
            profile.Low.X > .65f ? RegionBiome.Volcanic :
            profile.Low.Z > .45f ? RegionBiome.Ice :
            roll switch
            {
                < .20 => RegionBiome.Desert,
                < .45 => RegionBiome.Alpine,
                _ => RegionBiome.Temperate
            };
    }

    private struct RegionRandom(ulong seed)
    {
        private ulong _state = seed;
        public double Unit()
        {
            _state = unchecked(_state + 0x9e3779b97f4a7c15UL);
            return (Noise.Mix(_state) >> 11) * (1.0 / (1UL << 53));
        }
        public double Range(double min, double max) => min + (max - min) * Unit();
    }
}
