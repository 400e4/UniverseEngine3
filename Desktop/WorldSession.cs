using System.Text.Json;
using Universe.Generation;
using Universe.Simulation;

internal enum WorldMode
{
    SystemPreview,
    SystemFlight,
    Orbit,
    Landing,
    LoadingSurface,
    Surface
}

internal sealed class WorldSession
{
    private readonly string _storagePath;

    public WorldMode Mode { get; private set; }
    private bool _surfaceEntered;
    public WorldSelection? Current { get; private set; }

    public WorldSession(WorldSelection initial, WorldMode initialMode, string? storagePath = null)
    {
        Current = initial;
        Mode = initialMode;
        _storagePath = storagePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UniverseEngine3",
            "world-session.json");
    }

    public void EnterPreview() => Mode = WorldMode.SystemPreview;
    public void EnterSystemFlight() => LeaveSurface(WorldMode.SystemFlight);
    public void EnterOrbit() => LeaveSurface(WorldMode.Orbit);
    public void BeginLanding() => LeaveSurface(WorldMode.Landing);
    public void BeginSurfaceLoad() => LeaveSurface(WorldMode.LoadingSurface);

    public void EnterSurface()
    {
        _surfaceEntered = true;
        Mode = WorldMode.Surface;
    }

    public bool UpdateSurfaceCoverage(bool covered)
    {
        // Coverage gates arrival. Walking can continue against the CPU field during mesh swaps.
        if (covered || _surfaceEntered) EnterSurface();
        else BeginSurfaceLoad();
        return _surfaceEntered;
    }

    private void LeaveSurface(WorldMode mode)
    {
        _surfaceEntered = false;
        Mode = mode;
    }

    public bool TryRestoreTerrain(WorldSelection selection, TerrainState terrain)
    {
        Current = selection;
        foreach (var record in LoadRecords().OrderByDescending(record => record.Radius.HasValue))
        {
            if (record.Selection != selection.Key || VersionOf(record) != terrain.Planet.TerrainVersion ||
                !MatchesBody(record, terrain.Planet)) continue;
            terrain.Restore(record.Edits);
            return true;
        }
        return false;
    }

    public void SaveTerrain(WorldSelection selection, TerrainState terrain)
    {
        var records = LoadRecords();
        var replacement = new WorldRecord(selection.Key, terrain.Edits, terrain.Planet.TerrainVersion,
            terrain.Planet.Radius, terrain.Planet.Gravity);
        records.RemoveAll(record => record.Selection == replacement.Selection && VersionOf(record) == replacement.TerrainVersion &&
            MatchesBody(record, terrain.Planet));
        records.Add(replacement);

        Directory.CreateDirectory(Path.GetDirectoryName(_storagePath)!);
        var json = JsonSerializer.Serialize(records);
        var temporary = _storagePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, json);
            File.Move(temporary, _storagePath, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public int TerrainVersion(WorldSelection selection) => LoadRecords()
        .Where(record => record.Selection == selection.Key && record.Edits.Length > 0)
        .Select(VersionOf)
        .Where(version => version is Planet.LegacyTerrainVersion or Planet.RegionalTerrainVersion or
            Planet.InlandTerrainVersion or Planet.PreRockTerrainVersion or Planet.PreLandscapeTerrainVersion or
            Planet.PreviousGeneratorVersion or Planet.GeneratorVersion)
        .DefaultIfEmpty(Planet.GeneratorVersion)
        .Max();

    private static int VersionOf(WorldRecord record) => record.TerrainVersion ?? Planet.LegacyTerrainVersion;

    private static bool MatchesBody(WorldRecord record, Planet planet)
    {
        if (record.Radius.HasValue) return record.Radius == planet.Radius && record.Gravity == planet.Gravity;
        // Old saves contain only surface mining brushes. Associate them with a compatible radial shell.
        return record.Edits.Length == 0 || Math.Abs(new Double3(record.Edits[0].X, record.Edits[0].Y,
            record.Edits[0].Z).Length - planet.Radius) <= planet.Relief * 3 + 40;
    }

    private List<WorldRecord> LoadRecords()
    {
        if (!File.Exists(_storagePath)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<WorldRecord>>(File.ReadAllText(_storagePath)) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
        catch (IOException)
        {
            return [];
        }
    }

}

internal readonly record struct WorldRecord(string Selection, SerializableExcavation[] Edits, int? TerrainVersion = null,
    double? Radius = null, double? Gravity = null);
