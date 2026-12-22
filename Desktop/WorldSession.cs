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

    public WorldSession(WorldSelection initial, WorldMode initialMode)
    {
        Current = initial;
        Mode = initialMode;
        _storagePath = Path.Combine(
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
        foreach (var record in LoadRecords())
        {
            if (record.Selection != selection.Key || VersionOf(record) != terrain.Planet.TerrainVersion) continue;
            terrain.Restore(record.Edits);
            return true;
        }
        Current = selection;
        return false;
    }

    public void SaveTerrain(WorldSelection selection, TerrainState terrain)
    {
        var records = LoadRecords();
        var replacement = new WorldRecord(selection.Key, terrain.Edits, terrain.Planet.TerrainVersion);
        records.RemoveAll(record => record.Selection == replacement.Selection && VersionOf(record) == replacement.TerrainVersion);
        records.Add(replacement);

        Directory.CreateDirectory(Path.GetDirectoryName(_storagePath)!);
        var json = JsonSerializer.Serialize(records);
        var temporary = _storagePath + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, _storagePath, true);
    }

    public int TerrainVersion(WorldSelection selection) => LoadRecords()
        .Where(record => record.Selection == selection.Key && record.Edits.Length > 0)
        .Select(VersionOf)
        .Where(version => version is Planet.LegacyTerrainVersion or Planet.RegionalTerrainVersion or Planet.InlandTerrainVersion or Planet.GeneratorVersion)
        .DefaultIfEmpty(Planet.GeneratorVersion)
        .Max();

    private static int VersionOf(WorldRecord record) => record.TerrainVersion ?? Planet.LegacyTerrainVersion;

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

internal readonly record struct WorldRecord(string Selection, SerializableExcavation[] Edits, int? TerrainVersion = null);
