# Issue #383: per-point reflections on wide panes

Wide glass panes seen from closer than their half width now reflect what each point sees, instead of what the box's middle sees. `ARCHITECTURE.md`, "The forward objects' own light", describes the model. This folder holds the offline study, the in-engine reflection tables, the boil heatmaps, the walk videos and the timing runs.

## Offline design comparison

We dumped the scene of the orbit pane (`pane-starboard-7`, instance 23, half extents 1.010 × 0.610 m, eye distance 0.570 m, F0 0.1600) and the exit cabin window (`pane-port-1`, instance 228, half extents 1.604 × 0.342 m, eye distance 0.309 m, F0 0.0052). Then `scripts/designs.py` path-traced each pixel's mirror reflection with `tools/pathtrace` (`ray` mode) and compared three designs against that reference:

- A 2D lattice of probes across the pane's surface (bilinear blend weighted by each probe's open-ray validity).
- A ray march against a single probe's depth map (`march-cell`, `march-smooth`, `march-exact`).
- A coarse lattice combined with depth marching (`hybrid`).

| Design | Orbit whole / ref | Orbit over space / ref | Exit whole / ref |
|---|---:|---:|---:|
| Middle probe (`main`) | 2.613 | 2.836 | 0.208 |
| Lattice 2 × 1 | 0.287 | 0.283 | 0.299 |
| Lattice 3 × 2 | 0.502 | 0.508 | 0.319 |
| Lattice 4 × 3 | 0.818 | 0.717 | 0.739 |
| Lattice 6 × 4 | 1.148 | 0.994 | 0.962 |
| Lattice 8 × 5 | 1.184 | 1.127 | 0.708 |
| Lattice 12 × 8 | 0.903 | 0.864 | 0.890 |
| March cell | 1.866 | 2.276 | 0.282 |
| March smooth | 2.046 | 2.623 | 0.139 |
| March exact | 2.057 | 2.552 | 1.243 |
| Hybrid 2 × 1 | 1.051 | 1.132 | 0.734 |
| Hybrid 4 × 3 | 0.920 | 0.862 | 0.800 |

Single-probe marching failed in both scenes (`results/orbit-sheet.png`, `results/exit-sheet.png`). In the orbit cabin, the player's body stands 0.27 m from the pane's middle and occludes the room walls and ceiling lamps from that probe. A depth march cannot invent light that the single probe never saw. The probe lattice places probes past the player's body, so the room walls, window frame and ceiling lamps appear where the mirror reference puts them.

## Spacing curves

Mean ratios move non-monotonically with lattice count. `scripts/run-spacing.sh` swept spacing `s` from 1.00 m down to 0.13 m across five eye distances. For each spacing, it measured per-pixel relative MAE and 8 × 8 block relative MAE against an independent reference trace (`reference-2` gives the Monte Carlo noise floor).

- Orbit at 0.57 m (`results/spacing-orbit-0-novalid.log`, noise floor block MAE 0.153, middle 1.641): `s = 0.40 m` (`6 × 4`, `k = 0.70`) gives block MAE 0.442. `s = 0.33 m` (`7 × 4`, `k = 0.58`) drops over-space mean to 0.638 (outside the ±20% band). `s = 0.27 m` (`8 × 5`, `k = 0.47`) cuts block MAE to 0.350. It also keeps both whole (1.157) and over space (1.108) inside ±20%.
- Orbit at 1.17 m (`results/spacing-orbit-0.6.log`, noise floor block MAE 0.186, middle 0.866): `s = 0.50 m` (`k = 0.43`) is the knee where block MAE drops from 0.765 to 0.489.
- Orbit at 2.07 m (`results/spacing-orbit-1.5.log`, noise floor block MAE 0.224, middle 0.771): over-space ratio stays inside 0.997 to 1.069 for `s >= 0.27 m`.
- Exit at 0.31 m (`results/spacing-exit-0.log`, noise floor block MAE 0.116, middle 0.805) and 0.22 m (`results/spacing-exit-0.4.log`, noise floor 0.107, middle 0.303): `s = 0.27 m` (`12 × 3`) puts block MAE at 0.223 and 0.195 and mean ratio at 1.089 and 1.003.

`ForwardLattice` uses `Spacing(d) = 0.45 * max(d, 0.1)` with a proportional surface probe budget of 36 (`EffectiveSpacing = max(Spacing(d), sqrt(4 * wideA * wideB / 36))`), quantized to levels `1, 2, 3, 4, 6, 8, 12` with hysteresis margin 0.8. Only thin surfaces (`thinnest <= 0.1 * middle`) seen from outside their box (`eyeDistance > 0`) take a 2D lattice. Thick volumes (such as the station's hollow hub and ring glass meshes) and boxes holding the eye keep one middle probe.

## Mesh boxes

The shuttle's glazing meshes bake their slant into their vertex positions and draw with an identity instance rotation. An axis-aligned mesh box inflated the exit window's box by 25 times in volume and hid its thin normal axis. `MeshBox.Of` fits an oriented box from the unique triangle corners' principal axes and keeps it when its volume is at least 1% smaller than the mesh's axis-aligned box.

## In-engine reflection tables

Each table compares the engine's reflection over the pane against two references on the same frame: the path-traced mirror reflection (`pt` in `ray` mode, `F * L`) and the engine's mirror camera (`F * M`, `scripts/table.py`). The ±20% band on the mean is the gate.

| Scene, region | Tree | Lattice | Mean / `pt` ref | rel-MAE vs `pt` | Mean / mirror cam | rel-MAE vs mirror |
|---|---|---|---:|---:|---:|---:|
| Orbit pane, whole | main (`21891928a`) | 1 × 1 | 2.619 | 1.861 | 2.547 | 1.664 |
| Orbit pane, whole | branch | 8 × 6 | 1.007 | 0.532 | 0.981 | 0.369 |
| Orbit pane, over space | main (`21891928a`) | 1 × 1 | 2.947 | 2.120 | 2.932 | 2.020 |
| Orbit pane, over space | branch | 8 × 6 | 1.124 | 0.521 | 1.120 | 0.418 |
| Orbit pane, other | main (`21891928a`) | 1 × 1 | 2.173 | 1.506 | 2.050 | 1.204 |
| Orbit pane, other | branch | 8 × 6 | 0.847 | 0.547 | 0.802 | 0.307 |
| Exit window, whole | main (`21891928a`) | 1 × 1 | 0.333 | 0.700 | 0.237 | 0.768 |
| Exit window, whole | branch | 12 × 3 | 0.839 | 0.354 | 0.597 | 0.412 |

In the orbit cabin, the engine's mirror camera matches the path tracer within 2% (`mirror / pt = 1.020` whole, `0.992` over space, `1.058` other), and `branch` sits inside ±20% of both. At the exit window, `branch` reaches `0.839` of the path-traced reference (`0.0168` against `0.0200`, inside ±20%) and cuts per-pixel error in half (`0.700` to `0.354`). Its ratio against the engine's mirror camera is `0.597`. The mirror camera's screen probes light the sunlit cabin sill 41% brighter than the path tracer (`0.0282` against `0.0200`, `mirror / pt = 1.407`, 99.8% indirect light). `forward_light.comp` reads the hash-grid cache instead.

## Scatter preservation

Each object's middle probe still traces the full sphere and stores all nine spherical-harmonic coefficients (bands 0 to 2). Lattice probes serve specular reflections only and skip harmonic work. Diffuse light and Earth's blue scatter through translucent panes stay intact (`pictures/still-orbit-main-vs-branch.png`).

Over the orbit pane (frame 90 of `seed-0`, display sRGB 0 to 255):

- `main`: mean RGB `[40.26, 71.36, 136.81]`, blue share `B / (R + G + B) = 0.551`.
- `branch`: mean RGB `[41.49, 66.02, 122.47]`, blue share `B / (R + G + B) = 0.533`.

## Walk stability

Plain side-by-side 60 fps videos (`main` left, `branch` right, game speed) test lattice transitions during motion:

- `videos/walk-orbit-main-left-branch-right.mp4`: 300 frames (`scripts/walk-orbit.json`). The eye stands near the orbit pane, walks back to 3.41 m, pauses, and walks back to 0.57 m.
- `videos/walk-exit-main-left-branch-right.mp4`: 150 frames (`scripts/walk-exit.json`). The camera leaves the shuttle past the exit window.

In the orbit walk (`WarmUpFrames = 32`, so 0-based video frame equals renderer frame minus 32), `pane-starboard-7` (`Entity(24v1)/0`) changes lattice 16 times across the 300 frames, one axis at a time, with hysteresis between outward and return distances:

| Video frame | Transition | Eye distance | Main frame diff | Branch frame diff |
|---:|---|---:|---:|---:|
| 37 | 1×6×8 to 1×4×8 | 0.860 m | 10.608 | 8.816 |
| 39 | 1×4×8 to 1×4×6 | 0.960 m | 7.798 | 8.177 |
| 43 | 1×4×6 to 1×3×6 | 1.160 m | 5.842 | 5.988 |
| 48 | 1×3×6 to 1×3×4 | 1.410 m | 4.300 | 4.580 |
| 54 | 1×3×4 to 1×2×4 | 1.710 m | 2.846 | 3.014 |
| 58 | 1×2×4 to 1×2×3 | 1.910 m | 2.483 | 2.571 |
| 76 | 1×2×3 to 1×2×2 | 2.810 m | 1.622 | 1.604 |
| 88 | 1×2×2 to 1×1×2 | 3.410 m | 1.356 | 1.367 |
| 218 | 1×1×2 to 1×2×2 | 2.710 m | 2.097 | 2.102 |
| 228 | 1×2×2 to 1×2×3 | 2.210 m | 3.108 | 3.171 |
| 243 | 1×2×3 to 1×2×4 | 1.460 m | 6.418 | 6.438 |
| 246 | 1×2×4 to 1×3×4 | 1.310 m | 8.318 | 8.273 |
| 250 | 1×3×4 to 1×3×6 | 1.110 m | 8.287 | 8.511 |
| 255 | 1×3×6 to 1×4×6 | 0.860 m | 11.668 | 11.218 |
| 258 | 1×4×6 to 1×4×8 | 0.710 m | 12.400 | 13.483 |
| 259 | 1×4×8 to 1×6×8 | 0.660 m | 12.725 | 12.359 |

In the exit walk (`LeaveShip`, 150 frames), the camera turns aft from the cockpit and walks down the cabin centerline. No visible window pane crosses a lattice threshold during those 150 frames (0 transitions), and mean frame-to-frame difference matches `main` (`6.909` against `6.913` gray levels).

## Boil heatmaps

We rendered 180 still frames after 120 warm-up ticks at five noise seed offsets (`0, 37, 101, 211, 503`) for both `main` (`21891928a`) and `branch`. Each tree ran at its own settled auto exposure. `scripts/boil_heatmap.py` then computed each pixel's RMS deviation from its centered 61-frame running mean across frames 30 to 149.

- `pictures/boil-orbit-heatmap.png`: `main` full-frame RMS 2.026 (p99 5.19, pane RMS 2.171) against `branch` full-frame RMS 1.193 (p99 3.69, pane RMS 1.272). The lattice cuts orbit-pane boil by 41% because the single noisy player-box hit no longer washes across the entire glass.
- `pictures/boil-exit-heatmap.png`: `main` full-frame RMS 1.800 (p99 6.52, pane RMS 0.842) against `branch` full-frame RMS 1.809 (p99 6.55, pane RMS 0.846). Both maps match visually with no added boil on the exit window.

## Cost

Matched interleaved A/B runs on aleph (AMD Radeon RX 9060 XT, RADV) at 1920 × 1080 on cooked content (`tools/ab-timing`, 5 runs per tree, GPU lock alone) against `main` (`21891928a`):

| Scene | Main frame | Branch frame | Delta | Forward light | Transparent |
|---|---:|---:|---:|---:|---:|
| Deck (`scripts/temporal-upscale-timing.json`, 5 of 5 runs under load bar) | 8.778 ms | 8.771 ms | -0.007 ms (-0.1%, within noise) | 0.152 → 0.152 ms (+0.000 ms) | 0.091 → 0.094 ms (+0.003 ms) |
| Orbit pane (`scripts/orbit-pane-timing.json`, 5 of 5 runs under load bar) | 6.351 ms | 6.482 ms | +0.131 ms (+2.1%) | 0.035 → 0.058 ms (+0.023 ms) | 0.211 → 0.323 ms (+0.112 ms) |
