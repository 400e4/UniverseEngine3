using System.Numerics;
using Universe.Generation;

namespace Universe.Rendering;

public readonly record struct CelestialObject(Double3 Center, double Radius, Vector3 Color, Double3 ToStar,
    bool Luminous, bool Banded, float Seed, double Rotation = 0, bool HasAtmosphere = false);

public readonly record struct CelestialView(ReadOnlyMemory<CelestialObject> Objects, float TerrainWeight = 1);
