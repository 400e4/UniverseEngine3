# Planetary environmental fields

Planetfall samples body-fixed surface directions using the existing thermal, atmospheric and geomorphology data. System planets inherit stellar luminosity, orbital distance and spectral effects through the generated equilibrium and atmospheric reference temperatures; radius, gravity, rotation and tidal locking already shape terrain and the local thermal field. The sampler also reads pressure and major gas fractions, sediment, local liquid, geology and terrain roughness. It returns explicitly heuristic soil fertility, ice coverage and biological suitability alongside eleven continuous biome weights. Sampling does not depend on camera position, generation order or terrain LOD. `BiomeCatalog` provides temperature and moisture ranges, pressure and biology constraints, transition widths, palettes, rock/soil/ice material preferences, object densities and scale variation. Drylands split into grassland and desert, highlands into rocky and alpine terrain, and frozen areas into plains and polar ice. Volcanic likelihood responds to geological activity and planet class.

The terrain color blends the biome palette and weighted surface material composition with the existing planetary profile. Vegetation and simple low-poly trees use biological suitability, moisture, biome weights, scale preferences and a seeded regional cluster field. Distributed rocks respond to weighted rocky material suitability and avoid existing geological outcrops. The inspector toggle controls plants, trees and stones together. Object placement remains deterministic across streamed patches. Gas bodies and airless worlds have no biological suitability.

## Select a landing biome

Use `--landing-biome` to find a deterministic safe surface site with the requested biome weight. Supported values are `BarrenRock`, `TemperatePlain`, `Forest`, `Dryland`, `Alpine`, `Frozen`, `DryGrasslands`, `AridDesert`, `RockyHighlands`, `AlpineTerrain`, `FrozenPlains`, `PolarIce`, `Volcanic` and `AlienBiological`.

```powershell
Desktop\bin\Release\net10.0\Desktop.exe --seed 19 --class Terran --radius 6371000 --landing-biome Forest --no-session
```

The search evaluates a fixed Fibonacci sphere and rejects sites below the local liquid surface. It changes the starting walker position for that run. It does not rewrite the generated planet landing coordinate or saved terrain edits.

The in-game inspector displays temperature, solar exposure, pressure, O2/CO2/CH4 fractions, moisture, elevation, slope, roughness, geological activity, ice coverage, soil fertility, material composition, biological/vegetation/rock suitability and biome weights at the current camera or walker coordinate. The `Biome surface colors` and `Environmental objects` controls can be toggled independently and rebuild affected surface meshes.

Environmental object meshes are deterministic on repeated patch builds. The verifier checks that a local excavation removes affected objects while an unrelated patch retains byte-for-byte identical mesh vertices.

## Matched seed 19 captures

Both default-landing frames use seed 19, Terran, 6,371 km radius, 1280x770, 120 settled frames, VSync off and no session. The before frame is baseline commit `875cfc7`; the after frame is the current working tree. The working tree includes pre-existing uncommitted hydrology changes as well as P1, so shoreline differences include both.

![Before environmental fields](evidence/planetary-environment-seed19-before.png)

![After environmental fields](evidence/planetary-environment-seed19-after.png)

## Diagnostics and limitations

### Repeated runtime measurements

Fresh Release runs on the GTX 1050 at 1280x770, VSync off, seed 19 and no saved session. The current worktree includes pre-existing hydrology edits outside this milestone. Present intervals include frame-loop and presentation blocking; they are not GPU timings. Environmental-object totals count objects stored in active patch meshes, including meshes not drawn in that view.

| Scenario | Settled frames | Mean / median / p95 / p99 (ms) | First settled / edit-to-present | Active / drawn patches | Environmental objects | Raw vertex buffers |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Orbit, repeated run | 240 | 16.67 / 16.67 / 16.71 / 16.74 | 821 ms | 96 / 64 | 0 | 11.4 MiB |
| Forest landing | 120 | 16.67 / 16.67 / 16.71 / 16.81 | 6.44 s | 1062 / 323 | 1819 | 158.1 MiB |
| Desert landing | 120 | 16.67 / 16.67 / 16.83 / 21.25 | 5.34 s | 1191 / 366 | 1168 | 130.3 MiB |
| Ice landing | 60 | 16.67 / 16.66 / 16.71 / 16.76 | 5.64 s | 1047 / 315 | 1379 | 134.3 MiB |
| Lava landing | 60 | 16.66 / 16.66 / 16.76 / 17.08 | 7.77 s | 1440 / 471 | 3074 | 202.4 MiB |
| Surface mining edit | 120 | 16.67 / 16.67 / 16.73 / 16.78 | 152 ms | 828 / 212 | 642 | 106.5 MiB |

The desert, ice and lava runs selected `AridDesert` (weight 0.47), `PolarIce` (0.47) and `Volcanic` (0.63). Landing selection now rejects a site when the requested biome has less than 0.10 weight. The forest run drew 487,054 triangles and its last worker mesh batch took 65.1 ms. The lava run drew 610,575 triangles; its last worker batch took 13.4 ms. The mining run drew 268,747 triangles and its last worker batch took 87.0 ms. The edit reached its first updated present in 152 ms. Those batch durations measure CPU mesh work, not total CPU-frame or GPU time. Dedicated GPU timestamps are not available in this renderer. The orbital first run had a transient slow frame; the table uses the clean repeated run. These short captures do not measure rapid traversal, sustained streaming, repeated planet switching, or a stable long-run P99. Earlier matched baseline values remain useful context, but the current worktree also contains independent hydrology changes, so its surface and memory deltas cannot be attributed to P1 alone.

`--geomorph-maps <directory>` writes 12 environmental layers covering temperature, solar exposure, major gas fractions, moisture, suitability, vegetation, rock, ice, fertility, material weights, primary biome and biome blend alongside the existing geology maps. These global maps are offline diagnostics. The initial biome library is deliberately compact and its soil, ice and biology values are heuristic proxies. Atmospheric circulation, precipitation transport, vegetation species and seasonal change are not simulated. Dense forest views increase active patch and vertex-buffer memory. The latest full verifier measured 100,000 environmental samples in 225.9 ms with zero allocated bytes after warm-up. The runtime limitations and unmeasured scenarios are listed above.

On the GTX 1050 at 1280x770, the seed 19 forest landing presented 180 settled frames at 60 FPS (16.70 ms P95), with 1062 active patches, 323 drawn patches and 158.1 MiB of raw vertex buffers. Terrain streaming reached its first settled present in 4.70 seconds. The matched default landing presented 120 settled frames at 60 FPS (16.76 ms P95), with 828 active patches and 106.4 MiB of buffers; its first settled present took 3.87 seconds. Baseline commit `875cfc7` measured 99.0 MiB and 3.23 seconds to first settled present, at 60 FPS and 16.68 ms P95. A matched orbital run measured 60 FPS and 16.70 ms P95, with 11.4 MiB of buffers versus 10.5 MiB at baseline. The current working tree has pre-existing hydrology edits outside this milestone, so surface and memory differences cannot be attributed to environmental generation alone. The full verifier measured 100,000 environmental samples in 237.5 ms with zero allocated bytes after warm-up.

The seed 19 forest capture shows a grassy landing clearing, low-poly trees, distributed rocks, regional outcrops and a lake; the forest landing weight is 0.36. Tree height and the clearing around the selected spawn were tuned after reviewing the rendered frame.

![Seed 19 forest landing](evidence/planetary-environment-seed19-forest.png)

The matched orbital view preserves visible ocean, land, and ice regions while keeping the existing low-poly terrain style.

![Seed 19 orbital view](evidence/planetary-environment-seed19-orbit.png)
