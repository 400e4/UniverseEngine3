using Universe.Generation;

namespace Universe.Simulation;

public enum TerrainOperation
{
    Excavate,
    Deposit,
    Level
}

/// <summary>A sphere or swept sphere in planet-local metres. Subtraction and union are applied in revision order.</summary>
public readonly record struct TerrainEdit(Double3 Center, double Radius, int Revision,
    TerrainOperation Operation = TerrainOperation.Excavate, Double3? End = null,
    Double3? PlanePoint = null, Double3? PlaneNormal = null)
{
    private const double InterpolationMargin = 3;
    public double InfluenceRadius => Radius + InterpolationMargin;
    public Double3 BoundsCenter => End is { } end ? (Center + end) * .5 : Center;
    public double BoundsRadius => InfluenceRadius + (End is { } end ? (Center - end).Length * .5 : 0);

    internal double DistanceSquared(Double3 point)
    {
        var offset = point - Center;
        if (End is { } end)
        {
            var axis = end - Center;
            double lengthSquared = axis.LengthSquared;
            if (lengthSquared > 0)
                offset -= axis * Math.Clamp(Double3.Dot(offset, axis) / lengthSquared, 0, 1);
        }

        return offset.LengthSquared;
    }

    public double Apply(Double3 point, double field)
    {
        double distanceSquared = DistanceSquared(point);
        if (distanceSquared >= InfluenceRadius * InfluenceRadius) return field;
        double distance = Math.Sqrt(distanceSquared);
        if (Operation == TerrainOperation.Level && PlanePoint is { } plane && PlaneNormal is { } normal)
        {
            double blend = Math.Clamp((Radius - distance) / Math.Min(1.0, Radius * .5), 0, 1);
            blend = blend * blend * (3 - 2 * blend);
            return field + (Double3.Dot(point - plane, normal) - field) * blend;
        }
        double brush = distance - Radius;
        double combined = Operation == TerrainOperation.Deposit ? Math.Min(field, brush) : Math.Max(field, -brush);
        // Fade the influence on field magnitude outside the brush. The brush's zero set is unchanged.
        double weight = Math.Clamp((InfluenceRadius - distance) / InterpolationMargin, 0, 1);
        return weight >= 1 ? combined : field + (combined - field) * weight;
    }

    internal SerializableExcavation Serialize() =>
        new(Center.X, Center.Y, Center.Z, Radius, Revision, Operation, End?.X, End?.Y, End?.Z,
            PlanePoint?.X, PlanePoint?.Y, PlanePoint?.Z, PlaneNormal?.X, PlaneNormal?.Y, PlaneNormal?.Z);
}

public readonly record struct TerrainSample(double Field, System.Numerics.Vector3 Color,
    int? DepositRevision, int? Province, double? Resistance,
    GeologicalProvinceFamily? ProvinceFamily, GeologicalMaterialType? Material, double StratumDepth)
{
    public bool Solid => Field <= 0;
}

public static class TerrainField
{
    public const double NormalSampleOffset = .04;

    public static double Sample(Planet planet, Double3 point, ReadOnlySpan<TerrainEdit> edits) =>
        Apply(planet.Density(point), point, edits);

    /// <summary>Evaluate a point constructed at a known offset from the seeded ground height.</summary>
    public static double SampleAtAltitude(Planet planet, Double3 point, double altitude, ReadOnlySpan<TerrainEdit> edits) =>
        Apply(planet.DensityAtAltitude(point, altitude), point, edits);

    public static PlanetLiquid? ProceduralLiquid(Planet planet, Double3 point)
    {
        var up = point.Unit;
        double height = point.Length;
        if (planet.LiquidAt(up) is not { } liquid || height >= liquid.Radius ||
            height < planet.Radius + planet.Height(up)) return null;
        return liquid;
    }

    public static Double3 Gradient(Planet planet, Double3 point, ReadOnlySpan<TerrainEdit> edits)
    {
        var x = Double3.XAxis * NormalSampleOffset;
        var y = Double3.YAxis * NormalSampleOffset;
        var z = Double3.ZAxis * NormalSampleOffset;
        return new(Sample(planet, point + x, edits) - Sample(planet, point - x, edits),
            Sample(planet, point + y, edits) - Sample(planet, point - y, edits),
            Sample(planet, point + z, edits) - Sample(planet, point - z, edits));
    }

    private static double Apply(double field, Double3 point, ReadOnlySpan<TerrainEdit> edits)
    {
        if (!double.IsFinite(field)) return field;
        foreach (var edit in edits) field = edit.Apply(point, field);
        return field;
    }
}
