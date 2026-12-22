# Destructible planetary terrain and hydrology

The [project specification](TERRAIN_HYDROLOGY_SPECIFICATION.md) defines the scope and the fourteen acceptance scenes. This log records the gates and results. Resume at the first open gate. Run all existing verification alongside the focused acceptance checks before committing a milestone.

## Milestones

| Gate | Implementation and validation | Status |
| --- | --- | --- |
| Baseline | Preserve the original sources and record the live verifier, targeted failure reproductions and matched Vulkan measurements. | Verified |
| Terrain authority | Share field evaluation between collision, material queries and worker snapshots. Add ordered excavation and deposition, spatial indexing and backward-compatible persistence. Verify deterministic CSG and immutable snapshots. | Verified |
| Terrain continuity | Balance neighboring patches, share sample positions and face triangulation and stitch 2:1 volumetric boundaries. Keep edit detail independent of camera selection and publish complete mesh sets. Measure actual boundary positions and topology. | Verified |
| Hydraulic state | Compute sparse open capacity and face apertures from the terrain field. Account for procedural reservoirs, local flow, disconnection and displaced liquid. Verify conservation and gravity across regions. | Verified |
| Coupling, rendering and diagnostics | Persist liquid and terrain together. Integrate with the desktop simulation and Vulkan patch publication. Validate the acceptance scenes, matched rendered views, time and memory. | Open |

## Baseline investigation

- Surface meshes use their own elevation queries and omit terrain edits. The local mesher reconstructs density with a height-relative altitude and a tile-filtered excavation list. Collision samples the planet field using the queried position and a different edit lookup. Directly exercise each path in the baseline probe.
- `PatchStream` enables volume meshes within 47 m of the camera and gates their construction by clearance during descent. It never attaches an edit to a tile wider than 64 m, and tiles introduced during balance discard their edit data. Mixed-resolution stitch masks only affect heightfield geometry and water.
- The legacy water state attaches a source label to an excavation sphere. Overlap between excavation spheres propagates the label without occupancy validation along their connection. The sea and inland mesh routines independently reconstruct visibility from the label and heightfield. There is no state for partial flooding, disconnection, volume or displacement.
- Worker results are published as a set. Changes proposed during a build can still cause the renderer to publish an older complete set and sample the live CPU liquid state for the camera. Validate batch publication and camera liquid state together.

## Design decisions to validate

- Reuse the seeded geological field as an approximate implicit field. Its radial altitude, cave terms and CSG min/max composition give a meaningful sign and zero set. They do not give exact Euclidean distance to the combined boundary.
- Keep ordered operations in a sparse spatial index. Sparse voxel octrees or bricks would store approximations of analytic brush shapes and require interpolation and resolution policy. Use bricks for sampled occupancy and liquid storage, where discrete volumes and neighbor faces are part of the model. Retain operation ordering in save records.
- Compare the existing tetrahedral mesher with modified Marching Cubes plus Transvoxel. Transvoxel uses a fixed regular-cell face convention and 2:1 transition faces. The existing cube-sphere grid uses nonuniform radial layers and also meets heightfield patches, so topology must be shared at all three interfaces. Evaluate a conforming subdivision of the existing tetrahedra before introducing a second regular-cell mesher. [Transvoxel algorithm](https://transvoxel.org/)
- Continue to use the procedural ocean datum and regional basin/reach catalog as reservoir boundary conditions. Local state takes ownership of affected volumes. Record volume moved from a procedural representation when acquiring cells and net exchange across the interface. A disconnected cavity receives liquid only through open faces. Purely regional generation remains deterministic and inexpensive.
- Begin with conservative face flux from radial hydraulic head, including finite-capacity cells and a pressure approximation for displaced liquid. Keep stationary regions dormant. Measure aperture and conservation errors before considering more expensive solvers.

## Validation log


### Baseline

Locked restore, Release build and `--verify` passed on .NET 10.0.401. The suite includes four terrain radii from 64 m to one billion metres, 14 planet profiles and 4,096 generated systems. It did not exercise the following failing conditions.

Reproduce with `dotnet Desktop/bin/Release/net10.0/Desktop.dll --legacy-terrain-probe` from the baseline milestone commit.

| Check | Baseline measurement |
| --- | --- |
| Same-resolution excavation across a cube-face boundary | Maximum nearest-vertex error below 1 µm in the tested section. |
| 2:1 excavation across adjacent volume meshes | 0.877720 m maximum nearest-vertex error. The coarse face lacked the finer field samples. |
| Edited volumetric leaves at camera clearances near 2 m and 300 m | 2 and 0. Terrain meshing ignores the edit list in surface-only leaves. |
| Isolated cavity beneath the sea, then opened to it | Dry before opening. A full-height source label was assigned immediately on opening with zero elapsed simulation time. |
| Edited coarse mesh, single-thread mean of 40 builds | 34,941 vertices, 13.09 ms, 7,661,689 allocated bytes per build. |

Baseline Vulkan command used seed 19, `--terrain-v7 --atmosphere-reference Earth --terrain-comparison '-22.77554944,92.83408592' --orbit-altitude 72000 --view-elevation -88 --sun-elevation 35 --clear-skies --frames 80 --no-vsync`. GTX 1050, 1280 × 770, 420 active patches, 43,010 triangles drawn, 50.5 MiB raw vertex buffers. First settled present 880 ms, p95 present interval 16.68 ms and offscreen recording plus GPU execution 2.47 ms per frame across 48 frames. This is a matched orbital workload, separate from the edited mesh probe.

### Terrain authority

The planet's seeded height and caves remain the procedural base. Ordered analytic sphere and capsule edits compose with its field, including solid deposition and re-excavation. The edit index selects a cell width per brush bounds and looks up only occupied cells. Worker sampling and collision call the same field composition. Legacy spherical edit JSON restores without new fields. The gameplay mining brush still has its original reach and depth limit.

Release build and the full verifier passed. New checks at radii 180 m, 6,371 km and one billion metres compare 1,323 live, worker and serialized queries, test immutable snapshots, and exercise excavation, deposition and legacy JSON. The legacy flood labels remain in use pending the hydraulic-state milestone.

### Terrain continuity

The mesher retains the existing piecewise-linear tetrahedra and uses a conforming subdivision for 2:1 faces. A coarse radial face uses the two quads that its fine neighbors use, with the same lexicographic diagonal and interpolation. Adjacent radial layers use the same transition samples. An exact zero-altitude sample aligns intact volume geometry with the surface shell. The shared cave skin at a heightfield edge attenuates natural cave detail at the boundary. Edit footprints and their sampling halo remain volumetric across camera selection and balance splits. Dynamic radial layers extend below the original 36 m range where brushes require them. Edited cut normals use the field gradient before conversion to GPU floats. Surface skirts were removed.

`--verify-terrain` checks both cut edges and cut vertices, immutable persistence and camera selection. Maximum measured mixed-LOD vertex error was 0.624 µm and cube-face error 0.210 µm. Edited volume coverage persisted from 2 m through orbital clearance and back. A meshed 68 m-deep tunnel verifies coverage beyond the legacy volume. The full Release verifier passed. Its river regression still checks edit revisions and now requires modified tiles to keep their volumetric geometry.

The coarse cut benchmark used 36,213 vertices, 12.28 ms and 7,676,900 allocated bytes per build in the full verifier. On the matched GTX 1050 orbital capture, 985,600 pixels were identical to baseline. Raw vertex buffers fell from 50.5 to 44.2 MiB and drawn triangles from 43,010 to 38,082. First settled present was 724 ms, p95 present interval 16.71 ms and offscreen recording plus execution 2.73 ms per frame. These are single runs. The 0.26 ms offscreen increase is observed, with run-to-run variance unmeasured.

### Hydraulic state

The solver owns a sparse set of one-metre Cartesian cells across terrain tiles and cube-face regions. Capacity uses 64 solid-field samples per cell. Shared face apertures use 16 samples and check both sides of the face. Ordered flux exchanges volume at 30 Hz using radial hydraulic head and the planet's inverse-square gravity. Head in a saturated cell includes a bounded compressibility approximation. Reservoir sampling requires both an open portal and a point in the procedural liquid column. The ledger separates volume acquired when a cell changes ownership from flux crossing an open boundary. Reservoir IDs distinguish the ocean, lake basins and river reaches. Deposits first move displaced liquid along formerly open faces and retain any unvented volume for later redistribution. Portal invalidation and wake-up are confined to affected cells and neighbors. Dry air is freely vented in this model.

`--verify-hydrology` passed on 180 m / 1.62 m/s² and Earth-radius / 9.81 m/s² fixtures. Isolated caves remained dry and slept. On opening, the caves accumulated 0.455 m³ in 1.67 s and 0.469 m³ in 0.67 s respectively. Closing the shaft preserved trapped liquid, and reopening resumed inflow. Absolute ledger error was below 9e−14 m³. The grids in the full verifier used 619/611 cells and an estimated 256/260 KiB including cached apertures and wake sets. Last measured CPU steps were 0.63/0.32 ms. Full Release verification passed.

The legacy liquid mesh and swimmer query remain active until the coupling milestone replaces them together. The solver and its acceptance tests have no camera or Vulkan dependency.
