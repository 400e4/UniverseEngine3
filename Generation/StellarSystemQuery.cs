namespace Universe.Generation;

public readonly record struct StellarSystemFilter(SpectralClass? SpectralClass = null, PlanetFamily? PlanetFamily = null,
    double? MinimumMetallicity = null, double? MaximumMetallicity = null, int MinimumPlanets = 0, int MinimumMoons = 0,
    bool RequireBelt = false, bool RequireHabitableOrbit = false, bool RequireHotJupiter = false,
    bool RequireAtmosphere = false, bool RequireTidallyLocked = false)
{
    public bool Matches(StellarSystem system)
    {
        var star = system.Star;
        if (SpectralClass.HasValue && star.SpectralClass != SpectralClass ||
            star.MetallicityFeH < MinimumMetallicity || star.MetallicityFeH > MaximumMetallicity ||
            system.Planets.Length < MinimumPlanets || system.Moons.Length < MinimumMoons ||
            RequireBelt && system.Belts.IsEmpty)
            return false;

        if (!PlanetFamily.HasValue && !RequireHabitableOrbit && !RequireHotJupiter &&
            !RequireAtmosphere && !RequireTidallyLocked)
            return true;

        // Planet-level filters must all describe the same planet.
        foreach (var planet in system.Planets)
            if ((!PlanetFamily.HasValue || planet.Family == PlanetFamily) &&
                (!RequireHabitableOrbit || system.Zones.ContainsHabitableOrbit(planet.Orbit)) &&
                (!RequireHotJupiter || planet.IsHotJupiter) &&
                (!RequireAtmosphere || planet.Atmosphere.IsPresent) &&
                (!RequireTidallyLocked || planet.TidallyLocked))
                return true;
        return false;
    }

    internal void Validate()
    {
        if (MinimumPlanets < 0 || MinimumMoons < 0)
            throw new ArgumentException("Minimum body counts must be nonnegative.");
        if (MinimumMetallicity is double min && (!double.IsFinite(min) || min is < -1 or > .5) ||
            MaximumMetallicity is double max && (!double.IsFinite(max) || max is < -1 or > .5) ||
            MinimumMetallicity > MaximumMetallicity)
            throw new ArgumentException("Use an increasing metallicity range within [-1, 0.5].");
    }
}

public static class StellarSystemQuery
{
    // Galaxy generation can pass occupied coordinates in its own traversal order.
    public static IEnumerable<StellarSystem> Search(IEnumerable<GalacticCoordinates> candidates, ulong galaxySeed,
        StellarSystemFilter filter, int maxResults, Func<StellarSystem, bool>? predicate = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxResults);
        filter.Validate();
        return Find();

        IEnumerable<StellarSystem> Find()
        {
            int matches = 0;
            foreach (var coordinates in candidates)
            {
                var system = StellarSystemGenerator.Generate(new(coordinates, galaxySeed));
                if (!filter.Matches(system) || predicate?.Invoke(system) == false) continue;
                yield return system;
                if (++matches == maxResults) yield break;
            }
        }
    }

    public static IEnumerable<GalacticCoordinates> AlongX(GalacticCoordinates start, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        if (start.X > long.MaxValue - (count - 1L))
            throw new ArgumentOutOfRangeException(nameof(count), "Scan exceeds the coordinate range.");
        return Enumerate();

        IEnumerable<GalacticCoordinates> Enumerate()
        {
            for (int offset = 0; offset < count; offset++)
                yield return start with { X = start.X + offset };
        }
    }
}
