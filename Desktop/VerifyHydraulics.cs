using System.Diagnostics;
using Universe.Generation;
using Universe.Simulation;

internal static partial class Verify
{
    public static void RunHydrology()
    {
        foreach (var (radius, gravity) in new[] { (180.0, 1.62), (6_371_000.0, 9.81) })
            VerifyOceanCavity(radius, gravity);
    }

    private static void VerifyOceanCavity(double radius, double gravity)
    {
        var up = new Double3(1, .07, 1).Unit;
        var planet = OceanFixture(radius, gravity, up);
        var terrain = new TerrainState(planet);
        var hydro = terrain.Hydraulics;
        var bed = planet.Surface(up);
        var cavity = bed - up * 6.5;
        var cavityId = LiquidCellId.At(cavity);
        var time = Stopwatch.StartNew();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        terrain.Edit(TerrainOperation.Excavate, cavity, 2.4);
        hydro.Advance(2);
        Require(hydro.Connectivity(cavityId) is { Cells: > 1, ReservoirConnected: false } &&
            CavityVolume() == 0 && !hydro.Active, "isolated below-sea cave stays dry and sleeps");

        terrain.Edit(TerrainOperation.Excavate, bed - up * 5.5, 1.3, bed + up * 1.7);
        Require(CavityVolume() == 0 && hydro.Connectivity(cavityId).ReservoirConnected,
            "tunnel connects the cave without instant flooding");
        double after = 0;
        int steps = 0;
        while (after < .3 && steps < 600)
        {
            hydro.Advance(HydraulicState.FixedStep);
            steps++;
            if (steps % 10 == 0) after = CavityVolume();
        }
        Require(after >= .3 && after < 16, $"connected cave gradually receives water ({after:G4} m³ after {steps} steps)");
        Require(hydro.Save().Reservoirs.Any(item => item.Transferred > .1 && item.Reservoir.Landform == LiquidLandform.Sea),
            "ocean debit is recorded for inflow");

        var plug = bed - up * 2.7;
        var beforePlug = hydro.Inspect();
        terrain.Edit(TerrainOperation.Deposit, plug, 1.8);
        var plugged = hydro.Inspect();
        Require(!hydro.Connectivity(cavityId).ReservoirConnected, "deposited dam closes the shaft");
        Require(plugged.LiquidVolume + plugged.DisplacedVolume >=
            beforePlug.LiquidVolume + beforePlug.DisplacedVolume - 1e-8, "depositing solid conserves displaced volume");
        hydro.Advance(2);
        Require(CavityVolume() >= after * .45, "closing the tunnel preserves trapped liquid");

        terrain.Edit(TerrainOperation.Excavate, plug, 1.35);
        Require(hydro.Connectivity(cavityId).ReservoirConnected, "removing the dam reopens the shaft");
        var prior = CavityVolume();
        hydro.Advance(3);
        Require(CavityVolume() > prior, "water resumes flowing after dam removal");
        var report = hydro.Inspect();
        Require(Math.Abs(report.ConservationError) < 1e-8, $"conservative grid ledger ({report.ConservationError:G4} m³)");
        Console.WriteLine(FormattableString.Invariant(
            $"Ocean cave R={radius:G} m, g={gravity:G}: {after:F3} m³ after {steps * HydraulicState.FixedStep:F2} s, settled test {CavityVolume():F3} m³, error {report.ConservationError:G4} m³."));
        Console.WriteLine(FormattableString.Invariant(
            $"Hydraulic grid: {report.Cells} cells, {report.FaceApertures} portals, {report.Awake} awake, {report.EstimatedStateBytes / 1024.0:F0} KiB estimated; last step {report.StepMilliseconds:F2} ms, {time.Elapsed.TotalMilliseconds:F0} ms scenario, {(GC.GetAllocatedBytesForCurrentThread() - allocated) / 1048576.0:F1} MiB allocated."));

        double CavityVolume() => hydro.Save().Cells.Where(cell => (cell.Id.Center - cavity).Length < 2.1).Sum(cell => cell.Volume);
    }

    internal static Planet OceanFixture(double radius, double gravity, Double3 up)
    {
        var profile = PlanetProfile.For(PlanetClass.Ocean) with { Caves = false, Relief = .15, SparseIslands = false };
        var ground = new Planet(new(1, 0), 73, radius, profile, gravity, PlanetClass.Ocean,
            terrainVersion: Planet.LegacyTerrainVersion);
        profile = profile with { SeaLevel = (ground.Height(up) + 3) / ground.Relief };
        return new(new(1, 0), 73, radius, profile, gravity, PlanetClass.Ocean,
            terrainVersion: Planet.LegacyTerrainVersion);
    }
}
