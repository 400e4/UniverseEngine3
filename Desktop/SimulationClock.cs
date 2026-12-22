internal sealed class SimulationClock
{
    private static readonly (string Label, double Multiplier)[] Rates =
    [
        ("Real time (1×)", 1),
        ("Fast (10×)", 10),
        ("Fast (60×)", 60),
        ("Very fast (600×)", 600),
        ("Extreme (1200×)", 1200)
    ];

    public double Seconds { get; private set; }
    public bool Paused { get; private set; }
    public int RateIndex { get; private set; }
    public string RateLabel => Rates[RateIndex].Label;
    public int RateCount => Rates.Length;
    public double Multiplier => Rates[RateIndex].Multiplier;
    public string RateLabelAt(int index) => (uint)index < Rates.Length
        ? Rates[index].Label : throw new ArgumentOutOfRangeException(nameof(index));

    public double Advance(double wallSeconds)
    {
        if (!double.IsFinite(wallSeconds) || wallSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(wallSeconds));
        double delta = Paused ? 0 : wallSeconds * Multiplier;
        Seconds += delta;
        return delta;
    }

    public void SetRate(int index)
    {
        if ((uint)index >= Rates.Length) throw new ArgumentOutOfRangeException(nameof(index));
        RateIndex = index;
    }

    public void SetPaused(bool paused) => Paused = paused;
}
