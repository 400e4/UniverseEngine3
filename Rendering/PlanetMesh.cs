using System.Numerics;
using Universe.Generation;
using Universe.Simulation;

namespace Universe.Rendering;

internal readonly record struct Patch(int Face, int Level, int X, int Y)
{
    public double Width => Math.ScaleB(2.0, -Level);
    public Patch Child(int index) => new(Face,Level+1,X*2+(index&1),Y*2+(index>>1));
    public Double3 Direction(double u, double v)
    {
        double a = -1 + (X + u) * Width, b = -1 + (Y + v) * Width;
        return CubeSphere.Point(Face, a, b).Unit;
    }

    public Double3 Origin(Planet planet) => Direction(.5,.5) * (planet.Radius + planet.Height(Direction(.5,.5)));

    public void Planes(Span<Double3> planes)
    {
        Span<Double3> corners = [Direction(0,0), Direction(1,0), Direction(1,1), Direction(0,1)];
        var center = Direction(.5,.5);
        for (int i = 0; i < corners.Length; i++)
        {
            var normal = Double3.Cross(corners[i], corners[(i + 1) % 4]).Unit;
            planes[i] = Double3.Dot(normal, center) < 0 ? -normal : normal;
        }
    }

    public static Patch AtDirection(Double3 direction, int level)
    {
        var (face, a, b) = CubeSphere.Project(direction);
        int divisions = 1 << level;
        int patchX = Math.Clamp((int)Math.Floor((a + 1) * .5 * divisions), 0, divisions - 1);
        int patchY = Math.Clamp((int)Math.Floor((b + 1) * .5 * divisions), 0, divisions - 1);
        return new(face, level, patchX, patchY);
    }
}

internal readonly record struct PatchEdgeStitches(ushort Left, ushort Right, ushort Bottom, ushort Top)
{
    public bool IsEmpty => Left == 0 && Right == 0 && Bottom == 0 && Top == 0;
    public bool LeftAt(int segment) => (Left & (1 << segment)) != 0;
    public bool RightAt(int segment) => (Right & (1 << segment)) != 0;
    public bool BottomAt(int segment) => (Bottom & (1 << segment)) != 0;
    public bool TopAt(int segment) => (Top & (1 << segment)) != 0;
}

internal readonly record struct TileKey(Patch Patch, bool Volume, int Revision,
    PatchEdgeStitches EdgeStitches = default, PatchEdgeStitches SurfaceEdges = default, byte SurfaceCorners = 0,
    bool Props = false, bool Grass = false);
internal readonly record struct Vertex(Vector3 Position, Vector3 Normal, Vector4 Surface, float LiquidDepth = 0, float FacetTint = 1, float ShoreDistance = 100);
internal sealed record PlanetMesh(Double3 Origin, Vertex[] Vertices)
{
    public int EnvironmentalObjectCount { get; init; }
    internal const int Grid = 16;
    // A tile has 256 cells and emits triangles for every vertical interval. Keep
    // edit-driven shells bounded so malformed or unusually large edits cannot
    // allocate billions of vertices before the renderer can publish the mesh.
    private const int MaximumEditVolumeLayers = 256;
    private const double SkinSampleOffset = .125;
    private static readonly double[] BaseLayers =
        [-36,-34,-32,-30,-28,-26,-24,-22,-20,-18,-16,-14,-12,-11,-10,-9,-8,-7,-6,-5,-4,-3,-2,-1,
         -SkinSampleOffset,0,SkinSampleOffset,1,2,4];
    private readonly record struct Sample(Double3 P, double Field, double Depth);
    
    public static PlanetMesh Build(Planet planet, TileKey key, TerrainEdit[] edits, TerrainEdit[]? liquidEdits = null)
    {
        liquidEdits ??= edits;
        var patch = key.Patch;
        var origin = patch.Origin(planet);
        var vertices = new List<Vertex>();
        int environmentalObjectCount = 0;
        var cutNormals = edits.Length == 0 ? null : new Dictionary<Double3, Vector3>();
        var liquidDepths = new Dictionary<Double3, double>();
        var shoreDistances = new Dictionary<Double3, float>();
        var groundColors = new Dictionary<Double3, Vector3>();
        const int stride = Grid + 1;
        const int columns = stride * stride;
        var ups = new Double3[columns];
        var heights = new double[columns];
        var surface = new Sample[columns];
        for (int y = 0; y <= Grid; y++)
        for (int x = 0; x <= Grid; x++)
        {
            int i = y * stride + x;
            ups[i] = patch.Direction(x/(double)Grid, y/(double)Grid);
            heights[i] = planet.Height(ups[i]);
            surface[i] = new(ups[i] * (planet.Radius + heights[i]), 0, 0);
        }
        var environmentalLanding = planet.Surface(planet.EnvironmentalLandingDirection);


        if (key.Volume) BuildVolume();
        else
        {
            for (int y = 0; y < Grid; y++)
            for (int x = 0; x < Grid; x++)
            {
                int i = y * stride + x;
                bool stitchBottom = y == 0 && key.EdgeStitches.BottomAt(x);
                bool stitchTop = y == Grid - 1 && key.EdgeStitches.TopAt(x);
                bool stitchLeft = x == 0 && key.EdgeStitches.LeftAt(y);
                bool stitchRight = x == Grid - 1 && key.EdgeStitches.RightAt(y);
                if (stitchBottom || stitchTop || stitchLeft || stitchRight)
                    StitchQuad(x, y, i, stitchBottom, stitchRight, stitchTop, stitchLeft, surface, SurfaceAt, 0);
                else
                    Quad(surface[i], surface[i + 1], surface[i + stride], surface[i + stride + 1], 0);
            }
        }

        void BuildVolume()
        {
            using var layers = VolumeLayers(planet, patch, heights, edits).GetEnumerator();
            var lower = new Sample[columns];
            var upper = new Sample[columns];
            var edgeSamples = new Dictionary<(int X, int Y, double H), Sample>();
            Span<Sample> cube = stackalloc Sample[8];
            var extra = new Sample[10];
            Span<bool> stitches = stackalloc bool[4];
            Span<int> ring = stackalloc int[] { 0, 1, 3, 2 };
            if (!layers.MoveNext()) return;
            double low = layers.Current;
            Fill(lower, low);
            while (layers.MoveNext())
            {
                double high = layers.Current;
                Fill(upper, high);
                for (int y = 0; y < Grid; y++)
                for (int x = 0; x < Grid; x++)
                {
                    int i = y * stride + x;
                    cube[0] = lower[i]; cube[1] = lower[i + 1]; cube[2] = lower[i + stride]; cube[3] = lower[i + stride + 1];
                    cube[4] = upper[i]; cube[5] = upper[i + 1]; cube[6] = upper[i + stride]; cube[7] = upper[i + stride + 1];
                    stitches[0] = y == 0 && key.EdgeStitches.BottomAt(x);
                    stitches[1] = x == Grid - 1 && key.EdgeStitches.RightAt(y);
                    stitches[2] = y == Grid - 1 && key.EdgeStitches.TopAt(x);
                    stitches[3] = x == 0 && key.EdgeStitches.LeftAt(y);
                    bool transition = stitches.Contains(true);
                    int solid = 0, count = 8;
                    bool untouched = low == 0 && high == SkinSampleOffset;
                    foreach (var sample in cube) Count(sample);
                    if (transition)
                    {
                        if (stitches[0]) Midpoint(0, 2 * x + 1, 2 * y);
                        if (stitches[1]) Midpoint(1, 2 * x + 2, 2 * y + 1);
                        if (stitches[2]) Midpoint(2, 2 * x + 1, 2 * y + 2);
                        if (stitches[3]) Midpoint(3, 2 * x, 2 * y + 1);
                        Midpoint(4, 2 * x + 1, 2 * y + 1);
                    }
                    if (solid == 0 || solid == count) continue;
                    if (untouched)
                    {
                        if (transition)
                            StitchQuad(x, y, i, stitches[0], stitches[1], stitches[2], stitches[3], surface, SurfaceAt, 0);
                        else Quad(surface[i], surface[i + 1], surface[i + stride], surface[i + stride + 1], 0);
                        continue;
                    }

                    var up = patch.Direction((x + .5) / Grid, (y + .5) / Grid);
                    var center = VolumeSample(up, planet.Height(up), (low + high) * .5, false);
                    if (transition)
                    {
                        HorizontalFace(center, cube, extra, stitches, ring, 0);
                        HorizontalFace(center, cube, extra, stitches, ring, 4);
                    }
                    else
                    {
                        Face(center, cube[0], cube[1], cube[3], cube[2]);
                        Face(center, cube[4], cube[5], cube[7], cube[6]);
                    }

                    for (int side = 0; side < 4; side++)
                    {
                        int a = ring[side], b = ring[(side + 1) % 4];
                        if (stitches[side])
                        {
                            Face(center, cube[a], extra[side], extra[side + 5], cube[a + 4]);
                            Face(center, extra[side], cube[b], cube[b + 4], extra[side + 5]);
                        }
                        else Face(center, cube[a], cube[b], cube[b + 4], cube[a + 4]);
                    }

                    void Midpoint(int edge, int sx, int sy)
                    {
                        var a = BoundarySample(sx, sy, low);
                        var b = BoundarySample(sx, sy, high);
                        extra[edge] = a;
                        extra[edge + 5] = b;
                        count += 2;
                        Count(a);
                        Count(b);
                    }

                    void Count(Sample sample)
                    {
                        if (sample.Field <= 0) solid++;
                        untouched &= sample.Field == -sample.Depth;
                    }
                }
                (lower, upper) = (upper, lower);
                // Shared samples from the current top face will be reused by the layer above it.
                if (edgeSamples.Count > 4096)
                    foreach (var coordinate in edgeSamples.Keys.Where(key => key.H < high).ToArray())
                        edgeSamples.Remove(coordinate);
                low = high;
            }

            void Fill(Sample[] samples, double altitude)
            {
                for (int y = 0; y <= Grid; y++)
                for (int x = 0; x <= Grid; x++)
                {
                    int i = y * stride + x;
                    samples[i] = VolumeSample(ups[i], heights[i], altitude, ShellAt(2 * x, 2 * y));
                }
            }

            Sample BoundarySample(int sx, int sy, double height)
            {
                var key = (sx, sy, height);
                if (!edgeSamples.TryGetValue(key, out var sample))
                {
                    var direction = patch.Direction(sx / (2.0 * Grid), sy / (2.0 * Grid));
                    sample = VolumeSample(direction, planet.Height(direction), height, ShellAt(sx, sy));
                    edgeSamples.Add(key, sample);
                }
                return sample;
            }
        }

        bool ShellAt(int x, int y)
        {
            if (key.SurfaceEdges.IsEmpty && key.SurfaceCorners == 0) return false;
            const int edge = Grid * 2;
            if (x == 0 && IsShell(key.SurfaceEdges.Left, y) || x == edge && IsShell(key.SurfaceEdges.Right, y) ||
                y == 0 && IsShell(key.SurfaceEdges.Bottom, x) || y == edge && IsShell(key.SurfaceEdges.Top, x))
                return true;
            return (x, y) switch
            {
                (0, 0) => (key.SurfaceCorners & 1) != 0,
                (edge, 0) => (key.SurfaceCorners & 2) != 0,
                (0, edge) => (key.SurfaceCorners & 4) != 0,
                (edge, edge) => (key.SurfaceCorners & 8) != 0,
                _ => false
            };

            static bool IsShell(ushort mask, int coordinate)
            {
                int segment = coordinate / 2;
                return (mask & (1 << segment)) != 0 ||
                    coordinate % 2 == 0 && segment > 0 && (mask & (1 << (segment - 1))) != 0;
            }
        }

        Sample VolumeSample(Double3 up, double height, double altitude, bool shell)
        {
            double radius = planet.Radius + height + altitude;
            if (radius < 0) { altitude -= radius; radius = 0; }
            var point = up * radius;
            double field = shell ? altitude : TerrainField.SampleAtAltitude(planet, point, altitude, edits);
            return new(point, field, -altitude);
        }

        void Face(Sample center, Sample a, Sample b, Sample c, Sample d)
        {
            // A world-space diagonal gives the same piecewise-linear face on both sides,
            // including when separate cube faces enumerate the corners in opposite orders.
            if (Before(b.P, a.P) && Before(b.P, c.P) && Before(b.P, d.P) ||
                Before(d.P, a.P) && Before(d.P, b.P) && Before(d.P, c.P))
                (a, b, c, d) = (b, c, d, a);
            Tetra(center, a, b, c);
            Tetra(center, a, c, d);
        }

        void HorizontalFace(Sample center, ReadOnlySpan<Sample> cube, ReadOnlySpan<Sample> extra,
            ReadOnlySpan<bool> stitches, ReadOnlySpan<int> ring, int offset)
        {
            int midpoint = offset == 0 ? 0 : 5;
            for (int side = 0; side < 4; side++)
            {
                var a = cube[ring[side] + offset];
                var b = cube[ring[(side + 1) % 4] + offset];
                var faceCenter = extra[midpoint + 4];
                if (stitches[side])
                {
                    Tetra(center, faceCenter, a, extra[midpoint + side]);
                    Tetra(center, faceCenter, extra[midpoint + side], b);
                }
                else Tetra(center, faceCenter, a, b);
            }
        }

        if (planet.LiquidRadius is double sea && (heights.Min() + planet.Radius - (key.Volume ? 36 : 0) <= sea ||
            liquidEdits.Any(edit => Math.Abs(edit.BoundsCenter.Length - sea) <= edit.BoundsRadius)))
        {
            var water = ups.Select((up, i) => SeaSample(up, heights[i])).ToArray();
            for (int y = 0; y < Grid; y++)
            for (int x = 0; x < Grid; x++)
            {
                int i = y * stride + x;
                bool bottom = y == 0 && key.EdgeStitches.BottomAt(x);
                bool top = y == Grid - 1 && key.EdgeStitches.TopAt(x);
                bool left = x == 0 && key.EdgeStitches.LeftAt(y);
                bool right = x == Grid - 1 && key.EdgeStitches.RightAt(y);
                if (bottom || top || left || right)
                    StitchQuad(x, y, i, bottom, right, top, left, water, WaterAt, 1, clipWet: true);
                else
                {
                    WaterTriangle(water[i], water[i + 1], water[i + stride + 1]);
                    WaterTriangle(water[i], water[i + stride + 1], water[i + stride]);
                }
            }

            Sample WaterAt(double u, double v)
            {
                var up = patch.Direction(u, v);
                return SeaSample(up, planet.Height(up));
            }

            Sample SeaSample(Double3 up, double ground)
            {
                double depth = sea - planet.Radius - ground;
                return new(up * sea, depth, Math.Max(0, depth));
            }
        }

        if (key.Props && planet.Profile.Solid && planet.EnvironmentalObjectsEnabled) BuildStones();
        if (key.Grass && planet.EnvironmentalObjectsEnabled) BuildGrass();
        return new(origin, vertices.ToArray()) { EnvironmentalObjectCount = environmentalObjectCount };

        void BuildStones()
        {
            int detailLevel = PropCellLevel();
            var (startX, endX, startY, endY) = CellRange(detailLevel);
            ulong seed = planet.Seed ^ 0x6a09e667f3bcc909UL;
            var baseColor = Vector3.Lerp(planet.Profile.Deep, new(.43f, .40f, .35f), .42f);
            for (int y = startY; y <= endY; y++)
            for (int x = startX; x <= endX; x++)
            {
                var cellSeed = Noise.Mix(seed ^ (ulong)x ^ ((ulong)y << 21) ^ ((ulong)patch.Face << 42));
                var cell = new Patch(patch.Face, detailLevel, x, y);
                int count = 1 + (int)(Noise.Hash(x, y, patch.Face, cellSeed) * 2);
                for (int rock = 0; rock < count; rock++)
                {
                    double offset = 10 + rock * 8;
                    var up = cell.Direction(
                        .12 + .76 * Noise.Hash(x, y, patch.Face, cellSeed + (ulong)offset),
                        .12 + .76 * Noise.Hash(x, y, patch.Face, cellSeed + (ulong)offset + 1));
                    AddStone(up, Noise.Mix(cellSeed + (ulong)rock * 17), false);
                }

                if (Noise.Hash(x, y, patch.Face, cellSeed + 31) < .035)
                {
                    var up = cell.Direction(
                        .18 + .64 * Noise.Hash(x, y, patch.Face, cellSeed + 32),
                        .18 + .64 * Noise.Hash(x, y, patch.Face, cellSeed + 33));
                    AddStone(up, Noise.Mix(cellSeed + 34), true);
                }

                void AddStone(Double3 up, ulong shapeSeed, bool boulder)
                {
                    if (Patch.AtDirection(up, patch.Level) != patch || planet.RockOutcropHeight(up) > .15) return;
                    var environment = PlanetEnvironment.Sample(planet, up);
                    if (Noise.Hash(x, y, patch.Face, shapeSeed + 71) >
                        Math.Clamp(.18 + environment.RockSuitability * .82, 0, 1)) return;
                    var point = planet.Surface(up);
                    if (planet.LiquidAt(up) is { } liquid && point.Length < liquid.Radius + .2)
                        return;

                    double sizeRoll = Noise.Hash(x, y, patch.Face, shapeSeed + 3);
                    double size = boulder ? 3.1 + sizeRoll * 3.4 :
                        sizeRoll < .42 ? .28 + sizeRoll * 1.7 : .95 + sizeRoll * 1.55;
                    size *= 1 + (Noise.Hash(x, y, patch.Face, shapeSeed + 72) - .5) * environment.ObjectScaleVariation;
                    size = Math.Min(size, Math.Min(6.5, planet.Radius * .035));
                    if ((point - environmentalLanding).Length < Math.Max(4, size * 1.5)) return;
                    if (edits.Length > 0 && TerrainField.SampleAtAltitude(planet, point - up * .12, -.12, edits) > 0)
                        return;
                    point -= up * size * .12;
                    var variation = (float)(.78 + .42 * Noise.Hash(x, y, patch.Face, shapeSeed + 4));
                    var tint = baseColor * variation;
                    if (Noise.Hash(x, y, patch.Face, shapeSeed + 5) < .34)
                        tint *= new Vector3(1.13f, .91f, .78f);
                    int sides = 4 + (int)(Noise.Hash(x, y, patch.Face, shapeSeed + 6) * 4);
                    var geology = planet.InspectGeomorphology(up)?.ProvinceFamily ?? GeologicalProvinceFamily.Craton;
                    if (planet.Class is PlanetClass.Ice or PlanetClass.IceGiant || geology == GeologicalProvinceFamily.Cryogenic)
                        Crystal(point, up, size, tint, shapeSeed);
                    else if (geology == GeologicalProvinceFamily.Volcanic || planet.Class == PlanetClass.Lava)
                        Column(point, up, size, tint, shapeSeed, sides + 1);
                    else if (geology is GeologicalProvinceFamily.Sedimentary or GeologicalProvinceFamily.Aeolian)
                        Layered(point, up, size, tint, shapeSeed, sides);
                    else
                        Stone(point, up, size, tint, shapeSeed, sides);
                    environmentalObjectCount++;
                }
            }
        }

        void BuildGrass()
        {
            if (!planet.Profile.Solid) return;
            int detailLevel = PropCellLevel();
            var (startX, endX, startY, endY) = CellRange(detailLevel);
            ulong seed = planet.Seed ^ 0xbb67ae8584caa73bUL;
            float classDensity = planet.Class == PlanetClass.Terran ? .92f : .48f;
            for (int y = startY; y <= endY; y++)
            for (int x = startX; x <= endX; x++)
            {
                var cellSeed = Noise.Mix(seed ^ (ulong)x ^ ((ulong)y << 21) ^ ((ulong)patch.Face << 42));
                var cell = new Patch(patch.Face, detailLevel, x, y);
                // Trees use their own sparse 4x4 lattice. Their placement does not depend
                // on whether a nearby grass blade happened to pass its density test.
                for (int treeIndex = 0; treeIndex < 16; treeIndex++)
                {
                    double tu = ((treeIndex & 3) + .18 + .64 * Noise.Hash(x, y, patch.Face, cellSeed + (ulong)treeIndex + 410)) / 4;
                    double tv = ((treeIndex >> 2) + .18 + .64 * Noise.Hash(x, y, patch.Face, cellSeed + (ulong)treeIndex + 450)) / 4;
                    var treeUp = cell.Direction(tu, tv);
                    if (Patch.AtDirection(treeUp, patch.Level) != patch || planet.RockOutcropHeight(treeUp) > .15) continue;
                    var treeEnvironment = PlanetEnvironment.Sample(planet, treeUp);
                    double forest = treeEnvironment.Weight(BiomeId.Forest);
                    double grove = .30 + .70 * Noise.Value(treeUp * 5.1, planet.Seed + 0x3c6ef372);
                    double plantSuitability = treeEnvironment.BiologicalSuitability * Math.Clamp(
                        .14 + .68 * forest + .32 * treeEnvironment.Weight(BiomeId.DryGrasslands) +
                        .20 * treeEnvironment.Weight(BiomeId.TemperatePlain) +
                        .45 * treeEnvironment.Weight(BiomeId.AridDesert), 0, 1) *
                        Math.Clamp(.25 + treeEnvironment.Moisture, .15, 1);
                    var species = FloraCatalog.Select(planet, treeEnvironment,
                        Noise.Hash(x, y, patch.Face, cellSeed + (ulong)treeIndex + 492));
                    double treeSuitability = plantSuitability * (species.Morphology switch
                    {
                        FloraMorphology.Shrub => .75,
                        FloraMorphology.Succulent => .90,
                        _ => 1
                    });
                    if (treeSuitability < .08 || Noise.Hash(x, y, patch.Face, cellSeed + (ulong)treeIndex + 490) >
                        Math.Clamp(treeSuitability * grove * .32, 0, .24)) continue;
                    var treePoint = planet.Surface(treeUp);
                    if ((treePoint - environmentalLanding).Length < 36 ||
                        planet.LiquidAt(treeUp) is { } bodyLiquid && treePoint.Length < bodyLiquid.Radius + .2 ||
                        edits.Any(edit => (treePoint - edit.BoundsCenter).Length < edit.BoundsRadius + 2)) continue;
                    Tree(treePoint, treeUp, Noise.Mix(cellSeed + (ulong)treeIndex + 500), grove,
                        treeEnvironment.ObjectScaleVariation, species);
                    environmentalObjectCount++;
                }
                for (int blade = 0; blade < 64; blade++)
                {
                    if (Noise.Hash(x, y, patch.Face, cellSeed + (ulong)blade) > classDensity) continue;
                    int gx = blade & 7, gy = blade >> 3;
                    double u = (gx + .18 + .64 * Noise.Hash(x, y, patch.Face, cellSeed + (ulong)blade + 80)) / 8;
                    double v = (gy + .18 + .64 * Noise.Hash(x, y, patch.Face, cellSeed + (ulong)blade + 160)) / 8;
                    var up = cell.Direction(u, v);
                    if (Patch.AtDirection(up, patch.Level) != patch) continue;
                    if (planet.RockOutcropHeight(up) > .15) continue;
                    var environment = PlanetEnvironment.Sample(planet, up);
                    // Smooth, seeded patches form groves and clearings. Hash-based selection
                    // remains stable across patch order and LOD streaming.
                    double cluster = .34 + .66 * Noise.Value(up * 6.2, planet.Seed + 0x6a09e667);
                    if (Noise.Hash(x, y, patch.Face, cellSeed + (ulong)blade + 901) >
                        environment.VegetationSuitability * cluster)
                        continue;
                    var point = planet.Surface(up);
                    if ((point - environmentalLanding).Length < 4) continue;
                    if (planet.LiquidAt(up) is { } liquid && point.Length < liquid.Radius + .2) continue;
                    if (edits.Length > 0 && TerrainField.SampleAtAltitude(planet, point - up * .12, -.12, edits) > 0)
                        continue;

                    // Anchor to the same triangles as this streamed tile, not the analytic
                    // surface between its vertices. Otherwise coarse LODs leave tufts floating.
                    double scale = Math.ScaleB(1.0, patch.Level - detailLevel);
                    double tileU = ((x + u) * scale - patch.X) * Grid;
                    double tileV = ((y + v) * scale - patch.Y) * Grid;
                    int ix = Math.Clamp((int)Math.Floor(tileU), 0, Grid - 1);
                    int iy = Math.Clamp((int)Math.Floor(tileV), 0, Grid - 1);
                    double fx = Math.Clamp(tileU - ix, 0, 1), fy = Math.Clamp(tileV - iy, 0, 1);
                    int sample = iy * stride + ix;
                    var a = surface[sample].P;
                    var b = surface[sample + 1].P;
                    var c = surface[sample + stride].P;
                    var d = surface[sample + stride + 1].P;
                    var anchored = fx >= fy ? a * (1 - fx) + b * (fx - fy) + d * fy :
                        a * (1 - fy) + d * fx + c * (fy - fx);
                    if ((anchored - point).Length > 1 || edits.Any(edit =>
                        (point - edit.BoundsCenter).Length < edit.BoundsRadius + 1)) continue;
                    point = anchored;

                    ulong tuftSeed = Noise.Mix(cellSeed + (ulong)blade * 67);
                    double sampledTemperature = environment.TemperatureKelvin;
                    double sampledMoisture = environment.Moisture;
                    var baseColor = sampledTemperature < 255 ? new Vector3(.62f,.68f,.64f) :
                        sampledMoisture < .28 ? new Vector3(.54f,.38f,.13f) :
                        sampledMoisture > .68 ? new Vector3(.10f,.39f,.16f) : new Vector3(.25f,.46f,.12f);
                    double height = Math.Min(.38 + .92 * Noise.Hash(x, y, patch.Face, tuftSeed), planet.Radius * .012);
                    var color = baseColor * (float)(.78 + .48 * Noise.Hash(x, y, patch.Face, tuftSeed + 1));
                    if (Noise.Hash(x, y, patch.Face, tuftSeed + 2) < .08)
                        color = Vector3.Lerp(color, new(.64f, .58f, .19f), .45f);
                    Grass(point, up, height, color, tuftSeed);
                    environmentalObjectCount++;
                }
            }
        }

        void Stone(Double3 point, Double3 up, double size, Vector3 color, ulong shapeSeed, int sides)
        {
            var axis = Double3.Cross(up, Math.Abs(up.Y) > .92 ? Double3.XAxis : Double3.YAxis).Unit;
            var side = Double3.Cross(up, axis).Unit;
            var top = point + up * (size * (.45 + .4 * Noise.Hash(0, 0, 0, shapeSeed)));
            var bottom = point - up * size * .18;
            Span<Double3> ring = stackalloc Double3[sides];
            double rotation = Noise.Hash(0, 1, 0, shapeSeed) * Math.Tau;
            for (int i = 0; i < sides; i++)
            {
                double angle = rotation + Math.Tau * i / sides;
                double radius = size * (.64 + .32 * Noise.Hash(i, 2, 0, shapeSeed));
                double elevation = size * (.08 + .28 * Noise.Hash(i, 3, 0, shapeSeed));
                ring[i] = point + axis * (Math.Cos(angle) * radius) +
                    side * (Math.Sin(angle) * radius * (.72 + .24 * Noise.Hash(i, 4, 0, shapeSeed))) +
                    up * elevation;
            }
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                float shade = (float)(.78 + .34 * Noise.Hash(i, 5, 0, shapeSeed));
                PropTriangle(top, ring[i], ring[next], point, color * shade);
                PropTriangle(bottom, ring[next], ring[i], point, color * shade * .82f);
            }
        }

        void Layered(Double3 point, Double3 up, double size, Vector3 color, ulong shapeSeed, int sides)
        {
            var axis = Double3.Cross(up, Math.Abs(up.Y) > .92 ? Double3.XAxis : Double3.YAxis).Unit;
            var across = Double3.Cross(up, axis).Unit;
            double rotation = Noise.Hash(0, 21, 0, shapeSeed) * Math.Tau;
            ReadOnlySpan<double> levels = [0, .20, .24, .44, .48, .64, .69, .78];
            ReadOnlySpan<double> radii = [.56, .68, .52, .63, .45, .54, .34, .30];
            var rings = new Double3[levels.Length, sides];
            for (int layer = 0; layer < levels.Length; layer++)
            for (int i = 0; i < sides; i++)
            {
                double angle = rotation + Math.Tau * i / sides;
                double irregularity = .9 + .18 * Noise.Hash(i, layer, 0, shapeSeed);
                rings[layer, i] = point + up * (size * levels[layer]) +
                    (axis * Math.Cos(angle) + across * Math.Sin(angle)) * (size * radii[layer] * irregularity);
            }
            for (int layer = 0; layer < levels.Length - 1; layer++)
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                var shade = color * (float)(layer % 2 == 0 ? .88 : 1.08);
                PropTriangle(rings[layer, i], rings[layer, next], rings[layer + 1, next], point, shade);
                PropTriangle(rings[layer, i], rings[layer + 1, next], rings[layer + 1, i], point, shade);
            }
        }

        void Column(Double3 point, Double3 up, double size, Vector3 color, ulong shapeSeed, int sides)
        {
            var axis = Double3.Cross(up, Math.Abs(up.Y) > .92 ? Double3.XAxis : Double3.YAxis).Unit;
            var across = Double3.Cross(up, axis).Unit;
            double rotation = Noise.Hash(0, 22, 0, shapeSeed) * Math.Tau;
            double lean = (Noise.Hash(0, 23, 0, shapeSeed) - .5) * .18;
            var bottom = new Double3[sides];
            var top = new Double3[sides];
            for (int i = 0; i < sides; i++)
            {
                double angle = rotation + Math.Tau * i / sides;
                var radial = axis * Math.Cos(angle) + across * Math.Sin(angle);
                double radius = size * (.43 + .10 * Noise.Hash(i, 0, 0, shapeSeed));
                bottom[i] = point + radial * radius;
                top[i] = point + up * size * (.85 + .22 * Noise.Hash(i, 1, 0, shapeSeed)) +
                    radial * radius * .78 + axis * (size * lean);
            }
            var cap = point + up * size;
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                var shade = color * (float)(.82 + .32 * Noise.Hash(i, 2, 0, shapeSeed));
                PropTriangle(bottom[i], bottom[next], top[next], point, shade);
                PropTriangle(bottom[i], top[next], top[i], point, shade);
                PropTriangle(cap, top[i], top[next], point, shade * 1.12f);
            }
        }

        void Crystal(Double3 point, Double3 up, double size, Vector3 color, ulong shapeSeed)
        {
            var axis = Double3.Cross(up, Math.Abs(up.Y) > .92 ? Double3.XAxis : Double3.YAxis).Unit;
            var across = Double3.Cross(up, axis).Unit;
            for (int crystal = 0; crystal < 3; crystal++)
            {
                double angle = Noise.Hash(crystal, 0, 0, shapeSeed) * Math.Tau;
                var radial = axis * Math.Cos(angle) + across * Math.Sin(angle);
                double offset = crystal == 0 ? 0 : size * .23;
                double height = size * (crystal == 0 ? 1.25 : .62 + .22 * Noise.Hash(crystal, 1, 0, shapeSeed));
                double radius = size * (crystal == 0 ? .24 : .17);
                var center = point + radial * offset;
                var ring = new Double3[5];
                for (int i = 0; i < ring.Length; i++)
                {
                    double theta = Math.Tau * i / ring.Length + angle;
                    ring[i] = center + (axis * Math.Cos(theta) + across * Math.Sin(theta)) * radius;
                }
                var tip = center + up * height;
                for (int i = 0; i < ring.Length; i++)
                    PropTriangle(tip, ring[i], ring[(i + 1) % ring.Length], point,
                        color * (float)(.72 + .42 * Noise.Hash(i, crystal, 1, shapeSeed)));
            }
        }

        void Grass(Double3 point, Double3 up, double height, Vector3 color, ulong tuftSeed)
        {
            var axis = Double3.Cross(up, Math.Abs(up.Y) > .92 ? Double3.XAxis : Double3.YAxis).Unit;
            var side = Double3.Cross(up, axis).Unit;
            var basePoint = point + up * .025;
            int blades = 4 + (int)(Noise.Hash(0, 0, 0, tuftSeed) * 4);
            double rotation = Noise.Hash(0, 1, 0, tuftSeed) * Math.Tau;
            for (int i = 0; i < blades; i++)
            {
                double angle = rotation + Math.Tau * i / blades;
                var across = axis * Math.Cos(angle) + side * Math.Sin(angle);
                var facing = Double3.Cross(up, across).Unit;
                double width = height * (.18 + .14 * Noise.Hash(i, 2, 0, tuftSeed));
                var lean = across * (height * (.08 + .2 * Noise.Hash(i, 3, 0, tuftSeed)));
                var left = basePoint - across * width;
                var right = basePoint + across * width;
                var tip = basePoint + up * height + lean;
                var tint = color * (float)(.84 + .3 * Noise.Hash(i, 4, 0, tuftSeed));
                GrassTriangle(left, right, tip, (up * .78 + facing * .42).Unit.Float, tint);
            }

            if (Noise.Hash(0, 5, 0, tuftSeed) < .035)
            {
                var head = basePoint + up * height * .82;
                double flowerRoll = Noise.Hash(0, 6, 0, tuftSeed);
                var petalColor = flowerRoll < .34 ? new Vector3(.94f, .78f, .20f) :
                    flowerRoll < .67 ? new Vector3(.72f, .34f, .84f) : new Vector3(.92f, .89f, .72f);
                for (int petal = 0; petal < 5; petal++)
                {
                    double angle = Math.Tau * petal / 5 + rotation;
                    var outward = axis * Math.Cos(angle) + side * Math.Sin(angle);
                    var center = head + outward * height * .035;
                    var tip = head + outward * height * .17;
                    var normal = (up * .78 + outward * .62).Unit.Float;
                    GrassTriangle(center, tip + up * height * .045, tip - up * height * .045,
                        normal, petalColor);
                }
            }
        }

        void Tree(Double3 point, Double3 up, ulong treeSeed, double grove, double scaleVariation,
            FloraSpecies species)
        {
            double heightScale = 1 + (Noise.Hash(0, 9, 0, treeSeed) - .5) * scaleVariation;
            double familyHeight = species.Morphology switch
            {
                FloraMorphology.Shrub => 1.0 + 1.8 * Noise.Hash(0, 7, 0, treeSeed),
                FloraMorphology.Fungus => 1.2 + 2.2 * Noise.Hash(0, 7, 0, treeSeed),
                FloraMorphology.Succulent => 1.5 + 1.4 * Noise.Hash(0, 7, 0, treeSeed),
                _ => 4 + 5.5 * Noise.Hash(0, 7, 0, treeSeed)
            };
            double height = Math.Min(familyHeight * species.HeightScale * heightScale,
                planet.Radius * .0000018);
            double crown = height * species.CrownScale * (species.Morphology switch
            {
                FloraMorphology.Shrub => .44,
                FloraMorphology.Succulent => .55,
                _ => .28
            });
            var axis = Double3.Cross(up, Math.Abs(up.Y) > .92 ? Double3.XAxis : Double3.YAxis).Unit;
            var side = Double3.Cross(up, axis).Unit;
            var basePoint = point + up * .04;
            double trunkFraction = species.Morphology switch
            {
                FloraMorphology.Shrub => .30,
                FloraMorphology.Fungus => .44,
                FloraMorphology.Succulent => .78,
                _ => .52
            };
            var trunkTop = basePoint + up * height * trunkFraction;
            var trunkA = basePoint - axis * crown * .14;
            var trunkB = basePoint + axis * crown * .14;
            var trunkC = trunkTop + axis * crown * .10;
            var trunkD = trunkTop - axis * crown * .10;
            var bark = new Vector3(.27f,.16f,.085f);
            PropTriangle(trunkA, trunkB, trunkC, point, bark);
            PropTriangle(trunkA, trunkC, trunkD, point, bark * 1.12f);
            var foliage = species.FoliageColor * (float)(grove > .62 ? 1 : .82);
            double rotation = Noise.Hash(1, 3, 0, treeSeed) * Math.Tau;
            int layerCount = species.Morphology switch
            {
                FloraMorphology.BroadCanopy => 1,
                FloraMorphology.Succulent => 4,
                _ => species.BranchLayers
            };
            for (int layer = 0; layer < layerCount; layer++)
            {
                double y = species.Morphology switch
                {
                    FloraMorphology.Shrub => .22 + layer * .15,
                    FloraMorphology.BroadCanopy => .64,
                    FloraMorphology.Fungus => .60,
                    FloraMorphology.Succulent => .24 + layer * .16,
                    _ => .34 + layer * .20
                };
                double radius = crown * (species.Morphology switch
                {
                    FloraMorphology.Shrub => 1.0 - layer * .12,
                    FloraMorphology.BroadCanopy => 1.42,
                    FloraMorphology.Fungus => 1.20,
                    FloraMorphology.Succulent => 1.08 - layer * .10,
                    _ => 1.0 - layer * .17
                });
                var center = basePoint + up * (height * y);
                var tip = center + up * height * (species.Morphology switch
                {
                    FloraMorphology.BroadCanopy => .18,
                    FloraMorphology.Fungus => .16,
                    FloraMorphology.Succulent => .18,
                    _ => .32
                });
                int faces = species.Morphology is FloraMorphology.BroadCanopy or FloraMorphology.Succulent ? 6 : 4;
                for (int face = 0; face < faces; face++)
                {
                    double angle = rotation + face * Math.Tau / faces;
                    var radial = axis * Math.Cos(angle) + side * Math.Sin(angle);
                    var tangent = axis * -Math.Sin(angle) + side * Math.Cos(angle);
                    var left = center + radial * radius - tangent * radius * .58;
                    var right = center + radial * radius + tangent * radius * .58;
                    var shade = (float)(.78 + .19 * Noise.Hash(layer, face, 0, treeSeed));
                    PropTriangle(left, right, tip, point, foliage * shade);
                }
            }
        }

        void GrassTriangle(Double3 a, Double3 b, Double3 c, Vector3 normal, Vector3 color)
        {
            var surfaceColor = new Vector4(color, 2);
            vertices.Add(new((a - origin).Float, normal, surfaceColor));
            vertices.Add(new((b - origin).Float, normal, surfaceColor));
            vertices.Add(new((c - origin).Float, normal, surfaceColor));
        }

        void PropTriangle(Double3 a, Double3 b, Double3 c, Double3 center, Vector3 color)
        {
            var normal = Double3.Cross(b - a, c - a).Unit;
            if (Double3.Dot(normal, (a + b + c) / 3 - center) < 0)
            {
                (b, c) = (c, b);
                normal = -normal;
            }
            var surfaceColor = new Vector4(color, 2);
            vertices.Add(new((a - origin).Float, normal.Float, surfaceColor));
            vertices.Add(new((b - origin).Float, normal.Float, surfaceColor));
            vertices.Add(new((c - origin).Float, normal.Float, surfaceColor));
        }

        int PropCellLevel() => Math.Max(0, (int)Math.Ceiling(Math.Log2(2 * planet.Radius / 16)));

        (int StartX, int EndX, int StartY, int EndY) CellRange(int detailLevel)
        {
            if (patch.Level <= detailLevel)
            {
                int scale = 1 << (detailLevel - patch.Level);
                return (patch.X * scale, (patch.X + 1) * scale - 1,
                    patch.Y * scale, (patch.Y + 1) * scale - 1);
            }

            var cell = Patch.AtDirection(patch.Direction(.5, .5), detailLevel);
            return (cell.X, cell.X, cell.Y, cell.Y);
        }

        void Quad(Sample a, Sample b, Sample c, Sample d, float material)
        {
            Tri(a,b,d,a.P.Unit,material);
            Tri(a,d,c,a.P.Unit,material);
        }

        void WaterTriangle(Sample a, Sample b, Sample c)
        {
            if (AffectedByLiquidEdit(a.P, b.P, c.P))
            {
                Water(a, b, c, a.P.Unit, 1);
                return;
            }
            Span<Sample> input = stackalloc Sample[3] { a, b, c };
            Span<Sample> clipped = stackalloc Sample[4];
            int count = 0;
            var from = input[^1];
            foreach (var to in input)
            {
                bool fromWet = from.Field > 0;
                bool toWet = to.Field > 0;
                if (fromWet != toWet)
                {
                    double t = from.Field / (from.Field - to.Field);
                    clipped[count++] = new(Double3.Lerp(from.P, to.P, t), 0, 0);
                }
                if (toWet) clipped[count++] = to with { Depth = Math.Max(0, to.Depth) };
                from = to;
            }
            if (count < 3) return;
            for (int i = 1; i + 1 < count; i++)
                Water(clipped[0], clipped[i], clipped[i + 1], clipped[0].P.Unit, 1);
        }

        void Water(Sample a, Sample b, Sample c, Double3 facing, float material)
        {
            if (!AffectedByLiquidEdit(a.P, b.P, c.P))
            {
                Tri(a, b, c, facing, material);
                return;
            }
            Clip(a with { Field = WetField(a.P) }, b with { Field = WetField(b.P) }, c with { Field = WetField(c.P) }, 0);

            double WetField(Double3 point) => TerrainField.Sample(planet, point, liquidEdits) - .015;

            void Clip(Sample one, Sample two, Sample three, int level)
            {
                var center = (one.P + two.P + three.P) / 3;
                var ab = Mid(one, two);
                var bc = Mid(two, three);
                var ca = Mid(three, one);
                double interior = WetField(center);
                double minimum = Math.Min(interior, Math.Min(Math.Min(one.Field, Math.Min(two.Field, three.Field)),
                    Math.Min(ab.Field, Math.Min(bc.Field, ca.Field))));
                double maximum = Math.Max(interior, Math.Max(Math.Max(one.Field, Math.Max(two.Field, three.Field)),
                    Math.Max(ab.Field, Math.Max(bc.Field, ca.Field))));
                double edge = Math.Sqrt(Math.Max((one.P - two.P).LengthSquared,
                    Math.Max((two.P - three.P).LengthSquared, (three.P - one.P).LengthSquared)));
                if (minimum > edge || minimum > 0 && edge <= .25)
                {
                    EmitWater(one, two, three);
                    return;
                }
                if (maximum < -edge || maximum <= 0 && edge <= .25) return;
                if (level < 8 && edge > .18)
                {
                    Clip(one, ab, ca, level + 1);
                    Clip(ab, two, bc, level + 1);
                    Clip(ca, bc, three, level + 1);
                    Clip(ab, bc, ca, level + 1);
                    return;
                }

                Span<Sample> corners = [one, two, three];
                Span<Sample> output = stackalloc Sample[4];
                int count = 0;
                var previous = three;
                foreach (var next in corners)
                {
                    if ((previous.Field > 0) != (next.Field > 0)) output[count++] = Boundary(previous, next);
                    if (next.Field > 0) output[count++] = next;
                    previous = next;
                }
                for (int i = 1; i + 1 < count; i++)
                    if (WetField((output[0].P + output[i].P + output[i + 1].P) / 3) > 0)
                        EmitWater(output[0], output[i], output[i + 1]);
            }

            void EmitWater(Sample one, Sample two, Sample three) =>
                Tri(one with { Depth = EditedDepth(one.P) }, two with { Depth = EditedDepth(two.P) },
                    three with { Depth = EditedDepth(three.P) }, facing, material);

            double EditedDepth(Double3 point)
            {
                if (liquidDepths.TryGetValue(point, out double depth)) return depth;
                var up = point.Unit;
                const double step = .5, maximumDepth = 12;
                double previous = 0;
                for (double d = step; d <= maximumDepth; d += step)
                {
                    if (TerrainField.Sample(planet, point - up * d, liquidEdits) <= 0)
                    {
                        double low = previous, high = d;
                        for (int i = 0; i < 5; i++)
                        {
                            double mid = (low + high) * .5;
                            if (TerrainField.Sample(planet, point - up * mid, liquidEdits) > 0) low = mid;
                            else high = mid;
                        }
                        liquidDepths[point] = high;
                        return high;
                    }
                    previous = d;
                }
                liquidDepths[point] = maximumDepth;
                return maximumDepth;
            }

            Sample Mid(Sample one, Sample two)
            {
                var point = (one.P + two.P) * .5;
                return new(point, WetField(point), (one.Depth + two.Depth) * .5);
            }

            Sample Boundary(Sample one, Sample two)
            {
                if (one.Field <= 0) (one, two) = (two, one);
                for (int i = 0; i < 8; i++)
                {
                    var middle = Mid(one, two);
                    if (middle.Field > 0) one = middle;
                    else two = middle;
                }
                return one;
            }
        }

        bool AffectedByLiquidEdit(Double3 one, Double3 two, Double3 three)
        {
            var center = (one + two + three) / 3;
            double radius = Math.Sqrt(Math.Max((one - center).LengthSquared,
                Math.Max((two - center).LengthSquared, (three - center).LengthSquared)));
            foreach (var edit in liquidEdits)
            {
                double limit = radius + edit.BoundsRadius;
                if ((center - edit.BoundsCenter).LengthSquared <= limit * limit) return true;
            }
            return false;
        }

        void StitchQuad(int x,int y,int i,bool bottom,bool right,bool top,bool left, Sample[] samples,
            Func<double,double,Sample> at, float material, bool clipWet = false)
        {
            Span<Sample> boundary = stackalloc Sample[8];
            int count = 0;
            boundary[count++] = samples[i];
            if (bottom) boundary[count++] = at((x+.5)/Grid,(double)y/Grid);
            boundary[count++] = samples[i+1];
            if (right) boundary[count++] = at((double)(x+1)/Grid,(y+.5)/Grid);
            boundary[count++] = samples[i+stride+1];
            if (top) boundary[count++] = at((x+.5)/Grid,(double)(y+1)/Grid);
            boundary[count++] = samples[i+stride];
            if (left) boundary[count++] = at((double)x/Grid,(y+.5)/Grid);
            var center = at((x+.5)/Grid,(y+.5)/Grid);
            for (int point = 0; point < count; point++)
            {
                var next = boundary[(point + 1) % count];
                if (clipWet) WaterTriangle(center, boundary[point], next);
                else Tri(center,boundary[point],next,center.P.Unit,material);
            }
        }

        Sample SurfaceAt(double u,double v)
        {
            var direction = patch.Direction(u,v);
            return new(direction*(planet.Radius+planet.Height(direction)),0,0);
        }

        void Tetra(Sample a, Sample b, Sample c, Sample d)
        {
            Span<Sample> inside = stackalloc Sample[4];
            Span<Sample> outside = stackalloc Sample[4];
            int n = 0, m = 0;
            Classify(a, inside, outside, ref n, ref m);
            Classify(b, inside, outside, ref n, ref m);
            Classify(c, inside, outside, ref n, ref m);
            Classify(d, inside, outside, ref n, ref m);
            if (n is 0 or 4) return;
            var normal = outside[0].P - inside[0].P;
            if (n == 1)
                Tri(Cut(inside[0],outside[0]), Cut(inside[0],outside[1]), Cut(inside[0],outside[2]), normal, 0, cut: true);
            else if (n == 3)
                Tri(Cut(inside[0],outside[0]), Cut(inside[1],outside[0]), Cut(inside[2],outside[0]), normal, 0, cut: true);
            else
            {
                var p = Cut(inside[0],outside[0]);
                var q = Cut(inside[0],outside[1]);
                var r = Cut(inside[1],outside[0]);
                var s = Cut(inside[1],outside[1]);
                Tri(p,q,s,normal,0,cut: true);
                Tri(p,s,r,normal,0,cut: true);
            }
        }

        void Tri(Sample a, Sample b, Sample c, Double3 facing, float material, bool cut = false)
        {
            var cross = Double3.Cross(b.P-a.P,c.P-a.P);
            if (cross.LengthSquared < 1e-16) return;
            var normal = cross.Unit;
            if (Double3.Dot(normal,facing) < 0) { (b,c) = (c,b); normal = -normal; }
            var center = (a.P + b.P + c.P) / 3;
            double depth = (a.Depth+b.Depth+c.Depth)/3;
            var color = material switch
            {
                1 or 8 => planet.Profile.Liquid,
                3 or 6 => new Vector3(.05f, .39f, .59f),
                4 or 7 => new Vector3(.19f, .27f, .34f),
                5 => new Vector3(.20f, .56f, .66f),
                _ => planet.GroundColor(center.Unit, center.Length - planet.Radius + depth, depth)
            };
            if (planet.MonochromeTerrainEnabled) color = new(.52f);
            var packed = new Vector4(color, material);
            bool liquid = material == 1 || material >= 3;
            var shadingNormal = normal;
            if (material == 0 && !cut)
            {
                ulong normalSeed = planet.Seed ^ 0x31c6a9d24b785ef0UL;
                double sampleSpacing = 2 * planet.Radius * patch.Width / Grid;
                double detailWeight = 1 - SmoothStep(8, 48, sampleSpacing);
                var facetField = new Double3(
                    Noise.Value(center / 11, normalSeed),
                    Noise.Value(center / 11, normalSeed + 1),
                    Noise.Value(center / 11, normalSeed + 2));
                var tangent = facetField - normal * Double3.Dot(facetField, normal);
                shadingNormal = (normal + tangent * (.18 * detailWeight)).Unit;
            }
            var n = shadingNormal.Float;
            ulong shadeSeed = planet.Seed ^ 0x5a17c43e9bd26871UL;
            double spacing = 2 * planet.Radius * patch.Width / Grid;
            double fineWeight = 1 - SmoothStep(2, 14, spacing);
            double midWeight = 1 - SmoothStep(14, 88, spacing);
            double broadWeight = 1 - SmoothStep(450, 2_800, spacing);
            double shadeNoise =
                .50 * fineWeight * Noise.Value(center / 3.5, shadeSeed) +
                .32 * midWeight * Noise.Value(center / 22, shadeSeed + 1) +
                .18 * broadWeight * Noise.Value(center / 900, shadeSeed + 2);
            float facetTint = liquid ? 1f : (float)(1 + .085 * shadeNoise);
            AddVertex(a);
            AddVertex(b);
            AddVertex(c);

            void AddVertex(Sample sample)
            {
                var shadingNormal = n;
                if (cut && cutNormals is not null && Math.Abs(sample.Depth) > SkinSampleOffset &&
                    NearEdit(sample.P))
                {
                    if (!cutNormals.TryGetValue(sample.P, out shadingNormal))
                    {
                        var gradient = TerrainField.Gradient(planet, sample.P, edits);
                        shadingNormal = gradient.LengthSquared > 1e-14 ? gradient.Unit.Float : n;
                        cutNormals.Add(sample.P, shadingNormal);
                    }
                }
                var vertexColor = color;
                if (material == 0 && !planet.MonochromeTerrainEnabled && sample.Depth == 0)
                {
                    if (!groundColors.TryGetValue(sample.P, out vertexColor))
                    {
                        vertexColor = planet.GroundColor(sample.P.Unit,
                            sample.P.Length - planet.Radius + sample.Depth, sample.Depth);
                        groundColors.Add(sample.P, vertexColor);
                    }
                }
                vertices.Add(new((sample.P - origin).Float, shadingNormal, new(vertexColor, material),
                    liquid ? (float)sample.Depth : 0, facetTint, liquid ? ShoreDistance(sample) : 100));
            }
        }

        float ShoreDistance(Sample sample)
        {
            if (shoreDistances.TryGetValue(sample.P, out float cached)) return cached;
            double field = TerrainField.Sample(planet, sample.P, liquidEdits);
            if (field <= .02) return shoreDistances[sample.P] = 0;
            // The field gradient converts clearance at the water surface into an
            // approximate distance along the surface to the terrain boundary.
            var gradient = TerrainField.Gradient(planet, sample.P, liquidEdits);
            var up = sample.P.Unit;
            double tangent = (gradient - up * Double3.Dot(gradient, up)).Length;
            float distance = (float)Math.Min(100, field / Math.Max(tangent, .001));
            return shoreDistances[sample.P] = distance;
        }

        bool NearEdit(Double3 point)
        {
            foreach (var edit in edits)
                if ((point - edit.BoundsCenter).LengthSquared <= edit.BoundsRadius * edit.BoundsRadius)
                    return true;
            return false;
        }
    }

    private static bool Before(Double3 a, Double3 b) => a.X < b.X ||
        a.X == b.X && (a.Y < b.Y || a.Y == b.Y && a.Z < b.Z);

    private static IEnumerable<double> VolumeLayers(Planet planet, Patch patch, double[] heights, TerrainEdit[] edits)
    {
        if (edits.Length == 0) return BaseLayers;
        double lowestGround = planet.Radius + heights.Min();
        double highestGround = planet.Radius + heights.Max();
        var lower = new List<(long Start, long End)>();
        var upper = new List<(long Start, long End)>();
        Span<Double3> planes = stackalloc Double3[4];
        patch.Planes(planes);
        foreach (var edit in edits)
        {
            double from = 0, to = 1;
            var axis = (edit.End ?? edit.Center) - edit.Center;
            foreach (var plane in planes)
            {
                double a = Double3.Dot(plane, edit.Center) + edit.InfluenceRadius;
                double b = a + Double3.Dot(plane, axis);
                if (a < 0 && b < 0) { from = 1; to = 0; break; }
                if (a < 0) from = Math.Max(from, a / (a - b));
                if (b < 0) to = Math.Min(to, a / (a - b));
            }
            if (to < from) continue;
            var start = edit.Center + axis * from;
            var end = edit.Center + axis * to;
            double closest = axis.LengthSquared > 0
                ? Math.Clamp(-Double3.Dot(edit.Center, axis) / axis.LengthSquared, from, to) : 0;
            double minRadius = Math.Max(0, (edit.Center + axis * closest).Length - edit.InfluenceRadius);
            double maxRadius = Math.Max(start.Length, end.Length) + edit.InfluenceRadius;
            // Extend the shell only over the operation's radial interval. A distant deep brush
            // need not fill the intervening unmodified rock with empty mesh cells.
            long low = (long)Math.Floor(minRadius - highestGround);
            long high = (long)Math.Ceiling(maxRadius - lowestGround);
            if (low < BaseLayers[0]) lower.Add((low, Math.Min(high, (long)BaseLayers[0] - 1)));
            if (high > BaseLayers[^1]) upper.Add((Math.Max(low, (long)BaseLayers[^1] + 1), high));
        }
        return Layers(lower, MaximumEditVolumeLayers).Concat(BaseLayers)
            .Concat(Layers(upper, MaximumEditVolumeLayers));

        static IEnumerable<double> Layers(List<(long Start, long End)> spans, int maximumLayers)
        {
            long last = long.MinValue;
            int emitted = 0;
            foreach (var (start, end) in spans.OrderBy(span => span.Start))
            {
                for (long level = Math.Max(start, last + 1); level <= end && emitted < maximumLayers; level++)
                {
                    yield return level;
                    emitted++;
                }
                if (emitted >= maximumLayers) yield break;
                last = Math.Max(last, end);
            }
        }
    }

    private static Sample Cut(Sample a, Sample b)
    {
        // Adjacent tetrahedra can visit the edge in opposite directions.
        if (Before(b.P,a.P)) (a,b) = (b,a);
        if (a.Field == 0) return a;
        if (b.Field == 0) return b;
        double t = a.Field / (a.Field-b.Field);
        return new(Double3.Lerp(a.P,b.P,t), 0, a.Depth + (b.Depth-a.Depth)*t);
    }

    private static void Classify(Sample sample, Span<Sample> inside, Span<Sample> outside, ref int n, ref int m)
    {
        if (sample.Field <= 0) inside[n++] = sample;
        else outside[m++] = sample;
    }

    private static double SmoothStep(double edge0, double edge1, double value)
    {
        double t = Math.Clamp((value - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - 2 * t);
    }
}

