using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using ImGuiNET;
using Universe.Gameplay;
using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;
using Veldrid;

internal readonly record struct WorldSelection(ulong SystemSeed, uint Slot, PlanetClass? ClassOverride,
    StellarSystemLocation? Location = null)
{
    public ulong PresetSeed => Slot == 0 ? SystemSeed : Planet.SeedFor(SystemSeed, new(0, Slot));
    public string Key => Location is { } location
        ? $"system:{location.GalaxySeed}:{location.Coordinates.X}:{location.Coordinates.Y}:{location.Coordinates.Z}:{Slot}"
        : $"preset:{SystemSeed}:{Slot}:{ClassOverride?.ToString() ?? "auto"}";
    public static WorldSelection ForSystem(StellarSystem system, uint bodyId) =>
        new(system.Seed, bodyId, null, system.Location);
}

internal readonly record struct BrowserAction(WorldSelection? World = null, bool ReturnToOrbit = false,
    bool DescendHeld = false, bool Close = false, WorldSelection? FlightDestination = null);

internal sealed partial class PlanetBrowser
{
    private const uint WorldCount = 8;
    private static readonly PlanetClass[] Classes = Enum.GetValues<PlanetClass>();
    private static readonly Vector4 Accent = new(.39f,.87f,.84f,1);
    private static readonly Vector4 Muted = new(.58f,.68f,.77f,1);
    private string _seedText;
    private WorldSelection _legacySelection;
    public bool ShowingOrbits { get; private set; }

    public static float Width(float screenWidth) =>
        Math.Min(Math.Clamp(screenWidth*.30f,298,390),Math.Max(120,screenWidth-24));

    public static unsafe void Style(ImGuiRenderer renderer)
    {
        ImGui.GetIO().NativePtr->IniFilename = null;
        if (OperatingSystem.IsWindows())
        {
            string font = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts),"segoeui.ttf");
            if (File.Exists(font))
            {
                ImGui.EndFrame();
                var fonts = ImGui.GetIO().Fonts;
                fonts.Clear();
                fonts.AddFontFromFileTTF(font,16);
                renderer.RecreateFontDeviceTexture();
            }
        }

        var style = ImGui.GetStyle();
        style.WindowPadding = new(18,16);
        style.FramePadding = new(10,7);
        style.ItemSpacing = new(8,8);
        style.CellPadding = new(7,5);
        style.WindowRounding = 9;
        style.ChildRounding = 5;
        style.FrameRounding = 5;
        style.PopupRounding = 6;
        style.TabRounding = 4;
        style.GrabRounding = 4;
        style.Colors[(int)ImGuiCol.WindowBg] = new(.049f,.071f,.105f,.97f);
        style.Colors[(int)ImGuiCol.Border] = new(.17f,.24f,.32f,1);
        style.Colors[(int)ImGuiCol.TitleBg] = new(.09f,.14f,.20f,1);
        style.Colors[(int)ImGuiCol.TitleBgActive] = new(.12f,.19f,.26f,1);
        style.Colors[(int)ImGuiCol.Text] = new(.89f,.93f,.97f,1);
        style.Colors[(int)ImGuiCol.TextDisabled] = Muted;
        style.Colors[(int)ImGuiCol.FrameBg] = new(.105f,.15f,.20f,1);
        style.Colors[(int)ImGuiCol.FrameBgHovered] = new(.15f,.22f,.29f,1);
        style.Colors[(int)ImGuiCol.Button] = new(.12f,.23f,.29f,1);
        style.Colors[(int)ImGuiCol.ButtonHovered] = new(.16f,.34f,.38f,1);
        style.Colors[(int)ImGuiCol.ButtonActive] = new(.19f,.42f,.43f,1);
        style.Colors[(int)ImGuiCol.Header] = new(.13f,.25f,.31f,1);
        style.Colors[(int)ImGuiCol.HeaderHovered] = new(.17f,.32f,.39f,1);
        style.Colors[(int)ImGuiCol.Tab] = new(.09f,.14f,.20f,1);
        style.Colors[(int)ImGuiCol.TabActive] = new(.13f,.27f,.32f,1);
        style.Colors[(int)ImGuiCol.TabHovered] = new(.16f,.34f,.38f,1);
    }

    public BrowserAction Draw(WorldSelection selection, TerrainState terrain, Walker walker, VulkanPlanetRenderer renderer,
        bool orbit, bool landing, LandingApproach? approach, Double3 orbitDirection)
    {
        var planet = terrain.Planet;
        var size = ImGui.GetIO().DisplaySize;
        float width = Width(size.X);
        ImGui.SetNextWindowPos(new(size.X-width-12,12));
        ImGui.SetNextWindowSize(new(width,Math.Max(120,size.Y-24)));
        var action = new BrowserAction();
        bool wasShowingOrbits = ShowingOrbits || _showOrbitTab;
        ShowingOrbits = false;
        if (ImGui.Begin("Planetfall", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings))
        {
            if (wasShowingOrbits)
            {
                ImGui.TextColored(Accent, "System preview");
                ImGui.SameLine();
            }
            else action = DrawWorldHeader(selection, planet, walker, renderer, orbit, landing, approach, orbitDirection);
            if (ImGui.Button("Hide [F1]")) action = action with { Close = true };
            if (!wasShowingOrbits && selection.Location is null && (orbit || approach is not null))
                ImGui.TextColored(Muted,orbit ? "Right-drag or use arrow keys to rotate" : "Release to stop  /  Hold Space to descend");
            ImGui.Spacing();

            if (ImGui.BeginTabBar("PlanetPanel"))
            {
                if (selection.Location is null && ImGui.BeginTabItem("Presets"))
                {
                    if (selection.Location is null) _legacySelection = selection;
                    var selected = DrawPlanets(_legacySelection);
                    if (selected.HasValue) action = action with { World = selected };
                    ImGui.EndTabItem();
                }
                var systemFlags = _showSystemTab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
                _showSystemTab = false;
                if (BeginTab("System\0"u8, systemFlags))
                {
                    var flyTo = DrawSystem(selection);
                    if (flyTo.HasValue) action = action with { FlightDestination = flyTo };
                    ImGui.EndTabItem();
                }
                var orbitFlags = _showOrbitTab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
                _showOrbitTab = false;
                if (BeginTab("Orbits\0"u8, orbitFlags))
                {
                    ShowingOrbits = true;
                    _system ??= StellarSystemGenerator.Generate(default);
                    _orbitPreview.UseSystem(_system, selection);
                    var flyTo = _orbitPreview.DrawControls(selection);
                    if (flyTo.HasValue) action = action with { FlightDestination = flyTo };
                    if (size.X - width < 190 || size.Y < 180) ImGui.TextWrapped("Enlarge the window to see the orbit map.");
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("Search"))
                {
                    DrawSearch();
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("Inspector"))
                {
                    DrawInspector(selection,terrain,walker,renderer,orbit,landing || approach is not null);
                    ImGui.EndTabItem();
                }
                ImGui.EndTabBar();
            }
        }
        ImGui.End();
        if (ShowingOrbits) _orbitPreview.DrawMap(width);
        return action;
    }

    private static BrowserAction DrawWorldHeader(WorldSelection selection, Planet planet, Walker walker, VulkanPlanetRenderer renderer,
        bool orbit, bool landing, LandingApproach? approach, Double3 orbitDirection)
    {
        if (selection.Location is not null)
        {
            ImGui.TextColored(Accent, "Generated system");
            ImGui.TextDisabled("F  Resume free flight");
            return default;
        }
        var action = new BrowserAction();
        ImGui.TextColored(Accent, ClassLabel(planet.Class!.Value));
        ImGui.SameLine();
        ImGui.TextColored(Muted, selection.Location.HasValue
            ? $" /  Body {selection.Slot}"
            : $" /  Preset {selection.Slot+1:00}");
        ImGui.TextColored(Muted, approach is not null
            ? approach.HoldingForTerrain ? "Holding for terrain" : approach.IsHeld ? "Descending" : "Descent stopped"
            : landing ? "Loading landing terrain..." : orbit ? "Orbital view" :
            walker.Swimming ? "Swimming" : "Surface view");
        if (approach is not null)
            ImGui.TextUnformatted($"{approach.RemainingAltitude:N0} m  /  {approach.DescentSpeed:N0} m/s  /  LOD {renderer.DeepestLevel}");
        else if (orbit)
        {
            double latitude = Math.Asin(Math.Clamp(orbitDirection.Y,-1,1))*180/Math.PI;
            double longitude = Math.Atan2(orbitDirection.Z,orbitDirection.X)*180/Math.PI;
            ImGui.TextUnformatted($"Center  {latitude:F2}°, {longitude:F2}°");
        }
        ImGui.Spacing();

        if (orbit || approach is not null)
        {
            if (planet.Profile.Solid)
            {
                ImGui.Button("Hold to land",new(126,0));
                action = action with { DescendHeld = ImGui.IsItemActive() && ImGui.IsMouseDown(ImGuiMouseButton.Left) };
                if (approach is not null)
                {
                    ImGui.SameLine();
                    if (ImGui.Button("Abort")) action = action with { ReturnToOrbit = true };
                }
                ImGui.SameLine();
            }
        }
        else
        {
            if (ImGui.Button(landing ? "Return to orbit" : "View from orbit",new(136,0)))
                action = action with { ReturnToOrbit = true };
            ImGui.SameLine();
        }
        return action;
    }

    private WorldSelection? DrawPlanets(WorldSelection selection)
    {
        WorldSelection? change = null;
        ImGui.Spacing();
        ImGui.TextUnformatted("System seed");
        ImGui.SetNextItemWidth(-1);
        bool enter = ImGui.InputText("##systemSeed", ref _seedText, 32,
            ImGuiInputTextFlags.CharsDecimal | ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
        bool valid = ulong.TryParse(_seedText, NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed);
        ImGui.BeginDisabled(!valid);
        if ((ImGui.Button("Load seed",new(108,0)) || enter) && valid)
            change = new(seed,0,null);
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Random seed"))
        {
            Span<byte> bytes = stackalloc byte[sizeof(ulong)];
            RandomNumberGenerator.Fill(bytes);
            seed = BitConverter.ToUInt64(bytes);
            _seedText = seed.ToString(CultureInfo.InvariantCulture);
            change = new(seed,0,null);
        }
        if (!valid)
            ImGui.TextColored(new(1,.58f,.49f,1),"Use an unsigned 64-bit integer.");

        ImGui.Spacing();
        ImGui.TextUnformatted("Planet presets");
        ImGui.BeginChild("BodyList",new(0,WorldCount*ImGui.GetTextLineHeightWithSpacing()+26),true);
        for (uint slot = 0; slot < WorldCount; slot++)
        {
            var candidate = new WorldSelection(selection.SystemSeed,slot,null);
            var type = Planet.ClassFromSeed(candidate.PresetSeed);
            bool current = slot == selection.Slot;
            string label = current && selection.ClassOverride is PlanetClass forced
                ? ClassLabel(forced) + " (override)" : ClassLabel(type);
            if (ImGui.Selectable($"{slot+1:00}    {label}##body{slot}", current))
                change = current ? selection : candidate;
        }
        ImGui.EndChild();

        ImGui.TextUnformatted("Class override");
        ImGui.SetNextItemWidth(-1);
        string currentOverride = selection.ClassOverride is PlanetClass chosen ? ClassLabel(chosen) : "Automatic from seed";
        if (ImGui.BeginCombo("##classOverride",currentOverride))
        {
            if (ImGui.Selectable("Automatic from seed",selection.ClassOverride is null))
                change = selection with { ClassOverride = null };
            foreach (var type in Classes)
                if (ImGui.Selectable(ClassLabel(type),selection.ClassOverride == type))
                    change = selection with { ClassOverride = type };
            ImGui.EndCombo();
        }

        return change;
    }

    private static void DrawInspector(WorldSelection selection, TerrainState terrain, Walker walker,
        VulkanPlanetRenderer renderer, bool orbit, bool landing)
    {
        var body = terrain.Planet;
        ImGui.Spacing();
        ImGui.TextColored(Accent,"Planet");
        if (BeginFacts("PlanetFacts"))
        {
            Row("System seed",selection.SystemSeed.ToString(CultureInfo.InvariantCulture));
            Row("Planet seed",body.Seed.ToString(CultureInfo.InvariantCulture));
            Row("Class",ClassLabel(body.Class!.Value));
            Row("Radius",body.Radius < 1000 ? $"{body.Radius:N0} m" : $"{body.Radius/1000:N1} km");
            Row(body.Profile.Solid ? "Surface gravity" : "Reference gravity",$"{body.Gravity:F2} m/s^2");
            Row("Terrain",body.Profile.Solid ? body.Profile.Caves ? "Solid with caves" : "Solid" : "Cloud deck");
            Row("Liquid",body.LiquidRadius is double sea
                ? $"{(body.Class == PlanetClass.Lava ? "Lava" : "Water")}  ({sea-body.Radius:+0.0;-0.0;0} m datum)" : "None");
            var air = body.Profile.Air;
            Row("Atmosphere",air.ReferencePressure == 0 ? "None" :
                string.Join(", ",air.Gases.Take(2).Select(g => $"{g.Species} {g.MoleFraction:P1}")));
            if (air.ReferencePressure > 0)
            {
                Row(body.Profile.Solid ? "Datum pressure" : "Reference pressure",$"{air.ReferencePressure/100_000:G3} bar");
                Row("Gas density",$"{air.ReferenceDensity:G3} kg/m³");
                if (air.Aerosols.Species != Aerosol.None)
                    Row("Aerosols",air.Aerosols.Species switch
                    {
                        Aerosol.MineralDust => "Mineral dust",
                        Aerosol.OrganicHaze => "Organic haze",
                        Aerosol.VolcanicAsh => "Volcanic ash",
                        _ => "Tropospheric haze"
                    });
                if (air.LowCloud.Species != Condensate.None || air.HighCloud.Species != Condensate.None)
                {
                    var top = air.HighCloud.Species != Condensate.None ? air.HighCloud : air.LowCloud;
                    string clouds = string.Join(", ",new[] { air.LowCloud.Species, air.HighCloud.Species }
                        .Where(species => species != Condensate.None).Distinct().Select(species => species switch
                        {
                            Condensate.WaterIce => "Water ice",
                            Condensate.CarbonDioxideIce => "CO2 ice",
                            Condensate.SulfuricAcid => "Sulfuric acid",
                            Condensate.MethaneIce => "Methane ice",
                            Condensate.AmmoniaIce => "Ammonia ice",
                            _ => species.ToString()
                        }));
                    Row("Clouds",clouds);
                    Row("Cloud-top pressure",$"{top.TopPressureFraction*air.ReferencePressure/100_000:G3} bar");
                }
            }
            ImGui.EndTable();
        }

        var inspectionDirection = orbit || landing ? renderer.InspectionDirection : walker.Feet.Unit;
        bool environmentalColors = body.EnvironmentalColorsEnabled;
        if (ImGui.Checkbox("Biome surface colors", ref environmentalColors))
        {
            body.EnvironmentalColorsEnabled = environmentalColors;
            renderer.InvalidateEnvironmentalSurface();
        }
        bool environmentalObjects = body.EnvironmentalObjectsEnabled;
        if (ImGui.Checkbox("Environmental objects", ref environmentalObjects))
        {
            body.EnvironmentalObjectsEnabled = environmentalObjects;
            renderer.InvalidateEnvironmentalSurface();
        }
        var environment = PlanetEnvironment.Sample(body, inspectionDirection);
        if (ImGui.CollapsingHeader("Planetary environment", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (BeginFacts("EnvironmentFacts"))
            {
                Row("Primary biome", environment.PrimaryBiome.ToString());
                Row("Temperature", $"{environment.TemperatureKelvin:F1} K");
                Row("Solar exposure proxy", $"{environment.SolarExposure:P0}");
                Row("Atmospheric pressure", $"{environment.PressurePascals:N0} Pa");
                Row("O2 / CO2 / CH4", $"{environment.OxygenFraction:P1} / {environment.CarbonDioxideFraction:P1} / {environment.MethaneFraction:P1}");
                Row("Moisture proxy", $"{environment.Moisture:P0}");
                Row("Elevation", $"{environment.Elevation:F1} m");
                Row("Slope proxy", $"{environment.Slope:P0}");
                Row("Surface roughness", $"{environment.SurfaceRoughness:P0}");
                Row("Ice coverage potential", $"{environment.IceCoveragePotential:P0}");
                Row("Soil fertility proxy", $"{environment.SoilFertility:P0}");
                Row("Material rock / soil / ice", $"{environment.SurfaceMaterialWeights.X:P0} / {environment.SurfaceMaterialWeights.Y:P0} / {environment.SurfaceMaterialWeights.Z:P0}");
                Row("Biological suitability", $"{environment.BiologicalSuitability:P0}");
                Row("Vegetation suitability", $"{environment.VegetationSuitability:P0}");
                Row("Rock suitability", $"{environment.RockSuitability:P0}");
                Row("Geological activity", $"{(body.Geology?.Activity ?? 0):P0}");
                Row("Plain / forest", $"{environment.Weight(BiomeId.TemperatePlain):P0} / {environment.Weight(BiomeId.Forest):P0}");
                Row("Grassland / desert", $"{environment.Weight(BiomeId.DryGrasslands):P0} / {environment.Weight(BiomeId.AridDesert):P0}");
                Row("Rocky highland / alpine", $"{environment.Weight(BiomeId.RockyHighlands):P0} / {environment.Weight(BiomeId.AlpineTerrain):P0}");
                Row("Frozen plain / polar ice", $"{environment.Weight(BiomeId.FrozenPlains):P0} / {environment.Weight(BiomeId.PolarIce):P0}");
                Row("Volcanic / alien biology", $"{environment.Weight(BiomeId.Volcanic):P0} / {environment.Weight(BiomeId.AlienBiological):P0}");
                ImGui.EndTable();
            }
        }
        if (body.Geology is { } geology && body.InspectGeomorphology(inspectionDirection) is { } site &&
            ImGui.CollapsingHeader("Geomorphology"))
        {
            if (BeginFacts("GeologyFacts"))
            {
                Row("Terrain version", body.TerrainVersion.ToString(CultureInfo.InvariantCulture));
                Row("Geological province", site.ProvinceFamily.ToString());
                Row("Crust regime", geology.Regime.ToString());
                Row("Age input", $"{geology.Inputs.AgeGyr:F2} Gyr");
                Row("Volatile inventory", $"{geology.Inputs.VolatileFraction:P2}");
                Row("Tidal heat proxy", $"{geology.Inputs.TidalHeatFlux:G3} W/m?");
                Row("Activity proxy", $"{geology.Activity:P0}");
                Row("Province / family", $"{site.Province} / {site.ProvinceFamily}");
                Row("Resistance / renewal", $"{site.Resistance:F2} / {geology.Profile.SurfaceRenewal:P0}");
                var earliest = geology.History[0];
                var present = geology.History[^1];
                Row("Geological history", $"{earliest.DominantFamily} → {present.DominantFamily}");
                Row("Base / final elevation", $"{site.BaseElevation:F1} / {site.Elevation:F1} m");
                Row("Uplift / ridges", $"{site.Uplift:F1} / {site.Ridges:F1} m");
                Row("Volcanism / impact", $"{site.Volcanism:F1} / {site.Impact:F1} m");
                Row("Glacial / wind potential", $"{site.Glaciation:P0} / {site.Wind:P0}");
                Row("Erosion / deposition", $"{site.Erosion:F1} / {site.Sediment:F1} m");
                Row("Local temperature estimate", $"{site.Temperature:F1} K");
                Row("Slope / curvature", $"{Math.Atan(site.Slope) * 180 / Math.PI:F1} deg / {site.Curvature:G3} 1/m");
                ImGui.EndTable();
            }
        }
        if (body.Profile.Solid && ImGui.CollapsingHeader("Planetary asset catalog"))
        {
            if (BeginFacts("AssetCatalogFacts"))
            {
                var province = body.InspectGeomorphology(inspectionDirection)?.ProvinceFamily ??
                    GeologicalProvinceFamily.Craton;
                var rockFamily = province switch
                {
                    GeologicalProvinceFamily.Volcanic => "Basalt columns",
                    GeologicalProvinceFamily.Sedimentary or GeologicalProvinceFamily.Aeolian => "Layered sediment",
                    GeologicalProvinceFamily.Cryogenic => "Crystal cluster",
                    _ => "Fractured boulder"
                };
                Row("Geological asset family", rockFamily);
                Row("Flora suitability", $"{environment.VegetationSuitability:P0}");
                foreach (var morphology in Enum.GetValues<FloraMorphology>())
                {
                    var species = FloraCatalog.Get(body, morphology);
                    Row(morphology.ToString(), $"ID {species.Id:X16} · {species.HeightScale:F2}× height · {species.CrownScale:F2}× crown");
                }
                ImGui.EndTable();
            }
        }

        ImGui.Spacing();
        ImGui.TextColored(Accent,"Live scene");
        if (BeginFacts("SceneFacts"))
        {
            Row("Chunks",$"{renderer.TileCount:N0}");
            Row("Deepest LOD",$"{renderer.DeepestLevel}");
            Row("Stitched edge segments",$"{renderer.TransitionCellCount:N0}");
            Row("Worker batch",$"{renderer.MeshBuildMilliseconds:F1} ms");
            Row("GPU vertex buffers",$"{renderer.VertexBufferBytes / 1048576.0:F1} MiB");
            Row("Triangles drawn",$"{renderer.TriangleCount:N0}");
            Row("Environmental instances",$"{renderer.EnvironmentalObjectCount:N0}");
            Row("Terrain edits",$"{terrain.Revision:N0}");
            Row("Streaming",renderer.Ready ? "Ready" : "Loading");
            if (!orbit && !landing)
            {
                Row("Elevation",$"{walker.Feet.Length-body.Radius:+0.0;-0.0;0} m");
                Row("Position",$"{walker.Feet.X:F1}, {walker.Feet.Y:F1}, {walker.Feet.Z:F1} m");
                Row("Contact",walker.Swimming ? "Swimming" : walker.Grounded ? "Grounded" : "Airborne");
                if (terrain.Raycast(walker.Eye,walker.Look,8,out var hit))
                {
                    Row("Terrain ahead",$"{(hit-walker.Eye).Length:F1} m");
                    var material = terrain.Inspect(hit);
                    Row("Scalar field at hit",$"{material.Field:G4} m");
                    Row("Geological material", material.Material?.ToString() ?? "Unknown");
                    Row("Stratum depth", $"{material.StratumDepth:F1} m");
                    Row("Material resistance", material.Resistance?.ToString("F2", CultureInfo.InvariantCulture) ?? "Unknown");
                    if (material.DepositRevision is int deposit) Row("Deposited material", $"Edit {deposit}");
                    else if (material.Province is int province) Row("Geological province", $"{province}");
                }
            }
            ImGui.EndTable();
        }
    }

    private static bool BeginFacts(string id)
    {
        if (!ImGui.BeginTable(id,2,ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchSame)) return false;
        ImGui.TableSetupColumn("Field",ImGuiTableColumnFlags.WidthStretch,1);
        ImGui.TableSetupColumn("Value",ImGuiTableColumnFlags.WidthStretch,1);
        return true;
    }

    private static void Row(string name, string value)
    {
        ImGui.TableNextRow();
        ImGui.TableSetColumnIndex(0);
        ImGui.TextColored(Muted,name);
        ImGui.TableSetColumnIndex(1);
        ImGui.TextUnformatted(value);
    }

    private static string ClassLabel(PlanetClass type) => type switch
    {
        PlanetClass.GasGiant => "Gas giant",
        PlanetClass.IceGiant => "Ice giant",
        PlanetClass.HotJupiter => "Hot Jupiter",
        PlanetClass.SubNeptune => "Sub-Neptune",
        PlanetClass.SteamWorld => "Steam world",
        _ => type.ToString()
    };
}
