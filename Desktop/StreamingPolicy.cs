internal readonly record struct StreamingPolicy(
    double TargetAltitude,
    int MaximumPatches,
    int UploadBudget,
    float MinimumTerrainWeight)
{
    public static StreamingPolicy For(WorldMode mode, double speed, double altitude)
    {
        if (mode == WorldMode.Surface)
            return new(64, 4096, 24, 1);
        if (mode == WorldMode.LoadingSurface)
            return new(18, 4096, 32, 1);
        if (mode == WorldMode.Landing)
            return new(18, 3072, 32, 1);
        if (mode == WorldMode.Orbit)
            return new(2000, 4096, 24, speed > 1000 ? .25f : .8f);
        if (mode == WorldMode.SystemFlight)
            return new(100_000, 2048, 16, speed > 100_000 ? .05f : .35f);
        return new(100_000, 2048, 16, 0);
    }

    public bool IsSurfaceReady(float detailWeight, bool terrainCovered) =>
        detailWeight >= MinimumTerrainWeight && terrainCovered;
}
