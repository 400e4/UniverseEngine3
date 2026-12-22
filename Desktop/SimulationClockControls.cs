using ImGuiNET;

internal static class SimulationClockControls
{
    public static void Draw(SimulationClock clock)
    {
        ImGui.TextDisabled($"Orbital time  {clock.Seconds / 86400:N3} days");
        if (ImGui.Button(clock.Paused ? "Resume universe" : "Pause universe"))
            clock.SetPaused(!clock.Paused);
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##SimulationRate", clock.RateLabel))
        {
            for (int i = 0; i < clock.RateCount; i++)
                if (ImGui.Selectable(clock.RateLabelAt(i), clock.RateIndex == i)) clock.SetRate(i);
            ImGui.EndCombo();
        }
    }
}
