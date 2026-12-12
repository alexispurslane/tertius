# Where the ground's light comes from at the boarding (#247)

Issue #247 says that the ground in the shuttle's shadow loses the hull's bounce light after the boarding. Its first hypothesis was that the bounce reaches that ground through the camera's environment map before the boarding and through the probes' rays after it. This record splits the ground's light by its source in both frames and compares each part with a path trace.

No Unreal Engine source code was read or used for this work.

## The result

- The bounce does not change. The probes' diffuse light on the shadowed ground holds at 2.66 to 2.83 scene units through the boarding, 0.87 to 0.92 of the trace's diffuse light in every frame.
- The part that changes is the ground's reflection. The ground has a roughness of 0.38 and F0 of 0.04. Its reflection comes from the screen tracer, whose rays that leave the screen read the environment map of the ground's frame, times the probes' share. Before the boarding, that map is the camera's map, which holds the hull. After the boarding, it is the surface frame's map, which leaves the shuttle out.
- Neither level is right. On the ground under the hull, beyond 12 m from the eye, the trace's reflection is 0.17. The renderer shows 2.2 to 3.8 before the boarding and 1.7 to 3.5 after it, 10 to 21 times the trace. The map is captured at the eye. From the eye, a direction a few degrees above the horizon meets the hull's lit side. From the ground under the hull, the same direction meets the black sky. The probes' share compares two irradiances of cosine width and cannot correct a lobe about 15° wide.
- On the ground inside the terminal, within 12 m of the eye, the renderer's reflection is 0.58 to 0.93 of the trace's.

So the boarding moves the far ground's reflection toward the trace, and the old map that #240 keeps delays that move. The fault is the reflection's parallax: a surface far from the eye reads the light at the eye.

## The takes

The script [boarding.json](../issue-237/boarding.json) films 180 frames of the boarding at 1920 × 1080 (render size 1280 × 720) at a fixed exposure of −5.043 stops. Film frame 60 is the hand-off. The tree is the #241 head 1532719f2 with #242's dump patch ([dump.patch](../issue-242/scripts/dump.patch)), which writes the HDR image, the direct light, the G-buffer, the lights and every triangle at chosen frames. [take.sh](scripts/take.sh) runs a take.

| Take | Setting | What its HDR image holds |
|---|---|---|
| full | none | the picture |
| view 1 | `TERTIUS_PROBE_VIEW=1` | the probes' diffuse light, with the albedo and the contact occlusion |
| view 2 | `TERTIUS_PROBE_VIEW=2` | the direct light, diffuse and specular |
| settled | `TERTIUS_EVERY_FACE=1` ([every-face.patch](scripts/every-face.patch)) | the picture with every face of every map drawn in every frame, so each map is the map that a refresh gives |
| map alone | `--screen-trace off`, kept and settled | the picture without the screen tracer: the reflection is the map's broad reflection times the share |

The reflection is the full image less view 1 and view 2. The shadowed ground is every pixel within 40 m whose normal is within 18° of up and whose direct diffuse light is under 2% of the lit ground's ([split_lib.py](scripts/split_lib.py)).

## The trace

`pt` of #242 traces diffuse paths of up to 8 surfaces through the dumped triangles, lights and textures, with a black sky. [pt-spec.patch](scripts/pt-spec.patch) adds the mode `spec`: at each point, it samples the GGX distribution of normals of the ground (α = 0.38² = 0.1444, F0 = 0.04, Smith's G) and averages F·G·(v·h)/((n·v)(n·h)) times the traced radiance along the reflected ray. It also traces the cosine-weighted indirect light. Before the boarding, the mean of the settled map's reflection over 400 random shadowed pixels lies within 2% of the trace's (frame 55: 1.961 against 1.972), so the mode and the renderer agree on the lobe where the map is right.

From a ground point under the hull, 28 m from the eye, the mirror ray and every ray within 20° of it leave the scene into the sky ([probe.py](scripts/probe.py) at pixel (540, 290) of frame 55).

## The numbers

[results/regions.txt](results/regions.txt), cells of 8 × 8 render pixels, 4 traced pixels per cell, 512 samples each ([sheet.py](scripts/sheet.py)):

| Frame | Beyond 12 m, kept map | settled map | trace | Within 12 m, kept map | settled map | trace |
|---|---|---|---|---|---|---|
| 40 | 1.64 | 2.59 | 0.21 | 1.46 | 1.55 | 2.53 |
| 55 | 2.20 | 3.44 | 0.17 | 1.60 | 1.73 | 2.20 |
| 59 | 2.51 | 3.82 | 0.17 | 1.60 | 1.75 | 2.12 |
| 61, after the hand-off | 2.66 | 3.41 | 0.17 | 1.59 | 1.64 | 2.08 |
| 65 | 2.98 | 2.11 | 0.17 | 1.59 | 1.55 | 2.05 |
| 80 | 3.52 | 1.76 | 0.17 | 1.41 | 1.46 | 2.23 |
| 100 | 2.10 | 1.70 | 0.18 | 1.49 | 1.56 | 1.67 |

Without the screen tracer, the map's reflection alone under the hull is 5.1 to 8.5 at frame 55, so the screen tracer's hits remove part of the error ([results/blocks.txt](results/blocks.txt) and the output of [blocks2.py](scripts/blocks2.py)).

[pictures/reflection-sheet.jpg](pictures/reflection-sheet.jpg): rows are frames 55, 65 and 80. The columns are the frame, the reflection with the kept map, with the settled map, and the trace's reflection, as min(value / 3, 1) on the shadowed ground. The ground under the hull is white in both of the renderer's columns and dark in the trace's.

![The ground's reflection: frame, kept map, settled map, trace](pictures/reflection-sheet.jpg)

## The fix: reflection rays trace the ray scene

The model: a reflection gathers the light along its lobe at the surface's own place. The renderer already lights the probes' ray hits with one model (`ray_hit.glsl`). So the reflections use the same ray scene and the same hit lighting, and they do not depend on the camera's frame.

Two designs were built and timed:

- Design A walks the screen's depth as before. Where the walk leaves the screen or fades, it traces a hardware ray from the surface and lights the hit.
- Design U traces every reflection ray through the ray scene, and no ray walks the screen. At the hit, it projects the hit into the view. If the screen shows the same surface there, the ray takes the light that the leaving light pass computed at that pixel. Otherwise it lights the hit as a probe ray's hit is lit. A ray that leaves the scene reads the sky.

U shipped. Where the screen shows the hit, U reads the light that the screen holds, so it lights fewer hits than A. Its rule for "the screen shows it": the hit projects inside the screen, the surface at that pixel lies in the hit's plane within 0.5% of the hit's distance from the eye plus 1 cm, and the two faces' normals lie within about 26°.

### Rays and cost

The rays per frame, from the screen tracer's records at frames 30, 60 and 90 of each timing script ([count.py](scripts/count.py), [results/ray-counts.txt](results/ray-counts.txt)):

| Scene | Reflection rays traced | Rays that leave the screen |
|---|---|---|
| Deck (`temporal-upscale-timing`) | 7,900 to 8,060 | 3,375 to 3,540 |
| Exit cabin (`ter-kh4g-cabin-timing`) | 4,690 to 4,750 | 1,750 to 1,820 |

The timing: aleph (RX 9060 XT, RADV), Release ReadyToRun demo, 1920 × 1080 at render scale 2/3, step timestamps, `tools/ab-timing/ab_run.sh`, 4 interleaved runs per tree for the designs and 5 for the final code. "Reflection rays" is the pass of the block rays and the own rays. The frame is the median GPU span without the capture pass. "U, hits unlit" is a timing switch that skips the hit lighting, so it measures the traversal and the screen lookup alone ([design-u-prototype.py](scripts/design-u-prototype.py), [results/ab-deck-designs.txt](results/ab-deck-designs.txt), [results/ab-cabin-designs.txt](results/ab-cabin-designs.txt)).

| Scene | Main's walk | U, hits unlit | U | A | Frame: main | U | A |
|---|---|---|---|---|---|---|---|
| Deck | 0.144 ms | 0.159 ms | 0.297 ms | 0.481 ms | 8.58 ms | +0.17 ms | +0.36 ms |
| Exit cabin | 0.153 ms | 0.127 ms | 0.245 ms | 0.386 ms | 8.32 ms | +0.10 ms | +0.26 ms |

- Per ray, a hardware ray with the screen lookup costs about what the walk costs. It is 10% dearer on the deck (about 20 ns against 18 ns per ray) and 17% cheaper in the exit cabin. With the hits unlit, U's frame lies within the noise of main's in both scenes.
- U's added cost is the light of the hits that the screen does not show: 0.14 ms on the deck and 0.12 ms in the exit cabin.
- A pays for the walk and then for a lit hardware ray at every ray that leaves or fades, so it costs more than U.

The final code against main ([results/ab-deck-final.txt](results/ab-deck-final.txt), [results/ab-cabin-final.txt](results/ab-cabin-final.txt), [results/shares-final.md](results/shares-final.md)), by the budget's shares (wiki `rendering-performance`, decision 11). The probes' share holds the ray scene and the screen probes. The reflections hold the leaving light, the reflection rays, the resolve, the reflection share and the specular accumulation.

| Scene | Tree | Span | Probes | Reflections | Shadows | Direct light | FSR | The rest |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Deck | main | 8.59 ms | 3.01 | 0.70 | 1.79 | 0.53 | 0.54 | 2.03 |
| Deck | fix | 8.76 ms | 3.01 | 0.86 | 1.79 | 0.53 | 0.54 | 2.03 |
| Exit cabin | main | 8.33 ms | 3.12 | 0.74 | 0.78 | 0.70 | 0.56 | 2.42 |
| Exit cabin | fix | 8.43 ms | 3.13 | 0.84 | 0.78 | 0.70 | 0.56 | 2.42 |

The deck goes from 8.59 ms to 8.76 ms, 0.16 ms over the budget of 8.6 ms. The tool calls the deck's runs overlapping only because one run of main took 9.29 ms. The other four runs of main lie at 8.58 to 8.60 ms, and every run of the fix lies at 8.72 to 8.79 ms. The reflection rays alone add 0.156 ms. The exit cabin stays under the budget.

### The ground at the boarding

The fix's takes come from the final code with the dump patch, on the same frames and cells as the table above. The trace's values are the same samples ([sheetU.py](scripts/sheetU.py), [results/regions-fix.txt](results/regions-fix.txt)). The cells' 10th to 90th percentile of the trace's reflection under the hull is 0 to 0.51 in every frame.

| Frame | Under the hull: main | fix | trace | Terminal floor: main | fix | trace |
|---|---|---|---|---|---|---|
| 40 | 1.64 | 0.151 | 0.208 | 1.46 | 2.18 | 2.53 |
| 55 | 2.20 | 0.155 | 0.171 | 1.60 | 1.97 | 2.20 |
| 59 | 2.51 | 0.154 | 0.172 | 1.60 | 1.90 | 2.12 |
| 61, after the hand-off | 2.66 | 0.153 | 0.172 | 1.59 | 1.87 | 2.08 |
| 65 | 2.98 | 0.145 | 0.171 | 1.59 | 1.83 | 2.05 |
| 80 | 3.52 | 0.126 | 0.167 | 1.41 | 1.90 | 2.23 |
| 100 | 2.10 | 0.115 | 0.183 | 1.49 | 1.72 | 1.67 |

- Under the hull, the fix reads 0.63 to 0.91 of the trace, where main read 8 to 21 times it. The hand-off moves it by 0.001, so the boarding shows no fade.
- On the terminal floor, the fix reads 0.82 to 1.03 of the trace, where main read 0.58 to 0.89. The floor's reflection now holds what its own rays meet, such as the hull and the sunlit ground outside.
- In front of the orange block under the hull, the ground reflects the block. At frame 55, over render pixels (583, 297) to (667, 320), the trace's reflection is (2.32, 1.21, 0.79), the fix's (1.77, 0.93, 0.61) and main's gray (2.19, 2.09, 2.07) ([patch.py](scripts/patch.py)).

[pictures/reflection-sheet-fix.jpg](pictures/reflection-sheet-fix.jpg): rows are frames 40, 55, 59, 61, 65, 80 and 100. The columns are the fix's frame, main's reflection, the fix's reflection and the trace's reflection, as min(value / 3, 1) on the shadowed ground.

![The ground's reflection: frame, main, fix, trace](pictures/reflection-sheet-fix.jpg)

The videos show main on the left and the fix on the right, at game speed: [videos/boarding-main-left-fix-right.mp4](videos/boarding-main-left-fix-right.mp4) (the whole frame) and [videos/boarding-floor-crop-main-left-fix-right.mp4](videos/boarding-floor-crop-main-left-fix-right.mp4) (the lower right quarter, where the terminal floor's grain shows).

### Grain

The grain of the shadowed ground's reflection over 12 consecutive frames of the boarding, 70 to 81, in scene units ([grainboard.py](scripts/grainboard.py), [results/grain-boarding.txt](results/grain-boarding.txt)). "Step" is the mean change from one frame to the next at the same pixel, which the camera's motion raises in both trees. "Grain" is the mean distance of a pixel from its 5 × 5 neighbors' mean in one frame. Each also appears as a share of the region's mean reflection.

| Region | Tree | Mean | Step | Grain |
|---|---|---|---|---|
| Terminal floor, within 12 m | main | 1.51 | 0.43 (0.29) | 0.30 (0.20) |
| Terminal floor, within 12 m | fix | 2.01 | 0.73 (0.36) | 0.50 (0.25) |
| Under the hull, beyond 12 m | main | 3.51 | 0.21 (0.06) | 0.22 (0.06) |
| Under the hull, beyond 12 m | fix | 0.17 | 0.04 (0.22) | 0.06 (0.35) |

- On the terminal floor, the fix adds grain: 69% more in scene units, and 27% more as a share of the mean. The rays that left the screen there read the environment map, a lookup prefiltered over the lobe, which brings no noise. They now take one sample of what they meet, and part of the lobe meets the sunlit ground outside, which is far brighter than the floor. [pictures/reflection-alone-main-left-fix-right.jpg](pictures/reflection-alone-main-left-fix-right.jpg) shows the reflection alone at frames 74 and 75. The added speckle lies on the right of the floor, below the bright opening.
- Under the hull, the grain falls from 0.22 to 0.06 in scene units, because the false bright reflection is gone. As a share of its now small mean, it rises.
- The deck's floor has a perceptual roughness of about 0.64, so it takes no reflection rays. The fix leaves its pixels unchanged (12 consecutive frames, bit for bit in the floor regions).

### What the ray scene lacks

A reflection whose hit the screen does not show can show only what the ray scene holds, lit as a probe ray's hit is:

| Gap | How it looks in a reflection |
|---|---|
| Impostors: the screen draws a billboard, and the ray scene holds the object's whole mesh | The billboard's pixel fails the plane test, so the hit is lit. The object has its true shape, and its light lacks its specular part. |
| Levels of detail: the ray scene holds level 0 of each mesh | A coarser level on the screen can fail the plane test near its edges, and the hit is then lit, with the same differences. |
| A lit hit has no specular light, no skin scatter, no hair model and no contact occlusion | A shiny object off the screen reflects flat, as in the probes' light. A metal object off the screen is black, apart from its glow. |
| Glass, fringes and puffs | Neither the screen nor the ray scene holds them. The transparent pass draws them after the G-buffer, so no reflection showed them before either. |

### What remains for the environment maps

With the probes and the hardware reflections on (`RendererOptions.HardwareReflections`, the default), no reflection ray reads the environment map. A ray that leaves the scene reads the sky and the reflected stars (`openSpaceLightOf`). The maps still serve three readers:

- The composite's broad reflection, from perceptual roughness 0.40 up, which blends into the traced reflection from 0.40 to 0.50 and stands alone from 0.50. It still reads the map at the eye, times the probes' share, so it keeps the parallax of this issue on rough surfaces.
- The probes' share itself, which compares the probes' irradiance with the map's (`screen_probe_integrate.comp`).
- The screen walk, which runs without the probes or with the hardware reflections off (`TERTIUS_HARDWARE_REFLECTIONS=0`). Its rays read the map on a miss, times the probes' share when the probes are on.

If the broad reflection moves to light at its own place, such as the probes' radiance, the maps may need only the sky. This change leaves the maps as they are.
