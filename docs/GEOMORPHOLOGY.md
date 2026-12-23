# Regional geomorphology

Large solid worlds use a deterministic 64 × 64-per-face regional atlas once their radius exceeds 8,192 m. Its contribution ramps up through 65,536 m, while the original seeded field continues to provide continental variation, walking-scale detail, caves and excavation. Terrain mesh and collision evaluate the same double-precision planet-local field.

## Terrain inputs

System bodies use generated stellar age, equilibrium and atmospheric temperatures, gravity, core density, rotation, tidal lock, and bulk volatile fraction. Standalone presets use seeded age and class-dependent inventory. These parameters provide geological proxies rather than a full climate or tectonic simulation.

Cooling, volatile inventory and tidal heating select a crust regime and activity level. Material resistance and gravity affect structural support, erosion and crater shape. Atmospheric column mass suppresses impact preservation; atmospheric density gates wind erosion. Latitude, elevation and day/night heating shape regional temperature. The locked-world thermal pattern uses the planet-local +X axis as a nominal substellar point.

A derived `GeologicalProfile` exposes the resulting process potentials: crustal mobility, internal and tidal activity, crustal strength, impact and surface retention, historical water, fluvial, aeolian and glacial erosion, sediment availability and cryogenic activity. These values are heuristics derived from the planet inputs; they feed the regional atlas rather than a time-stepped geologic simulation.

The regional field also separates meso-scale (kilometre-to-hundred-kilometre) and local relief. Historical water potential drives warped, deterministic basin-scale channel and tributary cuts, with a smaller V-shaped incision pass and erosion scaled by structural relief and crustal strength. The regional drainage features are wider than atlas spacing; smaller channels are evaluated as continuous local detail. This is an analytic drainage approximation, not a flow simulation: it has no accumulated runoff, water bodies or temporal evolution. Excavation queries a deterministic 3D stratigraphy by depth and province, returning material and layer-specific resistance; excavated terrain is shaded from the same layer field.

Geological history is represented as three accumulated eras: an early crust-building phase, a middle erosional or depositional phase, and the present-day family. Early impact and volcanic eras adjust impact preservation and volcanic output; wet and sedimentary eras affect channel incision and deposits. The model is deterministic and does not advance through a time-stepped simulation.

The terrain mesh applies a smooth, multi-scale noise albedo tint and a subtle deterministic shading-normal tilt once per generated ground triangle. Fine physical scales keep facets visible at close range while broader scales carry tonal variation into distant LODs. Both are sampled from planet-local triangle centers and do not alter elevation, density, excavation or collision; water and cut surfaces retain their existing shading.

Seeded low-poly stones are placed from a fixed cube-sphere cell field, so their positions remain stable as terrain patches change LOD. Their density and shape variation have been increased, with occasional large boulders. Terran and ocean worlds also generate deterministic grass clumps and sparse flowers within 50 m; blades share the terrain tile's vertex buffer and draw call and are streamed only on nearby, small patches. Rocks and grass disappear over water and at excavated footing. Surface props stream out to about 220 m independently of volumetric cave detail. No crystal props or crystal-field biome remain.

## Terrain stages

1. A cube-sphere atlas stores shared edge and corner samples for all six faces.
2. Fifteen seeded crustal provinces provide resistance, uplift and relative motion. Boundary stress creates compression and extension; province interiors grade into plateaus and plains.
3. Volcanic fields, crater bowls and rims, ice deposition, wind erosion, dunes and escarpments contribute to the regional height field.
4. Regional elevation, roughness and historical drainage channels are interpolated at query time. There is no runoff accumulation, flowing water or lake generation.
5. Depth queries select continuous material strata and resistance for excavation; these fields do not alter the terrain density or edit history.
6. The ocean, where present, is a static sphere at the planet's configured sea datum. Rendering clips it against the terrain surface, including edits. It is the only generated surface water; there is no hydraulic grid or local flooding simulation.

Terrain generator v8 removes the drainage/channel generation that previously ran across the full regional atlas. The development-machine verification measured Earth-radius seed 19 creation at about 0.29 seconds for v8, compared with about 15.1 seconds for the previous drainage-based version. Versioned terrain selectors remain available for controlled legacy comparisons; v4–v7 do not restore rivers or water simulation.

## Inspect and reproduce

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run --project Desktop -c Release --no-build -- --verify
dotnet run --project Desktop -c Release --no-build -- --seed 19 --terrain-v8 --atmosphere-reference Earth --geomorph-maps captures/terrain-maps
dotnet run --project Desktop -c Release --no-build -- --seed 19 --radius 6371000 --orbit
```

Open **Inspector → Geomorphology** to inspect regional contributions below the orbital center or at the player's feet. The headless map command exports province-family and process layers, including elevation, provinces, uplift, ridges, erosion, glaciation, volcanism and impacts.

Verification checks repeatable strata and layer resistance, rendered mesh positions against the authoritative CPU height field, shared per-triangle shading and the GPU vertex input stride.

Use **--terrain-v4** for a controlled comparison with the original height field. Saved world records retain their terrain version and excavation brushes; terrain v8 is used for new worlds.
