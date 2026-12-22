using System.Collections.Immutable;
using static Universe.Generation.StellarUnits;

namespace Universe.Generation;

public static class StellarSystemGenerator
{
    public const int Version = 1;
    private const double SecondsPerGyr = 365.25 * 86400 * 1e9;
    private const double MaximumPlanetEccentricity = .045;

    public static StellarSystem Generate(StellarSystemLocation location)
    {
        ulong seed = location.Seed;
        var star = GenerateStar(new(Noise.Mix(seed ^ 0x9e3779b97f4a7c15UL)));
        double luminosityScale = Math.Sqrt(star.LuminositySolar);
        var zones = new ThermalZones(Math.Pow(278.3 / 1500, 2) * luminosityScale,
            .95 * luminosityScale, 1.37 * luminosityScale, 2.7 * luminosityScale);
        var disk = new SplitMix64(Noise.Mix(seed ^ 0xbb67ae8584caa73bUL));
        double spacing = disk.Range(1.4, 2);
        double axisAu = disk.Range(.20, .54) * luminosityScale;
        int count = Math.Min(12, 2 + (int)Math.Ceiling(Math.Log(zones.FrostLineAu / axisAu) / Math.Log(spacing)) +
            (int)disk.Range(0, 3));
        double starMass = star.MassSolar * SolarMassKg;
        // Cap each body so even two adjacent bodies at the eccentricity limit have 4.5 mutual Hill radii of clearance.
        double clearance = (spacing * (1 - MaximumPlanetEccentricity) - (1 + MaximumPlanetEccentricity)) /
            ((1 + spacing) * .5 * 4.5);
        double massLimitEarth = .5 * 3 * starMass * Math.Pow(clearance, 3) / EarthMassKg;
        Span<PlanetGenerationParams> planets = stackalloc PlanetGenerationParams[count];
        for (int i = 0; i < count; i++, axisAu *= spacing)
        {
            uint id = (uint)i + 1;
            ulong bodySeed = Planet.SeedFor(location.GalaxySeed, new(seed, id));
            planets[i] = GeneratePlanet(seed, id, bodySeed, axisAu, massLimitEarth, star, zones);
        }

        planets = Migrate(planets, star, zones, ref disk);
        var moons = ImmutableArray.CreateBuilder<PlanetGenerationParams>();
        foreach (ref readonly var planet in planets)
            GenerateMoons(planet, star, moons);
        return new(location, seed, star, zones, spacing, ImmutableArray.Create((ReadOnlySpan<PlanetGenerationParams>)planets),
            moons.ToImmutable(), GenerateBelts(planets, seed, star, zones));
    }

    private static StarProperties GenerateStar(SplitMix64 random)
    {
        // Approximate present-day main-sequence mix, dominated by long-lived red dwarfs.
        double roll = random.Unit();
        var (type, minMass, maxMass, minTemp, maxTemp) = roll switch
        {
            < .000003 => (SpectralClass.O, 16.0, 60.0, 30_000, 50_000),
            < .0013   => (SpectralClass.B, 2.1, 16.0, 10_000, 30_000),
            < .0073   => (SpectralClass.A, 1.4, 2.1, 7500, 10_000),
            < .0373   => (SpectralClass.F, 1.04, 1.4, 6000, 7500),
            < .1133   => (SpectralClass.G, .8, 1.04, 5200, 6000),
            < .2343   => (SpectralClass.K, .45, .8, 3700, 5200),
            _         => (SpectralClass.M, .08, .45, 2400, 3700)
        };
        double fraction = random.Unit();
        double mass = minMass * Math.Pow(maxMass / minMass, fraction);
        double luminosity = Math.Pow(mass, 3.5);
        double temperature = minTemp + (maxTemp - minTemp) * fraction;
        double metallicity = -.95 + 1.45 * (random.Unit() + random.Unit() + random.Unit()) / 3;
        if (random.Unit() < .08) metallicity = random.Range(-1, -.45);
        double radius = Math.Sqrt(luminosity) * Math.Pow(5772 / temperature, 2);
        double lifetime = Math.Min(12, 10 * mass / luminosity);
        return new(type, mass, luminosity, temperature, metallicity, radius, lifetime * random.Range(.15, .95));
    }

    private static PlanetGenerationParams GeneratePlanet(ulong systemSeed, uint id, ulong seed, double axisAu,
        double massLimitEarth, StarProperties star, ThermalZones zones)
    {
        var random = new SplitMix64(seed);
        bool beyondFrost = axisAu >= zones.FrostLineAu;
        double solids = Math.Pow(10, star.MetallicityFeH);
        double roll = random.Unit();
        PlanetFamily family = beyondFrost && massLimitEarth >= 55 && roll < Math.Clamp(.20 * solids * solids, .01, .53)
            ? PlanetFamily.GasGiant
            : beyondFrost && massLimitEarth >= 9 && roll < .77 ? PlanetFamily.IceGiant
            : massLimitEarth >= 2 && roll < Math.Clamp(.48 + .18 * star.MetallicityFeH, .25, .65)
                ? PlanetFamily.SuperEarth : PlanetFamily.Rocky;
        double massEarth = family switch
        {
            PlanetFamily.GasGiant => random.LogRange(55, Math.Min(950, massLimitEarth)),
            PlanetFamily.IceGiant => random.LogRange(9, Math.Min(45, massLimitEarth)),
            PlanetFamily.SuperEarth => random.LogRange(2, Math.Min(9, massLimitEarth)),
            _ => random.LogRange(.06, Math.Min(2, massLimitEarth))
        };
        double radiusEarth = family switch
        {
            PlanetFamily.GasGiant => Math.Min(12.5, 7.3 * Math.Pow(massEarth / 55, .18)) * random.Range(.93, 1.08),
            PlanetFamily.IceGiant => 2.9 * Math.Pow(massEarth / 9, .29) * random.Range(.92, 1.10),
            _ => Math.Pow(massEarth, .27) * (beyondFrost ? random.Range(1.03, 1.19) : random.Range(.93, 1.04))
        };
        double coreDensity = random.Range(6600, 9400) * Math.Pow(massEarth, .08);
        if (beyondFrost) coreDensity *= .80;
        double volatiles = family switch
        {
            PlanetFamily.GasGiant => random.Range(.80, .97),
            PlanetFamily.IceGiant => random.Range(.55, .84),
            _ => beyondFrost ? random.Range(.07, .39) :
                random.LogRange(.0001, .09) * Math.Min(1, axisAu / zones.HabitableInnerAu)
        };
        var orbit = Orbit(null, axisAu * AstronomicalUnitMetres, star.MassSolar * SolarMassKg, massEarth * EarthMassKg,
            MaximumPlanetEccentricity, .035, ref random);
        return MakeBody(new(systemSeed, id), seed, family, orbit, axisAu, massEarth * EarthMassKg,
            radiusEarth * EarthRadiusMetres, coreDensity, volatiles, star, star.MassSolar * SolarMassKg, ref random);
    }

    private static Span<PlanetGenerationParams> Migrate(Span<PlanetGenerationParams> planets, StarProperties star,
        ThermalZones zones, ref SplitMix64 disk)
    {
        if (disk.Unit() >= .025) return planets;
        for (int i = 0; i < planets.Length; i++)
        {
            var giant = planets[i];
            if (giant.Family != PlanetFamily.GasGiant) continue;
            double starMass = star.MassSolar * SolarMassKg;
            double radius = giant.RadiusMetres * disk.Range(1.04, 1.18);
            double rocheLimit = 2.44 * radius * Math.Cbrt(starMass / giant.MassKg);
            double inner = Math.Max(zones.SublimationRadiusAu * AstronomicalUnitMetres, rocheLimit) * 1.08;
            double outer = Math.Pow(278.3 * Math.Pow(.9, .25) / 1000, 2) *
                Math.Sqrt(star.LuminositySolar) * AstronomicalUnitMetres;
            if (inner >= outer) continue;
            var orbit = Orbit(null, disk.Range(inner, outer), starMass, giant.MassKg, .018, .035, ref disk);
            planets[i] = MakeBody(giant.Id, giant.Seed, giant.Family, orbit, giant.FormationDistanceAu,
                giant.MassKg, radius, giant.CoreDensityKgPerCubicMetre, giant.VolatileMassFraction,
                star, starMass, ref disk, migrated: true);
            // The migration sweeps the inner formation slots. Outer bodies keep their IDs and initial orbits.
            return planets[i..];
        }
        return planets;
    }

    private static void GenerateMoons(PlanetGenerationParams planet, StarProperties star,
        ImmutableArray<PlanetGenerationParams>.Builder moons)
    {
        if (planet.IsHotJupiter) return;
        var random = new SplitMix64(Noise.Mix(planet.Seed ^ 0x3c6ef372fe94f82bUL));
        bool giant = planet.Family is PlanetFamily.GasGiant or PlanetFamily.IceGiant;
        int count = giant ? (int)random.Range(1, 7) : random.Unit() < .27 ? 1 : 0;
        double hill = planet.Orbit.PeriapsisMetres * Math.Cbrt(planet.MassKg / (3 * star.MassSolar * SolarMassKg));
        double axis = planet.RadiusMetres * random.Range(6, 8);
        for (int i = 0; i < count && axis < .30 * hill; i++, axis *= random.Range(1.9, 2.6))
        {
            uint id = (planet.Id.Body << 8) | ((uint)i + 1);
            ulong seed = Noise.Mix(planet.Seed ^ id ^ 0xa54ff53a5f1d36f1UL);
            var bodyRandom = new SplitMix64(seed);
            double mass = giant ? Math.Min(.055 * EarthMassKg, planet.MassKg * bodyRandom.LogRange(.000001, .00024))
                : planet.MassKg * bodyRandom.LogRange(.0005, .018);
            double ice = planet.EquilibriumTemperatureKelvin < 175 ? bodyRandom.Range(.08, .48) : bodyRandom.Range(.0001, .018);
            double density = 3500 - 3600 * ice;
            double radius = Math.Cbrt(mass / (4d / 3 * Math.PI * density));
            double roche = 2.44 * radius * Math.Cbrt(planet.MassKg / mass);
            if (axis * .975 <= Math.Max(roche, planet.RadiusMetres + radius)) continue;
            var orbit = Orbit(planet.Id.Body, axis, planet.MassKg, mass, .025, .065, ref bodyRandom);
            moons.Add(MakeBody(new(planet.Id.System, id), seed, PlanetFamily.Rocky, orbit, planet.FormationDistanceAu,
                mass, radius, density * 1.45, ice, star, planet.MassKg, ref bodyRandom,
                stellarDistanceAu: planet.Orbit.SemiMajorAxisAu));
        }
    }

    private static ImmutableArray<AsteroidBelt> GenerateBelts(ReadOnlySpan<PlanetGenerationParams> planets, ulong seed,
        StarProperties star, ThermalZones zones)
    {
        var belts = ImmutableArray.CreateBuilder<AsteroidBelt>(2);
        double starMass = star.MassSolar * SolarMassKg;
        for (int i = 0; i < planets.Length && belts.Count < 2; i++)
        {
            ref readonly var left = ref planets[i];
            uint id = left.Id.Body;
            ulong beltSeed = Noise.Mix(seed ^ id ^ 0x510e527fade682d1UL);
            var random = new SplitMix64(beltSeed);
            bool outer = i == planets.Length - 1;
            if (random.Unit() >= (outer ? .55 : .21)) continue;
            double inner = (left.Orbit.ApoapsisMetres + 3 * HillRadius(left)) / AstronomicalUnitMetres;
            double edge = left.Orbit.SemiMajorAxisAu * 1.85;
            if (!outer)
            {
                ref readonly var right = ref planets[i + 1];
                edge = (right.Orbit.PeriapsisMetres - 3 * HillRadius(right)) / AstronomicalUnitMetres;
            }
            if (edge < inner * 1.10) continue;
            // Keep each annulus on one side of the ice condensation boundary.
            if (inner < zones.FrostLineAu && edge > zones.FrostLineAu)
            {
                if (zones.FrostLineAu / inner > edge / zones.FrostLineAu) edge = zones.FrostLineAu;
                else inner = zones.FrostLineAu;
            }
            double width = edge - inner;
            var composition = inner >= zones.FrostLineAu ? BeltComposition.IceRich : BeltComposition.Rocky;
            double mass = EarthMassKg * random.LogRange(.00005, composition == BeltComposition.IceRich ? .14 : .009) *
                Math.Pow(10, star.MetallicityFeH);
            belts.Add(new(id, beltSeed, inner + .12 * width, edge - .12 * width, mass, composition));
        }
        return belts.ToImmutable();

        double HillRadius(in PlanetGenerationParams body) =>
            body.Orbit.SemiMajorAxisMetres * Math.Cbrt(body.MassKg / (3 * starMass));
    }

    private static PlanetGenerationParams MakeBody(PlanetId id, ulong seed, PlanetFamily family, KeplerianOrbit orbit,
        double formationAu, double mass, double radius, double coreDensity, double volatiles,
        StarProperties star, double parentMass, ref SplitMix64 random, bool migrated = false, double? stellarDistanceAu = null)
    {
        bool giant = family is PlanetFamily.GasGiant or PlanetFamily.IceGiant;
        double albedo = migrated ? .10 : giant ? random.Range(.26, .54) : random.Range(.10, .40);
        double temperature = 278.3 * Math.Pow(star.LuminositySolar * (1 - albedo), .25) /
            Math.Sqrt(stellarDistanceAu ?? orbit.SemiMajorAxisAu);
        double escapeSpeed = Math.Sqrt(2 * GravitationalConstant * mass / radius);
        double retention = escapeSpeed / Math.Sqrt(3 * 8.314462618 * temperature / .028);
        if (!giant && temperature >= 245 && retention < 9 && volatiles < .004) volatiles = 0;
        bool hasAir = giant || retention > 6 && volatiles > .001;
        var type = family switch
        {
            PlanetFamily.GasGiant => migrated ? PlanetClass.HotJupiter : PlanetClass.GasGiant,
            PlanetFamily.IceGiant => PlanetClass.IceGiant,
            _ when temperature > 470 && hasAir && volatiles > .01 => PlanetClass.SteamWorld,
            _ when temperature < 225 && volatiles > .025 => PlanetClass.Ice,
            _ when !hasAir => PlanetClass.Airless,
            _ when temperature is >= 250 and <= 300 && volatiles > .018 =>
                volatiles > .045 ? PlanetClass.Ocean : PlanetClass.Terran,
            _ when temperature > 300 || volatiles < .008 => PlanetClass.Desert,
            _ => PlanetClass.Rocky
        };
        var kind = giant ? AtmosphereKind.HydrogenHelium : !hasAir ? AtmosphereKind.None :
            type == PlanetClass.SteamWorld ? AtmosphereKind.Steam : AtmosphereKind.Secondary;
        double gravity = GravitationalConstant * mass / (radius * radius);
        double secondaryWarming = type is PlanetClass.Ocean or PlanetClass.Terran ? 30 : temperature * Math.Min(.18, 4 * volatiles);
        var air = kind switch
        {
            AtmosphereKind.None => default,
            AtmosphereKind.HydrogenHelium => new BodyAtmosphere(kind, 100_000, temperature * 1.12),
            AtmosphereKind.Steam => new BodyAtmosphere(kind, Math.Clamp(4e6 * volatiles * gravity / 9.81, 120_000, 9e6),
                temperature + 130),
            _ => new BodyAtmosphere(kind, Math.Clamp(3e6 * volatiles * gravity / 9.81, 25, 300_000),
                temperature + secondaryWarming)
        };
        double rotation = 3600 * random.LogRange(giant ? 7 : 9, giant ? 22 : 70);
        // Constant-Q order-of-magnitude despinning time, with the parent as the tide raiser.
        double tidalQ = giant ? 1e5 : 70;
        double loveNumber = giant ? .48 : .30;
        double lockSeconds = (Math.Tau / rotation) * (.33 * mass * radius * radius) * tidalQ *
            Math.Pow(orbit.SemiMajorAxisMetres, 6) /
            (3 * GravitationalConstant * parentMass * parentMass * loveNumber * Math.Pow(radius, 5));
        bool locked = lockSeconds <= star.AgeGyr * SecondsPerGyr;
        return new(id, seed, family, type, orbit, formationAu, mass, radius, coreDensity, temperature,
            albedo, air, volatiles, locked, locked ? orbit.PeriodSeconds : rotation)
        {
            SystemAgeGyr = star.AgeGyr,
            TideRaiserMassKg = parentMass
        };
    }

    private static KeplerianOrbit Orbit(uint? parentBody, double axis, double parentMass, double mass,
        double maxEccentricity, double maxInclination, ref SplitMix64 random) =>
        new(parentBody, axis, maxEccentricity * Math.Pow(random.Unit(), 2),
            Math.Tau * Math.Sqrt(axis * axis * axis / (GravitationalConstant * (parentMass + mass))),
            random.Range(0, maxInclination), random.Range(0, Math.Tau), random.Range(0, Math.Tau), random.Range(0, Math.Tau));

    private struct SplitMix64(ulong seed)
    {
        private ulong _state = seed;

        public double Unit()
        {
            _state = unchecked(_state + 0x9e3779b97f4a7c15UL);
            return (Noise.Mix(_state) >> 11) * (1.0 / (1UL << 53));
        }

        public double Range(double min, double max) => min + (max - min) * Unit();
        public double LogRange(double min, double max) => min * Math.Pow(max / min, Unit());
    }
}
