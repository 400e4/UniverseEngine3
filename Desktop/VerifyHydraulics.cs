using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;

internal static partial class Verify
{
    public static void RunHydrology()
    {
        foreach (var (radius, gravity) in new[] { (180.0, 1.62), (6_371_000.0, 9.81) })
            VerifyOceanCavity(radius, gravity);
        VerifySurfaceDam();
    }

    private static void VerifySurfaceDam()
    {
        const double radius = 180;
        var profile = PlanetProfile.For(PlanetClass.Ocean) with { Caves = false, Relief = .15, SparseIslands = false };
        var basePlanet = new Planet(new(1, 0), 73, radius, profile, terrainVersion: Planet.LegacyTerrainVersion);
        var (up, uphill) = FindBank();
        double datum = basePlanet.Surface(up).Length;
        var profileWithSea = profile with { SeaLevel = (datum - radius) / basePlanet.Relief };
        var body = new Planet(basePlanet.Id, basePlanet.Seed, radius, profileWithSea,
            basePlanet.Gravity, PlanetClass.Ocean, terrainVersion: Planet.LegacyTerrainVersion);
        var terrain = new TerrainState(body);
        var channelStart = Point(-5, -.5);
        var channelEnd = Point(8, -.5);
        terrain.Edit(TerrainOperation.Excavate, channelStart, 1.3, channelEnd);
        Require(terrain.Sample(Point(6, .6)) > 0 && terrain.Sample(Point(6, -.6)) > 0,
            "dam fixture uses an open surface channel");
        terrain.Edit(TerrainOperation.Deposit, Point(3, -1.8), 1.55, Point(3, .55));
        Require(terrain.Sample(Point(3, -.7)) < 0, "dam blocks the surface channel");
        terrain.AdvanceLiquid(8);
        double blocked = DownstreamVolume();
        Require(blocked < .02, $"surface dam keeps the inland channel dry ({blocked:G4} m³)");
        terrain.Edit(TerrainOperation.Excavate, channelStart, 1.3, channelEnd);
        terrain.AdvanceLiquid(14);
        double reopened = DownstreamVolume();
        Require(reopened > .1 && Math.Abs(terrain.Hydraulics.Inspect().ConservationError) < 1e-8,
            $"removing the dam restores conservative downstream flow ({reopened:G4} m³)");
        Console.WriteLine(FormattableString.Invariant(
            $"Surface dam: downstream volume {blocked:F4} m³ blocked, {reopened:F4} m³ after removal."));

        Double3 Point(double along, double height) => (up + uphill * (along / radius)).Unit * (datum + height);

        double DownstreamVolume() => terrain.Hydraulics.Save().Cells
            .Where(cell => (cell.Id.Center - Point(7, -.8)).Length < 1.5).Sum(cell => cell.Volume);

        (Double3, Double3) FindBank()
        {
            for (int i = 0; i < 128; i++)
            {
                double y = (i + .5) / 64 - 1, azimuth = i * 2.399963229728653;
                var radial = new Double3(Math.Cos(azimuth) * Math.Sqrt(1 - y*y), y,
                    Math.Sin(azimuth) * Math.Sqrt(1 - y*y));
                var tangent = Double3.Cross(radial, Double3.YAxis).Unit;
                var across = Double3.Cross(radial, tangent);
                double level = basePlanet.Height(radial);
                for (int j = 0; j < 16; j++)
                {
                    double angle = Math.Tau * j / 16;
                    var heading = tangent * Math.Cos(angle) + across * Math.Sin(angle);
                    double land = Height(6), shore = Height(2);
                    if (Height(-5) < -.35 && land is > .3 and < .65 && shore > .08 && Height(9) > .2)
                        return (radial, heading);
                    double Height(double along) => basePlanet.Height((radial + heading * (along / radius)).Unit) - level;
                }
            }
            throw new InvalidOperationException("No shoreline with the dam fixture's required grade.");
        }
    }

    private static void VerifyOceanCavity(double radius, double gravity)
    {
        var up = new Double3(1, .07, 1).Unit;
        var planet = HydrologyScene.OceanFixture(radius, gravity, up);
        var terrain = new TerrainState(planet);
        var hydro = terrain.Hydraulics;
        var bed = planet.Surface(up);
        var cavity = bed - up * 6.5;
        var cavityId = LiquidCellId.At(cavity);
        var time = Stopwatch.StartNew();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        terrain.Edit(TerrainOperation.Excavate, cavity, 2.4);
        hydro.Advance(2);
        Require(hydro.Connectivity(cavityId) is { Cells: > 1, ReservoirConnected: false } &&
            CavityVolume() == 0 && !hydro.Active, "isolated below-sea cave stays dry and sleeps");

        terrain.Edit(TerrainOperation.Excavate, bed - up * 5.5, 1.3, bed + up * 1.7);
        Require(CavityVolume() == 0 && hydro.Connectivity(cavityId).ReservoirConnected,
            "tunnel connects the cave without instant flooding");
        double after = 0;
        int steps = 0;
        while (after < .3 && steps < 600)
        {
            hydro.Advance(HydraulicState.FixedStep);
            steps++;
            if (steps % 10 == 0) after = CavityVolume();
        }
        Require(after >= .3 && after < 16, $"connected cave gradually receives water ({after:G4} m³ after {steps} steps)");
        Require(hydro.Save().Reservoirs.Any(item => item.Transferred > .1 && item.Reservoir.Landform == LiquidLandform.Sea),
            "ocean debit is recorded for inflow");

        var plug = bed - up * 2.7;
        var beforePlug = hydro.Inspect();
        terrain.Edit(TerrainOperation.Deposit, plug, 1.8);
        var plugged = hydro.Inspect();
        Require(!hydro.Connectivity(cavityId).ReservoirConnected, "deposited dam closes the shaft");
        Require(plugged.LiquidVolume + plugged.DisplacedVolume >=
            beforePlug.LiquidVolume + beforePlug.DisplacedVolume - 1e-8, "depositing solid conserves displaced volume");
        hydro.Advance(2);
        Require(CavityVolume() >= after * .45, "closing the tunnel preserves trapped liquid");

        terrain.Edit(TerrainOperation.Excavate, plug, 1.35);
        Require(hydro.Connectivity(cavityId).ReservoirConnected, "removing the dam reopens the shaft");
        var prior = CavityVolume();
        hydro.Advance(3);
        Require(CavityVolume() > prior, "water resumes flowing after dam removal");
        VerifyLiquidPublication(terrain, up, cavity);

        var wet = hydro.Save().Cells.Where(cell => (cell.Id.Center - cavity).Length < 1.8)
            .MaxBy(cell => cell.Volume);
        Require(wet.Volume > .04, "deposition starts in occupied liquid");
        terrain.Edit(TerrainOperation.Deposit, wet.Id.Center, .8);
        Require(hydro.TrySample(wet.Id, out var displaced) && displaced.Volume < wet.Volume &&
            terrain.LiquidAt(wet.Id.Center) is null, "solid deposit excludes water and displaces occupied volume");
        var report = hydro.Inspect();
        Require(Math.Abs(report.ConservationError) < 1e-8, $"conservative grid ledger ({report.ConservationError:G4} m³)");
        Console.WriteLine(FormattableString.Invariant(
            $"Ocean cave R={radius:G} m, g={gravity:G}: {after:F3} m³ after {steps * HydraulicState.FixedStep:F2} s, settled test {CavityVolume():F3} m³, error {report.ConservationError:G4} m³."));
        Console.WriteLine(FormattableString.Invariant(
            $"Hydraulic grid: {report.Cells} cells, {report.FaceApertures} portals, {report.Awake} awake, {report.EstimatedStateBytes / 1024.0:F0} KiB estimated; last step {report.StepMilliseconds:F2} ms, {time.Elapsed.TotalMilliseconds:F0} ms scenario, {(GC.GetAllocatedBytesForCurrentThread() - allocated) / 1048576.0:F1} MiB allocated."));

        double CavityVolume() => hydro.Save().Cells.Where(cell => (cell.Id.Center - cavity).Length < 2.1).Sum(cell => cell.Volume);
    }

    private static void VerifyLiquidPublication(TerrainState terrain, Double3 up, Double3 cavity)
    {
        var fixture = terrain.Planet;
        var captured = terrain.Capture();
        var initial = JsonSerializer.SerializeToUtf8Bytes(terrain.SaveLiquid());
        double boundaryError = 0;
        foreach (double altitude in new[] { 2.0, 300.0, 30_000_000.0, 2.0 })
        {
            var camera = new PlanetCamera(fixture.Surface(up) + up * altitude, fixture.Heading, up, altitude > 2, 0);
            var tiles = PatchStream.Select(terrain, camera);
            var liquidTiles = LiquidPatch.Partition(tiles.Select(tile => tile.Key.Patch), captured.Liquids);
            Require(liquidTiles.Count > 0 && liquidTiles.Keys.Select(patch => patch.Face).Distinct().Count() >= 2,
                "local liquid remains assigned to adjacent cube faces as the camera moves");
            Require(initial.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(terrain.SaveLiquid())),
                "render selection and unload do not mutate hydraulic state");
            if (altitude != 2) continue;
            int localTriangles = 0;
            double lowest = double.PositiveInfinity;
            var left = new List<(Double3 A, Double3 B)>();
            var right = new List<(Double3 A, Double3 B)>();
            foreach (var tile in tiles.Where(tile => liquidTiles.ContainsKey(tile.Key.Patch)))
            {
                var mesh = PlanetMesh.Build(fixture, tile.Key, tile.Edits, liquidTiles[tile.Key.Patch]);
                for (int i = 0; i < mesh.Vertices.Length; i += 3)
                {
                    var a = mesh.Vertices[i];
                    if (a.Surface.W != 6) continue;
                    var point = mesh.Origin + ToDouble((a.Position + mesh.Vertices[i + 1].Position + mesh.Vertices[i + 2].Position) / 3);
                    lowest = Math.Min(lowest, terrain.Sample(point));
                    if ((point - cavity).Length < 3) localTriangles++;
                    var segments = tile.Key.Patch.Face == 0 ? left : right;
                    for (int side = 0; side < 3; side++)
                    {
                        var start = mesh.Origin + ToDouble(mesh.Vertices[i + side].Position);
                        var end = mesh.Origin + ToDouble(mesh.Vertices[i + (side + 1) % 3].Position);
                        if (Seam(start) && Seam(end) && (end - start).LengthSquared > 1e-10)
                            segments.Add((start, end));
                    }
                }
            }
            Require(localTriangles > 10 && lowest > -.001,
                $"cave water produces {localTriangles} triangles and remains in open terrain (minimum field {lowest:G4} m)");
            Require(left.Count > 4 && right.Count > 4, "liquid surface reaches the shared cube-face boundary");
            boundaryError = Math.Max(BoundaryGap(left, right), BoundaryGap(right, left));
            Require(boundaryError < .03, $"liquid seam geometric error ({boundaryError:G4} m)");
        }
        var opposite = new PlanetCamera(-up * (fixture.Radius + 300), up, fixture.Heading, true, 0);
        var farTiles = PatchStream.Select(terrain, opposite);
        var farWater = LiquidPatch.Partition(farTiles.Select(tile => tile.Key.Patch), captured.Liquids);
        Require(farTiles.Any(tile => tile.Edits.Length > 0 && !PatchStream.KeepResident(
            fixture, opposite.Eye, tile.Key, tile.Edits, farWater.GetValueOrDefault(tile.Key.Patch))),
            "occluded modified meshes can unload while their state remains available");
        Require(initial.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(terrain.SaveLiquid())),
            "unloading modified mesh data does not unload authored terrain or water");
        Console.WriteLine(FormattableString.Invariant($"Maximum shared liquid seam distance {boundaryError:G4} m"));

        string directory = Path.Combine(Path.GetTempPath(), $"PlanetfallHydrology-{Guid.NewGuid():N}");
        string path = Path.Combine(directory, "world-session.json");
        var selection = new WorldSelection(fixture.Seed, 0, fixture.Class);
        try
        {
            var session = new WorldSession(selection, WorldMode.Surface, path);
            session.SaveTerrain(selection, terrain);
            var loaded = new TerrainState(fixture);
            Require(session.TryRestoreTerrain(selection, loaded), "saved world record found");
            Require(initial.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(loaded.SaveLiquid())),
                "world save round-trips hydraulic volumes, ownership, time and wake sets");
            Require(terrain.Edits.SequenceEqual(loaded.Edits), "world save round-trips terrain CSG order");
            for (int i = 0; i < 12; i++)
            {
                terrain.AdvanceLiquid(HydraulicState.FixedStep);
                loaded.AdvanceLiquid(HydraulicState.FixedStep);
            }
            Require(JsonSerializer.SerializeToUtf8Bytes(terrain.SaveLiquid()).AsSpan()
                .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(loaded.SaveLiquid())), "save and restore deterministic continuation");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }

        static Double3 ToDouble(Vector3 value) => new(value.X, value.Y, value.Z);
        bool Seam(Double3 point) => Math.Abs(point.X - point.Z) < .00003 && (point - cavity).Length < 2.65;
        static double BoundaryGap(List<(Double3 A, Double3 B)> first, List<(Double3 A, Double3 B)> second) =>
            first.Max(segment => Math.Max(second.Min(other => DistanceTo(segment.A, other)),
                second.Min(other => DistanceTo(segment.B, other))));

        static double DistanceTo(Double3 point, (Double3 A, Double3 B) segment)
        {
            var axis = segment.B - segment.A;
            double t = Math.Clamp(Double3.Dot(point - segment.A, axis) / axis.LengthSquared, 0, 1);
            return (point - segment.A - axis * t).Length;
        }
    }

}
