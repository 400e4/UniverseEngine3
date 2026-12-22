using System.Diagnostics;
using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;

internal static partial class Verify
{
    private static void VerifyInlandHydrology(Planet earth, Planet titan, Planet airless)
    {
        Require(airless.Hydrology is null && RiverView.Find(airless, airless.Landing) is null,
            "vacuum has no active hydrology or river destination");
        VerifySpillSaddle();
        foreach (var (name, world, species, material) in new[]
        {
            ("Earth", earth, SurfaceLiquid.Water, 3f), ("Titan", titan, SurfaceLiquid.Methane, 4f)
        })
        {
            var hydro = world.Hydrology!;
            var destination = RiverView.Find(world, world.Landing);
            Require(destination.HasValue && destination.Value.Species == species &&
                RiverView.Find(world, world.Landing) == destination, $"{name} river finder is deterministic");
            var riverView = destination!.Value;
            var bank = world.Surface(riverView.Bank);
            var camera = riverView.Orbit().Camera(world);
            Require((camera.Eye.Unit - bank.Unit).Length * world.Radius < .01 &&
                (world.LiquidAt(bank.Unit)?.Radius ?? 0) < bank.Length &&
                world.LiquidAt(riverView.River) is { Landform: LiquidLandform.River or LiquidLandform.Cascade },
                $"{name} river view aims at a dry bank next to an active river");
            var closeCamera = riverView.Orbit(world, 19).Camera(world);
            Require(Math.Abs(closeCamera.Eye.Length - bank.Length - 19) < .001,
                $"{name} river preview supports a precise close clearance");
            var lakes = hydro.Basins.Where(lake => lake.Supply >= 2.8 && lake.Liquid == species).ToArray();
            Require(lakes.Length > 0 && lakes.All(lake => lake.Level > lake.Minimum && lake.Level >= lake.SpillBed),
                $"{name} lake levels reach their spill saddles");
            var lakeSite = lakes.Where(lake => world.Height(lake.Center) < lake.Level - 5 &&
                (species == SurfaceLiquid.Water || lake.Area <= 12) &&
                world.LiquidAt(lake.Center) is { Landform: LiquidLandform.Lake }).MaxBy(lake => lake.Area);
            var pool = world.LiquidAt(lakeSite.Center);
            Require(pool is { Species: var liquid, Landform: LiquidLandform.Lake } && liquid == species &&
                Math.Abs(pool.Value.Radius - world.Radius - lakeSite.Level) < 1e-7, $"{name} shared liquid query");
            var walker = new Universe.Gameplay.Walker(new Universe.Simulation.TerrainState(world),
                world.Surface(lakeSite.Center), Double3.Cross(lakeSite.Center, Double3.YAxis));
            Require(walker.Swimming, $"{name} inland lake supports swimming");
            var meshPatch = Patch.AtDirection(lakeSite.Center, 8);
            var mesh = PlanetMesh.Build(world, new(meshPatch, false, 0), []);
            Require(mesh.Vertices.Any(vertex => vertex.Surface.W == material), $"{name} inland lake reaches render mesh");
            VerifyFloodedTerrainEdit(world, lakeSite.Center, species, material, $"{name} lake");

            var reaches = hydro.Reaches.Where(reach => reach.Liquid == species).ToArray();
            Require(reaches.Length > 0 && reaches.All(reach => reach.StartLevel >= reach.EndLevel),
                $"{name} liquid never climbs along its modeled profile");
            if (species == SurfaceLiquid.Water)
            {
                double lateralWidths = reaches.Where(reach => !reach.Delta && reach.Sinuosity > 3)
                    .Select(reach => Enumerable.Range(1, 63).Max(sample =>
                    {
                        double t = sample / 64d;
                        var chord = Double3.Lerp(reach.Start, reach.End, t).Unit;
                        return Math.Abs(Double3.Dot(reach.Center(t) - chord, reach.Across)) / reach.Width;
                    })).DefaultIfEmpty(0).Max();
                Require(lateralWidths > 1.2 &&
                    reaches.All(reach => (reach.Center(0) - reach.Start).Length < 1e-10 &&
                        (reach.Center(1) - reach.End).Length < 1e-10),
                    "river meanders visibly while remaining continuous at reach endpoints");
                var bend = reaches.Where(reach => !reach.Delta).MaxBy(reach =>
                {
                    var chord = Double3.Lerp(reach.Start,reach.End,.5).Unit;
                    return Math.Abs(Double3.Dot(reach.Center(.5) - chord,reach.Across)) / reach.Width;
                });
                var straight = Double3.Lerp(bend.Start,bend.End,.5).Unit;
                var curved = bend.Center(.5);
                double curvedHeight = world.Height(curved), straightHeight = world.Height(straight);
                Require(curvedHeight < bend.Level(.5) - .15 &&
                    world.LiquidAt(curved) is { Landform: LiquidLandform.River or LiquidLandform.Cascade } &&
                    world.LiquidAt(straight) is not { Landform: LiquidLandform.River or LiquidLandform.Cascade },
                    $"river bed follows the meandering water instead of the straight drainage chord " +
                    $"(curved {curvedHeight:F2}, water {bend.Level(.5):F2}, chord {straightHeight:F2}, " +
                    $"offset {lateralWidths:F2} widths, bends {bend.Bends:F1})");
            }
            var channel = reaches.Where(reach => !reach.Delta && !reach.Cascade &&
                world.LiquidAt(reach.Center(.5)) is { Landform: LiquidLandform.Cascade or LiquidLandform.River })
                .MaxBy(reach => reach.Depth);
            if (species == SurfaceLiquid.Water)
                Require(reaches.Any(reach => reach.Cascade && reach.Level(.5 - reach.StepWidth) -
                    reach.Level(.5 + reach.StepWidth) >= reach.Drop &&
                    reach.Level(0) >= reach.Level(.5) && reach.Level(.5) >= reach.Level(1)) &&
                    reaches.Any(reach => reach.Delta), "cascades spend local head and deltas reach the ocean");
            var mid = channel.Center(.5);
            Require(world.Height(mid) < channel.Level(.5) - .15, $"{name} river carves ground below its liquid surface");
            double bankTangentStep = Math.Clamp(1 / Math.Max(1, channel.Bends * 32), 1e-6, .02);
            var bankTangent = channel.Center(.5 + bankTangentStep) -
                channel.Center(.5 - bankTangentStep);
            var bankAcross = Double3.Cross(mid,bankTangent).Unit;
            if (Double3.Dot(bankAcross,channel.Across) < 0) bankAcross = -bankAcross;
            double bankWidth = channel.HalfWidth(.5);
            var leftDirection = (mid + bankAcross * bankWidth).Unit;
            var rightDirection = (mid - bankAcross * bankWidth).Unit;
            double leftBank = world.Height(leftDirection);
            double rightBank = world.Height(rightDirection);
            var leftCoordinate = PlanetHydrology.Coordinates(channel,leftDirection);
            var rightCoordinate = PlanetHydrology.Coordinates(channel,rightDirection);
            Require(Math.Abs(leftBank - channel.Level(.5)) < .25 &&
                Math.Abs(rightBank - channel.Level(.5)) < .25,
                $"{name} river surface meets both carved banks without a floating edge " +
                $"bank offsets {leftBank - channel.Level(.5):F2}/{rightBank - channel.Level(.5):F2} m, " +
                $"coordinates {leftCoordinate.T:F4}/{leftCoordinate.Distance * world.Radius:F1} m, " +
                $"{rightCoordinate.T:F4}/{rightCoordinate.Distance * world.Radius:F1} m, " +
                $"width {bankWidth * world.Radius:F1} m, reach width {channel.Width * world.Radius:F1} m, " +
                $"bends {channel.Bends:F1}, depth {channel.Depth:F1} m)");
            meshPatch = Patch.AtDirection(mid, 8);
            mesh = PlanetMesh.Build(world, new(meshPatch, false, 0), []);
            Require(mesh.Vertices.Any(vertex => vertex.Surface.W == material ||
                species == SurfaceLiquid.Water && vertex.Surface.W == 5), $"{name} river reaches render mesh");
            var riverDepths = mesh.Vertices.Where(vertex => vertex.Surface.W is 3 or 4 or 5)
                .Select(vertex => vertex.LiquidDepth).ToArray();
            Require(riverDepths.Length > 0 && riverDepths.Min() < .25 &&
                riverDepths.Max() > Math.Min(1, channel.Depth * .25),
                $"{name} river mesh carries shallow-bank and deeper-center depth data " +
                $"(depth range {riverDepths.DefaultIfEmpty().Min():F2}-{riverDepths.DefaultIfEmpty().Max():F2} m)");
            VerifyFloodedTerrainEdit(world, mid, species, material, $"{name} river");
            Console.WriteLine(FormattableString.Invariant(
                $"{name}: {lakes.Length} lakes, {reaches.Length} reaches, {reaches.Count(r => r.Cascade)} cascades, {reaches.Count(r => r.Delta)} deltas"));
            PrintSite($"{name} lake", lakeSite.Center, lakeSite.Level);
            var east = Double3.Cross(lakeSite.Center, Double3.YAxis).Unit;
            var north = Double3.Cross(east, lakeSite.Center);
            var shore = lakeSite.Center;
            int shortest = 181;
            for (int heading = 0; heading < 16; heading++)
            {
                double angle = heading * Math.Tau / 16;
                var tangent = east * Math.Cos(angle) + north * Math.Sin(angle);
                for (int distance = 1; distance < shortest; distance++)
                {
                    var candidate = (lakeSite.Center + tangent * (distance * 2500 / world.Radius)).Unit;
                    var liquidAt = world.LiquidAt(candidate);
                    if (liquidAt is { Landform: LiquidLandform.Lake } &&
                        Math.Abs(liquidAt.Value.Radius - world.Radius - lakeSite.Level) < .1 &&
                        liquidAt.Value.Radius > world.Radius + world.Height(candidate)) continue;
                    shortest = distance;
                    shore = candidate;
                    break;
                }

            }
            PrintSite($"{name} shore", shore, world.Height(shore));
            PrintSite($"{name} river", mid, channel.Level(.5));
        }

        static void VerifyFloodedTerrainEdit(Planet world, Double3 direction, SurfaceLiquid species, float material, string label)
        {
            var terrain = new TerrainState(world);
            var ground = world.Surface(direction);
            var insideExcavation = ground - direction*.1;
            Require(terrain.LiquidAt(insideExcavation) is null, $"{label} edit starts dry inside solid ground");
            terrain.Restore([new SerializableExcavation(ground.X,ground.Y,ground.Z,1.8,1)]);
            terrain.AdvanceLiquid(4);
            var edits = terrain.Snapshot(ground,8);
            var saved = terrain.SaveLiquid()!;
            Require(saved.Reservoirs.Any(exchange => exchange.Reservoir.Species == species && exchange.Net > 0) &&
                saved.Cells.Any(cell => cell.Species == species && cell.Volume > .02 && cell.Id.Center.Length < ground.Length),
                $"{label} excavation receives liquid from the regional reservoir");
            var patch = Patch.AtDirection(direction,20);
            var snapshot = terrain.Capture();
            var mesh = PlanetMesh.Build(world,new(patch,true,terrain.Revision),edits,
                new(snapshot.Liquids, snapshot.Liquids.Cells.ToArray()));
            Require(mesh.Vertices.Any(vertex => vertex.Surface.W == material ||
                vertex.Surface.W == (species == SurfaceLiquid.Water ? 6 : 7) ||
                species == SurfaceLiquid.Water && vertex.Surface.W == 5),
                $"{label} water remains in the rebuilt edited terrain mesh");
            Require(Math.Abs(terrain.Hydraulics.Inspect().ConservationError) < 1e-8,
                $"{label} exchange preserves volume");
        }

        static void PrintSite(string label, Double3 up, double level) => Console.WriteLine(FormattableString.Invariant(
            $"{label}: {Math.Asin(up.Y) * 180 / Math.PI:F8},{Math.Atan2(up.Z, up.X) * 180 / Math.PI:F8}, datum {level:F2} m"));
    }

    private static void VerifySpillSaddle()
    {
        const int side = Geomorphology.Divisions + 1;
        var ids = new Dictionary<Double3, int>();
        var nodes = new List<DrainageVertex>();
        var faces = new int[6 * side * side];
        for (int face = 0; face < 6; face++)
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            var point = CubeSphere.Point(face, (x - 32) / 32d, (y - 32) / 32d);
            if (!ids.TryGetValue(point, out int id))
            {
                id = nodes.Count;
                ids.Add(point, id);
                float bed = (face, x, y) switch
                {
                    (0, 32, 32) => 0,
                    (0, 32, 31 or 33) or (0, 31, 32) => 1,
                    (0, 33, 32) => 3,
                    (0, 34, 32) => 7,
                    (0, 35, 32) => 2,
                    (0, 36, 32) => 1,
                    (0, 37, 32) => -2,
                    _ => 40
                };
                nodes.Add(new(point.Unit, bed, SurfaceLiquid.Water, bed < 10 ? 1 : 0));
            }
            faces[(face * side + y) * side + x] = id;
        }
        var atlas = new PlanetHydrology(faces, nodes.ToArray(), 90_000, 200, -1);
        int lake = atlas.LakeAt(Double3.XAxis);
        Require(lake >= 0 && atlas.Basins[lake].Level == 7 && atlas.Basins[lake].SpillBed == 7,
            "synthetic lake uses its first outlet saddle, not the floor or the enclosing ring");
        Require(atlas.LakeAt(CubeSphere.Point(0, 3 / 32d, 0).Unit) < 0,
            "a downhill stream beyond the saddle stays outside the lake");
    }

    private static void VerifyGeomorphology()
    {
        const double radius = 6_371_000;
        var earth = Planet.Create(new(0, 0), 19, atmosphereReference: AtmosphereReference.Earth);
        var airless = Planet.Create(new(0, 0), 19, radius, classOverride: PlanetClass.Airless);
        var titan = Planet.Create(new(0, 0), 19, atmosphereReference: AtmosphereReference.Titan);
        var inputs = earth.Geology!.Value.Inputs with { AgeGyr = 4.5 };

        Planet World(GeologyInputs context, double gravity = 9.81, Atmosphere? atmosphere = null) =>
            new(earth.Id, earth.Seed, radius, earth.Profile with { Air = atmosphere ?? earth.Profile.Air },
                gravity, PlanetClass.Terran, context);

        var normal = World(inputs);
        var repeated = World(inputs);
        var young = World(inputs with { AgeGyr = .18 });
        var old = World(inputs with { AgeGyr = 10 });
        var tidal = World(inputs with { TidalHeatFlux = 2.3 });
        var high = World(inputs, 26);
        var low = World(inputs, 1.9);
        var dry = World(inputs with { VolatileFraction = .0005 });
        var frozen = World(inputs with { Temperature = 215 });
        var locked = World(inputs with { Locked = true });
        var thin = World(inputs, atmosphere: earth.Profile.Air with { ReferencePressure = 350 });
        var denseArid = World(inputs with { Temperature = 445, VolatileFraction = .002 },
            atmosphere: earth.Profile.Air with { ReferencePressure = 1_600_000, ReferenceTemperature = 445 });
        var ocean = Planet.Create(new(0, 0), 73, radius);

        Require(young.Geology!.Value.Activity > old.Geology!.Value.Activity &&
            tidal.Geology!.Value.Activity > normal.Geology!.Value.Activity, "cooling and tidal activity response");
        Require(airless.Geology!.Value.WindPotential == 0 &&
            denseArid.Geology!.Value.WindPotential > thin.Geology!.Value.WindPotential, "wind requires air density");
        Require(locked.InspectGeomorphology(Double3.XAxis)!.Value.Temperature -
            locked.InspectGeomorphology(-Double3.XAxis)!.Value.Temperature > 40, "locked day/night thermal contrast");
        Require(titan.InspectGeomorphology(Double3.XAxis)!.Value.Liquid == SurfaceLiquid.Methane,
            "Titan conditions permit methane flow");

        var sites = Enumerable.Range(0, 3072).Select(i =>
        {
            double y = 2 * (i + .5) / 3072 - 1;
            double r = Math.Sqrt(1 - y * y);
            double angle = i * 2.399963229728653;
            return new Double3(r * Math.Cos(angle), y, r * Math.Sin(angle));
        }).ToArray();
        Require(sites.All(site => normal.Height(site) == repeated.Height(site)), "geomorphology random access repeatability");
        double PeakRidges(Planet body) => sites.Max(site => body.InspectGeomorphology(site)!.Value.Ridges);
        Require(PeakRidges(high) < PeakRidges(low), "gravity changes structural support");
        Require(sites.All(site => dry.InspectGeomorphology(site)!.Value.Liquid == SurfaceLiquid.None &&
            thin.InspectGeomorphology(site)!.Value.Liquid == SurfaceLiquid.None), "water requires inventory and pressure");
        Require(sites.Average(site => frozen.InspectGeomorphology(site)!.Value.Glaciation) >
            sites.Average(site => normal.InspectGeomorphology(site)!.Value.Glaciation), "cold volatile terrain glaciates");
        Require(sites.Average(site => Math.Abs(airless.InspectGeomorphology(site)!.Value.Impact)) >
            sites.Average(site => Math.Abs(normal.InspectGeomorphology(site)!.Value.Impact)), "shielding and preservation");

        var channels = normal.RunoffSegments().ToArray();
        var nonRiverChannels = channels.Where(channel => channel.Flow < 5.5 ||
            channel.Liquid is not (SurfaceLiquid.Water or SurfaceLiquid.Methane)).ToArray();
        Require(channels.Length > 0 && nonRiverChannels.Length > 0 && nonRiverChannels.All(channel =>
            normal.InspectChannelIncision((channel.Start + channel.End).Unit) > 0),
            "non-river runoff channels retain their geomorphic incision");
        double seamGap = 0;
        foreach (int face in Enumerable.Range(0, 6))
        foreach (double edge in new[] { -1d, 1d })
        for (int i = 0; i <= 64; i++)
        {
            double along = (i - 32) / 32d;
            Compare(CubeSphere.Point(face, edge * (1 - 1e-9), along), CubeSphere.Point(face, edge * (1 + 1e-9), along));
            Compare(CubeSphere.Point(face, along, edge * (1 - 1e-9)), CubeSphere.Point(face, along, edge * (1 + 1e-9)));
        }
        Require(seamGap < .12, $"geomorphology continuous across all face edges ({seamGap:F6} m)");
        var root = new Patch(0, 0, 0, 0);
        var child = root.Child(3);
        Require(normal.Height(root.Direction(.75, .625)) == normal.Height(child.Direction(.5, .25)),
            "same geomorphology sample at parent and child LOD");

        foreach (var (name, body) in new (string, Planet)[]
        {
            ("Young", young), ("Ancient", old), ("Airless", airless), ("Water", normal), ("Ice", frozen),
            ("Dense arid", denseArid), ("Low gravity", low), ("High gravity", high), ("Tidal", tidal),
            ("Locked", locked), ("Methane", titan), ("Ocean", ocean)
        })
        {
            var edges = body.DrainageEdges().ToArray();
            Require(edges.All(e => e.From > e.To && e.NextFlow >= e.Flow), $"{name} drainage order and accumulation");
            Require(edges.Any(e => e.CrossesFace), $"{name} cross-face drainage");
            var terrain = sites.Select(site => body.InspectGeomorphology(site)!.Value).ToArray();
            var heights = terrain.Select(site => site.Elevation).Order().ToArray();
            var slopes = terrain.Select(site => Math.Atan(site.Slope) * 180 / Math.PI).Order().ToArray();
            Console.WriteLine(
                $"{name,-12} elevation p5/p95 {heights[153]:F0}/{heights[2918]:F0} m, slope p95 {slopes[2918]:F1}°, " +
                $"ridge/volcano/impact/ice {terrain.Count(s => s.Ridges > 100)}/{terrain.Count(s => s.Volcanism > 100)}/" +
                $"{terrain.Count(s => Math.Abs(s.Impact) > 100)}/{terrain.Count(s => s.Glaciation > .3)}, " +
                $"liquid samples {terrain.Count(s => s.Liquid != SurfaceLiquid.None)}, routed edges {edges.Length}");
        }
        Require(normal.DrainageEdges().Any(e => e.Flow > 15) && titan.DrainageEdges().Any(e => e.Flow > 15),
            "water and methane runoff form tributaries");

        var iceV5 = new Planet(earth.Id, earth.Seed, radius, earth.Profile, earth.Gravity,
            PlanetClass.Terran, inputs with { Temperature = 215 }, Planet.RegionalTerrainVersion);
        var glacialCut = frozen.RunoffSegments().Select(segment => (segment.Start + segment.End).Unit)
            .Max(site => iceV5.Height(site) - frozen.Height(site));
        Require(glacialCut > 15, "glacial corridors deepen the same-seed cold terrain");

        var aridV5 = new Planet(earth.Id, earth.Seed, radius, denseArid.Profile, earth.Gravity,
            PlanetClass.Terran, inputs with { Temperature = 445, VolatileFraction = .002 }, Planet.RegionalTerrainVersion);
        Require(sites.Any(site => Math.Abs(denseArid.Height(site) - aridV5.Height(site)) > 3),
            "dunes and escarpments alter the same-seed arid terrain");

        foreach (var (name, type, atmosphere) in new[]
        {
            ("Glacial", PlanetClass.Ice, AtmosphereReference.Mars),
            ("Aeolian", PlanetClass.Desert, AtmosphereReference.Venus)
        })
        {
            var current = Planet.Create(earth.Id, earth.Seed, classOverride: type, atmosphereReference: atmosphere);
            var previous = Planet.Create(earth.Id, earth.Seed, classOverride: type, atmosphereReference: atmosphere,
                terrainVersion: Planet.RegionalTerrainVersion);
            var candidates = name == "Glacial" ? current.RunoffSegments().Select(s => (s.Start + s.End).Unit) : sites;
            var site = candidates.Where(up => current.Surface(up).Length > (current.LiquidRadius ?? 0) + 20)
                .MaxBy(up => Math.Abs(previous.Height(up) - current.Height(up)));
            Console.WriteLine(FormattableString.Invariant(
                $"{name} site: {Math.Asin(site.Y) * 180 / Math.PI:F8},{Math.Atan2(site.Z, site.X) * 180 / Math.PI:F8}, datum {Math.Max(previous.Height(site), current.Height(site)):F2} m"));
        }

        var reference = Planet.Create(earth.Id, earth.Seed, atmosphereReference: AtmosphereReference.Earth,
            terrainVersion: Planet.LegacyTerrainVersion);
        var match = sites.Where(site => reference.Height(site) > 20)
            .OrderBy(site => Math.Abs(earth.Height(site) - reference.Height(site))).Take(20)
            .MaxBy(site => ReliefAt(earth, site, 600) + 100 * earth.InspectGeomorphology(site)!.Value.Slope);
        var coast = sites.Where(site => Math.Abs(earth.Height(site) - (earth.LiquidRadius!.Value - earth.Radius)) < 350)
            .MaxBy(site => ReliefAt(earth, site, 220_000) + Math.Abs(earth.Height(site) - reference.Height(site)));
        Console.WriteLine(FormattableString.Invariant(
            $"Regional site {Math.Asin(coast.Y)*180/Math.PI:F8},{Math.Atan2(coast.Z,coast.X)*180/Math.PI:F8}"));
        foreach (double extent in new[] { 600, 140_000d })
            Console.WriteLine(FormattableString.Invariant(
                $"Median peak-to-peak relief at {extent:F0} m: v4 {MedianRelief(reference, extent):F1} m, v{earth.TerrainVersion} {MedianRelief(earth, extent):F1} m"));
        Console.WriteLine(
            $"Matched site {Math.Asin(match.Y)*180/Math.PI:F8},{Math.Atan2(match.Z,match.X)*180/Math.PI:F8} " +
            $"v4/v{earth.TerrainVersion} {reference.Height(match):F2}/{earth.Height(match):F2} m");
        VerifyInlandHydrology(earth, titan, airless);
        foreach (int version in new[] { Planet.LegacyTerrainVersion, Planet.RegionalTerrainVersion, Planet.GeneratorVersion })
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            var timer = Stopwatch.StartNew();
            var body = Planet.Create(earth.Id, earth.Seed, atmosphereReference: AtmosphereReference.Earth, terrainVersion: version);
            double creation = timer.Elapsed.TotalMilliseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            double checksum = 0;
            foreach (var site in sites) checksum += body.Height(site);
            timer.Restart();
            for (int i = 0; i < 64; i++)
            foreach (var site in sites) checksum += body.Height(site);
            Console.WriteLine(
                $"Terrain v{version}: create {creation:F1} ms, allocated {bytes / 1048576d:F2} MiB, " +
                $"height {timer.Elapsed.TotalNanoseconds / (64 * sites.Length):F0} ns/query, checksum {checksum:F0}");
        }
        Console.WriteLine(FormattableString.Invariant($"Maximum near-seam height difference {seamGap:F6} m"));

        double MedianRelief(Planet body, double extent) =>
            sites.Where((_, index) => index % 12 == 0).Select(site => ReliefAt(body, site, extent)).Order().ElementAt(128);

        static double ReliefAt(Planet body, Double3 site, double extent)
        {
            var tangent = Double3.Cross(site, Double3.YAxis).Unit;
            var across = Double3.Cross(site, tangent);
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            for (int y = -2; y <= 2; y++)
            for (int x = -2; x <= 2; x++)
            {
                double height = body.Height((site + (tangent * x + across * y) * (extent / (4 * body.Radius))).Unit);
                low = Math.Min(low, height);
                high = Math.Max(high, height);
            }
            return high - low;
        }

        void Compare(Double3 a, Double3 b) =>
            seamGap = Math.Max(seamGap, Math.Abs(normal.Height(a.Unit) - normal.Height(b.Unit)));
    }
}
