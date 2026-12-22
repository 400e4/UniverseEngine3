using System.Globalization;
using ImGuiNET;
using Universe.Generation;

internal sealed partial class PlanetBrowser
{
    private static readonly SpectralClass[] SpectralClasses = Enum.GetValues<SpectralClass>();
    private static readonly PlanetFamily[] Families = Enum.GetValues<PlanetFamily>();
    private string _coordinatesText;
    private string _galaxySeedText;
    private StellarSystem? _system;
    private uint? _inspectedBody;
    private AsteroidBelt? _inspectedBelt;
    private bool _showSystemTab;
    private bool _showOrbitTab;
    private readonly SystemOrbitPreview _orbitPreview;
    private int _scanCount = 512;
    private StellarSystemFilter _filter;
    private StellarSystem[]? _results;
    private string? _searchError;

    public PlanetBrowser(ulong initialSeed, StellarSystem? initialSystem, bool showOrbitPreview, SimulationClock simulationClock)
    {
        _orbitPreview = new(simulationClock);
        _legacySelection = new(initialSeed, 0, null);
        _seedText = initialSeed.ToString(CultureInfo.InvariantCulture);
        var location = initialSystem?.Location ?? default;
        _coordinatesText = location.Coordinates.ToString();
        _galaxySeedText = location.GalaxySeed.ToString(CultureInfo.InvariantCulture);
        _showSystemTab = initialSystem is not null && !showOrbitPreview;
        _showOrbitTab = showOrbitPreview;
        _system = initialSystem;
    }

    public StellarSystem GetSystem(StellarSystemLocation location) =>
        _system?.Location == location ? _system : StellarSystemGenerator.Generate(location);

    private static unsafe bool BeginTab(ReadOnlySpan<byte> label, ImGuiTabItemFlags flags)
    {
        fixed (byte* name = label)
            return ImGuiNative.igBeginTabItem(name, null, flags) != 0;
    }

    private WorldSelection? DrawSystem(WorldSelection selection)
    {
        bool valid = DrawLocation(out var location);
        ImGui.BeginDisabled(!valid);
        if (ImGui.Button("Load system") && valid) InspectSystem(GetSystem(location));
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Preview orbits")) _showOrbitTab = true;

        _system ??= StellarSystemGenerator.Generate(default);
        var system = _system;
        var star = system.Star;
        var zones = system.Zones;
        ImGui.Spacing();
        ImGui.TextColored(Accent, $"System {system.Location.Coordinates}");
        ImGui.TextUnformatted($"{star.SpectralClass} star  /  {star.TemperatureKelvin:F0} K  /  [Fe/H] {star.MetallicityFeH:+0.00;-0.00;0.00}");
        if (ImGui.CollapsingHeader("Star and thermal zones") && BeginFacts("StarFacts"))
        {
            Row("System seed", $"{system.Seed}");
            Row("Generator version", $"{system.GeneratorVersion}");
            Row("Star", $"{star.SpectralClass} / {star.MassSolar:G3} solar masses");
            Row("Stellar radius", $"{star.RadiusSolar:G3} solar");
            Row("Luminosity", $"{star.LuminositySolar:G3} solar");
            Row("Temperature", $"{star.TemperatureKelvin:F0} K");
            Row("[Fe/H] / age", $"{star.MetallicityFeH:+0.00;-0.00;0.00} / {star.AgeGyr:G3} Gyr");
            Row("Sublimation", $"{zones.SublimationRadiusAu:G3} AU");
            Row("Habitable zone", $"{zones.HabitableInnerAu:G3} to {zones.HabitableOuterAu:G3} AU");
            Row("Frost line", $"{zones.FrostLineAu:G3} AU");
            Row("Formation spacing", $"{system.FormationSpacing:F3}");
            ImGui.EndTable();
        }

        ImGui.TextUnformatted($"{system.Planets.Length} planets / {system.Moons.Length} moons / {system.Belts.Length} belts");
        ImGui.BeginChild("SystemBodies", new(0, 165), true);
        foreach (var planet in system.Planets)
        {
            SelectBody(planet, $"{planet.Id.Body}   {ClassLabel(planet.SurfaceClass)}   {planet.Orbit.SemiMajorAxisAu:G3} AU");
            ImGui.Indent();
            foreach (var moon in system.Moons)
                if (moon.Orbit.ParentBody == planet.Id.Body)
                    SelectBody(moon, $"{moon.Id.Body}   Moon · {ClassLabel(moon.SurfaceClass)}");
            ImGui.Unindent();
        }
        foreach (var belt in system.Belts)
        {
            if (!ImGui.Selectable($"Belt {belt.Id}   {belt.Composition}##belt{belt.Id}", _inspectedBelt?.Id == belt.Id)) continue;
            _inspectedBelt = belt;
            _inspectedBody = null;
        }
        ImGui.EndChild();

        if (_inspectedBelt is { } selectedBelt)
        {
            if (BeginFacts("BeltFacts"))
            {
                Row("Belt", selectedBelt.Composition.ToString());
                Row("Seed", $"{selectedBelt.Seed}");
                Row("Extent", $"{selectedBelt.InnerRadiusAu:G4} to {selectedBelt.OuterRadiusAu:G4} AU");
                Row("Mass", $"{selectedBelt.MassKg:G3} kg");
                ImGui.EndTable();
            }
            return null;
        }

        uint id = _inspectedBody ?? (selection.Location == system.Location ? selection.Slot : system.Planets[0].Id.Body);
        if (!system.TryGetBody(id, out var body)) return null;
        var target = WorldSelection.ForSystem(system, id);
        bool fly = target.Location == selection.Location &&
            ImGui.Button(target == selection ? "Resume flight [F]" : "Guide toward this body");
        DrawBodyFacts(body, system.Zones);
        return fly ? target : null;

        void SelectBody(in PlanetGenerationParams entry, string label)
        {
            uint shown = _inspectedBody ?? (selection.Location == system.Location ? selection.Slot : system.Planets[0].Id.Body);
            if (!ImGui.Selectable($"{label}##body{entry.Id.Body}", _inspectedBelt is null && shown == entry.Id.Body)) return;
            _inspectedBody = entry.Id.Body;
            _inspectedBelt = null;
        }
    }

    private static void DrawBodyFacts(in PlanetGenerationParams body, ThermalZones zones)
    {
        if (!BeginFacts("GeneratedBodyFacts")) return;
        Row("Type", $"{body.Family} / {ClassLabel(body.SurfaceClass)}");
        Row("Body seed", $"{body.Seed}");
        Row("Orbits", body.Orbit.ParentBody is uint parent ? $"Planet {parent}" : "Star");
        Row("Semi-major axis", body.IsMoon ? $"{body.Orbit.SemiMajorAxisMetres / 1000:G4} km" : $"{body.Orbit.SemiMajorAxisAu:G4} AU");
        Row("Period / eccentricity", $"{body.Orbit.PeriodSeconds / 86400:G4} d / {body.Orbit.Eccentricity:F3}");
        if (body.IsHotJupiter) Row("Formation distance", $"{body.FormationDistanceAu:G4} AU");
        if (!body.IsMoon) Row("In habitable zone", zones.ContainsHabitableOrbit(body.Orbit) ? "Yes" : "No");
        Row("Mass / radius", $"{body.MassEarth:G3} Earth / {body.RadiusMetres / 1000:G4} km");
        Row("Gravity", $"{body.Gravity:G3} m/s²");
        Row("Core density", $"{body.CoreDensityKgPerCubicMetre:G4} kg/m³");
        Row("Thermal equilibrium", $"{body.EquilibriumTemperatureKelvin:F0} K");
        Row("Bond albedo", $"{body.BondAlbedo:F2}");
        Row("Atmosphere", body.Atmosphere.IsPresent
            ? $"{body.Atmosphere.Kind} / {body.Atmosphere.ReferencePressurePascals:G3} Pa" : "None");
        if (body.Atmosphere.IsPresent) Row("Air temperature", $"{body.Atmosphere.ReferenceTemperatureKelvin:F0} K");
        Row("Volatiles by mass", $"{body.VolatileMassFraction:P2}");
        Row("Rotation period", $"{body.RotationPeriodSeconds / 3600:G4} h{(body.TidallyLocked ? " (locked)" : "")}");
        ImGui.EndTable();
    }

    private void DrawSearch()
    {
        bool valid = DrawLocation(out var location);
        ImGui.SetNextItemWidth(110);
        if (ImGui.InputInt("Coordinates along +X", ref _scanCount)) _scanCount = Math.Clamp(_scanCount, 1, 4096);
        var spectral = _filter.SpectralClass;
        var family = _filter.PlanetFamily;
        DrawChoice("Spectral class", SpectralClasses, ref spectral);
        DrawChoice("Planet family", Families, ref family);
        bool habitable = _filter.RequireHabitableOrbit, belt = _filter.RequireBelt, hot = _filter.RequireHotJupiter;
        bool moons = _filter.MinimumMoons > 0, air = _filter.RequireAtmosphere, locked = _filter.RequireTidallyLocked;
        ImGui.Checkbox("Habitable orbit", ref habitable);
        ImGui.SameLine();
        ImGui.Checkbox("Has atmosphere", ref air);
        ImGui.Checkbox("Hot Jupiter", ref hot);
        ImGui.SameLine();
        ImGui.Checkbox("Tidally locked", ref locked);
        ImGui.Checkbox("Has moons", ref moons);
        ImGui.SameLine();
        ImGui.Checkbox("Has asteroid belt", ref belt);
        _filter = new(spectral, family, MinimumMoons: moons ? 1 : 0, RequireBelt: belt,
            RequireHabitableOrbit: habitable, RequireHotJupiter: hot, RequireAtmosphere: air, RequireTidallyLocked: locked);

        ImGui.BeginDisabled(!valid);
        if (ImGui.Button("Search systems") && valid)
        {
            try
            {
                _results = StellarSystemQuery.Search(StellarSystemQuery.AlongX(location.Coordinates, _scanCount),
                    location.GalaxySeed, _filter, 20).ToArray();
                _searchError = null;
            }
            catch (ArgumentOutOfRangeException ex)
            {
                _searchError = ex.Message;
                _results = null;
            }
        }
        ImGui.EndDisabled();
        if (_searchError is not null) ImGui.TextWrapped(_searchError);
        if (_results is null) return;
        ImGui.TextColored(Muted, _results.Length == 20 ? "20 matches shown (limit)" : $"{_results.Length} matches");
        foreach (var result in _results)
        {
            if (!ImGui.Selectable($"{result.Location.Coordinates}  ·  {result.Star.SpectralClass}  ·  " +
                $"{result.Planets.Length}P / {result.Moons.Length}M / {result.Belts.Length}B")) continue;
            InspectSystem(result);
            _showSystemTab = true;
        }
    }

    private static void DrawChoice<T>(string label, T[] choices, ref T? current) where T : struct, Enum
    {
        ImGui.SetNextItemWidth(110);
        if (!ImGui.BeginCombo(label, current?.ToString() ?? "Any")) return;
        if (ImGui.Selectable("Any", !current.HasValue)) current = null;
        foreach (var choice in choices)
            if (ImGui.Selectable(choice.ToString(), current.HasValue && current.Value.Equals(choice))) current = choice;
        ImGui.EndCombo();
    }

    private bool DrawLocation(out StellarSystemLocation location)
    {
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * .57f);
        ImGui.InputText("Coords (X,Y,Z)", ref _coordinatesText, 68);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * .57f);
        ImGui.InputText("Galaxy seed", ref _galaxySeedText, 24, ImGuiInputTextFlags.CharsDecimal);
        location = default;
        if (!GalacticCoordinates.TryParse(_coordinatesText, out var coordinates) ||
            !ulong.TryParse(_galaxySeedText, NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed))
        {
            ImGui.TextWrapped("Enter X,Y,Z and an unsigned galaxy seed.");
            return false;
        }
        location = new(coordinates, seed);
        return true;
    }

    private void InspectSystem(StellarSystem system)
    {
        _system = system;
        _inspectedBody = null;
        _inspectedBelt = null;
        _coordinatesText = system.Location.Coordinates.ToString();
        _galaxySeedText = system.Location.GalaxySeed.ToString(CultureInfo.InvariantCulture);
    }
}
