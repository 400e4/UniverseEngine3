# Destructible planetary terrain and hydrology

The [project specification](TERRAIN_HYDROLOGY_SPECIFICATION.md) defines the scope and the fourteen acceptance scenes. This log records the gates and results. Resume at the first open gate. Run all existing verification alongside the focused acceptance checks before committing a milestone.

## Milestones

| Gate | Implementation and validation | Status |
| --- | --- | --- |
| Baseline | Preserve the original sources and record the live verifier, targeted failure reproductions and matched Vulkan measurements. | Verified |
| Terrain authority | Share field evaluation between collision, material queries and worker snapshots. Add ordered excavation and deposition, spatial indexing and backward-compatible persistence. Verify deterministic CSG and immutable snapshots. | Verified |
| Terrain continuity | Balance neighboring patches, share sample positions and face triangulation and stitch 2:1 volumetric boundaries. Keep edit detail independent of camera selection and publish complete mesh sets. Measure actual boundary positions and topology. | Verified |
| Hydraulic state | Compute sparse open capacity and face apertures from the terrain field. Account for procedural reservoirs, local flow, disconnection and displaced liquid. Verify conservation and gravity across regions. | Verified |
| Coupling, rendering and diagnostics | Persist liquid and terrain together. Integrate with the desktop simulation and Vulkan patch publication. Validate the acceptance scenes, matched rendered views, time and memory. | Verified |

## Baseline investigation

- Surface meshes use their own elevation queries and omit terrain edits. The local mesher reconstructs density with a height-relative altitude and a tile-filtered excavation list. Collision samples the planet field using the queried position and a different edit lookup. Directly exercise each path in the baseline probe.
- `PatchStream` enables volume meshes within 47 m of the camera and gates their construction by clearance during descent. It never attaches an edit to a tile wider than 64 m, and tiles introduced during balance discard their edit data. Mixed-resolution stitch masks only affect heightfield geometry and water.
- The legacy water state attaches a source label to an excavation sphere. Overlap between excavation spheres propagates the label without occupancy validation along their connection. The sea and inland mesh routines independently reconstruct visibility from the label and heightfield. There is no state for partial flooding, disconnection, volume or displacement.
- Worker results are published as a set. Changes proposed during a build can still cause the renderer to publish an older complete set and sample the live CPU liquid state for the camera. Validate batch publication and camera liquid state together.

## Design decisions

- Reuse the seeded geological field as an approximate implicit field. Its radial altitude, cave terms and CSG min/max composition give a meaningful sign and zero set. They do not give exact Euclidean distance to the combined boundary.
- Keep ordered operations in a sparse spatial index. Sparse voxel octrees or bricks would store approximations of analytic brush shapes and require interpolation and resolution policy. Use bricks for sampled occupancy and liquid storage, where discrete volumes and neighbor faces are part of the model. Retain operation ordering in save records.
- Compare the existing tetrahedral mesher with modified Marching Cubes plus Transvoxel. Transvoxel uses a fixed regular-cell face convention and 2:1 transition faces. The existing cube-sphere grid uses nonuniform radial layers and also meets heightfield patches, so topology must be shared at all three interfaces. Evaluate a conforming subdivision of the existing tetrahedra before introducing a second regular-cell mesher. [Transvoxel algorithm](https://transvoxel.org/)
- Continue to use the procedural ocean datum and regional basin/reach catalog as reservoir boundary conditions. Local state takes ownership of affected volumes. Record volume moved from a procedural representation when acquiring cells and net exchange across the interface. A disconnected cavity receives liquid only through open faces. Purely regional generation remains deterministic and inexpensive.
- Begin with conservative face flux from radial hydraulic head, including finite-capacity cells and a pressure approximation for displaced liquid. Keep stationary regions dormant. Measure aperture and conservation errors before considering more expensive solvers.

## Validation log


### Baseline

Locked restore, Release build and `--verify` passed on .NET 10.0.401. The suite includes four terrain radii from 64 m to one billion metres, 14 planet profiles and 4,096 generated systems. It did not exercise the following failing conditions.

Reproduce with `dotnet Desktop/bin/Release/net10.0/Desktop.dll --legacy-terrain-probe` from baseline commit `c8a8ca3`.

| Check | Baseline measurement |
| --- | --- |
| Same-resolution excavation across a cube-face boundary | Maximum nearest-vertex error below 1 µm in the tested section. |
| 2:1 excavation across adjacent volume meshes | 0.877720 m maximum nearest-vertex error. The coarse face lacked the finer field samples. |
| Edited volumetric leaves at camera clearances near 2 m and 300 m | 2 and 0. Terrain meshing ignores the edit list in surface-only leaves. |
| Isolated cavity beneath the sea, then opened to it | Dry before opening. A full-height source label was assigned immediately on opening with zero elapsed simulation time. |
| Edited coarse mesh, single-thread mean of 40 builds | 34,941 vertices, 13.09 ms, 7,661,689 allocated bytes per build. |

Baseline Vulkan command used seed 19, `--terrain-v7 --atmosphere-reference Earth --terrain-comparison '-22.77554944,92.83408592' --orbit-altitude 72000 --view-elevation -88 --sun-elevation 35 --clear-skies --frames 80 --no-vsync`. GTX 1050, 1280 × 770, 420 active patches, 43,010 triangles drawn, 50.5 MiB raw vertex buffers. First settled present 880 ms, p95 present interval 16.68 ms and offscreen recording plus GPU execution 2.47 ms per frame across 48 frames. This is a matched orbital workload, separate from the edited mesh probe.

### Terrain authority

The planet's seeded height and caves remain the procedural base. Ordered analytic sphere and capsule edits compose with its field, including solid deposition and re-excavation. The edit index selects a cell width per brush bounds and looks up only occupied cells. Worker sampling and collision call the same field composition. Legacy spherical edit JSON restores without new fields. This milestone preserved the original gameplay reach and depth limit. The final gameplay integration removes the depth limit after deeper volume sampling is available.

Release build and the full verifier passed. New checks at radii 180 m, 6,371 km and one billion metres compare 1,323 live, worker and serialized queries, test immutable snapshots, and exercise excavation, deposition and legacy JSON. The legacy flood labels remain in use pending the hydraulic-state milestone.

### Terrain continuity

The mesher retains the existing piecewise-linear tetrahedra and uses a conforming subdivision for 2:1 faces. A coarse radial face uses the two quads that its fine neighbors use, with the same lexicographic diagonal and interpolation. Adjacent radial layers use the same transition samples. An exact zero-altitude sample aligns intact volume geometry with the surface shell. The shared cave skin at a heightfield edge attenuates natural cave detail at the boundary. Edit footprints and their sampling halo remain volumetric across camera selection and balance splits. Dynamic radial layers extend below the original 36 m range where brushes require them. Edited cut normals use the field gradient before conversion to GPU floats. Surface skirts were removed.

`--verify-terrain` checks both cut edges and cut vertices, immutable persistence and camera selection. Maximum measured mixed-LOD vertex error was 0.624 µm and cube-face error 0.210 µm. Edited volume coverage persisted from 2 m through orbital clearance and back. A meshed 68 m-deep tunnel verifies coverage beyond the legacy volume. The full Release verifier passed. Its river regression still checks edit revisions and now requires modified tiles to keep their volumetric geometry.

The coarse cut benchmark used 36,213 vertices, 12.28 ms and 7,676,900 allocated bytes per build in the full verifier. On the matched GTX 1050 orbital capture, 985,600 pixels were identical to baseline. Raw vertex buffers fell from 50.5 to 44.2 MiB and drawn triangles from 43,010 to 38,082. First settled present was 724 ms, p95 present interval 16.71 ms and offscreen recording plus execution 2.73 ms per frame. These are single runs. The 0.26 ms offscreen increase is observed, with run-to-run variance unmeasured.

### Hydraulic state

The solver owns a sparse set of one-metre Cartesian cells across terrain tiles and cube-face regions. Capacity uses 64 solid-field samples per cell. Shared face apertures use 16 samples and check both sides of the face. Ordered flux exchanges volume at 30 Hz using radial hydraulic head and the planet's inverse-square gravity. Head in a saturated cell includes a bounded compressibility approximation. Reservoir sampling requires both an open portal and a point in the procedural liquid column. The ledger separates volume acquired when a cell changes ownership from flux crossing an open boundary. Reservoir IDs distinguish the ocean, lake basins and river reaches. Deposits first move displaced liquid along formerly open faces and retain any unvented volume for later redistribution. Portal invalidation and wake-up are confined to affected cells and neighbors. Dry air is freely vented in this model.

`--verify-hydrology` passed on 180 m / 1.62 m/s² and Earth-radius / 9.81 m/s² fixtures. Isolated caves remained dry and slept. On opening, the caves accumulated 0.455 m³ in 1.67 s and 0.469 m³ in 0.67 s respectively. Closing the shaft preserved trapped liquid, and reopening resumed inflow. Absolute ledger error was below 9e−14 m³. The grids in the full verifier used 619/611 cells and an estimated 256/260 KiB including cached apertures and wake sets. Last measured CPU steps were 0.63/0.32 ms. Full Release verification passed.

The legacy liquid mesh and swimmer query remain active until the coupling milestone replaces them together. The solver and its acceptance tests have no camera or Vulkan dependency.

### Coupling, persistence and rendering

The local solver owns the affected cells. The generated sea, lake or river supplies a reference head and phase beyond those cells. Basin and reach IDs survive transfer through the local ledger. The diagnostic inventory is an estimate from the procedural liquid column. Exchanges debit the reference inventory while the global datum remains fixed. Regional discharge and phase stability retain the seeded climate and drainage model.

Terrain and liquid save together under the body's selection, generator version, radius and gravity. Excavation-only JSON migrates using procedural reservoirs as its initial condition. A complete worker publication includes terrain geometry, a quantized reconstruction of liquid surfaces, and matching camera optics. The renderer retains the previous complete batch during regeneration. Local free surfaces use a shared Cartesian lattice, with terrain and ownership clipping. The surface reconstruction approximates the underlying cell volumes. It replaced a direct per-cell surface after the first Vulkan capture showed blocky liquid faces. The terrain query includes geological province and resistance when available, along with the origin of deposited material.

### Acceptance scenes

Locked restore, the isolated Release build and the full `--verify` run passed. The full verifier runs these checks alongside the generation, atlas, collision, landing, flight and atmosphere suite. `--verify-terrain` and `--verify-hydrology` run the focused scenarios.

| Scenario | Reproduction and outcome |
| --- | --- |
| 1. Excavation across neighboring chunks | The thin-roof and adjacent-cut topology checks pass. |
| 2. Excavation between different LODs | Coarse and fine meshes share cut segments. Maximum nearest-vertex error 0.624 µm. |
| 3. Excavation across planetary coordinate regions | The cut crosses a cube-face seam with maximum nearest-vertex error 0.210 µm. |
| 4. Tunnel through multiple chunks | A 72 m swept excavation at roughly 68 m depth has continuous void and rendered walls in at least three fine patches. The gameplay mining ray can then extend it below the former depth limit. |
| 5. Sealed cave below sea level | The isolated component stays dry and sleeps. |
| 6. Open that cave to the ocean | An initially dry connected cave receives 0.455 m³ in 1.67 s on the low-gravity world and 0.469 m³ in 0.67 s on the Earth-radius world. |
| 7. Close the tunnel after partial flooding | The plug breaks connectivity and the cavity retains trapped water. Reopening resumes flow. |
| 8. Excavate beneath a lake | Seed 19 Earth and Titan fixtures transfer water and methane respectively, conserve volume and rebuild the water mesh. Regional river variants pass too. |
| 9. Create and remove a surface dam | The open-air trench measures 0.0000 m³ downstream while blocked and 3.0793 m³ after removal. |
| 10. Deposit into occupied liquid | The test reduces capacity in a wet cell and checks that the new solid excludes liquid. Displaced volume stays in the ledger. |
| 11. Change altitude during terrain and liquid modifications | Camera selection at 2 m, 300 m and 30,000 km retains edit coverage without mutating hydraulic state. Liquid seam error is under 0.69 µm at both tested radii. |
| 12. Unload and reload modified regions | The opposite-side camera evicts occluded edited meshes. The field and stored liquid regenerate on selection. |
| 13. Save and restore | World-session files round-trip edit order, volume, displacement, reservoir exchanges and wake state. Advancing original and restored worlds yields identical serialized state. |
| 14. Multiple radii and gravities | Hydraulic scenes run at 180 m / 1.62 m/s² and 6,371 km / 9.81 m/s². Field authority checks also run at one billion metres. |

### Diagnostics and reproduction

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet Desktop/bin/Release/net10.0/Desktop.dll --verify
New-Item -ItemType Directory -Force captures | Out-Null
dotnet Desktop/bin/Release/net10.0/Desktop.dll --hydrology-scene open --frames 60 --no-vsync --capture captures/open-cave.ppm
dotnet Desktop/bin/Release/net10.0/Desktop.dll --hydrology-scene trapped --terrain-slice captures/trapped-cave.json
```

The fixed-camera stages are `sealed`, `open`, `trapped`, `reopened` and `deposited`. Use `--radius 6371000` or `--gravity 1.62` to change physical parameters, and `--orbit-altitude` to inspect from above. The diagnostic JSON records scalar samples with planet-local positions, cube-sphere coordinates, tiles, LOD, solid and liquid occupancy, head and flow. It exposes stitch masks, the component at the slice center, edit operations, reservoir estimates and exchanges, memory, conservation and the last simulation step. The live Inspector shows mesh worker time, GPU vertex bytes and hydraulic counters. Hold **T** to deposit terrain in regular surface play.

### Model limits

- The implicit field, voxel capacity, portal aperture and rendered free surface are approximations. Passages narrower than the sampled apertures may require finer resolution.
- Air is freely vented and liquid compression is capped. The model covers seeded reference phases and local transport. Multiphase mixing, trapped-air pressure and time-varying ocean levels are outside this solver.
- Grid cost grows with the edited volume and active flow. The solver targets sparse local edits. Planetary-scale operations at metre resolution would require a coarser hydraulic tier and regional streaming of active cells.
- Natural cave detail tapers at the procedural volume boundary. Modified volumes keep their sampled geometry until the renderer can unload them beyond the horizon. Vulkan submit-and-wait timings include driver work and GPU execution.


### Final Vulkan measurements

Windows, NVIDIA GeForce GTX 1050, .NET 10.0.401 Release, 1280 × 770. Offscreen rows use 48 synchronized frames. The existing desktop instance remained open, so these runs describe observed timing with that workload present. The driver exposed no `VK_LAYER_KHRONOS_validation`. The capture path used physical Vulkan hardware.

| Scene | First settled present | Drawn triangles | Raw vertex buffers | Present p95 | CPU recording / submit and wait |
| --- | ---: | ---: | ---: | ---: | ---: |
| 180 m sealed cave | 897 ms | 70,035 | 43.0 MiB | 16.71 ms | 0.28 / 1.45 ms |
| 180 m open cave | 867 ms | 75,587 | 43.7 MiB | 16.69 ms | 0.25 / 1.61 ms |
| 180 m trapped cave | 986 ms | 74,067 | 43.5 MiB | 16.77 ms | 0.22 / 1.24 ms |
| Earth-radius open cave | 2,966 ms | 416,108 | 209.5 MiB | 16.68 ms | 0.86 / 1.79 ms |
| Matched seed 19 orbit | 975 ms | 38,082 | 44.2 MiB | 16.69 ms | 0.33 / 2.41 ms |

The final matched orbital image differs in three of 985,600 pixels, each by one 8-bit channel value. Offscreen recording plus execution increased from 2.47 ms to 2.74 ms in the single-run comparison. Raw vertex buffers decreased from 50.5 to 44.2 MiB. The final coarse edited-terrain probe measured 36,213 vertices and 7.68 MB allocated per build, versus 34,941 vertices and 7.66 MB at baseline. The final full verifier measured 13.94 ms per build, compared with 13.09 ms at baseline. Separate final runs ranged from 8.98 to 19.30 ms.

The two ocean-cavity grids occupied an estimated 230/232 KiB after the deposition test and measured absolute ledger errors of 5.684e−14 and 1.137e−13 m³. Final water seam errors were 0.562 and 0.688 µm at the small and Earth radii. Case allocations include verification mesh builds and serialization. They are separate from resident grid estimates.

The generated lunar flight smoke used `--system 9,0,0 --body 1793 --orbit-altitude 100 --no-session --frames 220`. The capture showed about 3 km above the rendered surface and 654 active surface tiles. It verifies the regional render path in a live system. The full headless suite separately verifies continuous descent, contact and lift-off.

The final captures are in the local ignored `captures` directory with prefix `terrain-hydrology-final-`. The simulator and diagnostics were built to an isolated Release output while the existing desktop executable was in use.
