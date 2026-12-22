using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;
using static Universe.Generation.StellarUnits;

internal static partial class Verify
{
    private static void VerifyStellarSystems()
    {
        var location = new StellarSystemLocation(new(-14, 0, long.MinValue), ulong.MaxValue);
        var reference = StellarSystemGenerator.Generate(location);
        _ = StellarSystemGenerator.Generate(new(new(0, 0, 0)));
        var repeated = StellarSystemGenerator.Generate(location);
        Require(reference.Seed == repeated.Seed && reference.Star == repeated.Star && reference.Zones == repeated.Zones &&
            reference.Planets.SequenceEqual(repeated.Planets) && reference.Moons.SequenceEqual(repeated.Moons) &&
            reference.Belts.SequenceEqual(repeated.Belts), "stellar generation is repeatable after generating other systems");
        Require(reference.Seed != (location with { GalaxySeed = 0 }).Seed &&
            reference.Seed != (location with { Coordinates = new(0, -14, long.MinValue) }).Seed,
            "galaxy seed and ordered signed coordinates enter the system seed");
        Require(GalacticCoordinates.TryParse(location.Coordinates.ToString(), out var coordinates) &&
            coordinates == location.Coordinates && !GalacticCoordinates.TryParse("1,2,3,4", out _), "coordinate parsing");

        int migrations = 0, moonCount = 0, beltCount = 0, redDwarfs = 0;
        var surfaceSamples = new Dictionary<PlanetClass, PlanetGenerationParams>();
        for (int x = 0; x < 4096; x++)
        {
            var system = StellarSystemGenerator.Generate(new(new(x, 0, 0)));
            var star = system.Star;
            var zones = system.Zones;
            double scale = Math.Sqrt(star.LuminositySolar);
            double starMass = star.MassSolar * SolarMassKg;
            if (star.SpectralClass == SpectralClass.M) redDwarfs++;
            Require(star.MetallicityFeH is >= -1 and <= .5 && star.LuminositySolar == Math.Pow(star.MassSolar, 3.5) &&
                zones.HabitableInnerAu == .95 * scale && zones.HabitableOuterAu == 1.37 * scale &&
                zones.FrostLineAu == 2.7 * scale && zones.SublimationRadiusAu > 0, "stellar scaling and thermal zones");
            Require(system.FormationSpacing is >= 1.4 and <= 2 && !system.Planets.IsEmpty, "formation spacing and planet population");
            for (int i = 0; i < system.Planets.Length; i++)
            {
                var body = system.Planets[i];
                var orbit = body.Orbit;
                surfaceSamples.TryAdd(body.SurfaceClass, body);
                CheckBody(system, body, starMass);
                Require(!body.IsMoon && orbit.Eccentricity is >= 0 and <= .045 &&
                    orbit.PeriapsisMetres > zones.SublimationRadiusAu * AstronomicalUnitMetres, "stellar orbit clearance");
                if (body.IsHotJupiter)
                {
                    migrations++;
                    double roche = 2.44 * body.RadiusMetres * Math.Cbrt(starMass / body.MassKg);
                    Require(i == 0 && body.FormationDistanceAu >= zones.FrostLineAu &&
                        orbit.PeriapsisMetres > roche && body.EquilibriumTemperatureKelvin >= 1000 &&
                        system.Moons.All(moon => moon.Orbit.ParentBody != body.Id.Body), "migration clears inner orbits and moons");
                }
                else
                {
                    Require(Near(orbit.SemiMajorAxisAu, body.FormationDistanceAu), "unmigrated formation orbit");
                    if (body.Family is PlanetFamily.GasGiant or PlanetFamily.IceGiant)
                        Require(body.FormationDistanceAu >= zones.FrostLineAu, "giants form beyond the frost line");
                }
                if (i == 0) continue;
                var inner = system.Planets[i - 1];
                double mutualHill = (orbit.SemiMajorAxisMetres + inner.Orbit.SemiMajorAxisMetres) * .5 *
                    Math.Cbrt((body.MassKg + inner.MassKg) / (3 * starMass));
                Require(orbit.PeriapsisMetres - inner.Orbit.ApoapsisMetres >= 4.5 * mutualHill * (1 - 1e-12),
                    "neighboring planets clear 4.5 mutual Hill radii");
                if (!inner.IsHotJupiter)
                    Require(Near(orbit.SemiMajorAxisMetres / inner.Orbit.SemiMajorAxisMetres, system.FormationSpacing),
                        "ordinary orbits preserve the geometric sequence");
            }

            foreach (var moon in system.Moons)
            {
                moonCount++;
                Require(system.TryGetBody(moon.Orbit.ParentBody ?? 0, out var parent) && !parent.IsMoon,
                    "moon parent is a surviving planet");
                CheckBody(system, moon, parent.MassKg);
                double roche = 2.44 * moon.RadiusMetres * Math.Cbrt(parent.MassKg / moon.MassKg);
                double hill = parent.Orbit.PeriapsisMetres * Math.Cbrt(parent.MassKg / (3 * starMass));
                Require(moon.Orbit.PeriapsisMetres > Math.Max(roche, parent.RadiusMetres + moon.RadiusMetres) &&
                    moon.Orbit.ApoapsisMetres < .31 * hill, "moon clears the parent and lies inside its Hill sphere");
            }

            foreach (var belt in system.Belts)
            {
                beltCount++;
                Require(belt.MassKg > 0 && belt.InnerRadiusAu < belt.OuterRadiusAu &&
                    (belt.Composition == BeltComposition.IceRich ? belt.InnerRadiusAu >= zones.FrostLineAu :
                        belt.OuterRadiusAu <= zones.FrostLineAu), "belt composition and radial extent");
                Require(system.Planets.All(planet =>
                {
                    double hill = planet.Orbit.SemiMajorAxisAu * Math.Cbrt(planet.MassKg / (3 * starMass));
                    return belt.InnerRadiusAu >= planet.Orbit.ApoapsisMetres / AstronomicalUnitMetres + 3 * hill ||
                        belt.OuterRadiusAu <= planet.Orbit.PeriapsisMetres / AstronomicalUnitMetres - 3 * hill;
                }), "asteroid belt clears all planetary orbits");
            }
        }
        Require(redDwarfs is > 2900 and < 3400 && migrations is > 0 and < 100 &&
            moonCount > 4096 && beltCount > 1000, "stellar mix, rare migration and populations");

        var filter = new StellarSystemFilter(SpectralClass.G, PlanetFamily.Rocky, MinimumMoons: 1,
            RequireBelt: true, RequireHabitableOrbit: true, RequireAtmosphere: true);
        var matches = StellarSystemQuery.Search(StellarSystemQuery.AlongX(default, 2048), 0, filter, 5).ToArray();
        Require(matches.Length == 5 && matches.All(system => system.Star.SpectralClass == SpectralClass.G &&
            !system.Belts.IsEmpty && !system.Moons.IsEmpty && system.Planets.Any(planet =>
                system.Zones.ContainsHabitableOrbit(planet.Orbit) && planet.Family == PlanetFamily.Rocky &&
                planet.Atmosphere.IsPresent)), "bounded query combines criteria on the same planet");
        var sample = StellarSystemGenerator.Generate(new(new(0, 0, 0)));
        foreach (var parameters in surfaceSamples.Values.Concat(sample.Moons))
        {
            var world = Planet.Create(parameters);
            Require(world.Seed == parameters.Seed && world.Id == parameters.Id && world.Class == parameters.SurfaceClass &&
                world.Radius == parameters.RadiusMetres && world.Gravity == parameters.Gravity &&
                world.Profile.Air.ReferencePressure == parameters.Atmosphere.ReferencePressurePascals &&
                world.Profile.Air.ReferenceTemperature == parameters.Atmosphere.ReferenceTemperatureKelvin &&
                double.IsFinite(world.Height(Double3.XAxis)), "terrain and atmosphere consume the generated body");
        }
        VerifyOrbitPropagation();
        VerifySystemFlight();
        VerifyManualTransfer();
        VerifyManualSurfaceFlight();
        Console.WriteLine($"Verified 4,096 stellar systems, including {moonCount:N0} moons, {beltCount:N0} belts and {migrations:N0} hot Jupiters");
    }

    private static void VerifyOrbitPropagation()
    {
        var circular = new KeplerianOrbit(null, 10, 0, 400, Math.PI / 6, 0, 0, 0);
        var quarter = circular.PositionAtTime(100);
        Require((quarter - new Double3(0, 5, -5 * Math.Sqrt(3))).Length < 1e-12 &&
            (quarter - circular.PositionAtTime(-300)).Length < 1e-12, "inclined circular orbit and negative epoch wrap");

        foreach (double eccentricity in new[] { .045, .92 })
        {
            var ellipse = circular with
            {
                Eccentricity = eccentricity,
                AscendingNodeRadians = 1.3,
                ArgumentOfPeriapsisRadians = .62,
                MeanAnomalyAtEpochRadians = .3
            };
            const double anomaly = .74;
            double mean = anomaly - eccentricity * Math.Sin(anomaly);
            double time = (mean - ellipse.MeanAnomalyAtEpochRadians) * ellipse.PeriodSeconds / Math.Tau;
            var point = ellipse.PositionAtTime(time);
            Require((point - ellipse.PositionAtEccentricAnomaly(anomaly)).Length < 1e-12 &&
                (point - ellipse.PositionAtTime(time + 50 * ellipse.PeriodSeconds)).Length < 1e-11 &&
                Near(point.Length, ellipse.SemiMajorAxisMetres * (1 - eccentricity * Math.Cos(anomaly))),
                "Kepler propagation shares the guide coordinates and repeats by orbital period");
        }

        var system = StellarSystemGenerator.Generate(new(new(9, 0, 0)));
        var moon = system.Moons[0];
        uint parentId = moon.Orbit.ParentBody!.Value;
        double later = moon.Orbit.PeriodSeconds / 4;
        Require(system.TryGetPosition(parentId, later, out var parent) &&
            system.TryGetPosition(moon.Id.Body, later, out var movedMoon) &&
            system.TryGetPosition(moon.Id.Body, 0, out var initialMoon) &&
            (movedMoon - parent - moon.Orbit.PositionAtTime(later)).Length < 1e-3 &&
            (movedMoon - initialMoon).Length > 1_000 &&
            !system.TryGetPosition(uint.MaxValue, later, out _), "moon motion follows its moving planet in the stellar frame");
    }

    private static void VerifySystemFlight()
    {
        VerifySimulationClock();
        var scene = new FlightSystem(StellarSystemGenerator.Generate(new(new(9, 0, 0))));
        VerifyGravityAndBelts(scene);
        int source = scene.Find(new(FlightTargetKind.Body, 7));
        var sourceBody = scene.Targets[source];
        var initialCamera = new PlanetCamera(Double3.ZAxis * (sourceBody.Radius * 2.85),
            Double3.ZAxis * -1, Double3.YAxis, true, 0);
        var ship = new SystemFlight(scene, source, initialCamera, 0);
        Require((ship.Camera(source).Eye - initialCamera.Eye).Length < .001, "flight starts at the current camera");
        var takeoffCamera = initialCamera with { Eye = Double3.ZAxis * (sourceBody.Radius + 2) };
        var takeoff = new SystemFlight(scene, source, takeoffCamera, 0);
        takeoff.Choose(scene.Find(new(FlightTargetKind.Body, 1793)), true);
        takeoff.Step(.05, 0, 0, 0, false);
        double lift = takeoff.Camera(source).Eye.Length - takeoffCamera.Eye.Length;
        Require(lift is > 0 and < 4, "guided takeoff lifts continuously from the current surface position");
        scene.Update(0);
        foreach (var destination in new FlightTargetId[]
        {
            new(FlightTargetKind.Body, 1793), new(FlightTargetKind.Body, 1794),
            new(FlightTargetKind.Body, 4), new(FlightTargetKind.Star, 0),
            new(FlightTargetKind.Belt, 6), new(FlightTargetKind.Body, 8)
        })
        {
            int target = scene.Find(destination);
            Require(target >= 0, "flight destination exists");
            ship.Choose(target, true);
            for (int frame = 0; frame < 2400 && !ship.Arrived; frame++)
            {
                ship.Step(.05, 0, 0, 0, false);
                Require(double.IsFinite(ship.Position.Length) && double.IsFinite(ship.Look.Length), "flight pose remains finite");
            }
            Require(ship.Arrived && ship.Distance <= scene.Targets[target].ApproachRadius * 1.001,
                $"continuous flight reaches {scene.Targets[target].Label}");
            int reference = ship.DetailBody;
            var camera = ship.Camera(reference);
            var reconstructed = scene.Targets[reference].Center + scene.ToSystem(reference, camera.Eye);
            Require((ship.Position - reconstructed).Length < .002, "terrain rebasing preserves the ship's position");
        }
        var before = ship.Position;
        ship.Rotate(.10, .05);
        ship.Step(.05, 1, 0, 0, false);
        Require((ship.Position - before).Length > 0 && !ship.Guiding, "manual steering and thrust work after a transfer");
        scene.Update(0);
        var relative = scene.View(source, 1).Objects.Span;
        Require(relative.Length == 1 + scene.System.Planets.Length + scene.System.Moons.Length + scene.AsteroidCount &&
            relative[0].Luminous && relative[source].Center.Length < .001,
            "star, planets and moons share the rotating terrain frame");
        var rotatingBody = scene.System.Planets.Concat(scene.System.Moons).First(body => !body.TidallyLocked);
        int rotatingReference = scene.Find(new(FlightTargetKind.Body,rotatingBody.Id.Body));
        var initialSunDirection = scene.View(rotatingReference,1).Objects.Span[0].Center.Unit;
        var rotationClock = new SimulationClock();
        rotationClock.SetRate(rotationClock.RateCount-1);
        double wallQuarterDay = rotatingBody.RotationPeriodSeconds*.25 / rotationClock.Multiplier;
        scene.Update(rotationClock.Advance(wallQuarterDay));
        var quarterDaySunDirection = scene.View(rotatingReference,1).Objects.Span[0].Center.Unit;
        Require((quarterDaySunDirection-initialSunDirection).Length > .2,
            "surface sunlight moves with the same simulated stellar system");
        scene.Update(0);

        int visited = 0;
        foreach (int x in new[] { 0, 9, 32, 319, 415 })
        {
            var sample = new FlightSystem(StellarSystemGenerator.Generate(new(new(x, 0, 0))));
            var first = sample.Targets[1];
            for (int target = 0; target < sample.Targets.Length; target++)
            {
                sample.Update(0);
                var route = new SystemFlight(sample, 1, initialCamera with { Eye = Double3.ZAxis * (first.Radius * 2.85) }, 0);
                route.Choose(target, true);
                for (int frame = 0; frame < 1800 && !route.Arrived; frame++)
                    route.Step(.065, 0, 0, 0, false);
                Require(route.Arrived, $"flight reaches {sample.Targets[target].Label} in system {x},0,0");
                visited++;
            }
        }
        Console.WriteLine($"Verified continuous flights to {visited} stellar, planetary, lunar and belt destinations");
    }

    private static void VerifySimulationClock()
    {
        var clock = new SimulationClock();
        double normalDelta = clock.Advance(1);
        clock.SetRate(clock.RateCount - 1);
        double acceleratedDelta = clock.Advance(1);
        clock.SetPaused(true);
        double pausedDelta = clock.Advance(1);
        Require(normalDelta == 1 && clock.Multiplier > 600 && acceleratedDelta > normalDelta && pausedDelta == 0 &&
            clock.Seconds == normalDelta + acceleratedDelta,
            "universe time supports accelerated and paused rates");
    }

    private static void VerifyGravityAndBelts(FlightSystem scene)
    {
        scene.Update(0);
        var body = scene.System.Planets.First(candidate =>
            scene.System.Moons.All(moon => moon.Orbit.ParentBody != candidate.Id.Body));
        int bodyTarget = scene.Find(new(FlightTargetKind.Body,body.Id.Body));
        var center = scene.Targets[bodyTarget].Center;
        var outside = center + Double3.XAxis * (body.RadiusMetres * 2);
        var acceleration = scene.Gravity.AccelerationAt(outside,0);
        Require(Double3.Dot(acceleration,-Double3.XAxis) > 0 &&
            double.IsFinite(acceleration.Length),
            "system gravity pulls toward a nearby planet");

        var influence = scene.Gravity.DominantInfluence(center,0);
        var held = scene.Gravity.DominantInfluence(
            center + Double3.XAxis * (influence.RadiusMetres * 1.1),0,influence.BodyId);
        var released = scene.Gravity.DominantInfluence(
            center + Double3.XAxis * (influence.RadiusMetres * 1.2),0,influence.BodyId);
        Require(influence.BodyId == body.Id.Body && held.BodyId == body.Id.Body && released.BodyId is null,
            "gravity reference switches with an influence-boundary hysteresis");
        var inertialCamera = new PlanetCamera(Double3.XAxis*(body.RadiusMetres*2),
            -Double3.XAxis,Double3.YAxis,true,0);
        var craft = new SystemFlight(scene,bodyTarget,inertialCamera,0);
        double before = (craft.Position-center).Length;
        craft.Step(.1,0,0,0,false);
        double after = (craft.Position-scene.Targets[bodyTarget].Center).Length;
        Require(after < before,"gravity accelerates an unpowered ship toward the planet");

        Require(!scene.System.Belts.IsEmpty,"test system has a generated asteroid belt");
        var belt = scene.System.Belts[0];
        double starMass = scene.System.Star.MassSolar * SolarMassKg;
        var asteroids = AsteroidPopulation.Generate(belt,starMass,64);
        var repeated = AsteroidPopulation.Generate(belt,starMass,64);
        bool contained = asteroids.All(asteroid =>
        {
            double radiusAu = asteroid.Orbit.PositionAtTime(0).Length / AstronomicalUnitMetres;
            return radiusAu >= belt.InnerRadiusAu && radiusAu <= belt.OuterRadiusAu;
        });
        var view = scene.View(0,1).Objects.Span;
        int asteroidOffset = 1 + scene.System.Planets.Length + scene.System.Moons.Length;
        bool rendered = view.Length == asteroidOffset + scene.AsteroidCount &&
            view[asteroidOffset].Radius > 0 &&
            view[asteroidOffset].Center.Length / AstronomicalUnitMetres >= belt.InnerRadiusAu &&
            view[asteroidOffset].Center.Length / AstronomicalUnitMetres <= belt.OuterRadiusAu;
        Require(asteroids.SequenceEqual(repeated) && contained &&
            rendered && scene.AsteroidCount == scene.System.Belts.Length * AsteroidPopulation.DefaultSampleCount,
            "belts contain deterministic bounded asteroid populations");
        Console.WriteLine($"Verified system gravity and {scene.AsteroidCount} orbiting belt asteroids");
    }

    private static void VerifyManualTransfer()
    {
        var scene = new FlightSystem(StellarSystemGenerator.Generate(new(new(9, 0, 0))));
        int departure = scene.Find(new(FlightTargetKind.Body, 7));
        int destination = scene.Find(new(FlightTargetKind.Body, 1793));
        var heading = (scene.Targets[destination].Center - scene.Targets[departure].Center).Unit;
        var local = scene.ToLocal(departure, heading);
        var up = (Double3.YAxis - local * local.Y).Unit;
        var camera = new PlanetCamera(local * (scene.Targets[departure].Radius * 2.85), local, up, true, 0);
        var craft = new SystemFlight(scene, departure, camera, 0);
        var guidance = new SystemFlight(scene, departure, camera, 0);
        Require(guidance.GuideAhead() && guidance.Target == destination, "the reticle acquires the moon directly from the sky");
        double stop = scene.Targets[destination].Radius * 2.5;
        for (int i = 0; i < 2800 && (scene.Targets[destination].Center - craft.Position).Length > stop; i++)
        {
            var desired = (scene.Targets[destination].Center - craft.Position).Unit;
            var right = Double3.Cross(craft.Look, craft.Up).Unit;
            double depth = Math.Max(.1, Double3.Dot(desired, craft.Look));
            craft.Rotate(Double3.Dot(desired, right) / depth, Double3.Dot(desired, craft.Up) / depth);
            craft.Step(.04, 1, 0, 0, true);
        }
        Require(!craft.Guiding && craft.Target == departure && craft.DetailBody == destination &&
            (craft.Position - scene.Targets[destination].Center).Length <= stop,
            "manual thrust reaches the moon without a selected or guided destination");
        Console.WriteLine("Verified a free-flight planet-to-moon transfer using steering and thrust alone");
    }

    private static void VerifyManualSurfaceFlight()
    {
        var system = StellarSystemGenerator.Generate(new(new(9, 0, 0)));
        var scene = new FlightSystem(system);
        var moon = system.Moons.First(body => body.Id.Body == 1793);
        int reference = scene.Find(new(FlightTargetKind.Body, moon.Id.Body));
        var terrain = new TerrainState(Planet.Create(moon));
        var radial = terrain.Planet.Landing.Unit;
        var camera = new PlanetCamera(terrain.Planet.Landing + radial * 180, -radial, terrain.Planet.Heading, true, 0);
        var craft = new SystemFlight(scene, reference, camera, 0);
        var surface = new SystemFlight.Surface(reference, terrain);
        var initialEye = craft.Camera(reference).Eye;
        for (int i = 0; i < 1200 && !craft.GroundContact; i++)
            craft.Step(.04, 0, 0, -1, false, surface);
        Require(craft.GroundContact && craft.Altitude is >= 2.09 and <= 2.14 && !craft.Guiding &&
            (craft.Camera(reference).Eye - initialEye).Length > 170, "manual descent reaches the terrain without a landing mode");

        var contact = craft.Camera(reference).Eye;
        for (int i = 0; i < 100; i++)
            craft.Step(.04, 0, 0, -1, true, surface);
        Require((craft.Camera(reference).Eye - contact).Length < .03, "held thrust cannot tunnel through rotating terrain");
        for (int i = 0; i < 150; i++)
            craft.Step(.04, 0, 0, 1, false, surface);
        Require(!craft.GroundContact && craft.Altitude is > 20 and < 250 && !craft.Guiding &&
            (craft.Camera(reference).Eye - contact).Length > 20, "the same flight pose lifts off again under manual thrust");

        var hoverCamera = new PlanetCamera(
            terrain.Planet.Landing + radial*500,-radial,terrain.Planet.Heading,true,0);
        var hover = new SystemFlight(scene,reference,hoverCamera,0);
        var hoverSurface = new SystemFlight.Surface(reference,terrain);
        hover.Step(.04,0,0,0,false,hoverSurface);
        var hoverRadial = (hover.Position-scene.Targets[reference].Center).Unit;
        Require(Double3.Dot(hover.Up,hoverRadial) > Double3.Dot(
            scene.ToSystem(reference,hoverCamera.Up).Unit,
            (scene.Targets[reference].Center+scene.ToSystem(reference,hoverCamera.Eye)-scene.Targets[reference].Center).Unit),
            "a stopped ship levels its up axis to local planetary gravity");

        var landingCamera = new PlanetCamera(
            terrain.Planet.Landing + radial*120,-radial,terrain.Planet.Heading,true,0);
        var landingCraft = new SystemFlight(scene,reference,landingCamera,0);
        landingCraft.Step(.04,0,0,0,false,hoverSurface);
        Require(landingCraft.RequestLanding(),"landing assist engages near the surface");
        for (int i = 0; i < 1800 && !landingCraft.Landed; i++)
            landingCraft.Step(.04,0,0,0,false,hoverSurface);
        Require(landingCraft.Landed && landingCraft.GroundContact &&
            landingCraft.Altitude is >= 2.09 and <= 2.14,
            "landing assist settles and holds the ship at gear contact");
        var footCamera = new PlanetCamera(
            terrain.Planet.Landing+radial*1.64,-radial,terrain.Planet.Heading,false,0);
        var boarding = SystemFlight.BoardingCamera(footCamera,terrain.Planet);
        double boardingClearance = boarding.Eye.Length-terrain.Planet.Radius-
            terrain.Planet.Height(boarding.Eye.Unit);
        Require(Math.Abs(boardingClearance-SystemFlight.GearClearance)<1e-6,
            "boarding restores ship gear clearance above the walking surface");
        Console.WriteLine("Verified ship landing, horizon alignment, boarding clearance and lift-off on a rotating moon");
    }

    private static void CheckBody(StellarSystem system, in PlanetGenerationParams body, double parentMass)
    {
        var orbit = body.Orbit;
        double expectedPeriod = Math.Tau * Math.Sqrt(Math.Pow(orbit.SemiMajorAxisMetres, 3) /
            (GravitationalConstant * (parentMass + body.MassKg)));
        Require(body.Id.System == system.Seed && system.TryGetBody(body.Id.Body, out var found) && body == found &&
            body.RadiusMetres > 64 && body.MassKg > 0 && body.CoreDensityKgPerCubicMetre > 0 &&
            body.EquilibriumTemperatureKelvin > 0 && body.VolatileMassFraction is >= 0 and <= 1 &&
            Near(orbit.PeriodSeconds, expectedPeriod) && body.RotationPeriodSeconds > 0 &&
            (!body.TidallyLocked || body.RotationPeriodSeconds == orbit.PeriodSeconds), "body identity, physics and Kepler period");
    }

    private static bool Near(double value, double target) => Math.Abs(value / target - 1) < 1e-12;
}
