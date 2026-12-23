# Planetary environmental fields

Planetfall samples body-fixed surface directions using the existing thermal, atmospheric and geomorphology data. System planets inherit stellar luminosity, orbital distance and spectral effects through the generated equilibrium and atmospheric reference temperatures; radius, gravity, rotation and tidal locking already shape terrain and the local thermal field. The sampler also reads pressure and major gas fractions, sediment, local liquid, geology and terrain roughness. It returns explicitly heuristic soil fertility, ice coverage and biological suitability alongside eleven continuous biome weights. Sampling does not depend on camera position, generation order or terrain LOD. `BiomeCatalog` provides temperature and moisture ranges, pressure and biology constraints, transition widths, palettes, rock/soil/ice material preferences, object densities and scale variation. Drylands split into grassland and desert, highlands into rocky and alpine terrain, and frozen areas into plains and polar ice. Volcanic likelihood responds to geological activity and planet class.

The terrain color blends the biome palette and weighted surface material composition with the existing planetary profile. Base colors are sampled at terrain vertices and interpolated across triangles; the shader interpolates RGB while keeping the discrete material identifier flat. Environmental color noise is kept at broad regional scales, and terrain lighting stays smooth at orbital LOD. Geometry and environmental props retain the low-poly style. Vegetation and simple low-poly trees use biological suitability, moisture, biome weights, scale preferences and a seeded regional cluster field. Distributed rocks respond to weighted rocky material suitability and avoid existing geological outcrops. The inspector toggle controls plants, trees and stones together. Object placement remains deterministic across streamed patches. Gas bodies and airless worlds have no biological suitability.

## Select a landing biome

Use `--landing-biome` to find a deterministic safe surface site with the requested biome weight. Supported values are `BarrenRock`, `TemperatePlain`, `Forest`, `Dryland`, `Alpine`, `Frozen`, `DryGrasslands`, `AridDesert`, `RockyHighlands`, `AlpineTerrain`, `FrozenPlains`, `PolarIce`, `Volcanic` and `AlienBiological`.

```powershell
Desktop\bin\Release\net10.0\Desktop.exe --seed 19 --class Terran --radius 6371000 --landing-biome Forest --no-session
```

The search evaluates a fixed Fibonacci sphere and rejects sites below the local liquid surface. It changes the starting walker position for that run. It does not rewrite the generated planet landing coordinate or saved terrain edits.

The in-game inspector displays temperature, solar exposure, pressure, O2/CO2/CH4 fractions, moisture, elevation, slope, roughness, geological activity, ice coverage, soil fertility, material composition, biological/vegetation/rock suitability and biome weights at the current camera or walker coordinate. The `Environmental view` selector visualizes temperature, moisture, elevation, slope, geological composition, biological suitability, primary biome, biome blend, vegetation suitability and rock suitability in orbit and on the surface. The `Biome surface colors` and `Environmental objects` controls can be toggled independently and rebuild affected surface meshes.

Environmental object meshes are deterministic on repeated patch builds. The verifier checks that a local excavation removes affected objects while an unrelated patch retains byte-for-byte identical mesh vertices.

## Matched seed 19 captures

The default-landing and orbital pairs use seed 19, Terran, 6,371 km radius, 1280x770, 120 settled frames, VSync off and no saved session. The baseline was captured from main commit `455cac4`; both baseline and P1 include the same hydrology changes. P1 adds clearer continuous biome color, with land and ocean regions retained and environmental props visible at the selected forest landing.

![Main baseline surface](evidence/planetary-environment-seed19-main-baseline.png)

![P1 surface](evidence/planetary-environment-seed19-p1-matched.png)

![Main baseline orbit](evidence/planetary-environment-seed19-main-orbit.png)

![P1 orbit](evidence/planetary-environment-seed19-p1-orbit.png)

## Diagnostics and limitations

### Automated validation

`dotnet build Desktop\Desktop.csproj -c Release` and `dotnet Desktop\bin\Release\net10.0\Desktop.dll --verify` pass with zero build warnings. Environmental checks cover four deterministic seeds (`0`, `19`, `73`, `12345`) across all 14 planet classes, normalized biome weights and value ranges, smooth nearby samples, cube-sphere continuity, LOD and sampling-order independence, tidal day/night temperature, temperature-sensitive ice, and airless/gas-world biology exclusion. Mesh checks cover deterministic prop placement, stable LOD placement, and local excavation response. The full verifier also exercises terrain authority, traversal, streaming and existing flight/landing behavior.

### Repeated runtime measurements

Fresh Release runs on the GTX 1050 at 1280x770, VSync off, seed 19 and no saved session. Baseline uses main commit `455cac4`; P1 runs use the feature branch. Present intervals include startup, streaming and presentation blocking, and are not GPU timings. Settled frame count excludes intervals before the renderer reports full visible coverage; all presented intervals remain in the percentile calculation. Environmental-object totals count objects stored in active patch meshes, including meshes not drawn in that view. Raw vertex-buffer bytes and process working set are both reported.

The 600-settled-frame comparison is the stable stationary baseline. Scene, resolution and command flags are matched.

| Scenario | Revision | Mean / median / p95 / p99 (ms) | First settled | Active / drawn patches | Objects | Raw vertex buffers |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Orbit | main `455cac4` | 16.67 / 16.67 / 16.71 / 16.78 | 664 ms | 96 / 64 | n/a | 11.4 MiB |
| Orbit | P1 | 16.67 / 16.67 / 16.79 / 16.94 | 765 ms | 96 / 64 | 0 | 11.4 MiB |
| Default surface | main `455cac4` | 16.73 / 16.67 / 16.71 / 17.06 | 4.75 s | 828 / 256 | n/a | 107.3 MiB |
| Default surface | P1 | 16.70 / 16.67 / 16.74 / 17.50 | 5.31 s | 828 / 256 | 674 | 106.4 MiB |

P1 samples across the remaining required workloads:

| Scenario | Settled frames | Mean / median / p95 / p99 (ms) | First settled / edit-to-present | Active / drawn patches | Environmental objects | Raw vertex buffers |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Atmospheric descent | 120 | 16.71 / 16.67 / 16.76 / 16.89 | 17.58 s | 828 / 37 | 674 | 106.4 MiB |
| Surface traversal (33.5 m) | 240 | 16.70 / 16.67 / 16.81 / 17.42 | 5.16 s | 849 / 251 | 706 | 113.6 MiB |
| Rapid orbital camera | 240 | 16.67 / 16.67 / 16.80 / 17.21 | 788 ms | 96 / 67 | 0 | 11.4 MiB |
| Planet switch (2 switches) | 360 | 16.67 / 16.67 / 16.78 / 16.88 | 285 ms | 96 / 64 | 0 | 7.3 MiB |
| Dense Forest landing | 240 | 16.79 / 16.67 / 16.77 / 24.87 | 7.16 s | 1233 / 361 | 2192 | 169.0 MiB |
| Surface mining edit | 120 | 16.66 / 16.67 / 16.70 / 16.74 | 231 ms | 828 / 212 | 670 | 106.5 MiB |

Benchmark modes are available as `--benchmark descent|traversal|rapid-camera|planet-switch` together with `--frames`. Traversal drives the real surface walker and reports its surface displacement. Rapid-camera continuously rotates the orbital view. Planet switching uses the normal terrain binding path and reports each switch. The descent run holds the existing assisted landing control through atmospheric descent. These workloads include live terrain streaming.

The forest P99 was 24.87 ms during streaming; the settled-frame P95 remained 16.77 ms. A second 120-frame forest capture measured a 20.82 ms P99, 349.2 MiB process working set (357.7 MiB peak) and the same 169.0 MiB vertex buffers. The terrain edit took 231 ms to its first updated present and its last worker mesh batch took 168.9 ms. These spikes are visible in the all-interval measurements and are not hidden by the mean. The renderer does not expose GPU timestamp queries, so the table reports CPU frame-loop/presentation intervals and mesh worker batches, not GPU time. On matched 120-frame default-surface runs, process working set was 319.9 MiB for main and 336.9 MiB for P1; raw vertex buffers were 107.3 and 106.4 MiB respectively. Process memory is a single-run working-set sample and includes runtime/driver allocations.

`--geomorph-maps <directory>` writes 12 environmental layers covering temperature, solar exposure, major gas fractions, moisture, suitability, vegetation, rock, ice, fertility, material weights, primary biome and biome blend alongside the existing geology maps. These global maps are offline diagnostics. The initial biome library is deliberately compact and its soil, ice and biology values are heuristic proxies. Atmospheric circulation, precipitation transport, vegetation species and seasonal change are not simulated. Dense forest views increase active patch and vertex-buffer memory. The full verifier measured 100,000 environmental samples in 157.8 ms with zero allocated bytes after warm-up. CPU/GPU environmental parity is not applicable: the renderer uploads CPU-sampled vertex colors and only interpolates them in the shader; material classification remains a flat value.

The seed 19 forest capture shows low-poly trees, sparse grass, distributed rocks, regional outcrops and a lake; the forest landing weight is 0.36. Tree height and the clearing around the selected spawn were tuned after reviewing the rendered frame.

![Seed 19 forest landing](evidence/planetary-environment-seed19-forest.png)

The matched orbital view keeps visible ocean, land, and ice regions while removing the prior alternating checker facets from base terrain color.

![Seed 19 orbital view](evidence/planetary-environment-seed19-p1-orbit.png)
