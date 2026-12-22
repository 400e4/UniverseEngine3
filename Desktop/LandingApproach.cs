using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;

internal sealed class LandingApproach
{
    private const double ClearanceScale = 10;
    private const double HoldClearance = 18;
    private readonly PlanetCamera _start;
    private readonly Double3 _arrivalEye, _radial;
    private readonly double _duration, _curve, _holdProgress;
    private double _progress;
    public Double3 Target { get; }
    public bool IsHeld { get; private set; }
    public bool HoldingForTerrain { get; private set; }
    public bool Arrived => _progress >= 1;
    public double RemainingAltitude => AltitudeAt(_progress);
    public double DescentSpeed { get; private set; }

    public static Double3 PickTarget(TerrainState terrain, PlanetCamera orbit)
    {
        // The center reticle points radially inward. Start the field ray just above the heightfield
        // so sampling cost is independent of the distance from orbit to the ground.
        var surface = terrain.Planet.Surface(orbit.Eye);
        var up = surface.Unit;
        return terrain.Raycast(surface+up,-up,40,out var hit) ? hit : surface;
    }

    public LandingApproach(PlanetCamera start, Double3 target, Double3 arrivalEye)
    {
        _start = start;
        Target = target;
        _arrivalEye = arrivalEye;
        _radial = start.Eye.Unit;
        double drop = Math.Max(0,start.Eye.Length-arrivalEye.Length);
        _curve = Math.Log(1+Math.Sqrt(drop/ClearanceScale));
        _duration = Math.Clamp(8 + 1.85*Math.Log10(Math.Max(1,drop/100)),8,18);
        _holdProgress = drop > HoldClearance ? 1-Math.Log(1+Math.Sqrt(HoldClearance/ClearanceScale))/_curve : 0;
    }

    public PlanetCamera Camera
    {
        get
        {
            var eye = _arrivalEye + _radial*RemainingAltitude;
            return new(eye,(Target-eye).Unit,_start.Up,false,0,Descending: true,TargetReticle: true);
        }
    }

    public void Advance(double seconds, bool held, bool terrainReady)
    {
        double before = RemainingAltitude;
        IsHeld = held;
        if (held)
            _progress = Math.Min(_progress + seconds/_duration, terrainReady ? 1 : Math.Max(_progress,_holdProgress));
        HoldingForTerrain = held && !terrainReady && _progress >= _holdProgress;
        DescentSpeed = seconds > 0 ? Math.Max(0,(before-RemainingAltitude)/seconds) : 0;
    }

    private double AltitudeAt(double progress)
    {
        double distance = Math.Exp(_curve*(1-progress))-1;
        return ClearanceScale*distance*distance;
    }
}
