using System.Numerics;
using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;

internal enum FlightTargetKind { Star, Body, Belt }

internal readonly record struct FlightTargetId(FlightTargetKind Kind, uint Id)
{
    public static FlightTargetId Parse(string text)
    {
        if (text.Equals("star", StringComparison.OrdinalIgnoreCase)) return new(FlightTargetKind.Star, 0);
        if (text.StartsWith("belt:", StringComparison.OrdinalIgnoreCase) && uint.TryParse(text.AsSpan(5), out uint belt))
            return new(FlightTargetKind.Belt, belt);
        return uint.TryParse(text, out uint body) ? new(FlightTargetKind.Body, body) :
            throw new ArgumentException("Expected a body ID, star, or belt:ID.");
    }
}

internal sealed class FlightSystem
{
    private readonly PlanetGenerationParams[] _bodies;
    private readonly int[] _parents;
    private readonly double[] _epochSpin;
    private readonly Target[] _targets;
    private readonly CelestialObject[] _visible;
    private readonly CelestialObject[] _localView;
    private readonly AsteroidDescriptor[] _asteroids;
    public StellarSystem System { get; }
    public SystemGravity Gravity { get; }
    public int AsteroidCount => _asteroids.Length;
    public ReadOnlySpan<Target> Targets => _targets;

    internal readonly record struct Target(FlightTargetId Id, string Label, double Radius, Double3 Center)
    {
        public double ApproachRadius => Id.Kind == FlightTargetKind.Belt ? 20_000 : Radius * 2.85;
        public double CollisionRadius => Id.Kind switch
        {
            FlightTargetKind.Star => Radius * 1.18,
            FlightTargetKind.Body => Radius + Math.Clamp(Radius * .027, 40, 7500),
            _ => 0
        };
    }

    public FlightSystem(StellarSystem system)
    {
        System = system;
        Gravity = new SystemGravity(system);
        _bodies = [.. system.Planets, .. system.Moons];
        _parents = new int[_bodies.Length];
        _epochSpin = new double[_bodies.Length];
        _targets = new Target[1 + _bodies.Length + system.Belts.Length];
        _asteroids = system.Belts
            .SelectMany(belt => AsteroidPopulation.Generate(belt,system.Star.MassSolar*StellarUnits.SolarMassKg))
            .ToArray();
        _visible = new CelestialObject[1 + _bodies.Length + _asteroids.Length];
        _localView = new CelestialObject[_visible.Length];
        double radius = system.Star.RadiusSolar * 695_700_000;
        var spectral = system.Star.SpectralClass;
        _targets[0] = new(new(FlightTargetKind.Star, 0), $"{spectral} star", radius, default);
        Vector3 starColor = spectral switch
        {
            SpectralClass.O or SpectralClass.B => new(.63f,.81f,1),
            SpectralClass.A or SpectralClass.F => new(.85f,.92f,1),
            SpectralClass.G => new(1,.90f,.68f),
            _ => new(1,.61f,.37f)
        };
        _visible[0] = new(default, radius, starColor, default, true, false, (float)(system.Seed & 1023) / 17);
        for (int i = 0; i < _bodies.Length; i++)
        {
            var body = _bodies[i];
            _parents[i] = body.Orbit.ParentBody is uint parent
                ? Array.FindIndex(_bodies, candidate => candidate.Id.Body == parent) + 1 : 0;
            string label = $"{(body.IsMoon ? "Moon" : "Planet")} {body.Id.Body} / {body.SurfaceClass}";
            _targets[i + 1] = new(new(FlightTargetKind.Body, body.Id.Body), label, body.RadiusMetres, default);
            var palette = PlanetProfile.For(body.SurfaceClass);
            _visible[i + 1] = new(default, body.RadiusMetres, Vector3.Lerp(palette.Low,palette.High,.45f),
                default, false, !palette.Solid, (float)(body.Seed & 1023) / 17, HasAtmosphere: body.Atmosphere.IsPresent);
            if (body.TidallyLocked)
            {
                var parentDirection = body.Orbit.PositionAtTime(0) * -1;
                _epochSpin[i] = Math.Atan2(-parentDirection.Z, parentDirection.X);
            }
        }
        for (int i = 0; i < system.Belts.Length; i++)
        {
            var belt = system.Belts[i];
            double distance = (belt.InnerRadiusAu + belt.OuterRadiusAu) * .5 * StellarUnits.AstronomicalUnitMetres;
            double angle = Math.Tau * (belt.Seed >> 11) / (1UL << 53);
            _targets[1 + _bodies.Length + i] = new(new(FlightTargetKind.Belt, belt.Id), $"Belt {belt.Id} / {belt.Composition}",
                0, new(distance * Math.Cos(angle), 0, distance * Math.Sin(angle)));
        }
        Update(0);
    }

    public int Find(FlightTargetId id) => Array.FindIndex(_targets, target => target.Id == id);

    public void Update(double seconds)
    {
        Gravity.Update(seconds);
        _visible[0] = _visible[0] with { Rotation = RotationAt(0, seconds) };
        for (int i = 0; i < _bodies.Length; i++)
        {
            var center = _bodies[i].Orbit.PositionAtTime(seconds) + _targets[_parents[i]].Center;
            _targets[i + 1] = _targets[i + 1] with { Center = center };
            _visible[i + 1] = _visible[i + 1] with
            {
                Center = center,
                ToStar = (center * -1).Unit,
                Rotation = RotationAt(i + 1, seconds)
            };
        }
        int asteroidStart = 1 + _bodies.Length;
        for (int i = 0; i < _asteroids.Length; i++)
        {
            var asteroid = _asteroids[i];
            var center = asteroid.Orbit.PositionAtTime(seconds);
            var color = (asteroid.Seed % 3) switch
            {
                0 => new Vector3(.46f,.43f,.39f),
                1 => new Vector3(.58f,.55f,.49f),
                _ => new Vector3(.38f,.40f,.42f)
            };
            _visible[asteroidStart+i] = new(center,asteroid.RadiusMetres,color,(-center).Unit,
                false,false,(float)(asteroid.Seed & 1023)/17);
        }
    }

    public Double3 ToLocal(int reference, Double3 vector) => Rotate(vector, -_visible[reference].Rotation);
    public Double3 ToSystem(int reference, Double3 vector) => Rotate(vector, _visible[reference].Rotation);

    public CelestialView View(int reference, float detail)
    {
        var origin = _targets[reference].Center;
        double spin = _visible[reference].Rotation;
        for (int i = 0; i < _visible.Length; i++)
        {
            var body = _visible[i];
            _localView[i] = body with { Center = Rotate(body.Center - origin, -spin),
                ToStar = Rotate(body.ToStar, -spin), Rotation = body.Rotation - spin };
        }
        return new(_localView, detail);
    }

    private double RotationAt(int reference, double seconds)
    {
        double period = reference == 0 ? System.Star.RotationPeriodSeconds : _bodies[reference - 1].RotationPeriodSeconds;
        double epoch = reference == 0 ? 0 : _epochSpin[reference - 1];
        return epoch + Math.Tau * Math.IEEERemainder(seconds, period) / period;
    }

    private static Double3 Rotate(Double3 v, double radians)
    {
        var (sin, cos) = Math.SinCos(radians);
        return new(cos * v.X + sin * v.Z, v.Y, -sin * v.X + cos * v.Z);
    }
}

internal sealed class SystemFlight
{
    public const double GearClearance = 2.1;
    public const double LandingCaptureAltitude = 1_000;
    internal readonly record struct Surface(int Reference, TerrainState Terrain);
    public FlightSystem Scene { get; }
    public Double3 Position { get; private set; }
    public Double3 Look { get; private set; }
    public Double3 Up { get; private set; }
    public int Target { get; private set; }
    public int DetailBody { get; private set; }
    public bool Guiding { get; private set; }
    public bool Arrived { get; private set; }
    public double Speed { get; private set; }
    public double Seconds { get; private set; }
    public double? Altitude { get; private set; }
    public bool GroundContact { get; private set; }
    public GravityInfluence GravityInfluence { get; private set; }
    public bool LandingRequested { get; private set; }
    public bool Landed { get; private set; }
    public string? LandingNotice { get; private set; }
    public double Distance => (Scene.Targets[Target].Center - Position).Length;
    private int _anchor;
    private Double3 _anchorCenter;
    private double _takeoffDistance;
    private Double3 _velocity;
    private bool _keyboardTarget;

    public SystemFlight(FlightSystem scene, int origin, PlanetCamera camera, double seconds)
    {
        Scene = scene;
        Seconds = seconds;
        Position = scene.Targets[origin].Center + scene.ToSystem(origin, camera.Eye);
        Look = scene.ToSystem(origin, camera.Look).Unit;
        Up = scene.ToSystem(origin, camera.Up).Unit;
        Target = DetailBody = _anchor = origin;
        _anchorCenter = scene.Targets[origin].Center;
    }

    public void Choose(int target, bool engage)
    {
        Target = target;
        Guiding = engage;
        Arrived = false;
        _keyboardTarget = false;
    }

    public void CycleTarget()
    {
        Choose((Target + 1) % Scene.Targets.Length, false);
        _keyboardTarget = true;
    }

    public void Rotate(double yaw, double pitch)
    {
        var right = Double3.Cross(Look, Up).Unit;
        Look = (Look + right * yaw + Up * pitch).Unit;
        Up = Double3.Cross(right, Look).Unit;
    }

    public void AimAt(int target)
    {
        Choose(target, false);
        PointToward((Scene.Targets[target].Center - Position).Unit, 2);
    }

    public bool RequestLanding()
    {
        if (Altitude is not double altitude)
        {
            LandingNotice = "Approach a solid body's surface to land.";
            return false;
        }
        if (altitude > LandingCaptureAltitude)
        {
            LandingNotice = $"Land within {LandingCaptureAltitude:N0} m of the surface.";
            return false;
        }
        Guiding = false;
        Arrived = false;
        LandingRequested = true;
        Landed = GroundContact;
        LandingNotice = null;
        if (GroundContact)
        {
            _velocity = default;
        }
        return true;
    }

    public static PlanetCamera BoardingCamera(PlanetCamera camera, Planet planet)
    {
        if (camera.Orbit || !planet.Profile.Solid) return camera;
        var radial = camera.Eye.Unit;
        double surfaceRadius = planet.Radius + planet.Height(radial);
        if (planet.LiquidAt(radial) is { Radius: var sea }) surfaceRadius = Math.Max(surfaceRadius,sea);
        return camera with { Eye = radial * (surfaceRadius + GearClearance) };
    }

    public bool GuideAhead()
    {
        if (Guiding) { Choose(Target, false); return true; }
        if (_keyboardTarget) { Choose(Target, true); return true; }
        double bestAngle = .065, nearest = double.PositiveInfinity;
        int target = -1;
        for (int i = 0; i < Scene.Targets.Length; i++)
        {
            var body = Scene.Targets[i];
            var offset = body.Center - Position;
            double depth = Double3.Dot(offset, Look);
            if (depth <= 0) continue;
            double perpendicular = Double3.Cross(offset, Look).Length;
            double radius = Math.Max(body.Radius, body.Id.Kind == FlightTargetKind.Belt ? 20_000 : 0);
            double score = Math.Max(0, Math.Atan2(perpendicular, depth) -
                Math.Asin(Math.Min(1, radius / offset.Length)));
            double entry = depth - Math.Sqrt(Math.Max(0, radius * radius - perpendicular * perpendicular));
            if (score > bestAngle || score == bestAngle && entry >= nearest) continue;
            bestAngle = score;
            nearest = entry;
            target = i;
        }
        if (target < 0) return false;
        Choose(target, true);
        return true;
    }

    public void Step(double dt, int forward, int sideways, int vertical, bool boost,
        Surface? surface = null, bool brake = false, double? universeSeconds = null)
    {
        if (dt <= 0) return;
        bool rotatesWithSurface = surface is { } local && _anchor == local.Reference &&
            (Position - _anchorCenter).Length < local.Terrain.Planet.Radius * 1.025;
        var localEye = rotatesWithSurface ? Scene.ToLocal(_anchor, Position - _anchorCenter) : default;
        var localLook = rotatesWithSurface ? Scene.ToLocal(_anchor, Look) : default;
        var localUp = rotatesWithSurface ? Scene.ToLocal(_anchor, Up) : default;
        var localVelocity = rotatesWithSurface ? Scene.ToLocal(_anchor, _velocity) : default;
        Seconds = universeSeconds ?? Seconds + dt;
        Scene.Update(Seconds);
        var bodies = Scene.Targets;
        if (_anchor >= 0)
        {
            var center = bodies[_anchor].Center;
            Position = rotatesWithSurface ? center + Scene.ToSystem(_anchor, localEye) : Position + (center - _anchorCenter);
            if (rotatesWithSurface)
            {
                Look = Scene.ToSystem(_anchor, localLook);
                Up = Scene.ToSystem(_anchor, localUp);
                _velocity = Scene.ToSystem(_anchor, localVelocity);
            }
            _anchorCenter = center;
        }
        bool thrust = forward != 0 || sideways != 0 || vertical != 0;
        if (thrust || brake) { Guiding = false; Arrived = false; }
        if (vertical > 0)
        {
            LandingRequested = false;
            Landed = false;
            LandingNotice = null;
        }

        var start = Position;
        int closest = ClosestBody(out double ratio, out double clearance, surface);
        bool nearSurface = ratio < 1.32;
        if (Landed && vertical <= 0)
        {
            _velocity = default;
        }
        else if (LandingRequested && surface is { } landingSurface)
        {
            var radial = (Position - bodies[landingSurface.Reference].Center).Unit;
            double altitude = Math.Max(0,SurfaceGap(Position,landingSurface));
            double descentSpeed = Math.Clamp(altitude * .25, .25, 6);
            var desired = altitude <= .02 ? default : -radial * descentSpeed;
            _velocity = Double3.Lerp(_velocity,desired,1-Math.Exp(-dt*4));
            _velocity += Scene.Gravity.AccelerationAt(Position,Seconds)*dt;
            if (_velocity.Length > .001 && Move(_velocity.Unit * (_velocity.Length * dt),landingSurface))
                _velocity = default;
        }
        else if (Guiding)
        {
            var destination = bodies[Target];
            var offset = destination.Center - Position;
            double gap = offset.Length - destination.ApproachRadius;
            if (gap <= Math.Max(12, destination.ApproachRadius * .0002))
            {
                Guiding = false;
                Arrived = true;
                _velocity = default;
                if (destination.CollisionRadius > 0) Anchor(Target);
            }
            else
            {
                var heading = offset.Unit;
                double travel = Math.Min(gap, Math.Max(gap * 1.08, 2600) * dt);
                if (closest != Target && nearSurface)
                {
                    var departure = bodies[closest];
                    heading = (Position - departure.Center).Unit;
                    travel = Math.Min(travel, (55 + _takeoffDistance * .85) * dt);
                }
                else
                {
                    var goal = Position + heading * gap;
                    int obstacle = FirstHit(Position, goal, Target, true, out _);
                    if (obstacle >= 0)
                    {
                        var radial = (Position - bodies[obstacle].Center).Unit;
                        var tangent = heading - radial * Double3.Dot(radial, heading);
                        if (tangent.LengthSquared < .0001)
                            tangent = Double3.Cross(Math.Abs(radial.Y) < .8 ? Double3.YAxis : Double3.XAxis, radial);
                        heading = (tangent.Unit + radial * .55).Unit;
                        travel = Math.Min(travel, Math.Max(800, (Position - bodies[obstacle].Center).Length * .65) * dt);
                    }
                }
                Move(heading * travel, surface);
                _velocity = (Position - start) / dt;
                PointToward(heading, dt);
            }
        }
        else
        {
            var right = Double3.Cross(Look, Up).Unit;
            var verticalAxis = nearSurface ? (Position - bodies[closest].Center).Unit : Up;
            var input = Look * forward + right * sideways + verticalAxis * vertical;
            double liftSpeed = nearSurface ? 7 + _takeoffDistance * .42 : 32;
            double speed = Math.Clamp(Math.Max(clearance * .48, liftSpeed), 7, 2e9) * (boost ? 6 : 1);
            if (surface.HasValue && clearance < 6 && vertical <= 0) speed = Math.Min(speed, 18);
            var desired = thrust && !brake && input.LengthSquared > 1e-10 ? input.Unit * speed : default;
            _velocity = Double3.Lerp(_velocity, desired, 1 - Math.Exp(-dt * (brake ? 12 : 5)));
            _velocity += Scene.Gravity.AccelerationAt(Position,Seconds) * dt;
            double speedNow = _velocity.Length;
            if (speedNow > .001)
            {
                var direction = _velocity / speedNow;
                if (surface is { } current)
                {
                    var radial = (Position - bodies[current.Reference].Center).Unit;
                    double descent = -Double3.Dot(direction, radial);
                    if (descent > 0 && clearance < 1200)
                        speedNow = Math.Min(speedNow, Math.Max(2, clearance * .62) / descent);
                }
                if (Move(direction * (speedNow * dt), surface)) _velocity = default;
            }
            else _velocity = default;
        }

        double movement = (Position - start).Length;
        Speed = movement / dt;
        Altitude = surface is { } active ? SurfaceGap(Position, active) + GearClearance : null;
        GroundContact = Altitude is <= GearClearance + .035;
        Landed = LandingRequested && GroundContact;
        double upwardTravel = Double3.Dot(Position - start, (start - bodies[closest].Center).Unit);
        _takeoffDistance = nearSurface && !GroundContact && upwardTravel > 0 ? _takeoffDistance + upwardTravel : 0;
        closest = ClosestBody(out ratio, out _);
        GravityInfluence = Scene.Gravity.DominantInfluence(Position,Seconds,GravityInfluence.BodyId);
        if (surface is { } grounded && (LandingRequested || nearSurface && _velocity.Length < 1))
            AlignToSurface(grounded.Reference,dt);
        if (!Arrived || thrust)
            Anchor(ratio <= 7 ? closest : -1);
        int detail = FirstDetailBody(out double detailRatio);
        if (DetailBody < 0 || detailRatio + .4 < RelativeDistance(DetailBody)) DetailBody = detail;
    }

    public PlanetCamera Camera(int reference, bool surfaceDetail = false) =>
        new(Scene.ToLocal(reference, Position - Scene.Targets[reference].Center), Scene.ToLocal(reference, Look),
            Scene.ToLocal(reference, Up), !surfaceDetail, 0, Descending: surfaceDetail, TargetReticle: true);

    public float DetailWeight => DetailBody < 0 ? 0 : (float)Math.Clamp((8 - RelativeDistance(DetailBody)) / 4, 0, 1);

    private void Anchor(int index)
    {
        _anchor = index;
        _anchorCenter = index < 0 ? default : Scene.Targets[index].Center;
    }

    private double RelativeDistance(int index) =>
        (Position - Scene.Targets[index].Center).Length / Scene.Targets[index].Radius;

    private int FirstDetailBody(out double ratio)
    {
        int index = -1;
        ratio = double.PositiveInfinity;
        for (int i = 1; i < Scene.Targets.Length; i++)
        {
            if (Scene.Targets[i].Id.Kind != FlightTargetKind.Body) continue;
            double distance = RelativeDistance(i);
            if (distance < ratio) { index = i; ratio = distance; }
        }
        return index;
    }

    private int ClosestBody(out double ratio, out double clearance, Surface? surface = null)
    {
        int index = 0;
        ratio = clearance = double.PositiveInfinity;
        for (int i = 0; i < Scene.Targets.Length; i++)
        {
            var body = Scene.Targets[i];
            if (body.CollisionRadius == 0) continue;
            double distance = (Position - body.Center).Length;
            clearance = Math.Min(clearance, surface is { } active && active.Reference == i
                ? SurfaceGap(Position, active) : distance - body.CollisionRadius);
            double relative = distance / body.Radius;
            if (relative < ratio) { index = i; ratio = relative; }
        }
        return index;
    }

    private bool Move(Double3 displacement, Surface? surface)
    {
        var goal = Position + displacement;
        bool hit = FirstHit(Position, goal, surface?.Reference ?? -1, false, out double entry) >= 0;
        if (hit)
            goal = Position + displacement.Unit * Math.Max(0, entry - 3);
        if (surface is { } active && SweepSurface(Position, goal, active, out var contact))
        {
            goal = contact;
            hit = true;
        }
        Position = goal;
        return hit;
    }

    private double SurfaceGap(Double3 stellarPosition, Surface surface)
    {
        var planet = surface.Terrain.Planet;
        var local = Scene.ToLocal(surface.Reference, stellarPosition - Scene.Targets[surface.Reference].Center);
        var radial = local.Unit;
        double elevation = local.Length - GearClearance;
        double gap = elevation - planet.Radius - planet.Height(radial);
        if (Math.Abs(gap) < 32)
            gap = surface.Terrain.Sample(radial * elevation);
        return planet.LiquidAt(radial) is { Radius: var sea } ? Math.Min(gap, elevation - sea) : gap;
    }

    private bool SweepSurface(Double3 start, Double3 end, Surface surface, out Double3 contact)
    {
        contact = end;
        double length = (end - start).Length;
        if (length == 0) return false;
        var center = Scene.Targets[surface.Reference].Center;
        var direction = (end - start) / length;
        var offset = center - start;
        double outerRadius = surface.Terrain.Planet.Radius + 12_000;
        double spanSquared = outerRadius * outerRadius - Double3.Cross(offset, direction).LengthSquared;
        if (spanSquared <= 0) return false;
        double halfSpan = Math.Sqrt(spanSquared);
        double along = Double3.Dot(offset, direction);
        double safe = Math.Max(0, along - halfSpan);
        double endOfSurface = Math.Min(length, along + halfSpan);
        if (endOfSurface <= safe) return false;
        double gap = SurfaceGap(start + direction * safe, surface);
        double minimum = (safe == 0 ? Math.Min(gap, 0) : 0) - .0001;
        while (safe < endOfSurface)
        {
            double next = Math.Min(endOfSurface, safe + Math.Clamp((gap - minimum) * .35, .12, 2500));
            double nextGap = SurfaceGap(start + direction * next, surface);
            if (nextGap < minimum)
            {
                double low = safe, high = next;
                for (int i = 0; i < 16; i++)
                {
                    double mid = (low + high) * .5;
                    if (SurfaceGap(start + direction * mid, surface) < minimum) high = mid;
                    else low = mid;
                }
                contact = start + direction * low;
                return true;
            }
            safe = next;
            gap = nextGap;
        }
        return false;
    }

    private int FirstHit(Double3 start, Double3 end, int ignore, bool route, out double nearest)
    {
        var displacement = end - start;
        nearest = displacement.Length;
        if (nearest <= 0) return -1;
        var direction = displacement / nearest;
        int hit = -1;
        for (int i = 0; i < Scene.Targets.Length; i++)
        {
            var obstacle = Scene.Targets[i];
            if (i == ignore || obstacle.CollisionRadius == 0) continue;
            var radial = obstacle.Center - start;
            double along = Double3.Dot(radial, direction);
            if (along <= 0) continue;
            double radius = obstacle.CollisionRadius * (route ? 1.28 : 1);
            double lateralSquared = Double3.Cross(radial, direction).LengthSquared;
            if (lateralSquared >= radius * radius) continue;
            double entry = Math.Max(0, along - Math.Sqrt(radius * radius - lateralSquared));
            if (entry >= nearest) continue;
            nearest = entry;
            hit = i;
        }
        return hit;
    }

    private void PointToward(Double3 direction, double dt)
    {
        var previousRight = Double3.Cross(Look, Up).Unit;
        double turn = Math.Acos(Math.Clamp(Double3.Dot(Look, direction), -1, 1));
        if (turn < 1e-6) return;
        var across = direction - Look * Double3.Dot(Look, direction);
        var axis = across.LengthSquared > 1e-12 ? across.Unit : previousRight;
        double step = Math.Min(turn, dt * 2.2);
        Look = (Look * Math.Cos(step) + axis * Math.Sin(step)).Unit;
        var normal = Up - Look * Double3.Dot(Up, Look);
        Up = normal.LengthSquared > 1e-8 ? normal.Unit : Double3.Cross(previousRight, Look).Unit;
    }

    private void AlignToSurface(int reference, double dt)
    {
        var radial = (Position-Scene.Targets[reference].Center).Unit;
        var tangent = Look-radial*Double3.Dot(Look,radial);
        if (tangent.LengthSquared < 1e-10)
            tangent = Double3.Cross(Math.Abs(radial.Y)<.8 ? Double3.YAxis : Double3.XAxis,radial);
        var targetLook = tangent.Unit;
        double blend = 1-Math.Exp(-dt*2.5);
        var blendedUp = Double3.Lerp(Up,radial,blend).Unit;
        var blendedLook = Double3.Lerp(Look,targetLook,blend);
        var projectedLook = blendedLook-blendedUp*Double3.Dot(blendedLook,blendedUp);
        if (projectedLook.LengthSquared < 1e-10) projectedLook = targetLook;
        Look = projectedLook.Unit;
        var right = Double3.Cross(Look,blendedUp).Unit;
        Up = Double3.Cross(right,Look).Unit;
    }
}
