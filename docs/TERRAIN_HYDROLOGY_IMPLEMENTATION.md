# Destructible planetary terrain and hydrology

The [project specification](TERRAIN_HYDROLOGY_SPECIFICATION.md) defines the scope and the fourteen acceptance scenes. This log records the gates and results. Resume at the first open gate. Run all existing verification alongside the focused acceptance checks before committing a milestone.

## Milestones

| Gate | Implementation and validation | Status |
| --- | --- | --- |
| Baseline | Preserve the original sources and record the live verifier, targeted failure reproductions and matched Vulkan measurements. | In progress |
| Terrain authority | Share field evaluation between collision, material queries and worker snapshots. Add ordered excavation and deposition, spatial indexing and backward-compatible persistence. Verify deterministic CSG and immutable snapshots. | Open |
| Terrain continuity | Balance neighboring patches, share sample positions and face triangulation and stitch 2:1 volumetric boundaries. Keep edit detail independent of camera selection and publish complete mesh sets. Measure actual boundary positions and topology. | Open |
| Hydraulic state | Compute sparse open capacity and face apertures from the terrain field. Account for procedural reservoirs, local flow, disconnection and displaced liquid. Verify conservation and gravity across regions. | Open |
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

