# Planetfall

Planetfall is a from-scratch C# and Vulkan prototype for walking and excavating seeded planets. Solid worlds have radial gravity, faceted terrain, caves and, depending on the profile, water or lava. Giants have a banded cloud deck and an orbital camera.

## Run

Install the .NET 10 SDK and use a desktop with a Vulkan-capable GPU and driver. The build restores its windowing and shader dependencies from NuGet.

```powershell
dotnet restore --locked-mode
dotnet run --project Desktop -c Release -- --seed 12345
```

The ImGui sidebar opens at launch. **Presets** keeps the standalone seed, radius and class controls for terrain testing. **System** opens a generated star and its bodies by galactic coordinate. Returning to a visited planet or moon restores its in-session terrain edits.

The **Inspector** tab shows the selected planet's seed, class, radius, gravity, atmosphere and liquid level. It also shows live streaming, triangle and excavation counts, plus position and ground contact when on the surface. In orbit, rotate until the center reticle is over your landing site. Hold **Hold to land** or **Space** to descend with that spot centered. Release to stop and continue holding to resume. The sidebar shows the remaining drop, descent speed and deepest loaded LOD. After touchdown, press **F1** to walk and mine.

| Control | Action |
| --- | --- |
| Mouse | Look |
| WASD | Walk |
| Left Shift | Sprint |
| Space | Jump, hold to swim up, or hold to descend onto the centered target |
| Hold left mouse | Excavate where the reticle points |
| Hold T | Deposit terrain where the reticle points |
| Tab | Return to orbit or abort an approach with the sidebar closed |
| Right mouse drag / arrow keys | Rotate the view around the planet in orbit |
| R | Respawn at the landing site |
| F1 | Open or hide the planet browser |
| Escape | Leave mouse-look for the browser, or dismiss the browser |

Look down within a few metres of the ground and hold the left mouse button to dig. The starting heading points toward the nearby generated cave system. The onboard light illuminates surfaces in view.

The seed selects the planet class as well as the terrain. Seed 12345 produces a rocky world, seed 73 an ocean world, and seed 22 an ice giant. Ocean worlds have a submerged seabed with a few small seeded islands and a dry starting point. Use `--class` to override the seed's class when testing a profile.

```powershell
dotnet run --project Desktop -c Release -- --seed 73 --orbit
dotnet run --project Desktop -c Release -- --seed 12345 --radius 6371000
dotnet run --project Desktop -c Release -- --seed 22
dotnet run --project Desktop -c Release -- --seed 73 --class Ice
dotnet run --project Desktop -c Release -- --help
```

The supported radius runs from 64 m to 1 billion m. Preset radius and surface gravity can be set independently. Large solid worlds blend continental shapes with seeded ridges and valleys on fixed scales of hundreds of metres to about a kilometre. Nearby topography stays visible while the horizon follows the actual planet radius. Built-in profiles cover rocky, desert, ocean, ice, lava, iron, carbon, Terran, airless, steam, gas giant, hot Jupiter, ice giant and sub-Neptune worlds.

## Stellar systems

```powershell
dotnet run --project Desktop -c Release -- --system 9,0,0 --body 4
dotnet run --project Desktop -c Release -- --system 9,0,0 --body 1793
dotnet run --project Desktop -c Release -- system inspect 9,0,0 --json
dotnet run --project Desktop -c Release -- system query 0,0,0 --spectral G --family Rocky --habitable-orbit --atmosphere --min-moons 1 --belt --limit 5
dotnet run --project Desktop -c Release -- system query 0,0,0 --hot-jupiter --scan 4096
```

`--system X,Y,Z` starts in free flight from the initial planet or moon. Launch with `--system-preview` to open the orbit map first. Use **System** to enter signed integer coordinates and a galaxy seed (0 by default), then **Load system** to inspect its descriptors. **Search** scans coordinates along positive X, and selecting a match opens its system details. **F** leaves the preview and resumes free flight in the loaded flight scene. `system inspect` and `system query` run headlessly. `system --help` lists the query filters and options. Planet-level filters such as family, atmosphere and habitable orbit must match the same planet. Moon and belt filters apply to the whole system. A habitable-orbit match means the entire orbit lies within the thermal interval.

### Live orbit preview

```powershell
dotnet run --project Desktop -c Release -- --system 9,0,0 --system-preview
dotnet run --project Desktop -c Release -- --system 9,0,0 --body 1793 --system-preview
```

Open **Orbits** or choose **Preview orbits** from **System**. The face-on map shows moving bodies, their orbit paths and asteroid belts. Select a planet and choose **Moon orbits** for the planet-centered map. Scroll to zoom around the pointer, right-drag to pan, and use **Fit orbits** to restore the full view. The clock starts at **Real time (1×)**. Choose a faster rate or use **Pause universe** to hold the current positions.

Map distances use a linear scale in AU or km, with fixed-size body markers for legibility. `KeplerianOrbit.PositionAtTime` returns a parent-relative position in metres on the same ellipse used to draw the guide. `StellarSystem.TryGetPosition` returns a star-centered position and adds the parent planet's motion for moons. The preview propagates fixed two-body orbits from the generated epoch. [JPL orbital position equations](https://ssd.jpl.nasa.gov/planets/approx_pos.html).

### Continuous system flight

```powershell
dotnet run --project Desktop -c Release -- --system 9,0,0 --body 7
dotnet run --project Desktop -c Release -- --system 9,0,0 --body 1793 --orbit-altitude 100
```

Steer with the mouse or arrow keys. Use **WASD** for forward and sideways thrust, **E/Q** or **Space/Ctrl** to rise and descend, **Shift** to boost, and **B** to brake. Aim at a body and fly toward it, or press **G** to guide toward the body under the reticle. You can also cycle the destination with **Tab** and press **G** to guide there. Within 1 km of a solid surface, press **L** for assisted landing. Once landed, press **F** to exit and walk; press **F** within 25 m of the parked ship to board again. **E** or **Space** lifts off. **F1** opens flight controls for destinations and orbital time. Giants and stars are flyby destinations, and belt destinations are entry points in their generated annuli.

The ship has one continuous double-precision pose. Nearby terrain automatically becomes the detailed reference as the ship approaches, and swept collision brings it to rest at the surface. The universe clock advances stellar orbits and planetary rotation. Choose 1×, 10×, 60×, 600×, or 1200× or pause universe time from **Flight controls** or **Orbits**. At 1200×, a 24-hour local day takes about 72 seconds. Cloud and liquid animations, gameplay controls, movement, landing, and mining timers run in real time. The same simulated star object drives both sky rendering and surface illumination, so its visible motion matches the selected universe time scale. Their gravity contributes to unpowered ship motion, while a hysteretic sphere-of-influence selection identifies the dominant nearby body. Generated belts include a bounded, deterministic sample of orbiting asteroids for the live scene; distant asteroid populations are not individually simulated. Other worlds use lit spherical representations with procedural surface shading. Manual thrust cancels guidance. Ship acceleration and braking scale for interplanetary travel and close terrain.

`StellarSystemGenerator.Generate(new StellarSystemLocation(new GalacticCoordinates(x, y, z), galaxySeed))` returns a versioned system with immutable planet, moon and belt descriptors. Coordinates and the galaxy seed produce a stable 64-bit seed, and SplitMix64 supplies the random draws. Planet IDs refer to formation slots. Moon IDs encode the parent slot and moon slot, so removing inner planets during migration leaves the remaining IDs intact.

The model scales luminosity as stellar mass to the power 3.5. A 1,500 K blackbody threshold sets the dust sublimation radius. The habitable interval is 0.95–1.37 times the square root of luminosity in AU, and the frost line is at 2.7 times that scale. Metal-rich disks have higher odds of forming gas giants. [Main-sequence stars](https://openstax.org/books/astronomy-2e/pages/18-4-the-h-r-diagram), [dust sublimation](https://www.cambridge.org/core/journals/publications-of-the-astronomical-society-of-australia/article/rosetta-stone-for-protoplanetary-disks-the-synergy-of-multiwavelength-observations/757A155945766CE9EF05BF2BCABC8357), [giant-planet metallicity correlation](https://iopscience.iop.org/article/10.1086/428383).

Neighboring formation orbits have geometric spacing and a minimum radial clearance of 4.5 mutual Hill radii between the inner apoapsis and outer periapsis. Hot Jupiters move inward after formation and can leave a larger gap. The tidal-locking estimate compares a constant-Q despinning time with the star's age. Moons are placed outside their parent's fluid Roche limit and inside a fraction of its Hill radius. Belts are seeded annular populations described by mass, composition and radial extent, with reproducible asteroid samples propagated on circular, low-inclination Keplerian orbits. [Kepler's laws](https://openstax.org/books/physics/pages/7-1-keplers-laws-of-planetary-motion), [satellite orbital stability](https://articles.adsabs.harvard.edu/pdf/2006MNRAS.373.1227D).

Pass a selected `PlanetGenerationParams` to `Planet.Create` to build terrain and atmosphere from its seed, visual class, physical radius, gravity, and atmospheric pressure and temperature. Orbital elements use metres, seconds and radians. Their parent is the star for planets and the planet's body ID for moons. A future galaxy catalog can supply occupied coordinates in its own order to `StellarSystemQuery.Search`, along with a structured filter and an optional predicate. The desktop and CLI use `AlongX` as a sample coordinate source.

## Layers

| Project | Responsibility |
| --- | --- |
| Generation | Stellar system and body descriptors, queries, terrain profiles, seeded height and density fields, and atmospheres. |
| Simulation | Persistent terrain edits, authoritative field queries, sparse hydraulic state, and conservative reservoir exchange. |
| Gameplay | First-person controller on radial gravity, fixed-step movement, jumping, swimming, and mining. |
| Rendering | Cube-sphere quadtree, worker-built meshes, GPU buffers, Vulkan lighting, liquid surfaces, and the atmosphere. |
| Desktop | Window, input, time stepping, and camera composition. |

The standalone `Planet.Create` overload uses a body seed to select a profile and accepts overrides for class, radius and gravity. The `Planet` constructor also accepts custom profiles. Generation and gameplay work headlessly. Planet-local coordinates and tile origins use doubles, and the renderer converts offsets to camera-relative GPU floats with reverse-Z depth.

Distant unmodified quadtree tiles use heightfield meshes. Nearby and modified tiles sample the same implicit field used by collision. Sphere and capsule brushes support excavation and deposition. The volumetric mesher conforms to shared 2:1 boundaries and retains modified terrain through camera transitions. Workers build terrain and liquid from one snapshot, and the renderer publishes the replacement meshes together.

Procedural sea, lake, and river surfaces supply nearby hydraulically connected cells. The local grid moves water through open faces under radial gravity and records exchanges with the procedural reservoirs. Terrain edits and trapped liquid persist in the world save. The Inspector shows hydraulic state, reservoir exchange, mesh streaming, and memory usage.

```powershell
dotnet run --project Desktop -c Release -- --verify-terrain
dotnet run --project Desktop -c Release -- --verify-hydrology
New-Item -ItemType Directory -Force captures | Out-Null
dotnet run --project Desktop -c Release -- --hydrology-scene open --frames 60 --capture captures/open-cave.ppm
dotnet run --project Desktop -c Release -- --hydrology-scene trapped --terrain-slice captures/trapped-cave.json
```

The [terrain and hydrology implementation log](docs/TERRAIN_HYDROLOGY_IMPLEMENTATION.md) contains the acceptance results, timing measurements and model limits.

The player sweeps body probes against the editable density field. Collision is available headlessly and responds immediately to excavation. During descent the moving camera drives LOD selection, and the handoff to walking waits for nearby volumetric tiles.

Edits are session-local and can reach approximately 31 m below the generated surface. Volumetric caves and excavation detail stream around the player. Liquid has a fixed datum and swimming response. Underwater views use analytic absorption and in-scattering, while the existing liquid surface mesh remains the boundary; this avoids a per-pixel raymarch or dense volume mesh. Lake shore meshes account for excavated ground, and connected excavations in oceans, lakes, and rivers receive edit-aware flooded geometry/state as affected terrain tiles rebuild. Gravity, palettes and terrain profiles are configurable for gameplay.

## Atmospheres

Each seed produces a gas mixture, reference pressure and temperature, and any aerosol and cloud layers. Gas and aerosol scattering color the sky, terrain haze, and water reflections. The Vulkan cloud pass instances closed, faceted banks formed by blending several rounded lobes into one surface. Nearby banks in sibling quadtree patches can join into one wider instance. Clouds share the terrain's cube-sphere quadtree and visibility tests. Distant, middle, and nearby banks use 20, 80, and 320 triangles, with a dithered fade close to the camera. The inspector shows the principal gases, pressure and density at the reference radius, and any cloud and haze materials. Giant planets use a 1 bar pressure datum beneath their banded clouds.

```powershell
dotnet run --project Desktop -c Release -- --atmosphere-reference Earth --view-elevation 20
dotnet run --project Desktop -c Release -- --atmosphere-reference Mars --sun-elevation 3 --view-elevation 10
dotnet run --project Desktop -c Release -- --atmosphere-reference Neptune --orbit
```

Earth, Mars, Venus, Titan, Jupiter and Neptune presets supply atmosphere profiles, radii and gravities over the existing procedural worlds. `--clear-skies` removes condensate clouds from the render for comparison. Haze and dust remain visible. `--orbit-altitude 2000 --view-elevation 8` places the orbital camera 2 km above the datum and looks near the horizon. A negative Sun elevation places the Sun below the initial site's horizon. The miniature planets compress atmospheric heights while retaining the reference vertical optical depth.

The renderer uses three visible bands, approximate diffuse scattering, and seeded cloud fields. Water reflects the gas and aerosol sky. Broad overcast layers dim terrain lighting through a coverage approximation. See the [atmosphere research](docs/ATMOSPHERE_RESEARCH.md) for the physical model, source material and reference scenes.

## Performance and Earth-radius test

Seed 19 generates a Terran planet. Use it with a radius of 6,371 km to test orbit, landing, caves and mining at Earth scale.

```powershell
dotnet run --project Desktop -c Release -- --seed 19 --radius 6371000 --orbit
```

The [performance notes](docs/PERFORMANCE.md) explain the terrain, streaming, collision and Vulkan decisions and give measured timings and memory use for this world.

## Geomorphology

Large solid worlds use a deterministic regional atlas for crustal provinces, uplift, impacts, erosion and surface drainage. Open **Geomorphology** in the Inspector for terrain contributions at the current location. The [v5 geomorphology notes](docs/GEOMORPHOLOGY.md) cover the regional atlas. The [v6 hydrology notes](docs/HYDROLOGY.md) describe lakes, rivers, methane, local landforms and matched Vulkan measurements.

### Finding a river

Open the sidebar with **F1** and choose **Find river**. The view centers on a dry bank near a river. Hold **Space** to land there. The button appears on worlds with active inland drainage.

```powershell
dotnet run --project Desktop -c Release -- --seed 19 --atmosphere-reference Earth --terrain-v6 --river
```

## Verification

```powershell
dotnet build -c Release --no-restore
dotnet run --project Desktop -c Release --no-build -- --verify
New-Item -ItemType Directory captures -Force
dotnet run --project Desktop -c Release --no-build -- --capture captures/surface.ppm
dotnet run --project Desktop -c Release --no-build -- --mine-demo --capture captures/excavation.ppm
dotnet run --project Desktop -c Release --no-build -- --seed 73 --orbit --show-ui --capture captures/browser.ppm
```

The headless verifier checks stellar system reproducibility, orbital clearances, migration, query composition, generated body integration, deterministic atmospheres, cloud meshes and LOD budgets, movement, jumping, caves and excavation. The capture command saves a Vulkan framebuffer after tile streaming settles and reports cloud instance and triangle counts. The mining demo applies a brush after the initial surface has loaded and captures the rebuilt terrain.

