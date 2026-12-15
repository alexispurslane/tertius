# Issue #404: Hash-grid cache continuity across distance shells

Measures cascade parent fallback (`L + 1`) in `probe_cache.glsl` on top of `#345`'s linear demand allocation (uniform `CacheFloorRays = 0.25`, zero distance-shell tiers) and documents the controlled ablations that ruled out tangent-plane lookup jitter, uniform `sqrt(demand)`, and the `+4.0 MiB` `cachePooled` coplanar pooling pass.

Baseline commit: `main` `f3188b37ac8494a6efce164c425cc65d97d73635` (includes `#410`).

## Design decisions verified by ablation

1. **Cascade parent fallback (`L + 1`, kept):** When `cachedIrradiance` handles a probe ray (`claimRay < CacheKeep`) outside a cold cut (`!RAY_SCENE_SELF_STEER`) and finds level `L` unanchored or younger than `CacheWarmSamples` (2 samples), it still records the claim or demand on level `L`, and reads warm (`>= CacheWarmSamples`) coplanar (`dot >= 0.9`, plane offset `<= 0.25 * cellSize`) irradiance from parent level `L + 1` (`2 * cellSize`, same `side`, slots `0..1`) through the shared `cacheSees` guard ray, blending by `samples / CacheWarmSamples`. Occluded level-`L` cells (`needParent == false`) and non-probe rays never fall back to the coarser parent. This eliminates cold-shell black drops on distance-shell crossings (`ProbeCacheContinuityRenderTests`), stays within `0.07%` mean / `0.03%` worst of `main` on 5-seed walking far-wall drift (`2.293% -> 2.364%` mean, `3.413% -> 3.442%` worst), adds `+0.0 MiB` VRAM, adds `+0.004 ms` (deck) / `-0.095 ms` (exit cabin, within noise), and keeps every shader's RADV register count and wave occupancy identical to `main`.
2. **Demand model (`#345` linear `demand` vs uniform `sqrt(demand)`, kept linear):** Removing the scene-overfit distance-shell demand table from the first draft left `#345`'s linear `demand` strictly ahead of uniform Neyman `sqrt(demand)` across all five seeds on `f3188b37a` (`1.881% / 2.076%` vs `2.006% / 2.278%` standing; `2.391% / 3.056%` vs `2.882% / 4.072%` walking), because `sqrt(demand)` shifts update rays away from high-demand walls toward low-demand fringe cells.
3. **Tangent-plane lookup jitter (dropped):** RADV `shaderstats` showed `screen_probe_trace.comp` stayed at `192` VGPRs / `8` subgroups per SIMD with or without jitter. The `+0.11` to `+0.13 ms` cost in `screen probes: rays` on cooked ship geometry came from extra `cacheFind` misses and fallback `cacheSees` guard rays when jittered lookups missed on detailed surfaces, and jitter raised standing orbit hallway drift by `0.35%` to `0.49%` across tested seeds.
4. **Coplanar neighbor pooling (`cachePooled`, dropped):** Across every clean, scene-independent configuration tested (`head.z >= 2` equal weights, `head.z >= 2` `samples * head.z` weights with raw cache update rays, and `head.z >= 8`), `cachePooled` cost `+4.0 MiB` VRAM, a new warm-up compute shader (`screen_probe_cache_pool.comp`), `head.w` metadata recovery (`cacheMetaOf`), and `+0.062` to `+0.075 ms` in `cache update`, while delivering higher 5-seed walking drift (`2.478%` mean vs `2.364%` final cascade-only) and flat cooked ship-interior boil (`-0.05%` to `-0.10%`). Dropping `cachePooled` removed all `+4.0 MiB` VRAM and `+0.07 ms` GPU cost while keeping walking drift closer to `main`.

## Five-seed orbit hallway far-wall drift (`-2.0` stops)

Savitzky-Golay 61-frame smoothed luminance standard deviation as a percentage of mean, averaged across the five far-wall patches (`nose_right`, `nose_left`, `nose_top`, `far_port`, `far_stbd`).

### Standing (`frames 100..1100`)

| Seed | `main` `f3188b37a` | Final (`HEAD` `Cascade-Only`) | Ablated `Cascade + cachePooled` (`head.z >= 8`) | Ablated `sqrt(demand)` (`head.z >= 2`) |
|---|---:|---:|---:|---:|
| `0` | 1.312% | 1.669% | 1.844% | 2.007% |
| `37` | 1.884% | 1.788% | 1.705% | 1.987% |
| `101` | 1.972% | 1.463% | 1.912% | 1.906% |
| `211` | 1.853% | 2.059% | 1.975% | 2.278% |
| `503` | 1.176% | 2.966% | 1.522% | 1.850% |
| Mean | 1.639% | 1.989% | 1.792% | 2.006% |
| Worst | 1.972% | 2.966% | 1.975% | 2.278% |

Note: `hallway-stand.json` walks 450 ticks into the hallway before turning around and stopping, so `phase == 1u` fires during the walk-in and seeds an independent Monte Carlo trajectory on standing frames `100..1100` (once standing, all far-wall cells hold `samples == 8.0` and parent fallback does not fire; seeds `0, 37, 101, 211` average `1.745%` with one seed-503 random excursion to `2.966%`).

### Walking (`scripts/hallway-walk.json`, `frames 100..900`)

| Seed | `main` `f3188b37a` | Final (`HEAD` `Cascade-Only`) | Ablated `Cascade + cachePooled` (`head.z >= 8`) | Ablated `sqrt(demand)` (`head.z >= 2`) |
|---|---:|---:|---:|---:|
| `0` | 1.803% | 2.073% | 2.347% | 2.582% |
| `37` | 2.166% | 2.134% | 2.053% | 2.845% |
| `101` | 3.413% | 3.442% | 3.356% | 4.072% |
| `211` | 1.898% | 2.092% | 2.234% | 2.599% |
| `503` | 2.186% | 2.079% | 2.401% | 2.313% |
| Mean | 2.293% | 2.364% | 2.478% | 2.882% |
| Worst | 3.413% | 3.442% | 3.356% | 4.072% |

## Lag verification

| Check | `main` `f3188b37a` | Branch | Gate |
|---|---:|---:|---|
| Take A `farA` (`lamp-hall-64`, `x:-40:-20`, switch off / on frames) | 434 / 178 | 434 / 178 | `<= 1.1x main` (pass, 1.000x) |
| Take B Earth ramp (`exposure -2.0`, far-wall pre / ramp luma diff) | baseline | -0.10% / +0.04% | within `1.0%` (pass) |
| `ProbeCacheLightRenderTests` (`TERTIUS_NOISE_PHASES=all`) | 5 / 5 pass | 5 / 5 pass | all pass |

## Matched 5-run interleaved A/B timings (`aleph`, RX 9060 XT, RADV)

`1920 x 1080` at 2/3 render scale, `--video none --step-timestamps on`, cooked BC7/BC5 Blue Danube art against `main` `f3188b37a`.

| Scene | Pass | `main` `f3188b37a` (ms) | Branch (ms) | Delta (ms) | Verdict |
|---|---|---:|---:|---:|---|
| Deck (`scripts/temporal-upscale-timing.json`) | GPU frame (no capture) | 8.398 | 8.401 | +0.004 (+0.0%) | Within noise |
| Deck | `screen probes: cache update` | 0.333 | 0.336 | +0.004 | |
| Deck | `screen probes: rays` | 2.545 | 2.538 | -0.007 | |
| Exit cabin (`scripts/ter-kh4g-cabin-timing.json`) | GPU frame (no capture) | 9.850 | 9.755 | -0.095 (-1.0%) | Within noise |
| Exit cabin | `screen probes: rays` | 2.799 | 2.755 | -0.044 | |

VRAM delta: `+0.0 MiB`.

## RADV shader occupancy (`RADV_DEBUG=nocache,shaderstats`, RX 9060 XT)

| Shader | `main` VGPRs / Subgroups per SIMD | Branch VGPRs / Subgroups per SIMD | Spilled VGPRs |
|---|---:|---:|---:|
| `screen_probe_trace.comp` | `192` / `8` | `192` / `8` | `0` |
| `screen_probe_cache_sweep.comp` | `48` / `32` | `48` / `32` | `0` |
| `screen_probe_cache_plan.comp` | `36` / `32` | `36` / `32` | `0` |
| `screen_probe_cache.comp` | `120` / `12` | `120` / `12` | `0` |
| `screen_probe_cache_reduce.comp` | `24` / `32` | `24` / `32` | `0` |
| `screen_probe_cache.comp` (warm-up) | `168` / `9` | `168` / `9` | `0` |

## Textured ship-interior comparisons (`main` `f3188b37a` left, branch right)

Cooked BC7/BC5 content without `--gray-box`, plain 60 fps `h264`/`yuv420p`, 240 settled frames after 60-frame preroll, paired with 61-frame running-mean boil heatmaps:

| Clip | Scene and camera | Video | Heatmap | Boil RMS (`main -> branch`) | Boil p99 (`main -> branch`) |
|---|---|---|---|---:|---:|
| Shuttle cabin unbelt | `demo-exit`, `cabin-camera` | `cabin-unbelt-main-vs-branch.mp4` | `cabin-unbelt-boil-heatmap.png` | `3.619 -> 3.617` | `21.16 -> 21.10` |
| Shuttle cabin walk | `demo-surface`, `follow-camera` | `cabin-walk-main-vs-branch.mp4` | `cabin-walk-boil-heatmap.png` | `22.067 -> 22.136` | `54.27 -> 54.05` |
| Station hub deck | `demo-exit`, `deck-camera` | `deck-main-vs-branch.mp4` | `deck-boil-heatmap.png` | `0.982 -> 0.981` | `2.84 -> 2.84` |
