using System.Diagnostics;
using System.Numerics;
using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;

internal static partial class Verify
{
    public static void RunTerrain()
    {
        VerifyTerrainAuthority();
        VerifyTerrainContinuity();
        VerifyExcavationMesh();
        VerifyNearPlanetLod();
    }

    private static void VerifyTerrainContinuity()
    {
        foreach (var operation in new[] { TerrainOperation.Excavate, TerrainOperation.Deposit })
        {
            var miniature = Planet.Create(new(19, 0), 19, 180, classOverride: PlanetClass.Terran);
            var edited = new TerrainState(miniature);
            var spot = miniature.Surface(miniature.Landing.Unit);
            edited.Edit(operation, spot, operation == TerrainOperation.Excavate ? 1.8 : 1.1);
            var camera = new PlanetCamera(spot + spot.Unit * 3, miniature.Heading, spot.Unit, false, 0);
            var tiles = PatchStream.Select(edited, camera);
            var affected = tiles.Where(tile => tile.Edits.Length > 0).ToArray();
            Require(affected.Length > 0 && affected.All(tile => tile.Key.Volume &&
                tile.Key.Patch.Width * miniature.Radius <= 17.001),
                "miniature dig and deposit use brush-scale volumetric patches");
            Require(affected.Any(tile => PlanetMesh.Build(miniature, tile.Key, tile.Edits).Vertices.Any(vertex =>
                vertex.Surface.W == 0 && (tile.Key.Patch.Origin(miniature) +
                    new Double3(vertex.Position.X, vertex.Position.Y, vertex.Position.Z) - spot).Length < 3)),
                "miniature edited terrain has visible geometry near the brush");
        }
        var body = Planet.Create(new(19, 0), 19, 6_371_000, classOverride: PlanetClass.Airless,
            terrainVersion: Planet.LegacyTerrainVersion);
        var terrain = new TerrainState(body);
        int fineLevel = (int)Math.Ceiling(Math.Log2(2 * body.Radius / 17));
        var coarse = Patch.AtDirection(body.Landing, fineLevel - 1);
        var fine = (coarse with { X = coarse.X + 1 }).Child(0);
        var up = coarse.Direction(1, .25);
        var point = body.Surface(up) - up * .8;
        var edit = terrain.Edit(TerrainOperation.Excavate, point, 2);
        var coarseKey = new TileKey(coarse, true, 1, new(0, ushort.MaxValue, 0, 0));
        var fineKey = new TileKey(fine, true, 1);
        double differentLodError = Compare(coarseKey, fineKey, edit, .5);
        var faceA = new Patch(0, fineLevel, (1 << fineLevel) - 1, 1 << (fineLevel - 1));
        var faceB = Patch.AtDirection(faceA.Direction(1.00001, .5), fineLevel);
        var edge = faceA.Direction(1, .5);
        var faceEdit = terrain.Edit(TerrainOperation.Excavate, body.Surface(edge) - edge * .8, 2);
        double faceError = Compare(new(faceA, true, 2), new(faceB, true, 2), faceEdit, 1);
        var before = terrain.Sample(point);
        var nearEditCamera = new PlanetCamera(point + up * 300, body.Heading, up, true, 0, Descending: true);
        var intermediate = PatchStream.Select(terrain, nearEditCamera, fineLevel - 2);
        Require(intermediate.Max(tile => tile.Key.Patch.Level) <= fineLevel - 2 &&
            intermediate.All(tile => tile.Edits.All(item => item.Revision != edit.Revision)),
            "saved edits respect intermediate LOD and wait for brush-scale meshes");
        foreach (double clearance in new[] { 2, 300, 30_000_000, 2 })
        {
            var selection = PatchStream.Select(terrain,
                new(point + up * clearance, body.Heading, up, clearance > 2, 0, Descending: true));
            var atEdit = selection.Single(tile => Patch.AtDirection(up, tile.Key.Patch.Level) == tile.Key.Patch);
            if (clearance < 1000)
                Require(atEdit.Key.Volume && atEdit.Edits.Any(item => item.Revision == edit.Revision),
                    "edited volumetric tile returns when the camera approaches");
            else
                Require(atEdit.Edits.All(item => item.Revision != edit.Revision),
                    "small edits do not force deep volumetric meshes from orbit");
            Require(terrain.Sample(point) == before, "camera selection does not change the edited field");
        }

        var deep = body.Surface(coarse.Direction(.5, .5));
        var tunnelUp = deep.Unit;
        var east = Double3.Cross(tunnelUp, Double3.YAxis).Unit;
        var start = deep - tunnelUp * 68 - east * 6;
        var end = start + east * 12;
        var tunnel = terrain.Edit(TerrainOperation.Excavate, start, 2, end);
        var center = (start + end) * .5;
        var mesh = PlanetMesh.Build(body, new(coarse, true, 3), [tunnel]);
        Require(mesh.Vertices.Any(v => (mesh.Origin + ToDouble(v.Position) - center).Length < 2.5),
            "deep tunnel produces a surface below the natural cave sampling range");
        var seam = coarse.Direction(1,.25);
        var lateral = Double3.Cross(seam, Double3.YAxis).Unit;
        var shaft = body.Surface(seam) - seam * 68;
        var longTunnel = terrain.Edit(TerrainOperation.Excavate, shaft - lateral * 36, 2.2, shaft + lateral * 36);
        var sections = Enumerable.Range(-6, 13).Select(step => shaft + lateral * (step * 5.0))
            .GroupBy(p => Patch.AtDirection(p, fineLevel)).ToArray();
        Require(sections.Length >= 3, "long tunnel spans multiple fine patches");
        foreach (var section in sections)
        {
            var walls = PlanetMesh.Build(body, new(section.Key, true, 4), [longTunnel]);
            Require(section.All(p => terrain.Sample(p) > 0 && walls.Vertices.Any(vertex =>
                (walls.Origin + ToDouble(vertex.Position) - p).Length < 2.6)),
                "each streamed tunnel section has continuous void and a rendered wall");
        }
        Require(terrain.Raycast(shaft, seam, 8, out var roof) &&
            terrain.Mine(shaft, seam) && terrain.Sample(roof) > 0,
            "the normal mining ray excavates a tunnel wall below the former depth limit");

        var timer = Stopwatch.StartNew();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        int vertices = 0;
        for (int i = 0; i < 40; i++) vertices += PlanetMesh.Build(body, coarseKey, [edit]).Vertices.Length;
        long bytesPerBuild = (GC.GetAllocatedBytesForCurrentThread() - allocated) / 40;
        Console.WriteLine(FormattableString.Invariant(
            $"Terrain boundaries: mixed LOD {differentLodError:G4} m, cube face {faceError:G4} m."));
        Console.WriteLine(FormattableString.Invariant(
            $"Edited coarse patch: {vertices / 40} vertices, {timer.Elapsed.TotalMilliseconds / 40:F2} ms, {bytesPerBuild} allocated bytes."));

        double Compare(TileKey a, TileKey b, TerrainEdit brush, double endFraction)
        {
            var plane = Double3.Cross(a.Patch.Direction(1, 0), a.Patch.Direction(1, 1)).Unit;
            var along = (a.Patch.Direction(1, endFraction) - a.Patch.Direction(1, 0)).Unit;
            var center = a.Patch.Direction(1, endFraction * .5);
            double limit = Double3.Dot(a.Patch.Direction(1, endFraction), along) * body.Radius;
            var meshA = PlanetMesh.Build(body, a, [brush]);
            var meshB = PlanetMesh.Build(body, b, [brush]);
            var first = EdgeVertices(meshA);
            var second = EdgeVertices(meshB);
            Require(first.Length > 4 && second.Length > 4, "excavation intersects both boundary meshes");
            double error = Math.Max(Distance(first, second), Distance(second, first));
            Require(error < 0.00003, $"excavation boundary agrees using shared field samples ({error:G4} m)");
            var segmentsA = EdgeSegments(meshA);
            var segmentsB = EdgeSegments(meshB);
            Require(segmentsA.Count > 2 && segmentsB.Count > 2 &&
                segmentsA.All(EquivalentTo(segmentsB)) && segmentsB.All(EquivalentTo(segmentsA)),
                "mixed neighbors share cut boundary segments and not merely vertex positions");
            return error;

            Double3[] EdgeVertices(PlanetMesh mesh) => mesh.Vertices.Where(v => v.Surface.W == 0)
                .Select(v => mesh.Origin + ToDouble(v.Position))
                .Where(OnCutBoundary).ToArray();

            List<(Double3 A, Double3 B)> EdgeSegments(PlanetMesh mesh)
            {
                var segments = new List<(Double3, Double3)>();
                for (int i = 0; i < mesh.Vertices.Length; i += 3)
                {
                    if (mesh.Vertices[i].Surface.W != 0) continue;
                    for (int side = 0; side < 3; side++)
                    {
                        var start = mesh.Origin + ToDouble(mesh.Vertices[i + side].Position);
                        var end = mesh.Origin + ToDouble(mesh.Vertices[i + (side + 1) % 3].Position);
                        if (OnCutBoundary(start) && OnCutBoundary(end) && (end - start).Length > 0.00003)
                            segments.Add((start, end));
                    }
                }
                return segments;
            }

            bool OnCutBoundary(Double3 p) =>
                Math.Abs(Double3.Dot(p, plane)) < .00002 && (p - brush.Center).Length < 2.15 &&
                p.Length - body.Surface(p.Unit).Length < -.1 &&
                Math.Abs(Double3.Dot(p - center * body.Radius, along)) <=
                Math.Abs(limit - Double3.Dot(center * body.Radius, along)) + .01;

            static Func<(Double3 A, Double3 B), bool> EquivalentTo(List<(Double3 A, Double3 B)> set) =>
                segment => set.Any(other => Close(segment.A, other.A) && Close(segment.B, other.B) ||
                    Close(segment.A, other.B) && Close(segment.B, other.A));

            static bool Close(Double3 a, Double3 b) => (a - b).LengthSquared < 9e-10;
        }

        static double Distance(Double3[] a, Double3[] b) => a.Max(p => b.Min(q => (p - q).Length));
        static Double3 ToDouble(Vector3 v) => new(v.X, v.Y, v.Z);
    }
}
