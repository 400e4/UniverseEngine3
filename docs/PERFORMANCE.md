# Planetfall performance

The measurements below include current terrain streaming behavior. Generator v8 removes the full-sphere drainage graph and channel index; on the development machine, Earth-radius seed 19 generation dropped from about 15.1 seconds on v7 to 0.29 seconds on v8.

## Terrain and rendering decisions

| Decision | Why it fits the prototype | Cost and limits |
| --- | --- | --- |
| Evaluate a seeded density field on demand | The galaxy can describe many bodies cheaply. The active planet does not require a global voxel allocation. | Generating and meshing newly selected patches takes CPU time. Only the active body has rendered terrain. |
| Use an altitude-scaled, balanced cube-sphere quadtree | Orbital approaches progressively refine with altitude; neighboring leaves are balanced to at most one LOD level apart, and coarse edges insert vertices matching finer neighbors. The ship switches to the surface camera below 10 km. Volume meshes are deferred until within 85 m. At touchdown, levels can reach the nominal finest 17 m patch width (level 20 for Earth radius), while only a local subset reaches it. | Selection uses a geometric distance heuristic. Skirts remain as a fallback for unmatched edges and detail can change visibly as the camera moves. The active set has a hard limit of 4,096 patches. |
| Keep volumetric meshing local | The regular patch is a 16×16 heightfield grid. Near the player, finest-level patches with centers within 47 m by the angular-distance estimate sample 29 radial levels from 36 m below to 4 m above the surface. Samples straddle the original ground by 12.5 cm to avoid overlapping faces at cave and excavation rims. The mesher skips all-solid and all-empty cells, handles intact ground as a quad, and uses marching tetrahedra for mixed cells. | Local caves, overhangs and excavation need more triangles and meshing time. Distant terrain and orbital views omit this detail. Excavation reaches about 31 m below the original surface. |
| Reuse live patches and stream new work in batches | Up to four CPU workers build missing meshes from immutable edit snapshots. Up to 24 meshes are uploaded per frame. The current set stays visible until its replacement is ready. Camera movement triggers progressively more frequent selection updates as altitude decreases. The approach streams from the moving camera and can hold above the site until volumetric coverage exists. | Throughput depends on mesh size as well as count. Old and incoming GPU buffers can coexist during a transition. Large batches can extend the final approach even when the settled frame rate is smooth. |
| Key excavation rebuilds by tile and edit revision | The simulation indexes spherical edits in 16 m cells. Candidates for a volumetric tile are filtered against its wedge. Only tile keys affected by an edit need replacement. The controller and mining ray query the same editable density field at 120 Hz simulation steps, independently of GPU upload timing. | Visible terrain can briefly lag collision after mining. Returning to a visited planet restores its edit state and streams its meshes again. Edits are held in memory for the session. |
| Draw camera-relative meshes with reverse-Z depth | The simulation, camera and tile origins use double precision in planet-local metres. The GPU receives tile-local vertices and camera-relative offsets in float precision. This keeps first-person motion usable even at Earth radius. | The current renderer issues one draw per visible patch. CPU sphere-frustum and conservative horizon tests avoid many draws, but culled patches still occupy the active mesh buffers. |
| Render only the fixed-radius planetary sea | The sea surface is generated as a sphere at the profile's liquid datum, clipped against terrain and terrain edits. Underwater terrain fragments use Beer-Lambert attenuation and in-scattering based on camera-to-fragment distance. | No water grid, river/lake mesh, or per-pixel raymarch is used. Newly excavated inland cavities remain dry. |
| Instance cloud geometry with a bounded cube-sphere quadtree | Closed cloud banks use 20, 80, or 320 triangles in up to three draws. The quadtree shares the terrain's projected patch-width split and culling tests. Surviving dither samples write depth before the sky pass. | The visible list is capped at 2,048 banks, with up to 96 at the highest detail. The spherical lobes are merged when the shared mesh templates are built. |

### Cloud renderer comparison

Vulkan on a GTX 1050 at 1280 × 770. The same Earth surface camera showed 737,040 terrain triangles in all three offscreen runs. Each run warmed up the renderer, then submitted six batches of 30 frames and waited for the device after each batch. The timings include CPU command recording and GPU work on an offscreen framebuffer. The runs excluded swapchain presentation, UI, and pixel readback.

| Earth surface | Mean offscreen frame time |
| --- | ---: |
| Previous volumetric renderer | 37.45 ms |
| Instanced clouds, 322 instances and 15,080 cloud triangles | 3.06 ms |
| Current renderer with `--clear-skies` | 4.19 ms |

The depth written by the cloud pass lets the sky skip covered pixels. In this view the saved sky work outweighed the cost of drawing the cloud geometry. Windowed tests presented at approximately 60 FPS on the Earth surface, at the Martian sunset, and in the miniature mining demo after one terrain edit. The previous windowed runs presented at about 26, 40, and 12 FPS in those scenes. The Khronos validation layer was unavailable on the capture machine.

The biggest measured gap is the first surface load and its memory footprint. The current flat-shaded mesh stores three 40-byte vertices per triangle. The byte counts below cover the requested live vertex buffers. They exclude upload staging, CPU arrays, driver allocations, depth and color buffers, and overlapping buffers during a transition.

## Earth-radius test world

**Seed 19** generates a fictional Terran planet with a **6,371 km radius** and **9.81 m/s²** surface gravity. Start in orbit, rotate the view to place a landing site under the center reticle, and hold **Hold to land** or **Space**. The camera keeps the selected site centered, slows near the ground, and can hold about 18 m above the walking camera while nearby meshes finish. Release the control to inspect a particular LOD stage. After touchdown, press **F1** for mouse-look and movement. Aim down and hold left mouse to excavate.

```powershell
dotnet restore --locked-mode
dotnet run --project Desktop -c Release -- --seed 19 --radius 6371000 --orbit
```

## Measured Vulkan run

Windows 10, Intel Core i7-7700HQ, NVIDIA GeForce GTX 1050, .NET SDK 10.0.401, Release build, 1280×770 window. Each row is one fixed-camera run with 240 consecutive settled presents. The ImGui sidebar was hidden, and VSync was requested off. Present intervals still clustered around 16.7 ms on this desktop, so these numbers describe observed presentation cadence. They cannot establish the GPU ceiling. No separate GPU timestamp or dedicated long-distance traversal benchmark was taken. These measurements use generator version 2. Version 3 adds regional relief and may select a different landing site, which changes patch and triangle counts for the same seed.

| Scenario | First settled present | Active patches | Drawn patches | Triangles drawn | Raw vertex buffers | Mean / p95 present interval |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Orbit | 306 ms | 96 | 64 | 81,920 | 14.1 MiB | 16.67 / 16.83 ms |
| Surface at spawn | 3,803 ms | 2,475 (179 volumetric) | 817 | 1,310,370 | 316.7 MiB | 16.73 / 16.83 ms |
| After one excavation | 74 ms from the edit | 2,475 (179 volumetric) | 380 | 991,086 | 316.8 MiB | 16.67 / 16.81 ms |

For orbit and surface, the streaming timer starts immediately before the desktop loop, after window, GPU pipeline and initial root-patch setup. The excavation timer starts just after the brush is applied once the surface has loaded. The mining camera is pitched downward to aim at the ground, so its draw counts cannot be compared directly with those of the horizontal surface view. Present intervals include the game loop and presentation blocking. Framebuffer capture occurs after the measurement.

### Reproduce the measurements

```powershell
dotnet build -c Release --no-restore
New-Item -ItemType Directory -Force captures | Out-Null
dotnet run --project Desktop -c Release --no-build -- --seed 19 --radius 6371000 --orbit --frames 240 --no-vsync --capture captures/earth19-orbit.ppm
dotnet run --project Desktop -c Release --no-build -- --seed 19 --radius 6371000 --frames 240 --no-vsync --capture captures/earth19-surface.ppm
dotnet run --project Desktop -c Release --no-build -- --seed 19 --radius 6371000 --mine-demo --frames 240 --no-vsync --capture captures/earth19-mine.ppm
```

# Approach refinement

The terrain renderer publishes complete, stitched intermediate camera LOD selections one level at a time when a body first streams in. Local unedited volumetric terrain waits until the requested camera resolution is reached; edited terrain still receives the resolution required by its edits. This reduces the initial root-to-deep-terrain jump but builds additional intermediate meshes, so a fast moving approach can still outpace streaming. A stationary 10 km altitude Earth-radius Terran capture reached 498 active patches in 3.5 seconds on a GTX 1050; this short capture is not a moving-camera benchmark. A continuous in-flight visual and frame-time check remains necessary.

Small saved edits are excluded from rendering selection until the camera approaches their conservative bounds; the authoritative terrain field and saved records remain intact. Edit refinement also respects the intermediate LOD cap, and the renderer finishes each selected batch set before selecting again. An automated held-descent trace with the existing seed 19 Earth-radius session on a GTX 1050 progressed from LOD 2 at orbit to LOD 10 at 196 km, LOD 16 at 3 km, and LOD 20 at 199 m. Before this change, saved edits forced LOD 20 and 40 volumetric patches at orbit. This trace programmatically holds the descent control; it is not an interactive keyboard or frame-time benchmark. Intermediate meshes temporarily omit edits until their brush-scale tiles are ready, so a fast close approach can still show an edit appearing late.
