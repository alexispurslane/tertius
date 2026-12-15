# Issue #412: Variance-gated probe-space SH smoothing

## Summary

This change extends `#377`'s overlapped probe-space separable degree-1 local linear SH filter (`screen_probe_harmonics.comp` and `screen_probe_harmonics_young.comp`) to engage when `THE BOX` or `THE MOTION` cuts diffuse long-history frames on noisy surfaces while pixel `age` remains at `LongCap` (48 frames).

- Zero new render targets, buffers, passes, or `ScreenProbePush` fields (`ScreenProbePush` remains 248 bytes).
- Five-seed `scripts/hallway-walk.json` (`-2.0` stops, frames 100..900) ceiling 61-frame boil drops by `11.32%` (`2.5875 -> 2.2945`), and whole-frame boil drops by `2.79%` (`4.0485 -> 3.9354`). On five-seed standing orbit hallway runs, the five-seed mean boil (`0.5279 -> 0.5279`), ceiling boil (`0.5096 -> 0.5096`), and far-wall drift (`1.337% -> 1.337%`) stay identical to `main` `a8311f426` to four decimal places, with seed `37` whole-frame boil shifting by `-0.0001` (`0.5268 -> 0.5267`).
- Cooked BC7/BC5 ship interiors (`1280 x 720`, 240 frames) keep `#417` firefly suppression intact and calm moving surfaces further:
  - `demo-surface` `cabin-walk`: lower-center floor `max_d2` drops `31.4%` over frames 0..49 (`2.42 -> 1.66`) and `5.7%` over all 240 frames (`2.61 -> 2.46`).
  - `demo-exit` `cabin-unbelt`: right handrail `p995_d1` drops `18.8%` over frames 0..49 (`17.15 -> 13.93`) and `7.5%` over all 240 frames (`11.26 -> 10.41`).
  - `demo-exit` `deck-walk`: whole-frame boil stays unchanged (`0.5982 -> 0.5982`, `+0.01%`).
- `airlock-close.json` (`-7.953238` stops, `fall.py`) adds zero lag (`182 -> 182` frames to stay under 2%, `+120: 0.114 -> 0.114`, `+240: 0.002 -> 0.002`).
- Matched 5-run interleaved A/B timings on `aleph` (RX 9060 XT, RADV, `1920 x 1080` at 2/3 render scale, `--video none`, against `main` `a8311f426`):
  - Blue Danube deck (`scripts/temporal-upscale-timing.json`): `8.457 -> 8.436 ms` (`-0.021 ms`, `-0.3%`, within noise).
  - Exit cabin (`scripts/ter-kh4g-cabin-timing.json`): `9.875 -> 9.874 ms` (`-0.000 ms`, `-0.0%`, within noise, `+0.002 ms` in `screen probes: filter`).
- RADV shader statistics (`MESA_SHADER_CACHE_DISABLE=1 RADV_DEBUG=nocache,shaderstats`) confirm zero VGPR spills and unchanged occupancy across all 65 compiled pipelines. `screen_probe_harmonics.comp` stays at `48` VGPRs, `32` subgroups per SIMD, `1024` bytes LDS, `10` VMEM clauses, and `85` branches, and `screen_probe_harmonics_young.comp` is unchanged.

## Calibration and unified model

Before choosing a deadband, we measured per-probe `(age, diffuseFrames, sqrt(diffuseNoise))` distributions on `main` `a8311f426` across calm settled scenes and moving scenes:

| Scene | Regime | Young (`age < 47`) | Cut `< 47` / `< 16` | `diffuseFrames` p5 / p50 | `sqrt(diffuseNoise)` p50 / p95 |
|---|---|---:|---:|---:|---:|
| `orbit-ceil` | Calm settled | `0.0-0.2%` | `0.2-2.2%` / `0.0%` | `48.0 / 48.0` | `0.019 / 0.048` |
| `hallway-stand` | Calm settled | `0.0-0.1%` | `0.0-0.4%` / `0.0%` | `48.0 / 48.0` | `0.020 / 0.055` |
| `deck-walk` | Calm spinning deck | `0.4-0.9%` | `0.5-10.3%` / `0.0-0.3%` | `38.5-48.0 / 48.0` | `0.017 / 0.207` |
| `MatteFloorUnderWindow` (settled) | Calm synthetic | `0.0%` | `0.0-0.1%` / `0.0%` | `48.0 / 48.0` | `0.032 / 0.213` |
| `MatteFloorUnderCloseLamp` (settled) | Calm sharp pool | `0.0%` | `0.0-0.1%` / `0.0%` | `48.0 / 48.0` | `0.038 / 0.268` |
| `MirrorFloorBeforeGlowingBlock` (settled) | Calm mirror | `0.0%` | `0.0%` / `0.0%` | `48.0 / 48.0` | `0.104 / 0.609` |
| `cabin-unbelt` | Moving pilot | `0.3-1.8%` | `2.5-23.0%` / `1.1-13.3%` | `2.7-48.0 / 48.0` | `0.055 / 0.348` |
| `cabin-walk` | Moving camera aisle | `3.4-43.9%` | `24.0-56.1%` / `9.5-34.5%` | `2.0-6.8 / 40-48` | `0.095 / 0.268` |
| `hallway-walk` | Moving camera corridor | `0.0-2.6%` | `77.0-82.7%` / `64.2-74.1%` | `2.1 / 3.0-5.6` | `0.031 / 0.065` |

Two calibration findings shaped the formula:

1. Gating on `diffuseNoise` alone fails on calm settled views. Dark metallic mirrors (`p95 = 0.609`), sharp close-lamp shadows (`p95 = 0.268`), and dim deck crevices (`p95 = 0.207`) have high relative noise at full 48-frame histories (`diffuseFrames == LongCap`).
2. Gating on `diffuseFrames < LongCap` alone wakes up `13%` to `27%` of 3 x 3-dilated probes on the calm spinning `deck-walk` because slow Earth rotation gently trims `diffuseFrames` to `30..46`.

Computing excess temporal variance combines both quantities into one physical measure:

```glsl
float rawNoise = countsDiffuseNoiseOf(counts.y);
float noise = rawNoise > 0.0 ? rawNoise : 0.0;
float excessVar = noise * max(1.0 / max(frames, 1.0) - 1.0 / LongCap, 0.0);
float varAge = excessVar > ExcessVarDeadband
    ? max(LongCap * (ExcessVarDeadband / excessVar) - 1.0, frames)
    : LongCap;
return min(age, varAge);
```

- When `frames == LongCap`, `excessVar` is identically `0`, so calm settled surfaces stay at the `LongCap - 1` early-out regardless of relative noise on dark albedos or mirrors.
- When `excessVar` stays at or below `ExcessVarDeadband = 0.007^2` (`0.7%` relative display-level RMS standard error, at most `~1.8` display levels out of 255 at full display level `1.0` and `~0.9` at mid-tone `0.5`), gentle calm box trims stay untouched (`deck-walk` direct active probes stay within `+0.1%` of `#377`).
- Above `ExcessVarDeadband`, `varAge` drops continuously from `LongCap - 1` down toward `frames` with zero discontinuity at `LongCap - 1`, matching `#377`'s `sqrt(LongCap / (minAge + 1) - 1)` reach curve.
- Flooring `varAge` at `frames` ensures uncut young histories (`frames == age`) remain identical to `#377` and prevents mildly trimmed dark crevices from jumping to full blur reach.

## Cooked BC7/BC5 ship-interior videos, strips, and boil heatmaps

All user-facing videos are plain 60 fps `h264`/`yuv420p` side-by-side MP4 files (`main` `a8311f426` left, branch right) captured without `--gray-box`. Comparison strips show 2x nearest-zoomed crops with `main` on the top row and branch on the bottom row.

| Clip | Scene and camera | Video | Heatmap | 2x comparison strips | Boil mean (`main -> branch`) | Boil p95 (`main -> branch`) |
|---|---|---|---|---|---:|---:|
| Shuttle cabin walk | `demo-surface`, `follow-camera` | `media/cabin-walk-sbs.mp4` | `media/cabin-walk-boil.png` | `media/cabin-walk-floor-strip.png`, `media/cabin-walk-floor-probe-strip.png` | `20.1994 -> 20.1356` (`-0.32%`) | `41.0776 -> 40.9313` (`-0.36%`) |
| Shuttle cabin unbelt | `demo-exit`, `cabin-camera` | `media/cabin-unbelt-sbs.mp4` | `media/cabin-unbelt-boil.png` | `media/cabin-unbelt-rail-strip.png` | `1.0960 -> 1.0951` (`-0.08%`) | `2.6977 -> 2.7199` (`+0.82%`) |
| Station deck walk | `demo-exit`, `deck-camera` | `media/deck-walk-sbs.mp4` | `media/deck-walk-boil.png` | n/a | `0.5982 -> 0.5982` (`+0.01%`) | `0.9246 -> 0.9251` (`+0.06%`) |

### `#417` floor-spot and handrail preservation metrics (`1280 x 720`)

| Clip and window | Metric | `main` (`a8311f426`) | Branch | Delta |
|---|---|---:|---:|---:|
| `cabin-walk` full render, frames 0..49 | Lower-center floor `max_d2` / `mean_d2` | `2.42` / `0.66` | `1.66` / `0.57` | `-31.4%` / `-13.6%` |
| `cabin-walk` full render, all 240 frames | Lower-center floor `max_d2` / `mean_d2` | `2.61` / `0.65` | `2.46` / `0.60` | `-5.7%` / `-7.7%` |
| `cabin-walk` `TERTIUS_PROBE_VIEW=1`, frames 0..49 | Lower-center floor `max_d2` / `mean_d2` | `3.05` / `0.86` | `2.51` / `0.80` | `-17.7%` / `-7.0%` |
| `cabin-walk` `TERTIUS_PROBE_VIEW=1`, all 240 frames | Lower-center floor `max_d2` / `mean_d2` | `4.70` / `0.85` | `5.25` / `0.86` | `+11.7%` / `+1.2%` |
| `cabin-unbelt` full render, frames 0..49 | Right handrail `max_d1` / `p995_d1` | `63.25` / `17.15` | `50.67` / `13.93` | `-19.9%` / `-18.8%` |
| `cabin-unbelt` full render, all 240 frames | Right handrail `max_d1` / `p995_d1` | `63.25` / `11.26` | `104.62` / `10.41` | `+65.4%` / `-7.5%` |

Note on `cabin-unbelt` all-240-frames `max_d1`: a single-pixel handrail spike around frame 116 reaches `max_d1 = 104.62` (`max_val = 182.33`, matching `#417`'s `108.69` / `183.12` baseline in `docs/research/issue-417/README.md`), while `p995_d1` improves from `11.26` to `10.41` (`-7.5%`) over all 240 frames and from `17.15` to `13.93` (`-18.8%`) over frames 0..49.

## Five-seed orbit hallway checks (`-2.0` stops, internal quantitative)

Five seeds (`0, 37, 101, 211, 503`), measured via streaming 61-frame running-mean boil (whole frame and ceiling band `x=240..1040, y=0..160`) and 61-frame Savitzky-Golay drift across five far-wall patches (`nose_left`, `nose_right`, `nose_top`, `far_port`, `far_stbd`).

### Standing hallway (frames 100..1100)

| Seed | Far-wall drift (`main -> branch`) | Whole-frame boil (`main -> branch`) | Ceiling boil (`main -> branch`) |
|---|---:|---:|---:|
| `0` | `1.524% -> 1.524%` | `0.5300 -> 0.5300` | `0.5115 -> 0.5115` |
| `37` | `1.792% -> 1.792%` | `0.5268 -> 0.5267` | `0.5092 -> 0.5092` |
| `101` | `1.175% -> 1.175%` | `0.5274 -> 0.5274` | `0.5068 -> 0.5068` |
| `211` | `1.229% -> 1.229%` | `0.5285 -> 0.5285` | `0.5100 -> 0.5100` |
| `503` | `0.965% -> 0.965%` | `0.5270 -> 0.5270` | `0.5105 -> 0.5105` |
| Mean | `1.337% -> 1.337%` (`+0.000%`) | `0.5279 -> 0.5279` (`0.00%`) | `0.5096 -> 0.5096` (`0.00%`) |

### Walking hallway (`scripts/hallway-walk.json`, frames 100..900)

| Seed | Far-wall drift (`main -> branch`) | Whole-frame boil (`main -> branch`) | Ceiling boil (`main -> branch`) |
|---|---:|---:|---:|
| `0` | `9.318% -> 9.327%` | `4.0587 -> 3.9447` (`-2.81%`) | `2.6011 -> 2.3048` (`-11.39%`) |
| `37` | `9.408% -> 9.418%` | `4.0372 -> 3.9237` (`-2.81%`) | `2.5884 -> 2.2946` (`-11.35%`) |
| `101` | `8.377% -> 8.383%` | `4.0485 -> 3.9350` (`-2.80%`) | `2.5846 -> 2.2940` (`-11.24%`) |
| `211` | `8.503% -> 8.510%` | `4.0447 -> 3.9328` (`-2.77%`) | `2.5601 -> 2.2705` (`-11.31%`) |
| `503` | `8.497% -> 8.505%` | `4.0536 -> 3.9409` (`-2.78%`) | `2.6033 -> 2.3085` (`-11.32%`) |
| Mean | `8.821% -> 8.829%` (`+0.008%`) | `4.0485 -> 3.9354` (`-2.79%`) | `2.5875 -> 2.2945` (`-11.32%`) |

## Lag and RED-to-GREEN checks

| Check | `main` (`a8311f426`) | Branch |
|---|---:|---:|
| `airlock-close.json` (`-7.953238` stops, `fall.py`) | `182` frames (`+120: 0.114`, `+240: 0.002`) | `182` frames (`+120: 0.114`, `+240: 0.002`) |
| `ProbeVarianceGatedShRenderTests` 5-seed box-cut floor blotch | `0.0178` (RED, bound `0.0170`) | `0.0156` (`-12.4%`, GREEN) |
| `ProbeVarianceGatedShRenderTests` 5-seed box-cut floor churn | `0.0033` (RED, bound `0.00315`) | `0.0030` (`-9.1%`, GREEN) |
| `ProbeVarianceGatedShRenderTests` calm floor churn / close lamp / mirror | `0.0006` / `3.6844` / `7.9808` | `0.0006` / `3.6844` / `7.9808` (identical) |
| `ProbeHistoryLagRenderTests` default seed 0 | `11 / 11` pass | `11 / 11` pass |
| `ProbeHistoryLagRenderTests` 5-seed (`TERTIUS_NOISE_PHASES=all`) | `8 / 11` pass (3 pre-existing outliers) | `9 / 11` pass (`MetalFloor` rising now passes; pre-existing `Glow` falling seed 503 `+0.0285` vs `+0.0270` main and `MetalFloor` steady seed 503 `+0.0277` unchanged) |

## Interleaved A/B GPU timings (`aleph`, RX 9060 XT, `1920 x 1080`, 2/3 render scale)

### Full frame span (5 interleaved runs, `--video none`)

| Scene | `main` median (ms) | Branch median (ms) | Delta (ms) | `screen probes` pass (ms) | Verdict |
|---|---:|---:|---:|---:|---|
| Blue Danube deck (`scripts/temporal-upscale-timing.json`) | `8.457` | `8.436` | `-0.021` (`-0.3%`) | `4.148 -> 4.131` (`-0.017`) | Within noise |
| Exit cabin (`scripts/ter-kh4g-cabin-timing.json`) | `9.875` | `9.874` | `-0.000` (`-0.0%`) | `4.561 -> 4.566` (`+0.005`) | Within noise |

### Per-step GPU breakdown (3 interleaved runs, `--step-timestamps on`)

| Scene | GPU frame (no capture) | `screen probes: filter` | `screen probes: harmonics` |
|---|---:|---:|---:|
| Blue Danube deck | `8.469 -> 8.463 ms` (`-0.006 ms`, within noise) | unchanged (`< 0.001 ms`) | unchanged (`< 0.001 ms`) |
| Exit cabin | `9.809 -> 9.810 ms` (`+0.000 ms`, within noise) | `0.115 -> 0.117 ms` (`+0.002 ms`) | unchanged (`< 0.001 ms`) |

## RADV shader register occupancy (`RADV_DEBUG=nocache,shaderstats`, RX 9060 XT)

| Shader | `main` VGPRs / Subgroups per SIMD | Branch VGPRs / Subgroups per SIMD | Spilled VGPRs | LDS (bytes) | VMEM clauses |
|---|---:|---:|---:|---:|---:|
| `screen_probe_harmonics.comp` | `48` / `32` | `48` / `32` | `0` | `1024` | `10 -> 10` |
| `screen_probe_harmonics_young.comp` | unchanged | unchanged | `0` | `0` | unchanged |

## Verification

- `Tertius.slnx` Checked build with `--warnaserror`: 0 warnings, 0 errors.
- All 7 CPU-only .NET test projects passed in Checked with 0 failures (`Core` 1,217, `Simulation` 2,084, `Physics` 1,498 passed / 8 skipped, `Assets` 70, `Unions` 59, `Style` 276, `Slop` 603).
- Python tools test suite (`unittest discover -s tools -p 'test_*.py'`): 821 tests, OK (1 skipped).
- Full Checked `Tertius.Rendering.Tests` (`tools/parallel_tests.py`): 4,298 total, 4,287 passed, 0 failed, 11 skipped.
