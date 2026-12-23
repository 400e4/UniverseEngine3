# Planetary environmental fields

Planetfall samples body-fixed surface directions using the existing thermal, atmospheric and geomorphology data. System planets inherit stellar luminosity, orbital distance and spectral effects through the generated equilibrium and atmospheric reference temperatures; radius, gravity, rotation and tidal locking already shape terrain and the local thermal field. The sampler also reads pressure and major gas fractions, sediment, local liquid, geology and terrain roughness. It returns explicitly heuristic soil fertility, ice coverage and biological suitability alongside eleven continuous biome weights. Sampling does not depend on camera position, generation order or terrain LOD. `BiomeCatalog` provides temperature and moisture ranges, pressure and biology constraints, transition widths, palettes, rock/soil/ice material preferences, object densities and scale variation. Drylands split into grassland and desert, highlands into rocky and alpine terrain, and frozen areas into plains and polar ice. Volcanic likelihood responds to geological activity and planet class.

The terrain color blends the biome palette and weighted surface material composition with the existing planetary profile. Base colors are sampled at terrain vertices and interpolated across triangles, with fine color noise reduced and terrain lighting kept smooth at orbital LOD. Geometry and environmental props retain the low-poly style. Vegetation and simple low-poly trees use biological suitability, moisture, biome weights, scale preferences and a seeded regional cluster field. Distributed rocks respond to weighted rocky material suitability and avoid existing geological outcrops. The inspector toggle controls plants, trees and stones together. Object placement remains deterministic across streamed patches. Gas bodies and airless worlds have no biological suitability.

## Select a landing biome

Use `--landing-biome` to find a deterministic safe surface site with the requested biome weight. Supported values are `BarrenRock`, `TemperatePlain`, `Forest`, `Dryland`, `Alpine`, `Frozen`, `DryGrasslands`, `AridDesert`, `RockyHighlands`, `AlpineTerrain`, `FrozenPlains`, `PolarIce`, `Volcanic` and `AlienBiological`.

```powershell
Desktop\bin\Release\net10.0\Desktop.exe --seed 19 --class Terran --radius 6371000 --landing-biome Forest --no-session
```

The search evaluates a fixed Fibonacci sphere and rejects sites below the local liquid surface. It changes the starting walker position for that run. It does not rewrite the generated planet landing coordinate or saved terrain edits.

The in-game inspector displays temperature, solar exposure, pressure, O2/CO2/CH4 fractions, moisture, elevation, slope, roughness, geological activity, ice coverage, soil fertility, material composition, biological/vegetation/rock suitability and biome weights at the current camera or walker coordinate. The `Environmental view` selector visualizes temperature, moisture, elevation, slope, geological composition, biological suitability, primary biome, biome blend, vegetation suitability and rock suitability in orbit and on the surface. The `Biome surface colors` and `Environmental objects` controls can be toggled independently and rebuild affected surface meshes.

Environmental object meshes are deterministic on repeated patch builds. The verifier checks that a local excavation removes affected objects while an unrelated patch retains byte-for-byte identical mesh vertices.

## Matched seed 19 captures

Both default-landing frames use seed 19, Terran, 6,371 km radius, 1280x770, 120 settled frames, VSync off and no session. The before frame is baseline commit `875cfc7`; the after frame was captured from the P1 working tree. That capture included the independent hydrology changes now on main commit `455cac4`, so shoreline differences include both hydrology and P1.

![Before environmental fields](evidence/planetary-environment-seed19-before.png)

![After environmental fields](evidence/planetary-environment-seed19-after.png)

## Diagnostics and limitations

### Repeated runtime measurements

Fresh Release runs on the GTX 1050 at 1280x770, VSync off, seed 19 and no saved session. The feature branch is based on main commit `455cac4`, which includes independently validated hydrology changes. Present intervals include frame-loop and presentation blocking; they are not GPU timings. Environmental-object totals count objects stored in active patch meshes, including meshes not drawn in that view.

| Scenario | Settled frames | Mean / median / p95 / p99 (ms) | First settled / edit-to-present | Active / drawn patches | Environmental objects | Raw vertex buffers |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Orbit | 120 | 16.67 / 16.67 / 16.69 / 16.74 | 937 ms | 96 / 64 | 0 | 11.4 MiB |
| Default surface | 120 | 16.67 / 16.67 / 16.74 / 17.05 | 3.86 s | 828 / 256 | 614 | 106.4 MiB |
| Forest landing | 120 | 16.67 / 16.67 / 16.70 / 16.71 | 4.82 s | 1062 / 323 | 1747 | 158.0 MiB |
| Desert landing | 120 | 16.67 / 16.67 / 16.73 / 16.74 | 4.85 s | 1191 / 366 | 1168 | 130.3 MiB |
| Ice landing | 60 | 16.67 / 16.67 / 16.71 / 16.74 | 4.68 s | 1047 / 315 | 1379 | 134.3 MiB |
| Lava landing | 60 | 16.66 / 16.67 / 16.77 / 16.88 | 6.05 s | 1440 / 471 | 3074 | 202.4 MiB |
| Surface mining edit | 120 | 16.67 / 16.67 / 16.70 / 16.74 | 114 ms | 828 / 212 | 611 | 106.5 MiB |

The desert, ice and lava runs selected `AridDesert` (weight 0.47), `PolarIce` (0.47) and `Volcanic` (0.63). Landing selection rejects a site when the requested biome has less than 0.10 weight. The forest run drew 486,840 triangles and its last worker mesh batch took 65.7 ms. Desert drew 375,926 triangles with an 81.9 ms last worker batch; ice drew 400,122 triangles with a 31.4 ms batch; lava drew 610,575 triangles with a 15.3 ms batch. Mining drew 268,537 triangles, with a 69.9 ms worker batch and 114 ms to first updated present. Those batch durations measure CPU mesh work, not total CPU-frame or GPU time. Dedicated GPU timestamps are not available in this renderer. These short captures do not measure rapid traversal, sustained streaming, repeated planet switching, or a stable long-run P99. The older baseline commit `875cfc7` predates hydrology, so changes in surface and memory usage cannot be attributed to P1 alone.

`--geomorph-maps <directory>` writes 12 environmental layers covering temperature, solar exposure, major gas fractions, moisture, suitability, vegetation, rock, ice, fertility, material weights, primary biome and biome blend alongside the existing geology maps. These global maps are offline diagnostics. The initial biome library is deliberately compact and its soil, ice and biology values are heuristic proxies. Atmospheric circulation, precipitation transport, vegetation species and seasonal change are not simulated. Dense forest views increase active patch and vertex-buffer memory. The latest full verifier measured 100,000 environmental samples in 177.7 ms with zero allocated bytes after warm-up. The runtime limitations and unmeasured scenarios are listed above.

The older matched baseline on `875cfc7` measured 99.0 MiB and 3.23 seconds to first settled present at the default landing, versus 10.5 MiB in orbit. Current results are listed in the table above. The full verifier measured 100,000 environmental samples in 177.7 ms with zero allocated bytes after warm-up.

The seed 19 forest capture shows a grassy landing clearing, low-poly trees, distributed rocks, regional outcrops and a lake; the forest landing weight is 0.36. Tree height and the clearing around the selected spawn were tuned after reviewing the rendered frame.

![Seed 19 forest landing](evidence/planetary-environment-seed19-forest.png)

The matched orbital view preserves visible ocean, land, and ice regions while keeping the existing low-poly terrain style.

![Seed 19 orbital view](evidence/planetary-environment-seed19-orbit.png)
