# Planetary Destructible Terrain and Hydrology Architecture

## Objective

Investigate and resolve the existing terrain continuity and water interaction problems in the planetary engine.

Architectural refactoring is explicitly authorized where justified. However, preserve the existing planetary generation capabilities, visual quality, physical properties, deterministic seeds, and working rendering infrastructure.

The target is a scalable planetary terrain architecture supporting arbitrary excavation, caves, overhangs, seamless LOD transitions, persistent terrain modifications, and coherent water interaction.

## 1. Root cause investigation

Before implementing changes, reproduce and diagnose the existing issues.

Investigate:

- Terrain discontinuities between neighboring chunks.
- Terrain discontinuities between different LOD levels.
- Discontinuities across planetary coordinate boundaries.
- Terrain modifications that disappear or change when LOD changes.
- Inconsistent terrain sampling.
- Water clipping through solid terrain.
- Water discontinuities between chunks.
- Incorrect flooding of isolated underground spaces.
- Water behavior after excavation or terrain deposition.

Document the actual root causes. Do not assume that replacing the meshing algorithm alone will solve them.

## 2. Authoritative volumetric terrain representation

Evaluate adopting a procedural implicit scalar field as the authoritative terrain representation.

Reuse the existing planetary elevation and geological generation as the base field.

Support:

- Arbitrary three-dimensional excavation.
- Terrain deposition.
- Caverns and tunnels.
- Overhangs.
- Deterministic CSG operations.
- Material-aware terrain queries.
- Persistent modifications.

Distinguish approximate implicit fields from mathematically exact signed distance fields.

The rendered mesh must be derived from the authoritative field and must never become the authoritative terrain state.

Do not allocate dense voxel storage for entire planets.

Evaluate sparse voxel octrees, sparse bricks, spatially indexed CSG operations, and hybrid approaches for storing local modifications.

## 3. Seamless terrain meshing

Evaluate Marching Cubes combined with Transvoxel as the primary terrain meshing candidate.

Compare against the existing implementation and justify the selected approach.

Requirements:

- Canonical sample coordinates.
- Shared boundary samples.
- Ghost cells where required.
- Consistent interpolation.
- Consistent normal evaluation.
- Correct handling of ambiguous meshing configurations.
- Seamless transitions between adjacent LOD levels.
- Maximum supported neighbor LOD difference enforced by the hierarchy.
- Correct propagation of terrain modifications across chunk boundaries.
- Correct transitions between planetary coordinate regions.
- Stable terrain modifications regardless of camera distance.

Do not use skirts as the primary solution for volumetric terrain discontinuities.

Ensure asynchronous mesh regeneration does not expose incompatible neighboring mesh versions.

## 4. Planetary scalability

Preserve planetary-scale precision and performance.

Use procedural evaluation for unmodified regions and sparse storage for modified regions.

Evaluate a hybrid orbital surface and local volumetric terrain representation if necessary.

Both representations must derive from the same underlying terrain field and modification data.

Avoid abrupt geometry changes when transitioning between orbital, regional, and local representations.

Preserve deterministic random-access queries.

## 5. Independent hydrology architecture

Separate liquid state and simulation from terrain meshing.

Use the authoritative terrain field to determine solid occupancy and available liquid volume.

Evaluate three complementary hydrological scales:

### Global

- Oceans.
- Reference liquid levels.
- Planetary liquid inventories.
- Liquid phase stability.
- Large-scale reservoirs.

### Regional

- Drainage basins.
- River networks.
- Lakes.
- Flow accumulation.
- Regional liquid transport.

### Local

- Excavation-induced flooding.
- Underground water.
- Terrain obstruction.
- Liquid displacement.
- Dynamic local flow.

Define explicit coupling rules between these scales.

Do not duplicate liquid volume when transitioning between representations.

## 6. Hydraulic connectivity

Implement or evaluate a connectivity representation capable of identifying connected liquid-accessible spaces.

An empty underground cavity below sea level must not automatically contain ocean water.

Opening a connection to a reservoir must allow physically plausible flooding.

Closing a connection must preserve trapped liquid rather than arbitrarily deleting it.

Evaluate:

- Local flood fill.
- Connected components.
- Chunk boundary connectivity graphs.
- Reservoir connections.
- Incremental connectivity invalidation after terrain edits.
- Trapped air and pressure approximations where necessary.

Connectivity must not depend on rendered mesh visibility or camera position.

## 7. Local liquid simulation

Evaluate a sparse conservative grid-flux solver as the initial local liquid simulation candidate.

Support:

- Partial liquid occupancy.
- Gravity-directed flow.
- Approximate pressure-driven flow.
- Liquid conservation.
- Solid boundaries.
- Cross-chunk flux exchange.
- Stable time stepping.
- Reservoir boundary conditions.
- Liquid displacement during terrain deposition.
- Sleeping inactive regions.

Gravity direction must be derived from the planetary gravity field, not a universal world-down vector.

Avoid expensive global fluid simulation.

Do not introduce SPH or FLIP unless benchmarking demonstrates a concrete requirement that cannot be satisfied by a simpler solver.

## 8. Water rendering

Derive water surfaces from authoritative hydrological state.

Support consistent transitions between ocean surfaces, regional water bodies, and local volumetric water.

Prevent visible water inside solid terrain.

Do not rely exclusively on depth testing to conceal incorrect liquid occupancy.

Ensure terrain and water remain synchronized during asynchronous terrain regeneration.

## 9. Diagnostics

Provide inspection tools for:

- Scalar field slices.
- Chunk boundaries.
- Sample coordinates.
- LOD transitions.
- Transition cells.
- Modified terrain regions.
- Solid occupancy.
- Liquid occupancy.
- Hydraulic connectivity.
- Liquid pressure or head.
- Flow direction.
- Active fluid simulation regions.
- Reservoir exchanges.
- Liquid conservation error.
- CPU and GPU execution time.
- Memory usage.

## 10. Mandatory acceptance scenarios

Build reproducible validation scenes covering:

1. Excavation across two neighboring chunks.
2. Excavation across chunks with different LOD levels.
3. Excavation across planetary coordinate boundaries.
4. A tunnel intersecting multiple chunks.
5. A cave beneath sea level with no ocean connection.
6. Opening a tunnel between the cave and ocean.
7. Closing the tunnel after partial flooding.
8. Excavating beneath a lake.
9. Creating and removing a dam.
10. Depositing terrain into an occupied liquid volume.
11. Changing camera altitude during terrain and liquid modifications.
12. Unloading and reloading modified regions.
13. Saving and restoring modified terrain and liquid state.
14. Repeating tests on planets with different radii and gravity.

Measure geometric boundary errors, liquid conservation, performance, memory usage, and determinism.

## 11. Implementation strategy

Establish baseline measurements before refactoring.

Prioritize correctness in the following order:

1. Authoritative terrain field.
2. Chunk and LOD continuity.
3. Persistent terrain modifications.
4. Solid occupancy queries.
5. Hydraulic connectivity.
6. Local conservative liquid simulation.
7. Integration with regional and global hydrology.
8. Water rendering and optimization.

Use small, independently validated implementation stages.

Maintain compatibility with the existing C# and Vulkan architecture where appropriate.

Do not declare completion based solely on successful compilation or visually appealing screenshots.

Report actual validation results, known limitations, architectural decisions, and performance regressions.

The final result must provide a robust foundation for planetary exploration and terrain manipulation at planetary scale.