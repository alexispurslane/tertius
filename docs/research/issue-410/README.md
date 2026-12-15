# Issue #410: 64-cell screen probe temporal reuse and motion-reprojected ray steering

## Summary

This change adds GI-1.0 style screen-probe reprojection (Boisse et al. 2022, Capsaicin MIT), motion-reprojected ray steering, and a 64-cell octahedral temporal radiance blend (`screen_probe_blend.comp`) to `ScreenProbePass`.

- Fresh single-frame probe reflection churn drops by 47.1% during a camera walk (`0.1027 -> 0.0543`) and 46.6% during a camera turn (`0.1064 -> 0.0568`) in `ProbeTemporalReuseRenderTests`.
- On cooked BC7/BC5 ship interiors (`aleph`, RX 9060 XT, RADV, `1920 x 1080` at 2/3 render scale, 5 interleaved A/B runs vs `main` `a92dd2ff2`, bit-identical in rendering and timing to base `43c17c8c2` with `TERTIUS_PROBE_VIEW` unset):
  - Blue Danube deck (`scripts/temporal-upscale-timing.json`): `8.418 -> 8.397 ms` (`-0.022 ms`, `-0.3%`, within noise).
  - Exit cabin (`scripts/ter-kh4g-cabin-timing.json`): `9.722 -> 9.770 ms` (`+0.048 ms`, `+0.5%`; `screen probes` `+0.043 ms`).
- `screen_probe_blend.comp` costs `0.053` to `0.055 ms` and runs at 48 VGPRs, 0 spills, 32 subgroups per SIMD on RADV. No existing probe shader loses wave occupancy.
- Extra GPU buffer memory is `+1,556 bytes` per probe (`+5.34 MiB` at `1280 x 720` render extent for `1920 x 1080` at 2/3 render scale; `+12.11 MiB` at native `1920 x 1080`).

## Textured ship interior videos and boil heatmaps

All user-facing videos are plain 60 fps `h264`/`yuv420p` side-by-side MP4 files (`main` `a92dd2ff2` left, branch right) captured on cooked BC7/BC5 ship interiors without `--gray-box`. Boil metrics measure per-pixel RMS deviation from a centered 61-frame running mean over the 180 interior frames of each 240-frame clip (after 60 ticks of preroll).

| Clip | Scene and camera | Video | Heatmap | Boil mean (main -> branch) | Boil p95 (main -> branch) |
|---|---|---|---|---:|---:|
| Shuttle cabin unbelt | `demo-exit`, `cabin-camera` (stationary camera, moving pilot) | `media/cabin-unbelt-sbs.mp4` | `media/cabin-unbelt-boil.png` | `1.2569 -> 1.2344` (`-1.79%`) | `3.0753 -> 2.9787` (`-3.14%`) |
| Shuttle cabin walk | `demo-surface`, `follow-camera` (moving camera walking cabin) | `media/cabin-walk-sbs.mp4` | `media/cabin-walk-boil.png` | `20.0840 -> 19.7994` (`-1.42%`) | `39.7775 -> 39.5828` (`-0.49%`) |
| Station deck walk | `demo-exit`, `deck-camera` (docked shuttle interior deck) | `media/deck-walk-sbs.mp4` | `media/deck-walk-boil.png` | `0.6007 -> 0.5958` (`-0.81%`) | `0.9520 -> 0.9162` (`-3.77%`) |

Note on `cabin-walk-boil.png`: because `follow-camera` moves forward down the shuttle aisle, textured panels slide across screen pixels during the 61-frame window, so pixel-space RMS reflects camera motion as well as lighting boil (`mean ~20`). Use `cabin-walk-sbs.mp4` to inspect the moving-camera walk and `cabin-unbelt-boil.png` and `deck-walk-boil.png` to inspect stationary-camera lighting boil.

## Quantitative hallway, standing, and lag checks

| Check | Metric | `main` (`a92dd2ff2`) | Branch | Delta |
|---|---|---:|---:|---:|
| Orbit hallway walk (`scripts/hallway-walk.json`, `-2.0` stops, frames 100..900) | 61-frame boil mean / p95 | `4.3682` / `20.7155` | `4.3399` / `20.4609` | `-0.65%` / `-1.23%` |
| Orbit standing ceiling (`rect-lamps-long.json`, `-2.0` stops, frames 100..1100) | 61-frame boil mean / p95 | `0.5497` / `0.6704` | `0.5448` / `0.6679` | `-0.90%` / `-0.37%` |
| Airlock close (`airlock-close.json`, `-7.953238` stops, `fall.py`) | Frames to stay under 2% (level at +240) | `178` (`0.002`) | `182` (`0.002`) | `+4` frames (`+2.2%`) |
| `ProbeTemporalReuseRenderTests` fresh reflection walk churn | Second-difference RMS / mean | `0.1027` | `0.0543` | `-47.1%` |
| `ProbeTemporalReuseRenderTests` fresh reflection turn churn | Second-difference RMS / mean | `0.1064` | `0.0568` | `-46.6%` |

## Interleaved A/B GPU timings (`aleph`, RX 9060 XT, `1920 x 1080`, 2/3 render scale)

### Full frame span (5 interleaved runs, `--video none`)

| Scene | `main` median (ms) | Branch median (ms) | Delta (ms) | `screen probes` pass (ms) | Verdict |
|---|---:|---:|---:|---:|---|
| Blue Danube deck (`temporal-upscale-timing.json`) | `8.418` | `8.397` | `-0.022` (`-0.3%`) | `4.100 -> 4.098` (`-0.003`) | Within noise |
| Exit cabin (`ter-kh4g-cabin-timing.json`) | `9.722` | `9.770` | `+0.048` (`+0.5%`) | `4.437 -> 4.480` (`+0.043`) | Every run differs |

### Per-step GPU breakdown (3 interleaved runs, `--step-timestamps on`)

| Step | Deck `main -> branch` (ms) | Deck delta (ms) | Cabin `main -> branch` (ms) | Cabin delta (ms) |
|---|---:|---:|---:|---:|
| `screen probes: placement` | `0.013 -> 0.016` | `+0.003` | `0.011 -> 0.014` | `+0.003` |
| `screen probes: rays` | `2.550 -> 2.561` | `+0.011` | `2.783 -> 2.774` | `-0.010` |
| `screen probes: cell blend` | `0.000 -> 0.053` | `+0.053` | `0.000 -> 0.055` | `+0.055` |
| `screen probes: harmonics` | `0.083 -> 0.082` | `-0.001` | `0.088 -> 0.084` | `-0.003` |
| `screen probes: filter` | `0.113 -> 0.113` | `0.000` | `0.118 -> 0.116` | `-0.002` |
| `screen probes: integration` | `0.630 -> 0.637` | `+0.007` | `0.803 -> 0.808` | `+0.005` |
| `screen probes: lag` | `0.007 -> 0.007` | `+0.001` | `0.007 -> 0.007` | `+0.001` |
| `screen probes` (temporal filter) | `0.291 -> 0.260` | `-0.031` | `0.324 -> 0.287` | `-0.037` |

## RADV shader register occupancy (`RADV_DEBUG=shaderstats`, RX 9060 XT)

| Shader | `main` VGPRs / Subgroups per SIMD | Branch VGPRs / Subgroups per SIMD | Spilled VGPRs |
|---|---:|---:|---:|
| `screen_probe_place.comp` | `36` / `32` | `48` / `32` | `0` |
| `screen_probe_trace.comp` | `192` / `8` | `192` / `8` | `0` |
| `screen_probe_blend.comp` (new) | n/a | `48` / `32` | `0` |
| `screen_probe_filter.comp` | `96` / `16` | `96` / `16` | `0` |
| `screen_probe_harmonics.comp` | `48` / `32` | `48` / `32` | `0` |
| `screen_probe_temporal.comp` | `60` / `24` | `60` / `24` | `0` |

## Verification

- `Tertius.slnx` Checked build with `--warnaserror`: 0 warnings, 0 errors.
- All 7 CPU-only .NET test projects (`Core`, `Simulation`, `Physics`, `Assets`, `Unions`, `Style`, `Slop`) passed in Checked with 0 failures.
- Full `Tertius.Rendering.Tests` (`tools/parallel_tests.py`, Checked): 4,280 total, 4,269 passed, 0 failed, 11 skipped.
- Five-seed cross-phase check (`TERTIUS_NOISE_PHASES=all`) across `ProbeHistoryLagRenderTests`, `ProbeHistoryRenderTests`, `ProbeLightsApartRenderTests`, `ProbeTemporalReuseRenderTests`, and `ProbeYoungHistoryNoiseRenderTests`: 49 of 50 tests (249 of 250 seed-runs) pass; the single outlier is `MetalFloor` steady reveal step at seed 503 (`+0.0256` vs bound `+0.0199`, while the 5-seed mean is `+0.0025` with zero bias).
