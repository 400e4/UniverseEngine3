using System.Numerics;

namespace Universe.Generation;

public readonly record struct Double3(double X, double Y, double Z)
{
    public static readonly Double3 XAxis = new(1, 0, 0);
    public static readonly Double3 YAxis = new(0, 1, 0);
    public static readonly Double3 ZAxis = new(0, 0, 1);

    public double LengthSquared => Dot(this, this);
    public double Length => Math.Sqrt(LengthSquared);
    public Double3 Unit => LengthSquared > 0 ? this / Length : YAxis;
    public Vector3 Float => new((float)X, (float)Y, (float)Z);
    public static Double3 operator +(Double3 a, Double3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Double3 operator -(Double3 a, Double3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Double3 operator -(Double3 a) => a * -1;
    public static Double3 operator *(Double3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Double3 operator /(Double3 a, double s) => a * (1 / s);
    public static double Dot(Double3 a, Double3 b) => a.X*b.X + a.Y*b.Y + a.Z*b.Z;
    public static Double3 Cross(Double3 a, Double3 b) => new(a.Y*b.Z-a.Z*b.Y, a.Z*b.X-a.X*b.Z, a.X*b.Y-a.Y*b.X);
    public static Double3 Lerp(Double3 a, Double3 b, double t) => a + (b - a) * t;
}
