using System.Diagnostics;
using Universe.Generation;
using Universe.Rendering;

internal static partial class Verify
{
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
        var volcanic = Planet.Create(new(0, 0), 19, radius, classOverride: PlanetClass.Lava);
        var cone = volcanic.LargestVolcano ?? throw new InvalidOperationException("seed 19 lava cone fixture is empty");
        var coneTangent = Double3.Cross(cone.Center, Math.Abs(cone.Center.Y) > .92 ? Double3.XAxis : Double3.YAxis).Unit;
        var coneOutside = (cone.Center + coneTangent * (cone.RadiusMetres * 1.1 / radius)).Unit;
        double conePeak = volcanic.VolcanicReliefAt(cone.Center);
        double coneSurfaceRise = volcanic.Height(cone.Center) - volcanic.Height(coneOutside);
        Require(conePeak > cone.HeightMetres * .70 && conePeak == volcanic.VolcanicReliefAt(cone.Center) &&
            volcanic.VolcanicReliefAt(coneOutside) == 0 && coneSurfaceRise > cone.HeightMetres * .35,
            "volcanic cone relief is deterministic, visible in authoritative height, and sampled beyond regional node spacing");
        Console.WriteLine($"Verified volcanic cone at {cone.RadiusMetres:N0} m radius, {cone.HeightMetres:N0} m nominal / {conePeak:N0} m sampled relief");

        Require(young.Geology!.Value.Activity > old.Geology!.Value.Activity &&
            tidal.Geology!.Value.Activity > normal.Geology!.Value.Activity, "cooling and tidal activity response");
        Require(normal.Geology!.Value.Profile.CrustalStrength > 0 &&
            normal.Geology!.Value.Profile.HistoricalWater >= 0 &&
            normal.Geology!.Value.Profile.CryogenicActivity >= 0,
            "geological profile exposes derived process potentials");
        Require(normal.Geology!.Value.History.Length == 3 &&
            normal.Geology!.Value.History[0].EndAgeGyr > normal.Geology!.Value.History[1].EndAgeGyr &&
            normal.Geology!.Value.History[2].EndAgeGyr == 0,
            "planet exposes an accumulated three-era geological history");
        Require(young.Geology!.Value.History[0].DominantFamily == GeologicalProvinceFamily.Volcanic &&
            old.Geology!.Value.History[0].DominantFamily == GeologicalProvinceFamily.Sedimentary,
            "planet age changes reconstructed early geologic events");
        Require(airless.Geology!.Value.WindPotential == 0 &&
            denseArid.Geology!.Value.WindPotential > thin.Geology!.Value.WindPotential, "wind requires air density");
        Require(normal.Geology!.Value.Profile.FluvialErosion > dry.Geology!.Value.Profile.FluvialErosion,
            "historical water inventory drives fluvial erosion potential");
        Require(locked.InspectGeomorphology(Double3.XAxis)!.Value.Temperature -
            locked.InspectGeomorphology(-Double3.XAxis)!.Value.Temperature > 40, "locked day/night thermal contrast");
        Require(titan.InspectGeomorphology(Double3.XAxis)!.Value.Liquid == SurfaceLiquid.Methane,
            "Titan conditions retain their climate estimate without generating inland water");

        var sites = Enumerable.Range(0, 3072).Select(i =>
        {
            double y = 2 * (i + .5) / 3072 - 1;
            double r = Math.Sqrt(1 - y * y);
            double angle = i * 2.399963229728653;
            return new Double3(r * Math.Cos(angle), y, r * Math.Sin(angle));
        }).ToArray();
        Require(sites.All(site => normal.Height(site) == repeated.Height(site)), "geomorphology random access repeatability");
        var preLandscape = new Planet(earth.Id, earth.Seed, radius, earth.Profile, earth.Gravity,
            PlanetClass.Terran, inputs, Planet.PreviousGeneratorVersion);
        var repeatedPreLandscape = new Planet(earth.Id, earth.Seed, radius, earth.Profile, earth.Gravity,
            PlanetClass.Terran, inputs, Planet.PreviousGeneratorVersion);
        var landscapeSite = sites.Where((_, index) => index % 7 == 0)
            .Select(site => (Site: site, Difference: Math.Abs(normal.Height(site) - preLandscape.Height(site))))
            .MaxBy(sample => sample.Difference);
        double landscapeChange = landscapeSite.Difference;
        Require(landscapeChange > 50, "v10 analytic landforms change the shared terrain field");
        Console.WriteLine(FormattableString.Invariant(
            $"P2 landform comparison site {Math.Asin(landscapeSite.Site.Y) * 180 / Math.PI:F6},{Math.Atan2(landscapeSite.Site.Z, landscapeSite.Site.X) * 180 / Math.PI:F6}: v9/v10 {preLandscape.Height(landscapeSite.Site):F1}/{normal.Height(landscapeSite.Site):F1} m"));
        Require(sites.All(site => preLandscape.Height(site) == repeatedPreLandscape.Height(site)),
            "v9 terrain remains repeatable and excludes v10 landforms");
        foreach (var type in new[] { PlanetClass.Terran, PlanetClass.Desert, PlanetClass.Airless,
                     PlanetClass.Ice, PlanetClass.Lava, PlanetClass.Ocean })
        {
            var first = Planet.Create(earth.Id, 19, radius, classOverride: type);
            var second = Planet.Create(earth.Id, 20, radius, classOverride: type);
            double seedDifference = sites.Where((_, index) => index % 13 == 0)
                .Max(site => Math.Abs(first.Height(site) - second.Height(site)));
            Require(seedDifference > 100, $"{type} landscapes vary across deterministic seeds");
        }
        var terranReference = Planet.Create(earth.Id, 19, radius, classOverride: PlanetClass.Terran);
        foreach (var type in new[] { PlanetClass.Desert, PlanetClass.Airless, PlanetClass.Ice,
                     PlanetClass.Lava, PlanetClass.Ocean })
        {
            var classWorld = Planet.Create(earth.Id, 19, radius, classOverride: type);
            double classDifference = sites.Where((_, index) => index % 11 == 0)
                .Max(site => Math.Abs(classWorld.Height(site) - terranReference.Height(site)));
            Require(classDifference > 100, $"{type} morphology differs geometrically from Terran at the same seed");
        }
        var classSamples = new[] { PlanetClass.Terran, PlanetClass.Desert, PlanetClass.Airless,
                PlanetClass.Ice, PlanetClass.Lava, PlanetClass.Ocean }
            .Select(type => Planet.Create(earth.Id, 19, radius, classOverride: type)).ToArray();
        var bestClassSite = sites.Where((_, index) => index % 7 == 0).Select(site =>
        {
            var heights = classSamples.Select(body => body.Height(site)).ToArray();
            return (Site: site, Range: heights.Max() - heights.Min());
        }).MaxBy(sample => sample.Range);
        Console.WriteLine(FormattableString.Invariant(
            $"Monochrome class comparison site {Math.Asin(bestClassSite.Site.Y) * 180 / Math.PI:F6},{Math.Atan2(bestClassSite.Site.Z, bestClassSite.Site.X) * 180 / Math.PI:F6}, class height range {bestClassSite.Range:F1} m"));
        var nearPatch = Patch.AtDirection(normal.Landing.Unit, 17);
        var nearMesh = PlanetMesh.Build(normal, new(nearPatch, false, 0), []);
        var nearFacetTints = Enumerable.Range(0, nearMesh.Vertices.Length / 3)
            .Select(i => nearMesh.Vertices[i * 3])
            .Where(vertex => vertex.Surface.W == 0)
            .Select(vertex => vertex.FacetTint)
            .ToArray();
        Require(nearFacetTints.Length > 20 && nearFacetTints.Max() - nearFacetTints.Min() > .025f,
            "near-ground triangles retain stable visible facet shading");
        Require(System.Runtime.InteropServices.Marshal.SizeOf<Vertex>() == 52,
            "terrain vertex fields match the shader's 52-byte input layout");
        Require(Enumerable.Range(0, nearMesh.Vertices.Length / 3).All(i =>
            nearMesh.Vertices[i * 3].FacetTint == nearMesh.Vertices[i * 3 + 1].FacetTint &&
            nearMesh.Vertices[i * 3].FacetTint == nearMesh.Vertices[i * 3 + 2].FacetTint),
            "facet tint is constant per generated triangle");
        double surfaceParityError = nearMesh.Vertices.Where(vertex => vertex.Surface.W == 0)
            .Select(vertex => nearMesh.Origin + new Double3(vertex.Position.X, vertex.Position.Y, vertex.Position.Z))
            .Max(point => Math.Abs(point.Length - normal.Radius - normal.Height(point.Unit)));
        Require(surfaceParityError < .01, "rendered surface vertices match the authoritative CPU terrain field");
        var nearFacetAngles = Enumerable.Range(0, nearMesh.Vertices.Length / 3)
            .Select(i => nearMesh.Vertices[i * 3])
            .Where(vertex => vertex.Surface.W == 0)
            .Select(vertex =>
            {
                var point = nearMesh.Origin + new Double3(vertex.Position.X, vertex.Position.Y, vertex.Position.Z);
                var radial = point.Unit.Float;
                var normal = System.Numerics.Vector3.Normalize(vertex.Normal);
                return Math.Acos(Math.Clamp(System.Numerics.Vector3.Dot(normal, radial), -1, 1));
            })
            .ToArray();
        Require(nearFacetAngles.Max() > .04,
            "near-ground terrain triangles use stylized shading normals");
        var legacyRockWorld = new Planet(earth.Id, earth.Seed, radius, earth.Profile, 9.81,
            PlanetClass.Terran, inputs, Planet.PreLandscapeTerrainVersion);
        var parentRockMesh = PlanetMesh.Build(legacyRockWorld, new(nearPatch, false, 0, Props: true), []);
        var repeatedRockMesh = PlanetMesh.Build(legacyRockWorld, new(nearPatch, false, 0, Props: true), []);
        var childRockPoints = Enumerable.Range(0, 4)
            .SelectMany(index => RockPoints(PlanetMesh.Build(legacyRockWorld,
                new(nearPatch.Child(index), false, 0, Props: true), [])))
            .ToArray();
        var parentRockPoints = RockPoints(parentRockMesh);
        Require(parentRockPoints.Length > 0 &&
            parentRockMesh.Vertices.SequenceEqual(repeatedRockMesh.Vertices),
            "procedural stones are deterministic from the planet seed");
        Require(parentRockPoints.Length == childRockPoints.Length &&
            parentRockPoints.All(point => childRockPoints.Min(other => (point - other).Length) < .01),
            "seeded rocks retain identical positions across terrain LOD changes");
        var grassPatch = Patch.AtDirection(normal.Landing.Unit, 17);
        var grassMesh = PlanetMesh.Build(normal, new(grassPatch, false, 0, Props: true, Grass: true), []);
        var repeatedGrassMesh = PlanetMesh.Build(normal, new(grassPatch, false, 0, Props: true, Grass: true), []);
        var flora = Enum.GetValues<FloraMorphology>().Select(kind => FloraCatalog.Get(normal, kind)).ToArray();
        var repeatedFlora = Enum.GetValues<FloraMorphology>().Select(kind => FloraCatalog.Get(repeated, kind)).ToArray();
        Require(flora.Select(species => species.Id).Distinct().Count() == flora.Length &&
            flora.Select(species => species.Id).SequenceEqual(repeatedFlora.Select(species => species.Id)) &&
            flora.Select(species => species.FoliageColor).Distinct().Count() == flora.Length,
            "planetary flora species catalogs have stable IDs and distinct family palettes");
        var selectedFamilies = sites.Where((_, index) => index % 5 == 0).Select((site, index) =>
            FloraCatalog.Select(normal, PlanetEnvironment.Sample(normal, site),
                Noise.Hash(index, 19, 4, normal.Seed)).Morphology).Distinct().Count();
        Require(selectedFamilies >= 3,
            "seeded environmental flora selection produces multiple morphologies across one planet");
        int greenGrassVertices = grassMesh.Vertices.Count(vertex => vertex.Surface.W == 2 &&
            vertex.Surface.Y > vertex.Surface.X * 1.35f && vertex.Surface.Y > vertex.Surface.Z * 1.3f);
        Require(greenGrassVertices > 100 && grassMesh.Vertices.Length < 100_000 &&
            grassMesh.Vertices.SequenceEqual(repeatedGrassMesh.Vertices),
            "seeded grass generates repeatable meadow geometry within the per-tile vertex budget");
        var desertSite = sites.Select(site => (Site: site, Environment: PlanetEnvironment.Sample(normal, site)))
            .Where(sample => sample.Environment.BiologicalSuitability > .1)
            .MaxBy(sample => sample.Environment.Weight(BiomeId.AridDesert));
        var desertPatch = Patch.AtDirection(desertSite.Site, 17);
        var desertFlora = PlanetMesh.Build(normal,
            new(desertPatch, false, 0, Grass: true), []);
        var repeatedDesertFlora = PlanetMesh.Build(normal,
            new(desertPatch, false, 0, Grass: true), []);
        bool succulentSelected = Enumerable.Range(0, 512).Any(index =>
            FloraCatalog.Select(normal, desertSite.Environment,
                Noise.Hash(index, 2026, 17, normal.Seed)).Morphology == FloraMorphology.Succulent);
        Require(desertSite.Environment.Weight(BiomeId.AridDesert) > .1 &&
            succulentSelected &&
            desertFlora.EnvironmentalObjectCount > 0 &&
            desertFlora.Vertices.SequenceEqual(repeatedDesertFlora.Vertices),
            "biologically suitable desert terrain generates deterministic succulent and ground flora");
        double[] probeDepths = [0, 5, 20, 45];
        var strata = probeDepths.Select(depth => normal.StratumAt(Double3.XAxis, depth)).ToArray();
        Require(Enumerable.Range(0, strata.Length).All(index =>
            strata[index].TopDepth <= probeDepths[index] && strata[index].BottomDepth > probeDepths[index]) &&
            strata.Select(stratum => stratum.Material).Distinct().Count() >= 2,
            "deterministic depth layers expose distinct geological materials");
        var materialTerrain = new Universe.Simulation.TerrainState(normal);
        var materialPoint = Double3.XAxis * (normal.Radius + normal.Height(Double3.XAxis) - 20);
        Require(materialTerrain.Inspect(materialPoint).Material ==
            normal.StratumAt(Double3.XAxis, 20).Material,
            "excavation material query matches the volumetric stratigraphy field");
        Require(materialTerrain.Inspect(materialPoint).Resistance ==
            normal.StratumAt(Double3.XAxis, 20).Resistance,
            "excavation resistance query matches the active rock layer");
        double PeakRidges(Planet body) => sites.Max(site => body.InspectGeomorphology(site)!.Value.Ridges);
        Require(PeakRidges(high) < PeakRidges(low), "gravity changes structural support");
        Require(sites.All(site => dry.InspectGeomorphology(site)!.Value.Liquid == SurfaceLiquid.None &&
            thin.InspectGeomorphology(site)!.Value.Liquid == SurfaceLiquid.None), "surface liquids require inventory and pressure");
        Require(sites.Average(site => frozen.InspectGeomorphology(site)!.Value.Glaciation) >
            sites.Average(site => normal.InspectGeomorphology(site)!.Value.Glaciation), "cold volatile terrain glaciates");
        Require(sites.Average(site => Math.Abs(airless.InspectGeomorphology(site)!.Value.Impact)) >
            sites.Average(site => Math.Abs(normal.InspectGeomorphology(site)!.Value.Impact)), "shielding and preservation");
        Require(sites.All(site => Math.Abs(normal.InspectGeomorphology(site)!.Value.MesoRelief) >= 0 &&
            Math.Abs(normal.InspectGeomorphology(site)!.Value.MicroRelief) >= 0 &&
            normal.InspectGeomorphology(site)!.Value.FluvialRelief >= 0),
            "multiscale and residual-fluvial fields are exposed");
        Require(sites.Any(site => normal.InspectGeomorphology(site)!.Value.FluvialRelief > 0),
            "wet-history terrain develops deterministic drainage cuts");
        Require(Enum.IsDefined(normal.InferGeologicalMaterial(Double3.XAxis, 30)),
            "deep geology samples expose an inferred material");

        var oceanTerrain = new Universe.Simulation.TerrainState(ocean);
        Require(ocean.LiquidAt(Double3.XAxis) is { Landform: LiquidLandform.Sea } &&
            oceanTerrain.LiquidAt(ocean.Surface(Double3.XAxis) - Double3.XAxis * .1) is null,
            "planetary water is only a terrain-clipped sea sphere");
        Require(new Universe.Simulation.TerrainState(airless)
            .LiquidAt(airless.Surface(Double3.XAxis) + Double3.XAxis) is null,
            "airless planets have no generated inland liquid");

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
            var terrain = sites.Select(site => body.InspectGeomorphology(site)!.Value).ToArray();
            var heights = terrain.Select(site => site.Elevation).Order().ToArray();
            var slopes = terrain.Select(site => Math.Atan(site.Slope) * 180 / Math.PI).Order().ToArray();
            Console.WriteLine(
                $"{name,-12} elevation p5/p95 {heights[153]:F0}/{heights[2918]:F0} m, slope p95 {slopes[2918]:F1}??, " +
                $"ridge/volcano/impact/ice {terrain.Count(s => s.Ridges > 100)}/{terrain.Count(s => s.Volcanism > 100)}/" +
                $"{terrain.Count(s => Math.Abs(s.Impact) > 100)}/{terrain.Count(s => s.Glaciation > .3)}");
        }

        foreach (var (name, type, atmosphere) in new[] {
            ("Glacial", PlanetClass.Ice, AtmosphereReference.Mars),
            ("Aeolian", PlanetClass.Desert, AtmosphereReference.Venus)
        })
        {
            var current = Planet.Create(earth.Id, earth.Seed, classOverride: type, atmosphereReference: atmosphere);
            var previous = Planet.Create(earth.Id, earth.Seed, classOverride: type, atmosphereReference: atmosphere,
                terrainVersion: Planet.RegionalTerrainVersion);
            var site = sites.MaxBy(up => Math.Abs(previous.Height(up) - current.Height(up)));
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
            $"Regional site {Math.Asin(coast.Y) * 180 / Math.PI:F8},{Math.Atan2(coast.Z, coast.X) * 180 / Math.PI:F8}"));
        foreach (double extent in new[] { 600, 140_000d })
            Console.WriteLine(FormattableString.Invariant(
                $"Median peak-to-peak relief at {extent:F0} m: v4 {MedianRelief(reference, extent):F1} m, v{earth.TerrainVersion} {MedianRelief(earth, extent):F1} m"));
        Console.WriteLine(
            $"Matched site {Math.Asin(match.Y) * 180 / Math.PI:F8},{Math.Atan2(match.Z, match.X) * 180 / Math.PI:F8} " +
            $"v4/v{earth.TerrainVersion} {reference.Height(match):F2}/{earth.Height(match):F2} m");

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

        static Double3[] RockPoints(PlanetMesh mesh) => mesh.Vertices
            .Where(vertex => vertex.Surface.W == 2)
            .Select(vertex => mesh.Origin + new Double3(vertex.Position.X, vertex.Position.Y, vertex.Position.Z))
            .ToArray();
    }
}
