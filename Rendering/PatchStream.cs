using Universe.Generation;
using Universe.Simulation;

namespace Universe.Rendering;

internal static class PatchStream
{
    public const double SurfaceDetailAltitude = 85;
    public const double SurfaceCameraTransitionAltitude = 10_000;
    public const double SubdivisionDistance = 1.95;
    private const double EditAwarePatchWidth = 64;

    public static double Clearance(Planet body, Double3 eye) =>
        eye.Length - body.Radius - body.Height(eye.Unit);

    public static (TileKey Key, TerrainEdit[] Edits)[] Select(TerrainState terrain, PlanetCamera camera)
    {
        var body = terrain.Planet;
        var eye = camera.Eye;
        var eyeDirection = eye.Unit;
        double eyeRadius = eye.Length;
        bool orbit = camera.Orbit;
        double clearance = Math.Max(0,Clearance(body,eye));
        bool surfaceDetail = body.Profile.Solid &&
            (!orbit || camera.Descending || clearance < SurfaceDetailAltitude);
        var selected = new List<(TileKey, TerrainEdit[])>();
        int finestLevel = (int)Math.Ceiling(Math.Log2(2 * body.Radius / 17));
        double targetWidth = Math.Max(17,clearance*.1);
        int maxLevel = Math.Clamp((int)Math.Ceiling(Math.Log2(2 * body.Radius / targetWidth)),3,finestLevel);
        for (int face = 0; face < 6; face++) Visit(new(face,0,0,0));
        return AddStitchMasks(BalanceLeaves(selected));

        void Visit(Patch patch)
        {
            double width = patch.Width * body.Radius;
            var center = patch.Origin(body);
            double distance = (eye-center).Length;
            // Patch centers can be above or below the camera by much more than the local spacing.
            // The angular term keeps close surface tiles refined at real-world radii.
            double arc = (eyeDirection - center.Unit).Length * body.Radius;
            double priority = surfaceDetail ? Math.Min(distance, arc + Math.Abs(eyeRadius-center.Length)*.3) : distance;
            bool nearSurface = surfaceDetail && arc < 20 + width * .72;
            if (patch.Level < maxLevel && (patch.Level < 2 || nearSurface || priority < width * SubdivisionDistance))
            {
                for (int child = 0; child < 4; child++) Visit(patch.Child(child));
                return;
            }

            bool volume = surfaceDetail && (!camera.Descending || clearance < SurfaceDetailAltitude) &&
                patch.Level == maxLevel && arc < 47;
            // Surface-only water meshes need edit revisions too, or cached shorelines survive mining.
            var edits = surfaceDetail && width <= EditAwarePatchWidth
                ? terrain.Snapshot(center,Math.Max(16,width)).Where(edit => Intersects(patch,edit)).ToArray()
                : [];
            selected.Add((new(patch,volume,edits.Length == 0 ? 0 : edits.Max(edit => Math.Max(edit.Revision, edit.FloodRevision))), edits));
        }
    }

    private static List<(TileKey, TerrainEdit[])> BalanceLeaves(List<(TileKey, TerrainEdit[])> selected)
    {
        while (true)
        {
            var leaves = selected.Select((tile, index) => (tile.Item1.Patch, index))
                .ToDictionary(item => item.Patch, item => item.index);
            int deepest = selected.Max(tile => tile.Item1.Patch.Level);
            var split = new HashSet<Patch>();

            for (int i = 0; i < selected.Count; i++)
            {
                var key = selected[i].Item1;
                if (key.Volume) continue;
                var patch = key.Patch;
                for (int sample = 0; sample < 16; sample++)
                {
                    double along = (sample + .5) / 16;
                    if (HasCoarseGap(patch.Direction(-1e-7,along),patch.Level) ||
                        HasCoarseGap(patch.Direction(1 + 1e-7,along),patch.Level) ||
                        HasCoarseGap(patch.Direction(along,-1e-7),patch.Level) ||
                        HasCoarseGap(patch.Direction(along,1 + 1e-7),patch.Level))
                        split.Add(patch);
                }

                bool HasCoarseGap(Double3 direction, int ownLevel)
                {
                    for (int level = deepest; level > ownLevel + 1; level--)
                        if (leaves.ContainsKey(Patch.AtDirection(direction,level))) return true;
                    return false;
                }
            }

            if (split.Count == 0) return selected;
            var balanced = new List<(TileKey, TerrainEdit[])>(selected.Count + split.Count * 3);
            foreach (var tile in selected)
            {
                var key = tile.Item1;
                if (!split.Contains(key.Patch))
                {
                    balanced.Add(tile);
                    continue;
                }

                for (int child = 0; child < 4; child++)
                    balanced.Add((key with
                    {
                        Patch = key.Patch.Child(child),
                        Volume = false,
                        Revision = 0,
                        EdgeStitches = default
                    }, []));
            }
            selected = balanced;
        }
    }

    private static (TileKey Key, TerrainEdit[] Edits)[] AddStitchMasks(List<(TileKey, TerrainEdit[])> selected)
    {
        var leaves = selected.Select((tile, index) => (tile.Item1.Patch, index))
            .ToDictionary(item => item.Patch, item => item.index);
        int deepest = selected.Max(tile => tile.Item1.Patch.Level);
        var result = new (TileKey Key, TerrainEdit[] Edits)[selected.Count];

        for (int i = 0; i < selected.Count; i++)
        {
            var (key, edits) = selected[i];
            var patch = key.Patch;
            ushort left = 0, right = 0, bottom = 0, top = 0;
            for (int sample = 0; sample < 16; sample++)
            {
                double along = (sample + .5) / 16;
                FindNeighbor(patch.Direction(-1e-7, along), patch.Level, out int neighborLeft);
                FindNeighbor(patch.Direction(1 + 1e-7, along), patch.Level, out int neighborRight);
                FindNeighbor(patch.Direction(along, -1e-7), patch.Level, out int neighborBottom);
                FindNeighbor(patch.Direction(along, 1 + 1e-7), patch.Level, out int neighborTop);
                ushort bit = (ushort)(1 << sample);
                if (neighborLeft > patch.Level) left |= bit;
                if (neighborRight > patch.Level) right |= bit;
                if (neighborBottom > patch.Level) bottom |= bit;
                if (neighborTop > patch.Level) top |= bit;
            }
            result[i] = (key with { EdgeStitches = new(left,right,bottom,top) }, edits);
        }

        return result;

        void FindNeighbor(Double3 direction, int ownLevel, out int neighborLevel)
        {
            neighborLevel = ownLevel;
            for (int level = deepest; level > ownLevel; level--)
            {
                var candidate = Patch.AtDirection(direction, level);
                if (!leaves.ContainsKey(candidate)) continue;
                neighborLevel = level;
                return;
            }
        }
    }

    private static bool Intersects(Patch patch, TerrainEdit edit)
    {
        Span<Double3> corners = [patch.Direction(0,0), patch.Direction(1,0), patch.Direction(1,1), patch.Direction(0,1)];
        var center = patch.Direction(.5,.5);
        for (int i = 0; i < 4; i++)
        {
            var normal = Double3.Cross(corners[i],corners[(i+1)%4]).Unit;
            if (Double3.Dot(normal,center) < 0) normal = -normal;
            if (Double3.Dot(normal,edit.Center) < -edit.InfluenceRadius) return false;
        }
        return true;
    }
}


