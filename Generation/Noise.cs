namespace Universe.Generation;

internal static class Noise
{
    internal static ulong Mix(ulong n)
    {
        n = (n ^ (n >> 30)) * 0xbf58476d1ce4e5b9UL;
        n = (n ^ (n >> 27)) * 0x94d049bb133111ebUL;
        return n ^ (n >> 31);
    }

    public static double Hash(long x, long y, long z, ulong seed) =>
        (Mix(seed ^ (ulong)x * 0x9e3779b97f4a7c15UL ^ (ulong)y * 0xdb4f0b9175ae2165UL ^
            (ulong)z * 0xa24baed4963ee407UL) >> 11) * (1.0 / (1UL << 53));

    public static double Value(Double3 p, ulong seed)
    {
        long x = (long)Math.Floor(p.X), y = (long)Math.Floor(p.Y), z = (long)Math.Floor(p.Z);
        double u = Smooth(p.X-x), v = Smooth(p.Y-y), w = Smooth(p.Z-z);
        double low = Blend(Blend(Hash(x,y,z,seed), Hash(x+1,y,z,seed), u),
                           Blend(Hash(x,y+1,z,seed), Hash(x+1,y+1,z,seed), u), v);
        double high = Blend(Blend(Hash(x,y,z+1,seed), Hash(x+1,y,z+1,seed), u),
                            Blend(Hash(x,y+1,z+1,seed), Hash(x+1,y+1,z+1,seed), u), v);
        return Blend(low, high, w) * 2 - 1;
    }

    private static double Smooth(double x) => x*x*(3-2*x);
    private static double Blend(double a, double b, double t) => a + (b-a)*t;
}

