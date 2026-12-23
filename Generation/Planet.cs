using System.Numerics;

namespace Universe.Generation;

public enum PlanetClass { Rocky, Desert, Ocean, Ice, Lava, Iron, Carbon, GasGiant, IceGiant, SubNeptune, Terran, Airless, SteamWorld, HotJupiter }
public readonly record struct PlanetId(ulong System, uint Body);
public readonly record struct PlanetProfile(bool Solid, bool Caves, double Relief, double? SeaLevel,
    Vector3 Low, Vector3 High, Vector3 Deep, Vector3 Liquid)
{
    private readonly Atmosphere? _air;
    public bool SparseIslands { get; init; }
    public Atmosphere Air { get => _air ?? Atmosphere.Vacuum; init => _air = value; }

    public static PlanetProfile For(PlanetClass type) => type switch
    {
        PlanetClass.Rocky => new(true, true, 1, -.24, new(.69f,.32f,.23f), new(.97f,.66f,.40f), new(.31f,.18f,.27f), new(.08f,.54f,.65f)),
        PlanetClass.Desert => new(true, true, .85, null, new(.68f,.33f,.19f), new(.98f,.76f,.42f), new(.31f,.15f,.19f), default),
        PlanetClass.Ocean => new PlanetProfile(true, true, .75, .16, new(.61f,.66f,.42f), new(.79f,.85f,.57f), new(.13f,.29f,.34f), new(.04f,.49f,.74f))
        {
            SparseIslands = true
        },
        PlanetClass.Ice => new(true, true, .68, -.11, new(.53f,.74f,.84f), new(.93f,.98f,1), new(.26f,.32f,.57f), new(.10f,.32f,.55f)),
        PlanetClass.Lava => new(true, true, .95, -.17, new(.29f,.20f,.28f), new(.55f,.38f,.40f), new(.16f,.11f,.17f), new(1,.26f,.045f)),
        PlanetClass.Iron => new(true, true, .52, null, new(.45f,.38f,.39f), new(.76f,.66f,.58f), new(.25f,.24f,.31f), default),
        PlanetClass.Carbon => new(true, true, .75, null, new(.24f,.28f,.37f), new(.51f,.55f,.68f), new(.14f,.14f,.21f), default),
        PlanetClass.Terran => new(true, true, .83, -.08, new(.25f,.58f,.36f), new(.77f,.86f,.53f), new(.25f,.23f,.30f), new(.04f,.42f,.65f)),
        PlanetClass.Airless => new(true, true, .62, null, new(.42f,.43f,.48f), new(.75f,.73f,.66f), new(.22f,.23f,.26f), default),
        PlanetClass.SteamWorld => new(true, true, .70, null, new(.55f,.48f,.37f), new(.82f,.73f,.54f), new(.31f,.26f,.29f), default),
        PlanetClass.HotJupiter => Giant(new(.37f,.18f,.23f), new(.99f,.66f,.47f)),
        PlanetClass.GasGiant => Giant(new(.58f,.31f,.22f), new(.98f,.80f,.53f)),
        PlanetClass.IceGiant => Giant(new(.15f,.35f,.66f), new(.56f,.89f,.95f)),
        PlanetClass.SubNeptune => Giant(new(.32f,.30f,.59f), new(.82f,.76f,.91f)),
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static PlanetProfile Giant(Vector3 low, Vector3 high) =>
        new(false, false, 0, null, low, high, low, default);
}

public sealed class Planet
{
    public const int GeneratorVersion = 9;
    public const int RockTerrainVersion = 9;
    public const int PreviousGeneratorVersion = 8;
    public const int PreRockTerrainVersion = 7;
    public const int InlandTerrainVersion = 6;
    public const int RegionalTerrainVersion = 5;
    public const int LegacyTerrainVersion = 4;

    // Keep this order stable independently of the enum and desktop options.
    private static readonly PlanetClass[] SeedClasses =
    [
        PlanetClass.Rocky, PlanetClass.Desert, PlanetClass.Iron, PlanetClass.Ice,
        PlanetClass.Lava, PlanetClass.Ocean, PlanetClass.Carbon, PlanetClass.GasGiant,
        PlanetClass.IceGiant, PlanetClass.SubNeptune, PlanetClass.Terran,
        PlanetClass.Airless, PlanetClass.SteamWorld, PlanetClass.HotJupiter
    ];

    public static ulong SeedFor(ulong galaxySeed, PlanetId id) =>
        Noise.Mix(galaxySeed ^ Noise.Mix(id.System) ^ Noise.Mix(id.Body + 0x9e3779b97f4a7c15UL));

    public static PlanetClass ClassFromSeed(ulong seed) =>
        SeedClasses[Noise.Mix(seed ^ 0x6a09e667f3bcc909UL) % (ulong)SeedClasses.Length];

    public static Planet Create(PlanetId id, ulong seed, double? radius = null, double? gravity = null,
        PlanetClass? classOverride = null, AtmosphereReference? atmosphereReference = null, int terrainVersion = GeneratorVersion)
    {
        (PlanetClass? Class, double? Radius, double? Gravity) reference = atmosphereReference switch
        {
            AtmosphereReference.Earth => (PlanetClass.Terran,6_371_000,9.81),
            AtmosphereReference.Mars => (PlanetClass.Desert,3_389_500,3.71),
            AtmosphereReference.Venus => (PlanetClass.Rocky,6_051_800,8.87),
            AtmosphereReference.Titan => (PlanetClass.Ice,2_574_730,1.35),
            AtmosphereReference.Jupiter => (PlanetClass.GasGiant,69_911_000,24.79),
            AtmosphereReference.Neptune => (PlanetClass.IceGiant,24_622_000,11.15),
            _ => ((PlanetClass?)null,(double?)null,(double?)null)
        };
        var type = classOverride ?? reference.Class ?? ClassFromSeed(seed);
        var profile = PlanetProfile.For(type) with { Air = Atmosphere.Generate(type,seed,atmosphereReference) };
        if (atmosphereReference == AtmosphereReference.Titan && terrainVersion >= RegionalTerrainVersion)
            profile = profile with { SeaLevel = null };
        double defaultRadius = type switch
        {
            PlanetClass.GasGiant or PlanetClass.HotJupiter => 69_911_000,
            PlanetClass.IceGiant or PlanetClass.SubNeptune => 24_622_000,
            _ => 180
        };
        return new Planet(id,seed,radius ?? reference.Radius ?? defaultRadius,profile,gravity ?? reference.Gravity ?? 9.81,
            type, null, terrainVersion);
    }

    public static Planet Create(in PlanetGenerationParams parameters) => FromSystem(parameters, GeneratorVersion);

    internal static Planet FromSystem(in PlanetGenerationParams parameters, int terrainVersion)
    {
        var type = parameters.SurfaceClass;
        var profile = PlanetProfile.For(type) with
        {
            Air = Atmosphere.Generate(type, parameters.Seed, null, parameters.Atmosphere)
        };
        if (type == PlanetClass.Ice || type == PlanetClass.Rocky &&
            (parameters.Atmosphere.ReferenceTemperatureKelvin < 273.16 || parameters.Atmosphere.ReferencePressurePascals < 612))
            profile = profile with { SeaLevel = null };
        double frequency = parameters.Orbit.PeriodSeconds > 0 ? Math.Tau / parameters.Orbit.PeriodSeconds : 0;
        double tidalFlux = parameters.TideRaiserMassKg > 0 && parameters.Orbit.SemiMajorAxisMetres > 0 ?
            10.5 * .001 * StellarUnits.GravitationalConstant * Math.Pow(parameters.TideRaiserMassKg, 2) *
            Math.Pow(parameters.RadiusMetres, 3) * frequency * Math.Pow(parameters.Orbit.Eccentricity, 2) /
            (4 * Math.PI * Math.Pow(parameters.Orbit.SemiMajorAxisMetres, 6)) : 0;
        var defaults = GeologyInputs.For(parameters.Seed, type, profile.Air);
        var inputs = new GeologyInputs(parameters.SystemAgeGyr ?? defaults.AgeGyr, parameters.VolatileMassFraction,
            parameters.CoreDensityKgPerCubicMetre, parameters.Atmosphere.IsPresent ? profile.Air.ReferenceTemperature :
                parameters.EquilibriumTemperatureKelvin, parameters.RotationPeriodSeconds, parameters.TidallyLocked, tidalFlux);
        return new(parameters.Id, parameters.Seed, parameters.RadiusMetres, profile, parameters.Gravity, type, inputs, terrainVersion);
    }

    public PlanetId Id { get; }
    public ulong Seed { get; }
    public PlanetClass? Class { get; }
    public int TerrainVersion { get; }
    public TerrainGeology? Geology { get; }
    private readonly Geomorphology? _geomorphology;
    public double Radius { get; }
    public double Gravity { get; }
    public PlanetProfile Profile { get; }
    public Double3 EnvironmentalLandingDirection { get; set; }
    public bool EnvironmentalColorsEnabled { get; set; } = true;
    public EnvironmentalView EnvironmentOverlay { get; set; }
    public bool EnvironmentalObjectsEnabled { get; set; } = true;
    public double Relief { get; }
    public double? LiquidRadius => Profile.SeaLevel is double level ? Radius + Relief * level : null;
    public Double3 Landing { get; }
    public Double3 Heading { get; }
    public Double3 ObservationDirection => Profile.Solid ? Landing.Unit : new Double3(Landing.X,0,Landing.Z).Unit;
    private readonly Double3 _entrance, _bend, _chamber;
    private readonly Island[] _islands;
    private readonly double _regionalRelief;
    private readonly record struct Island(Double3 Direction, double Width, double Summit);

    public Planet(PlanetId id, ulong seed, double radius, PlanetProfile profile, double gravity = 9.81,
        PlanetClass? type = null, GeologyInputs? geology = null, int terrainVersion = GeneratorVersion)
    {
        if (!double.IsFinite(radius) || radius is < 64 or > 1_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(radius));
        if (!double.IsFinite(gravity) || gravity <= 0)
            throw new ArgumentOutOfRangeException(nameof(gravity));

        if (terrainVersion is not (GeneratorVersion or PreviousGeneratorVersion or PreRockTerrainVersion or InlandTerrainVersion or
            RegionalTerrainVersion or LegacyTerrainVersion))
            throw new ArgumentOutOfRangeException(nameof(terrainVersion));
        TerrainVersion = terrainVersion;
        Class = type;
        Id = id;
        Seed = seed;
        Radius = radius;
        Gravity = gravity;
        Profile = profile;
        Relief = Math.Min(radius * .14, 5200) * profile.Relief;
        _islands = profile.SparseIslands && profile.Solid && profile.SeaLevel.HasValue ? CreateIslands(seed) : [];
        _regionalRelief = profile.Solid && _islands.Length == 0
            ? Math.Clamp((radius-1024)*.0025,0,120) * profile.Relief
            : 0;

        double morphologyWeight = Math.Clamp((radius - 8192) / (65536 - 8192), 0, 1);
        if (terrainVersion >= RegionalTerrainVersion && profile.Solid && Relief > 0 && morphologyWeight > 0)
        {
            var context = TerrainGeology.Create(geology ?? GeologyInputs.For(seed, type, profile.Air), type, profile.Air, gravity);
            Geology = context;
            _geomorphology = new(this, context, morphologyWeight);
        }

        var best = double.NegativeInfinity;
        Double3 landing = default;
        for (int i = 0; i < 256; i++)
        {
            double y = (i + .5) / 128 - 1;
            double azimuth = i * 2.399963229728653 + Noise.Hash(0,0,0,seed) * Math.Tau;
            double r = Math.Sqrt(1-y*y);
            ConsiderLanding(new(r*Math.Cos(azimuth), y, r*Math.Sin(azimuth)));
        }
        foreach (var island in _islands) ConsiderLanding(island.Direction);
        Landing = landing;
        EnvironmentalLandingDirection = landing.Unit;

        void ConsiderLanding(Double3 up)
        {
            double altitude = Height(up);
            double clearance = Radius + altitude - (LiquidAt(up)?.Radius ?? Radius - Relief);
            double score = -Math.Abs(clearance - Math.Clamp(Relief * .16, 1.5, 55));
            if (clearance < 1) score -= 1e6;
            if (score <= best) return;
            best = score;
            landing = up * (Radius + altitude);
        }

        var radial = Landing.Unit;
        var tangent = Double3.Cross(Double3.YAxis, radial).Unit;
        var across = Double3.Cross(radial, tangent);
        Heading = (tangent * .84 + across * .54).Unit;
        _entrance = Surface(Landing + Heading * 15) + (Landing + Heading * 15).Unit * 1.3;
        _bend = Surface(Landing + Heading * 24 + across * 2) - radial * 10;
        _chamber = Surface(Landing + Heading * 34 + across * 4) - radial * 16;
    }

    public Double3 Surface(Double3 direction)
    {
        var up = direction.Unit;
        return up * (Radius + Height(up));
    }

    public GeomorphologySample? InspectGeomorphology(Double3 direction) => _geomorphology?.Inspect(direction.Unit);
    internal EnvironmentalTerrain? EnvironmentalTerrainAt(Double3 direction) => _geomorphology?.EnvironmentAt(direction.Unit);

    public Double3 FindLandingDirection(BiomeId biome)
    {
        if (!Profile.Solid) throw new InvalidOperationException("Biomes require a solid surface.");
        double bestScore = double.NegativeInfinity;
        Double3 best = Landing.Unit;
        for (int i = 0; i < 4096; i++)
        {
            double y = 1 - 2 * (i + .5) / 4096;
            double angle = i * 2.399963229728653 + Noise.Hash(0, 0, 0, Seed) * Math.Tau;
            double radial = Math.Sqrt(1 - y * y);
            var up = new Double3(radial * Math.Cos(angle), y, radial * Math.Sin(angle));
            double clearance = Radius + Height(up) - (LiquidAt(up)?.Radius ?? Radius - Relief);
            if (clearance < 1) continue;
            var environment = PlanetEnvironment.Sample(this, up);
            double biomeWeight = environment.Weight(biome);
            if (biomeWeight < .10) continue;
            double slope = InspectGeomorphology(up)?.Slope ?? environment.Slope;
            if (slope > .8) continue;
            double targetClearance = Math.Clamp(Relief * .16, 1.5, 55);
            double safety = 1 - Math.Clamp(Math.Abs(clearance - targetClearance) / Math.Max(1, Relief), 0, 1);
            double score = biomeWeight * 2 + safety * .12 + environment.BiologicalSuitability * .04 - slope * .22;
            if (score <= bestScore) continue;
            bestScore = score;
            best = up;
        }
        if (bestScore < .10) throw new InvalidOperationException($"No safe surface site has meaningful {biome} suitability.");
        return best;
    }

    public PlanetLiquid? LiquidAt(Double3 up) => LiquidRadius is double sea
        ? new(Class == PlanetClass.Lava ? SurfaceLiquid.Lava : SurfaceLiquid.Water, sea, LiquidLandform.Sea)
        : null;

    /// <summary>Planet-local radial gravity in metres per second squared.</summary>
    public Double3 GravityAt(Double3 point)
    {
        double ratio = Radius / Math.Max(point.Length, Radius * .5);
        return -point.Unit * (Gravity * ratio * ratio);
    }

    public double Height(Double3 up)
    {
        double ground = RegionalHeight(up);
        return ground + RockHeight(up, ground);
    }

    public double RockOutcropHeight(Double3 direction)
    {
        var up = direction.Unit;
        return RockHeight(up, RegionalHeight(up));
    }

    // Seeded outcrops are part of the radial surface, so heightfield meshes, volumetric
    // meshes, collision and terrain edits all sample the same solid material.
    private double RockHeight(Double3 up, double ground)
    {
        if (TerrainVersion < RockTerrainVersion || !Profile.Solid) return 0;
        double noise = Noise.Value(up * (Radius / 14), Seed ^ 0x6a09e667f3bcc909UL);
        double shape = Math.Clamp((noise - .12) / .55, 0, 1);
        double dry = Profile.SeaLevel is double sea ? SmoothStep(-1, 2, ground - Relief * sea) : 1;
        return Math.Min(5, Radius * .03) * shape * (2 - shape) * dry;
    }

    private double RegionalHeight(Double3 up)
    {
        if (_geomorphology is null) return BaseHeight(up);

        var (adjustment, roughness) = _geomorphology.HeightAdjustment(up);
        double baseline = BaseHeight(up, roughness: 1 + roughness);
        if (_islands.Length != 0)
        {
            // Keep the sparse-island coastline and the broad ocean floor while reshaping insular relief.
            double coast = baseline - Relief * Profile.SeaLevel!.Value;
            adjustment = Math.Clamp(adjustment, -.8 * Math.Abs(coast), .8 * Math.Abs(coast));
        }
        return baseline + adjustment;
    }

    internal double BaseHeight(Double3 up, bool regionalOnly = false, double roughness = 1)
    {
        if (!Profile.Solid) return 0;
        double continent = Noise.Value(up * 3.7, Seed);
        double hills = Noise.Value(up * 11, Seed + 17);
        double ridges = 1 - Math.Abs(Noise.Value(up * 28, Seed + 29));
        double region = Noise.Value(up * 69, Seed + 71);
        double detail = regionalOnly ? 0 : Noise.Value(up * (Radius / 13), Seed + 53);
        double localRelief = regionalOnly ? 0 : Noise.Value(up * (Radius / 43), Seed + 109);
        double height = Relief * (.74 * continent + .29 * hills + .13 * (ridges - .55) + .075 * region)
                      + Math.Min(Radius * .012, 1.65) * detail * roughness
                      + Math.Min(Radius * .012, 4.5) * localRelief * roughness;
        if (_regionalRelief > 0 && !regionalOnly)
        {
            // Fixed metre scales fill the gap between continent-scale terrain and walking-scale detail.
            double uplands = Noise.Value(up * (Radius / 1200), Seed + 307);
            double crests = .5 - Math.Abs(Noise.Value(up * (Radius / 260), Seed + 367));
            height += _regionalRelief * roughness * (.70*uplands + .58*crests);
        }
        if (_islands.Length == 0) return height;

        double sea = Relief * Profile.SeaLevel!.Value;
        double floor = sea - Relief * .44 + Math.Clamp(height, -Relief*.3, Relief*.25) * .65;
        double result = floor;
        foreach (var island in _islands)
        {
            double distance = (up-island.Direction).LengthSquared / (island.Width * island.Width);
            if (distance >= 1) continue;
            double dome = 1-distance;
            double summit = sea + Relief * (island.Summit + .06 * region + .04 * detail);
            result = Math.Max(result, floor + (summit-floor) * dome*dome);
        }
        return result;
    }

    private static Island[] CreateIslands(ulong seed)
    {
        int count = 3 + (int)(Noise.Hash(0,0,167,seed) * 4);
        var islands = new Island[count];
        // Spread the uplifts across the sphere, with seed-specific latitude, longitude and size.
        double rotation = Noise.Hash(0,1,167,seed) * Math.Tau;
        for (int i = 0; i < count; i++)
        {
            double y = 2 * (i + .2 + .6 * Noise.Hash(i,2,167,seed)) / count - 1;
            double angle = rotation + i*2.399963229728653 + (Noise.Hash(i,3,167,seed) - .5)*.85;
            double r = Math.Sqrt(1-y*y);
            islands[i] = new(new(r*Math.Cos(angle),y,r*Math.Sin(angle)),
                .145 + .075 * Noise.Hash(i,4,167,seed), .15 + .11 * Noise.Hash(i,5,167,seed));
        }
        return islands;
    }

    public double Density(Double3 p)
    {
        if (!Profile.Solid) return double.PositiveInfinity;
        return DensityAtAltitude(p, p.Length - Radius - Height(p.Unit));
    }

    public double DensityAtAltitude(Double3 p, double altitude)
    {
        if (!Profile.Solid) return double.PositiveInfinity;
        if (!Profile.Caves || altitude > 4 || altitude < -36) return altitude;

        double density = altitude;
        if ((p - _bend).LengthSquared < 32 * 32)
        {
            double tunnel = Math.Min(SegmentDistance(p, _entrance, _bend) - 2.65,
                                     SegmentDistance(p, _bend, _chamber) - 3.1);
            density = Math.Max(density, -Math.Min(tunnel, (p - _chamber).Length - 5.2));
        }

        if (altitude < -8 && altitude > -36)
        {
            double a = Noise.Value(p / 14, Seed + 181);
            double b = Noise.Value(p / 18, Seed + 263);
            double cave = 2.3 - Math.Sqrt(a*a + b*b) * 14;
            density = Math.Max(density, Math.Min(cave, Math.Min(-altitude-8, altitude+36)));
        }
        return density;
    }

    private static double SegmentDistance(Double3 p, Double3 a, Double3 b)
    {
        var axis = b - a;
        return (p - a - axis * Math.Clamp(Double3.Dot(p-a, axis) / axis.LengthSquared, 0, 1)).Length;
    }

    public Vector3 GroundColor(Double3 up, double altitude, double depth)
    {
        if (!Profile.Solid) return new(.78f);

        // Broad seeded regions remain coherent from orbit to the ground; finer variation and
        // elevation still separate adjacent facets without changing the underlying geometry.
        var environment = PlanetEnvironment.Sample(this, up);
        double temperature = environment.TemperatureKelvin;
        double moisture = environment.Moisture;
        double region = Noise.Value(up * 3.5, Seed + 52);
        double detail = Noise.Value(up * 5, Seed + 51);
        double tone = .48 + .38 * region + .025 * detail + altitude / Math.Max(1, Relief) * .07;
        if (!EnvironmentalColorsEnabled)
        {
            var legacyColor = Vector3.Lerp(Profile.Low, Profile.High, (float)Math.Clamp(tone, 0, 1));
            var legacyStratum = StratumAt(up, depth);
            return Vector3.Lerp(legacyColor, StratumColor(legacyStratum.Material),
                (float)SmoothStep(.18, .72, depth - legacyStratum.TopDepth));
        }
        if (EnvironmentOverlay != EnvironmentalView.Default)
        {
            return EnvironmentOverlay switch
            {
                EnvironmentalView.Temperature => Ramp((temperature - 150) / 900,
                    new(.12f,.20f,.78f), new(.10f,.68f,.78f), new(.86f,.78f,.20f), new(.82f,.16f,.08f)),
                EnvironmentalView.Moisture => Vector3.Lerp(new(.78f,.42f,.20f), new(.10f,.52f,.34f), (float)moisture),
                EnvironmentalView.Elevation => Ramp(.5 + altitude / Math.Max(1, 2 * Relief),
                    new(.08f,.16f,.52f), new(.14f,.48f,.29f), new(.58f,.48f,.30f), new(.88f,.89f,.84f)),
                EnvironmentalView.Slope => Vector3.Lerp(new(.18f,.52f,.22f), new(.70f,.68f,.62f), (float)Math.Clamp(environment.Slope * 2, 0, 1)),
                EnvironmentalView.GeologicalComposition => environment.SurfaceMaterialWeights,
                EnvironmentalView.BiologicalSuitability => Vector3.Lerp(new(.36f,.20f,.15f), new(.12f,.82f,.20f), (float)environment.BiologicalSuitability),
                EnvironmentalView.PrimaryBiome => BiomeCatalog.Get(environment.PrimaryBiome).Palette,
                EnvironmentalView.BiomeBlend => BlendPalette(environment),
                EnvironmentalView.VegetationSuitability => Vector3.Lerp(new(.39f,.27f,.18f), new(.08f,.70f,.14f), (float)environment.VegetationSuitability),
                EnvironmentalView.RockSuitability => Vector3.Lerp(new(.20f,.42f,.28f), new(.78f,.71f,.61f), (float)environment.RockSuitability),
                _ => Vector3.Zero
            };
        }
        var low = Profile.Low;
        var high = Profile.High;
        // Regional moisture and temperature shift the existing planet palette, retaining
        // its global identity while making broad environmental provinces visible.
        var dry = new Vector3(.72f, .54f, .32f);
        var wet = new Vector3(.20f, .39f, .17f);
        float forest = (float)environment.Weight(BiomeId.Forest);
        float dryland = (float)environment.Weight(BiomeId.Dryland);
        var climate = Vector3.Lerp(Vector3.Lerp(dry, wet, (float)moisture), new(.10f,.31f,.12f), forest * .62f);
        climate = Vector3.Lerp(climate, new(.83f,.57f,.30f), dryland * .58f);
        climate = Vector3.Lerp(climate, new(.48f,.43f,.39f), (float)environment.Weight(BiomeId.Alpine) * .42f);
        var biomePalette = BlendPalette(environment);
        climate = Vector3.Lerp(climate, biomePalette, .68f);
        float climateWeight = Class is PlanetClass.Terran or PlanetClass.Ocean ? .62f : .24f;
        low = Vector3.Lerp(low, climate, climateWeight);
        high = Vector3.Lerp(high, climate * 1.28f, climateWeight);
        var color = Vector3.Lerp(low, high, (float)Math.Clamp(tone, 0, 1));
        color = Vector3.Lerp(color, new(.45f,.41f,.35f),
            (float)(environment.SurfaceMaterialWeights.X * .14 * (1 - moisture)));
        color = Vector3.Lerp(color, new(.31f,.43f,.22f),
            (float)(environment.SurfaceMaterialWeights.Y * .08 * environment.SoilFertility));
        color = Vector3.Lerp(color, new(.78f,.84f,.90f),
            (float)(environment.SurfaceMaterialWeights.Z * environment.IceCoveragePotential * .12));
        double snow = Math.Clamp((273 - temperature) / 65, 0, .78) * Math.Clamp(.75 + altitude / Math.Max(1, Relief) * .25, .25, 1);
        color = Vector3.Lerp(color, new(.78f, .84f, .88f), (float)snow);
        if (TerrainVersion >= RockTerrainVersion && depth < 1)
        {
            float rock = (float)(SmoothStep(.08, .55, RockHeight(up, altitude)) * (1 - SmoothStep(.1, 1, depth)));
            color = Vector3.Lerp(color, Vector3.Lerp(Profile.Deep, new(.43f, .40f, .35f), .42f), rock);
        }
        var stratum = StratumAt(up, depth);
        var layerColor = StratumColor(stratum.Material);
        double blend = SmoothStep(.18, .72, depth - stratum.TopDepth);
        return Vector3.Lerp(color, layerColor, (float)blend);

        static Vector3 BlendPalette(EnvironmentalSample sample)
        {
            var palette = Vector3.Zero;
            foreach (var biome in BiomeCatalog.Primary)
            {
                var definition = BiomeCatalog.Get(biome);
                palette += definition.Palette * (float)sample.Weight(definition.Id);
            }
            return palette;
        }

        static Vector3 Ramp(double value, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            double t = Math.Clamp(value, 0, 1) * 3;
            return t < 1 ? Vector3.Lerp(a, b, (float)t) : t < 2
                ? Vector3.Lerp(b, c, (float)(t - 1)) : Vector3.Lerp(c, d, (float)(t - 2));
        }
    }

    public GeologicalMaterialType InferGeologicalMaterial(Double3 direction, double depth)
    {
        return StratumAt(direction, depth).Material;
    }

    public GeologicalStratum StratumAt(Double3 direction, double depth)
    {
        if (!double.IsFinite(depth)) throw new ArgumentOutOfRangeException(nameof(depth));
        var up = direction.Unit;
        double surfaceLayer = 1.1 + .55 * Noise.Value(up * 4, Seed + 724);
        if (depth < surfaceLayer)
            return new(GeologicalMaterialType.Regolith, 0, surfaceLayer, .22);

        var family = _geomorphology?.ProvinceFamilyAt(up) ?? GeologicalProvinceFamily.Craton;
        double buried = depth - surfaceLayer;
        double variation = (Noise.Value(up * 5, Seed + 727) + 1) * .5;
        double period, top, bottom;
        int band;
        switch (family)
        {
            case GeologicalProvinceFamily.Sedimentary:
            case GeologicalProvinceFamily.FluvialResidual:
                period = 3.5 + 2.5 * variation;
                band = (int)Math.Floor(buried / period);
                top = surfaceLayer + band * period;
                bottom = top + period;
                return new(band % 4 == 3 ? GeologicalMaterialType.Crust : GeologicalMaterialType.Sediment,
                    top, bottom, band % 4 == 3 ? .68 : .34);

            case GeologicalProvinceFamily.Volcanic:
                period = 3 + 2 * variation;
                band = (int)Math.Floor(buried / period);
                top = surfaceLayer + band * period;
                bottom = top + period;
                return new(band % 3 == 0 ? GeologicalMaterialType.Volcanic : GeologicalMaterialType.Basalt,
                    top, bottom, band % 3 == 0 ? .52 : .82);

            case GeologicalProvinceFamily.Impact:
                period = 9 + 12 * variation;
                if (buried < period) return new(GeologicalMaterialType.ImpactBreccia, surfaceLayer,
                    surfaceLayer + period, .46);
                buried -= period;
                band = (int)Math.Floor(buried / 16);
                top = surfaceLayer + period + band * 16;
                return new(band % 2 == 0 ? GeologicalMaterialType.Basalt : GeologicalMaterialType.Crust,
                    top, top + 16, .76);

            case GeologicalProvinceFamily.Cryogenic:
                period = 24 + 32 * variation;
                if (buried < period) return new(GeologicalMaterialType.Ice, surfaceLayer,
                    surfaceLayer + period, .18);
                return new(GeologicalMaterialType.Crust, surfaceLayer + period,
                    double.MaxValue, .72);

            case GeologicalProvinceFamily.Aeolian:
                period = 7 + 11 * variation;
                if (buried < period) return new(GeologicalMaterialType.Sediment, surfaceLayer,
                    surfaceLayer + period, .28);
                return new(GeologicalMaterialType.Crust, surfaceLayer + period,
                    double.MaxValue, .68);

            case GeologicalProvinceFamily.Orogenic:
                return new(GeologicalMaterialType.Granite, surfaceLayer,
                    double.MaxValue, .92);

            case GeologicalProvinceFamily.Extensional:
                period = 11 + 9 * variation;
                band = (int)Math.Floor(buried / period);
                top = surfaceLayer + band * period;
                return new(band % 2 == 0 ? GeologicalMaterialType.Basalt : GeologicalMaterialType.Crust,
                    top, top + period, .78);

            default:
                period = 14 + 10 * variation;
                band = (int)Math.Floor(buried / period);
                top = surfaceLayer + band * period;
                return new(band % 3 == 1 ? GeologicalMaterialType.Granite : GeologicalMaterialType.Crust,
                    top, top + period, .84);
        }
    }

    private Vector3 StratumColor(GeologicalMaterialType material) => material switch
    {
        GeologicalMaterialType.Regolith => Vector3.Lerp(Profile.Low, Profile.Deep, .42f),
        GeologicalMaterialType.Basalt => new(.29f, .27f, .30f),
        GeologicalMaterialType.Granite => new(.53f, .48f, .42f),
        GeologicalMaterialType.Sediment => new(.62f, .43f, .28f),
        GeologicalMaterialType.Ice => new(.68f, .83f, .91f),
        GeologicalMaterialType.ImpactBreccia => new(.48f, .35f, .34f),
        GeologicalMaterialType.Volcanic => new(.38f, .22f, .27f),
        _ => Profile.Deep
    };

    private static double SmoothStep(double a, double b, double value)
    {
        double t = Math.Clamp((value - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }
}


