using Universe.Generation;
using Universe.Simulation;

namespace Universe.Rendering;

internal static class PatchStream
{
    public const double SurfaceDetailAltitude = 85;
    public const double SurfaceCameraTransitionAltitude = 10_000;
    public const double SurfacePropDetailDistance = 220;
    public const double SurfaceGrassDetailDistance = 50;
    private const double MaximumPropPatchWidth = 180;
    private const double MaximumGrassPatchWidth = 64;
    public const double SubdivisionDistance = 1.95;
    private const double NeighborOffset = 1e-5;
    private const double MinimumPatchWidth = 17;

    public static double Clearance(Planet body, Double3 eye) =>
        eye.Length - body.Radius - body.Height(eye.Unit);

    public static double OccludingRadius(Planet body) =>
        body.Radius - body.Relief * (body.Geology.HasValue ? 2.5 : 1.25) - Math.Min(body.Radius * .025, 8);

    public static bool KeepResident(Planet body, Double3 eye, TileKey key, TerrainEdit[] edits)
    {
        if (edits.Length == 0) return true;
        var direction = key.Patch.Direction(.5, .5);
        if (Double3.Dot(direction, eye.Unit) >= -.35) return true;
        double inner = OccludingRadius(body);
        double outer = body.Radius + body.Relief * 3 + 128;
        foreach (var edit in edits)
        {
            double distance = edit.BoundsCenter.Length;
            inner = Math.Min(inner, Math.Max(0, distance - edit.BoundsRadius));
            outer = Math.Max(outer, distance + edit.BoundsRadius);
        }
        double centerRadius = (inner + outer) * .5;
        double extent = (outer - inner) * .5 + key.Patch.Width * outer + 20;
        return PlanetVisibility.AboveHorizon(direction * centerRadius - eye, extent, eye.Length, -eye.Unit, inner);
    }

    public static (TileKey Key, TerrainEdit[] Edits, TerrainEdit[] LiquidEdits)[] Select(TerrainState terrain, PlanetCamera camera,
        int maximumCameraLevel = int.MaxValue)
    {
        var body = terrain.Planet;
        var eye = camera.Eye;
        var eyeDirection = eye.Unit;
        double eyeRadius = eye.Length;
        double clearance = Math.Max(0, Clearance(body, eye));
        bool surfaceDetail = body.Profile.Solid &&
            (!camera.Orbit || camera.Descending || clearance < SurfaceDetailAltitude);
        bool nearVolume = surfaceDetail && (!camera.Descending || clearance < SurfaceDetailAltitude);
        double minimumPatchWidth = body.Radius < 512 ?
            Math.Max(MinimumPatchWidth, Math.Min(32, body.Radius * .5)) : MinimumPatchWidth;
        double maximumGrassPatchWidth = body.Radius < 512 ?
            Math.Max(MaximumGrassPatchWidth, body.Radius * .5) : MaximumGrassPatchWidth;
        int desiredCameraLevel = LevelForWidth(Math.Max(minimumPatchWidth, clearance * .1));
        int cameraLevel = Math.Min(maximumCameraLevel, desiredCameraLevel);
        nearVolume &= cameraLevel == desiredCameraLevel;
        // Small saved edits cannot affect orbital pixels, but forcing their finest
        // volumetric meshes keeps an entire deep quadtree resident from orbit.
        // Retain them in TerrainState and stream them in when their projected size
        // becomes relevant. Long strokes use their full conservative bounds.
        var edits = terrain.Snapshot(default, body.Radius * 4).Where(edit =>
            (eye - edit.BoundsCenter).Length <= edit.BoundsRadius + Math.Max(1024, edit.BoundsRadius * 256)).ToArray();
        var leaves = new Dictionary<Patch, (TileKey Key, TerrainEdit[] Edits)>();
        for (int face = 0; face < 6; face++)
        {
            var root = new Patch(face, 0, 0, 0);
            Visit(root, Intersecting(root, edits));
        }

        // Each finer leaf checks the other side of its own edge. Both halves of a coarse edge
        // therefore participate even when its neighbor occupies only a small fraction of the edge.
        while (true)
        {
            var split = new HashSet<Patch>();
            foreach (var patch in leaves.Keys)
            {
                MarkCoarse(patch.Direction(-NeighborOffset, .5));
                MarkCoarse(patch.Direction(1 + NeighborOffset, .5));
                MarkCoarse(patch.Direction(.5, -NeighborOffset));
                MarkCoarse(patch.Direction(.5, 1 + NeighborOffset));

                void MarkCoarse(Double3 direction)
                {
                    for (int level = patch.Level - 2; level >= 0; level--)
                    {
                        var other = Patch.AtDirection(direction, level);
                        if (leaves.ContainsKey(other)) split.Add(other);
                    }
                }
            }
            if (split.Count == 0) break;
            foreach (var patch in split)
            {
                var parentEdits = leaves[patch].Edits;
                leaves.Remove(patch);
                for (int child = 0; child < 4; child++)
                {
                    var subpatch = patch.Child(child);
                    Visit(subpatch, Intersecting(subpatch, parentEdits));
                }
            }
        }

        int deepest = leaves.Keys.Max(patch => patch.Level);
        var result = new (TileKey Key, TerrainEdit[] Edits, TerrainEdit[] LiquidEdits)[leaves.Count];
        int index = 0;
        foreach (var (key, localEdits) in leaves.Values)
        {
            var patch = key.Patch;
            const ushort low = 0x00ff, high = 0xff00;
            ushort left = 0, right = 0, bottom = 0, top = 0;
            ushort shellLeft = 0, shellRight = 0, shellBottom = 0, shellTop = 0;
            Edge(patch.Direction(-NeighborOffset, .25), low, ref left, ref shellLeft);
            Edge(patch.Direction(-NeighborOffset, .75), high, ref left, ref shellLeft);
            Edge(patch.Direction(1 + NeighborOffset, .25), low, ref right, ref shellRight);
            Edge(patch.Direction(1 + NeighborOffset, .75), high, ref right, ref shellRight);
            Edge(patch.Direction(.25, -NeighborOffset), low, ref bottom, ref shellBottom);
            Edge(patch.Direction(.75, -NeighborOffset), high, ref bottom, ref shellBottom);
            Edge(patch.Direction(.25, 1 + NeighborOffset), low, ref top, ref shellTop);
            Edge(patch.Direction(.75, 1 + NeighborOffset), high, ref top, ref shellTop);
            byte shellCorners = 0;
            if (key.Volume && body.Profile.Caves)
            {
                Corner(-NeighborOffset, -NeighborOffset, 1);
                Corner(1 + NeighborOffset, -NeighborOffset, 2);
                Corner(-NeighborOffset, 1 + NeighborOffset, 4);
                Corner(1 + NeighborOffset, 1 + NeighborOffset, 8);
            }
            var renderEdits = localEdits.Where(edit => patch.Level >= EditLevel(edit)).ToArray();
            result[index++] = (key with
            {
                EdgeStitches = new(left, right, bottom, top),
                SurfaceEdges = new(shellLeft, shellRight, shellBottom, shellTop),
                SurfaceCorners = shellCorners
            }, renderEdits, localEdits);

            void Edge(Double3 direction, ushort mask, ref ushort stitches, ref ushort shell)
            {
                var neighbor = FindLeaf(direction, Math.Min(deepest, patch.Level + 1));
                if (neighbor.Patch.Level > patch.Level) stitches |= mask;
                if (key.Volume && body.Profile.Caves && !neighbor.Volume) shell |= mask;
            }

            void Corner(double u, double v, byte bit)
            {
                if (!FindLeaf(patch.Direction(u, v), deepest).Volume) shellCorners |= bit;
            }
        }
        return result;

        int LevelForWidth(double width) =>
            Math.Max(3, (int)Math.Ceiling(Math.Log2(2 * body.Radius / width)));

        int EditLevel(TerrainEdit edit) => LevelForWidth(Math.Max(MinimumPatchWidth, edit.Radius * 4));

        TileKey FindLeaf(Double3 direction, int level)
        {
            for (; level >= 0; level--)
                if (leaves.TryGetValue(Patch.AtDirection(direction, level), out var tile)) return tile.Key;
            throw new InvalidOperationException("Planetary patch hierarchy has incomplete coverage.");
        }

        void Visit(Patch patch, TerrainEdit[] localEdits)
        {
            double width = patch.Width * body.Radius;
            var center = patch.Origin(body);
            double distance = (eye - center).Length;
            double arc = (eyeDirection - center.Unit).Length * body.Radius;
            double priority = surfaceDetail ? Math.Min(distance, arc + Math.Abs(eyeRadius - center.Length) * .3) : distance;
            bool nearSurface = surfaceDetail && arc < 20 + width * .72;
            // The camera's coarse miniature-world budget must not determine edit resolution:
            // a 90 m patch has cells several times wider than the normal terrain brush.
            bool refineEdit = localEdits.Any(edit => patch.Level < Math.Min(maximumCameraLevel, EditLevel(edit)));
            if (refineEdit || patch.Level < cameraLevel && (patch.Level < 2 || nearSurface || priority < width * SubdivisionDistance))
            {
                for (int child = 0; child < 4; child++)
                {
                    var subpatch = patch.Child(child);
                    Visit(subpatch, Intersecting(subpatch, localEdits));
                }
                return;
            }

            var renderEdits = localEdits.Where(edit => patch.Level >= EditLevel(edit)).ToArray();
            bool volume = renderEdits.Length > 0 || nearVolume && patch.Level >= cameraLevel && arc < 47;
            bool props = surfaceDetail && width <= MaximumPropPatchWidth &&
                priority < SurfacePropDetailDistance + width * .72;
            bool grass = props && body.Class is (PlanetClass.Terran or PlanetClass.Ocean) &&
                width <= maximumGrassPatchWidth && priority < SurfaceGrassDetailDistance + width * .72;
            int revision = localEdits.Length == 0 ? 0 : localEdits.Max(edit => edit.Revision);
            leaves.Add(patch, (new(patch, volume, revision, Props: props, Grass: grass), localEdits));
        }
    }

    private static TerrainEdit[] Intersecting(Patch patch, TerrainEdit[] edits)
    {
        if (edits.Length == 0) return edits;
        Span<Double3> planes = stackalloc Double3[4];
        patch.Planes(planes);
        var intersecting = new List<TerrainEdit>();
        foreach (var edit in edits)
        {
            bool inside = true;
            foreach (var plane in planes)
            {
                double a = Double3.Dot(plane, edit.Center);
                double b = edit.End is { } end ? Double3.Dot(plane, end) : a;
                if (Math.Max(a, b) >= -edit.InfluenceRadius - TerrainField.NormalSampleOffset) continue;
                inside = false;
                break;
            }
            if (inside) intersecting.Add(edit);
        }
        return intersecting.ToArray();
    }
}
