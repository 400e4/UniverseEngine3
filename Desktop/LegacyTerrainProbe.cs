using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;

internal static class LegacyTerrainProbe
{
    public static void Run()
    {
        var body = Planet.Create(new(19,0),19,6_371_000,classOverride: PlanetClass.Airless,
            terrainVersion: Planet.LegacyTerrainVersion);
        var terrain = new TerrainState(body);
        int fineLevel = (int)Math.Ceiling(Math.Log2(2 * body.Radius / 17));
        var coarse = Patch.AtDirection(body.Landing, fineLevel - 1);
        var fine = (coarse with { X = coarse.X + 1 }).Child(0);
        var up = coarse.Direction(1,.25);
        var point = body.Surface(up) - up * .8;
        var edit = new Excavation(point, 2, 1);
        terrain.Restore([new(point.X, point.Y, point.Z, edit.Radius, 1)]);
        var near = PatchStream.Select(terrain, new(point + up * 2, body.Heading, up, false, 0));
        var far = PatchStream.Select(terrain, new(point + up * 300, body.Heading, up, true, 0, Descending: true));
        Console.WriteLine($"Edited volumetric leaves at 2 m and 300 m: {near.Count(t => t.Key is { Revision: > 0, Volume: true })}/{far.Count(t => t.Key is { Revision: > 0, Volume: true })}");
        Compare(coarse, fine, edit, 0, .5, "2:1 excavation");
        var faceA = new Patch(0, fineLevel, (1 << fineLevel) - 1, 1 << (fineLevel - 1));
        var faceB = Patch.AtDirection(faceA.Direction(1.00001, .5), fineLevel);
        var edge = faceA.Direction(1, .5);
        Compare(faceA, faceB, new(body.Surface(edge) - edge * .8, 2, 1), 0, 1, "cube face excavation");

        var ocean = new Planet(new(1,0),73,180,
            PlanetProfile.For(PlanetClass.Ocean) with { SeaLevel = 1.2, SparseIslands = false, Caves = false });
        var wet = new TerrainState(ocean);
        var bed = ocean.Surface(Double3.YAxis);
        var cavity = bed - bed.Unit * 4.5;
        wet.Restore([new(cavity.X,cavity.Y,cavity.Z,2,1)]);
        bool sealedDry = wet.LiquidAt(cavity) is null;
        var opening = bed - bed.Unit * 1.25;
        wet.Restore([new(opening.X,opening.Y,opening.Z,2,2)]);
        Console.WriteLine($"Cavity dry when isolated: {sealedDry}; full level assigned on opening with no simulation step: {wet.LiquidAt(cavity) is not null}");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        int vertices = 0;
        for (int i = 0; i < 40; i++)
            vertices += PlanetMesh.Build(body,new(coarse,true,1),[edit]).Vertices.Length;
        Console.WriteLine(FormattableString.Invariant(
            $"Edited coarse patch: {vertices / 40} vertices, {timer.Elapsed.TotalMilliseconds / 40:F2} ms, {(GC.GetAllocatedBytesForCurrentThread()-bytes)/40} allocated bytes"));

        void Compare(Patch a, Patch b, Excavation brush, double start, double end, string name)
        {
            var normal = Double3.Cross(a.Direction(1,0),a.Direction(1,1)).Unit;
            var vertsA = Edge(PlanetMesh.Build(body,new(a,true,1),[brush]));
            var vertsB = Edge(PlanetMesh.Build(body,new(b,true,1),[brush]));
            double delta = Math.Max(Distance(vertsA,vertsB),Distance(vertsB,vertsA));
            Console.WriteLine(FormattableString.Invariant($"{name}: {vertsA.Length}/{vertsB.Length} cut vertices, maximum nearest vertex gap {delta:F6} m"));

            Double3[] Edge(PlanetMesh mesh) => mesh.Vertices.Where(v => v.Surface.W == 0)
                .Select(v => mesh.Origin + new Double3(v.Position.X,v.Position.Y,v.Position.Z))
                .Where(p => Math.Abs(Double3.Dot(p,normal)) < 0.00001 && (p-brush.Center).Length < 2.15 &&
                    p.Length - body.Surface(p.Unit).Length < -.1 &&
                    Double3.Dot(p, a.Direction(1,end)-a.Direction(1,start)) >=
                    body.Radius * Double3.Dot(a.Direction(1,start),a.Direction(1,end)-a.Direction(1,start)) - .01 &&
                    Double3.Dot(p, a.Direction(1,end)-a.Direction(1,start)) <=
                    body.Radius * Double3.Dot(a.Direction(1,end),a.Direction(1,end)-a.Direction(1,start)) + .01)
                .ToArray();
            static double Distance(Double3[] from, Double3[] to) =>
                from.Length == 0 || to.Length == 0 ? double.PositiveInfinity : from.Max(p => to.Min(q => (p-q).Length));
        }
    }
}
