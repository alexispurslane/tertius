# Screen probes with hardware rays and hit lighting (#223)

A prototype renderer mode beside the light volume, after the screen probe gather that Epic describes for Lumen. Probes on the visible surfaces trace hardware rays (Vulkan ray query), and each ray's hit is lit as the direct pass lights a pixel. `TERTIUS_SCREEN_PROBES=1` (`RendererOptions.ScreenProbes`) turns it on. The default renderer is unchanged.

No Unreal Engine source code was read or used for this work. The design comes from the public talks and documentation named under "Sources", and every constant is this work's own choice, tuned by eye.

Results in short:

- In the five scenes lit by lamps and the sun, the probes look like main, and their change between frames equals main's. In the cockpit they remove main's flicker.
- Rays through windows now reach the Earth from orbit (#219). The orbit ceilings take a strong blue wash, but it is mottled, and one bounce leaves the floor dark.
- The frame takes 0.71 ms less than main in the exit cabin (7.51 ms) and 0.87 ms more on the deck (7.86 ms), both inside the 8.6 ms budget (see "Cost").

All measurements are on aleph (RX 9060 XT, RADV), Release builds, 1920 × 1080 at 2/3 render scale.

## Design

The pass (`ScreenProbePass.cs`, shaders `screen_probe*.comp`, `ray_hit.glsl`) runs each frame after the G-buffer and the shadow maps. The ray scene pass (`RayScenePass.cs`) first builds the acceleration structures:

- One bottom level per static mesh, built once, and one per deformed mesh, built each frame, so movers and posed people stay in the rays.
- One top level per frame from the placed instances. Mask bit 1 holds the drawn instances, for the probe rays. Mask bit 2 holds the shadow casters, for the shadow rays, as the shadow maps draw only the casters. Glass is left out.

The steps of the probe pass:

| Step | What it does | This work's values |
|---|---|---|
| Placement | One probe per tile of 16 × 16 render pixels, on a pixel that a hash picks each frame. It tries up to 8 pixels of the tile and skips sky and impostors. | 16 px, 8 tries |
| Rays | 64 rays per probe, one workgroup per probe. The cells are the 8 × 8 squares of the equal-area octahedral map (Clarberg 2008), in world axes, so cell c of every probe covers the same directions. Each probe places its rays inside the cells by its own shift of the R2 sequence (Roberts 2018), so neighbors do not trace copies of each other's rays. Rays run at full length, to 1e9 m. | 8 × 8 cells |
| Importance | The rays go where the light is likely to be. A cell's importance is its light of the last frame in this tile's probe, times the cosine of the cell's center to the probe's normal, plus a floor of 10% of the mean times the cosine. The 2 × 2 blocks of least importance share one ray, and the 3 rays that each saves split a cell of most importance into 4 quarters. A cell's light stays the plain mean of its rays, so a poor choice adds noise and no bias. | at most 12 splits |
| Hit lighting | A hit takes its triangle, material and textures from the global buffers, and its light from `directLight`, the direct pass's own light loop, with the shadow maps' lookups. Where the maps do not hold the hit, one shadow ray decides. Glow counts at the hit. A back-face hit returns black. A miss reads the sky. One bounce. | |
| Spatial filter | Each cell averages the same cell of the probes of the 3 × 3 tiles around it. A neighbor counts by the Gaussian of its distance from this probe's tangent plane, and only where this probe would see the neighbor's hit inside the same cell. The neighbor's hit distance is first cut to this probe's own, so that a neighbor that saw past a near blocker cannot fill a contact shadow. | 2 passes, plane width 2% of the view distance |
| Harmonics | Each probe's 64 cells project onto the 9 spherical harmonics of bands 0 to 2. | |
| Integration | Each pixel takes the cosine-convolved irradiance of the probes of the 3 × 3 tiles around it, against its own normal, weighted by a tent of 24 px and by the probe's distance from the pixel's tangent plane. Where no probe counts, it takes the nearest probe of its plane among 5 × 5 tiles. It also gives the share of the environment's reflection that its broad specular keeps. | plane width 3% |
| Temporal | Each pixel blends into its history, reprojected through the surface test, as the contact occlusion does. No neighborhood clamp. | at most 12 frames |

The composite takes the probes' diffuse light in place of the light volume's, and the volume is off. The contact occlusion of main stays on and gives the short-range shadow in corners.

### Sources

- SIGGRAPH 2021, "Radiance Caching for Real-Time Global Illumination" (Wright and others, Epic). The idea of probes placed on the screen every few pixels, each with a small octahedral map of directions. Its rays are steered by the last frame's light and the surface's response, by moving rays between cells of the map rather than by weighting samples. The probes are filtered in their own space before a per-pixel step, and a cheap representation (here, spherical harmonics) serves each pixel's own normal.
- SIGGRAPH 2022, "Lumen: Real-time Global Illumination in Unreal Engine 5" (Wright, Narkowicz, Kelly). The overall frame: screen probes as the final gather, hardware rays, and the choice between lighting a hit with a surface cache or lighting it in full ("hit lighting").
- Epic's public documentation pages on Lumen's settings, for the vocabulary only.
- Clarberg 2008, "Fast Equal-Area Mapping of the (Hemi)Sphere using SIMD"; Roberts 2018, the R2 sequence; Jarzynski and Olano 2020, the pcg hash.
- No code or constant came from AMD's GI-1.0 or FidelityFX Brixelizer GI.

### What was not built

- Adaptive probes, extra probes where interpolation fails: the integration's fallback to the nearest probe of the pixel's plane among 5 × 5 tiles covers thin surfaces. The seven videos show no hole or edge seam that extra probes would fix.
- The receiving pixels' BRDF in the importance: the probes use their own normal's cosine. All diffuse light here is Lambertian.
- A separate short screen trace for contact detail: main's contact occlusion does this job and stays on.

## Pictures

Each video is at game speed, main on the left and the probes on the right, plain, with auto exposure. The stops are each side's settled exposure at the end of the take. "Change between frames" is the mean luma change between consecutive frames over the whole picture (ffmpeg `signalstats` YDIF, 0 to 255, frames 30 and on), a measure of flicker and crawl where the camera moves alike on both sides.

| Scene | Video | Stops, main | Stops, probes | Change between frames, main | Change, probes |
|---|---|---|---|---|---|
| Bay sunbeam | `videos/bay-sunbeam.mp4` | −4.56 | −4.63 | 0.71 | 0.70 |
| Rect lamps (orbit) | `videos/rect-lamps.mp4` | 4.11 | 1.53 | 0.52 | 0.89 |
| Exit floor | `videos/exit-floor.mp4` | −2.91 | −2.93 | 0.65 | 0.66 |
| Cockpit (the 1:41 cockpit of #5) | `videos/cockpit.mp4` | 5.70 | 5.67 | 1.29 | 0.44 |
| Cabin lamp switch (orbit) | `videos/lamp-switch.mp4` | 4.54 | 1.54 | 0.87 | 0.84 |
| Shuttle walk (orbit) | `videos/shuttle-walk.mp4` | 4.15 | 1.50 | 0.57 | 0.98 |
| Deck walk | `videos/deck-walk.mp4` | −3.21 | −3.28 | 0.66 | 0.68 |

- Bay sunbeam, exit floor, deck walk: the same look as main, with no blotch. The floors under the sun take the same bounce, and their change between frames equals main's.
- Cockpit: on a part of the left wall that holds still, main's luma jumps by about 2.1 on irregular frames, and the probes change by a steady 0.4. The probes remove main's flicker there.
- The three orbit scenes: the Earth's light comes through the windows (see "Faults"). It lowers their settled exposure by about 2.6 to 3 stops.
- Lamp switch: the lamps of the selected span go dark at frame 160 and come back at frame 360 (`TERTIUS_LAMP_SWITCH=160-360`, `TERTIUS_LAMP_SELECT=z:-12:4`). `videos/lamp-fixed.mp4` is the same take at a fixed exposure of 4.54 stops on both sides. There, the floor's luma reaches 90% of its change in these numbers of frames:

| Side | Lamps off | Lamps on |
|---|---|---|
| main (light volume) | 37 | 45 |
| probes | 30 | 38 |

Stills, main left:

- `stills/orbit-cabin-earth-light.jpg`: the orbit cabin, each side at its own settled exposure (main 4.11 stops, probes 1.53 stops). The ceiling takes the Earth's blue light through the windows (#219). The floor stays dark.
- `stills/orbit-cabin-at-mains-exposure.jpg`: the same view, both at main's 4.106 stops. The Earth's light on the probe side's ceiling is far brighter than the cabin's lamps, as the path trace of #219 says (the Earth gives 98% of the floor's light there).
- `stills/exit-cabin-cockpit-floor.jpg`: the exit cabin's cockpit floor (#222), both at −0.016 stops. Main's back room is white and its floor left of the rail is lighter. The probes leave both darker. With the probes' light shown alone (`TERTIUS_PROBE_VIEW=1`) and the direct light alone (`=2`), almost all of this cabin's light is bounce light. Main's extra light needs a second bounce, or it is the light volume's flood. A path trace of that room decides which, and none was taken in this work.

## Cost

GPU frame span without the capture pass, 5 interleaved runs of each side (`tools/ab-timing`), against main 0e4f18882:

| Scene | main | Probes | Difference |
|---|---|---|---|
| Exit cabin (`ter-kh4g-cabin-timing`) | 8.222 ms | 7.509 ms | −0.713 ms, every run differs |
| Deck (`temporal-upscale-timing`) | 6.997 ms | 7.862 ms | +0.865 ms, every run differs |

The passes that change, in ms:

| Pass | Exit cabin: main | Probes | Deck: main | Probes |
|---|---|---|---|---|
| Ray scene (acceleration structures) | 0 | 0.311 | 0 | 0.316 |
| Screen probes | 0 | 1.919 | 0 | 1.901 |
| Light volume | 1.495 | 0 | 0.827 | 0 |
| Leaving light | 1.695 | 0.184 | 0.654 | 0.167 |
| Composite | 0.179 | 0.272 | 0.168 | 0.257 |

The spread of each side's 5 runs is at most 0.256 ms. Both scenes stay inside the budget of 8.6 ms. An earlier take of the same runs, while another project's mutation run held the machine's load average near 95, spread over 3 ms and is not used.

The steps of the probe pass in the exit cabin (2 runs with step timestamps):

| Step | Time |
|---|---|
| Ray scene: bottom levels (deformed meshes) | 0.214 ms |
| Ray scene: top level and instance table | 0.096 ms |
| Placement | 0.004 ms |
| Rays, with hit lighting | 1.307 ms |
| Spatial filter, 2 passes | 0.061 ms |
| Harmonics | 0.014 ms |
| Integration | 0.279 ms |
| Temporal filter | 0.256 ms |
| All the new steps | 2.231 ms |

- The rays step rose from 0.72 ms with one plain ray per cell to 1.30 ms with the importance sampling. Before it, about half of each probe's rays went into the probe's own surface and stopped at once. Now those rays leave the surface and travel through the scene.
- A first form of the importance let one invocation choose the splits while the other 63 waited: the rays step took 1.83 ms. Every invocation now finds its ranks by counting.
- The probes take the place of the light volume and of most of the leaving light's work. That saves 3.0 ms in the exit cabin and 1.3 ms on the deck, and the probes with their ray scene cost about 2.2 ms in both. The probes' cost depends on the render size, not on the scene's light volume, so it stays about the same from scene to scene.

## Faults

1. The Earth through small windows makes the ceiling mottle in orbit. A ceiling probe sees the Earth only through windows smaller than one cell, so whether a ray finds a window changes with each frame's jitter. The 3 × 3 filter and 12 frames of history do not average it out, and the bloom of the bright ceiling widens each blotch to 50 to 150 px. On the rect lamps' ceiling (`crop=1200:300:360:0`) the mean change between frames fell from 2.45 to 1.70 with each probe's own jitter, and to 1.22 with the importance sampling. Main, lit only by the lamps, gives 0.53. No sampling rule makes this case cheap, because the window is a small, very bright opening in a dark room. The fix that fits the design is to make the sunlit Earth an area light of the direct pass, with its own shadow rays, as #219's first option proposes. Then each pixel of the ceiling takes the Earth's light exactly, and the probes carry only the next bounce, which is smooth.
2. One bounce. The orbit floor takes the Earth's light only off the ceiling, a second bounce, so it stays dark beside a blown ceiling (`stills/orbit-cabin-earth-light.jpg`). The path trace of #219 puts 98% of the floor's light there. Fault 1's fix brings that light back as a first bounce of the probes.
3. The exit cabin's back room and cockpit floor (#222) are darker than main's. See the third still. This is open until a path trace of the room.
4. A shared block's 4 cells take one ray in a direction of the whole block. The spatial filter places a neighbor's hit along the neighbor's cell's own jittered direction, so for a shared cell it places the hit up to one cell off. Shared blocks hold the least light, so the error is small, and no picture shows it.

## The screen tracer's failures, now

The screen tracer that #16 removed traced one ray per 2 × 2 block in screen space.

| Its failure | Now |
|---|---|
| Senders off the screen were missing. | Rays meet every placed instance in the ray scene, on screen or not, and light it with the direct loop and its shadows. |
| Surface thickness was a guess. | Rays meet triangles. A ray that meets the back of a one-sided surface returns black, so no light leaks through a wall. The closed-box test holds this: the inside of a closed box on a lit floor takes less than 1% of the light outside. |
| Light was filtered per pixel after each pixel summed it against its own normal, with normal edge stops. | The filter runs per direction cell in probe space, before any normal: a cell averages the same directions from nearby probes on the same plane. Each pixel applies its own normal last, to the filtered harmonics. |
| Rays were aimed only at this frame's direct light on screen. | Rays are aimed by the last frame's whole light of the probe's cells, on screen or not, sky and bounce included, and by the cosine. |
| Rare hits on small bright patches (0.13 to 2.1% of rays, 36 to 86% of the bounce light) made blotches 20 to 60 px wide. | With lamps and the sun, no blotch in five scenes, and the change between frames equals main's. Through windows to the Earth, blotches remain (fault 1). |
| Trust rules traded lag against noise. | One rule: a history of at most 12 frames, reprojected by the surface test, which drops a tap of another surface. The probes follow the lamp switch in 30 and 38 frames, against main's 37 and 45. |

## What a surface cache from the impostors would save

A surface cache, like Lumen's cards, would store the lit color of each surface in a texture, and a ray's hit would read it instead of running the light loop and its shadow lookups. With the light loop skipped (`TERTIUS_PROBE_VIEW=3`, a timing switch whose picture is wrong), the rays step in the exit cabin takes 0.878 ms against 1.304 ms (2 runs each). So hit lighting costs about 0.43 ms, a third of the rays step, and a cache would save at most that, less its own reads and its update pass. The other 0.88 ms is traversal and the hit's material, which a cache does not remove.

What a cache would give is more bounces: its texels can gather light from the probes or from themselves over the frames, so light that needs two bounces, such as the orbit floor's (fault 2) and possibly the exit cabin's back room (fault 3), would arrive. It would also let a ray read a hit's light without a shadow ray. Its costs are the cards' memory, an update pass per frame, and the leaks of cards that do not cover a mesh well.

## Next step

Make the sunlit Earth an area light of the direct pass with shadow rays (#219's first option), then take the orbit scenes again. That removes fault 1 at its cause and gives the floor its light as the probes' first bounce. After that, take a path trace of the exit cabin's back room to settle fault 3, and then decide between the probes and the light volume.

## How to reproduce

- The tests: `dotnet test --project tests/Tertius.Rendering.Tests -c Checked --filter-class '*.ScreenProbeRenderTests'` (3 tests: the closed box stays dark, a hit on a lit wall carries the direct pass's light, and every surface in a glowing closed box takes the glow as its diffuse light).
- The videos: the Release demo, headless, with `--script <scene>.json --video <file>.mkv --fps 60`, once plain and once with `TERTIUS_SCREEN_PROBES=1`, then `ffmpeg -i main.mkv -i probes.mkv -filter_complex hstack=inputs=2 -c:v libx264 -crf 18 -pix_fmt yuv420p`. The scene scripts come from `tools/renderer-survey.py` (`scene_script`, `motion_script`) at 1920 × 1080.
- The cost: `tools/ab-timing/ab_run.sh` with `TERTIUS_SCREEN_PROBES=1` set for both trees (main ignores it), `scripts/ter-kh4g-cabin-timing.json` at `--exposure -0.19` and `scripts/temporal-upscale-timing.json` at `--exposure -0.04`, and `--step-timestamps on` for the steps.
