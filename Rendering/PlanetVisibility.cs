using Universe.Generation;

namespace Universe.Rendering;

internal readonly struct PlanetVisibility(PlanetCamera camera, Double3 forward, Double3 right, Double3 up,
    double horizontal, double vertical, double innerRadius)
{
    private readonly double _eyeRadius = camera.Eye.Length;
    private readonly Double3 _inward = -camera.Eye.Unit;
    private readonly double _left = horizontal * (1+camera.HorizontalOffset);
    private readonly double _right = horizontal * (1-camera.HorizontalOffset);

    public bool Contains(Double3 relative, double radius)
    {
        double depth = Double3.Dot(relative,forward);
        double x = Double3.Dot(relative,right);
        if (depth < -radius || x < -depth*_left-radius*Math.Sqrt(1+_left*_left) ||
            x > depth*_right+radius*Math.Sqrt(1+_right*_right) ||
            Math.Abs(Double3.Dot(relative,up)) > depth*vertical+radius*Math.Sqrt(1+vertical*vertical)) return false;
        if (_eyeRadius <= innerRadius) return true;

        double sin = innerRadius/_eyeRadius;
        double cosSquared = 1-sin*sin;
        double axial = Double3.Dot(relative,_inward);
        if (axial-radius <= _eyeRadius*cosSquared) return true;
        double lateral = Math.Sqrt(Math.Max(0,relative.LengthSquared-axial*axial));
        return lateral*Math.Sqrt(cosSquared)-axial*sin >= -radius;
    }
}
