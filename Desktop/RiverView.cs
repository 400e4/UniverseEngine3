using Universe.Generation;
using Universe.Rendering;

internal readonly record struct RiverView(Double3 Bank, Double3 River, double Altitude, SurfaceLiquid Species)
{
    public OrbitView Orbit() => new(Bank, Altitude);
    public OrbitView Orbit(Planet planet, double? clearance) =>
        new(Bank, clearance is double distance ? planet.Height(Bank) + distance : Altitude);

    public (Double3 Point, PlanetCamera Camera) MiningView(Planet planet, double clearance)
    {
        var bank = Bank;
        var river = River;
        for (int i = 0; i < 20; i++)
        {
            var middle = (bank + river).Unit;
            var bottom = planet.Surface(middle);
            if (planet.LiquidAt(middle) is { Radius: var level } && bottom.Length < level - .35)
                river = middle;
            else bank = middle;
        }
        var target = planet.Surface(river);
        var towardRiver = (River - Bank).Unit;
        var along = Double3.Cross(river, towardRiver).Unit;
        var eye = planet.Surface(target - towardRiver * 3 - along * 7) + river * clearance;
        var look = (target + towardRiver * 7 + along * 18 - eye).Unit;
        return (target, new(eye, look, river, false, 0));
    }

    public static RiverView? Find(Planet planet, Double3 from)
    {
        if (planet.Hydrology is not { } hydrology) return null;
        var origin = from.Unit;
        RiverView? best = null;
        double nearest = double.PositiveInfinity;
        var offsets = new[] { 1.3, 1.9, 2.7, 3.5 };
        foreach (var reach in hydrology.Reaches)
        {
            // Check the closest part of a reach as well as fixed samples for winding runs.
            var axis = reach.End - reach.Start;
            double closest = Math.Clamp(Double3.Dot(origin - reach.Start, axis) / axis.LengthSquared, .08, .92);
            for (int sample = 0; sample < 6; sample++)
            {
                double t = sample == 0 ? closest : sample / 6d;
                var center = reach.Center(t);
                double distance = (center - origin).LengthSquared;
                if (distance >= nearest || planet.LiquidAt(center) is not { Landform: LiquidLandform.River or LiquidLandform.Cascade } liquid ||
                    liquid.Radius <= planet.Radius + planet.Height(center)) continue;
                double width = reach.HalfWidth(t);
                var bank = FindBank(center, reach.Across, width);
                if (bank is not { } landing) continue;

                double gap = (landing - center).Length * planet.Radius;
                double altitude = planet.Height(landing) + Math.Max(220, gap * 4.5);
                best = new(landing, center, altitude, liquid.Species);
                nearest = distance;
            }
        }
        return best;

        Double3? FindBank(Double3 center, Double3 across, double width)
        {
            Double3? result = null;
            double bestGrade = double.PositiveInfinity;
            for (int shore = -1; shore <= 1; shore += 2)
            foreach (double scale in offsets)
            {
                var up = (center + across * (shore * scale * width)).Unit;
                double height = planet.Height(up);
                if (planet.LiquidAt(up) is { Radius: var liquid } && liquid >= planet.Radius + height - 2) continue;
                var side = Double3.Cross(up, across).Unit;
                double grade = Math.Max(Math.Abs(HeightAt(across) - HeightAt(-across)),
                    Math.Abs(HeightAt(side) - HeightAt(-side))) / 6;
                // Prefer walkable ground and, within that class, a bank that is closer to the water.
                double score = Math.Max(0, grade - .30) + .045 * scale;
                if (score >= bestGrade) continue;
                result = up;
                bestGrade = score;

                double HeightAt(Double3 direction) =>
                    planet.Height((up + direction * (3 / planet.Radius)).Unit);
            }
            return result;
        }
    }
}
