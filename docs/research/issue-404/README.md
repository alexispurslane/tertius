# Issue #404: Hash-grid cache continuity and coplanar pooling

Measures cache continuity across power-of-two distance shells (`L + 1` parent fallback) and non-fed-back 4-axial coplanar neighbor pooling (`cachePooled`) on top of `#345`'s linear demand allocation (uniform `CacheFloorRays = 0.25`, zero distance-shell tiers).

Baseline commit: `main` `f3188b37ac8494a6efce164c425cc65d97d73635` (includes `#410`).

## Design decisions verified by ablation

1. **Demand model (`#345` linear `demand` vs uniform Neyman `sqrt(demand)`):** All distance-shell demand tiers and multi-tier floor tables from the first draft were removed. Head-to-head across all five seeds on `f3188b37a` (same 4-axial `head.z >= 2` inverse-variance pooling, no tangent jitter), `#345` linear `demand` beat uniform `sqrt(demand)` on both standing drift (`1.881%` mean / `2.076%` worst vs `2.006%` / `2.278%`) and walking drift (`2.391%` mean / `3.056%` worst vs `2.882%` / `4.072%`), because `sqrt(demand)` shifts update rays away from high-demand walls toward low-demand fringe cells. Keeping `#345`'s linear `demand` leaves `screen_probe_cache_plan.comp` unchanged against `main`.
2. **Tangent-plane lookup jitter (ON vs OFF):** RADV `shaderstats` confirmed `screen_probe_trace.comp` kept identical register usage (`192` VGPRs, `8` subgroups per SIMD, `0` spills) with or without jitter. The `+0.11` to `+0.13 ms` cost in `screen probes: rays` on cooked ship geometry came from extra `cacheFind` misses and fallback `cacheSeesAt` guard rays when jittered lookups missed on detailed surfaces. Removing tangent jitter restored `screen probes: rays` to `-0.011 ms` (deck) and `-0.016 ms` (exit cabin) and reduced standing orbit hallway drift by `0.35%` to `0.49%` across tested seeds, because `cachePooled` already averages across coplanar neighbors.
3. **Coplanar pooling (`poolCoplanarIrradiance`):** Simplified to 4 axial coplanar neighbors (slot 0) gated on active probe-ray reads this frame (`head.x == frameIndex && head.z >= 8`), inverse-variance weighted by `samples * head.z`, with `dot(n, nNormal) >= 0.9`, plane offset `<= 0.25 * cellSize`, and `cacheSeesAt` visibility guard. Probe rays read `cachePooled`, while cache update rays read raw settled `light[1 - writeParity]`, preventing feedback diffusion both temporally and across multi-bounce updates.

## Five-seed orbit hallway far-wall drift (`-2.0` stops)

Savitzky-Golay 61-frame smoothed luminance standard deviation as a percentage of mean, averaged across the five far-wall patches (`nose_right`, `nose_left`, `nose_top`, `far_port`, `far_stbd`).

### Standing (`frames 100..1100`)

| Seed | `main` `f3188b37a` | Final (`#345` linear, `head.z >= 8`) | Uniform `sqrt(demand)` (`head.z >= 2`) |
|---|---:|---:|---:|
| `0` | 1.312% | 1.844% | 2.007% |
| `37` | 1.884% | 1.705% | 1.987% |
| `101` | 1.972% | 1.912% | 1.906% |
| `211` | 1.853% | 1.975% | 2.278% |
| `503` | 1.176% | 1.522% | 1.850% |
| Mean | 1.639% | 1.792% | 2.006% |
| Worst | 1.972% | 1.975% | 2.278% |

### Walking (`scripts/hallway-walk.json`, `frames 100..900`)

| Seed | `main` `f3188b37a` | Final (`#345` linear, `head.z >= 8`) | Uniform `sqrt(demand)` (`head.z >= 2`) |
|---|---:|---:|---:|
| `0` | 1.803% | 2.347% | 2.582% |
| `37` | 2.166% | 2.053% | 2.845% |
| `101` | 3.413% | 3.356% | 4.072% |
| `211` | 1.898% | 2.234% | 2.599% |
| `503` | 2.186% | 2.401% | 2.313% |
| Mean | 2.293% | 2.478% | 2.882% |
| Worst | 3.413% | 3.356% | 4.072% |

## Lag verification

| Check | `main` `f3188b37a` | Branch | Gate |
|---|---:|---:|---|
| Take A `farA` (`lamp-hall-64`, `x:-40:-20`, switch off / on frames) | 434 / 178 | 434 / 178 | `<= 1.1x main` (pass, 1.000x) |
| Take B Earth ramp (`exposure -2.0`, far-wall pre / ramp luma diff) | baseline | -0.18% / +0.15% | within `1.0%` (pass) |
| `ProbeCacheLightRenderTests` (`TERTIUS_NOISE_PHASES=all`) | 5 / 5 pass | 5 / 5 pass | all pass |

## Matched 5-run interleaved A/B timings (`aleph`, RX 9060 XT, RADV)

`1920 x 1080` at 2/3 render scale, `--video none --step-timestamps on`, cooked BC7/BC5 Blue Danube art against `main` `f3188b37a`.

| Scene | Pass | `main` `f3188b37a` (ms) | Branch (ms) | Delta (ms) | Verdict |
|---|---|---:|---:|---:|---|
| Deck (`scripts/temporal-upscale-timing.json`) | GPU frame (no capture) | 8.423 | 8.489 | +0.067 (+0.8%) | Within noise |
| Deck | `screen probes: cache sweep` | 0.046 | 0.048 | +0.003 | |
| Deck | `screen probes: cache update` | 0.334 | 0.396 | +0.062 | |
| Deck | `screen probes: rays` | 2.558 | 2.547 | -0.011 | |
| Exit cabin (`scripts/ter-kh4g-cabin-timing.json`) | GPU frame (no capture) | 9.804 | 9.849 | +0.045 (+0.5%) | Within noise |
| Exit cabin | `screen probes: cache sweep` | 0.041 | 0.045 | +0.003 | |
| Exit cabin | `screen probes: cache update` | 0.277 | 0.351 | +0.075 | |
| Exit cabin | `screen probes: rays` | 2.787 | 2.771 | -0.016 | |

VRAM delta: `+4.0 MiB` (`CachePooledBytes = 16 x 262,144` bytes in `ScreenProbePass.CacheTable`).

## RADV shader occupancy (`RADV_DEBUG=nocache,shaderstats`, RX 9060 XT)

| Shader | `main` VGPRs / Subgroups per SIMD | Branch VGPRs / Subgroups per SIMD | Spilled VGPRs |
|---|---:|---:|---:|
| `screen_probe_trace.comp` | `192` / `8` | `192` / `8` | `0` |
| `screen_probe_cache_sweep.comp` | `48` / `32` | `48` / `32` | `0` |
| `screen_probe_cache_plan.comp` | `36` / `32` | `36` / `32` | `0` |
| `screen_probe_cache.comp` | `120` / `12` | `120` / `12` | `0` |
| `screen_probe_cache_reduce.comp` | `24` / `32` | `96` / `16` | `0` |
| `screen_probe_cache_pool.comp` (WarmCache only) | n/a | `96` / `16` | `0` |
| `screen_probe_cache.comp` (warm-up) | `168` / `9` | `168` / `9` | `0` |

## Textured ship-interior comparisons (`main` `f3188b37a` left, branch right)

Cooked BC7/BC5 content without `--gray-box`, plain 60 fps `h264`/`yuv420p`, 240 settled frames after 60-frame preroll, paired with 61-frame running-mean boil heatmaps:

| Clip | Scene and camera | Video | Heatmap | Boil RMS (`main -> branch`) | Boil p99 (`main -> branch`) |
|---|---|---|---|---:|---:|
| Shuttle cabin unbelt | `demo-exit`, `cabin-camera` | `cabin-unbelt-main-vs-branch.mp4` | `cabin-unbelt-boil-heatmap.png` | `3.619 -> 3.617` | `21.16 -> 21.10` |
| Shuttle cabin walk | `demo-surface`, `follow-camera` | `cabin-walk-main-vs-branch.mp4` | `cabin-walk-boil-heatmap.png` | `22.067 -> 22.142` | `54.27 -> 54.44` |
| Station hub deck | `demo-exit`, `deck-camera` | `deck-main-vs-branch.mp4` | `deck-boil-heatmap.png` | `0.982 -> 0.981` | `2.84 -> 2.83` |
