using System.Diagnostics;
using System.Globalization;
using ImGuiNET;
using Universe.Gameplay;
using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;
using Veldrid;
using Veldrid.Sdl2;
using Veldrid.StartupUtilities;

try
{
    if (args is ["--verify-terrain"])
    {
        Verify.RunTerrain();
        return 0;
    }
    if (args.Length > 0 && args[0] == "system")
    {
        SystemCommands.Run(args);
        return 0;
    }
    var options = Options.Parse(args);
    if (options.Help)
    {
        Console.WriteLine("Planetfall  --seed <ulong>  --radius <metres>  --gravity <m/s^2>  --class <preset>  --orbit  --verify  --frames <count>  --capture <file.ppm>  --no-vsync  --show-ui  --mine-demo  --validation");
        Console.WriteLine("The seed selects the planet class unless --class is supplied as an override.");
        Console.WriteLine(string.Join(", ", Enum.GetNames<PlanetClass>()));
        Console.WriteLine("--atmosphere-reference <Earth|Mars|Venus|Titan|Jupiter|Neptune>  --sun-elevation <degrees>  --view-elevation <degrees>");
        Console.WriteLine("--clear-skies  --orbit-altitude <metres above the reference radius>");
        Console.WriteLine("--terrain-v4  --terrain-v5  --terrain-v6  --terrain-v7  --terrain-v8  --terrain-v9  --terrain-v10  --terrain-comparison <latitude,longitude> (standalone fixed-camera orbit)");
        Console.WriteLine("--geomorph-maps <directory> (headless diagnostic layers)");
        Console.WriteLine("--verify-terrain");
        Console.WriteLine("--terrain-slice <file.json> (headless field, LOD and liquid inspection)");
        Console.WriteLine("--landing-biome <BiomeId> selects a deterministic safe surface site; options: " + string.Join(", ", Enum.GetNames<BiomeId>()));
        Console.WriteLine("--flora-preview renders a Forest site without the landing vegetation clearing");
        Console.WriteLine("--no-session (skip world save and restore for this run)");
        Console.WriteLine("--rock-preview (start near a generated outcrop without loading or saving a session)");
        Console.WriteLine("--volcano-preview (frame the largest deterministic volcanic cone for landscape inspection)");
        Console.WriteLine("--monochrome-terrain (neutral terrain; disables surface assets, colors, atmosphere, and clouds)");
        SystemCommands.PrintHelp();
        return 0;
    }

    if (options.Verify)
    {
        Verify.Run();
        return 0;
    }

    var initialSystem = options.Coordinates is { } coordinates
        ? StellarSystemGenerator.Generate(new(coordinates, options.GalaxySeed)) : null;
    var simulationClock = new SimulationClock();
    var browser = new PlanetBrowser(options.Seed, initialSystem, options.SystemPreview, simulationClock);
    var legacySelection = new WorldSelection(options.Seed,0,options.ClassOverride);
    var selection = initialSystem is null ? legacySelection :
        WorldSelection.ForSystem(initialSystem, options.BodyId ?? initialSystem.Planets[0].Id.Body);
    var initialMode = options.SystemPreview ? WorldMode.SystemPreview :
        initialSystem is not null && !options.MineDemo ? WorldMode.SystemFlight :
        options.Orbit ? WorldMode.Orbit : WorldMode.LoadingSurface;
    var worldSession = new WorldSession(selection, initialMode);
    var body = CreateBody(selection, options.ComparisonDirection.HasValue
        ? (options.TerrainVersion ?? Planet.GeneratorVersion) : null);
    body.MonochromeTerrainEnabled = options.MonochromeTerrain;
    if (options.MonochromeTerrain)
    {
        body.EnvironmentalColorsEnabled = false;
        body.EnvironmentalObjectsEnabled = false;
    }
    if (options.GeomorphologyMaps is string maps)
    {
        GeomorphologyMaps.Write(body, maps);
        return 0;
    }
    var comparisonReference = options.ComparisonDirection.HasValue ? CreateBody(selection, Planet.LegacyTerrainVersion) : null;
    var profile = body.Profile;
    var terrain = new TerrainState(body);
    if (!options.NoSession && !options.ComparisonDirection.HasValue) worldSession.TryRestoreTerrain(selection, terrain);
    if (options.TerrainSlice is { } slice)
    {
        if (!body.Profile.Solid) throw new ArgumentException("Terrain slices require a solid planet.");
        var camera = new PlanetCamera(body.Landing + body.Landing.Unit * 2, body.Heading, body.Landing.Unit, false, 0);
        TerrainDiagnostics.Write(slice, terrain, camera, body.Landing);
        return 0;
    }
    var window = VeldridStartup.CreateWindow(new WindowCreateInfo(100,90,1280,770,WindowState.Normal,"Planetfall"));
    try
    {
        using var device = VeldridStartup.CreateGraphicsDevice(window,
            new GraphicsDeviceOptions(options.Validation, PixelFormat.R32_Float, !options.NoVsync, ResourceBindingModel.Improved, true, false),
            GraphicsBackend.Vulkan);
        Console.WriteLine($"{device.BackendType} ?? {device.DeviceName} ?? {body.Class} ?? seed {body.Seed} ?? radius {body.Radius:N0} m");
        Console.WriteLine($"Atmosphere: {profile.Air.ReferencePressure:G5} Pa ?? Sun elevation {options.SunElevation:G4}?? at landing");
        if (body.Profile.Solid)
        {
            var environment = PlanetEnvironment.Sample(body, body.Landing.Unit);
            var direction = body.Landing.Unit;
            Console.WriteLine($"Landing environment: {environment.PrimaryBiome} ?? suitability {environment.BiologicalSuitability:F2} ?? moisture {environment.Moisture:F2} ?? direction ({direction.X:F3},{direction.Y:F3},{direction.Z:F3})");
        }
        using var gui = new ImGuiRenderer(device,device.MainSwapchain.Framebuffer.OutputDescription,window.Width,window.Height);
        PlanetBrowser.Style(gui);
        Action<CommandList> overlay = commands => gui.Render(device,commands);
        using var renderer = new VulkanPlanetRenderer(device,terrain)
            { SunElevation = options.SunElevation, CloudsEnabled = !options.ClearSkies && !options.MonochromeTerrain,
                AtmosphereEnabled = !options.MonochromeTerrain };
        var localStar = new LocalStarSimulation();
        var visited = new Dictionary<WorldSelection,TerrainState> { [selection] = terrain };
        FlightSystem? flightScene = initialSystem is null ? null : new(initialSystem);
        SystemFlight? flight = null;
        PlanetCamera? parkedShipCamera = null;
        WorldSelection? parkedShipWorld = null;
        int parkedShipReference = -1;
        int localReference = flightScene?.Find(new(FlightTargetKind.Body, selection.Slot)) ?? -1;
        window.Resized += () =>
        {
            if (window.Width > 0 && window.Height > 0)
            {
                device.MainSwapchain.Resize((uint)window.Width,(uint)window.Height);
                gui.WindowResized(window.Width,window.Height);
            }
        };
        var walker = new Walker(terrain);
        if (options.LandingBiome is { } landingBiome)
        {
            if (options.FloraPreview && !profile.Solid)
                throw new ArgumentException("--flora-preview requires a solid planetary surface.");
            var direction = body.FindLandingDirection(landingBiome);
            body.EnvironmentalLandingDirection = options.FloraPreview ? -direction : direction;
            var point = body.Surface(direction);
            var heading = (body.Heading - direction * Double3.Dot(body.Heading, direction)).Unit;
            walker = new Walker(terrain, point, heading);
            var environment = PlanetEnvironment.Sample(body, direction);
            var landingMorphology = body.InspectGeomorphology(direction);
            Console.WriteLine(FormattableString.Invariant(
                $"Selected {landingBiome} landing ?? primary {environment.PrimaryBiome} ?? weight {environment.Weight(landingBiome):F2} ?? moisture {environment.Moisture:F2} ?? local slope {body.SurfaceSlopeAt(direction):F3} (regional {landingMorphology?.Slope ?? environment.Slope:F3}) ?? elevation {body.Height(direction):F1} m"));
        }
        if (options.RockPreview)
        {
            if (!profile.Solid || body.TerrainVersion < Planet.RockTerrainVersion)
                throw new ArgumentException($"--rock-preview requires a solid terrain world at version {Planet.RockTerrainVersion} or later.");
            var radial = body.Landing.Unit;
            var east = Double3.Cross(radial, body.Heading).Unit;
            Double3 target = radial;
            double strongest = 0;
            for (int x = -30; x <= 30; x += 3)
            for (int y = -30; y <= 30; y += 3)
            {
                var direction = (body.Landing + body.Heading * x + east * y).Unit;
                double strength = body.RockOutcropHeight(direction);
                if (strength <= strongest) continue;
                strongest = strength;
                target = direction;
            }
            if (strongest < .2) throw new InvalidOperationException("No visible outcrop near the landing site for this seed.");
            var targetPoint = body.Surface(target);
            var heading = (body.Heading - target * Double3.Dot(body.Heading, target)).Unit;
            var previewEye = targetPoint + target * 22 + heading * 26;
            var toward = targetPoint - previewEye;
            var tangent = toward - target * Double3.Dot(toward, target);
            walker = new Walker(terrain, previewEye, tangent.Unit);
            double elevation = Math.Atan2(Double3.Dot(toward, target), tangent.Length);
            walker.Aim(0, elevation - walker.Pitch);
            Console.WriteLine(FormattableString.Invariant($"Rock preview: outcrop {strongest:F2} m, camera distance {(targetPoint-walker.Eye).Length:F2} m, view elevation {elevation * 180 / Math.PI:F1} deg"));
        }
        if (options.VolcanoPreview)
        {
            if (!profile.Solid || body.TerrainVersion < Planet.LandscapeTerrainVersion)
                throw new ArgumentException($"--volcano-preview requires solid landscape terrain version {Planet.LandscapeTerrainVersion} or later.");
            var cone = body.LargestVolcano ?? throw new InvalidOperationException("This seed generated no volcanic cones.");
            var target = cone.Center.Unit;
            var targetPoint = body.Surface(target);
            var heading = (body.Heading - target * Double3.Dot(body.Heading, target)).Unit;
            double altitude = Math.Max(120, cone.HeightMetres * .10);
            double distance = cone.RadiusMetres * .95;
            var previewEye = targetPoint + target * altitude + heading * distance;
            var toward = targetPoint - previewEye;
            var tangent = toward - target * Double3.Dot(toward, target);
            walker = new Walker(terrain, previewEye, tangent.Unit);
            double elevation = Math.Atan2(Double3.Dot(toward, target), tangent.Length);
            walker.Aim(0, elevation - walker.Pitch);
            Console.WriteLine(FormattableString.Invariant($"Volcano preview: cone radius {cone.RadiusMetres:N0} m, height {cone.HeightMetres:N0} m, sampled relief {body.VolcanicReliefAt(target):N0} m, camera distance {(targetPoint-walker.Eye).Length:N0} m, aim alignment {Double3.Dot(walker.Look, (targetPoint-walker.Eye).Unit):F3}"));
        }
        if (options.ViewElevation is double viewElevation) walker.Aim(0,viewElevation*Math.PI/180-walker.Pitch);
        if (options.MineDemo)
        {
            if (!profile.Solid || options.Orbit)
                throw new ArgumentException("--mine-demo requires a solid planet in surface mode.");
            walker.Aim(0,-.63);
        }
        bool orbit = options.Orbit || !profile.Solid || initialSystem is not null && !options.MineDemo;
        var orbitView = new OrbitView(options.ComparisonDirection ?? body.ObservationDirection,options.OrbitAltitude,
            options.Orbit || initialSystem is not null && orbit ? options.ViewElevation : null, comparisonReference?.Heading);
        LandingApproach? approach = null;
        bool showBrowser = options.ShowUi || options.SystemPreview ||
            initialSystem is null && options.Frames == 0 && !options.MineDemo;
        bool captured = false, jump = false, mining = false;
        Double3? levelPoint = null, levelNormal = null;
        bool orbitDragging = false, waitForDescentRelease = false;
        double accumulator = 0, cooldown = 0;
        float miningPulse = 0;
        var clock = Stopwatch.StartNew();
        var measurement = new FrameMeasurement();
        var descentMeasurement = new FrameMeasurement();
        double? miningStarted = null;
        bool descentTrace = Environment.GetEnvironmentVariable("PLANETFALL_DESCENT_TRACE") == "1";
        double? descentTraceStart = null;
        double nextDescentTrace = 0;
        int descentCapture = 0;
        var held = new HashSet<Key>();
        var pressed = new HashSet<Key>();
        double previous = 0, nextTitle = 0, lastFpsSample = clock.Elapsed.TotalSeconds;
        int presentedFrames = 0;
        const double step = 1.0 / 120;

        CaptureMouse(!orbit && !showBrowser && options.Frames == 0);
        if (initialSystem is not null && !options.SystemPreview && !options.MineDemo)
        {
            LaunchFlight(orbitView.Camera(body));
            if (options.AimAt is { } pointing)
            {
                int target = flightScene!.Find(pointing);
                if (target < 0) throw new ArgumentException($"The requested sky target {pointing.Id} does not exist.");
                flight!.AimAt(target);
            }
            if (options.Destination is { } requested)
            {
                int target = flightScene!.Find(requested);
                if (target < 0) throw new ArgumentException($"The requested flight destination {requested.Id} does not exist.");
                flight!.Choose(target, true);
            }
            SetBrowser(options.ShowUi);
        }
        while (window.Exists)
        {
            double now = clock.Elapsed.TotalSeconds;
            double dt = Math.Clamp(now-previous,0,.065);
            previous = now;
            var input = window.PumpEvents();
            if (!window.Exists) break;

            foreach (var key in input.KeyEvents)
            {
                if (!key.Down) { pressed.Remove(key.Key); held.Remove(key.Key); continue; }
                if (!pressed.Add(key.Key)) continue;
                if (!showBrowser) held.Add(key.Key);
                switch (key.Key)
                {
                    case Key.F1:
                        SetBrowser(!showBrowser);
                        break;
                    case Key.Escape:
                        if (showBrowser && ImGui.GetIO().WantTextInput) break;
                        if (showBrowser || captured) SetBrowser(!showBrowser);
                        else window.Close();
                        break;
                    case Key.F when flight is null && flightScene is not null && approach is null:
                        if (orbit) LaunchFlight(orbitView.Camera(body));
                        else if (parkedShipCamera is PlanetCamera boardCamera &&
                            parkedShipWorld == selection && parkedShipReference == localReference &&
                            (walker.Eye-boardCamera.Eye).Length <= 25)
                            LaunchFlight(boardCamera);
                        SetBrowser(false);
                        break;
                    case Key.G when flight is not null && !showBrowser:
                        flight.GuideAhead();
                        break;
                    case Key.Tab when flight is not null && !showBrowser:
                        flight.CycleTarget();
                        break;
                    case Key.Tab when flight is null && !showBrowser && profile.Solid:
                        if (!orbit) ReturnToOrbit();
                        break;
                    case Key.L when flight is not null && !showBrowser:
                        flight.RequestLanding();
                        break;
                    case Key.F when flight is not null && flight.Landed && profile.Solid:
                        ExitShip();
                        break;
                    case Key.R when !showBrowser && approach is null:
                        walker = new Walker(terrain);
                        if (flight is null && !orbit) worldSession.BeginSurfaceLoad();
                        break;
                    case Key.Space when !showBrowser && !orbit && approach is null:
                        jump = true;
                        break;
                }
            }
            if (!window.Exists) break;
            if (!window.Focused || window.WindowState == WindowState.Minimized)
            {
                mining = false;
                orbitDragging = false;
                held.Clear();
                pressed.Clear();
                if (captured) CaptureMouse(false);
            }
            else if (flight is not null && !showBrowser && !captured && options.Frames == 0)
                CaptureMouse(true);
            foreach (var mouse in input.MouseEvents)
            {
                if (mouse.MouseButton == MouseButton.Right)
                {
                    if (!mouse.Down) orbitDragging = false;
                    else if (orbit && (!showBrowser || input.MousePosition.X < window.Width-PlanetBrowser.Width(window.Width)-12))
                        orbitDragging = true;
                }
                if (showBrowser || approach is not null || mouse.MouseButton != MouseButton.Left) continue;
                if (!captured && !orbit && mouse.Down) CaptureMouse(true);
                else mining = mouse.Down && captured;
            }

            gui.Update((float)Math.Max(dt,.001),input);
            bool pointerDescent = false;
            if (flight is null && showBrowser)
            {
                var action = browser.Draw(selection,terrain,walker,renderer,orbit,
                    !orbit && worldSession.Mode == WorldMode.LoadingSurface,approach,orbitView.Camera(body).Eye.Unit);
                if (action.FlightDestination is { } destination && flightScene is not null &&
                    destination.Location == selection.Location && approach is null)
                {
                    LaunchFlight(orbit ? orbitView.Camera(body) : SurfaceCamera());
                    bool transfers = destination != selection;
                    flight!.Choose(flightScene.Find(new(FlightTargetKind.Body, destination.Slot)), transfers);
                    SetBrowser(!transfers);
                }
                else if (action.World is WorldSelection requested && requested != selection) SelectWorld(requested);
                else if (action.ReturnToOrbit) ReturnToOrbit();
                pointerDescent = action.DescendHeld;
                if (action.Close) SetBrowser(false);
            }
            bool systemPreview = flight is null && showBrowser && browser.ShowingOrbits;
            bool keyboardDescent = flight is null && !systemPreview && pressed.Contains(Key.Space) && !ImGui.GetIO().WantTextInput;
            if (systemPreview) waitForDescentRelease = true;
            else if (!keyboardDescent && !pointerDescent) waitForDescentRelease = false;
            bool descendHeld = !systemPreview && window.Focused && !waitForDescentRelease && (keyboardDescent || pointerDescent);
            if (descentTrace && (descentTraceStart.HasValue || renderer.Ready))
            {
                if (!descentTraceStart.HasValue) descentMeasurement.Reset(clock.Elapsed.TotalMilliseconds);
                descentTraceStart ??= now;
                descendHeld = true;
            }
            simulationClock.Advance(dt);

            if (orbit && descendHeld && profile.Solid && flightScene is null)
                BeginLanding();
            if (flight is not null)
            {
                if (!showBrowser)
                {
                    double yaw = OrbitAxis(Key.Right, Key.Left) * dt * 1.35;
                    double pitch = OrbitAxis(Key.Up, Key.Down) * dt * 1.35;
                    if (captured) { yaw += window.MouseDelta.X * .0024; pitch -= window.MouseDelta.Y * .0024; }
                    if (yaw != 0 || pitch != 0) flight.Rotate(yaw, pitch);
                }
                SystemFlight.Surface? surface = profile.Solid && flight.DetailBody == localReference
                    ? new(localReference, terrain) : null;
                int lift = (held.Contains(Key.Space) || held.Contains(Key.E) ? 1 : 0) -
                    (held.Contains(Key.ControlLeft) || held.Contains(Key.Q) ? 1 : 0);
                int flightSubsteps = Math.Max(1,(int)Math.Ceiling(dt/(1.0/60)));
                double flightStep = dt/flightSubsteps;
                for (int i = 0; i < flightSubsteps; i++)
                    flight.Step(flightStep, Axis(Key.W,Key.S), Axis(Key.D,Key.A), lift, held.Contains(Key.ShiftLeft), surface,
                        held.Contains(Key.B), simulationClock.Seconds);
                float detail = flight.DetailWeight;
                if (detail > 0 && localReference != flight.DetailBody)
                    BindFlightTerrain(flight.DetailBody);
                renderer.SystemView = flight.Scene.View(localReference, localReference == flight.DetailBody ? detail : 0);
                if (FlightHud.Draw(flight, simulationClock, showBrowser)) SetBrowser(false);
            }
            else if (flightScene is not null)
            {
                flightScene.Update(simulationClock.Seconds);
                renderer.SystemView = flightScene.View(localReference, 1);
            }
            else renderer.SystemView = localStar.View(comparisonReference ?? body,
                comparisonReference is null ? simulationClock.Seconds : 0, options.SunElevation,
                options.ComparisonDirection ?? (options.LandingBiome.HasValue ? walker.Feet.Unit : null));
            if (flight is null && orbit && !systemPreview)
            {
                if (!ImGui.GetIO().WantTextInput)
                    orbitView.Rotate(OrbitAxis(Key.Right,Key.Left)*dt*.76,OrbitAxis(Key.Up,Key.Down)*dt*.76);
                if (orbitDragging && input.IsMouseDown(MouseButton.Right))
                    orbitView.Rotate(-window.MouseDelta.X*.005,window.MouseDelta.Y*.005);
            }
            else if (flight is null && captured)
                walker.Aim(window.MouseDelta.X*.0024,-window.MouseDelta.Y*.0024);

            if (systemPreview) worldSession.EnterPreview();
            else if (flight is not null) worldSession.EnterSystemFlight();
            else if (approach is not null) worldSession.BeginLanding();
            else if (orbit) worldSession.EnterOrbit();
            bool surfaceReady = flight is null && !systemPreview && !orbit && approach is null &&
                worldSession.UpdateSurfaceCoverage(renderer.CoversSurface(walker.Eye));
            accumulator += dt;
            while (accumulator >= step)
            {
                accumulator -= step;
                if (surfaceReady)
                    walker.Step(new(Axis(Key.D,Key.A),Axis(Key.W,Key.S),held.Contains(Key.ShiftLeft),jump,held.Contains(Key.Space)),step);
                jump = false;
            }

            cooldown -= dt;
            miningPulse = Math.Max(0,miningPulse - (float)dt*3.3f);
            if (!held.Contains(Key.Y) || showBrowser || !surfaceReady)
                levelPoint = levelNormal = null;
            if (!showBrowser && surfaceReady && mining && cooldown <= 0)
            {
                if (walker.Mine()) miningPulse = 1;
                cooldown = .19;
            }
            if (!showBrowser && surfaceReady && held.Contains(Key.T) && cooldown <= 0)
            {
                if (terrain.Deposit(walker.Eye, walker.Look)) miningPulse = 1;
                cooldown = .19;
            }
            if (!showBrowser && surfaceReady && held.Contains(Key.Y) && cooldown <= 0 &&
                terrain.Raycast(walker.Eye, walker.Look, 8, out var levelHit))
            {
                if (levelPoint is null)
                {
                    levelPoint = levelHit;
                    levelNormal = TerrainField.Gradient(body, levelHit, terrain.Snapshot(levelHit, .2)).Unit;
                }
                if ((levelHit - walker.Eye).Length > 3.8 && levelNormal is { } normal && normal.Length > .9)
                {
                    terrain.Level(levelHit, 2.2, levelPoint.Value, normal);
                    miningPulse = 1;
                }
                cooldown = .19;
            }

            if (window.WindowState == WindowState.Minimized)
            {
                Thread.Sleep(20);
                continue;
            }

            var orbitalCamera = orbitView.Camera(body);
            var surfaceCamera = SurfaceCamera();
            if (!systemPreview) approach?.Advance(dt,descendHeld,renderer.CoversSurface(walker.Eye));
            if (approach is { Arrived: true } && renderer.CoversSurface(walker.Eye))
            {
                approach = null;
                worldSession.EnterSurface();
                held.Clear();
                CaptureMouse(!showBrowser && window.Focused);
            }
            var desiredCamera = flight?.Camera(localReference,
                    profile.Solid && flight.Altitude < PatchStream.SurfaceCameraTransitionAltitude) ??
                approach?.Camera ?? (orbit ? orbitalCamera : surfaceCamera);
            if (!systemPreview && (flight is null || renderer.SystemView?.TerrainWeight > 0)) renderer.Update(desiredCamera);
            bool loadingSurface = flight is null && !systemPreview && approach is null && !orbit &&
                !options.VolcanoPreview && !worldSession.UpdateSurfaceCoverage(renderer.CoversSurface(walker.Eye));
            var camera = loadingSurface ? orbitalCamera : desiredCamera;
            if (flight is null && showBrowser)
                camera = camera with { HorizontalOffset = -Math.Clamp((PlanetBrowser.Width(window.Width)+12) / window.Width,0,.55f) };
            bool nearParkedShip = flight is null && parkedShipCamera is PlanetCamera hintCamera &&
                parkedShipWorld == selection && parkedShipReference == localReference &&
                (walker.Eye-hintCamera.Eye).Length <= 25;
            if (now >= nextTitle)
            {
                double elapsed = now - lastFpsSample;
                string fps = presentedFrames > 0 && elapsed > 0 ? $"{presentedFrames / elapsed:F0} FPS" : "-- FPS";
                lastFpsSample = now;
                presentedFrames = 0;
                window.Title = $"Planetfall  |  {fps}  |  {body.Class}  ??  {body.Radius:N0} m  ??  seed {body.Seed}  |  " +
                    (flight is not null ? flight.Landed ? "Landed  ??  Press F to exit" :
                        flight.GroundContact ? "Surface contact" : "System flight" :
                        systemPreview ? "System orbit preview" : approach is not null
                        ? $"{(approach.HoldingForTerrain ? "Holding for terrain" : approach.IsHeld ? "Descending" : "Descent stopped")}  ??  {approach.RemainingAltitude:N0} m  ??  LOD {renderer.DeepestLevel}" +
                            (showBrowser ? "" : "   Hold Space to descend   Tab abort")
                        : orbit ? flightScene is not null ? "F resume free flight" :
                            "RMB drag / arrows rotate" + (profile.Solid ? "   Hold Space to land" : "") :
                        loadingSurface ? "Loading landing terrain???" : walker.Swimming
                        ? "WASD swim   Hold Space to surface   LMB mine   Tab orbit   R respawn"
                        : "WASD move   Shift sprint   Space jump   LMB mine   Tab orbit   R respawn") +
                    (nearParkedShip ? "   F board ship" : "") +
                    $"   F1 browser  |  {(simulationClock.Paused ? "Universe paused" : simulationClock.RateLabel)}  |  {renderer.TileCount} patches";
                nextTitle = now + .5;
            }
            if (options.MineDemo && renderer.Ready && terrain.Revision == 0)
            {
                miningStarted = clock.Elapsed.TotalMilliseconds;
                if (!walker.Mine()) throw new InvalidOperationException("Demo mining ray missed.");
                Console.WriteLine(FormattableString.Invariant(
                    $"Mining input and terrain state: {clock.Elapsed.TotalMilliseconds-miningStarted.Value:F1} ms"));
                miningPulse = 1;
                measurement.Reset(miningStarted.Value);
                renderer.Draw(camera,(float)now,overlay);
                presentedFrames++;
                continue;
            }
            renderer.Draw(camera,(float)now,overlay,overlayOnly: systemPreview);
            if (descentTraceStart is double traceStart && now >= nextDescentTrace)
            {
                Console.WriteLine(FormattableString.Invariant($"Descent trace {now-traceStart:F1}s altitude={approach?.RemainingAltitude ?? 0:F0}m LOD={renderer.DeepestLevel} patches={renderer.TileCount} volume={renderer.VolumeTileCount} ready={renderer.Ready}"));
                nextDescentTrace = now + 1;
                if (approach is null && !orbit || now-traceStart > 60)
                {
                    descentMeasurement.Report(renderer,terrain.Revision,window.Width,window.Height,!options.NoVsync,"descent trace");
                    break;
                }
            }
            if (descentTraceStart.HasValue) descentMeasurement.Record(true,clock.Elapsed.TotalMilliseconds);
            if (descentTraceStart is double captureStart && now-captureStart >= descentCapture * 5 && descentCapture <= 4)
            {
                Directory.CreateDirectory("artifacts/descent-trace");
                renderer.Capture($"artifacts/descent-trace/{descentCapture++:D2}.ppm",camera,(float)now);
            }
            if (miningStarted is double started && renderer.PublishedTerrainRevision == terrain.Revision)
            {
                Console.WriteLine(FormattableString.Invariant(
                    $"Mining input to first updated present: {clock.Elapsed.TotalMilliseconds-started:F1} ms"));
                miningStarted = null;
            }
            presentedFrames++;
            if (options.Frames > 0)
            {
                bool settled = flight is not null ? !options.Destination.HasValue || flight.Arrived :
                    systemPreview || (options.MineDemo ? terrain.Revision > 0 && !miningStarted.HasValue : renderer.Ready) &&
                        !loadingSurface && approach is null;
                measurement.Record(settled,clock.Elapsed.TotalMilliseconds);
                if (measurement.Frames >= options.Frames)
                {
                    measurement.Report(renderer,terrain.Revision,window.Width,window.Height,!options.NoVsync);
                    if (options.Capture is string path)
                    {
                        // ImGui consumes its draw lists when presented, so build the same panel for the capture.
                        gui.Update(1f / 60f,input);
                        if (flight is not null) FlightHud.Draw(flight, simulationClock, showBrowser);
                        else if (showBrowser) browser.Draw(selection,terrain,walker,renderer,orbit,loadingSurface,approach,
                            orbitView.Camera(body).Eye.Unit);
                        renderer.Capture(path,camera,options.ComparisonDirection.HasValue ? 0 : (float)now,overlay,
                            overlayOnly: systemPreview, measureOffscreen: options.ComparisonDirection.HasValue);
                    }
                    break;
                }
            }
        }

        void SelectWorld(WorldSelection requested)
        {
            // The standalone preset browser is the only direct body switch. Generated destinations use flight input.
            if (requested.Location is not null || flightScene is not null) return;
            renderer.SystemView = null;
            BindTerrain(requested);
            orbitView = new OrbitView(body.ObservationDirection);
            ReturnToOrbit();
        }

        void BindTerrain(WorldSelection requested)
        {
            if (!options.NoSession) worldSession.SaveTerrain(selection, terrain);
            if (!visited.TryGetValue(requested,out var next))
            {
                next = new TerrainState(CreateBody(requested));
                if (!options.NoSession) worldSession.TryRestoreTerrain(requested, next);
                visited.Add(requested,next);
            }
            selection = requested;
            terrain = next;
            body = next.Planet;
            profile = body.Profile;
            renderer.SetTerrain(next);
            walker = new Walker(next);
            accumulator = 0;
            miningPulse = 0;
            cooldown = 0;
            nextTitle = 0;
        }

        void BindFlightTerrain(int index)
        {
            var scene = flightScene!;
            BindTerrain(WorldSelection.ForSystem(scene.System, scene.Targets[index].Id.Id));
            localReference = index;
        }

        void LaunchFlight(PlanetCamera camera)
        {
            if (flightScene is null) return;
            camera = SystemFlight.BoardingCamera(camera,body);
            flightScene.Update(simulationClock.Seconds);
            flight = new(flightScene, localReference, camera, simulationClock.Seconds);
            orbit = true;
            approach = null;
            measurement.Reset(clock.Elapsed.TotalMilliseconds);
        }

        void ExitShip()
        {
            if (flight is null || !flight.Landed || !profile.Solid) return;
            var shipCamera = flight.Camera(localReference,true);
            parkedShipCamera = shipCamera;
            parkedShipWorld = selection;
            parkedShipReference = localReference;
            var radial = shipCamera.Eye.Unit;
            var landing = body.Surface(shipCamera.Eye);
            if (body.LiquidAt(landing.Unit) is { Radius: var sea } && sea > landing.Length)
                landing = radial * sea;
            walker = new Walker(terrain,landing,shipCamera.Look);
            double pitch = Math.Asin(Math.Clamp(Double3.Dot(shipCamera.Look,walker.Up),-1,1));
            walker.Aim(0,pitch-walker.Pitch);
            flight = null;
            approach = null;
            orbit = false;
            worldSession.BeginSurfaceLoad();
            SetBrowser(false);
        }

        void SetBrowser(bool visible)
        {
            showBrowser = visible;
            held.Clear();
            jump = false;
            mining = false;
            CaptureMouse(!visible && (flight is not null || !orbit && approach is null) && window.Focused);
        }

        void BeginLanding()
        {
            var start = orbitView.Camera(body);
            var target = LandingApproach.PickTarget(terrain,start);
            walker = new Walker(terrain, target, start.Up);
            walker.LookDown();
            approach = new LandingApproach(start,target,walker.Eye);
            orbit = false;
            orbitDragging = false;
            measurement.Reset(clock.Elapsed.TotalMilliseconds);
            jump = false;
            mining = false;
            CaptureMouse(false);
        }

        void ReturnToOrbit()
        {
            approach = null;
            orbit = true;
            worldSession.EnterOrbit();
            orbitDragging = false;
            waitForDescentRelease = true;
            measurement.Reset(clock.Elapsed.TotalMilliseconds);
            jump = false;
            mining = false;
            CaptureMouse(false);
        }

        PlanetCamera SurfaceCamera() => new(walker.Eye,walker.Look,walker.ViewUp,false,miningPulse);

        void CaptureMouse(bool value)
        {
            Sdl2Native.SDL_SetRelativeMouseMode(value);
            captured = value;
        }

        int Axis(Key positive, Key negative) => (held.Contains(positive) ? 1 : 0) - (held.Contains(negative) ? 1 : 0);
        int OrbitAxis(Key positive, Key negative) => (pressed.Contains(positive) ? 1 : 0) - (pressed.Contains(negative) ? 1 : 0);
        return 0;
    }
    finally
    {
        if (!options.NoSession && !options.ComparisonDirection.HasValue) worldSession.SaveTerrain(selection, terrain);
        if (window.Exists) window.Close();
    }

    Planet CreateBody(WorldSelection world, int? version = null)
    {
        int terrainVersion = version ?? options.TerrainVersion ??
            (options.NoSession ? Planet.GeneratorVersion : worldSession.TerrainVersion(world));
        if (world.Location is { } location)
        {
            var system = browser.GetSystem(location);
            if (!system.TryGetBody(world.Slot, out var parameters))
                throw new ArgumentException($"Body {world.Slot} does not exist in system {location.Coordinates}.");
            return Planet.FromSystem(parameters, terrainVersion);
        }
        return Planet.Create(new(world.SystemSeed,world.Slot),world.PresetSeed,options.Radius,options.Gravity,world.ClassOverride,
            world == legacySelection ? options.AtmosphereReference : null, terrainVersion);
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex);
    return 1;
}

internal sealed record Options(ulong Seed, double? Radius, double? Gravity, PlanetClass? ClassOverride, bool Orbit, bool Verify,
    int Frames, string? Capture, bool Help, bool Validation, bool MineDemo, bool ShowUi, bool NoVsync,
    AtmosphereReference? AtmosphereReference = null, double SunElevation = 39, double? ViewElevation = null,
    bool ClearSkies = false, double? OrbitAltitude = null, GalacticCoordinates? Coordinates = null,
    ulong GalaxySeed = 0, uint? BodyId = null, bool SystemPreview = false, bool Flight = false,
    FlightTargetId? Destination = null, FlightTargetId? AimAt = null, int? TerrainVersion = null,
    Double3? ComparisonDirection = null, string? GeomorphologyMaps = null,
    string? TerrainSlice = null, bool NoSession = false, bool RockPreview = false,
    BiomeId? LandingBiome = null, bool MonochromeTerrain = false, bool FloraPreview = false,
    bool VolcanoPreview = false)
{
    public static Options Parse(string[] args)
    {
        var options = new Options(12345,null,null,null,false,false,0,null,false,false,false,false,false);
        bool explicitSeed = false, explicitGalaxy = false;
        for (int i = 0; i < args.Length; i++)
        {
            string flag = args[i];
            string Value() => ++i < args.Length ? args[i] : throw new ArgumentException($"Missing value for {flag}.");
            double Elevation(double maximum)
            {
                double degrees = double.Parse(Value(),CultureInfo.InvariantCulture);
                if (!double.IsFinite(degrees) || degrees < -90 || degrees > maximum)
                    throw new ArgumentOutOfRangeException(flag,$"Elevation must be between -90 and {maximum} degrees.");
                return degrees;
            }
            switch (flag)
            {
                case "--seed":
                    explicitSeed = true;
                    options = options with { Seed = ulong.Parse(Value(), CultureInfo.InvariantCulture) };
                    break;
                case "--system": options = options with { Coordinates = SystemCommands.ParseCoordinates(Value()) }; break;
                case "--system-preview": options = options with { SystemPreview = true }; break;
                case "--flight": options = options with { Flight = true }; break;
                case "--destination": options = options with { Destination = FlightTargetId.Parse(Value()) }; break;
                case "--aim-at": options = options with { AimAt = FlightTargetId.Parse(Value()) }; break;
                case "--galaxy-seed":
                    explicitGalaxy = true;
                    options = options with { GalaxySeed = ulong.Parse(Value(), CultureInfo.InvariantCulture) };
                    break;
                case "--body": options = options with { BodyId = uint.Parse(Value(), CultureInfo.InvariantCulture) }; break;
                case "--gravity": options = options with { Gravity = double.Parse(Value(),CultureInfo.InvariantCulture) }; break;
                case "--radius": options = options with { Radius = double.Parse(Value(), CultureInfo.InvariantCulture) }; break;
                case "--atmosphere-reference":
                    string reference = Value();
                    if (!Enum.TryParse<AtmosphereReference>(reference,true,out var analog) || !Enum.IsDefined(analog))
                        throw new ArgumentException($"Unknown atmosphere reference '{reference}'.");
                    options = options with { AtmosphereReference = analog };
                    break;
                case "--sun-elevation": options = options with { SunElevation = Elevation(90) }; break;
                case "--view-elevation": options = options with { ViewElevation = Elevation(85) }; break;
                case "--clear-skies": options = options with { ClearSkies = true }; break;
                case "--orbit-altitude":
                    double altitude = double.Parse(Value(),CultureInfo.InvariantCulture);
                    if (!double.IsFinite(altitude) || altitude <= 0 || altitude > 1e11)
                        throw new ArgumentOutOfRangeException(flag,"Orbit altitude must be positive and at most 1e11 metres.");
                    options = options with { OrbitAltitude = altitude, Orbit = true };
                    break;
                case "--class":
                    string name = Value();
                    if (!Enum.TryParse<PlanetClass>(name,true,out var type) || !Enum.IsDefined(type))
                        throw new ArgumentException($"Unknown planet class '{name}'.");
                    options = options with { ClassOverride = type };
                    break;
                case "--orbit": options = options with { Orbit = true }; break;
                case "--geomorph-maps": options = options with { GeomorphologyMaps = Value() }; break;
                case "--terrain-slice": options = options with { TerrainSlice = Value() }; break;
                case "--landing-biome":
                    string biome = Value();
                    if (!Enum.TryParse<BiomeId>(biome, true, out var landingBiome) || !Enum.IsDefined(landingBiome))
                        throw new ArgumentException($"Unknown landing biome '{biome}'.");
                    options = options with { LandingBiome = landingBiome };
                    break;
                case "--flora-preview":
                    options = options with { LandingBiome = BiomeId.Forest, NoSession = true, FloraPreview = true };
                    break;
                case "--terrain-v4": options = options with { TerrainVersion = Planet.LegacyTerrainVersion }; break;
                case "--terrain-v5": options = options with { TerrainVersion = Planet.RegionalTerrainVersion }; break;
                case "--terrain-v6": options = options with { TerrainVersion = Planet.InlandTerrainVersion }; break;
                case "--terrain-v7": options = options with { TerrainVersion = Planet.PreRockTerrainVersion }; break;
                case "--terrain-v8": options = options with { TerrainVersion = Planet.PreLandscapeTerrainVersion }; break;
                case "--terrain-v9": options = options with { TerrainVersion = Planet.PreviousGeneratorVersion }; break;
                case "--terrain-v10": options = options with { TerrainVersion = Planet.GeneratorVersion }; break;
                case "--terrain-comparison":
                    var site = Value().Split(',');
                    if (site.Length != 2 ||
                        !double.TryParse(site[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double latitude) ||
                        !double.TryParse(site[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double longitude) ||
                        !double.IsFinite(latitude) || !double.IsFinite(longitude) || Math.Abs(latitude) >= 90 || Math.Abs(longitude) > 180)
                        throw new ArgumentException("Expected latitude,longitude in degrees away from the poles.");
                    latitude *= Math.PI / 180;
                    longitude *= Math.PI / 180;
                    options = options with
                    {
                        Orbit = true,
                        ComparisonDirection = new(Math.Cos(latitude) * Math.Cos(longitude), Math.Sin(latitude),
                            Math.Cos(latitude) * Math.Sin(longitude))
                    };
                    break;
                case "--verify": options = options with { Verify = true }; break;
                case "--frames":
                    int frames = int.Parse(Value(),CultureInfo.InvariantCulture);
                    if (frames < 1) throw new ArgumentOutOfRangeException(nameof(frames));
                    options = options with { Frames = frames };
                    break;
                case "--capture": options = options with { Capture = Value() }; break;
                case "--mine-demo": options = options with { MineDemo = true }; break;
                case "--show-ui": options = options with { ShowUi = true }; break;
                case "--no-vsync": options = options with { NoVsync = true }; break;
                case "--no-session": options = options with { NoSession = true }; break;
                case "--monochrome-terrain": options = options with { MonochromeTerrain = true }; break;
                case "--rock-preview": options = options with { RockPreview = true, NoSession = true }; break;
                case "--volcano-preview": options = options with { VolcanoPreview = true, NoSession = true }; break;
                case "--validation": options = options with { Validation = true }; break;
                case "--help": case "-h": options = options with { Help = true }; break;
                default: throw new ArgumentException($"Unknown option '{flag}'. Use --help.");
            }
        }
        if (options.Coordinates is not null && (explicitSeed || options.Radius.HasValue || options.Gravity.HasValue ||
            options.ClassOverride.HasValue || options.AtmosphereReference.HasValue))
            throw new ArgumentException("--system uses generated physical parameters. Use --seed, --class, --radius, --gravity and --atmosphere-reference for presets.");
        if (options.ComparisonDirection.HasValue && options.Coordinates.HasValue)
            throw new ArgumentException("--terrain-comparison requires a standalone preset.");
        if (options.RockPreview && (options.Orbit || options.Coordinates.HasValue || options.MineDemo))
            throw new ArgumentException("--rock-preview requires a standalone surface view.");
        if (options.FloraPreview && (options.Orbit || options.Coordinates.HasValue || options.MineDemo))
            throw new ArgumentException("--flora-preview requires a standalone surface view.");
        if (options.VolcanoPreview && (options.Orbit || options.Coordinates.HasValue || options.MineDemo))
            throw new ArgumentException("--volcano-preview requires a standalone surface view.");
        bool flightRequested = options.Flight || options.Destination.HasValue || options.AimAt.HasValue;
        if (options.Coordinates is null && (explicitGalaxy || options.BodyId.HasValue || options.SystemPreview || flightRequested))
            throw new ArgumentException("Galaxy seeds, body IDs, previews and flight require --system X,Y,Z.");
        if (options.SystemPreview && options.MineDemo)
            throw new ArgumentException("--system-preview and --mine-demo open different views.");
        if (flightRequested && (options.SystemPreview || options.MineDemo))
            throw new ArgumentException("Start flight, the system preview or the mining demo in separate launches.");
        if (options.Capture is not null && options.Frames == 0) options = options with { Frames = 3 };
        return options;
    }
}





