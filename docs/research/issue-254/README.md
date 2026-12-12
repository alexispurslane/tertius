# Issue 254: the deck's frame budget

## Summary

- The deck's GPU frame on main 9b2bdf1ca takes 9.466 ms without the capture pass, against the budget of 8.6 ms. #258's denoise will add about 0.3 to 0.5 ms, so the cuts must find about 1.2 to 1.4 ms.
- Two parts of the frame are worth most of that: the light loop at the probes' and the cache's ray hits (1.25 ms) and the local shadow tiles (1.0 ms).
- The local shadow tiles are spent on one walking person. Its pose changes in every frame, so every tile that holds it is drawn again with all its casters: 11 to 13 of the 60 tiles in every frame.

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

## Cut 1: the static depth of each tile (74c80dbac)

Each layer of the local shadow atlas keeps a second depth of only its still casters: those that the record of the frame that last drew the layer holds unchanged. A stale tile copies its static depth into its layer and draws only its moving casters over it. Depth testing keeps the nearest depth of each texel whatever the order of the draws, so the layer holds what a draw of every caster from nothing holds, bit for bit. ARCHITECTURE.md, "Local shadows", "The static depth", gives the rules.

The image does not change. `LocalShadowRenderTests.ATileOverItsStaticDepthHoldsWhatADrawFromNothingHoldsBitForBit` compares the atlas, bit for bit, with a fresh renderer that draws only the last frame, after ten sequences: a walker, a door that opens, a door that stops, a still caster removed, a caster added, a light that moves, a cone that widens, a light that comes back on another layer, a hand-off that keeps every place, and a hand-off into turned axes. A model test runs 8 seeds of 60 random frames against a fresh `ShadowTiles`. A mutant that always keeps an existing static depth fails all 18 of them.

| | main 9b2bdf1ca | static depth 74c80dbac | Change |
|---|---:|---:|---:|
| local shadows | 1.006 ms | 0.453 ms | −0.553 ms |
| shadow maps | 0.790 ms | 0.851 ms | +0.061 ms |
| **Frame span** | **9.434 ms** | **8.944 ms** | **−0.490 ms** |
| GPU memory | | +64 MiB | the second depth atlas: 64 tiles of 512² texels in D32 |

5 interleaved runs of each tree, [results/deck-static-depth-74c80dbac.md](results/deck-static-depth-74c80dbac.md). The shadow maps' rise sits in the pass before the tiles and may be the copy's work that its end stamp latched. The deck still needs 0.34 ms of cuts now, and 0.6 to 0.8 ms with #258's denoise.

## Plan

1. Done: the static depth (see Cut 1), 0.49 ms.
2. The light at the hits: measure the shadow rays per hit, then find a cut that keeps the probes' level and the orbit ceiling's boil.
3. Binary searches of parameters (bloom, contact occlusion, the cache update), each checked against the deck's image, the orbit ceiling's boil (`docs/research/issue-219-boil/scripts/take.sh` on branch `issue-219-earth-boil`) and the boarding floor's grain.
