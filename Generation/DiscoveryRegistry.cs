using System.Collections.Immutable;
using System.Text.Json;

namespace Universe.Generation;

public enum DiscoveryKind
{
    Star,
    Planet,
    Moon,
    Region,
    Feature
}

public readonly record struct Discovery(DiscoveryKind Kind, string Name, ulong Seed, string Key);

public sealed class DiscoveryRegistry
{
    private readonly string _path;
    private readonly SortedDictionary<string, Discovery> _discoveries;

    public IReadOnlyCollection<Discovery> Discoveries => _discoveries.Values.ToImmutableArray();

    public DiscoveryRegistry(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UniverseEngine3",
            "discoveries.json");
        _discoveries = Load();
    }

    public bool Discover(Discovery discovery)
    {
        if (_discoveries.ContainsKey(discovery.Key)) return false;
        _discoveries.Add(discovery.Key, discovery);
        Save();
        return true;
    }

    private SortedDictionary<string, Discovery> Load()
    {
        if (!File.Exists(_path)) return [];
        try
        {
            return JsonSerializer.Deserialize<SortedDictionary<string, Discovery>>(File.ReadAllText(_path)) ?? [];
        }
        catch (IOException)
        {
            return [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_discoveries));
        File.Move(temporary, _path, true);
    }
}
