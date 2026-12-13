# #290 and #323: one model for the reflection box, tested on the doorway walk

Every number here is from main c62b19407 or from a research tree on c62b19407, on aleph (RX 9060 XT, RADV). Nothing here is for production.

Result: the model fails. A box that reads the stratified estimate's real spread (V1) brings the grain back at roughness 0.2 (fringe mottle 0.129 against the bound 0.0742, dark shards 32 against 16). It does not reach #290's walk bar at any roughness, and it does not move #323's 0.1 side edge. The two issues need different mechanisms. Section 5 gives the reasons.

## 1. Pictures

Roughness 0.10, both lamps, frame 79 of the doorway walk, phase 0, 4x nearest, exposure +4 stops over the re-measure's frozen exposure. In each lamp: main, V1, path trace. Top row: walk. Bottom row: 256 still frames later.

![0.10 crops](media/crop-r26-main-v1-pt-plus4stops.png)

Roughness 0.25, same layout, at the frozen exposure (x0.5328):

![0.25 crops](media/crop-r64-main-v1-pt.png)

At 0.10, V1 and main are the same picture. Both draw a round glow above the lamp in the walk, where the path trace draws a dim streak below it. At 0.25, V1's streak is longer and brighter than main's, but it is blotchy in the walk and in the still. That blotch is the grain that the gate measures below.

## 2. The model

### 2.1 The quantity the box should read

The resolve (`screen_trace_resolve.comp`) writes one estimate per pixel per frame:

```
m = Σ ω ℓ / Σ ω
```

where

- `ω` = each ray's weight in the resolve (luminance of the GGX lobe weight).
- `ℓ` = each ray's light.
- `m` = the frame's estimate of the reflected light in the pixel.

The box should be as wide as the standard deviation of `m` over the frame's random draws, σ(m). It should not be as wide as the spread of the single rays' light. Today the resolve writes

```
s = √(Σ ω² (ℓ − m)²) / Σ ω
```

This is σ(m) only when every ray is an independent draw. The rays are not independent. Each frame draws three strata:

1. the pixel's own ray (one draw);
2. the four nearest blocks' rays (one draw each);
3. the footprint: up to 32 block rays whose angles come from one blue-noise mask (#281's b3), so together they cover the lobe evenly.

Within the footprint, the error of the group's mean is much smaller than the spread of its rays, because the mask places one ray in each part of the lobe. The footprint's error comes from how many of its rays land in a small bright target, such as the lamp's mirror image, and that count varies far less than independent draws would.

### 2.2 The candidate: spread between the strata's sub-means (V1)

V1 treats the own ray and each nearest-block ray as a stratum of one ray, and the whole footprint as one stratum:

```
s_V1 = √( Σ_{own, nearest} ω² (ℓ − m)²  +  W_f² (ℓ̄_f − m)² ) / Σ ω
```

where

- `W_f` = Σ ω over the footprint's rays.
- `ℓ̄_f` = Σ ω ℓ / Σ ω over the footprint's rays, the footprint's sub-mean.
- the first sum is today's term, over the rays that are independent draws.

The second term is the footprint's sub-mean's deviation from `m`, weighted by the footprint's share of the weight. It bounds the error of `m` and not the rays' spread. When all strata agree on the mean, `s_V1` is small even when single rays in the footprint differ a lot. This is the case of an even draw over a lobe with a bright spot, which the footprint covers in the same way every frame. The patch is [scripts/v1-stratified-spread.patch](scripts/v1-stratified-spread.patch).

### 2.3 What the model predicts

Let `p` be the share of the lobe's weight inside the lamp's mirror image, and `n` the number of footprint rays. Then `np` is the expected number of footprint rays per frame that hit the lamp. From the path trace's core (7.2° half vectors), `np` is about 0.05 at roughness 0.10, 0.74 at 0.20 and 0.85 at 0.25.

For a stratified draw with `np` below 1, the hit count is 0 or 1. Its variance is `np(1 − np)`. For independent draws it is `np(1 − p)`. The ratio of the standard deviations is

```
σ_stratified / σ_independent ≈ √(1 − np) / √(1 − p)  ≈  0.97 / 0.51 / 0.39   at 0.10 / 0.20 / 0.25
```

Predictions:

1. **#323, the 0.1 side edge.** At 0.10 the ratio is 0.97. The lamp is a rare event, about one hit in 20 frames, and stratification cannot make a rare event less rare. V1's box at 0.10 is within 3% of main's, so the 0.10 side edge does not move.
2. **#290, the lag at 0.10.** One frame's σ(m) is about √((1 − np)/np) ≈ 4.4 times the mean. A frame with a hit is about 1/np ≈ 20 times the mean. A one-frame box must pass those hit frames, or the still loses the streak. A box that passes them is also wider than any lag. No correct one-frame σ can remove the 0.10 lag. The box's centre must have a lower variance (for example a short temporal mean of the sample, as the narrow box's fast histories are), or the history must be reprojected so that it has no lag.
3. **#290 at 0.20 and 0.25.** The ratio is 0.51 and 0.39, so V1 halves the box. The model predicts more of the streak's peak and less lag glow, unless another term sets the box's width in the walk.

## 3. The still's gap to the ray mean

Item 2 of the brief: on main the still keeps 0.42 / 0.81 / 0.52 of the path trace, against 0.68 / 1.04 / 0.73 for the resolve's ray mean. I split the loss into stages at the path trace's peak column in the band (rows 186 to 199). Each stage is a mean over still frames 64 to 255. Results: [results/stages3.txt](results/stages3.txt), [results/stages2.txt](results/stages2.txt).

| Stage | 0.10 | 0.20 | 0.25 |
|---|---|---|---|
| Resolve's ray mean / L(core) | 0.465 | 1.153 | 0.805 |
| History (slow mean) / ray mean, main | 0.706 | 0.685 | 0.680 |
| same, spread box at 1000σ (clamp open) | 0.655 | 0.676 | 0.651 |
| same, no box and no clamp | 1.152 | 0.717 | 0.736 |
| same, narrow box (spreadSigmas 0) | 0.479 | 0.962 | 0.936 |
| same, V1 | 0.709 | 1.097 | 0.936 |
| same, X3 (noise history falls as slowly as it rises) | 0.654 | 0.685 | 0.680 |
| Image / slow mean, main | 1.10 | 0.96 | 0.89 |

where

- L(core) = the path trace's light through the 7.2° core alone (`pt` with `CORE=7.2`, [scripts/ptedit.py](scripts/ptedit.py)).
- ray mean = the time-mean of the resolve's `m`.
- slow mean = the time-mean of the reflection history.
- image = the final composite.

What causes the gap:

- **At 0.20 and 0.25, the spread-box path loses about a third, and its clamp is not the cause.** With the clamp opened to 1000σ, or with no box and no clamp at all, the loss stays (0.68 to 0.74). It shrinks when the claimed spread shrinks: V1 gives 1.10 and 0.94. X3 widens only the noise history and changes nothing at 0.20 and 0.25. So the loss comes from the spread box path's 3×3 edge-stopped filtered sample, whose edge stops scale with the claimed spread (`EdgeStopSpreads` 4). A wide claimed spread lets the filter average the streak's peak with its darker neighbours.
- **At 0.10, the resolve loses about half before any history** (ray mean 0.465 of L(core)). This pass did not split that half between the ratio estimate's bias (its comment says about a quarter of a small lamp's light) and the ray set. The history then loses another 30%, and that part is the clamp: with no box and no clamp the history keeps 1.15 of the ray mean.
- **The composite is not the cause.** The image is 0.89 to 1.10 of the slow mean.

## 4. The test

The doorway walk, worst of phases 0 to 4, main c62b19407 against V1 on c62b19407. #290's bar measures come from [scripts/bar290.py](scripts/bar290.py) at frame 79 ([results/bar290-main-v1-x3.txt](results/bar290-main-v1-x3.txt)). The gate measures come from the glossy floor tests' own reports ([scripts/se.sh](scripts/se.sh), [results/gate-main-v1.txt](results/gate-main-v1.txt)).

| Measure | Bound | main | V1 | X3 |
|---|---|---|---|---|
| Walk streak peak / PT, 0.10 | ≥ 0.68 | 0.04 | 0.04 | 0.04 |
| Walk streak peak / PT, 0.20 | ≥ 1.0 | 0.32 | 0.78 | 0.32 |
| Walk streak peak / PT, 0.25 | ≥ 0.73 | 0.27 | 0.41 | 0.28 |
| Walk streak w × h at 0.10 (PT 10.0 × 14.5) | within 2 px | 3.0–6.0 × 3.5–9.5 | 3.0–6.5 × 3.5–9.0 | 3.0–6.0 × 3.5–9.5 |
| Lag glow above the lamps / PT, 0.10 / 0.20 / 0.25 | none | 80 / 11 / 4.6 | 80 / 10 / 4.4 | 238 / 34 / 14 |
| Walk side edge at 0.10 (test, px) | toward 4.71 | 4.97 | 4.97 | not run |
| Still side edge at 0.10 (test, px) | toward 4.71 | 4.94 | 4.95 | not run |
| Fringe mottle at 0.20 | ≤ 0.0742 | 0.0701 | **0.1287** | not run |
| Walk dark shard pixels, worst roughness | ≤ 16 | 15 | **32** | not run |
| Smallest walk / still side edge at 0.20 (px, PT 11.6) | — | 10.56 / 11.11 | 10.89 / 10.71 | not run |
| Cost on the deck | ≤ +0.01 ms | — | not measured | not run |

V1 fails three gates: #290's bar, the 0.2 fringe mottle and the dark shards. Its 0.10 side edges are the same as main's to 0.01 px in every phase. Because the model failed, I did not run the cost A/B or the rest of #281's bounds.

X3 tests whether the noise history sets the box's width in the walk. Its noise history falls as slowly as it rises ([scripts/x3-slow-noise-fall.patch](scripts/x3-slow-noise-fall.patch)). The lag glow triples at every roughness, so the noise history is what lets the lag through.

## 5. One mechanism or two

The measures check the predictions as follows:

1. **0.10 side edge (#323): confirmed, and it rules out #323's premise at 0.10.** V1's edge equals main's, as predicted from the 0.97 ratio. A stratified spread cannot win back the 0.10 edge, because at 0.10 a stratified draw of a rare target varies as much as an independent one. #323's first criterion (0.10 walk edge at or below 4.71 px) needs another mechanism, if it needs one at all.
2. **0.10 lag (#290): confirmed.** V1's lag glow is unchanged (80 against 80). No one-frame box closes it.
3. **0.20 and 0.25 (#290): partly wrong.** The peaks rose (0.32 to 0.78 and 0.27 to 0.41), but the lag glow barely moved (11 to 10, 4.6 to 4.4). In the walk the box's half width is spreadSigmas × max(spread, noise history), and the noise history is the larger term, as X3 shows. A smaller spread therefore does not narrow the box in the walk. The peaks rose for another reason: the claimed spread is also the scale of the filtered sample's edge stops. A smaller spread stops the filter from averaging the peak away, and the same change lets single bright and dark rays through to the history. That is the grain that comes back: mottle 0.129, shards 32.

The claimed spread drives two things: the box's width and the filtered sample's edge stops. V1 changes both. The grain gate allows no change to the edge stops, and in the walk the box's width does not follow the spread. So no σ alone can close #290 at 0.20 and 0.25.

The two issues need different mechanisms:

- **#290 at 0.10** needs a box centre with less variance than one frame (a temporal mean of the sample), or a reprojection that leaves no lag. The resolve's half loss at 0.10 must also be split between the ratio estimate and the ray set.
- **#290 at 0.20 and 0.25** needs the filtered sample's edge-stop scale separated from the box's spread. The narrow box path keeps 0.96 and 0.94 of the ray mean. This pass did not find out why, and it did not measure that path's grain.
- **#323** has no stratification gain to take at 0.10. At 0.20 and 0.25 a stratified spread is real (0.51 and 0.39 of the independent one), but it is useful there only if the edge stops do not read it.

## 6. How to reproduce

- Research trees on c62b19407, hooks off, nothing committed: `r290-new` (the research dump from `docs/research/issue-268-path-trace/research-dump.patch`, the pre-roll loop for the phase, and [scripts/sigma-env-overrides.patch](scripts/sigma-env-overrides.patch)); `r290-v1` (plus V1); `r290-x` (plus X3).
- Dumps: `docs/research/issue-268-path-trace/scripts/dump.sh <tree> <out> 26,51,64 79 256` with `P268_PREROLL=<phase>`, through `tools/gpu-lock.sh`.
- Path trace: `pt` from `docs/research/issue-268-path-trace/scripts`, edited by [scripts/ptedit.py](scripts/ptedit.py) for the core-only light.
- Measures: [scripts/bar290.py](scripts/bar290.py) (with [scripts/meas.py](scripts/meas.py)), [scripts/stages3.py](scripts/stages3.py), [scripts/crops290.py](scripts/crops290.py). The scripts read `$S`, the scratch folder that holds `d/` (dumps) and `pt/`.
