# P2 ??? Planetary Landscape Identity

## Implementation record

P2 extends the P1 environmental fields and the existing `Planet` / `Geomorphology`
surface path. It does not add a second planet generator. New worlds use terrain v10;
v9 remains available for saved worlds and matched comparisons. The generator version
is part of terrain persistence compatibility because saved deformations depend on the
generated datum.

### Implemented in the current working tree

- Added deterministic analytic volcanic cones with summit calderas. Their frequency
  responds to geological activity, tidal heating, and lava class; relief responds to
  gravity support, activity, planet scale, and seed.
- Added deterministic flat-topped mesa provinces. Their occurrence responds to wind,
  sediment availability, historical water, and desert class; their height responds to
  gravity support and scale.
- Feature centers and dimensions derive from body seed and are evaluated on the
  existing cube-sphere geomorphology field. They are not tied to patch order or LOD.
- Both operators contribute to `Planet.Height`, so collision, rendering, placement,
  and terrain edits share the same generated surface. Existing ocean clipping and
  legacy saved terrain versions remain on the same authority path.
- Existing deterministic rock placement now selects three different procedural mesh
  silhouettes from local geological provinces: tapered basalt columns for volcanic
  regions, stepped layered profiles for sedimentary and aeolian regions, and clustered
  crystal prisms for cryogenic regions. Other regions retain perturbed boulders.
  Family choice is shared by instances and depends on body seed, province and class.
- Added a seed-stable planetary flora catalog with stable species IDs and distinct
  conifer, broad-canopy, shrub, fungal, and succulent definitions. Environmental suitability
  selects a species per deterministic candidate; the parametric mesh generator now
  produces narrow layered crowns, broad canopies, low shrubs, fungal caps, and a
  squat, wide succulent crown. Succulents are selected in biologically suitable arid
  desert regions.
- Flora placement now runs on all solid-surface classes and uses biological and biome
  suitability to leave sterile terrain empty. Arid biome weight contributes to plant
  suitability where the environmental model supports life.
- Added `--monochrome-terrain` to render the solid surface in grayscale while retaining
  normal lighting and relief, for geometry-led comparisons.
- Extended the existing planet inspector with the current geological province, dominant
  geological asset family, active environmental instance count, and stable flora catalog
  IDs with height and crown scales.
- Filtered per-facet normal perturbation and the 3.5 m, 22 m, and 900 m tint bands by
  physical mesh sample spacing. Coarse patches no longer sample unresolved surface
  frequencies; fine patches retain their authored close-range variation. The fragment
  shader also blends facet lighting toward radial lighting when the facet falls below
  screen-space resolution.
- Strengthened class-conditioned shape operators: Terran ridges respond to the mobile
  crust field; desert dunes use a warped directional profile; airless worlds retain
  stronger analytic crater relief; icy worlds carve broad warped glacial troughs; and
  lava worlds amplify volcanic relief. These remain deterministic analytic fields.
- Added a terrain v10 selector and kept v9 and v8 separately selectable. P2 features
  are gated to v10 so older saved terrain keeps its previous generated elevations.
- Biome landing search evaluates generated terrain slope at a 96 m stencil rather
  than relying on only the regional geomorphology slope sample. The inspector command
  reports both local and regional slope values for the selected site.
- Added verifier coverage for v10 vs v9 terrain change, stable v9 samples, and
  within-class seed diversity across Terran, desert, airless, ice, lava, and ocean.

### Validation recorded so far

- Release solution build: passed with zero warnings and errors.
- Full `Desktop --verify`: passed after retaining the v8 pre-rock version in the
  existing outcrop compatibility checks. This covers terrain authority, persistence,
  cube-face continuity, LOD boundaries, environmental placement, traversal, and the
  existing system and flight verifiers.
- Full `Desktop --verify` passed again after geological asset family integration,
  including the existing repeatable mesh and edit response checks.
- Full `Desktop --verify` passed after flora catalog integration. The verifier checks
  that the four catalog species have unique stable IDs and distinct palettes; existing
  environmental mesh checks confirm deterministic output and local edit response.
- The verifier also samples one planet's environmental field and confirms the stable
  selection path produces at least three flora morphologies across that body.
- Release build and full verifier passed with the monochrome diagnostic option added.
- Release build and the full verifier passed after class-conditioned morphology and
  LOD-aware facet filtering. New verifier assertions require each representative
  class to differ geometrically from Terran at the same seed.
- Release build and full verifier passed after adding the succulent catalog entry and
  its low, wide mesh proportions. Stable ID and palette checks enumerate all catalog
  morphologies; environmental sampling checks multiple selected families and repeatable
  plant geometry in the strongest biologically suitable arid region.
- Captured six v10 class comparisons on the GTX 1050 at 1280x770, seed 19, radius
  6,371 km, direction 15.230053,-132.445507, altitude 45 km, 120 settled frames,
  VSync off, clear skies and monochrome terrain. The fixed camera and settings match;
  the requested class varies. All presented 60 FPS. The Terran, desert, airless, ice,
  lava, and ocean views had 696, 699, 696, 696, 699, and 690 active patches, with
  67.6, 54.5, 54.3, 64.9, 63.4, and 107.6 MiB raw vertex buffers respectively.

![Monochrome seed 19 planetary class captures at 45 km](evidence/p2/seed19-v10-monochrome-classes-45km.png)

The first comparison exposed unresolved facet tint and normal bands. After filtering
those bands by patch sample spacing, the repeating pattern is substantially softer;
the updated montage above uses the filtered build. Terran, desert, airless, and ice
still do not show clear class-specific province silhouettes at this camera and scale.
Lava and ocean look different, but this is not enough for P2 visual acceptance. The
six recaptures held 60 FPS except lava at 59.5 FPS (16.89 ms p95); this short sample
does not establish a traversal performance result.

### Shared high-contrast site

The verifier searches a fixed Fibonacci sample for the direction where the six
same-seed classes have the largest elevation range. For seed 19 this is
55.410679,-178.260660, where the sampled range is 6,036.2 m. All six classes were
recaptured at that exact direction with the same 45 km altitude and grayscale
materials. The comparison shows stronger class-dependent local shapes than the first
site, though the ice panel intersects liquid and the captures still need a broader
multi-site silhouette review.

![Monochrome classes at the shared high-contrast site](evidence/p2/seed19-v10-monochrome-classes-high-contrast-site.png)

The same fixed camera was also captured for Terran seeds 19, 314, and 2026 at both
45 km and 9 km. Each run used the GTX 1050, 1280x770, v10, grayscale solid terrain,
clear skies, and 120 settled frames. All six runs held 60 FPS. The 45 km captures
had 576/564/561 active patches and 54.1/51.4/56.3 MiB raw vertex buffers; the 9 km
captures had 837/729/723 active patches and 74.6/64.3/69.4 MiB. At 9 km, seed 19
shows broad rough regions while seeds 314 and 2026 are smoother at the same site.
This demonstrates within-class geometric variation at the sampled site, though the
45 km panels still share repetitive facets and the three seeds do not establish the
full distribution of Terran landscape silhouettes.

These six panels were recaptured after `--monochrome-terrain` was changed to disable
environmental assets, atmospheric scattering, and clouds. Every run reported zero
active environmental objects and zero cloud instances. Across the six runs, capture
execution ranged from 2.13 to 2.56 ms/frame; the p99 present interval ranged from
16.72 to 18.28 ms. These are fixed-camera samples and do not measure traversal.

![Terran seed diversity at 45 km](evidence/p2/terran-seed19-314-2026-monochrome-45km.png)

![Terran seed diversity at 9 km](evidence/p2/terran-seed19-314-2026-monochrome-9km.png)

### Close geological asset preview

The `--rock-preview` camera now approaches the selected five-metre outcrop from an
oblique angle. A seed 19, Earth-radius Vulkan capture shows the layered sedimentary
mesh family as a recognizable stepped silhouette. It ran at 59.2 FPS after 120
settled frames, with 822 active patches, 238 drawn patches, 340,324 triangles, and
113.9 MiB raw vertex buffers. The present interval p99 was 42.00 ms, so this isolated
capture is not a traversal performance result. The asset is off-center and its ground
contact is not clear in this frame; it proves mesh morphology only, not placement or
landscape composition.

![Seed 19 layered geological asset preview](evidence/p2/seed19-layered-rock-oblique-preview.png)

### Volcanic cone sampling diagnostic

`--volcano-preview` frames the largest deterministic cone for a fixed seed. This
exposed two issues in the first profile: Earth-radius cones were hundreds of
kilometres wide for roughly one kilometre of relief, and the regional 65-by-65
geomorphology samples could erase narrower cone profiles. Cone dimensions are now
bounded to landscape scales, their flanks use a tapered profile with a caldera rim,
and their height contribution is evaluated analytically by the shared terrain query.
The seed 19 Lava fixture produces a 40.0 km radius, 6.5 km nominal height cone
(5.1 km sampled relief with its caldera depression). A verifier checks deterministic
peak relief and confirms that the cone changes authoritative surface height beyond
the regional node spacing. A compact per-node candidate mask avoids evaluating all
cones for ordinary height queries.

The targeted 120-frame GTX 1050 capture held 60 FPS, with 1,014 active patches, 248
drawn patches, 207,291 triangles, and 130.0 MiB of raw vertex buffers. This frame
still does not show a sufficiently clear cone silhouette, so it is diagnostic
evidence only and does not meet the monochromatic landscape acceptance criterion.
The full verifier measured 870 ns per v10 height query, down from 967 ns before
candidate masking but above an earlier 831 ns run. This is not a controlled baseline
comparison and does not establish a performance claim.

### Close flora and mixed asset preview

The `--flora-preview` diagnostic selects a deterministic Forest biome and moves the
vegetation clearing away from the camera. It also anchors the requested sun elevation
at that selected site. Seed 2026 at Earth radius shows conifer, broad-canopy, shrub
and ground vegetation alongside layered rocks. The frame held 60 FPS after 120
settled frames, with 1,707 active patches, 555 drawn, 802,416 triangles, 251.2 MiB
raw vertex buffers, and 1,883 environmental objects in active patch meshes. This is
an asset-family inspection frame, not a composition acceptance result: the flora is
sparse, one large mound dominates the background, and the scene still needs better
regional composition and closer species silhouettes.

![Seed 2026 Forest flora and geological assets](evidence/p2/seed2026-forest-flora-preview.png)

An additional 9 km Terran view reveals that the smooth monochrome comparison was
masking strong per-face material variation: in normal color, the terrain still reads
as dense camouflage. The surface-object count is zero at this altitude, so it does
not validate flora. This capture is included as a known failure, not as acceptance.

![Seed 19 Terran at 9 km showing unresolved material variation](evidence/p2/seed19-terran-9km-unfiltered-material.png)

The renderer now interpolates generated terrain albedo across each triangle's vertex
colors rather than holding one material color flat across the face. Liquid and prop
materials remain constant per face. A repeated 9 km capture is softer, but aliasing
and an obvious central LOD transition remain, so the visual acceptance is still unmet.
- Geomorphology verifier reports v10 median peak-to-peak relief of 76.6 m at 600 m
  extent and 739.6 m at 140 km extent for the seed 19 Earth-radius Terran sample.
  The v4 comparison values were 56.2 m and 573.6 m. Terrain construction measured
  37.5 ms and 3.79 MiB allocated for v10 in the latest verifier run. These measurements
  cover generator construction and height samples, not full rendering performance.
- Matched Vulkan captures were rendered on an NVIDIA GeForce GTX 1050 at 1280x770,
  seed 19, Earth-radius Terran, fixed direction 15.230053,-132.445507, orbit altitude
  45 km, 120 settled frames, VSync off. The same view was captured with v9 and v10.

| v9 | v10 |
| --- | --- |
| ![Seed 19 Terran v9 at 45 km](evidence/p2/seed19-terran-v9-45km.png) | ![Seed 19 Terran v10 at 45 km](evidence/p2/seed19-terran-v10-45km.png) |

Both captures retain a strong, repetitive triangular surface pattern. The added
landforms do not yet read clearly in this view, so this comparison does not satisfy
the visual identity acceptance criteria. At 45 km altitude, v9 and v10 each held
60 FPS; first settled present took 3.41 s / 3.46 s, with 696 active patches and
68.1 / 67.6 MiB raw vertex buffers. Capture-only Vulkan execution was 2.65 / 2.59
ms per frame. The small sample does not establish a sustained traversal regression.

### Remaining P2 work

The milestone is not complete. The existing crater, regional ridge, residual drainage,
and dune fields still need class-by-class geometric review. Three Terran seeds show
site-local difference at 9 km but do not yet prove a distribution of recognizable
regional silhouettes. Geological families now have distinct meshes, but composition
tuning, landmark scale, and broader rendered checks remain. Flora catalogs include
conifer, broad canopy, shrub, fungus, and succulent forms; multi-seed family
composition and close-range rendered review remain. Multiscale material filtering,
descent and traversal performance comparisons, and visual confirmation of distinct
landform silhouettes remain outstanding. Do not infer those results from the
headless verifier.

### Continuous descent sample

The built-in held-descent trace was run from 90 km to the surface on the GTX 1050 at
1280x770, seed 19, Earth-radius Terran, VSync off, with periodic captures enabled.
The v9 and v10 runs reached zero altitude in about 14.2 seconds. Both sampled 59.9
FPS mean with 16.70 ms mean presents. v9 recorded 16.73 ms p95 / 16.84 ms p99; v10
recorded 16.70 ms p95 / 16.75 ms p99. At the end both had 834 active patches, 36
volumetric patches, 36 drawn patches, 178,209 triangles, 111.8 MiB raw vertex
buffers, and 663 environmental objects. v9 had one readiness gap near 10 seconds;
v10 remained ready through that point. Because this trace captures images during the
sample and the display cadence stayed near 60 Hz with VSync off, the timing is a
short directional comparison rather than a hardware-independent performance claim.
