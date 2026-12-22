using Universe.Generation;
using Universe.Rendering;

internal sealed class OrbitView(Double3 startDirection, double? altitude = null, double? elevation = null, Double3? fixedHeading = null)
{
    private double _longitude = Math.Atan2(startDirection.Z,startDirection.X);
    private double _latitude = Math.Asin(Math.Clamp(startDirection.Unit.Y,-1,1));

    public void Rotate(double longitude, double latitude)
    {
        _longitude = Math.IEEERemainder(_longitude+longitude,Math.Tau);
        const double pole = Math.PI/2 - .000001;
        _latitude = Math.Clamp(_latitude+latitude,-pole,pole);
    }

    public PlanetCamera Camera(Planet body)
    {
        double cos = Math.Cos(_latitude);
        var radial = new Double3(cos*Math.Cos(_longitude),Math.Sin(_latitude),cos*Math.Sin(_longitude));
        var north = (Double3.YAxis-radial*radial.Y).Unit;
        double distance = altitude is double offset ? body.Radius+offset : body.Radius*2.85;
        if (elevation is double degrees)
        {
            double angle = degrees*Math.PI/180;
            var reference = fixedHeading ?? body.Heading;
            var heading = (reference-radial*Double3.Dot(reference,radial)).Unit;
            var look = heading*Math.Cos(angle)+radial*Math.Sin(angle);
            var up = radial*Math.Cos(angle)-heading*Math.Sin(angle);
            return new(radial*distance,look,up,true,0,TargetReticle: body.Profile.Solid);
        }
        return new(radial*distance,-radial,north,true,0,TargetReticle: body.Profile.Solid);
    }
}
