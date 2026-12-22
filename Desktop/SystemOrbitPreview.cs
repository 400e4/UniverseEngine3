using System.Numerics;
using ImGuiNET;
using Universe.Generation;

internal sealed class SystemOrbitPreview
{
    private static readonly uint Background = Color(9, 16, 27);
    private static readonly uint Primary = Color(228, 238, 247);
    private static readonly uint Secondary = Color(149, 169, 190);
    private static readonly uint Accent = Color(141, 235, 227);

    private StellarSystem? _system;
    private readonly SimulationClock _clock;
    private PlanetGenerationParams? _parent;
    private Track[] _tracks = [];
    private uint? _selected;
    private double _extent;
    private float _zoom = 1;
    private Vector2 _pan;

    public SystemOrbitPreview(SimulationClock clock) => _clock = clock;

    public void UseSystem(StellarSystem system, WorldSelection viewing)
    {
        if (_system?.Location != system.Location)
        {
            _system = system;
            ShowOrbits(null);
            if (viewing.Location == system.Location && system.TryGetBody(viewing.Slot, out var body))
            {
                if (body.Orbit.ParentBody is uint parent && system.TryGetBody(parent, out var host))
                    ShowOrbits(host);
                _selected = body.Id.Body;
            }
        }
    }

    public WorldSelection? DrawControls(WorldSelection viewing)
    {
        var system = _system!;
        ImGui.TextUnformatted($"System {system.Location.Coordinates}");
        SimulationClockControls.Draw(_clock);

        ImGui.Spacing();
        if (_parent is not null && ImGui.Button("System orbits"))
        {
            uint parentId = _parent.Value.Id.Body;
            ShowOrbits(null);
            _selected = parentId;
        }
        if (ImGui.Button("Fit orbits")) Fit();
        if (_tracks.Length == 0) return null;
        ImGui.SetNextItemWidth(-1);
        string selectedLabel = _selected is uint id && system.TryGetBody(id, out var current) ? Label(current) : "Select a body";
        if (ImGui.BeginCombo("##OrbitBody", selectedLabel))
        {
            foreach (var track in _tracks)
                if (ImGui.Selectable(Label(track.Body), _selected == track.Body.Id.Body)) _selected = track.Body.Id.Body;
            ImGui.EndCombo();
        }
        if (_selected is not uint selected || !system.TryGetBody(selected, out var body)) return null;

        ImGui.TextUnformatted($"{body.SurfaceClass}  /  {body.Orbit.PeriodSeconds / 86400:G4} d period");
        if (!body.IsMoon && system.Moons.Any(moon => moon.Orbit.ParentBody == selected) && ImGui.Button("Moon orbits"))
        {
            ShowOrbits(body);
            return null;
        }
        var target = WorldSelection.ForSystem(system, selected);
        return viewing.Location == system.Location &&
            ImGui.Button(target == viewing ? "Resume flight [F]" : "Guide toward this body") ? target : null;
    }

    public void DrawMap(float panelWidth)
    {
        var system = _system!;
        var display = ImGui.GetIO().DisplaySize;
        if (display.X - panelWidth < 190 || display.Y < 180) return;
        ImGui.SetNextWindowPos(new(12, 12));
        ImGui.SetNextWindowSize(new(display.X - panelWidth - 36, display.Y - 24));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Background);
        bool visible = ImGui.Begin("##SystemOrbitMap", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBringToFrontOnFocus);
        if (visible)
        {
            Vector2 top = ImGui.GetWindowPos();
            Vector2 size = ImGui.GetWindowSize();
            Vector2 min = top + new Vector2(14, 71);
            Vector2 max = top + size - new Vector2(14, 57);
            Vector2 midpoint = (min + max) * .5f;
            double fitScale = .47 * Math.Min(max.X - min.X, max.Y - min.Y) / _extent;
            Vector2 mouse = ImGui.GetIO().MousePos;
            bool overMap = ImGui.IsWindowHovered() && mouse.X >= min.X && mouse.X <= max.X &&
                mouse.Y >= min.Y && mouse.Y <= max.Y;
            if (overMap)
            {
                float wheel = ImGui.GetIO().MouseWheel;
                if (wheel != 0)
                {
                    float newZoom = Math.Clamp(_zoom * MathF.Pow(1.25f, wheel), .25f, 256);
                    _pan += (mouse - midpoint - _pan) * (1 - newZoom / _zoom);
                    _zoom = newZoom;
                }
            }
            if (ImGui.IsWindowHovered() && ImGui.IsMouseDragging(ImGuiMouseButton.Right))
                _pan += ImGui.GetIO().MouseDelta;

            Vector2 center = midpoint + _pan;
            double scale = fitScale * _zoom;
            var draw = ImGui.GetWindowDrawList();
            draw.AddText(top + new Vector2(18, 17), Primary, _parent is { } parent
                ? $"Planet {parent.Id.Body}  /  Moon orbits" : $"System {system.Location.Coordinates}  /  Planet orbits");
            draw.AddText(top + new Vector2(18, 42), Secondary, "Face-on view  ·  Scroll to zoom  ·  Right-drag to pan");
            draw.AddLine(top + new Vector2(18, 63), new(top.X + size.X - 18, top.Y + 63), Color(40, 56, 73));
            draw.PushClipRect(min, max, true);
            if (_parent is null)
                foreach (var belt in system.Belts)
                    DrawBelt(draw, center, min, max, scale, belt);
            foreach (var track in _tracks)
                DrawTrack(draw, center, min, max, scale, track, track.Body.Id.Body == _selected);

            uint centerColor = _parent is { } central ? BodyColor(central) : StarColor(system.Star.SpectralClass);
            draw.AddCircle(center, 13, Color(71, 88, 104), 28);
            draw.AddCircleFilled(center, 8, centerColor, 24);

            uint? hovered = null;
            float nearest = 100;
            foreach (var track in _tracks)
            {
                var body = track.Body;
                Vector2 point = Project(center, scale, body.Orbit.PositionAtTime(_clock.Seconds));
                if (point.X < min.X - 10 || point.X > max.X + 10 || point.Y < min.Y - 10 || point.Y > max.Y + 10)
                    continue;
                float distance = Vector2.DistanceSquared(mouse, point);
                if (overMap && distance < nearest)
                {
                    nearest = distance;
                    hovered = body.Id.Body;
                }
                float radius = body.IsMoon || body.Family == PlanetFamily.Rocky ? 3.5f : 5.5f;
                draw.AddCircleFilled(point, radius + 1.5f, Background, 16);
                draw.AddCircleFilled(point, radius, BodyColor(body), 16);
                if (body.Id.Body == _selected)
                {
                    draw.AddCircle(point, radius + 4, Accent, 20);
                    draw.AddText(point + new Vector2(11, -19), Accent, body.IsMoon ? $"Moon {body.Id.Body}" : $"Planet {body.Id.Body}");
                }
            }
            draw.PopClipRect();
            if (hovered is uint id && system.TryGetBody(id, out var hit))
            {
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) _selected = id;
                ImGui.SetTooltip(Label(hit));
            }
            DrawScale(draw, new(min.X + 4, top.Y + size.Y - 35), scale, _parent is not null);
            if (size.X >= 680)
                draw.AddText(new(top.X + size.X - 225, top.Y + size.Y - 35), Secondary,
                    _parent is null && !system.Belts.IsEmpty ? "Shaded bands  ·  Asteroid belts" : "Body markers sized for display");
        }
        ImGui.End();
        ImGui.PopStyleColor();
    }

    private void ShowOrbits(PlanetGenerationParams? parent)
    {
        _parent = parent;
        var system = _system!;
        _tracks = parent is { } host
            ? system.Moons.Where(moon => moon.Orbit.ParentBody == host.Id.Body).Select(Track.Create).ToArray()
            : system.Planets.Select(Track.Create).ToArray();
        _extent = _tracks.Length == 0 ? 1 : _tracks.Max(track => track.Body.Orbit.ApoapsisMetres);
        if (parent is null)
            foreach (var belt in system.Belts)
                _extent = Math.Max(_extent, belt.OuterRadiusAu * StellarUnits.AstronomicalUnitMetres);
        _selected = _tracks.Length == 0 ? null : _tracks[0].Body.Id.Body;
        Fit();
    }

    private void Fit()
    {
        _zoom = 1;
        _pan = Vector2.Zero;
    }

    private static void DrawTrack(ImDrawListPtr draw, Vector2 focus, Vector2 min, Vector2 max, double scale, Track track, bool selected)
    {
        var center = Project(focus, scale, track.Center);
        var firstAxis = Project(Vector2.Zero, scale, track.FirstAxis);
        var secondAxis = Project(Vector2.Zero, scale, track.SecondAxis);
        double radius = track.Body.Orbit.SemiMajorAxisMetres * scale;
        if (radius < 1) return;
        int segments = Math.Clamp((int)Math.Ceiling(Math.PI * Math.Sqrt(radius / .70)), 64, 1400);
        uint color = selected ? Color(100, 188, 190) : Color(64, 88, 110);
        DrawEllipse(draw, center, firstAxis, secondAxis, min, max, segments, color, selected ? 1.4f : 1);
    }

    private static void DrawBelt(ImDrawListPtr draw, Vector2 center, Vector2 min, Vector2 max, double scale, AsteroidBelt belt)
    {
        double pixelsPerAu = scale * StellarUnits.AstronomicalUnitMetres;
        float inner = (float)(belt.InnerRadiusAu * pixelsPerAu), outer = (float)(belt.OuterRadiusAu * pixelsPerAu);
        float radius = (inner + outer) * .5f;
        if (radius < 1) return;
        int segments = Math.Clamp((int)Math.Ceiling(Math.PI * Math.Sqrt(outer / .70)), 64, 1400);
        var axisX = new Vector2(1, 0);
        var axisY = new Vector2(0, 1);
        bool icy = belt.Composition == BeltComposition.IceRich;
        uint fill = icy ? Color(76, 126, 159, 53) : Color(158, 125, 92, 65);
        uint edge = icy ? Color(68, 106, 130) : Color(123, 95, 70);
        if (outer - inner >= 1)
        {
            var flags = draw.Flags;
            draw.Flags &= ~ImDrawListFlags.AntiAliasedFill;
            Vector2 previous = axisX;
            for (int i = 1; i <= segments; i++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * i / segments);
                Vector2 next = new(cos, sin);
                var a = center + previous * outer;
                var b = center + next * outer;
                var c = center + next * inner;
                var d = center + previous * inner;
                var low = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
                var high = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
                if (low.X <= max.X && high.X >= min.X && low.Y <= max.Y && high.Y >= min.Y)
                    draw.AddQuadFilled(a, b, c, d, fill);
                previous = next;
            }
            draw.Flags = flags;
        }
        DrawEllipse(draw, center, axisX * inner, axisY * inner, min, max, segments, edge, 1);
        DrawEllipse(draw, center, axisX * outer, axisY * outer, min, max, segments, edge, 1);
    }

    private static void DrawEllipse(ImDrawListPtr draw, Vector2 center, Vector2 first, Vector2 second,
        Vector2 min, Vector2 max, int segments, uint color, float width)
    {
        float margin = width * .5f + 2;
        min -= new Vector2(margin);
        max += new Vector2(margin);
        var previous = center + first;
        for (int i = 1; i <= segments; i++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * i / segments);
            Vector2 next = center + cos * first + sin * second;
            if (Math.Max(previous.X, next.X) >= min.X && Math.Min(previous.X, next.X) <= max.X &&
                Math.Max(previous.Y, next.Y) >= min.Y && Math.Min(previous.Y, next.Y) <= max.Y)
                draw.AddLine(previous, next, color, width);
            previous = next;
        }
    }

    private static void DrawScale(ImDrawListPtr draw, Vector2 origin, double scale, bool moonView)
    {
        double metresPerUnit = moonView ? 1000 : StellarUnits.AstronomicalUnitMetres;
        double range = 95 / (scale * metresPerUnit);
        double step = Math.Pow(10, Math.Floor(Math.Log10(range)));
        double count = range / step;
        if (count >= 5) step *= 5;
        else if (count >= 2) step *= 2;
        float end = origin.X + (float)(step * metresPerUnit * scale);
        draw.AddLine(origin, new(end, origin.Y), Secondary);
        draw.AddLine(origin - new Vector2(0, 3), origin + new Vector2(0, 3), Secondary);
        draw.AddLine(new(end, origin.Y - 3), new(end, origin.Y + 3), Secondary);
        string distance = step >= 1 ? step.ToString("N0") : step.ToString("G3");
        draw.AddText(new(end + 8, origin.Y - 8), Secondary, $"{distance} {(moonView ? "km" : "AU")}");
    }

    private static Vector2 Project(Vector2 origin, double scale, Double3 position) =>
        origin + new Vector2((float)(position.X * scale), (float)(position.Z * scale));

    private static string Label(PlanetGenerationParams body) =>
        $"{(body.IsMoon ? "Moon" : "Planet")} {body.Id.Body}  /  {body.SurfaceClass}";

    private static uint BodyColor(PlanetGenerationParams body) => body.Family switch
    {
        PlanetFamily.GasGiant => Color(240, 178, 118),
        PlanetFamily.IceGiant => Color(120, 191, 235),
        _ when body.SurfaceClass is PlanetClass.Ice or PlanetClass.Ocean => Color(165, 216, 228),
        PlanetFamily.SuperEarth => Color(198, 183, 230),
        _ => Color(210, 207, 192)
    };

    private static uint StarColor(SpectralClass spectral) => spectral switch
    {
        SpectralClass.O or SpectralClass.B => Color(172, 208, 255),
        SpectralClass.A or SpectralClass.F => Color(237, 241, 255),
        SpectralClass.G => Color(255, 224, 156),
        SpectralClass.K => Color(254, 181, 120),
        _ => Color(255, 155, 120)
    };

    private static uint Color(byte r, byte g, byte b, byte a = 255) =>
        (uint)r | (uint)g << 8 | (uint)b << 16 | (uint)a << 24;

    private readonly record struct Track(PlanetGenerationParams Body, Double3 Center, Double3 FirstAxis, Double3 SecondAxis)
    {
        public static Track Create(PlanetGenerationParams body)
        {
            var periapsis = body.Orbit.PositionAtEccentricAnomaly(0);
            var apoapsis = body.Orbit.PositionAtEccentricAnomaly(Math.PI);
            var center = (periapsis + apoapsis) * .5;
            return new(body, center, periapsis - center, body.Orbit.PositionAtEccentricAnomaly(Math.PI / 2) - center);
        }
    }
}
