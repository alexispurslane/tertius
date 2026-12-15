# Issue #411: Plane-aware corner contact occlusion and adaptive screen probes

Base commit: `main` at `deecd8019f4528449431bd19b07534f3d863a1dd` (includes `#410` 64-cell probe temporal reuse and `#417` diffuse probe firefly suppression).
Branch: `issue-411-adaptive-corner-probes`.

## Problem

Two corner and silhouette defects lived in `ScreenProbePass`:

1. Un-plane-weighted contact occlusion `probesKept`. `screen_probe_integrate.comp` read `probesKept` from a 2D `RGBA8` image with bilinear filtering across four tiles. At a 90-degree crease between a bright ceiling and a dark wall, the wall probe's high `keptShare` (from seeing the white ceiling as its blocker) bled across the crease onto ceiling pixels and over-darkened them.
2. Missing probes on secondary planes and silhouette gaps. Each `16 x 16` tile held one jittered base probe. When a tile straddled a 90-degree corner, a thin pillar, or the narrow floor strip between a walking character's legs (`demo-exit`, `cabin-unbelt`), its single base probe landed on the wall or foreground leg. Floor pixels whose nearest coplanar neighbor lay 16 or more pixels away fell into the single-probe `best` fallback, which scored only infinite tangent-plane distance with no normal check. A leg or vertical wall probe could win `best`, painting razor-sharp `16 x 16` squares on the floor.

## Unified design

The branch keeps one unified probe model across the entire pass:

1. Plane-aware per-probe `keptShare` without VGPR regression. `ScreenProbePass` removes the 2D `keptShares` image and stores each probe's contact-occlusion `keptShare` in `adaptiveBuffer` as double-buffered half-float `uvec2` entries (temporally smoothed with `ProbeKeptAlpha = 1 / LongCap` across coplanar reprojection) plus a gathered array computed in `screen_probe_harmonics.comp` with strictly un-sparkle-weighted coplanar `5 x 5` tent weights (so cell 0's `#417` sparkle weight never skews `probeKeptGathered`). In `screen_probe_integrate.comp`, `Gathered` projects each probe's spherical harmonics linearly onto `s.normal` and `dominant` inside `addProbe` instead of carrying 27 floats of `vec3 c[9]`. That change frees 18 floats per pixel, letting `addProbe` accumulate plane-aware `g.kept += weight * readProbeKept(n)` while holding exact RADV occupancy (`120 VGPRs`, `0` spills, `12 subgroups/SIMD`).
2. Deterministic adaptive corner and silhouette probes. After `screen_probe_place.comp`, three compute passes run under step `screen probes: adaptive placement`:
   - `screen_probe_adaptive_find.comp` inspects all 64 `2 x 2` pixel quads in each `16 x 16` tile against the `3 x 3` base probe grid. A quad counts when all four pixels are lit, coplanar (`QuadNormalCosine = 0.85`, plane offset within `FindPlaneWidth = 0.08`), uncovered by their own tile's base probe (`symmetricPlane * cos^4(normal) < 0.05`, catching > 62 deg normal jumps and >= 20 % depth steps), AND either left in an interpolation hole by the `3 x 3` base grid (`hoodCover < 0.005`) or inside a concave contact-occlusion crease (`openShare < 0.80`). Tiles with at least `MinFailedQuads = 1` coherent uncovered quad pick one deterministic per-frame hashed pixel from those quads while skipping 1-pixel sub-quad bevels and edge ribbons. Early-exiting each quad on its first covered pixel also cuts `adaptive placement` GPU time nearly in half.
   - `screen_probe_adaptive_alloc.comp` runs a single-workgroup deterministic prefix sum with overflow-safe uniform Bresenham thinning capped at 25 % of base probes (`(baseProbes + 3) / 4`), writing each admitted tile's direct global probe index into `tileAdaptiveCurrent` (`0` when none) and indirect dispatch counts for the rest of the pass.
   - `screen_probe_adaptive_place.comp` populates `ProbeRecord`, coplanar previous-frame reprojection (searching both base and previous adaptive probes through shared `screen_probe_reproject.glsl`), and fp16 `keptShare` for allocated overflow slots, and clears unused overflow slots so no stale record survives from `N - 2`.
3. Same pipeline for base and adaptive probes. `screen_probe_trace.comp`, `screen_probe_blend.comp`, `screen_probe_harmonics.comp`, `screen_probe_filter.comp`, and `screen_probe_harmonics_young.comp` dispatch indirectly over `baseCount + overflowCount` probes in one 1D grid, using `probeTileOf` and `findBestProbeInTile`.
   - `screen_probe_harmonics.comp` resolves the `5 x 5` coplanar neighborhood once across lanes `0..hoodCount-1` into shared memory (`2 KiB` LDS) and reuses it across `#417` Pass 1, `#417` Pass 2, and un-sparkle-weighted `keptSum`, holding `60 VGPRs`, `0` spills, and `24 subgroups/SIMD`.
   - `screen_probe_filter.comp` adds a seam-free symmetric parallax check (`dot(seenFromNeighbor, ownDir) >= seenFromNeighborLen * 0.5`, 60 deg) so probes sitting against a near contact wall do not smear reflection edges back into probes farther from the wall while keeping valid flat-floor neighbors on near-wall walks.
   - `screen_probe_integrate.comp` visits base and adaptive probes through `visitProbe` in the `3 x 3` gather neighborhood (skipping the 16 outer `5 x 5` tiles on calm covered pixels, which is bit-identical) and scores the `g.total <= 1e-4` fallback by plane agreement, normal agreement (`0.05 + 0.95 * normalSq`, matching `lobeShare(90 deg)^4 = 0.0625` so 1-pixel handrail bevels prefer their adjacent face over distant unrelated horizontal surfaces while still rejecting foreground occluders), and screen proximity.
4. Push constant budget and reset synchronization. `ScreenProbePush` stays at exact 256 bytes (`Contract.Assert(sizeof(ScreenProbePush) <= 256)`), packing `MaxOverflow` into the 4-byte padding slot after `NoiseSeed` and pointing `Adaptive` at `AdaptiveHeader` in `adaptiveBuffer`. `ScreenProbePass.Clear()` includes `PipelineStageFlags2.DrawIndirectBit` in its pre-fill `SrcStageMask` so mid-run history resets synchronize against prior indirect dispatches.

## Adaptive overflow count and `CreaseOpenShare` calibration

Actual `overflowCount / baseCount` measured over the 120 filmed frames at `1280 x 720` render extent (`1920 x 1080` at 2/3 render scale, `base = 3,600`, cap `900` = 25 %):

| Classifier configuration | Blue Danube deck (`mean / min / max`) | Exit cabin (`mean / min / max`) | `AdaptiveCornerProbeRenderTests` |
|---|---|---|---|
| Per-pixel `MinFailedPixels = 6`, `CreaseOpenShare = 0.92` | `580.1` (`16.11%`) | `611.0` (`16.97%`) | Pass |
| Per-pixel `MinFailedPixels = 6`, `CreaseOpenShare = 0.80` | `550.2` (`15.28%`) | `572.1` (`15.89%`) | Pass |
| Per-pixel `MinFailedPixels = 6`, `CreaseOpenShare = 0.75` | `543.5` (`15.10%`) | `559.7` (`15.55%`) | Fail (moving hallway ceiling `0.8172 < 0.82`) |
| Coherent `2 x 2` quad `MinFailedQuads = 1`, `CreaseOpenShare = 0.80` (final) | `355.9` (`9.89%`, min `316` / `8.78%`, max `390` / `10.83%`) | `460.4` (`12.79%`, min `431` / `11.97%`, max `494` / `13.72%`) | Pass (all 9 tests, `62 / 920` = `6.7%` in test scene) |

`CreaseOpenShare = 0.80` with coherent `2 x 2` quads cuts overflow probes by 39 % on deck (`16.11% -> 9.89%`) and 25 % on cabin (`16.97% -> 12.79%`) while keeping full margin on every corner, occlusion, reflection, and firefly test.

## GPU timing and memory (`aleph`, RX 9060 XT, RADV)

Matched interleaved A/B runs (`tools/ab-timing/ab_run.sh` and `ab_report.py`) at `1920 x 1080` display resolution (2/3 render scale, `1280 x 720` render extent, `3,600` base probes, cap `900` overflow probes) on cooked BC7/BC5 Blue Danube scenes (`--video none`) against `origin/main` (`deecd8019`):

| Scene | Runs | `main` (`deecd8019`) median (ms) | Branch median (ms) | Delta (ms) | Delta (%) |
|---|---:|---:|---:|---:|---:|
| Blue Danube deck (`scripts/temporal-upscale-timing.json`) | 5 | 8.430 | 8.795 | +0.364 | +4.3% |
| Exit cabin (`scripts/ter-kh4g-cabin-timing.json`) | 5 | 9.798 | 10.414 | +0.616 | +6.3% |

Per-step breakdown from 3-run `--step-timestamps on` interleaved A/B against `origin/main` (`deecd8019`):

| Step | Blue Danube deck delta (ms) | Exit cabin delta (ms) |
|---|---:|---:|
| Total frame span (3-run median) | +0.337 (8.450 -> 8.787) | +0.585 (9.825 -> 10.410) |
| `screen probes: rays` | +0.236 (2.534 -> 2.769) | +0.323 (2.766 -> 3.090) |
| `screen probes: adaptive placement` | +0.038 (0.000 -> 0.038) | +0.042 (0.000 -> 0.042) |
| `screen probes: integration` | +0.022 (0.635 -> 0.657) | +0.177 (0.816 -> 0.993) |
| `screen probes: filter` | +0.029 (0.112 -> 0.142) | +0.030 (0.116 -> 0.146) |
| `screen probes: cell blend` | +0.008 (0.053 -> 0.061) | +0.010 (0.055 -> 0.065) |
| `screen probes: harmonics` | +0.006 (0.128 -> 0.134) | +0.008 (0.132 -> 0.140) |
| `screen probes: cache update` | +0.021 (0.259 -> 0.280) | +0.008 (0.275 -> 0.283) |

- VRAM delta at `1280 x 720` render extent (`1920 x 1080` at 2/3 scale): `+4.83 MiB` (`+4.693 MiB` for `+900` overflow probe slots across per-probe buffers plus `+0.148 MiB` for `adaptiveBuffer`, minus `0.014 MiB` for the removed `keptShares` 2D image).
- RADV `shaderstats` (`MESA_SHADER_CACHE_DISABLE=1`, `results/radv-vgpr.txt`): `0` VGPR spills across all 113 compiled shaders (54 compute shaders), and `0` SGPR spills across all 12 `ScreenProbePass` shaders. `screen_probe_integrate.comp` stays at `120 VGPRs` and `12 subgroups/SIMD`, `screen_probe_harmonics.comp` runs at `60 VGPRs`, `2 KiB` LDS, and `24 subgroups/SIMD`, `screen_probe_filter.comp` runs at `96 VGPRs` and `16 subgroups/SIMD`, and `adaptiveFind` / `adaptiveAlloc` / `adaptivePlace` all run at `48 VGPRs` and `32 subgroups/SIMD`.

## Corner, silhouette, `#417`, and boil verification

### Behavioral GPU tests (`AdaptiveCornerProbeRenderTests`, `ProbeDiffuseFireflyRenderTests`, `ContactOcclusionJunctionRenderTests`, `RoughReflectionEdgeTests`)

| Metric | `main` (`deecd8019`) | Branch (`#411` + `#417`) |
|---|---:|---:|
| White ceiling / dark wall crease kept share (on/off mean / min) | 0.7267 / 0.6640 | 0.7696 / 0.7090 (local `reach 0`: 0.8942) |
| Fresh 90-degree crease ceiling peak/interior and max step | 1.755 / 0.769 | 1.084 / 0.014 |
| Panning 5-px thin pillar relative error vs wide reference | 0.7229 | 0.0088 (peak/wide 1.008) |
| Moving hallway creases (on/off mean / min: ceiling, floor) | 0.8061 / 0.7272, 0.8152 / 0.7418 | 0.8221 / 0.7618, 0.8332 / 0.7729 |
| Floor strip between two foreground legs (relError / max tile jump) | (fallback blockiness) | 0.0111 / 0.0359 |
| `ContactOcclusionJunctionRenderTests` colored corner flicker (on / off) | 0.0018 / 0.0020 (`#308`) | 0.0005824 / 0.0005585 |
| `RoughReflectionEdgeTests` contact width (0.25 / 0.38 / 0.50, seed 0) | 5.87 / ~24 / 29.45 (bounds 9.79 / 26.84 / 37.27) | 5.55 / 20.28 / 34.28 |
| `ProbeDiffuseFireflyRenderTests` isolated thin bar (`maxVal/median`, `maxD1/median`) | 1.19 / 0.10 | 1.188 / 0.101 |
| `ProbeDiffuseFireflyRenderTests` sunlit floor walk (`maxD2/mean` steer+guide on / off) | <= 0.25 | 0.194 / 0.251 |
| Determinism across repeated runs | bit-identical | bit-identical (`62 / 230` overflow probes) |

### Cooked BC7/BC5 textured ship interiors (`main` `deecd8019` left vs branch right)

| Clip | Metric | `main` (`deecd8019`) | Branch (`#411`) | Delta | Media |
|---|---|---:|---:|---:|---|
| `demo-exit`, `cabin-camera` (`cabin-unbelt`) | 61-frame boil mean / p95 | 1.1001 / 2.7259 | 1.0571 / 2.3660 | -3.90% / -13.20% | [cabin-unbelt-sbs.mp4](media/cabin-unbelt-sbs.mp4), [cabin-unbelt-boil.png](media/cabin-unbelt-boil.png) |
| `demo-exit`, `cabin-unbelt` frames 32..42 legs crop (full render) | Frame-to-frame luma churn mean / p95 | 2.184 / 9.489 | 2.082 / 8.562 | -4.64% / -9.78% | [cabin-unbelt-legs-2x.png](media/cabin-unbelt-legs-2x.png) |
| `demo-exit`, `cabin-unbelt` frames 32..42 legs crop (`TERTIUS_PROBE_VIEW=1`) | Frame-to-frame luma churn mean / p95 | 3.731 / 14.715 | 3.482 / 13.503 | -6.67% / -8.24% | [cabin-unbelt-legs-probeview-2x.png](media/cabin-unbelt-legs-probeview-2x.png) |
| `demo-exit`, `cabin-unbelt` `#417` handrail ROI (full, all 240f) | `max_d1` / `p995_d1` / `max_val` | 108.69 / 11.27 / 183.12 | 67.01 / 8.78 / 90.42 | -38.3% / -22.1% / -50.6% | [issue417-rail-check.txt](results/issue417-rail-check.txt) |
| `demo-exit`, `cabin-unbelt` `#417` handrail ROI (`TERTIUS_PROBE_VIEW=1`, 50f) | `max_d1` / `p995_d1` / `max_val` | 77.23 / 23.05 / 131.55 | 60.37 / 15.78 / 114.70 | -21.8% / -31.5% / -12.8% | [issue417-rail-check.txt](results/issue417-rail-check.txt) |
| `demo-surface`, `follow-camera` (`cabin-walk`) | 61-frame boil mean / p95 | 20.1680 / 41.1956 | 20.0308 / 41.1198 | -0.68% / -0.18% | [cabin-walk-sbs.mp4](media/cabin-walk-sbs.mp4), [cabin-walk-boil.png](media/cabin-walk-boil.png) |
| `demo-surface`, `cabin-walk` `#417` floor ROI (`TERTIUS_PROBE_VIEW=1`, 50f) | `floor_4x8 max_d2` / `p95_d2` | 11.72 / 2.84 | 6.97 / 2.39 | -40.5% / -15.8% | [issue417-floor-check.txt](results/issue417-floor-check.txt) |
| `demo-surface`, `cabin-walk` `#417` floor ROI (full, all 240f) | `floor_4x8 max_d2` / `p95_d2` | 18.74 / 2.25 | 18.54 / 2.20 | -1.1% / -2.2% | [issue417-floor-check.txt](results/issue417-floor-check.txt) |
| `demo-exit`, `deck-camera` (`deck-walk`) | 61-frame boil mean / p95 | 0.5974 / 0.9262 | 0.5949 / 0.9079 | -0.42% / -1.98% | [deck-walk-sbs.mp4](media/deck-walk-sbs.mp4), [deck-walk-boil.png](media/deck-walk-boil.png) |

In the zoomed 2x leg-gap strips (`cabin-unbelt-legs-2x.png` and `cabin-unbelt-legs-probeview-2x.png`, frames 32, 35, 38, and 41), every bright `16 x 16` probe-tile square between and beside the walking pilot's legs on `main` disappears on this branch. In `cabin-unbelt-boil.png`, both cabin handrails and the upper wall-ceiling rib creases are visibly calmer than on `main` `deecd8019`.

### Quantitative checks (internal)

- `docs/research/issue-243/scripts/airlock-close.json` (`-7.953238` stops): frames to stay under 2 % stays at `182 -> 183` (`+120: 0.115 -> 0.115`, `+240: 0.002 -> 0.002`, last `0.0002 -> 0.0002`).
