# Issue #411: Plane-aware corner contact occlusion and adaptive screen probes

Base commit: `main` at `f3188b37ac8494a6efce164c425cc65d97d73635` (includes `#410` 64-cell probe temporal reuse).
Branch: `issue-411-adaptive-corner-probes`.

## Problem

Two corner and silhouette defects lived in `ScreenProbePass`:

1. Un-plane-weighted contact occlusion `probesKept`. `screen_probe_integrate.comp` read `probesKept` from a 2D `RGBA8` image with bilinear filtering across four tiles. At a 90-degree crease between a bright ceiling and a dark wall, the wall probe's high `keptShare` (from seeing the white ceiling as its blocker) bled across the crease onto ceiling pixels and over-darkened them.
2. Missing probes on secondary planes and silhouette gaps. Each `16 x 16` tile held one jittered base probe. When a tile straddled a 90-degree corner, a thin pillar, or the narrow floor strip between a walking character's legs (`demo-exit`, `cabin-unbelt`), its single base probe landed on the wall or foreground leg. Floor pixels whose nearest coplanar neighbor lay 16 or more pixels away fell into the single-probe `best` fallback, which scored only infinite tangent-plane distance with no normal check. A leg or vertical wall probe could win `best`, painting razor-sharp `16 x 16` squares on the floor.

## Unified design

The branch keeps one unified probe model across the entire pass:

1. Plane-aware per-probe `keptShare` without VGPR regression. `ScreenProbePass` removes the 2D `keptShares` image and stores each probe's contact-occlusion `keptShare` in `adaptiveBuffer` as double-buffered half-float `uvec2` entries (temporally smoothed with `ProbeKeptAlpha = 1 / LongCap` across coplanar reprojection) plus a gathered array computed in `screen_probe_harmonics.comp` with the exact same coplanar `5 x 5` tent weights as the spherical harmonics. In `screen_probe_integrate.comp`, `Gathered` projects each probe's spherical harmonics linearly onto `s.normal` and `dominant` inside `addProbe` instead of carrying 27 floats of `vec3 c[9]`. That change frees 18 floats per pixel, letting `addProbe` accumulate plane-aware `g.kept += weight * readProbeKept(n)` while holding exact RADV occupancy (`120 VGPRs`, `0` spills, `12 subgroups/SIMD`).
2. Deterministic adaptive corner and silhouette probes. After `screen_probe_place.comp`, three compute passes run under step `screen probes: adaptive placement`:
   - `screen_probe_adaptive_find.comp` inspects all 256 pixels of each `16 x 16` tile against the `3 x 3` base probe grid. A lit pixel fails coverage when its own tile's base probe misses its surface plane (`symmetricPlane * cos^4(normal) < 0.05` at `FindPlaneWidth = 0.08`, catching > 62 deg normal jumps and >= 20 % depth steps) AND either the `3 x 3` base grid leaves an interpolation hole (`hoodCover < 0.005`) or the pixel sits inside a concave contact-occlusion crease (`openShare < 0.92`). Tiles with at least `MinFailedPixels = 6` uncovered pixels pick one deterministic per-frame hashed pixel from the failed set.
   - `screen_probe_adaptive_alloc.comp` runs a single-workgroup deterministic prefix sum with overflow-safe uniform Bresenham thinning capped at 25 % of base probes (`(baseProbes + 3) / 4`), writing each admitted tile's global probe index into `tileAdaptiveCurrent` (`0` when none) and indirect dispatch counts for the rest of the pass.
   - `screen_probe_adaptive_place.comp` populates `ProbeRecord`, coplanar previous-frame reprojection (searching both base and previous adaptive probes through shared `screen_probe_reproject.glsl`), and fp16 `keptShare` for allocated overflow slots, and clears unused overflow slots so no stale record survives from `N - 2`.
3. Same pipeline for base and adaptive probes. `screen_probe_trace.comp`, `screen_probe_blend.comp`, `screen_probe_harmonics.comp`, `screen_probe_filter.comp`, and `screen_probe_harmonics_young.comp` dispatch indirectly over `baseCount + overflowCount` probes in one 1D grid, using `probeTileOf` and `findBestProbeInTile`. `screen_probe_filter.comp` adds a seam-free symmetric half-cell parallax check (`dot(seenFromNeighbor, ownDir) >= seenFromNeighborLen * cos(0.5 * CellAngle)`) so probes sitting against a near contact wall do not smear reflection edges back into probes farther from the wall. `screen_probe_integrate.comp` visits base and adaptive probes through `visitProbe` in the `3 x 3` gather neighborhood (skipping the 16 outer `5 x 5` tiles on calm covered pixels, which is bit-identical) and scores the `g.total <= 1e-4` fallback by plane agreement, normal agreement (`1e-4 + normalSq`), and screen proximity.
4. Push constant budget. `ScreenProbePush` stays at exact 256 bytes (`Contract.Assert(sizeof(ScreenProbePush) <= 256)`), packing `MaxOverflow` into the 4-byte padding slot after `NoiseSeed` and pointing `Adaptive` at `AdaptiveHeader` in `adaptiveBuffer`.

## GPU timing and memory (`aleph`, RX 9060 XT, RADV)

Matched interleaved A/B runs (`tools/ab-timing/ab_run.sh` and `ab_report.py`) at `1920 x 1080` display resolution (2/3 render scale, `1280 x 720` render extent, `3,600` base probes, cap `900` overflow probes) on cooked BC7/BC5 Blue Danube scenes (`--video none`):

| Scene | Runs | `main` median (ms) | Branch median (ms) | Delta (ms) | Delta (%) |
|---|---:|---:|---:|---:|---:|
| Blue Danube deck (`scripts/temporal-upscale-timing.json`) | 5 | 8.389 | 8.953 | +0.564 | +6.7% |
| Exit cabin (`scripts/ter-kh4g-cabin-timing.json`) | 5 | 9.769 | 10.435 | +0.666 | +6.8% |

Per-step breakdown from 3-run `--step-timestamps on` interleaved A/B:

| Step | Blue Danube deck delta (ms) | Exit cabin delta (ms) |
|---|---:|---:|
| `screen probes: rays` | +0.399 (2.553 -> 2.951) | +0.371 (2.799 -> 3.171) |
| `screen probes: adaptive placement` | +0.052 (0.000 -> 0.052) | +0.055 (0.000 -> 0.055) |
| `screen probes: integration` | ~0.000 (within noise) | +0.092 (0.818 -> 0.910) |
| `screen probes: filter` | +0.042 (0.112 -> 0.154) | +0.039 (0.117 -> 0.156) |
| `screen probes: harmonics` | +0.029 (0.082 -> 0.111) | +0.026 (0.085 -> 0.111) |
| `screen probes: cell blend` | +0.012 (0.053 -> 0.065) | +0.012 (0.055 -> 0.067) |
| `screen probes: cache update` | +0.007 (0.332 -> 0.340) | +0.031 (0.276 -> 0.307) |
| `composite` + `leaving light` / `sun shadows` | -0.025 | -0.028 |

- Overflow probe fraction: ray time scales linearly with probe count, indicating ~13 to 15 % active overflow probes on the dense ship deck and cabin (well below the 25 % cap), and `74 / 920` (8.0 %) in the corner-and-pillar test scene.
- VRAM delta at `1280 x 720` render extent (`1920 x 1080` at 2/3 scale): `+4.83 MiB` (`+4.693 MiB` for `+900` overflow probe slots across per-probe buffers plus `+0.148 MiB` for `adaptiveBuffer`, minus `0.014 MiB` for the removed `keptShares` 2D image).
- RADV `shaderstats` (`MESA_SHADER_CACHE_DISABLE=1`): `0` VGPR spills across all 114 compiled shaders (53 compute shaders). `screen_probe_integrate.comp` remains at `120 VGPRs` and `12 subgroups per SIMD`, and `screen_probe_filter.comp` remains at `96 VGPRs` and `16 subgroups per SIMD`.

## Corner, silhouette, and boil verification

### Behavioral GPU tests (`AdaptiveCornerProbeRenderTests`, `ContactOcclusionJunctionRenderTests`, `RoughReflectionEdgeTests`)

| Metric | `main` (`f3188b37a`) | Branch (`#411`) |
|---|---:|---:|
| White ceiling / dark wall crease kept share (on/off mean / min) | 0.7267 / 0.6640 | 0.7675 / 0.6915 (local `reach 0`: 0.8740) |
| Fresh 90-degree crease ceiling peak/interior and max step | 1.755 / 0.769 | 1.097 / 0.012 |
| Panning 5-px thin pillar relative error vs wide reference | 0.7229 | 0.0060 (peak/wide 1.004) |
| Moving hallway creases (on/off mean / min: ceiling, floor) | 0.8061 / 0.7272, 0.8152 / 0.7418 | 0.8236 / 0.7631, 0.8210 / 0.7631 |
| Floor strip between two foreground legs (relError / max tile jump) | (fallback blockiness) | 0.0102 / 0.0342 |
| `ContactOcclusionJunctionRenderTests` colored corner flicker (on / off) | 0.0018 / 0.0020 (`#308`) | 0.0006285 / 0.0007425 |
| `RoughReflectionEdgeTests` contact width (0.25 / 0.38 / 0.50, seed 0) | 5.87 / ~24 / 29.45 (bounds 9.79 / 26.84 / 37.27) | 5.43 / 19.36 / 32.00 |
| Determinism across repeated runs | bit-identical | bit-identical (`74 / 230` overflow probes) |

### Cooked BC7/BC5 textured ship interiors (`main` left vs branch right)

| Clip | Metric | `main` (`f3188b37a`) | Branch (`#411`) | Delta | Media |
|---|---|---:|---:|---:|---|
| `demo-exit`, `cabin-camera` (`cabin-unbelt`) | 61-frame boil mean / p95 | 1.2252 / 2.8763 | 1.2088 / 2.5625 | -1.34% / -10.91% | [cabin-unbelt-sbs.mp4](media/cabin-unbelt-sbs.mp4), [cabin-unbelt-boil.png](media/cabin-unbelt-boil.png) |
| `demo-exit`, `cabin-unbelt` frames 32..42 legs crop (full render) | Frame-to-frame luma churn mean / p95 | 3.716 / 18.154 | 3.453 / 16.791 | -7.08% / -7.50% | [cabin-unbelt-legs-2x.png](media/cabin-unbelt-legs-2x.png) |
| `demo-exit`, `cabin-unbelt` frames 32..42 legs crop (`TERTIUS_PROBE_VIEW=1`) | Frame-to-frame luma churn mean / p95 | 6.218 / 28.932 | 5.953 / 28.231 | -4.27% / -2.42% | [cabin-unbelt-legs-probeview-2x.png](media/cabin-unbelt-legs-probeview-2x.png) |
| `demo-surface`, `follow-camera` (`cabin-walk`) | 61-frame boil mean / p95 | 19.8197 / 39.8095 | 19.8649 / 39.9751 | +0.23% / +0.42% | [cabin-walk-sbs.mp4](media/cabin-walk-sbs.mp4), [cabin-walk-boil.png](media/cabin-walk-boil.png) |
| `demo-exit`, `deck-camera` (`deck-walk`) | 61-frame boil mean / p95 | 0.5971 / 0.9346 | 0.5937 / 0.9159 | -0.57% / -2.01% | [deck-walk-sbs.mp4](media/deck-walk-sbs.mp4), [deck-walk-boil.png](media/deck-walk-boil.png) |

In the zoomed 2x leg-gap strips (`cabin-unbelt-legs-2x.png` and `cabin-unbelt-legs-probeview-2x.png`, frames 32, 35, 38, and 41), every bright `16 x 16` probe-tile square between and beside the walking pilot's legs on `main` disappears on this branch.

### Quantitative checks (internal)

- `scripts/hallway-walk.json` (`-2.0` stops, frames 100..900): 61-frame boil mean `4.3399 -> 4.5430` (`+4.68%`), p95 `20.4609 -> 25.6303` (`+25.27%`), reflecting sharper spatial crease and contact-reflection gradients crossing the fixed-pixel window during camera walk.
- `docs/research/issue-243/scripts/rect-lamps-long.json` (1001 frames, `-2.0` stops): boil mean `0.5448 -> 0.5549` (`+1.86%`), p95 `0.6679 -> 0.6604` (`-1.13%`).
- `docs/research/issue-243/scripts/airlock-close.json` (`-7.953238` stops): frames to stay under 2 % unchanged at `182 -> 182`.
