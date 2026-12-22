# Geomorphology v5

This document records the v5 terrain baseline. See the [v6 notes](HYDROLOGY.md) for regional spill levels, inland liquids and refined landforms.

Terrain v5 extends the seeded heightfield for solid planets above an 8,192 m radius. Its regional contribution ramps up through 65,536 m. The original heightfield still supplies continental variation, the walking-scale field, and the basis for caves and excavation. Ocean presets retain their sparse-island envelope. The terrain mesh and collision both evaluate the same CPU field in double-precision planet-local coordinates. Vulkan draws the generated triangles using camera-relative coordinates.

## Planetary inputs and geological proxies

System bodies use the generated stellar age as their age, the existing equilibrium and atmosphere temperatures, body gravity, core density, rotation, tidal lock status and bulk volatile fraction. The equilibrium temperature already incorporates the host luminosity, orbital distance and albedo. The stellar generator passes the mass of the tide raiser to the surface generator. The latter estimates eccentricity-driven dissipation from the orbital elements with a fixed effective Love-number-to-quality-factor ratio of 0.001. This is an activity proxy. Standalone presets use a seeded age and class-dependent inventory and core density.

Cooling, volatile inventory and tidal heating select a crust regime and activity level. Density-derived material resistance and gravity affect structural support, erosion and crater shape. Atmospheric column mass suppresses impact preservation. Atmospheric density gates wind erosion. Latitude, altitude and reduced day/night heat redistribution produce regional temperature variation. The locked-world thermal pattern uses the planet-local +X axis as a nominal substellar point. Seasonal, resonant, and time-varying climate effects remain outside this model.

Water and methane runoff eligibility is based on bulk volatile inventory, methane abundance where relevant, and a pressure-dependent saturation approximation. These are phase eligibility heuristics. The model omits detailed composition of the condensed reservoir, evaporation, precipitation transport and mixed-liquid thermodynamics. [NIST methane phase data](https://webbook.nist.gov/cgi/cbook.cgi?ID=C74828&Mask=1C).

## Terrain stages

1. A 64 × 64 grid on each cube face stores 24,578 unique nodes. The atlas and terrain mesher share the same cube projection. Deduplicated edges and corners connect routing across all six faces.
2. Fifteen warped seeded provinces supply crust resistance, uplift and relative motion. Boundary stress creates separate compression and extension stretches. Compressive stretches receive folded ridges, extensional stretches subside, and province interiors grade into plateaus and sedimentary plains. Regime, age and local conditions change the amplitude of each process. Relative motion is procedural and represents a way to orient deformation.
3. Volcanic provinces concentrate where activity and local crust favor vents, including some extensional regions. The regional terrain also includes crater bowls, rims and optional central peaks, ice deposition and smoothing, and directional aeolian relief. Small-scale relief is attenuated in sedimentary, wind-eroded and glacial areas.
4. Each atlas vertex routes to its steepest downhill neighbor. Flow accumulates in descending elevation order. The principal sinks are the existing sea datum and natural depressions. Incision and deposition are applied in the reverse order to preserve a descending bed between atlas nodes. Stronger flows cut wider corridors along the corresponding spherical graph segments. Shared node indices make those corridors independent of the tile, camera and LOD. Low-volume relic and frozen flows can cut weaker corridors.
5. CPU queries bilinearly interpolate regional elevation and roughness and evaluate the nearby channel corridors. The original metre-scale terrain supplies the remaining surface variation. Geological province IDs, temperature and other diagnostic inputs describe the nearest atlas sample. The inspector reports final elevation and finite-difference slope and curvature at the requested location.

World-session records carry the terrain version. Saved excavations from the previous format keep the v4 surface on which they were placed. Use **--terrain-v4** for a separate legacy session or a controlled comparison.

## Inspect and reproduce

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run --project Desktop -c Release --no-build -- --verify
dotnet run --project Desktop -c Release --no-build -- --seed 19 --terrain-v5 --atmosphere-reference Earth --geomorph-maps captures/terrain-maps
dotnet run --project Desktop -c Release --no-build -- --seed 19 --radius 6371000 --orbit
```

Open **Inspector → Geomorphology** to inspect the location under the center of the orbital view or at the player's feet. The headless map command exports 17 PPM layers for separate inspection. Signed elevation and process maps use blue for negative values and ochre for positive values. Province colors identify seeded provinces. The runoff map uses blue for water, gold for methane, pale blue for frozen flow and brown for dry relic flow.

The published [Vulkan comparison](../captures/geomorphology-v4-v5.jpg) uses identical absolute camera positions, headings and lighting within each pair. The [diagnostic layers](../captures/geomorphology-layers.jpg) show why the geography changed. The regional pair shows a coast emerging within the same camera frame. The near-surface pair shows a smaller change in existing ridges and valleys.

```powershell
# Replace --terrain-v5 with --terrain-v4 for the baseline. Use a different output path for each capture.
dotnet run --project Desktop -c Release --no-build -- --seed 19 --terrain-v5 --atmosphere-reference Earth --terrain-comparison '-29.50588940,-161.45180502' --sun-elevation 32 --clear-skies --frames 60 --no-vsync --capture orbit-v5.ppm
dotnet run --project Desktop -c Release --no-build -- --seed 19 --terrain-v5 --atmosphere-reference Earth --terrain-comparison '-29.50588940,-161.45180502' --orbit-altitude 310000 --view-elevation -75 --sun-elevation 32 --clear-skies --frames 60 --no-vsync --capture regional-v5.ppm
dotnet run --project Desktop -c Release --no-build -- --seed 19 --terrain-v5 --atmosphere-reference Earth --terrain-comparison '-41.88542766,-71.04033448' --orbit-altitude 1609 --view-elevation -4 --sun-elevation 32 --clear-skies --frames 60 --no-vsync --capture surface-v5.ppm
```

## Validation

The v4 baseline and the full v5 verifier passed. The latter exercises twelve physical scenarios with controlled age, pressure, gravity, tides, volatile inventory and temperature. It samples elevation and slopes, counts geological features, verifies identical results for repeated generations, checks matching heights on parent and child patches, probes every cube-face edge from both sides, and checks that routed graph edges descend and accumulate flow. The largest difference between two points straddling a seam at the test's finite offset was 0.037 m. The verifier checks that the selected channel centerlines actually carve the heightfield. It also exercises the existing LOD, collision, walking, excavation and system-flight paths.

In representative 600 m and 140 km sampling windows on the matched world, v4 to v5 median elevation range changed from 56.2 to 51.3 m locally and 573.6 to 600.9 m regionally. The controlled range from 1.9 to 26 m/s² lowered the 95th-percentile elevation from 3,057 to 2,296 m. The cold volatile case reduced the 95th-percentile local slope from 16.9° in the temperate case to 12.9°. The dense arid threshold case reached 14.0°. The sparse-ocean regression continues to measure 0.48–1.15% dry land across its sixteen seeds and three radii.

For the CPU measurement on the i7-7700HQ, a Release process with tiered compilation disabled generated seed 19 with the Earth atmosphere and issued 196,608 height queries per version. Construction took 0.2 ms for v4 and 56.0 ms for v5. The v5 construction path allocated 5.18 MiB, including temporary graph buffers. The fixed v5 atlas and channel index retain roughly 2.5 MiB per active Earth-like planet. Height evaluation took 649 ns per query in v4 and 714 ns in v5. Population and scene measurements should account for the new per-body first-use cost.

The table reports a single pass per scale on a GTX 1050 at 1280 × 770. Offscreen timings are means over 48 synchronous Vulkan frames, including CPU command recording, submission and queue completion. The measure excludes presentation and framebuffer readback. Raw vertex bytes exclude driver overhead and CPU memory. All six scenes settled near 60 presents per second.

| Scene | Offscreen v4 → v5 | First settled v4 → v5 | Raw vertices v4 → v5 |
| --- | ---: | ---: | ---: |
| Orbit | 2.14 → 2.40 ms | 333 → 272 ms | 14.1 → 14.0 MiB |
| Regional | 4.16 → 3.91 ms | 1,115 → 527 ms | 54.1 → 48.2 MiB |
| Near surface | 11.11 → 8.49 ms | 2,690 → 2,657 ms | 209.3 → 191.6 MiB |

Near-surface triangle counts changed from 785,273 to 605,089. The same absolute camera was about 17 m above v4 terrain and 29 m above v5 terrain. Changes in clearance and the coastline affect mesh and liquid work, so the figures describe the captured scenes and combine those effects with any generator overhead. Vulkan execution was observed on hardware. Isolated GPU timestamp timings and validation-layer runs remain unmeasured.

## Scope at the v5 baseline

The graph is regional. It permits closed basins, with downhill ordering at the graph nodes. Walking-scale relief can alter individual bed grades between nodes. A lake spill and outlet solver, rendered rivers and methane lakes, water levels for individual inland basins, delta and waterfall models, and explicit glacier and lava flow remain future work. The surface has regional equivalents of the main geological processes. Detailed escarpment, canyon, dune, moraine and volcanic landform families remain incomplete. Distant nonactive bodies still use the engine's existing lightweight sphere shading. The visual comparison covers one matched Terran world at three scales. The other physical scenarios have quantitative rather than rendered comparison coverage.
