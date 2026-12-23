using Universe.Rendering;

internal sealed class FrameMeasurement
{
    private readonly List<double> _intervals = [];
    private double _started;
    private double? _previousPresent;
    private double? _settledAfter;

    public int Frames { get; private set; }

    public void Reset(double now)
    {
        _started = now;
        ClearFrames();
    }

    public void Record(bool settled, double now)
    {
        if (_previousPresent is double previous) _intervals.Add(now-previous);
        _previousPresent = now;
        if (!settled) return;

        Frames++;
        _settledAfter ??= now-_started;
    }

    public void Report(VulkanPlanetRenderer renderer, int edits, int width, int height, bool vsync)
    {
        Console.WriteLine(FormattableString.Invariant(
            $"Presented {Frames} settled frames · {width}x{height} · VSync {(vsync ? "on" : "off")} · {edits} terrain edits"));
        Console.WriteLine(FormattableString.Invariant(
            $"First settled present {(_settledAfter ?? 0):F0} ms · {renderer.TileCount} active patches ({renderer.VolumeTileCount} volumetric) · {renderer.DrawnTileCount} drawn"));
        Console.WriteLine(FormattableString.Invariant(
            $"{renderer.TriangleCount:N0} triangles drawn · {renderer.VertexBufferBytes / 1048576.0:F1} MiB raw vertex buffers"));
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        Console.WriteLine(FormattableString.Invariant(
            $"Process working set {process.WorkingSet64 / 1048576.0:F1} MiB · peak {process.PeakWorkingSet64 / 1048576.0:F1} MiB"));
        Console.WriteLine(FormattableString.Invariant(
            $"{renderer.TransitionCellCount:N0} stitched edge segments · last worker batch {renderer.MeshBuildMilliseconds:F1} ms"));
        Console.WriteLine(FormattableString.Invariant($"Cloud geometry: {renderer.CloudInstanceCount:N0} instances, {renderer.CloudTriangleCount:N0} triangles, {renderer.JoinedCloudBankCount:N0} joined pairs"));
        Console.WriteLine(FormattableString.Invariant(
            $"{renderer.EnvironmentalObjectCount:N0} environmental objects in active patch meshes"));
        if (_intervals.Count == 0) return;

        _intervals.Sort();
        double mean = _intervals.Average();
        double median = _intervals.Count % 2 == 0
            ? (_intervals[_intervals.Count / 2 - 1] + _intervals[_intervals.Count / 2]) / 2
            : _intervals[_intervals.Count / 2];
        double p95 = _intervals[(int)Math.Ceiling(_intervals.Count*.95)-1];
        double p99 = _intervals[(int)Math.Ceiling(_intervals.Count*.99)-1];
        Console.WriteLine(FormattableString.Invariant(
            $"All present intervals, including loading: median {median:F2} ms - p99 {p99:F2} ms"));
        Console.WriteLine(FormattableString.Invariant(
            $"All present intervals: mean {mean:F2} ms · p95 {p95:F2} ms · {1000/mean:F1} FPS ({_intervals.Count} intervals)"));
    }

    private void ClearFrames()
    {
        Frames = 0;
        _settledAfter = null;
        _intervals.Clear();
        _previousPresent = null;
    }
}
