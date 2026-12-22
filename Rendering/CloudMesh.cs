using System.Numerics;

namespace Universe.Rendering;

internal enum CloudLod { Distant, Middle, Near }

internal static class CloudMesh
{
    public const int LodCount = 3;
    internal readonly record struct Vertex(Vector3 Point, Vector3 Normal, Vector3 AlternatePoint, Vector3 AlternateNormal);
    private readonly record struct Lobe(Vector3 Center, float Radius);

    // Each sphere contains the origin. The smooth envelope of their ray exits forms a single closed bank.
    private static readonly Lobe[] Tower =
    [
        new(new(0,-.20f,0),.68f), new(new(-.57f,-.11f,.10f),.60f), new(new(.51f,-.10f,-.14f),.58f),
        new(new(-.17f,.54f,-.12f),.60f), new(new(.34f,.29f,.23f),.53f), new(new(-.11f,.04f,.51f),.55f)
    ];
    private static readonly Lobe[] Bank =
    [
        new(new(0,-.20f,0),.68f), new(new(-.62f,.06f,-.05f),.64f), new(new(.57f,-.13f,.19f),.64f),
        new(new(.30f,.42f,-.21f),.58f), new(new(-.13f,.12f,-.52f),.56f), new(new(-.39f,.22f,.35f),.59f)
    ];

    public static Vertex[] Build(CloudLod lod)
    {
        float goldenRatio = (1+MathF.Sqrt(5))*.5f;
        Vector3[] points =
        [
            new(-1,goldenRatio,0), new(1,goldenRatio,0), new(-1,-goldenRatio,0), new(1,-goldenRatio,0),
            new(0,-1,goldenRatio), new(0,1,goldenRatio), new(0,-1,-goldenRatio), new(0,1,-goldenRatio),
            new(goldenRatio,0,-1), new(goldenRatio,0,1), new(-goldenRatio,0,-1), new(-goldenRatio,0,1)
        ];
        int[] indices =
        [
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11,
            1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9,
            4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
        ];
        int subdivisions = (int)lod;
        var vertices = new List<Vertex>(60 << (2*subdivisions));
        for (int i = 0; i < indices.Length; i += 3)
            Face(Vector3.Normalize(points[indices[i]]),Vector3.Normalize(points[indices[i+1]]),
                Vector3.Normalize(points[indices[i+2]]),subdivisions);
        return [..vertices];

        void Face(Vector3 a, Vector3 b, Vector3 c, int remaining)
        {
            if (remaining > 0)
            {
                var ab = Vector3.Normalize(a+b);
                var bc = Vector3.Normalize(b+c);
                var ca = Vector3.Normalize(c+a);
                Face(a,ab,ca,remaining-1);
                Face(b,bc,ab,remaining-1);
                Face(c,ca,bc,remaining-1);
                Face(ab,bc,ca,remaining-1);
                return;
            }

            var a0 = Envelope(a,Tower);
            var b0 = Envelope(b,Tower);
            var c0 = Envelope(c,Tower);
            var a1 = Envelope(a,Bank);
            var b1 = Envelope(b,Bank);
            var c1 = Envelope(c,Bank);
            vertices.Add(new(a0, Normal(a, Tower), a1, Normal(a, Bank)));
            vertices.Add(new(b0, Normal(b, Tower), b1, Normal(b, Bank)));
            vertices.Add(new(c0, Normal(c, Tower), c1, Normal(c, Bank)));
        }
    }

    private static Vector3 Normal(Vector3 ray, Lobe[] lobes)
    {
        var tangent = Vector3.Normalize(Vector3.Cross(ray, Math.Abs(ray.Y) < .9f ? Vector3.UnitY : Vector3.UnitX));
        var across = Vector3.Cross(ray, tangent);
        const float step = .002f;
        var side = Envelope(Vector3.Normalize(ray + tangent * step), lobes)
            - Envelope(Vector3.Normalize(ray - tangent * step), lobes);
        var vertical = Envelope(Vector3.Normalize(ray + across * step), lobes)
            - Envelope(Vector3.Normalize(ray - across * step), lobes);
        return Vector3.Normalize(Vector3.Cross(side, vertical));
    }

    private static Vector3 Envelope(Vector3 ray, ReadOnlySpan<Lobe> lobes)
    {
        const float blendWidth = .22f;
        float extent = 0;
        foreach (var lobe in lobes)
        {
            float projection = Vector3.Dot(ray,lobe.Center);
            float exit = projection + MathF.Sqrt(lobe.Radius*lobe.Radius - lobe.Center.LengthSquared() + projection*projection);
            float blend = Math.Max(blendWidth-Math.Abs(extent-exit),0);
            extent = Math.Max(extent,exit) + blend*blend/(4*blendWidth);
        }
        return ray*extent;
    }
}
