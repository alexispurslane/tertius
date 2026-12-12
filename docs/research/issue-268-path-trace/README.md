# Path-trace a glossy floor test scene (#268, #284, #281)

This folder holds a CPU path tracer for the scenes of `GlossyFloorRenderTests`, the dump test that feeds it, and the
measurement scripts. `PT` below means a working folder that holds a copy of `scripts/` and the built `pt`
(`bash scripts/build.sh` builds the tests; build `pt` with
`g++ -O3 -ffast-math -fno-finite-math-only -std=c++20 -pthread -o $PT/pt $PT/pt.cpp` in the dev shell).
`P` means the scratch folder that holds `d2.sh`, the detached-run helper of the lead's session.
The #268 lead measured with these tools on 2026-12-12: the path trace at roughness 0.1 and 0.2 against main
512e4158a, the spread box 778ec6f26 and the ray mean. #284 records its own results here.

The dump code is not in `src/`. Commit 98087468e on the #284 branch applied `scripts/research-dump.patch` to the
tree (the scene dump in `VulkanRenderer`, `ScriptCommand` and `VolumeDump`, and the test `Probe268PathTraceDump` in
`GlossyFloorResearchDump.cs`). The next commit took it out again, so that #284's change holds only the reflection.
Check out 98087468e, or apply the patch to a research copy, to dump a scene. #291 plans the dump as a maintained tool.

No Unreal Engine source was read for this work.

## What the tools do

| File | What it does |
|---|---|
| `research-dump.patch` | Applies to a tree at 778ec6f26 or 512e4158a. It adds #242's scene dump (`VulkanRenderer.DumpResearch`), makes `GlossyFloorRenderTests` partial, and adds `GlossyFloorResearchDump.cs` (also in `src/`). |
| `build.sh <tree> <log>` | Builds the rendering tests in `Checked` in the dev shell. |
| `dump.sh <tree> <out> [roughness255 list] [frame] [still frames]` | Runs the test `Probe268PathTraceDump` under the shared GPU lock. Run it in the dev shell. |
| `pt`, `pt.cpp`, `cam.inc` | #242's `pt` plus the mode `cam`, which renders the dumped camera's image. |
| `geom.py` | The doorway walk's camera and boxes in closed form: the pixel of a world point, and the floor mask. |
| `measure.py` | The three widths (bottom edge, left edge, lamps above half peak). |
| `lampshape.py`, `table.py` | The lamps' halo above 50 %, 10 % and 2.5 % of the peak, and the full table. |
| `sheet.py`, `pictures.sh` | Labeled PNG sheets at native exposure. |
| `variants.sh <tree> <variant>...` | Switch-offs of the fix's stages: edits the shaders, builds, dumps, restores. |

## 1. Prepare a tree

```bash
git -C /home/alexis/.t3/worktrees/tertius/research-268-path-trace worktree add --detach <tree> <commit>
git -C <tree> config --worktree core.hooksPath /dev/null
git -C <tree> apply $PT/research-dump.patch
bash $PT/build.sh <tree> <tree>/build.log     # last line "exit 0"
```

If the patch does not apply to a newer commit, apply `docs/research/issue-242/scripts/dump.patch`, copy
`$PT/src/GlossyFloorResearchDump.cs` into `tests/Tertius.Rendering.Tests/`, and change `public sealed class
GlossyFloorRenderTests(` to `public sealed partial class GlossyFloorRenderTests(`.

## 2. Dump a roughness and a pose

```bash
W=<tree> bash $P/d2.sh <name> "bash $PT/dump.sh <tree> <out> 64,77,102,128 100 256"
```

The arguments are the roughnesses times 255 (the G-buffer holds 8 bits, so use whole numbers: 0.25 is 64, 0.30 is 77,
0.40 is 102, 0.50 is 128), the walk frame whose pose is dumped, and the count of still frames. Each roughness takes
3 to 5 s of GPU time. The test walks the eye from frame 0 to the pose frame, reads the HDR image, then holds the pose
for the still frames. It writes, per roughness, under `<out>/r<roughness255>/`:

- `walk.raw`: the HDR image of the walked frame.
- `walkslow.raw`, `stillslow.raw`: the specular slow history then and after the still frames.
- `still.raw`: the HDR image after the still frames.
- `raymean.raw`: the plain mean of `ScreenTraceImages.Specular.Sample(0)` over the still frames from 4 on. It holds the
  reflection on the floor only. The doorway and the lamps are 0 there, because they trace no rays. Above the trace's
  top roughness (0.25) no pixel traces rays, so this image says nothing there.
- `sizes.txt`: the image sizes, the roughness, the frame and the eye.
- `scene/`: the path tracer's dump of the pose: triangles, materials, textures, lights, instances and camera.

All images are 640 × 360 RGBA float32, rows from the top. `P268_SCENE=0` skips the scene dump.

For another scene of the test class, copy `Probe268PathTraceDump` and change `DoorwayOverAFloor`, `EyeAt` and `Place`
to the scene's own builder and pose. The rest stays.

## 3. Path-trace the pose

```bash
cd $PT && ./pt <out>/r<R>/scene <frame> cam - <out.raw> 4096
```

- `<frame>` is the number in the dump's file names, the pose frame.
- `-` renders the whole frame. `x0,y0,x1,y1` renders a window.
- The output has the frame's size: RGB radiance and, in alpha, the standard error of the luminance.
- The program uses every core (`std::thread::hardware_concurrency`). At 4096 rays per pixel a frame takes about 3 s on
  aleph's 32 threads, and 16384 rays take 12.5 s. At roughness 0.1 and 0.2, 4096 and 16384 rays give the same widths
  to 0.05 px.
- stderr prints the camera vectors and, for the bottom middle pixel, the hit, the shading normal, the roughness, α, F0
  and the metal share. Check them against the scene.

### The model of `cam`

At each pixel the program casts one ray through the pixel's centre, with no jitter. At the first hit it adds these
terms:

- the material's emission;
- the diffuse term: albedo b (1 − m) times the traced E/π, direct and indirect (`path` and `direct`);
- the specular term: GGX sampled by D at α = max(roughness, 0.045)², with the renderer's height-correlated Smith
  visibility, Schlick's F with F0 = (1 − m) 0.16 ρ² + m b, and the normal map's shading normal (tangent along +u,
  bitangent cross(n, t), as `material.glsl` builds them for a positive tangent sign). The radiance along each
  reflected ray is `path`: emission, then diffuse bounces with direct light.

The model has these limits:

- The sky is black.
- An instance whose alpha name has index 1 counts as glass and is skipped. Read the `alpha N = ...` lines of the lock
  log: the glossy floor scenes print only `alpha 0 = Opaque`.
- A reflected ray sees only emission and diffuse light. The lights' own specular highlights on the floor (the direct
  specular term) are not in the trace, and tube lights stop the program. The doorway and the lamps of the walk are
  glowing boxes (`Glow`), not lights, so the walk needs neither.
- `NODIFFUSE=1` and `NOSPEC=1` leave out one term.

## 4. Measure and draw

`measure.py` and `table.py` have fixed windows for the doorway walk's frame 100 (`geom.py` prints the edges' predicted
places). For another frame, run `python3 geom.py` after you change its frame, and move the windows. The windows at
frame 100:

- Bottom edge of the doorway's reflection: the mean of columns 300 to 340 per row, rows 250 to 340. The upper level is
  the mean of rows 265 to 274, the lower level the mean of rows 320 to 329. The width is the distance between the first
  crossings of 90 % and 10 % going down, interpolated linearly. The mirror of the door's top edge is predicted at row 294.8.
- Left side edge: rows 225 to 255. Each row is resampled at t = −30 to +30 px from the predicted edge column, the
  mirror of the door's side x = −1.2 m (column 259.0 to 260.0 over those rows). The inner level is the mean of t = 10 to
  20, the outer level the mean of t = −20 to −10. The width is the same 10 % to 90 % distance.
- Lamps: floor pixels (the closed-form floor mask) within 30 columns of each lamp's mirror centre (columns 186 and 438)
  and rows 175 to 240, above half of that window's peak, summed over both lamps. `lampshape.py` also counts them above
  10 % and 2.5 % of the peak, with the count of columns.

At roughness 0.25 to 0.50 the edges are wider. Check that the level windows still lie inside the reflection and in the
dark beyond it before you trust a width.

```bash
nix develop <tree> --command python3 measure.py 0 a=<raw> b=<raw> ...
nix develop <tree> --command python3 sheet.py <png> <exposure factor> <x0,y0,x1,y1 or -> <scale> "label"=<raw> ...
```

`sheet.py` maps y = kL / (1 + kL) per channel, then applies gamma 1/2.2. Use the same k for every panel: 0.5328 at r10 and
0.5331 at r20 came from the old scripts. `"label"="floor:<a.raw>|<b.raw>"` takes the floor pixels from a and the rest
from b. This shows a ray mean with the doorway.

Python is only in the dev shell. Redirect `nix develop` output to a file, because a pipe can hang.

## 5. Switch off a stage

```bash
W=<tree at 778ec6f26 with the patch> bash $P/d2.sh var "bash $PT/variants.sh <tree> taps0 noise0 temporal0 oneray handover0 handover0+taps0"
```

The script writes `$PT/d/<variant>/r26` and `r51`. To change roughnesses, edit its `dump.sh` line. It restores the
shaders and rebuilds at the end. Do not run two at once in one tree.

| Variant | The edit |
|---|---|
| `taps0` | `filterRadiusOf` returns 0: the spread box filters the pixel alone. Its clamp and noise history stay. |
| `noise0` | The noise history is this frame's window spread. |
| `temporal0` | The history length is 0 before the blend, so the slow history is this frame's filtered sample. |
| `handover0` | `glossyShare` is 1 below the trace's top roughness: no probes' share in the hand-over band. |
| `oneray` | Every pixel traces its own ray, and the resolve takes that ray alone. The ray mean is then exact. The walk and still images are not meaningful. One ray has a spread of 0, so the spread box's filter and clamp pass the raw sample. |
