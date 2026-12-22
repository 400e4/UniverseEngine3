# Inland hydrology and local terrain in v6

This document records the original v6 regional generator and renderer. See the [implementation log](TERRAIN_HYDROLOGY_IMPLEMENTATION.md) for the current terrain and liquid architecture.

Terrain v6 builds on the [v5 geomorphology atlas](GEOMORPHOLOGY.md). It generates standing water and methane, connected river reaches, knickpoint cascades and mouth deposits. Terrain elevation, liquid mesh, swimming and ship clearance share the same planet-local queries. Existing excavation records select the terrain version on which the edits were made. Use **--terrain-v6** to open the new surface explicitly, or **--terrain-v5** to reproduce the prior surface.

## Generation

- The spill solver uses the 24,578 shared vertices of the existing cube-sphere atlas. A priority queue expands inward from the sea or, on oceanless worlds, from the lowest terrain node. Each vertex records the lowest escape elevation, then routes through a lower neighbor or the earlier flood parent. The latter gives flooded flats an acyclic outlet path.
- Water and methane accumulate separately where the regional phase model allows them. Adjacent flooded nodes with a shared liquid and outlet form a potential lake. Only basins with sufficient contributing runoff receive a liquid surface. A lake keeps its own spherical level at the outlet saddle. Local ground height clips the shoreline within the basin footprint.
- Higher-flow reaches use channel-width-scaled meanders with smaller secondary bends; their bounded offset eases to zero at connected endpoints. Wavelengths keep bend curvature broad enough for the full channel width. Banks vary in width with flow and gradient. Active riverbeds follow the same meandering centerline as the liquid mesh, rather than the coarse drainage chord; the wet channel is fitted to its water profile so low terrain and overlapping deposits cannot leave a detached edge. A cascade spends part of the longitudinal profile's elevation drop over a short knickpoint and cuts a downstream plunge pool. A delta deposit expands toward low-gradient ocean mouths and adds a patterned sandbar field. Sparse-ocean profiles preserve their original coastline envelope.
- Cold regions have wider, flatter valley floors, cirques and terminal ridges whose strength depends on ice and runoff. Wind and sediment availability gate anisotropic dune fields. Crustal fault strength controls terraced relief. Active volcanic slopes gain analytical flow channels and levees. These processes change sampled elevations and share the existing LOD and collision path.
- The renderer clips river ribbons to the shared tile boundaries. Tessellation is based on radius, profile curvature and water depth. Very narrow river ribbons are skipped at patch scales where they would be subpixel. Lakes and seas clip surface triangles to sampled wet terrain instead of drawing across dry shore cells. Surface-detail water tiles receive terrain-edit revisions as well as volumetric tiles, so cached shorelines are rebuilt after nearby excavation. A sea sheet follows an excavation only when that edit is already connected to the sea; this is a mesh mask, not a fluid simulation. Water stays opaque to avoid unsorted transparency artifacts, with restrained faceted color, world-anchored swell shading and filtered detail, plus a stylized foam band at shallow shore connections. The Inspector reports local inland liquid and datum. The v6 map export includes an eighteenth **inland-liquid.ppm** layer with basins, rivers and cascades.

## Validation and reproduction

The full Release verifier checks a synthetic basin with a 7 m outlet saddle, downstream ordering, visible river meanders with continuous reach endpoints, lake and channel geometry for both liquids, mesh materials, and swimming. It also checks a positive drop through cascades, ocean mouth deposits, stronger glacial cuts and arid relief under matched seeds, cube-face continuity, terrain LOD, and the existing flight and excavation paths.

The seed 19 Earth case produced 221 runoff-fed lakes, 1,752 reaches, 81 cascades and 148 delta reaches. The Titan analog produced 253 methane lakes, 993 reaches and 77 cascades. These are procedural geographic features whose counts depend on the atlas resolution and the runoff threshold.

Use `--river-clearance 19` with `--river` to start 19 metres above the selected bank for a close inspection of river and excavation geometry.

The [Vulkan comparison](../captures/terrain-v5-v6-hydrology.jpg) pairs v5 and v6 with the same seed, atmosphere, absolute camera, lighting and animation time. The [inland-liquid diagnostic maps](../captures/terrain-v6-inland-liquid.jpg) mark water in blue, methane in gold, and cascade sites in white. The atmospheric attenuation over the Titan and Venus cases is visible in the surface captures.

```powershell
dotnet build -c Release --no-restore
dotnet run --project Desktop -c Release --no-build -- --verify
dotnet run --project Desktop -c Release --no-build -- --seed 19 --terrain-v6 --atmosphere-reference Titan --geomorph-maps captures/titan-v6
dotnet run --project Desktop -c Release --no-build -- --seed 19 --terrain-v6 --atmosphere-reference Earth --terrain-comparison '-22.77554944,92.83408592' --orbit-altitude 72000 --view-elevation -88 --sun-elevation 35 --clear-skies --frames 80 --no-vsync --capture earth-shore-v6.ppm
```

Use the same last command with **--terrain-v5** and a different output filename for the matched baseline. The other camera settings from the comparison are listed below. All use seed 19, clear skies and the same output size.

| Site | Atmosphere / class override | Latitude, longitude | Altitude above datum | View and Sun elevation |
| --- | --- | --- | ---: | --- |
| Titan shore | Titan | 20.32545812, -21.34214480 | 19,000 m | −88°, 73° |
| Earth cascade | Earth | 39.65187106, -147.36213317 | 3,250 m | −88°, 51° |
| Titan cascade | Titan | −29.75502555, −48.31637138 | 1,950 m | −88°, 59° |
| Glacial valley | Mars / Ice | −41.59035558, −45.00000000 | 4,000 m | −84°, 22° |
| Aeolian field | Venus / Desert | 33.30896889, −109.02932496 | 650 m | −88°, 48° |

## Cost and limits

The table reports the 1,280 × 770 GTX 1050 captures. Offscreen time includes command recording, submission and execution over 48 synchronous frames. It excludes presentation and readback. Raw vertex data includes the active tile set and excludes driver allocations. The matched windowed scenes delivered 58.7–60.0 FPS over 80 settled presents. Skipping subpixel river strips cut the v6 Earth shore's active raw vertex buffers from 100.8 to 50.4 MiB.

| Scene | Offscreen v5 → v6 | Raw vertices v5 → v6 |
| --- | ---: | ---: |
| Earth shore | 2.80 → 3.10 ms | 42.9 → 50.4 MiB |
| Titan shore | 2.17 → 3.39 ms | 36.9 → 47.4 MiB |
| Earth cascade | 3.28 → 3.42 ms | 120.3 → 121.9 MiB |
| Titan cascade | 3.27 → 3.72 ms | 97.0 → 119.3 MiB |

For one i7-7700HQ Release run with tiered compilation disabled, the seed 19 Earth case took 62.7 ms and allocated 5.61 MiB in v5. The v6 build took 68.6 ms and allocated 9.97 MiB including temporary flood buffers. The same 196,608 height queries took 765 ns/query in v5 and 1,093 ns/query in v6. These timings include the extra hydrology queries and local geomorphology and vary with where the sites fall relative to lakes and reaches.

Lake levels come from the regional grid. Small basins between atlas nodes are outside this model, and some shorelines can visibly follow the coarse basin footprint. The liquid renderer uses a static level or longitudinal profile and animated surface shading. It does not simulate time-varying discharge, ocean tides, sediment transport, groundwater, avalanches, glacier motion, lava flow or changing lake levels. At a delta the main reach widens and deposits bars. Individual distributaries are represented by those bars rather than separate channels in the graph. Visual evidence covers the selected Earth, Titan, cold and arid scenes. The wider set of controlled planetary scenarios remains quantitatively verified.
