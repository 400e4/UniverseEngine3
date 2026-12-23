using Universe.Gameplay;
using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;

internal static partial class Verify
{
    public static void Run()
    {
        Require(Planet.SeedFor(3,new(18,2)) != Planet.SeedFor(3,new(18,3)), "distinct body seeds");
        Require(Planet.Create(new(18,2),12345).Class == PlanetClass.Rocky, "default seed remains rocky");
        Require(Planet.Create(new(18,2),73).Class == PlanetClass.Ocean, "seed 73 generates an ocean");
        Require(Planet.Create(new(18,2),73,classOverride: PlanetClass.Ice).Class == PlanetClass.Ice, "explicit profile override");
        var environmentalWorld = Planet.Create(new(18,19),19, radius:6_371_000, gravity:9.81, classOverride:PlanetClass.Terran);
        var environmental = PlanetEnvironment.Sample(environmentalWorld, Double3.XAxis);
        var environmentalRepeat = PlanetEnvironment.Sample(environmentalWorld, Double3.XAxis);
        Require(environmental == environmentalRepeat, "environment samples repeat deterministically");
        var volcanicEnvironment = PlanetEnvironment.Sample(Create(19, 6_371_000, PlanetClass.Lava), Double3.XAxis);
        Require(environmental.OxygenFraction > .1 && environmental.PressurePascals > 8_000 &&
            volcanicEnvironment.CarbonDioxideFraction > .5 && volcanicEnvironment.VolcanicWeight > .5,
            "atmospheric composition and geological activity constrain terrestrial and volcanic conditions");
        double biomeTotal = environmental.BarrenWeight + environmental.PlainsWeight + environmental.ForestWeight +
            environmental.DryGrasslandsWeight + environmental.AridDesertWeight + environmental.RockyHighlandsWeight +
            environmental.AlpineTerrainWeight + environmental.FrozenPlainsWeight + environmental.PolarIceWeight +
            environmental.VolcanicWeight + environmental.AlienWeight;
        Require(Math.Abs(biomeTotal - 1) < 1e-12 && environmental.BiologicalSuitability is >= 0 and <= 1 &&
            environmental.VegetationSuitability is >= 0 and <= 1 && environmental.RockSuitability is >= 0 and <= 1 &&
            environmental.SolarExposure is >= 0 and <= 1 && environmental.GeologicalActivity is >= 0 and <= 1 &&
            environmental.SoilFertility is >= 0 and <= 1 && environmental.IceCoveragePotential is >= 0 and <= 1 &&
            Math.Abs(environmental.SurfaceMaterialWeights.X + environmental.SurfaceMaterialWeights.Y +
                environmental.SurfaceMaterialWeights.Z - 1) < 1e-5,
            "biome weights normalize and environmental suitability stays bounded");
        var adjacentEnvironment = PlanetEnvironment.Sample(environmentalWorld, new Double3(1, .001, 0).Unit);
        Require(Math.Abs(adjacentEnvironment.Moisture - environmental.Moisture) < .03 &&
            Math.Abs(adjacentEnvironment.ForestWeight - environmental.ForestWeight) < .08,
            "nearby environmental samples transition smoothly");
        var seamLeft = PlanetEnvironment.Sample(environmentalWorld, new Double3(1, .2, 1 - 1e-7).Unit);
        var seamRight = PlanetEnvironment.Sample(environmentalWorld, new Double3(1 - 1e-7, .2, 1).Unit);
        Require(Math.Abs(seamLeft.Moisture - seamRight.Moisture) < .03 &&
            Math.Abs(seamLeft.BiologicalSuitability - seamRight.BiologicalSuitability) < .05,
            "environment continuity across a cube-sphere face boundary");
        var lodProbe = new Double3(1, .31, -.42).Unit;
        var lodSample = PlanetEnvironment.Sample(environmentalWorld, lodProbe);
        foreach (int level in new[] { 3, 5, 7 })
        {
            var patch = Patch.AtDirection(lodProbe, level);
            _ = PlanetMesh.Build(environmentalWorld, new TileKey(patch, false, 0), []);
            Require(PlanetEnvironment.Sample(environmentalWorld, lodProbe) == lodSample,
                $"environment sample is independent of level {level} patch generation");
        }
        var orderDirections = new[] { Double3.XAxis, Double3.YAxis, Double3.ZAxis, new Double3(1, 2, 3).Unit };
        var orderSamples = orderDirections.Select(direction => PlanetEnvironment.Sample(environmentalWorld, direction)).ToArray();
        foreach (var direction in orderDirections.Reverse()) _ = PlanetEnvironment.Sample(environmentalWorld, direction);
        Require(orderDirections.Select(direction => PlanetEnvironment.Sample(environmentalWorld, direction))
                .SequenceEqual(orderSamples), "environment samples do not depend on sampling order");

        var iceProfile = PlanetProfile.For(PlanetClass.Ice) with
            { Air = Atmosphere.Generate(PlanetClass.Ice, 99, null) };
        var coldIce = new Planet(new(19, 8), 99, 6_371_000, iceProfile, 9.81, PlanetClass.Ice,
            new GeologyInputs(4, .12, 3000, 175, 86400, false, 0));
        var warmIce = new Planet(new(19, 8), 99, 6_371_000, iceProfile, 9.81, PlanetClass.Ice,
            new GeologyInputs(4, .12, 3000, 360, 86400, false, 0));
        Require(PlanetEnvironment.Sample(coldIce, Double3.XAxis).FrozenWeight >
            PlanetEnvironment.Sample(warmIce, Double3.XAxis).FrozenWeight,
            "frozen biome suitability responds to local temperature");
        var lockedInputs = new GeologyInputs(4, .035, 5000, 288, 86400, true, 0);
        var lockedWorld = new Planet(new(19, 9), 19, 6_371_000,
            PlanetProfile.For(PlanetClass.Terran) with { Air = Atmosphere.Generate(PlanetClass.Terran, 19, null) },
            9.81, PlanetClass.Terran, lockedInputs);
        double lockedTemperatureRange = Math.Abs(PlanetEnvironment.Sample(lockedWorld, Double3.XAxis).TemperatureKelvin -
            PlanetEnvironment.Sample(lockedWorld, -Double3.XAxis).TemperatureKelvin);
        Require(lockedTemperatureRange > 10, "tidal locking creates a meaningful illuminated-dark temperature difference");
        var airlessEnvironment = PlanetEnvironment.Sample(Planet.Create(new(18,19),19,
            classOverride:PlanetClass.Airless), Double3.XAxis);
        Require(airlessEnvironment.BiologicalSuitability == 0 && airlessEnvironment.ForestWeight == 0 &&
            airlessEnvironment.PlainsWeight == 0, "airless worlds exclude biological biomes");
        foreach (ulong environmentalSeed in new[] { 0UL, 19UL, 73UL, 12345UL })
        foreach (var type in Enum.GetValues<PlanetClass>())
        {
            var environmentPlanet = Create(environmentalSeed, 6_371_000, type);
            var sample = PlanetEnvironment.Sample(environmentPlanet, Double3.XAxis);
            var repeatedSample = PlanetEnvironment.Sample(environmentPlanet, Double3.XAxis);
            double total = sample.BarrenWeight + sample.PlainsWeight + sample.ForestWeight + sample.DryGrasslandsWeight +
                sample.AridDesertWeight + sample.RockyHighlandsWeight + sample.AlpineTerrainWeight +
                sample.FrozenPlainsWeight + sample.PolarIceWeight + sample.VolcanicWeight + sample.AlienWeight;
            Require(sample == repeatedSample && double.IsFinite(sample.TemperatureKelvin) && sample.Moisture is >= 0 and <= 1 &&
                sample.PressurePascals >= 0 && sample.OxygenFraction is >= 0 and <= 1 &&
                sample.CarbonDioxideFraction is >= 0 and <= 1 && sample.MethaneFraction is >= 0 and <= 1 &&
                sample.WaterVapourFraction is >= 0 and <= 1 && sample.SurfaceRoughness is >= 0 and <= 1 &&
                sample.BiologicalSuitability is >= 0 and <= 1 && sample.SoilFertility is >= 0 and <= 1 &&
                sample.IceCoveragePotential is >= 0 and <= 1 && sample.RockSuitability is >= 0 and <= 1 &&
                sample.VegetationSuitability is >= 0 and <= 1 && Math.Abs(total - 1) < 1e-12,
                $"seed {environmentalSeed} {type} environmental values, determinism and normalized biome weights");
            if (type is PlanetClass.GasGiant or PlanetClass.IceGiant or PlanetClass.SubNeptune or
                PlanetClass.HotJupiter or PlanetClass.Airless)
                Require(sample.BiologicalSuitability == 0, $"{type} excludes ordinary surface biology");
        }
        var forestSite = environmentalWorld.FindLandingDirection(BiomeId.Forest);
        var repeatedForestSite = environmentalWorld.FindLandingDirection(BiomeId.Forest);
        var forestSample = PlanetEnvironment.Sample(environmentalWorld, forestSite);
        double forestSlope = environmentalWorld.InspectGeomorphology(forestSite)?.Slope ?? 0;
        double forestClearance = environmentalWorld.Radius + environmentalWorld.Height(forestSite) -
            (environmentalWorld.LiquidAt(forestSite)?.Radius ?? environmentalWorld.Radius - environmentalWorld.Relief);
        Require(forestSite == repeatedForestSite && forestSample.Weight(BiomeId.Forest) >= .10 &&
            forestClearance >= 1 && forestSlope <= .8,
            "biome landing selection is deterministic and safe");
        var desertWorld = Planet.Create(new(18,19),19,classOverride:PlanetClass.Desert);
        var desertSite = desertWorld.FindLandingDirection(BiomeId.AridDesert);
        var desertSample = PlanetEnvironment.Sample(desertWorld, desertSite);
        Require(desertSample.Weight(BiomeId.AridDesert) >= .10 && desertSample.BiologicalSuitability == 0,
            "arid desert can form without conventional biological suitability");
        bool incompatibleBiomeRejected = false;
        try { _ = Planet.Create(new(18,19),19,classOverride:PlanetClass.Airless).FindLandingDirection(BiomeId.Forest); }
        catch (InvalidOperationException) { incompatibleBiomeRejected = true; }
        Require(incompatibleBiomeRejected, "biome landing rejects a site with no contribution from the requested biome");
        Require(BiomeCatalog.All.Length == 14 && BiomeCatalog.Primary.Length == 11 &&
            BiomeCatalog.All.ToArray().All(definition => definition.TemperatureWidth > 0 &&
                definition.MoistureWidth > 0 && definition.TransitionWidth > 0 &&
                definition.VegetationDensity is >= 0 and <= 1 && definition.RockDensity is >= 0 and <= 1 &&
                definition.ObjectScaleVariation is >= 0 and <= 1 &&
                Math.Abs(definition.MaterialWeights.X + definition.MaterialWeights.Y + definition.MaterialWeights.Z - 1) < 1e-5),
            "biome catalog definitions and ranges are complete");
        for (int i = 0; i < 4096; i++) _ = PlanetEnvironment.Sample(environmentalWorld, Double3.XAxis);
        long allocatedBeforeSamples = GC.GetAllocatedBytesForCurrentThread();
        long sampleStart = System.Diagnostics.Stopwatch.GetTimestamp();
        double sampleChecksum = 0;
        for (int i = 0; i < 100_000; i++)
            sampleChecksum += PlanetEnvironment.Sample(environmentalWorld,
                new Double3(1, (i % 997) / 997.0, (i % 991) / 991.0).Unit).Moisture;
        double sampleMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(sampleStart).TotalMilliseconds;
        long sampleAllocations = GC.GetAllocatedBytesForCurrentThread() - allocatedBeforeSamples;
        Console.WriteLine($"Environment sampling: 100k in {sampleMilliseconds:F1} ms, {sampleAllocations:N0} allocated bytes");
        Require(sampleAllocations <= 64 && double.IsFinite(sampleChecksum),
            "environment sampling stays allocation-free after runtime warm-up");
        Console.WriteLine($"Verified seed 19 environmental sample at X: {environmental.PrimaryBiome}, " +
            $"viability {environmental.BiologicalSuitability:F3}, moisture {environmental.Moisture:F3}");
        var generatedClasses = Enumerable.Range(0,1024).Select(seed => Planet.ClassFromSeed((ulong)seed)).ToHashSet();
        Require(generatedClasses.SetEquals(Enum.GetValues<PlanetClass>()), "every profile can be selected by a seed");
        foreach (var type in Enum.GetValues<PlanetClass>())
        {
            var p = Create(73,6371000,type);
            var repeat = Create(73,6371000,type);
            Require(p.Landing == repeat.Landing && p.Height(new Double3(1,2,3).Unit) == repeat.Height(new Double3(1,2,3).Unit),
                $"{type} repeatability");
            Require(double.IsFinite(p.Landing.Length),$"{type} finite landing");
            Require((p.LiquidRadius != null) == (type is PlanetClass.Rocky or PlanetClass.Ocean or PlanetClass.Ice or PlanetClass.Lava or PlanetClass.Terran),
                $"{type} liquid preset");
            if (!p.Profile.Solid)
            {
                var gas = new TerrainState(p);
                Require(double.IsPositiveInfinity(gas.Sample(p.Landing)) && !gas.Mine(p.Landing,p.Landing.Unit),
                    $"{type} cloud deck has no collision");
            }
        }

        foreach (double radius in new[] { 64d, 180d, 6_371_000d, 1_000_000_000d })
        {
            var planet = Create(12345,radius,PlanetClass.Rocky);
            Require(planet.Height(Double3.XAxis) != Create(12346,radius,PlanetClass.Rocky).Height(Double3.XAxis), "seed variation");
            var terrain = new TerrainState(planet);
            var player = new Walker(terrain);
            for (int i=0;i<120;i++) player.Step(default,1.0/120);
            Require(player.Grounded, $"ground contact at {radius} m");
            var start = player.Feet;
            player.Step(new(0,0,false,true),1.0/120);
            for (int i=0;i<12;i++) player.Step(default,1.0/120);
            Require(player.Feet.Length > start.Length + .2 && !player.Grounded, $"jump at {radius} m");
            for (int i=0;i<150;i++) player.Step(default,1.0/120);
            for (int i=0;i<80;i++) player.Step(new(0,-1,false,false),1.0/120);
            Require((player.Feet-start).Length > 1, $"locomotion at {radius} m");

            var ray = -player.Up;
            Require(terrain.Raycast(player.Eye,ray,8,out var hit),"mining ray");
            var untouched = hit + Double3.Cross(player.Forward,player.Up) * 5 - player.Up;
            double old = terrain.Sample(untouched);
            Require(terrain.Mine(player.Eye,ray) && terrain.Sample(hit) > 1, "excavation opens solid ground");
            Require(Math.Sign(terrain.Sample(untouched)) == Math.Sign(old) && terrain.Revision == 1, "edit locality");
            Require(terrain.Snapshot(hit,4).Length == 1, "deduplicated edit");
            Require(new TerrainState(planet).Sample(hit) <= .001, "independent terrain state");
            var restored = new TerrainState(planet);
            restored.Restore(terrain.Edits);
            Require(restored.Revision == terrain.Revision && restored.Sample(hit) == terrain.Sample(hit),
                "terrain excavation state is restorable");

            var cave = Enumerable.Range(17,22).Any(offset =>
            {
                var surface = planet.Surface(planet.Landing + planet.Heading*offset);
                return Enumerable.Range(2,12).Any(depth => planet.Density(surface-surface.Unit*depth) > .4);
            });
            Require(cave,$"subsurface caves at {radius} m");
            Console.WriteLine($"Verified movement, jump, cave field, and mining at {radius:N0} m");
        }

        VerifyGeomorphology();
        VerifyEnvironmentalObjects();
        VerifyTerrainAuthority();
        VerifyTerrainContinuity();
        VerifyCaveRoof();
        VerifyOceanCoverage();
        VerifyOceanMeshShoreline();
        VerifyOceanCollision();
        VerifyLandingApproach();
        VerifyRegionalRelief();
        VerifyExcavationMesh();
        VerifyAtmospheres();
        VerifyCloudLod();
        VerifyWorldStreamingPolicy();
        VerifyNearPlanetLod();
        VerifyProceduralRegions();
        VerifyStellarSystems();
        Console.WriteLine($"Verified {Enum.GetValues<PlanetClass>().Length} deterministic profiles");
    }

    private static void VerifyEnvironmentalObjects()
    {
        var planet = Planet.Create(new(18, 19), 19, radius: 180, classOverride: PlanetClass.Terran);
        var patch = Patch.AtDirection(planet.Landing.Unit, 5);
        var key = new TileKey(patch, false, 0, Props: true, Grass: true);
        var first = PlanetMesh.Build(planet, key, []);
        var repeated = PlanetMesh.Build(planet, key, []);
        int propVertices = first.Vertices.Count(vertex => vertex.Surface.W == 2);
        Require(propVertices > 0 && first.Vertices.SequenceEqual(repeated.Vertices),
            "environmental vegetation meshes are deterministic across repeated patch builds");
        planet.EnvironmentalObjectsEnabled = false;
        var disabled = PlanetMesh.Build(planet, key, []);
        Require(disabled.Vertices.All(vertex => vertex.Surface.W != 2),
            "environmental object toggle disables stones, trees and grass together");
        planet.EnvironmentalObjectsEnabled = true;
        var editCenter = patch.Direction(.5, .5) * (planet.Radius + planet.Height(patch.Direction(.5,.5)));
        TerrainEdit localEdit = new(editCenter, 30, 1);
        var edited = PlanetMesh.Build(planet, key, [localEdit]);
        Require(edited.Vertices.Count(vertex => vertex.Surface.W == 2) < propVertices,
            "local terrain deformation removes affected environmental objects");
        var farPatch = new Patch(patch.Face, patch.Level, patch.X < 16 ? 31 : 0, patch.Y);
        var farKey = key with { Patch = farPatch };
        var farBefore = PlanetMesh.Build(planet, farKey, []);
        var farAfter = PlanetMesh.Build(planet, farKey, [localEdit]);
        Require(farBefore.Vertices.SequenceEqual(farAfter.Vertices),
            "local terrain deformation preserves unrelated environmental objects");
        Console.WriteLine($"Verified deterministic environmental vegetation mesh ({propVertices:N0} prop vertices) and local edit response");
    }

    private static void VerifyWorldStreamingPolicy()
    {
        var surface = StreamingPolicy.For(WorldMode.Surface, 5, 100);
        var loading = StreamingPolicy.For(WorldMode.LoadingSurface, 200, 20);
        var orbit = StreamingPolicy.For(WorldMode.Orbit, 50_000, 500_000);
        Require(loading.UploadBudget >= surface.UploadBudget &&
            surface.MinimumTerrainWeight == 1 && loading.MinimumTerrainWeight == 1,
            "surface modes require complete terrain coverage");
        Require(orbit.MaximumPatches <= surface.MaximumPatches &&
            orbit.MinimumTerrainWeight < surface.MinimumTerrainWeight,
            "orbital streaming budgets celestial detail more conservatively");
        var session = new WorldSession(new WorldSelection(19, 0, null), WorldMode.LoadingSurface);
        Require(!session.UpdateSurfaceCoverage(false) && session.Mode == WorldMode.LoadingSurface,
            "initial arrival waits for surface coverage");
        Require(session.UpdateSurfaceCoverage(true) && session.UpdateSurfaceCoverage(false) && session.Mode == WorldMode.Surface,
            "walking keeps the surface camera while new terrain streams");
        session.EnterPreview();
        Require(session.UpdateSurfaceCoverage(false) && session.Mode == WorldMode.Surface,
            "returning from the system map keeps the walking camera");
        session.BeginSurfaceLoad();
        Require(!session.UpdateSurfaceCoverage(false), "an explicit relocation waits for surface coverage again");
        Console.WriteLine("Verified world mode streaming budgets and walking camera continuity");
    }

    private static void VerifyNearPlanetLod()
    {
        var planet = Planet.Create(new(18,19),19,radius:6_371_000,gravity:9.81,classOverride:PlanetClass.Terran);
        var terrain = new TerrainState(planet);
        var radial = planet.Landing.Unit;
        var surface = planet.Surface(radial);
        int Depth(double altitude, bool orbit = true, bool descending = false)
        {
            var camera = new PlanetCamera(surface + radial * altitude, -radial, planet.Heading, orbit, 0,
                Descending: descending);
            return PatchStream.Select(terrain,camera).Max(tile => tile.Key.Patch.Level);
        }

        int farDepth = Depth(100_000);
        int approachDepth = Depth(10_000);
        int lowApproachDepth = Depth(1_000);
        int touchdownDepth = Depth(200);
        var noVolume = PatchStream.Select(terrain,new PlanetCamera(
            surface + radial*200,-radial,planet.Heading,false,0,Descending:true));
        var volume = PatchStream.Select(terrain,new PlanetCamera(
            surface + radial*50,-radial,planet.Heading,false,0,Descending:true));
        var closeCamera = new PlanetCamera(surface + radial * 50, -radial, planet.Heading, false, 0, Descending: true);
        for (int level = 1; level <= 4; level++)
        {
            var intermediate = PatchStream.Select(terrain, closeCamera, level);
            double coverage = intermediate.Sum(tile => Math.Pow(.25, tile.Key.Patch.Level));
            Require(intermediate.Max(tile => tile.Key.Patch.Level) == level &&
                Math.Abs(coverage - 6) < 1e-9 && intermediate.All(tile => !tile.Key.Volume),
                "intermediate approach levels cover all six faces before local volumetric refinement");
        }
        var propTiles = PatchStream.Select(terrain, new PlanetCamera(
            surface + radial * 3, -radial, planet.Heading, false, 0));
        bool HasPropsAt(double metres)
        {
            var direction = (surface + planet.Heading * metres).Unit;
            var tile = propTiles.Single(item => Patch.AtDirection(direction, item.Key.Patch.Level) == item.Key.Patch);
            return tile.Key.Props;
        }
        Require(HasPropsAt(150) && !HasPropsAt(400),
            "seeded surface stones stream to 220 m without extending volumetric terrain detail");
        bool HasGrassAt(double metres)
        {
            var direction = (surface + planet.Heading * metres).Unit;
            var tile = propTiles.Single(item => Patch.AtDirection(direction, item.Key.Patch.Level) == item.Key.Patch);
            return tile.Key.Grass;
        }
        Require(HasGrassAt(50) && !HasGrassAt(150),
            "grass is restricted to suitable planets and a shorter draw distance than rocks");
        var smallPlanet = Planet.Create(new(18,19),19,radius:180,classOverride:PlanetClass.Terran);
        var smallSurface = smallPlanet.Surface(smallPlanet.Landing.Unit);
        var smallTiles = PatchStream.Select(new TerrainState(smallPlanet), new PlanetCamera(
            smallSurface + smallPlanet.Landing.Unit * 3, -smallPlanet.Landing.Unit, smallPlanet.Heading, false, 0));
        Require(smallTiles.Length < 256 && smallTiles.Max(tile => tile.Key.Patch.Level) <= 4,
            $"small planets scale their minimum surface LOD ({smallTiles.Length} patches, " +
            $"deepest {smallTiles.Max(tile => tile.Key.Patch.Level)}) to avoid excessive GPU mesh allocations");
        int deepestSelected = noVolume.Max(tile => tile.Key.Patch.Level);
        var leaves = noVolume.Select(tile => tile.Key.Patch).ToHashSet();
        int maximumNeighborGap = 0;
        foreach (var tile in noVolume)
        {
            var patch = tile.Key.Patch;
            for (int i = 0; i < 16; i++)
            {
                double along = (i+.5)/16;
                foreach (var direction in new[]
                {
                    patch.Direction(-1e-7,along),patch.Direction(1+1e-7,along),
                    patch.Direction(along,-1e-7),patch.Direction(along,1+1e-7)
                })
                for (int level = deepestSelected; level > patch.Level; level--)
                    if (leaves.Contains(Patch.AtDirection(direction,level)))
                    {
                        maximumNeighborGap = Math.Max(maximumNeighborGap,level-patch.Level);
                        break;
                    }
            }
        }

        Require(farDepth < approachDepth && approachDepth < lowApproachDepth &&
            lowApproachDepth <= touchdownDepth,
            "planet LOD increases progressively during orbital approach");
        Require(maximumNeighborGap <= 1,"mixed-resolution neighboring patches differ by at most one LOD level");
        Require(noVolume.All(tile => !tile.Key.Volume) && volume.Any(tile => tile.Key.Volume),
            "volumetric detail is deferred until close to the surface");
        var stitchedTile = noVolume.FirstOrDefault(tile =>
            !tile.Key.Volume && !tile.Key.EdgeStitches.IsEmpty);
        Require(!stitchedTile.Key.EdgeStitches.IsEmpty,
            "mixed-resolution terrain edges request stitch geometry");
        Require(noVolume.Length <= 4096,
            "LOD balancing stays within the renderer patch budget");
        var stitchedMesh = PlanetMesh.Build(planet,stitchedTile.Key,stitchedTile.Edits);
        foreach (var edgePoint in StitchPoints(stitchedTile.Key))
        {
            double nearest = stitchedMesh.Vertices.Min(vertex =>
            {
                var point = stitchedMesh.Origin + new Double3(vertex.Position.X,vertex.Position.Y,vertex.Position.Z);
                return (point-edgePoint).Length;
            });
            Require(nearest < .1,$"coarse terrain edge vertex matches finer neighbor (error {nearest:G4} m)");
        }
        Console.WriteLine($"Verified progressive LOD depths {farDepth}/{approachDepth}/{lowApproachDepth}/{touchdownDepth}, " +
            $"2:1 edge balance and stitches across {noVolume.Length} patches");

        IEnumerable<Double3> StitchPoints(TileKey key)
        {
            for (int i = 0; i < PlanetMesh.Grid; i++)
            {
                double along = (i+.5)/PlanetMesh.Grid;
                if (key.EdgeStitches.LeftAt(i))
                    yield return planet.Surface(key.Patch.Direction(0,along));
                if (key.EdgeStitches.RightAt(i))
                    yield return planet.Surface(key.Patch.Direction(1,along));
                if (key.EdgeStitches.BottomAt(i))
                    yield return planet.Surface(key.Patch.Direction(along,0));
                if (key.EdgeStitches.TopAt(i))
                    yield return planet.Surface(key.Patch.Direction(along,1));
            }
        }
    }

    private static void VerifyProceduralRegions()
    {
        var planet = Planet.Create(new(18,19),19,radius:6_371_000,gravity:9.81);
        var coordinate = RegionCatalog.CoordinateFor(planet.Landing);
        var region = RegionCatalog.Generate(planet,coordinate);
        var repeat = RegionCatalog.Generate(planet,coordinate);
        Require(region.Seed == repeat.Seed &&
            region.Features.SequenceEqual(repeat.Features) &&
            region.Features.Length is >= 1 and <= 5,
            "planet regions are deterministic and bounded");

        var cache = new GalaxySystemCache(2);
        var location = new StellarSystemLocation(new GalacticCoordinates(9,0,0),0);
        Require(cache.Get(location) == cache.Get(location) && cache.Count == 1,
            "galaxy systems are reused from the cache");
        cache.Get(new StellarSystemLocation(new GalacticCoordinates(10,0,0),0));
        cache.Get(new StellarSystemLocation(new GalacticCoordinates(11,0,0),0));
        Require(cache.Count == 2,
            "galaxy cache has a bounded LRU population");
        Console.WriteLine("Verified deterministic procedural regions and bounded galaxy cache");
    }

    private static void VerifyCloudLod()
    {
        var miniature = Planet.Create(new(0,0),19,180,classOverride: PlanetClass.Terran);
        var rawCloud = CloudStream.LayerGeometry(miniature.Profile.Air.LowCloud,.062f);
        var liftedCloud = CloudStream.ClearMiniatureTerrain(miniature,rawCloud);
        Require(liftedCloud.X >= 1 + 1.5 * miniature.Relief / miniature.Radius &&
            Math.Abs((liftedCloud.Y-liftedCloud.X)-(rawCloud.Y-rawCloud.X)) < .000001 &&
            liftedCloud.W == rawCloud.W, "miniature cloud clearance preserves layer thickness and opacity");
        var miniEye = miniature.Landing.Unit * (miniature.Radius * 2.85);
        var miniCamera = new PlanetCamera(miniEye, -miniEye.Unit, miniature.Heading, true, 0);
        var miniRight = Double3.Cross(miniCamera.Look, miniCamera.Up).Unit;
        var miniUp = Double3.Cross(miniRight, miniCamera.Look).Unit;
        var miniVisibility = new PlanetVisibility(miniCamera, miniCamera.Look, miniRight, miniUp, 1.15, .72,
            miniature.Radius - miniature.Relief * 1.25 - 8);
        var miniStream = new CloudStream();
        miniStream.Update(miniature, miniCamera, miniVisibility, liftedCloud, default, 1.66f);
        var miniInstances = new CloudInstance[CloudStream.InstanceLimit];
        Require(miniStream.Write(miniInstances, miniEye, CloudLod.Distant) == 0 &&
            miniStream.Write(miniInstances, miniEye, CloudLod.Middle) > 0,
            "miniature orbit clouds use the less angular mesh within the instance budget");
        var planet = Planet.Create(new(0,0),12345,atmosphereReference: AtmosphereReference.Earth, terrainVersion: Planet.LegacyTerrainVersion);
        var air = planet.Profile.Air;
        float height = (float)(air.ScaleHeight(planet.Gravity)/planet.Radius);
        var low = CloudStream.LayerGeometry(air.LowCloud,height);
        Require(CloudStream.ClearMiniatureTerrain(planet,low) == low, "large-planet cloud geometry remains unchanged");
        var high = CloudStream.LayerGeometry(air.HighCloud,height);
        var instances = new CloudInstance[CloudStream.InstanceLimit];
        var stream = new CloudStream();
        var radial = planet.Landing.Unit;
        var eye = planet.Landing + radial*2;
        var look = (planet.Heading+radial*.36).Unit;
        var surface = new PlanetCamera(eye,look,radial,false,0);
        var orbit = new PlanetCamera(radial*(planet.Radius*2.85),-radial,planet.Heading,true,0);

        var nearby = Select(surface,low,high);
        Require(nearby.Near > 0 && nearby.Near <= CloudStream.NearInstanceLimit &&
            nearby.Distant + nearby.Middle + nearby.Near <= CloudStream.InstanceLimit,
            "surface view selects bounded fine cloud instances");
        int joined = stream.MergedBankCount;
        Require(joined > 0,"adjacent patches join nearby cloud banks");
        var first = instances[0];
        stream.Reset();
        Require(Select(surface,low,high) == nearby && instances[0] == first && stream.MergedBankCount == joined,
            "cloud layout and merged banks are stable for the same seed and view");
        var distant = Select(orbit,low,high);
        Require(distant.Distant > 0 && distant.Middle == 0 && distant.Near == 0,"orbit selects the coarse cloud mesh");
        stream.Reset();
        Require(Select(orbit,default,default) == default,"an atmosphere without clouds emits no instances");
        foreach (var lod in Enum.GetValues<CloudLod>())
        {
            var mesh = CloudMesh.Build(lod);
            Require(mesh.Length == (60 << (2*(int)lod)) &&
                mesh.All(vertex => System.Numerics.Vector3.Dot(vertex.Point,vertex.Normal) > 0 &&
                    System.Numerics.Vector3.Dot(vertex.AlternatePoint,vertex.AlternateNormal) > 0),
                "cloud banks have an outward-facing faceted surface at every LOD");
            foreach (float blend in new[] { 0f,.5f,1f }) VerifyClosedBank(mesh,blend);
        }
        Console.WriteLine("Verified closed merged cloud banks, deterministic placement, draw budgets, and ground/orbit LOD selection");

        (int Distant, int Middle, int Near) Select(PlanetCamera camera, System.Numerics.Vector4 firstLayer, System.Numerics.Vector4 secondLayer)
        {
            var right = Double3.Cross(camera.Look,camera.Up).Unit;
            var up = Double3.Cross(right,camera.Look).Unit;
            var visibility = new PlanetVisibility(camera,camera.Look,right,up,1.15,.72,planet.Radius-planet.Relief*1.25-8);
            stream.Update(planet,camera,visibility,firstLayer,secondLayer,1.66f);
            int coarse = stream.Write(instances,camera.Eye,CloudLod.Distant);
            int middle = stream.Write(instances.AsSpan(coarse),camera.Eye,CloudLod.Middle);
            return (coarse,middle,stream.Write(instances.AsSpan(coarse+middle),camera.Eye,CloudLod.Near));
        }
    }

    private static void VerifyClosedBank(CloudMesh.Vertex[] mesh, float blend)
    {
        var vertices = new Dictionary<System.Numerics.Vector3,int>();
        var edges = new Dictionary<(int,int),int>();
        for (int i = 0; i < mesh.Length; i += 3)
        {
            int a = Index(mesh[i]);
            int b = Index(mesh[i+1]);
            int c = Index(mesh[i+2]);
            Edge(a,b);
            Edge(b,c);
            Edge(c,a);
        }
        Require(edges.Values.All(uses => uses == 2) && vertices.Count - edges.Count + mesh.Length/3 == 2,
            "the blended lobes form one closed cloud hull without internal faces");

        int Index(CloudMesh.Vertex vertex)
        {
            var point = System.Numerics.Vector3.Lerp(vertex.Point,vertex.AlternatePoint,blend);
            if (vertices.TryGetValue(point,out int existing)) return existing;
            int index = vertices.Count;
            vertices.Add(point,index);
            return index;
        }

        void Edge(int a, int b)
        {
            var edge = (Math.Min(a,b),Math.Max(a,b));
            edges[edge] = edges.GetValueOrDefault(edge)+1;
        }
    }

    private static void VerifyAtmospheres()
    {
        foreach (var type in Enum.GetValues<PlanetClass>())
        {
            var pressures = new HashSet<double>();
            for (ulong seed = 0; seed < 64; seed++)
            {
                var planet = Create(seed,180,type);
                var air = planet.Profile.Air;
                pressures.Add(air.ReferencePressure);
                var repeat = Create(seed,180,type).Profile.Air;
                Require(air.ReferencePressure == repeat.ReferencePressure && air.Gases.SequenceEqual(repeat.Gases) &&
                    air.LowCloud == repeat.LowCloud && air.HighCloud == repeat.HighCloud && air.WeatherSeed == repeat.WeatherSeed,
                    $"{type} repeatable atmosphere");
                if (air.ReferencePressure == 0)
                {
                    Require(air.ReferenceDensity == 0 && air.VerticalGasOptics(planet.Gravity) == default &&
                        air.Aerosols.OpticalDepth == 0 && air.LowCloud.OpticalDepth == 0 && air.HighCloud.OpticalDepth == 0,
                        $"{type} transparent vacuum");
                    continue;
                }
                Require(air.Gases.All(g => g.MoleFraction > 0) && Math.Abs(air.Gases.Sum(g => g.MoleFraction)-1) < 1e-9 &&
                    air.ReferenceDensity > 0 && double.IsFinite(air.ScaleHeight(planet.Gravity)), $"{type} physical gas column");
                foreach (var cloud in new[] { air.LowCloud, air.HighCloud })
                {
                    if (cloud.Species == Condensate.None) continue;
                    Require(cloud.BasePressureFraction is > 0 and <= 1 && cloud.TopPressureFraction > 0 &&
                        cloud.TopPressureFraction < cloud.BasePressureFraction && cloud.Coverage is > 0 and <= 1 &&
                        cloud.OpticalDepth > 0 && float.IsFinite(cloud.OpticalDepth), $"{type} finite cloud layer");
                }
            }
            if (type == PlanetClass.Airless) Require(pressures.SetEquals([0]),"airless world stays in vacuum");
            else if (type is not (PlanetClass.GasGiant or PlanetClass.HotJupiter or PlanetClass.SubNeptune or PlanetClass.IceGiant))
                Require(pressures.Count > 1,$"{type} pressure varies by seed");
        }

        var earth = Planet.Create(new(0,0),19,atmosphereReference: AtmosphereReference.Earth);
        var mars = Planet.Create(new(0,0),19,atmosphereReference: AtmosphereReference.Mars);
        var venus = Planet.Create(new(0,0),19,atmosphereReference: AtmosphereReference.Venus);
        var neptune = Planet.Create(new(0,0),19,atmosphereReference: AtmosphereReference.Neptune);
        var earthOptics = earth.Profile.Air.VerticalGasOptics(earth.Gravity);
        Require(earth.Class == PlanetClass.Terran && earth.Radius == 6_371_000 && earthOptics.Rayleigh.Y is > .08f and < .11f &&
            earthOptics.Rayleigh.Z > earthOptics.Rayleigh.X, "Earth reference pressure column and wavelength dependence");
        Require(mars.Profile.Air.Aerosols.OpticalDepth > 35*mars.Profile.Air.VerticalGasOptics(mars.Gravity).Rayleigh.Y,
            "Martian visible optical depth is dominated by dust");
        Require(venus.Profile.Air.ReferencePressure == 9_200_000 && venus.Profile.Air.LowCloud.OpticalDepth > 30,
            "Venus reference dense gas and acid deck");
        var neptuneOptics = neptune.Profile.Air.VerticalGasOptics(neptune.Gravity);
        Require(!neptune.Profile.Solid && neptuneOptics.Absorption.X > 10*neptuneOptics.Absorption.Z,
            "Neptune methane preferentially absorbs red light");
        var miniature = Planet.Create(earth.Id,earth.Seed,180,atmosphereReference: AtmosphereReference.Earth);
        Require(miniature.Profile.Air.VerticalGasOptics(miniature.Gravity) == earthOptics,
            "miniature geometry does not change the reference optical column");
        Console.WriteLine("Verified seeded atmospheres, cloud bounds, vacuum, and reference optical columns");
    }

    private static void VerifyExcavationMesh()
    {
        var body = Planet.Create(new(19,0),19,6_371_000,classOverride: PlanetClass.Airless,
            terrainVersion: Planet.LegacyTerrainVersion);
        var terrain = new TerrainState(body);
        var camera = new PlanetCamera(body.Landing+body.Landing.Unit*2,body.Heading,body.Landing.Unit,false,0);
        var patches = PatchStream.Select(terrain,camera).Where(tile => tile.Key.Volume)
            .Select(tile => tile.Key.Patch).ToHashSet();
        var left = patches.Where(p => patches.Contains(p with { X = p.X+1 }))
            .MinBy(p => (p.Origin(body)-body.Landing).LengthSquared);
        var right = left with { X = left.X+1 };
        var up = left.Direction(1,.5);
        var surface = body.Surface(up);
        var roofBrush = new TerrainEdit(surface-up*2.15,1.8,1);
        var roof = PlanetMesh.Build(body,new(left,true,1),[roofBrush]);
        int nearSkin = 0;
        for (int i = 0; i < roof.Vertices.Length; i += 3)
        {
            var a = roof.Vertices[i];
            if (a.Surface.W != 0) continue;
            var center = roof.Origin + ToDouble((a.Position+roof.Vertices[i+1].Position+roof.Vertices[i+2].Position)/3);
            if ((center-surface).LengthSquared > 3*3 || Math.Abs(center.Length-body.Radius-body.Height(center.Unit)) > .05)
                continue;
            nearSkin++;
            Require(Double3.Dot(ToDouble(a.Normal),center.Unit) > 0, "thin cave roof has no flipped triangles on its top skin");
        }
        Require(nearSkin > 4, "thin cave roof keeps its outer surface");

        var brush = new TerrainEdit(surface-up*.65,1.8,2);
        double rimExtent = brush.Radius + .15;
        var planeNormal = Double3.Cross(left.Direction(1,0),left.Direction(1,1)).Unit;
        var leftEdge = EdgeVertices(PlanetMesh.Build(body,new(left,true,2),[brush]));
        var rightEdge = EdgeVertices(PlanetMesh.Build(body,new(right,true,2),[brush]));
        Require(leftEdge.Length > 4 && rightEdge.Length > 4, "excavation crosses the shared chunk edge");
        Require(leftEdge.All(a => rightEdge.Any(b => (a-b).LengthSquared < 1e-6)) &&
            rightEdge.All(a => leftEdge.Any(b => (a-b).LengthSquared < 1e-6)), "cut geometry agrees across the shared chunk edge");
        Console.WriteLine("Verified thin cave roof and excavation across adjacent terrain meshes");

        Double3[] EdgeVertices(PlanetMesh mesh) => mesh.Vertices
            .Where(vertex => vertex.Surface.W == 0)
            .Select(vertex => mesh.Origin+ToDouble(vertex.Position))
            .Where(p => Math.Abs(Double3.Dot(p,planeNormal)) < 1e-5 && (p-surface).LengthSquared < rimExtent*rimExtent)
            .Where(p => p.Length-body.Radius-body.Height(p.Unit) < -.08)
            .ToArray();

        static Double3 ToDouble(System.Numerics.Vector3 value) => new(value.X,value.Y,value.Z);
    }

    private static void VerifyRegionalRelief()
    {
        var body = Planet.Create(new(19,0),19,6_371_000);
        var up = body.Landing.Unit;
        var across = Double3.Cross(up,body.Heading);
        var heights = new List<double>();
        for (int y = -500; y <= 500; y += 50)
        for (int x = -500; x <= 500; x += 50)
            heights.Add(body.Height((body.Landing + body.Heading*x + across*y).Unit));
        double span = heights.Max() - heights.Min();
        Require(span is > 45 and < 350, "Earth-radius Terran landing has regional relief");

        var world = new TerrainState(body);
        var walker = new Walker(world);
        for (int i = 0; i < 120; i++) walker.Step(default,1.0/120);
        Require(walker.Grounded, "Terran player stands on the new landing terrain");
        var start = walker.Feet;
        for (int i = 0; i < 120; i++) walker.Step(new(0,1,false,false),1.0/120);
        Require((walker.Feet-start).Length > 2 && world.Sample(walker.Eye) > 0,
            "Terran player walks through rolling terrain");
        Console.WriteLine($"Earth-radius Terran seed 19: {span:F0} m of elevation variation across a 1 km landing-area sample");
    }

    private static void VerifyLandingApproach()
    {
        foreach (double radius in new[] { 180d, 6_371_000d })
        {
            var body = Planet.Create(new(19,0),19,radius);
            var terrain = new TerrainState(body);
            var orbit = new OrbitView(body.Landing.Unit);
            var original = LandingApproach.PickTarget(terrain,orbit.Camera(body));
            orbit.Rotate(.62,-.31);
            var start = orbit.Camera(body);
            var target = LandingApproach.PickTarget(terrain,start);
            Require((target-original).Length > radius*.15,"orbit rotation selects a different landing site");
            Require(Double3.Dot(start.Look,(target-start.Eye).Unit) > .999999999,"orbit points at the selected site");
            var walker = new Walker(terrain,target,start.Up);
            walker.LookDown();
            var approach = new LandingApproach(start,target,walker.Eye);
            Require((approach.Camera.Eye-start.Eye).Length < .001, "approach begins at the orbit pose");
            approach.Advance(.25,false,true);
            Require((approach.Camera.Eye-start.Eye).Length < .001, "descent does not advance before the hold");

            const double tick = 1.0/60;
            double lastDistance = approach.RemainingAltitude;
            double lastSpeed = double.PositiveInfinity;
            for (int i = 0; i < 1800 && !approach.HoldingForTerrain; i++)
            {
                approach.Advance(tick,true,false);
                Require(approach.RemainingAltitude <= lastDistance && approach.DescentSpeed <= lastSpeed + .001,
                    "approach decelerates without moving outward");
                Require(Double3.Cross(approach.Camera.Look,approach.Camera.Up).Length > .95,
                    "camera keeps a valid viewing basis");
                Require(Double3.Dot(approach.Camera.Look,(target-approach.Camera.Eye).Unit) > .999999999,
                    "landing point remains centered throughout the descent");
                lastDistance = approach.RemainingAltitude;
                lastSpeed = approach.DescentSpeed;
                if (i == 90)
                {
                    var heldEye = approach.Camera.Eye;
                    approach.Advance(.5,false,true);
                    Require(approach.Camera.Eye == heldEye && approach.DescentSpeed == 0, "releasing the hold stops the camera");
                }
            }
            Require(approach.HoldingForTerrain && approach.RemainingAltitude is > 17 and < 19,
                "approach holds above landing when local terrain is unavailable");
            approach.Advance(1,true,false);
            Require(approach.DescentSpeed == 0 && !approach.Arrived, "no handoff while terrain is loading");
            approach.Advance(1,false,true);
            Require(approach.DescentSpeed == 0 && !approach.Arrived, "loading completion cannot resume a released descent");
            for (int i = 0; i < 1800 && !approach.Arrived; i++) approach.Advance(tick,true,true);
            Require(approach.Arrived && (approach.Camera.Eye-walker.Eye).Length < .001,
                "approach ends at the walking eye");
            Require(Double3.Dot(approach.Camera.Look,walker.Look) > .999999 &&
                Double3.Dot(approach.Camera.Up,walker.ViewUp) > .999999,"walking inherits the centered arrival view");
        }
        Console.WriteLine("Verified orbit targeting, centered hold-to-land, release and terrain gating at cartoon and Earth scale");
    }

    private static void VerifyCaveRoof()
    {
        var planet = Planet.Create(new(18,19),19,radius:6_371_000,gravity:9.81);
        var radial = planet.Landing.Unit;
        var across = Double3.Cross(radial, Double3.Cross(Double3.YAxis, radial).Unit);
        var entranceDirection = (planet.Landing + planet.Heading * 15).Unit;
        var entrance = planet.Surface(planet.Landing + planet.Heading * 15) + entranceDirection * 1.3;
        var bendSurface = planet.Surface(planet.Landing + planet.Heading * 24 + across * 2);

        Require(planet.DensityAtAltitude(entrance, 1.3) > .4,
            "designed cave entrance remains open");
        Require(planet.DensityAtAltitude(bendSurface - radial * 2, -2) < -.5,
            "cave bend retains a solid roof");
        Require(planet.DensityAtAltitude(bendSurface - radial * 10, -10) > .4,
            "cave tunnel remains open beneath its roof");
        Console.WriteLine("Verified the cave entrance stays open without exposing the subsurface bend");
    }

    private static void VerifyOceanCoverage()
    {
        const int samples = 8192;
        double min = 1, max = 0;
        var oceanSeeds = Enumerable.Range(0,1024).Where(seed => Planet.ClassFromSeed((ulong)seed) == PlanetClass.Ocean).Take(16);
        foreach (int seed in oceanSeeds)
        foreach (double radius in new[] { 64d, 180d, 6_371_000d })
        {
            var ocean = Planet.Create(new(18,2),(ulong)seed,radius);
            double sea = ocean.LiquidRadius!.Value;
            Require(ocean.Landing.Length > sea, $"dry island landing for ocean seed {seed}");
            int dry = 0;
            for (int i = 0; i < samples; i++)
            {
                double y = 2 * (i + .5) / samples - 1;
                double angle = i * 2.399963229728653;
                double r = Math.Sqrt(1-y*y);
                if (radius + ocean.Height(new(r*Math.Cos(angle),y,r*Math.Sin(angle))) > sea) dry++;
            }
            double coverage = dry / (double)samples;
            Require(coverage is > 0 and < .035, $"sparse islands for ocean seed {seed} at {radius} m");
            min = Math.Min(min,coverage);
            max = Math.Max(max,coverage);
        }
        Console.WriteLine($"Ocean dry land across 16 seeds and three scales: {min:P2}â€“{max:P2}");
    }

    private static void VerifyOceanMeshShoreline()
    {
        var ocean = Planet.Create(new(18,2),73);
        double sea = ocean.LiquidRadius!.Value;
        var probes = new[] { (0d,0d), (.5,0d), (1d,0d), (0d,.5), (.5,.5), (1d,.5), (0d,1d), (.5,1d), (1d,1d) };
        Patch? shoreline = null;
        for (int face = 0; face < 6 && shoreline is null; face++)
        for (int y = 0; y < 16 && shoreline is null; y++)
        for (int x = 0; x < 16 && shoreline is null; x++)
        {
            var patch = new Patch(face,4,x,y);
            double shallow = double.NegativeInfinity, deep = double.PositiveInfinity;
            foreach (var (u,v) in probes)
            {
                double depth = sea - ocean.Radius - ocean.Height(patch.Direction(u,v));
                shallow = Math.Max(shallow,depth);
                deep = Math.Min(deep,depth);
            }
            if (shallow > 0 && deep < 0) shoreline = patch;
        }

        if (shoreline is not { } foundPatch)
            throw new InvalidOperationException("Verification failed: ocean seed 73 has a mixed wet/dry shoreline patch.");
        var mesh = PlanetMesh.Build(ocean,new(foundPatch,false,0),[]);
        int waterTriangles = 0;
        for (int i = 0; i < mesh.Vertices.Length; i += 3)
        {
            var a = mesh.Vertices[i];
            if (a.Surface.W != 1) continue;
            var b = mesh.Vertices[i+1];
            var c = mesh.Vertices[i+2];
            waterTriangles++;
            Require(Math.Max(a.LiquidDepth,Math.Max(b.LiquidDepth,c.LiquidDepth)) > 0,
                "ocean mesh omits triangles on the dry side of the shoreline");
        }
        Require(waterTriangles > 0, "ocean mesh retains the wet side of the shoreline");

        Console.WriteLine($"Verified clipped ocean shoreline mesh ({waterTriangles} water triangles)");
    }

    private static void VerifyOceanCollision()
    {
        var ocean = Planet.Create(new(18,2),73);
        var terrain = new TerrainState(ocean);
        var walker = new Walker(terrain);
        const double tick = 1.0 / 120;
        for (int i = 0; i < 120; i++) walker.Step(default,tick);
        Require(walker.Grounded && terrain.Sample(walker.Eye) > 0, "Ocean seed 73 landing is clear");

        double original = walker.Feet.Length;
        Require(terrain.Mine(walker.Eye,-walker.Up), "Ocean seed 73 dig directly beneath player");
        for (int i = 0; i < 240; i++) walker.Step(default,tick);
        Require(walker.Grounded && walker.Feet.Length < original - .6,
            "player lands on the excavated floor");
        Require(terrain.Sample(walker.Eye) > 0 && terrain.Sample(walker.Feet + walker.Up*.05) > 0,
            "player does not pass through the excavated floor");

        var flooded = new Planet(ocean.Id,ocean.Seed,ocean.Radius,ocean.Profile with { SeaLevel = 1.2, SparseIslands = false });
        var underwater = new TerrainState(flooded);
        var swimmer = new Walker(underwater);
        for (int i = 0; i < 360; i++) swimmer.Step(default,tick);
        Require(swimmer.Swimming && swimmer.Grounded, "swimmer settles on the seabed");
        var seabed = swimmer.Feet.Length;
        for (int i = 0; i < 180; i++) swimmer.Step(new(0,0,false,false,true),tick);
        Require(swimmer.Feet.Length > seabed + 2 && underwater.Sample(swimmer.Eye) > 0,
            "holding swim rises safely off the seabed");
        Console.WriteLine("Verified Ocean seed 73 landing and excavated floor, plus seabed contact and swimming");
    }

    private static Planet Create(ulong seed, double radius, PlanetClass type) =>
        Planet.Create(new(18,2),seed,radius,classOverride: type);

    private static void Require(bool condition, string subject)
    {
        if (!condition) throw new InvalidOperationException($"Verification failed: {subject}.");
    }
}

