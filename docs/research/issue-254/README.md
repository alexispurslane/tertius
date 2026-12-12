# Issue 254: the deck's frame budget

## Summary

- Done: on main fafcc3939 the deck's frame takes 8.404 ms, under the budget of 8.6 ms (see "The deck fits: main fafcc3939"). The screen probes' rays are the largest share left, at 2.165 ms. The rest of this summary is the state on main 9b2bdf1ca, where the work started.
- The deck's GPU frame on main 9b2bdf1ca takes 9.466 ms without the capture pass, against the budget of 8.6 ms. #258's denoise will add about 0.3 to 0.5 ms, so the cuts must find about 1.2 to 1.4 ms.
- Two parts of the frame are worth most of that: the light loop at the probes' and the cache's ray hits (1.25 ms) and the local shadow tiles (1.0 ms).
- The local shadow tiles are spent on one walking person. Its pose changes in every frame, so every tile that holds it is drawn again with all its casters: 11 to 13 of the 60 tiles in every frame.
- Cut 1, a static depth per shadow tile, takes the local shadows from 1.03 to 0.13 ms and the frame to 8.767 ms, for 64 MiB more GPU memory. The image does not change, bit for bit. The light at the hits has no cheap cut: neither its shadow rays nor its filter taps cost anything that the runs show.

## Terms

- The deck: `scripts/temporal-upscale-timing.json`, demo-exit's deck camera, 120 frames at 1920 × 1080 and 2/3 render scale, at an exposure of −0.04. The orbit cabin: `scripts/ter-kh4g-rect-lamps-timing.json` at −2.3.
- The frame span: the GPU time from the first pass's start to the last pass's end, without the `capture` pass, the headless readback that a window does not do. `tools/ab-timing/ab_report.py` takes it the same way.
- A share: a pass's median time over the runs, as a part of the frame span. The passes' sum is a little smaller than the span, because of the gaps between them.

## The share table on main

All runs on aleph (RX 9060 XT, RADV), the ReadyToRun publish, through `tools/ab-timing/ab_run.sh` with the exclusive GPU lock, 5 runs per scene. `scripts/shares.py` makes the tables. The full tables are in [results/deck-main-9b2bdf1ca.md](results/deck-main-9b2bdf1ca.md) and [results/orbit-main-9b2bdf1ca.md](results/orbit-main-9b2bdf1ca.md).

| Pass | Deck, ms | Deck share | Orbit cabin, ms |
|---|---:|---:|---:|
| screen probes: rays | 2.139 | 22.6% | 0.785 |
| local shadows | 0.999 | 10.6% | 0.002 |
| shadow maps | 0.790 | 8.3% | 0.068 |
| FSR 3.1 | 0.550 | 5.8% | 0.579 |
| G-buffer | 0.531 | 5.6% | 0.140 |
| screen probes: integration | 0.444 | 4.7% | 0.467 |
| direct light | 0.433 | 4.6% | 0.242 |
| screen probes: cache update | 0.352 | 3.7% | 0.109 |
| contact occlusion | 0.287 | 3.0% | 0.307 |
| accumulate indirect specular | 0.271 | 2.9% | 0.287 |
| bloom | 0.221 | 2.3% | 0.226 |
| leaving light | 0.220 | 2.3% | 0.246 |
| ray scene: bottom levels | 0.212 | 2.2% | 0.002 |
| back faces | 0.211 | 2.2% | 0.053 |
| reflection rays | 0.199 | 2.1% | 0.035 |
| screen probes | 0.188 | 2.0% | 0.256 |
| composite | 0.182 | 1.9% | 0.190 |
| The 20 other passes | 1.090 | 11.5% | 0.901 |
| **Frame span** | **9.466** | | **4.913** |

The probes' integration grew from 0.262 ms (main 5406484f0) to 0.444 ms with #253, which reads 9 cells of each near probe for the rough reflection at every pixel.

## What each part costs: the knockouts

Each variant turns one feature off on the deck, 3 runs each (`scripts/knockout.sh`). Main ran first and last, at 9.471 and 9.361 ms, so a difference under about 0.1 ms is noise.

| Turned off | Frame span | Saved | Where |
|---|---:|---:|---|
| The light loop at the probes' and the cache's ray hits (`TERTIUS_PROBE_VIEW=3`) | 8.003 ms | 1.42 ms | rays 2.145 → 1.183, cache update 0.352 → 0.065 |
| Local shadows (`--local-shadows off`) | 8.375 ms | 1.05 ms | local shadows 1.000 → 0 |
| The hash grid cache (`TERTIUS_PROBE_CACHE=0`) | 8.950 ms | 0.47 ms | |
| Contact occlusion (`--contact-occlusion off`) | 9.077 ms | 0.34 ms | |
| Bloom (`--bloom off`) | 9.079 ms | 0.34 ms | |

None of these is a cut: each removes something the image shows. They give the most that a cut in each part can save.

### The local shadow tiles

A count of the deck's frames (a print of `RenderStats` in a scratch build): 19 lights, 60 tiles in use, and 11 to 13 tiles drawn in every frame. A tile is drawn again when its record is stale (`ShadowTiles.IsStale`). The walking person is a posed caster, and its pose rows change in every frame, so every tile whose frustum holds the person is stale. A stale tile draws all of its casters, the static hull and the furniture with the person. So the deck pays about 0.08 ms per drawn tile for one moving body.

### The light at the ray hits

A probe ray's hit and a cache ray's hit run the direct pass's light loop over the 19 lights (`directLight` with `ShadowMapsRays`). A light out of reach adds nothing. A light that holds tiles but is not in the main view takes a shadow ray from each hit (`rayLightVisibility`).

Four research views of `ray_hit.glsl` (`TERTIUS_PROBE_VIEW`, a scratch patch on 74c80dbac, not committed) took one part of that loop away at a time, 3 runs each on the deck, with the unchanged loop run first and last:

| View | Frame span | Change | Rays, cache update |
|---|---:|---:|---|
| The unchanged loop, first and last | 8.962, 8.946 ms | | 2.142, 0.353 ms |
| No shadow rays: such a light counts as unshadowed (view 5) | 8.988 ms | about 0 | 2.134, 0.354 ms |
| No shadow lookups: every light counts as unshadowed (view 4) | 8.428 ms | −0.53 ms | 1.712, 0.287 ms |
| One tap of the tile instead of the filter (view 6) | 9.043 ms | about 0 | 2.133, 0.351 ms |
| One tap of the tile and of the cascade (view 7) | 8.918 ms | about 0 | 2.131, 0.350 ms |
| No light at the hits (view 3) | 7.615 ms | −1.34 ms | 1.197, 0.065 ms |

A second set of the unchanged loop for views 6 and 7 gave 8.951 and 9.087 ms. So the shadow rays cost nothing that the runs can see, and neither do the filter's taps. The 0.53 ms of the shadows at the hits is most probably the lookup's memory reads, the tile's record and its bounds, for each light at each hit. The other 0.8 ms of the 1.34 ms is the rest of the light loop. A cut here must read less per light, for example by a list of the lights that can reach each cell of the hash grid, and that is its own piece of work.

## Cut 1: the static depth of each tile (74c80dbac)

Each layer of the local shadow atlas keeps a second depth of only its still casters: those that the record of the frame that last drew the layer holds unchanged. A stale tile copies its static depth into its layer and draws only its moving casters over it. Depth testing keeps the nearest depth of each texel whatever the order of the draws, so the layer holds what a draw of every caster from nothing holds, bit for bit. ARCHITECTURE.md, "Local shadows", "The static depth", gives the rules.

The image does not change. `LocalShadowRenderTests.ATileOverItsStaticDepthHoldsWhatADrawFromNothingHoldsBitForBit` compares the atlas, bit for bit, with a fresh renderer that draws only the last frame, after ten sequences: a walker, a door that opens, a door that stops, a still caster removed, a caster added, a light that moves, a cone that widens, a light that comes back on another layer, a hand-off that keeps every place, and a hand-off into turned axes. A model test runs 8 seeds of 60 random frames against a fresh `ShadowTiles`. A mutant that always keeps an existing static depth fails all 18 of them.

| | main 9b2bdf1ca | static depth 74c80dbac | Change |
|---|---:|---:|---:|
| local shadows | 1.006 ms | 0.453 ms | −0.553 ms |
| shadow maps | 0.790 ms | 0.851 ms | +0.061 ms |
| **Frame span** | **9.434 ms** | **8.944 ms** | **−0.490 ms** |
| GPU memory | | +64 MiB | the second depth atlas: 64 tiles of 512² texels in D32 |

5 interleaved runs of each tree, [results/deck-static-depth-74c80dbac.md](results/deck-static-depth-74c80dbac.md). The shadow maps' rise sits in the pass before the tiles and may be the copy's work that its end stamp latched.

### The join rule and the anchor (237269aba)

A print of `RenderStats.StaticShadowTilesDrawn` showed that 74c80dbac drew 1 to 4 static depths again in most frames: 223 of the 272 printed frames, a warm-up and a timed run, drew at least one. Almost all of them came from one caster that creeps by less than a quarter of a texel a frame. Against the frame before, it counted as unchanged in every frame, so it stayed in the static depth, but after two frames it lay a quarter of a texel from where the static depth drew it. Two rules fix it (ARCHITECTURE.md, "The static depth"):

- A caster joins the static depth only after it stays unchanged through `ShadowTiles.JoinFrames` (8) frames that draw the tile, so a caster that moves in every other frame stays out.
- A caster's stillness is measured from its anchor: the place where its still run began, or the place where the static depth drew it. The creeping caster leaves the static depth once and stays out while it creeps.

With them, 267 of the 272 frames draw no static depth. The other 5 are one frame that draws all 60, two that draw 12, at the start and at the camera cut, and two that draw 3.

| | main 9b2bdf1ca | 237269aba | Change |
|---|---:|---:|---:|
| local shadows | 1.027 ms | 0.134 ms | −0.893 ms |
| shadow maps | 0.795 ms | 0.854 ms | +0.059 ms |
| **Frame span** | **9.631 ms** | **8.767 ms** | **−0.864 ms** |
| GPU memory | | +64 MiB | the second depth atlas: 64 tiles of 512² texels in D32 |

5 interleaved runs of each tree, [results/deck-static-depth-join-237269aba.md](results/deck-static-depth-join-237269aba.md). Main's runs spread from 9.437 to 10.269 ms this time, against 9.342 to 9.499 ms in the run of 74c80dbac, so the change of the frame span is less sure than the change of the local shadows. Against main's earlier median of 9.434 ms, the frame span fell by 0.667 ms. The deck still needs about 0.17 ms of cuts now, and 0.5 to 0.7 ms with #258's denoise.

## The parameters and the sun's cascades (2629e9efd)

A scratch patch read each parameter from an environment variable, 3 runs each on the deck, in two sets. The unchanged tree ran at 8.697 ms in the first set and 8.728 ms in the second.

| Variant | Frame span | Pass |
|---|---:|---|
| Cascades of 1536² texels, not 2048² | 8.619 ms | shadow maps 0.853 → 0.762 ms |
| Cascades of 1024² texels | 8.545 ms | shadow maps 0.853 → 0.686 ms |
| 1 contact occlusion slice per draw, not 2 | 8.615 ms | contact occlusion 0.286 → 0.172 ms |
| Bloom of 5 levels, not 6 | 8.690 ms | bloom 0.219 ms, no change |
| Bloom of 4 levels | 8.831 ms | bloom 0.221 ms, no change |
| No sun cascades (`--cascaded-lights 0`) | 8.111 ms | shadow maps 0, direct light 0.437 → 0.596 ms |

- The bloom's cost does not depend on its smallest levels, so its levels give nothing.
- The sun's cascade set is worth about 0.6 ms of the frame, but a quarter of the texels saves only 0.17 ms of it. Most of its cost is the casters' geometry, drawn into four cascades.
- A static depth per cascade, as for the tiles, gives nothing on the deck: a print of the fitted cascades shows that the sun's direction in the camera's frame turns in every frame of the film, by about 0.0008 rad, so every cascade's lens changes in every frame.
- One contact occlusion slice saves about 0.08 to 0.11 ms. Its history averages 8 draws, so the average takes 8 slices, not 16. It is a cut only if the boarding floor's grain does not change visibly.

## The deck fits: main fafcc3939

On main fafcc3939 the deck's frame span is 8.404 ms, under the budget of 8.6 ms by 0.196 ms. Main 512e4158a, before #268 and #282, took 8.685 ms in the same A/B.

The measure is the one of "Terms": the median over a run's 120 frames of the GPU frame span without the `capture` pass, then the median over the runs. The settings are `tools/ab-timing/ab_run.sh` with the ReadyToRun publish and the exclusive GPU lock, `scripts/temporal-upscale-timing.json`, and `DEMO_ARGS='--size 1920x1080 --video none --step-timestamps on --exposure -0.04'`, at 2/3 render scale. The runs were on aleph (RX 9060 XT, RADV) on 2026-12-12, 5 interleaved runs per tree, at a load average of 5 to 11. Because the runs alternate, both trees ran at the same load.

| Tree | Median | Runs 1 to 5 |
|---|---:|---|
| 512e4158a | 8.685 ms | 8.685, 8.691, 8.702, 8.657, 8.648 |
| fafcc3939 | 8.404 ms | 8.364, 8.436, 8.404, 8.389, 8.426 |

Every run of fafcc3939 is faster than the run of 512e4158a beside it, by 0.222 to 0.321 ms. Even the slowest run of fafcc3939, 8.436 ms, is under the budget. The runs are in [results/ab-fafcc3939-512e4158a.txt](results/ab-fafcc3939-512e4158a.txt). [results/deck-main-fafcc3939.md](results/deck-main-fafcc3939.md) and [results/deck-main-512e4158a.md](results/deck-main-512e4158a.md) hold the share tables, made by `scripts/shares.py`. Both tables, side by side:

| Pass | 512e4158a, ms | 512e4158a share | fafcc3939, ms | fafcc3939 share | Change, ms |
|---|---:|---:|---:|---:|---:|
| screen probes: rays | 2.157 | 24.8% | 2.165 | 25.8% | +0.008 |
| shadow maps | 0.788 | 9.1% | 0.609 | 7.2% | -0.179 |
| FSR 3.1 | 0.547 | 6.3% | 0.548 | 6.5% | +0.001 |
| G-buffer | 0.542 | 6.2% | 0.542 | 6.4% | +0.000 |
| screen probes: integration | 0.531 | 6.1% | 0.534 | 6.4% | +0.003 |
| direct light | 0.430 | 4.9% | 0.434 | 5.2% | +0.004 |
| screen probes: cache update | 0.352 | 4.1% | 0.353 | 4.2% | +0.001 |
| screen probes | 0.290 | 3.3% | 0.290 | 3.5% | +0.000 |
| contact occlusion | 0.286 | 3.3% | 0.289 | 3.4% | +0.003 |
| leaving light | 0.224 | 2.6% | 0.224 | 2.7% | +0.000 |
| bloom | 0.221 | 2.5% | 0.221 | 2.6% | +0.000 |
| back faces | 0.215 | 2.5% | 0.215 | 2.6% | +0.000 |
| ray scene: bottom levels | 0.212 | 2.4% | 0.214 | 2.5% | +0.002 |
| reflection rays | 0.201 | 2.3% | 0.200 | 2.4% | -0.001 |
| composite | 0.186 | 2.1% | 0.189 | 2.3% | +0.003 |
| accumulate indirect specular | 0.270 | 3.1% | 0.138 | 1.6% | -0.132 |
| local shadows | 0.127 | 1.5% | 0.128 | 1.5% | +0.001 |
| environment faces | 0.123 | 1.4% | 0.124 | 1.5% | +0.001 |
| depth pyramid | 0.110 | 1.3% | 0.111 | 1.3% | +0.001 |
| light pyramid | 0.104 | 1.2% | 0.104 | 1.2% | +0.000 |
| key and fill | 0.099 | 1.1% | 0.099 | 1.2% | +0.000 |
| surface test | 0.096 | 1.1% | 0.096 | 1.1% | +0.000 |
| ray scene | 0.095 | 1.1% | 0.096 | 1.1% | +0.001 |
| transparent | 0.090 | 1.0% | 0.090 | 1.1% | +0.000 |
| screen probes: harmonics | 0.080 | 0.9% | 0.081 | 1.0% | +0.001 |
| screen probes: filter | 0.064 | 0.7% | 0.064 | 0.8% | +0.000 |
| tone map | 0.059 | 0.7% | 0.059 | 0.7% | +0.000 |
| environment prefilter | 0.051 | 0.6% | 0.051 | 0.6% | +0.000 |
| screen trace resolve | 0.047 | 0.5% | 0.049 | 0.6% | +0.002 |
| screen probes: cache sweep | 0.035 | 0.4% | 0.035 | 0.4% | +0.000 |
| scatter rows | 0.017 | 0.2% | 0.017 | 0.2% | +0.000 |
| reflection share | 0.014 | 0.2% | 0.015 | 0.2% | +0.001 |
| scatter columns | 0.012 | 0.1% | 0.012 | 0.1% | +0.000 |
| screen probes: placement | 0.010 | 0.1% | 0.010 | 0.1% | +0.000 |
| deformation | 0.006 | 0.1% | 0.006 | 0.1% | +0.000 |
| outlines | 0.002 | 0.0% | 0.002 | 0.0% | +0.000 |
| haze | 0.002 | 0.0% | 0.002 | 0.0% | +0.000 |
| sum of the passes | 8.692 | | 8.414 | | -0.278 |
| **Frame span** | **8.685** | | **8.404** | | **−0.281** |

The screen probes' rays are the largest share left: 2.165 ms, 25.8% of the frame. The next change to the deck's time should start there.

### What each merged cut gave

Each PR measured its own cut in its own interleaved A/B, against the main of its day. So the numbers do not add up to the change from 9.466 ms on 9b2bdf1ca to 8.404 ms. Between those mains, #258's reflection denoise added its own cost.

| Cut | Issue, PR | What changed in the PR's A/B |
|---|---|---|
| A stale local shadow tile draws only its moving casters over a static depth | #266, PR #265 | Local shadows 1.027 → 0.134 ms, frame span 9.631 → 8.767 ms (−0.864 ms) |
| The probes' per-pixel counts record packs into 16 bytes | #271, PR #272 | The probes' temporal filter 0.403 → 0.318 ms, frame span 8.995 → 8.907 ms (−0.088 ms) |
| The sun's far cascades redraw on alternate frames | #282, PR #283 | Shadow maps 0.789 → 0.608 ms, frame span 8.754 → 8.504 ms (−0.250 ms) |
| The indirect specular accumulation, outside this epic | #268, PR #280 | Accumulate indirect specular 0.276 → 0.140 ms |

In the A/B above, #282 and #268 together take 0.281 ms off the frame: the shadow maps 0.179 ms, and the indirect specular accumulation 0.132 ms. #267 measured the light at the ray hits and found no exact cut, so it changed no code.

## Plan

1. Done: the static depth (see Cut 1), with the join rule and the anchor, 0.89 ms of local shadows.
2. Measured: the light at the hits (see "The light at the ray hits"). Neither the shadow rays nor the filter's taps cost anything that the runs show, so no cheap cut is left there. A cut must read fewer lights per hit.
3. Measured: the parameters (see "The parameters and the sun's cascades"). Only one contact occlusion slice is a candidate, and it must pass the grain check.
