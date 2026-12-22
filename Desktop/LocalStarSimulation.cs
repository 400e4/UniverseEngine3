using System.Numerics;
using Universe.Generation;
using Universe.Rendering;

internal sealed class LocalStarSimulation
{
    private const double DaySeconds = 86_400;
    private readonly CelestialObject[] _objects = new CelestialObject[1];

    public CelestialView View(Planet planet, double seconds, double sunElevation, Double3? site = null)
    {
        var datum = site ?? planet.ObservationDirection;
        var heading = planet.Profile.Solid ? planet.Heading : Double3.Cross(datum,Double3.YAxis).Unit;
        if (site.HasValue) heading = (heading - datum * Double3.Dot(heading, datum)).Unit;
        double elevation = sunElevation * Math.PI / 180;
        var initialDirection = datum*Math.Sin(elevation) + heading*Math.Cos(elevation);
        double angle = Math.Tau * Math.IEEERemainder(seconds,DaySeconds) / DaySeconds;
        var (sin,cos) = Math.SinCos(angle);
        var direction = new Double3(cos*initialDirection.X + sin*initialDirection.Z, initialDirection.Y,
            -sin*initialDirection.X + cos*initialDirection.Z);
        double distance = Math.Max(149_597_870_700,planet.Radius*10_000);
        var position = direction * distance;
        _objects[0] = new(position,695_700_000,new Vector3(1,.93f,.78f),direction * -1,
            true,false,(float)(planet.Seed & 1023)/17);
        return new(_objects);
    }
}
