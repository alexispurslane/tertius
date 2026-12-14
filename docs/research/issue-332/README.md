# Issue #332: the probes' kept share from their own horizon search (disproven)

Issue #332 proposed to give the screen probes a horizon search of their own. The path trace disproved the idea. No
variant that the 3-hour time box allowed passed both test scenes, so #332 closed without a change to the renderer. #308
stays as it is. All measurements are on aleph (RX 9060 XT, RADV), on main 24ac4fbe9.

## Terms

- The kept share of a point is the part of its diffuse indirect light that nearby blockers leave. Contact occlusion
  computes it as open + (1 − open) × blocker albedo (`contact_share.glsl`). Here, open is the cosine-weighted share of
  the hemisphere that no blocker within 0.25 m covers, from a horizon search on the screen.
- Since #308, the integration multiplies each pixel's probe light by `ownKept / max(probesKept, ownKept)`.
  - `ownKept` is the pixel's own kept share.
  - `probesKept` is the kept share at the probes that gave the pixel its light. The probes' rays already lost some
    light to the blockers, so the division keeps contact occlusion from taking that light away twice.
- The foot is the floor in front of a blocker. The foot ratio is the engine's diffuse indirect light over the CPU path
  trace's, in luminance, on the floor 0 to 10 cm from the blocker's face. A ratio of 1.00 matches the trace.

## The idea, and why it fails

#332 assumed that the probes' light already lost every blocker that a horizon search at the probe's own pixel finds.
Then the division would cancel the double count everywhere. The path trace shows that this is true at a long wall and
false at a small box:

- At the red wall's junction, the probes' light holds the wall's occlusion. The division is necessary.
- At the foot of a dark box under an emitter, the probes' light holds little of the box's occlusion, although the
  probes' hardware rays hit the box. A kept share from the geometry says that the probes lost light that they did not
  lose. The division then gives light back, and the box's foot moves away from the trace.

The trace also shows that the bar of `AFloorPointAtTheFootOfABoxReceivesLessDiffuseIndirectLight` is physical. The
test asks for 15% less light than with contact occlusion off. The trace is 24% darker than contact occlusion off.

## Results

Each variant changes only how the integration finds `probesKept`, except where the table says otherwise. The bar from
the orchestrator was 1.00 ± 0.05 in both scenes.

| Variant | What `probesKept` is | Box foot | Junction foot |
|---|---|---|---|
| Contact occlusion off | no contact occlusion | 1.32 | 1.05 |
| main (#308) | contact occlusion's own kept share at each probe's pixel, bilinear over 4 tiles | 1.15 | 0.89 |
| #332, reach 1 tile | the probe's own horizon search, radius 0.25 m + 1 tile | 1.19 | 0.94 |
| #332, reach 2 tiles | the same, radius 0.25 m + 2 tiles | 1.21 | 0.95 |
| Weighted | #332 reach 2, gathered with the irradiance's own probe weights | 1.26 | 1.00 |
| No division | 1 (the pixel's own kept share alone) | 0.99 | 0.84 |
| Rays | the rays' open share past 0.25 m, through the harmonics' gather and the integration's weights | 1.08 | 0.88 |
| Rays and bent normal | the rays' variant, with both open shares weighted by the probes' light toward the bent normal | 1.06 | 0.83 |

At the junction, the colors differ. On the floor 0 to 1 cm from the red wall, R/G/B over the trace are:

| Variant | R | G | B |
|---|---|---|---|
| main (#308) | 0.94 | 0.71 | 0.69 |
| #332, reach 2 tiles | 0.96 | 0.78 | 0.76 |
| Weighted | 0.98 | 0.90 | 0.89 |
| Rays | 0.94 | 0.70 | 0.68 |

`pictures/foot-chart.png` shows the foot ratio by distance from the blocker for five of the variants. The gray band is
the bar.

![The foot ratio by distance](pictures/foot-chart.png)

No variant passed both scenes. The search's reach hardly matters at the box (1.19 at 1 tile, 1.21 at 2 tiles), so no
setting of #332's own search passes. Contact occlusion off and the weighted variant pass the junction. Only the variant
without the division passes the box. So the scenes ask for opposite things from one model.

## The cause, as far as the evidence goes

The kept share treats the incoming light as the same from every direction. Neither scene has such light:

- Under the emitter, the light comes from above the box. Near the box's face, the box blocks most of that light. The
  trace's foot keeps 54% of the light at 0 to 1 cm, where the pixel's own kept share is 0.71.
- At the junction, the red wall is brightly lit and gives back much of what it blocks. On the trace, the floor 0 to
  1 cm from the wall has 6% less light than at 20 to 30 cm (7% in green). The kept share, with the wall's green albedo
  of 0.15, predicts a loss of about 40% in green.

The division cancels the kept share's error only where the probes' light holds the same blocker at the same scale.
That is true for the wall and false for the box. The probes' light reaches a pixel through a gather over 1 to 2 tiles
of 16 render pixels, and a small blocker's occlusion washes out in that gather.

The bent-normal variant tested one fix for the first cause. It weighted each open share by the probes' light toward
the unblocked directions. It brought the box closer (1.06) and took the junction farther (0.83). So the direction of
the light alone does not explain the junction. A next idea, not tested here: a blocker gives back its own lit color
from the last frame, in place of its albedo times an assumed light. That would follow the bright red wall.

## Cost

No variant passed the image bars, so the cost was not measured. The rays variant needs one float per probe. The
harmonics buffer has one free float per probe (`v[6].w` of the 7 vec4), so the variant adds no buffer. It adds one
reduction to the harmonics pass and one float to each probe of the integration's gather.

## Second attempt (rays variant on main)

The rays variant alone, on main after #308, with none of the bent normal or the own search
(`scripts/rays-on-main.patch`). The harmonics pass reduces each probe's open share into `v[6].w`, and the integration
gathers it in place of #308's kept-share image, which the patch removes. The issue's reopened bars decided it, and two
of them failed. #332 closed as not planned.

| Bar | main (#308) | Rays | Result |
|---|---|---|---|
| Box foot, noise seeds 0, 37, 101, 211, 503 | 1.151 to 1.158 | 1.077 to 1.085 | Pass (at most 1.10) |
| Red wall junction foot | 0.889 to 0.896 | 0.877 to 0.881 | Fail: 0.011 to 0.015 below main at each seed |
| Junction first centimeter, R / G / B (seed 0) | 0.938 / 0.710 / 0.690 | 0.935 / 0.699 / 0.678 | Fail: green and blue 0.011 and 0.012 below main |
| Integration pass, 8 interleaved runs, deck at 2/3 scale | 0.944 ms | 1.014 ms | Fail: +0.070 ms (runs at the fast clock: +0.035 ms) |
| Harmonics pass, placement pass | | | +0.003 ms, -0.003 ms |
| Boarding film, full-size difference against main | | | New fault: the wall-floor junctions darken by 2 to 6 levels of 255, and the boots' contact shadows darken too |
| Deck film, full-size difference against main | | | Mean difference 0.016 levels, nothing visible |
| Orbit ceiling boil against each pixel's running mean | 0.438 | 0.438 | No new boil |

Registers on RADV (aleph, RX 9060 XT), from `RADV_DEBUG=shaderstats` with `MESA_SHADER_CACHE_DISABLE=1`:

| Shader | main vector registers, waves | Rays vector registers, waves |
|---|---|---|
| `screen_probe_integrate.comp` | 120, 12 | 144, 10 |
| `screen_probe_harmonics.comp` | 48, 32 | 60, 24 |
| `screen_probe_place.comp` | 36 | 24 |

The cause of the junction loss: a probe ray that hits the red wall farther than 0.25 m away counts as open. The probes'
light already lacks what the wall blocks there, but the probes' kept share now rises above the pixel's, so the division
lets contact occlusion take that light, and the wall's red bounce with it, a second time. The first research run
already showed the miss (0.882 against 0.894), so the junction bar could not pass with this design.

Two choices matter for a later attempt:

- Take each floor point from the view ray's meeting with the floor plane, and keep the pixel only if its distance shows
  no nearer surface (`scripts/bands.py` offline, `ProbeRayKeptShareRenderTests` in the patch). A point from the
  pixel's distance alone put the box face's lowest pixels within a centimeter of the floor. Their dark light took main's
  box foot from 1.16 to 1.10 and hid most of the gap to the bar.
- `tools/shader_registers.py` reads only Apple M1 and does not apply on Linux. Count registers with RADV's
  `shaderstats` as above.

## Files

| File | Use |
|---|---|
| `pictures/foot-chart.png` | The foot ratio by distance, both scenes, five variants |
| `scripts/research332-scenes.patch` | `Research308Tests` with a third scene, the box-foot scene of `ContactOcclusionRenderTests`. Apply it after `docs/research/issue-308/scripts/research308-harness.patch`, in a research worktree with hooks off |
| `scripts/own-search.patch` | #332's own horizon search in the placement, as it stood at the end (reach 1 tile), with its junction tests |
| `scripts/ray-variants.patch` | The rays variant and the bent normal on top of #332's own search. The bent normal's lines carry `contactBent`, `bent` and `toward`, and the rays variant is the patch without them |
| `scripts/cmp332.py <scene> <spp> <tag:cfg>...` | The path trace's diffuse light beside each run's, by distance from the blocker. Set `M` to the dumps' directory and `PT` to the `pt` binary of `docs/research/issue-308` |
| `scripts/chart.py <dumps> <out.svg>` | The chart, from the comparison tables |
| `scripts/cmp-*-a.txt`, `-b.txt`, `-c.txt` | The comparison tables of the three runs: main and #332's reaches, the weighted variant and no division, and the bent normal |
| `scripts/rays-on-main.patch` | The second attempt: the rays variant alone on main after #308, with `ProbeRayKeptShareRenderTests` |
| `scripts/bands.py <dump.bin> <box\|junction>` | The foot ratio per band from a 640x360 HDR dump, with floor points from the floor plane |
