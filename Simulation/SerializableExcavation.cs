namespace Universe.Simulation;

// Keep the original field names and defaults so existing world-session JSON remains readable.
public readonly record struct SerializableExcavation(double X, double Y, double Z, double Radius, int Revision,
    TerrainOperation Operation = TerrainOperation.Excavate, double? EndX = null, double? EndY = null,
    double? EndZ = null);
