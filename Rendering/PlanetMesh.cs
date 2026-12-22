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
    PatchEdgeStitches EdgeStitches = default);
internal readonly record struct Vertex(Vector3 Position, Vector3 Normal, Vector4 Surface, float LiquidDepth = 0);
internal sealed record PlanetMesh(Double3 Origin, Vertex[] Vertices)
{
    internal const int Grid = 16;
    private const double SkinSampleOffset = .125;
    private static readonly double[] Layers =
        [-36,-34,-32,-30,-28,-26,-24,-22,-20,-18,-16,-14,-12,-11,-10,-9,-8,-7,-6,-5,-4,-3,-2,-1,
         -SkinSampleOffset,SkinSampleOffset,1,2,4];
    private static readonly int[,] Faces = { {0,1,3,2}, {4,5,7,6}, {0,1,5,4}, {2,3,7,6}, {0,2,6,4}, {1,3,7,5} };
    private readonly record struct Sample(Double3 P, double Field, double Depth);
    
    public static PlanetMesh Build(Planet planet, TileKey key, Excavation[] edits)
    {
        var patch = key.Patch;
        var origin = patch.Origin(planet);
        var vertices = new List<Vertex>();
        var liquidDepths = new Dictionary<Double3, float>();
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

        if (key.Volume)
        {
            var field = new Sample[columns * Layers.Length];
            for (int layer = 0; layer < Layers.Length; layer++)
            for (int i = 0; i < columns; i++)
            {
                double h = Layers[layer];
                var p = ups[i] * (planet.Radius + heights[i] + h);
                double density = planet.DensityAtAltitude(p, h);
                foreach (var edit in edits) density = edit.Apply(p, density);
                field[layer * columns + i] = new(p, density, -h);
            }

            Span<Sample> cube = stackalloc Sample[8];
            for (int layer = 0; layer < Layers.Length-1; layer++)
            for (int y = 0; y < Grid; y++)
            for (int x = 0; x < Grid; x++)
            {
                int i = layer * columns + y * stride + x;
                int j = i + columns;
                cube[0] = field[i]; cube[1] = field[i+1]; cube[2] = field[i+stride]; cube[3] = field[i+stride+1];
                cube[4] = field[j]; cube[5] = field[j+1]; cube[6] = field[j+stride]; cube[7] = field[j+stride+1];

                int solid = 0;
                double average = 0, depth = 0;
                foreach (var sample in cube)
                {
                    if (sample.Field <= 0) solid++;
                    average += sample.Field;
                    depth += sample.Depth;
                }
                if (solid is 0 or 8) continue;
                // Bracket the original surface so cells above and below it cannot both emit its zero plane.
                if (Layers[layer] == -SkinSampleOffset && cube[0].Field == -SkinSampleOffset && cube[1].Field == -SkinSampleOffset &&
                    cube[2].Field == -SkinSampleOffset && cube[3].Field == -SkinSampleOffset &&
                    cube[4].Field == SkinSampleOffset && cube[5].Field == SkinSampleOffset &&
                    cube[6].Field == SkinSampleOffset && cube[7].Field == SkinSampleOffset)
                {
                    int column = y * stride + x;
                    Quad(surface[column],surface[column+1],surface[column+stride],surface[column+stride+1],0);
                    continue;
                }

                var center = new Sample((cube[0].P + cube[1].P + cube[2].P + cube[3].P +
                    cube[4].P + cube[5].P + cube[6].P + cube[7].P) / 8, average / 8, depth / 8);
                for (int face = 0; face < 6; face++)
                {
                    var a = cube[Faces[face,0]];
                    var b = cube[Faces[face,1]];
                    var c = cube[Faces[face,2]];
                    var d = cube[Faces[face,3]];
                    // Split each shared face from its lexicographically first corner.
                    if (Before(b.P,a.P) && Before(b.P,c.P) && Before(b.P,d.P) ||
                        Before(d.P,a.P) && Before(d.P,b.P) && Before(d.P,c.P))
                        (a,b,c,d) = (b,c,d,a);
                    Tetra(center,a,b,c);
                    Tetra(center,a,c,d);
                }
            }
        }
        else
        {
            for (int y = 0; y < Grid; y++)
            for (int x = 0; x < Grid; x++)
            {
                int i = y * stride + x;
                bool stitchBottom = y == 0 && key.EdgeStitches.BottomAt(x);
                bool stitchTop = y == Grid-1 && key.EdgeStitches.TopAt(x);
                bool stitchLeft = x == 0 && key.EdgeStitches.LeftAt(y);
                bool stitchRight = x == Grid-1 && key.EdgeStitches.RightAt(y);
                if (stitchBottom || stitchTop || stitchLeft || stitchRight)
                    StitchQuad(x, y, i, stitchBottom, stitchRight, stitchTop, stitchLeft, surface, SurfaceAt, 0);
                else
                    Quad(surface[i], surface[i+1], surface[i+stride], surface[i+stride+1], 0);
            }

            if (planet.Profile.Solid)
                Skirts(surface, Math.Clamp(patch.Width * planet.Radius * .065, .08, planet.Relief * .35 + .1),
                    0,key.EdgeStitches);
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
                double baseGround = planet.Radius + ground;
                double wetGround = edits.Length == 0 ? baseGround :
                    TerrainState.ExcavatedSurface(up, baseGround, edits);
                double depth = sea - wetGround;
                bool connected = baseGround <= sea;
                if (!connected)
                {
                    var point = up * sea;
                    foreach (var edit in edits)
                    {
                        if (edit.Flood is not { Landform: LiquidLandform.Sea } ||
                            (point - edit.Center).LengthSquared >= edit.Radius * edit.Radius) continue;
                        connected = true;
                        break;
                    }
                }
                double signedDepth = connected ? depth : -Math.Max(Math.Abs(depth), 1e-4);
                return new(up * sea, signedDepth, Math.Max(0, signedDepth));
            }
        }

        if (planet.Hydrology is not null || edits.Length > 0)
            InlandLiquidMesh.Build(planet, key, Grid, ups, heights, edits, (a, b, c, material) =>
                Tri(new(a, 0, LiquidDepth(a)), new(b, 0, LiquidDepth(b)), new(c, 0, LiquidDepth(c)),
                    a.Unit, material));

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
                double ground = planet.DensityAtAltitude(point-ups[i]*.12,-.12);
                foreach (var edit in edits) ground = edit.Apply(point-ups[i]*.12,ground);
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
            if (edits.Length > 0) ground = TerrainState.ExcavatedSurface(up, ground, edits);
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

        void Skirts(Sample[] samples, double drop, float material, PatchEdgeStitches stitched = default)
        {
            for (int edge = 0; edge < Grid; edge++)
            {
                if (!stitched.BottomAt(edge)) Skirt(edge, edge+1);
                if (!stitched.TopAt(edge))
                    Skirt(Grid*stride+edge, Grid*stride+edge+1);
                if (!stitched.LeftAt(edge)) Skirt(edge*stride, (edge+1)*stride);
                if (!stitched.RightAt(edge))
                    Skirt(edge*stride+Grid, (edge+1)*stride+Grid);
            }

            void Skirt(int a, int b)
            {
                var one = samples[a];
                var two = samples[b];
                Quad(one, two, one with { P = one.P - one.P.Unit*drop },
                    two with { P = two.P - two.P.Unit*drop }, material);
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
                Tri(clipped[0], clipped[i], clipped[i + 1], clipped[0].P.Unit, 1);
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
                Tri(Cut(inside[0],outside[0]), Cut(inside[0],outside[1]), Cut(inside[0],outside[2]), normal, 0);
            else if (n == 3)
                Tri(Cut(inside[0],outside[0]), Cut(inside[1],outside[0]), Cut(inside[2],outside[0]), normal, 0);
            else
            {
                var p = Cut(inside[0],outside[0]);
                var q = Cut(inside[0],outside[1]);
                var r = Cut(inside[1],outside[0]);
                var s = Cut(inside[1],outside[1]);
                Tri(p,q,s,normal,0);
                Tri(p,s,r,normal,0);
            }
        }

        void Tri(Sample a, Sample b, Sample c, Double3 facing, float material)
        {
            var cross = Double3.Cross(b.P-a.P,c.P-a.P);
            if (cross.LengthSquared < 1e-16) return;
            var normal = cross.Unit;
            if (Double3.Dot(normal,facing) < 0) { (b,c) = (c,b); normal = -normal; }
            var center = (a.P + b.P + c.P) / 3;
            double depth = (a.Depth+b.Depth+c.Depth)/3;
            var color = material switch
            {
                1 => planet.Profile.Liquid,
                3 => new Vector3(.05f, .39f, .59f),
                4 => new Vector3(.19f, .27f, .34f),
                5 => new Vector3(.20f, .56f, .66f),
                _ => planet.GroundColor(center.Unit, center.Length - planet.Radius + depth, depth)
            };
            var packed = new Vector4(color, material);
            var n = normal.Float;
            bool liquid = material is 1 or 3 or 4 or 5;
            vertices.Add(new((a.P-origin).Float, n, packed, liquid ? (float)a.Depth : 0));
            vertices.Add(new((b.P-origin).Float, n, packed, liquid ? (float)b.Depth : 0));
            vertices.Add(new((c.P-origin).Float, n, packed, liquid ? (float)c.Depth : 0));
        }
    }

    private static bool Before(Double3 a, Double3 b) => a.X < b.X ||
        a.X == b.X && (a.Y < b.Y || a.Y == b.Y && a.Z < b.Z);

    private static Sample Cut(Sample a, Sample b)
    {
        // Adjacent tetrahedra can visit the edge in opposite directions.
        if (Before(b.P,a.P)) (a,b) = (b,a);
        double t = a.Field / (a.Field-b.Field);
        if (a.Field == -a.Depth && b.Field == -b.Depth)
        {
            // An untouched cut on a side diagonal lies on the edge of the intact ground quad.
            return new(Double3.Lerp(a.P+a.P.Unit*a.Depth,b.P+b.P.Unit*b.Depth,t),0,0);
        }
        return new(Double3.Lerp(a.P,b.P,t), 0, a.Depth + (b.Depth-a.Depth)*t);
    }

    private static void Classify(Sample sample, Span<Sample> inside, Span<Sample> outside, ref int n, ref int m)
    {
        if (sample.Field <= 0) inside[n++] = sample;
        else outside[m++] = sample;
    }
}

