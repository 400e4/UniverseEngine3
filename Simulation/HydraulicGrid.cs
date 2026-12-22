using System.Numerics;
using System.Text.Json.Serialization;
using Universe.Generation;

namespace Universe.Simulation;

public readonly record struct LiquidCellId(long X, long Y, long Z) : IComparable<LiquidCellId>
{
    public static LiquidCellId At(Double3 point) =>
        new((long)Math.Floor(point.X), (long)Math.Floor(point.Y), (long)Math.Floor(point.Z));

    [JsonIgnore] public Double3 Origin => new(X, Y, Z);
    [JsonIgnore] public Double3 Center => Origin + new Double3(.5, .5, .5);

    public LiquidCellId Neighbor(int face) => face switch
    {
        0 => this with { X = X - 1 },
        1 => this with { X = X + 1 },
        2 => this with { Y = Y - 1 },
        3 => this with { Y = Y + 1 },
        4 => this with { Z = Z - 1 },
        5 => this with { Z = Z + 1 },
        _ => throw new ArgumentOutOfRangeException(nameof(face))
    };

    public int CompareTo(LiquidCellId other)
    {
        int x = X.CompareTo(other.X);
        if (x != 0) return x;
        int y = Y.CompareTo(other.Y);
        return y != 0 ? y : Z.CompareTo(other.Z);
    }

    public (double Low, double High) RadialBounds()
    {
        double low = new Double3(Nearest(X), Nearest(Y), Nearest(Z)).Length;
        double high = new Double3(Farthest(X), Farthest(Y), Farthest(Z)).Length;
        return (low, high);

        static double Nearest(long n) => n < 0 ? n + 1 : n;
        static double Farthest(long n) => n < 0 ? n : n + 1;
    }
}

public readonly record struct LiquidCellSample(LiquidCellId Id, double Capacity, double Volume,
    double Displaced, double Bottom, double Top, double Surface, double Head, SurfaceLiquid Species, Double3 Flow);

public readonly record struct StoredLiquidCell(LiquidCellId Id, double Volume, double Displaced, SurfaceLiquid Species,
    bool Awake);

public readonly record struct ReservoirExchange(LiquidReservoirId Reservoir, double Imported, double Transferred)
{
    public double Net => Imported + Transferred;
}

public sealed record HydraulicSave(StoredLiquidCell[] Cells, ReservoirExchange[] Reservoirs, double ElapsedRemainder);

public readonly record struct HydraulicReport(int Cells, int Awake, int FaceApertures, double LiquidVolume,
    double DisplacedVolume, double NetReservoirExchange, double ConservationError, double StepMilliseconds,
    long EstimatedStateBytes);

internal readonly record struct OpenVolume(double Capacity, double Bottom, double Top)
{
    public static OpenVolume Measure(TerrainState terrain, LiquidCellId id, bool import,
        out Dictionary<LiquidReservoirId, int>? reservoirs)
        => MeasureEdit(terrain, id, import, null, out reservoirs, out _);

    public static OpenVolume MeasureEdit(TerrainState terrain, LiquidCellId id, bool import, TerrainEdit? edit,
        out Dictionary<LiquidReservoirId, int>? reservoirs, out OpenVolume edited)
    {
        var origin = id.Origin;
        int open = 0, after = 0;
        double bottom = double.PositiveInfinity, top = 0, nextBottom = double.PositiveInfinity, nextTop = 0;
        reservoirs = null;
        var planet = terrain.Planet;
        for (int z = 0; z < 4; z++)
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
        {
            var point = origin + new Double3((x + .5) / 4, (y + .5) / 4, (z + .5) / 4);
            double height = point.Length;
            var up = point.Unit;
            double ground = planet.Height(up);
            double altitude = height - planet.Radius - ground;
            double field = terrain.SampleAtAltitude(point, altitude);
            if (edit is { } brush && brush.Apply(point, field) > 0)
            {
                after++;
                nextBottom = Math.Min(nextBottom, height);
                nextTop = Math.Max(nextTop, height);
            }
            if (field <= 0) continue;
            open++;
            bottom = Math.Min(bottom, height);
            top = Math.Max(top, height);
            if (!import || altitude < 0 || planet.ReservoirAt(up) is not { Id: var source, Liquid.Radius: var level } ||
                height >= level) continue;
            reservoirs ??= [];
            reservoirs[source] = reservoirs.GetValueOrDefault(source) + 1;
        }
        var bounds = id.RadialBounds();
        var before = Volume(open, bottom, top, bounds);
        edited = edit.HasValue ? Volume(after, nextBottom, nextTop, bounds) : before;
        return before;

        static OpenVolume Volume(int count, double low, double high, (double Low, double High) bounds)
        {
            const double halfDiagonal = .21650635094610965;
            return count == 0 ? new(0, bounds.Low, bounds.High) :
                new(count / 64.0, Math.Max(bounds.Low, low - halfDiagonal), Math.Min(bounds.High, high + halfDiagonal));
        }
    }
}

internal readonly record struct FaceAperture(ushort Samples, double Lowest, double Highest,
    LiquidReservoir? LowReservoir, LiquidReservoir? HighReservoir)
{
    public bool Open => Samples != 0;

    public double WettedArea(double head) => BitOperations.PopCount(Samples) / 16.0 *
        Math.Clamp((head - Lowest) / Math.Max(.125, Highest - Lowest), 0, 1);

    public static FaceAperture Measure(TerrainState terrain, LiquidCellId low, int axis)
    {
        var origin = low.Origin;
        var dimension = axis == 0 ? Double3.XAxis : axis == 1 ? Double3.YAxis : Double3.ZAxis;
        var across = axis == 0 ? Double3.YAxis : Double3.XAxis;
        var other = axis == 2 ? Double3.YAxis : Double3.ZAxis;
        var offset = dimension * .0625;
        ushort mask = 0;
        double lowest = double.PositiveInfinity, highest = 0;
        LiquidReservoir? lowReservoir = null, highReservoir = null;
        for (int v = 0; v < 4; v++)
        for (int u = 0; u < 4; u++)
        {
            var point = origin + dimension + across * ((u + .5) / 4) + other * ((v + .5) / 4);
            if (terrain.Sample(point) <= 0 || terrain.Sample(point - offset) <= 0 || terrain.Sample(point + offset) <= 0)
                continue;
            double height = point.Length;
            mask |= (ushort)(1 << (v * 4 + u));
            lowest = Math.Min(lowest, height);
            highest = Math.Max(highest, height);
            Select(terrain.ProceduralReservoir(point - offset), ref lowReservoir);
            Select(terrain.ProceduralReservoir(point + offset), ref highReservoir);
        }

        return new(mask, lowest, highest, lowReservoir, highReservoir);

        static void Select(LiquidReservoir? candidate, ref LiquidReservoir? selected)
        {
            if (candidate is { } source && (selected is null || source.Liquid.Radius > selected.Value.Liquid.Radius))
                selected = source;
        }
    }
}
