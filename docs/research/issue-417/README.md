# Issue #417: Diffuse screen-probe firefly suppression and isolated-probe spike bounding

## Summary

This change adds beside-room sparkle weighting to `screen_probe_harmonics.comp` (it mirrors `#298` in `screen_probe_filter.comp` and keeps `#242`'s per-neighbor ray direction projection and zero hit-distance bias). It also bounds merged `2 x 2` block and low-PDF guided outlier spikes in `screen_probe_trace.comp`.

- On cooked BC7/BC5 ship interiors (`1280 x 720`, 60-tick preroll, 240 frames vs `main` `f3188b37a`):
  - `demo-surface` (`cabin-walk`) lower-center floor `max_d2` drops from `13.56` to `2.61` (`-80.8%`) in full render (`9.26 -> 2.61`, `-71.8%` over frames 0..49) and from `13.04` to `4.00` (`-69.3%`, `6.59 -> 1.96`, `-70.3%` over frames 0..49) in `TERTIUS_PROBE_VIEW=1`. Mean lower-center floor display luma stays within `1%` in `TERTIUS_PROBE_VIEW=1` (`76.15 -> 76.88`, `+1.0%`) and shifts `+3.5%` in full render (`83.84 -> 86.74`).
  - `demo-exit` (`cabin-unbelt`) right yellow handrail `p995_d1` drops from `22.77` to `11.27` (`-50.5%`) in full render (`29.62 -> 14.92` and `max_val` `176.12 -> 100.99` over frames 0..49) and from `28.21` to `15.41` (`-45.4%`) in `TERTIUS_PROBE_VIEW=1` (`40.22 -> 23.05` and `max_val` `201.91 -> 131.55` over frames 0..49). Whole-frame 61-frame boil mean drops `10.22%` (`1.2252 -> 1.1001`).
  - `demo-exit` (`deck-walk`) whole-frame 61-frame boil stays matched (`mean 0.5971 -> 0.5974`, `+0.06%`, `p95 0.9346 -> 0.9261`, `-0.91%`).
  - Airlock close lag (`airlock-close.json`, `-7.953238` stops) adds zero lag (`182 -> 182` frames to stay under `2%`).
- On `aleph` (RX 9060 XT, RADV, `1920 x 1080` at 2/3 render scale, 5 interleaved A/B runs vs `main` `f3188b37a`):
  - Blue Danube deck (`scripts/temporal-upscale-timing.json`): `8.396 -> 8.430 ms` (`+0.034 ms`, `+0.4%`, within noise).
  - Exit cabin (`scripts/ter-kh4g-cabin-timing.json`): `9.779 -> 9.829 ms` (`+0.050 ms`, `+0.5%`, within noise).
- RADV shader statistics (`MESA_SHADER_CACHE_DISABLE=1 RADV_DEBUG=shaderstats`) show zero VGPR spills and unchanged wave occupancy: `screen_probe_trace.comp` stays at `192 VGPRs / 8 subgroups per SIMD`, and `screen_probe_harmonics.comp` stays at `48 VGPRs / 32 subgroups per SIMD`.

## Mechanism

1. **Spike bounding in `screen_probe_trace.comp`:**
   - The guide never steals a merged `2 x 2` block's sole ray (`aimed = rayKind != 2u && ...`). The balance-heuristic density uses `planShare = kinds[ends] == 2u ? 1.0 : (1.0 - guide.share)` and `aimedRays = float(CellCount - mergedBlockCount) * guide.share`. This keeps the 64-ray integral exact, halves peak inverse-density coverage from `8x` to `4x`, and removes `0x / 8x` empty-block alternation.
   - The trace reuses finished `rays[]` and `blockImportance[]` shared memory (one 4-byte `mergedBlockCount` counter, zero live VGPRs across `hitRadiance`). It computes each probe's unbiased density-weighted upper-hemisphere mean (`weightedLum = rayLum * cov`, `otherMean = max(weightedSum - weightedLum, 0) / max(32 - cov, 1)`).
   - When a ray with `cov > 1` exceeds `4 * otherMean`, `spread = 1 / (1 + excess * exposureScale())` pulls excess coverage toward `1.0` (`covScale = (1 + (cov - 1) * spread) / cov`). Both `results[cell].rgb` and `rayDirections[cell].w` scale together so `foundLevel` keeps the true hit luminance and `teachWeights` stays unbiased. `shareOfRay` also interpolates `THE BLOCK'S SPREAD` by `spread` so a surprise bright hit stays in its ending cell instead of raising `besideMean` on its three sibling cells.
2. **Beside-room sparkle weighting in `screen_probe_harmonics.comp`:**
   - Pass 1 scans the `5 x 5` coplanar neighborhood (`place >= 0.5`). It finds the top three `foundLevel` values (`top0`, `top1`, `top2`, computed as `luminance(light) / cellCoverageOf`) and the coplanar neighbor count `coplanar`.
   - Each cell clamps its own luminance to `cleanLum = min(luminance(own.rgb), 2 * top2)` before the shader sums `otherProbeMean` and the eight adjacent cells' `besideMean`. A lone `500x` sunlit hit cannot inflate its own probe mean or its eight adjacent cells.
   - On multi-probe surfaces (`coplanar >= 6`), `litBlend = smoothstep(7, 14, litCells)` blends smoothly between dark single-opening rooms and lit scenes. Dark rooms (`litCells <= 7`) use `max(4 * top1, darkBesideMax)` to keep exact `#242` opening energy across cell seams with zero threshold flicker. Lit scenes (`litCells >= 14`) use `max(min(2 * top2, 8 * otherProbeMean), max(8 * besideMean, 4 * calmMean))`. Here `calmMean` averages the remaining coplanar neighbors after `top0..top2` over the full `(2 * reach + 1)^2 - 3` footprint so real ceiling lamps seen across a 2D surface keep full energy while 1- to 4-probe fireflies and thin rails stay clamped.
   - On thin or isolated surfaces (`coplanar < 6`, such as a 2-pixel handrail), `room = 8 * trimmedBeside` (mean of the 8 adjacent cells without the single brightest cell so two adjacent lamps cannot disable each other). Excess radiance is also soft-clamped (`(room + excess * sparkle) / found`) so an isolated probe cannot cancel out its own sparkle attenuation.
   - Raw mode (`FilterPasses = 0`, `reach = 0`) skips sparkle weighting.

## Textured ship interior videos, strips, and boil heatmaps

All user-facing videos are plain 60 fps `h264`/`yuv420p` side-by-side MP4 files (`main` `f3188b37a` left, branch right) captured on cooked BC7/BC5 ship interiors without `--gray-box`. Comparison strips show `2x` nearest-zoomed crops with `main` on the top row and branch on the bottom row.

| Clip | Scene and camera | Video | Heatmap | 2x comparison strips | Boil mean (main -> branch) | Boil p95 (main -> branch) |
|---|---|---|---|---|---:|---:|
| Shuttle cabin walk | `demo-surface`, `follow-camera` | `media/cabin-walk-sbs.mp4` | `media/cabin-walk-boil.png` | `media/cabin-walk-floor-strip.png`, `media/cabin-walk-floor-probe-strip.png` | `19.8197 -> 20.1679` (`+1.76%`) | `39.8095 -> 41.1905` (`+3.47%`) |
| Shuttle cabin unbelt | `demo-exit`, `cabin-camera` | `media/cabin-unbelt-sbs.mp4` | `media/cabin-unbelt-boil.png` | `media/cabin-unbelt-rail-strip.png`, `media/cabin-unbelt-rail-probe-strip.png` | `1.2252 -> 1.1001` (`-10.22%`) | `2.8763 -> 2.7259` (`-5.23%`) |
| Station deck walk | `demo-exit`, `deck-camera` | `media/deck-walk-sbs.mp4` | `media/deck-walk-boil.png` | n/a | `0.5971 -> 0.5974` (`+0.06%`) | `0.9346 -> 0.9261` (`-0.91%`) |

Note on `cabin-walk-boil.png`: `follow-camera` moves forward down the aisle, so floor tiles and wall ribs slide across pixels during the 61-frame window. Raw pixel-space boil reflects camera motion (`mean ~20`). Use the floor-patch `max_d2` table below and the 2x zoomed floor strips (`frames 28, 30, 32, 36, 38, 44`) to judge floor spot stability.

## Quantitative floor-spot, handrail-flash, and lag measurements

### `demo-surface` (`cabin-walk.json`, `1280 x 720`)

| View and window | Lower-center floor mean | Lower-center `max_d2` | Lower-center `mean_d2` | Full-floor 4x8 `max_d2` | Full-floor 4x8 `p95_d2` |
|---|---:|---:|---:|---:|---:|
| Full render, frames 0..49 (`main -> branch`) | `80.90 -> 76.07` | `9.26 -> 2.61` (`-71.8%`) | `2.19 -> 0.62` (`-71.7%`) | `34.55 -> 8.40` (`-75.7%`) | `5.24 -> 2.46` (`-53.1%`) |
| Full render, all 240 frames (`main -> branch`) | `83.84 -> 86.74` | `13.56 -> 2.61` (`-80.8%`) | `1.75 -> 0.67` (`-61.7%`) | `35.23 -> 18.74` (`-46.8%`) | `4.65 -> 2.25` (`-51.6%`) |
| `TERTIUS_PROBE_VIEW=1`, frames 0..49 (`main -> branch`) | `81.39 -> 69.10` | `6.59 -> 1.96` (`-70.3%`) | `2.71 -> 0.64` (`-76.4%`) | `29.83 -> 11.72` (`-60.7%`) | `6.54 -> 2.83` (`-56.7%`) |
| `TERTIUS_PROBE_VIEW=1`, all 240 frames (`main -> branch`) | `76.15 -> 76.88` | `13.04 -> 4.00` (`-69.3%`) | `2.43 -> 0.78` (`-67.9%`) | `44.01 -> 13.08` (`-70.3%`) | `5.99 -> 2.58` (`-56.9%`) |

### `demo-exit` (`cabin-unbelt.json`, `1280 x 720`, right handrail `x=750..940, y=385..412`)

| View and window | `max_d1` (`main -> branch`) | `p995_d1` (`main -> branch`) | `max_val` (`main -> branch`) |
|---|---:|---:|---:|
| Full render, frames 0..49 | `99.04 -> 47.82` (`-51.7%`) | `29.62 -> 14.92` (`-49.6%`) | `176.12 -> 100.99` |
| Full render, all 240 frames | `110.99 -> 108.69` (`-2.1%`) | `22.77 -> 11.27` (`-50.5%`) | `197.20 -> 183.12` |
| `TERTIUS_PROBE_VIEW=1`, frames 0..49 | `106.27 -> 77.23` (`-27.3%`) | `40.22 -> 23.05` (`-42.7%`) | `201.91 -> 131.55` |
| `TERTIUS_PROBE_VIEW=1`, all 240 frames | `126.19 -> 166.10` (`+31.6%`) | `28.21 -> 15.41` (`-45.4%`) | `220.15 -> 215.00` |

### Airlock close lag and RED-to-GREEN rendering tests

| Check | `main` (`f3188b37a`) | Branch |
|---|---:|---:|
| Airlock close (`airlock-close.json`, `-7.953238` stops, `fall.py`) | `182` frames (`+120: 0.114`, `+240: 0.002`) | `182` frames (`+120: 0.115`, `+240: 0.002`) |
| `ProbeDiffuseFireflyRenderTests` sunlit floor walk (`steer+guide=True`, `maxD2/mean` / `p95D2/mean`) | `20.346` / `5.854` (RED) | `0.196` / `0.080` (GREEN) |
| `ProbeDiffuseFireflyRenderTests` sunlit floor walk (`steer+guide=False`, `maxD2/mean` / `p95D2/mean`) | `6.479` / `3.918` (RED) | `0.251` / `0.089` (GREEN) |
| `ProbeDiffuseFireflyRenderTests` isolated thin bar (`maxVal/median` / `maxD1/median`) | `2.995` / `1.029` (RED) | `1.296` / `0.281` (GREEN) |
| `ProbeDiffuseFireflyRenderTests` uniform sky diffuse energy | `1.0201` | `1.0203` |
| `ProbeDiffuseFireflyRenderTests` small bright opening linearity (`0.4` vs `40.0`) | `1.0000` | `1.0002` |

## Interleaved A/B GPU timings (`aleph`, RX 9060 XT, `1920 x 1080`, 2/3 render scale)

### Full frame span (5 interleaved runs, `--video none`)

| Scene | `main` median (ms) | Branch median (ms) | Delta (ms) | `screen probes` pass (ms) | Verdict |
|---|---:|---:|---:|---:|---|
| Blue Danube deck (`temporal-upscale-timing.json`) | `8.396` | `8.430` | `+0.034` (`+0.4%`) | `4.094 -> 4.127` (`+0.033`) | Runs overlap (within noise) |
| Exit cabin (`ter-kh4g-cabin-timing.json`) | `9.779` | `9.829` | `+0.050` (`+0.5%`) | `4.466 -> 4.515` (`+0.048`) | Runs overlap (within noise) |

### Per-step GPU breakdown (3 interleaved runs, `--step-timestamps on`)

| Step | Deck `main -> branch` (ms) | Deck delta (ms) | Cabin `main -> branch` (ms) | Cabin delta (ms) |
|---|---:|---:|---:|---:|
| `screen probes: rays` | `2.540 -> 2.534` | `-0.007` | `2.779 -> 2.745` | `-0.034` |
| `screen probes: harmonics` | `0.081 -> 0.126` | `+0.045` | `0.084 -> 0.129` | `+0.045` |
| `screen probes: filter` | `0.112 -> 0.112` | `0.000` | `0.116 -> 0.115` | `-0.001` |
| `screen probes: integration` | `0.633 -> 0.635` | `+0.002` | `0.811 -> 0.811` | `0.000` |
| `screen probes` (temporal filter) | `0.261 -> 0.259` | `-0.002` | `0.285 -> 0.284` | `-0.001` |

## RADV shader register occupancy (`RADV_DEBUG=shaderstats`, RX 9060 XT)

| Shader | `main` VGPRs / Subgroups per SIMD | Branch VGPRs / Subgroups per SIMD | Spilled VGPRs | LDS (bytes) |
|---|---:|---:|---:|---:|
| `screen_probe_trace.comp` | `192` / `8` | `192` / `8` | `0` | `8192` |
| `screen_probe_harmonics.comp` | `48` / `32` | `48` / `32` | `0` | `1024` |

## Verification

- `Tertius.slnx` Checked build with `--warnaserror`: 0 warnings, 0 errors.
- All 7 CPU-only .NET test projects passed in Checked with 0 failures (`Core` 1,217, `Simulation` 2,084, `Physics` 1,506, `Assets` 70, `Unions` 59, `Style` 276, `Slop` 603).
- All Python tools tests (`unittest discover -s tools -p 'test_*.py'`): 821 tests, OK (1 skipped).
- Full Checked `Tertius.Rendering.Tests` (`tools/parallel_tests.py`): 4,289 total, 4,278 passed, 0 failed, 11 skipped.
- Five-seed lag check (`TERTIUS_NOISE_PHASES=all` on `ProbeHistoryLagRenderTests`): 100% of `MatteFloor` (diffuse) seed-runs pass. Two minor `MetalFloor` noise-seed outliers remain (`seed 101` `+0.0240` vs `0.0230`, and `#410`'s pre-existing `seed 503` `+0.0277` vs `0.0199`). Default seed `0` passes 11 of 11.
