namespace Universe.Generation;

// Shared by CPU terrain queries, the cube-sphere mesher and regional preprocessing.
public static class CubeSphere
{
    public static Double3 Point(int face, double a, double b) => face switch
    {
        0 => new(1, a, b),
        1 => new(-1, a, b),
        2 => new(b, 1, a),
        3 => new(b, -1, a),
        4 => new(a, b, 1),
        _ => new(a, b, -1)
    };

    public static (int Face, double A, double B) Project(Double3 direction)
    {
        double x = Math.Abs(direction.X), y = Math.Abs(direction.Y), z = Math.Abs(direction.Z);
        if (x >= y && x >= z) return x == 0 ? (2, 0, 0) : (direction.X >= 0 ? 0 : 1, direction.Y / x, direction.Z / x);
        if (y >= z) return (direction.Y >= 0 ? 2 : 3, direction.Z / y, direction.X / y);
        return (direction.Z >= 0 ? 4 : 5, direction.X / z, direction.Y / z);
    }
}
