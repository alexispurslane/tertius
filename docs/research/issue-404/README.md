# Issue #404: Hash-grid cache continuity and coplanar pooling

Measures cache continuity across power-of-two distance shells (`L + 1` parent fallback), deterministic tangent-plane lookup jitter, non-fed-back coplanar neighbor pooling (`cachePooled`), and area/Neyman-weighted update ray allocation (`sqrt(demand)`).

Baseline commit: `main` `43c17c8c2a55e030b804008e0f71443f5d7e37a8` (A/B timings run against `main` `a92dd2ff2`, whose only renderer change after `43c17c8c2` is the debug view `TERTIUS_PROBE_VIEW=4`).

## Five-seed orbit hallway far-wall drift (`-2.0` stops)

Savitzky-Golay 61-frame smoothed luminance standard deviation as a percentage of mean, averaged across the five far-wall patches (`nose_right`, `nose_left`, `nose_top`, `far_port`, `far_stbd`).

### Standing (`frames 100..1100`)

| Seed | `main` `43c17c8c2` | Branch | Ratio |
|---|---:|---:|---:|
| `0` | 2.067% | 0.846% | 0.409× |
| `37` | 2.070% | 0.986% | 0.476× |
| `101` | 1.517% | 0.656% | 0.432× |
| `211` | 1.339% | 0.856% | 0.639× |
| `503` | 1.695% | 0.962% | 0.568× |
| Mean | 1.737% | 0.861% | 0.496× |
| Worst | 2.070% | 0.986% | 0.476× |

### Walking (`scripts/hallway-walk.json`, `frames 100..900`)

| Seed | `main` `43c17c8c2` | Branch | Ratio |
|---|---:|---:|---:|
| `0` | 2.183% | 1.565% | 0.717× |
| `37` | 2.345% | 1.795% | 0.765× |
| `101` | 3.349% | 1.944% | 0.580× |
| `211` | 2.319% | 1.704% | 0.735× |
| `503` | 2.282% | 2.013% | 0.882× |
| Mean | 2.496% | 1.804% | 0.723× |
| Worst | 3.349% | 2.013% | 0.601× |

## Lag verification

| Check | `main` `43c17c8c2` | Branch | Gate |
|---|---:|---:|---|
| Take A `farA` (`lamp-hall-64`, `x:-40:-20`, switch off / on frames) | 99 / 114 | 99 / 111 | `<= 1.1× main` (pass) |
| Take B Earth ramp (`exposure -4`, far-wall pre / ramp luma diff) | baseline | +0.17% / +0.34% | within `1.0%` (pass) |
| `ProbeCacheLightRenderTests` (`TERTIUS_NOISE_PHASES=all`) | 5 / 5 pass | 5 / 5 pass | all pass |

## Matched 5-run interleaved A/B timings (`aleph`, RX 9060 XT, RADV)

1920 × 1080 at 2/3 render scale, `--video none --step-timestamps on`, cooked BC7/BC5 Blue Danube art.

| Scene | Pass | `main` `a92dd2ff2` (ms) | Branch (ms) | Delta (ms) |
|---|---|---:|---:|---:|
| Deck (`scripts/temporal-upscale-timing.json`) | GPU frame (no capture) | 8.398 | 8.758 | +0.360 (+4.3%) |
| Deck | `screen probes: cache sweep` | 0.046 | 0.047 | +0.001 |
| Deck | `screen probes: cache update` | 0.334 | 0.568 | +0.235 |
| Deck | `screen probes: rays` | 2.562 | 2.684 | +0.121 |
| Exit cabin (`scripts/ter-kh4g-cabin-timing.json`) | GPU frame (no capture) | 9.715 | 10.087 | +0.372 (+3.8%) |
| Exit cabin | `screen probes: cache sweep` | 0.042 | 0.044 | +0.002 |
| Exit cabin | `screen probes: cache update` | 0.276 | 0.539 | +0.263 |
| Exit cabin | `screen probes: rays` | 2.774 | 2.890 | +0.116 |

VRAM delta: `+4.0 MiB` (`CachePooledBytes = 16 × 262,144` bytes in `ScreenProbePass.CacheTable`).

## Textured ship-interior comparisons (`main` `43c17c8c2` left, branch right)

Cooked BC7/BC5 content, 60 fps `h264`/`yuv420p`, 240 settled frames after 60-frame preroll, paired with 61-frame running-mean boil heatmaps:

- Shuttle cabin (`demo-exit`, `cabin-camera`, unbelt): `cabin-unbelt-main-vs-branch.mp4`, `cabin-unbelt-boil-heatmap.png` (`main` RMS `3.651` vs branch `3.648`).
- Shuttle cabin walk (`demo-surface`, `follow-camera`): `cabin-walk-main-vs-branch.mp4`, `cabin-walk-boil-heatmap.png` (`main` RMS `22.317` vs branch `22.198`).
- Station hub deck (`demo-exit`, `deck-camera`): `deck-main-vs-branch.mp4`, `deck-boil-heatmap.png` (`main` RMS `0.986`, `p99 2.84` vs branch `0.984`, `p99 2.82`).
