using Universe.Generation;
using Universe.Rendering;
using Universe.Simulation;

internal enum HydrologyStage { Sealed, Open, Trapped, Reopened, Deposited }

internal sealed record HydrologyScene(TerrainState Terrain, Double3 Cavity, Double3 Up)
{
    public static HydrologyScene Create(HydrologyStage stage, double radius, double gravity)
    {
        var up = new Double3(1, .07, 1).Unit;
        var planet = OceanFixture(radius, gravity, up);
        var terrain = new TerrainState(planet);
        var bed = planet.Surface(up);
        var cavity = bed - up * 6.5;
        terrain.Edit(TerrainOperation.Excavate, cavity, 2.4);
        if (stage == HydrologyStage.Sealed) return new(terrain, cavity, up);

        terrain.Edit(TerrainOperation.Excavate, bed - up * 5.5, 1.3, bed + up * 1.7);
        terrain.AdvanceLiquid(4);
        if (stage == HydrologyStage.Open) return new(terrain, cavity, up);

        var plug = bed - up * 2.7;
        terrain.Edit(TerrainOperation.Deposit, plug, 1.8);
        terrain.AdvanceLiquid(2);
        if (stage == HydrologyStage.Trapped) return new(terrain, cavity, up);

        terrain.Edit(TerrainOperation.Excavate, plug, 1.35);
        terrain.AdvanceLiquid(3);
        if (stage == HydrologyStage.Deposited)
        {
            var wet = terrain.Hydraulics.Save().Cells.Where(cell => (cell.Id.Center - cavity).Length < 1.8)
                .MaxBy(cell => cell.Volume);
            terrain.Edit(TerrainOperation.Deposit, wet.Id.Center, .8);
        }
        return new(terrain, cavity, up);
    }

    public PlanetCamera Camera(double? orbitalAltitude)
    {
        var across = Double3.Cross(Up, Double3.YAxis).Unit;
        if (orbitalAltitude is double height)
        {
            var orbitalEye = Up * (Terrain.Planet.Radius + height) + across * Math.Min(6, height * .14);
            return new(orbitalEye, (Cavity - orbitalEye).Unit, across, true, 0);
        }
        var eye = Cavity + Up * .95 - across * 1.42;
        return new(eye, (Cavity - Up * .8 - eye + across * 1.1).Unit, Up, false, 0);
    }

    public static Planet OceanFixture(double radius, double gravity, Double3 up)
    {
        var profile = PlanetProfile.For(PlanetClass.Ocean) with { Caves = false, Relief = .15, SparseIslands = false };
        var ground = new Planet(new(1, 0), 73, radius, profile, gravity, PlanetClass.Ocean,
            terrainVersion: Planet.LegacyTerrainVersion);
        profile = profile with { SeaLevel = (ground.Height(up) + 3) / ground.Relief };
        return new(new(1, 0), 73, radius, profile, gravity, PlanetClass.Ocean,
            terrainVersion: Planet.LegacyTerrainVersion);
    }
}
