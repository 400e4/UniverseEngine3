using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Universe.Generation;

internal static class SystemCommands
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static GalacticCoordinates ParseCoordinates(string value) =>
        GalacticCoordinates.TryParse(value, out var coordinates) ? coordinates :
            throw new ArgumentException("Expected coordinates as X,Y,Z with signed 64-bit integer components.");

    public static void PrintHelp()
    {
        Console.WriteLine("Open a generated world: --system X,Y,Z [--galaxy-seed N] [--body ID] [--system-preview]");
        Console.WriteLine("Free flight: --system X,Y,Z [--body ID] [--destination ID|star|belt:ID] [--aim-at ID|star]");
        Console.WriteLine("Inspect: system inspect X,Y,Z [--galaxy-seed N] [--json]");
        Console.WriteLine("Search along +X: system query X,Y,Z [--scan N] [--limit N] [--galaxy-seed N] [--json]");
        Console.WriteLine("  Filters: --spectral O|B|A|F|G|K|M --family Rocky|SuperEarth|GasGiant|IceGiant");
        Console.WriteLine("           --min-feh N --max-feh N --min-planets N --min-moons N --belt");
        Console.WriteLine("           --habitable-orbit --hot-jupiter --atmosphere --tidally-locked");
    }

    public static void Run(string[] args)
    {
        if (args.Length == 2 && args[1] is "--help" or "-h") { PrintHelp(); return; }
        if (args.Length < 3 || args[1] is not ("inspect" or "query"))
            throw new ArgumentException("Use system inspect or system query with coordinates X,Y,Z.");
        bool inspect = args[1] == "inspect";
        var origin = ParseCoordinates(args[2]);
        ulong galaxy = 0;
        bool json = false;
        int scan = 2048, limit = 10;
        var filter = new StellarSystemFilter();
        for (int i = 3; i < args.Length; i++)
        {
            string flag = args[i];
            string Value() => ++i < args.Length ? args[i] : throw new ArgumentException($"Missing value for {flag}.");
            switch (flag)
            {
                case "--galaxy-seed": galaxy = ulong.Parse(Value(), CultureInfo.InvariantCulture); break;
                case "--json": json = true; break;
                case "--scan" when !inspect: scan = int.Parse(Value(), CultureInfo.InvariantCulture); break;
                case "--limit" when !inspect: limit = int.Parse(Value(), CultureInfo.InvariantCulture); break;
                case "--spectral" when !inspect: filter = filter with { SpectralClass = ParseEnum<SpectralClass>(Value()) }; break;
                case "--family" when !inspect: filter = filter with { PlanetFamily = ParseEnum<PlanetFamily>(Value()) }; break;
                case "--min-feh" when !inspect: filter = filter with { MinimumMetallicity = ParseDouble(Value()) }; break;
                case "--max-feh" when !inspect: filter = filter with { MaximumMetallicity = ParseDouble(Value()) }; break;
                case "--min-planets" when !inspect: filter = filter with { MinimumPlanets = int.Parse(Value(), CultureInfo.InvariantCulture) }; break;
                case "--min-moons" when !inspect: filter = filter with { MinimumMoons = int.Parse(Value(), CultureInfo.InvariantCulture) }; break;
                case "--belt" when !inspect: filter = filter with { RequireBelt = true }; break;
                case "--habitable-orbit" when !inspect: filter = filter with { RequireHabitableOrbit = true }; break;
                case "--hot-jupiter" when !inspect: filter = filter with { RequireHotJupiter = true }; break;
                case "--atmosphere" when !inspect: filter = filter with { RequireAtmosphere = true }; break;
                case "--tidally-locked" when !inspect: filter = filter with { RequireTidallyLocked = true }; break;
                default: throw new ArgumentException($"Unexpected option '{flag}'. Use system --help.");
            }
        }

        if (inspect)
        {
            var system = StellarSystemGenerator.Generate(new(origin, galaxy));
            if (json) Console.WriteLine(JsonSerializer.Serialize(system, Json));
            else PrintSystem(system);
            return;
        }

        var results = StellarSystemQuery.Search(StellarSystemQuery.AlongX(origin, scan), galaxy, filter, limit);
        if (json) Console.WriteLine(JsonSerializer.Serialize(results, Json));
        else
        {
            int matches = 0;
            foreach (var system in results)
            {
                Console.WriteLine(FormattableString.Invariant($"{system.Location.Coordinates}  {system.Star.SpectralClass}  [Fe/H] {system.Star.MetallicityFeH:+0.00;-0.00;0.00}  {system.Planets.Length} planets  {system.Moons.Length} moons  {system.Belts.Length} belts  seed {system.Seed}"));
                matches++;
            }
            Console.WriteLine(matches == limit ? $"{matches} matches (limit reached)." : $"{matches} matches across {scan} coordinates.");
        }
    }

    private static T ParseEnum<T>(string value) where T : struct, Enum =>
        Enum.TryParse<T>(value, true, out var parsed) && Enum.IsDefined(parsed) ? parsed :
            throw new ArgumentException($"Unknown {typeof(T).Name} '{value}'.");

    private static double ParseDouble(string value) => double.Parse(value, CultureInfo.InvariantCulture);

    private static void PrintSystem(StellarSystem system)
    {
        var star = system.Star;
        var zones = system.Zones;
        Console.WriteLine(FormattableString.Invariant($"System {system.Location.Coordinates}  galaxy {system.Location.GalaxySeed}  seed {system.Seed}  generator v{system.GeneratorVersion}"));
        Console.WriteLine(FormattableString.Invariant($"Star {star.SpectralClass}  {star.MassSolar:G4} solar masses  {star.LuminositySolar:G4} solar luminosities  {star.TemperatureKelvin:F0} K  [Fe/H] {star.MetallicityFeH:+0.00;-0.00;0.00}  {star.AgeGyr:G3} Gyr"));
        Console.WriteLine(FormattableString.Invariant($"Sublimation {zones.SublimationRadiusAu:G4} AU  habitable zone {zones.HabitableInnerAu:G4}–{zones.HabitableOuterAu:G4} AU  frost line {zones.FrostLineAu:G4} AU  formation spacing {system.FormationSpacing:F3}"));
        foreach (var planet in system.Planets)
        {
            PrintBody(planet);
            foreach (var moon in system.Moons)
                if (moon.Orbit.ParentBody == planet.Id.Body) PrintBody(moon);
        }
        foreach (var belt in system.Belts)
            Console.WriteLine(FormattableString.Invariant($"Belt {belt.Id}  {belt.Composition}  {belt.InnerRadiusAu:G4}–{belt.OuterRadiusAu:G4} AU  {belt.MassKg:G4} kg  seed {belt.Seed}"));
    }

    private static void PrintBody(in PlanetGenerationParams body)
    {
        var orbit = body.Orbit;
        string name = body.IsMoon ? $"  Moon {body.Id.Body}" : $"Planet {body.Id.Body}";
        string distance = body.IsMoon ? FormattableString.Invariant($"{orbit.SemiMajorAxisMetres / 1000:G4} km") :
            FormattableString.Invariant($"{orbit.SemiMajorAxisAu:G4} AU");
        string migrated = body.IsHotJupiter ? FormattableString.Invariant($"  formed at {body.FormationDistanceAu:G4} AU") : "";
        Console.WriteLine(FormattableString.Invariant($"{name}  {body.Family}/{body.SurfaceClass}  {distance}  period {orbit.PeriodSeconds / 86400:G4} d  e {orbit.Eccentricity:F3}{migrated}"));
        Console.WriteLine(FormattableString.Invariant($"  {body.MassEarth:G4} Earth masses  {body.RadiusMetres / 1000:G4} km radius  {body.Gravity:G4} m/s²  core {body.CoreDensityKgPerCubicMetre:G4} kg/m³  equilibrium {body.EquilibriumTemperatureKelvin:F0} K"));
        Console.WriteLine(FormattableString.Invariant($"  air {body.Atmosphere.Kind} ({body.Atmosphere.ReferencePressurePascals:G4} Pa)  volatiles {body.VolatileMassFraction:P2}  rotation {body.RotationPeriodSeconds / 3600:G4} h{(body.TidallyLocked ? " (locked)" : "")}"));
    }
}
