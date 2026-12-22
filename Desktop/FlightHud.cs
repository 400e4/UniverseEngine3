using System.Numerics;
using ImGuiNET;
using Universe.Generation;

internal static class FlightHud
{
    public static bool Draw(SystemFlight flight, SimulationClock clock, bool panel)
    {
        var target = flight.Scene.Targets[flight.Target];
        var screen = ImGui.GetIO().DisplaySize;
        var draw = ImGui.GetForegroundDrawList();
        const uint text = 0xfff0eadc, muted = 0xffc1b7a0;
        draw.AddText(new(22, 19), text, $"System {flight.Scene.System.Location.Coordinates}  /  Flight");
        draw.AddText(new(22, 42), muted, $"{Status()}  ·  {target.Label}  ·  {Distance(flight.Distance)}");
        string speed = flight.Speed < 1000 ? $"{flight.Speed:N1} m/s" : $"{flight.Speed / 1000:N1} km/s";
        draw.AddText(new(22, 65), muted, flight.Altitude is double altitude ? $"{speed}  /  {Distance(altitude)} above surface" : speed);
        draw.AddText(new(22, 88), muted, flight.LandingNotice ?? (flight.Landed ? "Landed  ·  Press F to exit ship" :
            flight.LandingRequested ? "Landing  ·  Press E or Space to take off" :
            "L  Land within 1 km  ·  F exit when landed"));
        draw.AddText(new(22, screen.Y - 35), text,
            "WASD  Fly    E/Q  Lift/descend    L  Land    F  Exit/board    Shift  Boost    B  Brake    G  Guide    F1  Flight controls");
        if (!panel) return false;

        float width = Math.Min(350, screen.X - 24);
        ImGui.SetNextWindowPos(new(screen.X - width - 12, 22));
        ImGui.SetNextWindowSize(new(width, 0));
        bool launch = false;
        if (ImGui.Begin("Flight controls", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings))
        {
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##FlightTarget", target.Label))
            {
                var targets = flight.Scene.Targets;
                for (int i = 0; i < targets.Length; i++)
                    if (ImGui.Selectable($"{targets[i].Label}##{i}", i == flight.Target)) flight.Choose(i, false);
                ImGui.EndCombo();
            }
            if (ImGui.Button(flight.Guiding ? "Cancel guidance" : "Engage guidance"))
            {
                launch = !flight.Guiding;
                flight.Choose(flight.Target, launch);
            }
            ImGui.SameLine();
            if (ImGui.Button("Resume flight")) launch = true;
            ImGui.Separator();
            SimulationClockControls.Draw(clock);
        }
        ImGui.End();
        return launch;

        string Status() => flight.GroundContact ? "Surface contact" : flight.Arrived ? "Arrived" : flight.Guiding ? "Guided flight" : "Manual flight";
    }

    private static string Distance(double metres) => metres >= .01 * StellarUnits.AstronomicalUnitMetres
        ? $"{metres / StellarUnits.AstronomicalUnitMetres:G4} AU" : metres >= 1000 ? $"{metres / 1000:N0} km" : $"{metres:N1} m";
}
