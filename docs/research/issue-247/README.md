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
