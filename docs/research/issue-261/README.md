# Issue #261: the forward objects' own light

Glass, hair fringes and lit puffs take their ambient light from a light probe of their own, and under the screen probes
the environment maps hold only the sky. ARCHITECTURE.md, "The forward objects' own light", describes the model. This
folder holds the evidence for the pull request.

## Pictures

Every picture and the video show main (9e6f40bcc) on the left and the branch on the right, each at its own settled
auto exposure, frame 90 of each shot.

| Picture | Exposure, main and branch | What it shows |
|---|---|---|
| `pictures/exit-cabin-aft-end-crop.png` | −0.10 and −0.09 stops | The exit cabin seen from the lit cabin camera. At the dim aft end, main lights a puff and a hair fringe with the map at the eye, so they glow: the puff's core reads 215 in sRGB, beside a wall of 49. The branch lights them from their own place: the puff's core reads 98, and the fringe beside the door stays dark. |
| `pictures/exit-cabin-view.png` | −0.10 and −0.09 stops | The whole view of the crop above. |
| `pictures/aft-end-far.png`, `pictures/aft-end-near.png` | +2.40 and +2.38, +2.38 and +2.38 stops | The same puff and fringe from cameras in the dim aft half of the cabin, 4 m and 2.4 m from them. There the light at the eye is about the light at the objects, so main and the branch agree. |
| `pictures/orbit-pane-over-space.png` | −5.24 and −5.47 stops | The view of `WindowsSliceTests` in the orbit ship: a pane against black space. Main reflects the map at the eye, which holds no light of Earth's in the cabin, and shows black. The branch shows the light of the pane's own place: (0, 25, 98) in sRGB, beside the wall below the window at (17, 53, 125), which Earth lights through the windows. The pane has an opacity of 0.2 and a reflectance of 1. |

`videos/exit-cabin-main-left-branch-right.mp4` holds the three exit-cabin shots of 3 s each at game speed, 60 frames a
second: the cabin camera, then the far and the near cameras at the aft end.

## The puff and the glass in scene radiance

`scripts/puffwall.py` turns the 8-bit frames back into scene radiance: the sRGB decode, the inverse of the ACES fit of
`tonemap.glsl`, and each frame's exposure undone. It takes the mean luminance of the puff's core and of the wall strip
between the black beam and the door, at the height of the core, over frames 60 to 179 of each shot. The near shot sees
the puff from 2.4 m in the dim aft half, where the light at the eye is about the light at the puff, so there main and the
branch both light it from about its own place.

| Shot | Tree | Puff core | Wall | Puff / wall | Core pixels at 250 or more |
|---|---|---|---|---|---|
| Cabin camera | main | 10.52 (clipped) | 0.115 | ≥ 92 | 78% |
| Cabin camera | branch | 0.637 | 0.072 | 8.9 | 0% |
| Near | main | 0.573 | 0.068 | 8.4 | 0% |
| Near | branch | 0.765 | 0.072 | 10.6 | 0% |

The branch's puff seen from the lit cabin camera stands to its wall as the puff seen from nearby does, 8.9 against 8.4
and 10.6. So it is as dark as its own place makes it. A puff is brighter than the wall by itself: its albedo is 0.85,
and it scatters the light that reaches it from the whole sphere, the ceiling lamps included, while the wall sees half the
sphere and the lamps at a grazing angle. Main's puff takes the light of the cabin camera's place and clips. The wall
beside it reads 0.115 in main against 0.072 in the branch only because of the glow around main's clipped core: away from
the puff, the opaque surfaces of the view agree within 1.5% (the left and right side walls, the floor, the ceiling and
the aft wall right of the door).

The exit cabin's windows look out on the lit station. Over the glass at the top left of the cabin view, the mean scene
luminance is 1.4257 in main and 1.4265 in the branch, 0.06% apart. The daylight through the glass outweighs the
reflection there: the reflection is about 1% of the window's light ("The reflection against the eye's mirror image").

The CPU path tracer (`tools/pathtrace`) leaves glass instances out, so this record has no path trace of a pane.
`ForwardOwnLightRenderTests` holds the pane against exact references instead. In a box that glows evenly, a clear pane
shows the glow within 4% from its first frame. A pane that reflects a glowing side wall shows the same light, within 4%,
in the first frame after a hand-off into turned axes as in the frame before.

## The reflection against the eye's mirror image

The path tracer has no glass, so a pane's reflection is held against this reference instead. A smooth pane reflects
F(θ) times the light that a camera at the eye's mirror image across the pane's plane sees, with the pane gone. The engine
renders that camera itself in the same frame of the same take (`reflection/research-mirror-view.patch`, a research hook
for a camera at any pose; `reflection/mirror_pose.py` gives the pose). Its image, flipped left to right, lines up with
the eye's pixels on the pane. `reflection/mirrorcheck.py` and `reflection/owncheck.py` take region means of scene
luminance over the pane's pixels (`reflection/panes.py`), with Schlick's F at each pixel's angle. Pixels where the mirror
camera's ray meets something before the pane's plane are left out (0.2% in the orbit, 0.6% at the exit).

The band is ±20% of region means, chosen before any number. The probe sees from its box's middle, blurs by cells of
about 0.1 rad, and lights its hits with the cache's bounces. Earlier probe-against-trace checks (#247, #268) differed by
10% to 20%.

| Scene, region | Reference F · L | Main | Branch | Branch / reference | Probe at the pane's middle / reference |
|---|---|---|---|---|---|
| Orbit pane, over space, clear (opacity 0) | 0.439 | | 1.216 | 2.8 | 2.8 |
| Orbit pane, over space, as built (opacity 0.2) | 0.439 + scatter | 0.002 | 1.934 | | |
| Orbit pane, over Earth, less the light through | 0.412 | 0.083 | 0.958 (clear) | 2.3 | 2.3 |
| Exit window, own light only (transmittance 0) | 0.0261 | 0.0047 | 0.0087 | 0.33 | 0.27 |

Neither tree falls in the band. In both scenes the branch renders what an exact probe at the pane's middle sees: a
camera there, flipped as the mirror camera is, gives F · L = 1.214 over the orbit pane against the branch's 1.216, and
0.0071 at the exit against 0.0087 (`reflection/*-ideal-middle-probe.txt`). The gap to the reference is the difference
between one point and the pane's many points (`reflection/orbit-views.png`, `reflection/exit-views.png`):

- In the orbit, the player's body, a box of 0.6 × 1.8 × 0.6 m around the eye, stands 0.27 m from the pane's middle and
  fills most of what the middle sees. The earth lights it bright blue. The real reflection shows the body only in the
  pane's middle band, and the cabin toward the edges. The eye stands inside the box, so its own view never shows it.
- At the exit, the eye sees the window at 60° to 72° from its normal from 0.3 m. There the reflected rays meet the
  cabin's wall 0.47 m past the glass, which the pane's middle, about 1.6 m away, sees from another angle.

The orbit pane as built adds the scatter of its 0.2 opacity: 1.934 less the clear pane's 1.216 is 0.718. Both
reflection and scatter come from the lit room, which main's map at the eye never holds, so main's pane stays black over
space. The band below the pane in the eye's view is the window's sill, which faces up into the earth's light: 4.08.

A march of the reflected ray from each shaded point against a mean hit distance per cell (distance impostors,
Szirmay-Kalos et al. 2005) was tried and dropped (`reflection/parallax-march.patch`). It brought the orbit pane to 2.0
times the reference over space, with the middle band right, and the exit window to 0.25. At 16 × 16 cells the distance
is constant across a cell, so the marched direction jumps at the cells' edges, and the orbit pane showed hard chevron
bands (`reflection/orbit-parallax-march.png`). #383 holds the limit.

The exit window's own light was read with a research change that sets the glass's transmittance to 0
(`reflection/research-own-light-only.patch`), since the reflection there is about 1% of the window's light, below the
error of subtracting the light through.

## Cost

`tools/ab-timing` on aleph (RX 9060 XT, RADV), 5 interleaved runs per tree at 1920 × 1080 with a render size of
1280 × 720 (2/3 scale), against main 9e6f40bcc. The frame span is the median of the runs' medians.

| Scene | Main | Branch | Forward light | Environment faces | Prefilter |
|---|---|---|---|---|---|
| Deck | 8.891 ms | 8.893 ms | +0.148 ms | 0.141 → 0.009 ms | 0.052 → 0.049 ms |
| Exit cabin | 9.681 ms | 9.674 ms | +0.138 ms | 0.152 → 0.007 ms | 0.056 → 0.051 ms |
| Orbit cabin | 8.650 ms | 8.743 ms | +0.039 ms | 0.033 → 0.007 ms | |

In every scene the runs of the two trees overlap. The orbit cabin's +0.093 ms of span was noise: the branch's runs
spread over 0.132 ms. A second A/B there, against main 6b1535c2c after the merge (`timing/orbit-against-6b1535c2c.txt`,
the lock alone), gives 8.712 ms on main and 8.723 ms on the branch, +0.011 ms, with spreads of 0.022 and 0.018 ms. Its
passes: forward light +0.038 ms, environment faces −0.026 ms, transparent +0.005 ms, and no other pass beyond ±0.004 ms.

The shares of the branch's frame against the 8.6 ms budget, in ms:

| Scene | Span | Probes and ray scene | Reflections | Shadows | Direct light | FSR | Own light and maps | The rest |
|---|---|---|---|---|---|---|---|---|
| Deck | 8.893 | 4.196 | 1.137 | 0.736 | 0.530 | 0.548 | 0.206 | 1.540 |
| Exit cabin | 9.674 | 4.653 | 1.044 | 0.601 | 0.701 | 0.561 | 0.196 | 1.919 |
| Orbit cabin | 8.743 | 2.130 | 4.495 | 0.061 | 0.291 | 0.533 | 0.099 | 1.134 |

Reflections are the reflection rays, the leaving light, the resolve, the specular accumulation, the back faces and the
pixel slabs. Shadows are the shadow maps and the local shadows. Direct light includes the key and fill. Own light and
maps are the forward light, the environment faces and the prefilter. The rest is the span less the named passes.

The first build traced all 1024 rays of an instance in every frame: 0.33 ms on the deck
(`timing/deck-all-rays-every-frame-against-a8f72f331.txt`). Each frame now traces one of each cell's four rays and
keeps the other three, which brought the pass to 0.15 ms.

## Noise

`scripts/noise.py` reads each shot's 180 frames, which have distinct seeds, and takes each pixel's mean deviation from
its own mean over the shot, in 8-bit luma (`timing/noise.txt`). The branch matches main within a few hundredths in
every region, including the aft end and the glass. The far and near shots hold moving puffs, whose motion sets most of
their deviation.

## Reproduce

`scripts/research-dark-corner.patch` adds a research hook to the exit scene, not for merge: `TERTIUS_R261` places a fan
of fringed hair, a post with a lit puff jet and cameras in the cabin's frame. `scripts/film.json` films the three shots
with `TERTIUS_R261='-0.5,-0.9,3.4;0.5,-1.5,3.4;0,-0.3,1.0;0,-1.0,3.5;0.3,0.6,-4.0;0,-1.0,3.4'`.
`scripts/windows-pane.json` is the start of `scripts/windows.json` up to its two pane captures.
