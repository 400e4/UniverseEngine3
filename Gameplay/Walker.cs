using Universe.Generation;
using Universe.Simulation;

namespace Universe.Gameplay;

public readonly record struct WalkInput(double Right, double Forward, bool Sprint, bool Jump, bool SwimUp = false);

public sealed class Walker
{
    private readonly TerrainState _world;
    private const double MaxSweepStep = .08;
    public Double3 Feet { get; private set; }
    public Double3 Forward { get; private set; }
    public Double3 Up => Feet.Unit;
    public Double3 Eye => Feet + Up * 1.64;
    public double Pitch { get; private set; } = -.15;
    public Double3 Look => Forward * Math.Cos(Pitch) + Up * Math.Sin(Pitch);
    public Double3 ViewUp => Up * Math.Cos(Pitch) - Forward * Math.Sin(Pitch);
    public bool Grounded { get; private set; }
    public bool Swimming => _world.LiquidAt(Feet + Up * .8) is { Radius: var liquid } && Feet.Length + .8 < liquid;
    private double _vertical;

    public Walker(TerrainState world)
        : this(world,world.Planet.Landing,world.Planet.Heading)
    {
    }

    public Walker(TerrainState world, Double3 landing, Double3 heading)
    {
        _world = world;
        var up = landing.Unit;
        Forward = (heading-up*Double3.Dot(heading,up)).Unit;
        Feet = landing + up * .45;
        while (Blocked(Feet)) Feet += up * .25;
    }

    public void LookDown() => Pitch = -Math.PI/2;

    public void Aim(double yaw, double pitch)
    {
        var right = Double3.Cross(Forward, Up).Unit;
        Forward = (Forward * Math.Cos(yaw) + right * Math.Sin(yaw)).Unit;
        Pitch = Math.Clamp(Pitch + pitch, -Math.PI/2, 1.49);
    }

    public void Step(WalkInput input, double dt)
    {
        if (!_world.Planet.Profile.Solid) return;
        var up = Up;
        var right = Double3.Cross(Forward, up).Unit;
        var wish = Forward * input.Forward + right * input.Right;
        bool submerged = Swimming;
        double speed = submerged ? 3.1 : input.Sprint ? 8 : 5;
        var move = wish / Math.Max(1, wish.Length) * (speed * dt);

        if (ClearPath(Feet, move)) Feet += move;
        else if (Grounded || submerged)
        {
            var step = Feet + up * .34;
            if (ClearPath(Feet, step-Feet) && ClearPath(step,move)) Feet = step + move;
            else
            {
                var along = Forward * Double3.Dot(move, Forward);
                var across = right * Double3.Dot(move, right);
                if (ClearPath(Feet,along)) Feet += along;
                if (ClearPath(Feet,across)) Feet += across;
            }
        }

        if (Grounded && !submerged && input.Jump) _vertical = 4.6;
        _vertical = submerged
            ? Math.Clamp(_vertical + (input.SwimUp || input.Jump ? 12 : -1.5) * dt, -1.3, 3)
            : Math.Max(-32, _vertical - _world.Planet.Gravity * dt);

        Grounded = false;
        double fall = _vertical * dt;
        int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(fall) / MaxSweepStep));
        for (int i = 0; i < steps; i++)
        {
            var next = Feet + up * (fall / steps);
            if (Blocked(next))
            {
                Grounded = fall <= 0;
                _vertical = 0;
                break;
            }
            Feet = next;
        }

        // Parallel transport approximately by reprojecting onto the new tangent plane each fixed step.
        Forward = (Forward - Up * Double3.Dot(Forward, Up)).Unit;
    }

    public bool Mine() => _world.Mine(Eye, Look);

    private bool ClearPath(Double3 start, Double3 move)
    {
        int steps = (int)Math.Ceiling(move.Length / MaxSweepStep);
        for (int i = 1; i <= steps; i++)
            if (Blocked(start + move * (i / (double)steps))) return false;
        return true;
    }

    private bool Blocked(Double3 feet)
    {
        var up = feet.Unit;
        var axis = Math.Abs(up.Y) < .95 ? Double3.YAxis : Double3.XAxis;
        var right = Double3.Cross(axis, up).Unit;
        var front = Double3.Cross(up, right);
        var diagonal = (right + front) * .7071067811865476;
        var otherDiagonal = (right - front) * .7071067811865476;
        if (_world.Sample(feet + up * 1.78) <= 0) return true;
        for (int ring = 0; ring < 6; ring++)
        {
            var p = feet + up * (.045 + ring * .32);
            const double radius = .28;
            if (_world.Sample(p) <= 0 ||
                _world.Sample(p + right * radius) <= 0 || _world.Sample(p - right * radius) <= 0 ||
                _world.Sample(p + front * radius) <= 0 || _world.Sample(p - front * radius) <= 0 ||
                _world.Sample(p + diagonal * radius) <= 0 || _world.Sample(p - diagonal * radius) <= 0 ||
                _world.Sample(p + otherDiagonal * radius) <= 0 || _world.Sample(p - otherDiagonal * radius) <= 0)
                return true;
        }
        return false;
    }
}
