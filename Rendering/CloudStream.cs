using System.Numerics;
using System.Runtime.InteropServices;
using Universe.Generation;

namespace Universe.Rendering;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct CloudInstance(Vector4 CenterWidth, Vector4 UpHeight, Vector4 EastDepth,
    Vector4 ColorPhase, Vector4 Visibility);

internal sealed class CloudStream
{
    public const int InstanceLimit = 2048;
    public const int NearInstanceLimit = 96;
    private const int MinimumLevel = 4;
    private readonly List<Puff>[] _batches = [new(512),new(256),new(NearInstanceLimit)];
    private readonly Dictionary<(Patch Parent, CloudLod Lod),int> _neighbors = [];
    private int _count;
    private Double3 _eye, _look, _up;
    private float _horizontalOffset, _aspect;
    private bool _valid;
    internal int MergedBankCount { get; private set; }

    private readonly record struct Puff(Double3 Center, Vector4 UpHeight, Vector4 EastDepth, Vector4 Color, Vector4 Visibility);

    public static Vector4 LayerGeometry(CloudLayer layer, float scaleHeight)
    {
        if (layer.OpticalDepth == 0) return default;
        float bottom = 1 - MathF.Log(layer.BasePressureFraction)*scaleHeight;
        float top = 1 - MathF.Log(layer.TopPressureFraction)*scaleHeight;
        return new(bottom,top,layer.Coverage,layer.OpticalDepth/(top-bottom));
    }

    // Miniature worlds compress atmospheric heights much more than their exaggerated relief.
    // Lift the entire cloud layer above that relief without changing its thickness or opacity.
    public static Vector4 ClearMiniatureTerrain(Planet planet, Vector4 geometry)
    {
        if (!planet.Profile.Solid || geometry.W <= 0 || planet.Radius >= 10_000) return geometry;
        float clearance = (float)(1 + 1.5 * planet.Relief / planet.Radius + .01);
        float lift = Math.Max(0, clearance - geometry.X);
        geometry.X += lift;
        geometry.Y += lift;
        return geometry;
    }

    public void Reset()
    {
        _valid = false;
        foreach (var batch in _batches) batch.Clear();
        _neighbors.Clear();
        _count = 0;
        MergedBankCount = 0;
    }

    public void Update(Planet planet, PlanetCamera camera, PlanetVisibility visible, Vector4 low, Vector4 high, float aspect)
    {
        double movement = Math.Max(.12,planet.Radius*.000035);
        if (_valid && (_eye-camera.Eye).LengthSquared < movement*movement &&
            Double3.Dot(_look,camera.Look.Unit) > .999 && Double3.Dot(_up,camera.Up.Unit) > .999 &&
            _horizontalOffset == camera.HorizontalOffset && _aspect == aspect) return;

        Reset();
        _valid = true;
        _eye = camera.Eye;
        _look = camera.Look.Unit;
        _up = camera.Up.Unit;
        _aspect = aspect;
        _horizontalOffset = camera.HorizontalOffset;
        var air = planet.Profile.Air;
        SelectLayer(air.LowCloud,low,air.WeatherSeed,false);
        SelectLayer(air.HighCloud,high,Noise.Mix(air.WeatherSeed ^ 0x2f834a1054e1b52bUL),true);

        void SelectLayer(CloudLayer layer, Vector4 geometry, ulong seed, bool highDeck)
        {
            if (geometry.W <= 0) return;
            _neighbors.Clear();
            double bottom = geometry.X*planet.Radius;
            double top = geometry.Y*planet.Radius;
            double shell = (bottom+top)*.5;
            double thickness = top-bottom;
            int maxLevel = Math.Clamp((int)Math.Ceiling(Math.Log2(2*shell/(2.9*thickness))),MinimumLevel,12);
            for (int face = 0; face < 6; face++) Visit(new(face,0,0,0),1);

            void Visit(Patch patch, float inherited)
            {
                if (inherited <= .035f || _count >= InstanceLimit) return;
                double width = patch.Width*shell;
                var direction = patch.Direction(.5,.5);
                var relative = direction*shell-camera.Eye;
                if (!visible.Contains(relative,width*(layer.Coverage > .94f ? 1.52 : 1.12)+thickness*.9)) return;

                // The same projected patch-width test as terrain, with a dither overlap at the split.
                double distance = relative.Length;
                double splitDistance = width*PatchStream.SubdivisionDistance;
                float subdivide = patch.Level < MinimumLevel ? 1 : patch.Level == maxLevel ? 0 :
                    (float)Math.Clamp((1.06-distance/splitDistance)/.12,0,1);
                if (subdivide > 0)
                    for (int child = 0; child < 4; child++) Visit(patch.Child(child),inherited*subdivide);
                float opacity = inherited*(1-subdivide);
                if (opacity <= .035f || _count >= InstanceLimit) return;

                // Sample a planet-fixed weather field so neighboring patches group into recognizable cloud banks.
                bool miniature = planet.Profile.Solid && planet.Radius < 10_000;
                double weather = miniature
                    ? .5+.5*(.7*Noise.Value(direction*3,seed)+.3*Noise.Value(direction*9,seed))
                    : .5+.5*(.45*Noise.Value(direction*7,seed)+.55*Noise.Value(direction*19,seed));
                double coverage = layer.Coverage;
                if (layer.Banded)
                {
                    // The giant's opaque deck supplies the large belts. Instanced banks add relief within them.
                    weather = .65*weather + .35*(.5+.5*Math.Sin(direction.Y*55));
                    coverage *= .37;
                }
                ulong key = Noise.Mix(seed ^ ((ulong)patch.Face << 53) ^ ((ulong)patch.Level << 48) ^
                    ((ulong)patch.X << 24) ^ (ulong)patch.Y);
                double chance = miniature ? .1*Noise.Hash(0,0,0,key)+.9*weather :
                    .25*Noise.Hash(0,0,0,key)+.75*weather;
                // Leave visible breaks in dense miniature-world decks instead of
                // filling the disk with one repeated puff per quadtree patch.
                if (chance < Math.Clamp((miniature ? 1.10 : 1.06)-coverage,0,1)) return;

                double apparentSize = width/distance;
                var lod = CloudLod.Distant;
                if (apparentSize > .20 && !layer.Banded)
                    lod = apparentSize > .63 && _batches[(int)CloudLod.Near].Count < NearInstanceLimit ? CloudLod.Near : CloudLod.Middle;
                // The coarsest 20-triangle template turns prominent miniature-world
                // clouds into angular shards. Keep the cheaper template for large worlds.
                if (lod == CloudLod.Distant && planet.Profile.Solid && planet.Radius < 10_000)
                    lod = CloudLod.Middle;
                Vector3 material = layer.Species switch
                {
                    Condensate.SulfuricAcid => new(1,.95f,.80f),
                    Condensate.Methane or Condensate.MethaneIce => new(.88f,.95f,1),
                    Condensate.Silicate => new(1,.76f,.56f),
                    _ => new(.97f,.98f,1)
                };
                double Sample(int dimension) => Noise.Hash(0,dimension,0,key);
                var radial = patch.Direction(.28+.44*Sample(1),.28+.44*Sample(2));
                var east = Double3.Cross(Math.Abs(radial.Y) < .94 ? Double3.YAxis : Double3.ZAxis,radial).Unit;
                double height = bottom+thickness*(.43+.19*Sample(3));
                float size = (float)(width*(layer.Coverage > .94 ? .78 : miniature ?
                    (.30+.16*Sample(4)) + .18*(1-Math.Clamp(layer.Coverage,0,1)) : .30+.16*Sample(4)));
                float vertical = (float)Math.Min(size*(.72+.23*Sample(5)),thickness*(.53+.29*Sample(5)));
                if (highDeck || layer.Banded) vertical *= .62f;
                float depth = size*(float)(.76+.24*Sample(6));
                float shade = (float)(.88+.12*Sample(7));
                var puff = new Puff(radial*height,new(radial.Float,vertical),new(east.Float,depth),
                    new(material*shade,(float)Sample(8)),new(size,opacity,layer.OpticalDepth,subdivide > 0 ? 1 : 0));
                var batch = _batches[(int)lod];
                if (opacity >= .98f && !layer.Banded)
                {
                    var parent = new Patch(patch.Face,patch.Level-1,patch.X/2,patch.Y/2);
                    var group = (parent,lod);
                    if (_neighbors.TryGetValue(group,out int neighbor) && TryJoin(batch[neighbor],puff,out var joined))
                    {
                        batch[neighbor] = joined;
                        _neighbors.Remove(group);
                        MergedBankCount++;
                        return;
                    }
                    _neighbors[group] = batch.Count;
                }
                batch.Add(puff);
                _count++;
            }
        }
    }

    private static bool TryJoin(Puff a, Puff b, out Puff joined)
    {
        var radial = (a.Center+b.Center).Unit;
        var offset = b.Center-a.Center;
        var east = offset-radial*Double3.Dot(offset,radial);
        double distance = east.Length;
        float widths = a.Visibility.X+b.Visibility.X;
        if (distance <= .0001 || distance > widths*1.08)
        {
            joined = default;
            return false;
        }

        var center = radial*(a.Center.Length+b.Center.Length)*.5;
        var upHeight = new Vector4(radial.Float,Math.Max(a.UpHeight.W,b.UpHeight.W)*1.11f);
        var eastDepth = new Vector4((east/distance).Float,Math.Max(a.EastDepth.W,b.EastDepth.W));
        var color = (a.Color+b.Color)*.5f;
        color.W = -.01f - .98f*color.W;
        var visibility = a.Visibility with { X = (float)(distance+widths)*.45f };
        joined = new(center,upHeight,eastDepth,color,visibility);
        return true;
    }

    public int Write(Span<CloudInstance> destination, Double3 eye, CloudLod lod)
    {
        var batch = _batches[(int)lod];
        for (int i = 0; i < batch.Count; i++)
        {
            var puff = batch[i];
            destination[i] = new(new((puff.Center-eye).Float,puff.Visibility.X),puff.UpHeight,puff.EastDepth,puff.Color,puff.Visibility);
        }
        return batch.Count;
    }
}
