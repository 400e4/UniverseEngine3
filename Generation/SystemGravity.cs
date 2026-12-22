namespace Universe.Generation;

public readonly record struct GravityInfluence(uint? BodyId, Double3 Center, double RadiusMetres);

public sealed class SystemGravity
{
    private readonly StellarSystem _system;
    private readonly PlanetGenerationParams[] _bodies;
    private readonly double[] _influenceRadii;
    private readonly Double3[] _positions;
    private readonly Dictionary<uint, int> _indices;
    private double _seconds = double.NaN;

    public SystemGravity(StellarSystem system)
    {
        _system = system;
        _bodies = [.. system.Planets, .. system.Moons];
        _influenceRadii = new double[_bodies.Length];
        _positions = new Double3[_bodies.Length];
        _indices = new Dictionary<uint, int>(_bodies.Length);
        var masses = _bodies.ToDictionary(body => body.Id.Body, body => body.MassKg);
        for (int i = 0; i < _bodies.Length; i++)
        {
            var body = _bodies[i];
            _indices.Add(body.Id.Body,i);
            double parentMass = body.Orbit.ParentBody is uint parent
                ? masses[parent]
                : system.Star.MassSolar * StellarUnits.SolarMassKg;
            _influenceRadii[i] = body.Orbit.SemiMajorAxisMetres *
                Math.Pow(body.MassKg / parentMass, .4);
        }
    }

    public void Update(double secondsSinceEpoch)
    {
        if (!double.IsFinite(secondsSinceEpoch))
            throw new ArgumentOutOfRangeException(nameof(secondsSinceEpoch));
        for (int i = 0; i < _bodies.Length; i++)
        {
            var body = _bodies[i];
            _positions[i] = body.Orbit.PositionAtTime(secondsSinceEpoch);
            if (body.Orbit.ParentBody is uint parent && _indices.TryGetValue(parent, out int parentIndex))
                _positions[i] += _positions[parentIndex];
        }
        _seconds = secondsSinceEpoch;
    }

    public Double3 AccelerationAt(Double3 position, double secondsSinceEpoch)
    {
        EnsureUpdated(secondsSinceEpoch);
        Double3 acceleration = default;
        Add(_system.Star.MassSolar * StellarUnits.SolarMassKg,
            695_700_000 * _system.Star.RadiusSolar, default);
        for (int i = 0; i < _bodies.Length; i++)
            Add(_bodies[i].MassKg, _bodies[i].RadiusMetres, _positions[i]);
        return acceleration;

        void Add(double mass, double radius, Double3 center)
        {
            var offset = center - position;
            double distanceSquared = Math.Max(offset.LengthSquared, radius * radius);
            acceleration += offset * (StellarUnits.GravitationalConstant * mass /
                (distanceSquared * Math.Sqrt(distanceSquared)));
        }
    }

    public GravityInfluence DominantInfluence(Double3 position, double secondsSinceEpoch, uint? previousBodyId = null)
    {
        EnsureUpdated(secondsSinceEpoch);
        int selected = -1;
        double selectedRadius = double.PositiveInfinity;
        int previous = previousBodyId is uint id && _indices.TryGetValue(id,out int index) ? index : -1;

        for (int i = 0; i < _bodies.Length; i++)
        {
            double distance = (position - _positions[i]).Length;
            if (distance <= _influenceRadii[i] && _influenceRadii[i] < selectedRadius)
            {
                selected = i;
                selectedRadius = _influenceRadii[i];
            }
        }

        if (previous >= 0)
        {
            double previousDistance = (position - _positions[previous]).Length;
            if (previousDistance <= _influenceRadii[previous] * 1.15 &&
                (selected < 0 || _influenceRadii[previous] <= selectedRadius))
                selected = previous;
        }

        return selected >= 0
            ? new(_bodies[selected].Id.Body, _positions[selected], _influenceRadii[selected])
            : new(null, default, double.PositiveInfinity);
    }

    private void EnsureUpdated(double secondsSinceEpoch)
    {
        if (_seconds != secondsSinceEpoch) Update(secondsSinceEpoch);
    }
}
