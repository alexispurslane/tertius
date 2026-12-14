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
luminance is 1.4257 in main and 1.4265 in the branch, 0.06% apart. The camera stands in the room that these windows
reflect, so the map at the eye and the panes' own light see the same room, and the two trees agree. The daylight through
the glass also outweighs the reflection there. The orbit pane against black space is the case that shows a pane's
reflection and scatter of its lit room, from a camera whose map holds no light of that room's.

The CPU path tracer (`tools/pathtrace`) leaves glass instances out, so this record has no path trace of a pane.
`ForwardOwnLightRenderTests` holds the pane against exact references instead. In a box that glows evenly, a clear pane
shows the glow within 4% from its first frame. A pane that reflects a glowing side wall shows the same light, within 4%,
in the first frame after a hand-off into turned axes as in the frame before.

## Cost

`tools/ab-timing` on aleph (RX 9060 XT, RADV), 5 interleaved runs per tree at 1920 × 1080 with a render size of
1280 × 720 (2/3 scale), against main 9e6f40bcc. The frame span is the median of the runs' medians.

| Scene | Main | Branch | Forward light | Environment faces | Prefilter |
|---|---|---|---|---|---|
| Deck | 8.891 ms | 8.893 ms | +0.148 ms | 0.141 → 0.009 ms | 0.052 → 0.049 ms |
| Exit cabin | 9.681 ms | 9.674 ms | +0.138 ms | 0.152 → 0.007 ms | 0.056 → 0.051 ms |
| Orbit cabin | 8.650 ms | 8.743 ms | +0.039 ms | 0.033 → 0.007 ms | |

In every scene the runs of the two trees overlap. The orbit cabin's +0.093 ms of span is noise of the branch's runs:
its passes changed by +0.013 ms in all.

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
