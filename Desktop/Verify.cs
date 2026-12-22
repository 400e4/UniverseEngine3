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
        VerifyTerrainAuthority();
        VerifyTerrainContinuity();
        RunHydrology();
        VerifyV6RiverMeanders();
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
        var planet = Planet.Create(new(18,19),19,radius:6_371_000,gravity:9.81);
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
        var planet = Planet.Create(new(0,0),12345,atmosphereReference: AtmosphereReference.Earth, terrainVersion: Planet.LegacyTerrainVersion);
        var air = planet.Profile.Air;
        float height = (float)(air.ScaleHeight(planet.Gravity)/planet.Radius);
        var low = CloudStream.LayerGeometry(air.LowCloud,height);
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

    private static void VerifyV6RiverMeanders()
    {
        var planet = Planet.Create(new(18,19),19,radius:6_371_000,gravity:9.81,
            atmosphereReference: AtmosphereReference.Earth,terrainVersion:Planet.InlandTerrainVersion);
        var view = RiverView.Find(planet,planet.ObservationDirection) ??
            throw new InvalidOperationException("v6 preview finds an inland river");

        RiverReach selected = default;
        double closestT = 0, nearest = double.PositiveInfinity;
        foreach (var reach in planet.Hydrology!.Reaches)
        for (int sample = 0; sample <= 128; sample++)
        {
            double t = sample / 128d;
            double distance = (reach.Center(t) - view.River).LengthSquared;
            if (distance >= nearest) continue;
            selected = reach;
            closestT = t;
            nearest = distance;
        }

        double reachLength = (selected.End - selected.Start).Length * planet.Radius;
        double cameraHeight = view.Orbit().Camera(planet).Eye.Length - planet.Surface(view.Bank).Length;
        double focusFraction = Math.Min(.15, 2 * cameraHeight / reachLength);
        double from = Math.Max(0, closestT - focusFraction * .5);
        double to = Math.Min(1, closestT + focusFraction * .5);
        var start = selected.Center(from);
        var end = selected.Center(to);
        double localMeanderWidths = Enumerable.Range(1,31).Max(sample =>
        {
            double fraction = sample / 32d;
            var chord = Double3.Lerp(start,end,fraction).Unit;
            var center = selected.Center(from + (to - from) * fraction);
            return Math.Abs(Double3.Dot(center - chord,selected.Across)) / selected.Width;
        });
        Require(localMeanderWidths > 1.2 &&
            (selected.Center(0) - selected.Start).Length < 1e-10 &&
            (selected.Center(1) - selected.End).Length < 1e-10,
            "v6 river preview has a camera-scale bend and continuous endpoints");

        var tangent = selected.Center(Math.Min(1,closestT + .001)) -
            selected.Center(Math.Max(0,closestT - .001));
        tangent = (tangent - view.Bank * Double3.Dot(tangent,view.Bank)).Unit;
        var editDirection = (view.Bank + tangent * (70 / planet.Radius)).Unit;
        var editCenter = planet.Surface(editDirection);
        var editedTerrain = new TerrainState(planet);
        editedTerrain.Restore([new SerializableExcavation(editCenter.X,editCenter.Y,editCenter.Z,1.8,1)]);
        var closeCamera = view.Orbit(planet,19).Camera(planet);
        var editedTiles = PatchStream.Select(editedTerrain,closeCamera)
            .Where(tile => tile.Edits.Any(edit => edit.Revision == 1)).ToArray();
        Require(editedTiles.Length > 0 && editedTiles.All(tile => tile.Key is { Volume: true, Revision: 1 }),
            "regional liquid tiles retain volumetric edit coverage and invalidate their cached mesh");
        Console.WriteLine($"Verified v6 preview meander: {localMeanderWidths:F1} channel widths across {2 * cameraHeight:F0} m");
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

        var dryProfile = PlanetProfile.For(PlanetClass.Rocky) with { Relief = .01, Caves = false };
        var dryWorld = new Planet(new(18,2),12345,180,dryProfile,type: PlanetClass.Rocky);
        var dryDirection = dryWorld.Landing.Unit;
        double drySurface = dryWorld.Radius + dryWorld.Height(dryDirection);
        double floodedSea = drySurface - .5;
        var floodedProfile = dryWorld.Profile with { SeaLevel = (floodedSea-dryWorld.Radius)/dryWorld.Relief };
        var floodedWorld = new Planet(dryWorld.Id,dryWorld.Seed,dryWorld.Radius,floodedProfile,
            dryWorld.Gravity,dryWorld.Class,terrainVersion: dryWorld.TerrainVersion);
        var excavationCenter = dryDirection * (floodedWorld.Radius+floodedWorld.Height(dryDirection));
        var floodedEdit = new TerrainEdit(excavationCenter,1.8,1,
            Flood: new(SurfaceLiquid.Water,floodedWorld.LiquidRadius!.Value,LiquidLandform.Sea),FloodRevision: 1);
        var floodedPatch = Patch.AtDirection(dryDirection,7);
        var floodedMesh = PlanetMesh.Build(floodedWorld,new(floodedPatch,true,1),[floodedEdit]);
        var floodedTriangles = floodedMesh.Vertices.Where(vertex => vertex.Surface.W == 1).ToArray();
        Require(floodedTriangles.Length > 0 && floodedTriangles.All(vertex =>
                (new Double3(vertex.Position.X,vertex.Position.Y,vertex.Position.Z) +
                 floodedMesh.Origin - excavationCenter).Length <= floodedEdit.Radius + .2),
            "connected sea water is clipped to the opening of a dry-terrain excavation");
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

