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
    ulong LiquidStamp = 0);
internal readonly record struct Vertex(Vector3 Position, Vector3 Normal, Vector4 Surface, float LiquidDepth = 0);
internal sealed record PlanetMesh(Double3 Origin, Vertex[] Vertices)
{
    internal const int Grid = 16;
    private const double SkinSampleOffset = .125;
    private static readonly double[] BaseLayers =
        [-36,-34,-32,-30,-28,-26,-24,-22,-20,-18,-16,-14,-12,-11,-10,-9,-8,-7,-6,-5,-4,-3,-2,-1,
         -SkinSampleOffset,0,SkinSampleOffset,1,2,4];
    private readonly record struct Sample(Double3 P, double Field, double Depth);
    
    public static PlanetMesh Build(Planet planet, TileKey key, TerrainEdit[] edits, LiquidPatch liquid = default)
    {
        var patch = key.Patch;
        var origin = patch.Origin(planet);
        var vertices = new List<Vertex>();
        var liquidDepths = new Dictionary<Double3, float>();
        var cutNormals = edits.Length == 0 ? null : new Dictionary<Double3, Vector3>();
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

        if (planet.LiquidRadius is double sea && heights.Min() + planet.Radius - (key.Volume ? 36 : 0) <= sea)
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

        if (planet.Hydrology is not null)
            InlandLiquidMesh.Build(planet, key, Grid, ups, heights, (a, b, c, material) =>
                Water(new(a, 0, LiquidDepth(a)), new(b, 0, LiquidDepth(b)), new(c, 0, LiquidDepth(c)),
                    a.Unit, material, procedural: true));
        if (!liquid.IsEmpty)
            LocalLiquidMesh.Build(planet, patch, liquid, (a, b, c, normal, material, depth) =>
                Water(new(a, 0, depth), new(b, 0, depth), new(c, 0, depth), normal, material, procedural: false));

        if (key.Volume)
        {
            for (int y = 2; y < Grid; y += 4)
            for (int x = 2; x < Grid; x += 4)
            {
                int i = y*stride+x;
                var point = surface[i].P;
                // Keep props tied to the seed and tile. Remove the cluster when its footing is excavated.
                uint hash = unchecked((uint)(planet.Seed + (ulong)(patch.X*521 + x)*0x9e3779b9UL +
                    (ulong)(patch.Y*431 + y)*0x85ebca77UL + (ulong)patch.Face*0xc2b2ae3dUL));
                hash ^= hash >> 16;
                hash *= 0x7feb352d;
                hash ^= hash >> 15;
                if (hash % 13 > 2 || point.Length < (planet.LiquidAt(ups[i])?.Radius ?? 0) + .4 ||
                    (point-planet.Landing).Length < 3) continue;
                double ground = TerrainField.SampleAtAltitude(planet, point-ups[i]*.12, -.12, edits);
                if (ground > 0) continue;
                var tint = hash % 2 == 0 ? new Vector3(.32f,.83f,.78f) : new Vector3(.80f,.36f,.64f);
                double size = .32 + (hash%106) / 92.0;
                var axis = Double3.Cross(ups[i], Math.Abs(ups[i].Y) > .92 ? Double3.XAxis : Double3.YAxis).Unit;
                var side = Double3.Cross(ups[i],axis);
                Crystal(point, ups[i], axis, side, size, tint);
                Crystal(point+axis*size*.43, (ups[i]+axis*.33).Unit, axis, side, size*.58, tint*.82f);
                Crystal(point-side*size*.40, (ups[i]-side*.37).Unit, axis, side, size*.64, tint*.89f);
            }
        }
        return new(origin, vertices.ToArray());

        float LiquidDepth(Double3 position)
        {
            if (liquidDepths.TryGetValue(position, out float cached)) return cached;
            var up = position.Unit;
            double ground = planet.Radius + planet.Height(up);
            float depth = (float)Math.Clamp(position.Length - ground, 0, 10000);
            liquidDepths.Add(position, depth);
            return depth;
        }

        void Crystal(Double3 point, Double3 up, Double3 axis, Double3 side, double size, Vector3 color)
        {
            var tip = point + up*size;
            for (int edge = 0; edge < 5; edge++)
            {
                double a = Math.Tau*edge/5, b = Math.Tau*(edge+1)/5;
                var v = (axis*Math.Cos(a) + side*Math.Sin(a))*size*.27;
                var w = (axis*Math.Cos(b) + side*Math.Sin(b))*size*.27;
                var bottomA = point + v*.62 - up*.18;
                var bottomB = point + w*.62 - up*.18;
                var topA = point + v + up*size*.63;
                var topB = point + w + up*size*.63;
                var shade = color * (edge%2 == 0 ? 1f : .82f);
                Prop(bottomA,bottomB,topB,shade);
                Prop(bottomA,topB,topA,shade);
                Prop(topA,topB,tip,shade*1.08f);
            }

            void Prop(Double3 a, Double3 b, Double3 c, Vector3 tint)
            {
                var normal = Double3.Cross(b-a,c-a).Unit.Float;
                var material = new Vector4(tint,2);
                vertices.Add(new((a-origin).Float,normal,material));
                vertices.Add(new((b-origin).Float,normal,material));
                vertices.Add(new((c-origin).Float,normal,material));
            }
        }

        void Quad(Sample a, Sample b, Sample c, Sample d, float material)
        {
            Tri(a,b,d,a.P.Unit,material);
            Tri(a,d,c,a.P.Unit,material);
        }

        void WaterTriangle(Sample a, Sample b, Sample c)
        {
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
                Water(clipped[0], clipped[i], clipped[i + 1], clipped[0].P.Unit, 1, procedural: true);
        }

        void Water(Sample a, Sample b, Sample c, Double3 facing, float material, bool procedural)
        {
            if (procedural && !Affected(a.P, b.P, c.P))
            {
                Tri(a, b, c, facing, material);
                return;
            }
            Clip(a with { Field = WetField(a.P) }, b with { Field = WetField(b.P) }, c with { Field = WetField(c.P) }, 0);

            bool Affected(Double3 one, Double3 two, Double3 three)
            {
                if (liquid.IsEmpty && edits.Length == 0) return false;
                var center = (one + two + three) / 3;
                double radius = Math.Sqrt(Math.Max((one - center).LengthSquared,
                    Math.Max((two - center).LengthSquared, (three - center).LengthSquared)));
                foreach (var edit in edits)
                {
                    double limit = radius + edit.BoundsRadius;
                    if ((center - edit.BoundsCenter).LengthSquared <= limit * limit) return true;
                }
                if (liquid.IsEmpty) return false;
                double reach = radius + .867;
                foreach (var cell in liquid.Cells)
                    if ((center - cell.Id.Center).LengthSquared <= reach * reach) return true;
                return false;
            }

            double WetField(Double3 point)
            {
                double openField = TerrainField.Sample(planet, point, edits) - .015;
                if (procedural && !liquid.IsEmpty && liquid.Snapshot.TrySample(LiquidCellId.At(point), out _))
                    return Math.Min(openField, -.015);
                return openField;
            }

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
                    Tri(one, two, three, facing, material);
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
                        Tri(output[0], output[i], output[i + 1], facing, material);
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
            var packed = new Vector4(color, material);
            var n = normal.Float;
            bool liquid = material == 1 || material >= 3;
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
                vertices.Add(new((sample.P - origin).Float, shadingNormal, packed, liquid ? (float)sample.Depth : 0));
            }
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
        return Layers(lower).Concat(BaseLayers).Concat(Layers(upper));

        static IEnumerable<double> Layers(List<(long Start, long End)> spans)
        {
            long last = long.MinValue;
            foreach (var (start, end) in spans.OrderBy(span => span.Start))
            {
                for (long level = Math.Max(start, last + 1); level <= end; level++) yield return level;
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
}

