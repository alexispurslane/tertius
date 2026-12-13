# #290 and #323: one model for the reflection box, tested on the doorway walk

Every number here is from main c62b19407 or from a research tree on c62b19407, on aleph (RX 9060 XT, RADV). Nothing here is for production.

Result: the model fails. A box that reads the stratified estimate's real spread (V1) brings the grain back at roughness 0.2 (fringe mottle 0.129 against the bound 0.0742, dark shards 32 against 16). It does not reach #290's walk bar at any roughness, and it does not move #323's 0.1 side edge. The two issues need different mechanisms. Section 5 gives the reasons.

Correction (second pass, section 7): the still's gap at 0.20 and 0.25 is not the 3×3 filter. The slow history keeps the walk's frames from before the streak arrived, because the spread box never cuts its length there. Sections 3 and 5 are corrected where they said otherwise.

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

- **Corrected in section 7: this bullet is wrong.** The "no box and no clamp" run sets spreadSigmas to 0, so the 3×3 filter does not run in it either, and it loses as much. The cause is the slow history's memory of the walk (section 7). The original text follows. **At 0.20 and 0.25, the spread-box path loses about a third, and its clamp is not the cause.** With the clamp opened to 1000σ, or with no box and no clamp at all, the loss stays (0.68 to 0.74). It shrinks when the claimed spread shrinks: V1 gives 1.10 and 0.94. X3 widens only the noise history and changes nothing at 0.20 and 0.25. So the loss comes from the spread box path's 3×3 edge-stopped filtered sample, whose edge stops scale with the claimed spread (`EdgeStopSpreads` 4). A wide claimed spread lets the filter average the streak's peak with its darker neighbours.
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

(Corrected in section 7: the filter is not the cause of the loss. V1's smaller spread narrowed the box and cut the walk's memory, which raised the peaks.) The claimed spread drives two things: the box's width and the filtered sample's edge stops. V1 changes both. The grain gate allows no change to the edge stops, and in the walk the box's width does not follow the spread. So no σ alone can close #290 at 0.20 and 0.25.

The two issues need different mechanisms:

- **#290 at 0.10** needs a box centre with less variance than one frame (a temporal mean of the sample), or a reprojection that leaves no lag. The resolve's half loss at 0.10 must also be split between the ratio estimate and the ray set.
- **#290 at 0.20 and 0.25** (superseded by section 7) needs the filtered sample's edge-stop scale separated from the box's spread. The narrow box path keeps 0.96 and 0.94 of the ray mean. This pass did not find out why, and it did not measure that path's grain.
- **#323** has no stratification gain to take at 0.10. At 0.20 and 0.25 a stratified spread is real (0.51 and 0.39 of the independent one), but it is useful there only if the edge stops do not read it.

## 6. How to reproduce

- Research trees on c62b19407, hooks off, nothing committed: `r290-new` (the research dump from `docs/research/issue-268-path-trace/research-dump.patch`, the pre-roll loop for the phase, and [scripts/sigma-env-overrides.patch](scripts/sigma-env-overrides.patch)); `r290-v1` (plus V1); `r290-x` (plus X3).
- Dumps: `docs/research/issue-268-path-trace/scripts/dump.sh <tree> <out> 26,51,64 79 256` with `P268_PREROLL=<phase>`, through `tools/gpu-lock.sh`.
- Path trace: `pt` from `docs/research/issue-268-path-trace/scripts`, edited by [scripts/ptedit.py](scripts/ptedit.py) for the core-only light.
- Measures: [scripts/bar290.py](scripts/bar290.py) (with [scripts/meas.py](scripts/meas.py)), [scripts/stages3.py](scripts/stages3.py), [scripts/crops290.py](scripts/crops290.py). The scripts read `$S`, the scratch folder that holds `d/` (dumps) and `pt/`.

## 7. Second pass: guides for the filter's edge stop, and the real cause

Brief: give the 3×3 filter's edge stop a guide that tells a lasting feature from one frame's noise, test the lag risk first, and stop if no guide clears #290's bar. All numbers are on main c62b19407 or research trees on it, doorway walk, worst of phases 0 to 4.

### 7.1 Variants

The patch for all three is [scripts/gedit.py](scripts/gedit.py) (mode 1, 2 or 3). G1's diff is [scripts/g1-history-guide.patch](scripts/g1-history-guide.patch).

- **G1, history guide.** Each tap's edge stop compares the last frame's fast history at the pixel's history place plus the tap's offset with the pixel's own. The scale is half of today's (the fast history's noise against one sample's).
- **G3, hit-distance guide (this frame alone).** Each tap's edge stop compares its ray's hit distance with the pixel's own, at 0.1 of the farther distance.
- **F0, no edge stop.** The Gaussian footprint alone. This is a calibration, not a candidate.

### 7.2 Results

| Measure | Bound | main | G1 | G3 | F0 |
|---|---|---|---|---|---|
| Walk streak peak / PT, 0.20 | ≥ 1.0 | 0.32 | 0.34 | 0.69 | 0.33 |
| Walk streak peak / PT, 0.25 | ≥ 0.73 | 0.27 | 0.29 | 0.30 | 0.29 |
| Lag glow / PT, 0.20 / 0.25 (max over phases) | ≤ main | 10.7 / 4.6 | 10.6 / 4.6 | 10.7 / 4.6 | 10.7 / 4.6 |
| Walk peak / PT, 0.10 | — | 0.04 | 0.06 | 0.10 (0.10 to 2.40 by phase) | 0.06 |
| Fringe mottle at 0.20 | ≤ 0.0742 | 0.0701 | 0.0720 | **0.0762** | 0.0712 |
| Walk dark shard pixels | ≤ 16 | 15 | **22** | **74** | **17** |
| Side edge at 0.10, walk / still (test, px) | — | 4.97 / 4.94 | 4.95 / 4.98 | 5.25 / 5.15 | 4.99 / 5.02 |
| Slow history / ray mean, still, 0.20 / 0.25 | — | 0.685 / 0.680 | 0.723 / 0.743 | 1.159 / 0.805 | 0.724 / 0.740 |

![0.20 crops: main, G1, G3, path trace](media/crop-r51-main-g1-g3-pt.png)

![0.25 crops: main, G1, G3, path trace](media/crop-r64-main-g1-g3-pt.png)

No guide clears the bar. G1 does not lag more than main, but it moves the peak by only 0.02 and adds 7 dark shards. G3's edge stop selects taps whose hit matches the pixel's own: when the own ray hits the lamp, it keeps the taps that also hit it. That selection follows the sample's value, so G3 is biased high (1.16 of the ray mean at 0.20, 2.40 of the path trace in one 0.10 phase) and grainy (74 shards). The crops show G3's speckle.

### 7.3 The real cause: the slow history remembers the walk

F0 removes the edge stop and still keeps only 0.71 and 0.67 of the ray mean in the band (with the box opened, `R290_SIGMAS=1000`). A linear 3×3 Gaussian of the ray mean keeps 1.02 and 0.99 there. So the filter does not cause the loss. Section 3's "no box and no clamp" run had spreadSigmas 0, which turns the filter off. It lost as much, which already showed this.

I dumped the time-mean of the fast history and the slow history's length ([scripts/dumpfast.py](scripts/dumpfast.py), [scripts/fm.py](scripts/fm.py), [results/fast-slow-length.txt](results/fast-slow-length.txt)):

| Roughness | Fast history / ray mean | Slow history / ray mean | Slow length in the band (frames) | Slow / ray mean after 1024 still frames | Slow length then |
|---|---|---|---|---|---|
| 0.20 | 0.999 | 0.685 | 272 | 0.829 | 550 |
| 0.25 | 1.000 | 0.680 | 270 | 0.878 | 616 |

The fast history (about 4 frames) matches the ray mean. The slow history in the streak's band is 270 frames long after 256 still frames. So it still holds the walk's frames, when the streak was elsewhere and the band was dark, and the spread box never cut it. Floor pixels away from the lamps keep 1.00. A history that keeps 80 dark walk frames and then averages every still frame gives (t − 80) / t at still frame t. Its mean over frames 64 to 255 is about 0.64, and over frames 64 to 1023 about 0.83. The measured values are 0.69 and 0.83 at 0.20.

So #290's "still gap" and its walk loss have one cause, the lag:

- Under the walk, the streak arrives at a pixel whose slow history is long and dark. The spread box is wider than the arrival's step, so its clamp moves the history little, and the anti-lag does not cut the length. The streak reads at about a third.
- Where the streak leaves, the same long history keeps its light. That is the lag glow above the lamps.
- The box is wide because its half width is spreadSigmas × max(one frame's claimed spread, the noise history). X3 showed that the noise history sets it under the walk.

What this predicts:

- A box that detects the streak's arrival, and cuts the length, should raise the walk peak and lower the lag glow together. A guide in the filter cannot do this, because the filter changes the sample and not the history's length.
- The fast history is an unbiased, lower-variance reference here (0.999 of the ray mean). A box centred on the fast history's 3×3 neighbourhood, as the narrow box is, gives 0.96 and 0.94 in the still. That box was replaced by the spread box in #268 for its grain. So the next candidate is an anti-lag cut that compares the slow history with the fast history, keeps the spread box's clamp, and is gated by the grain bounds.
- At 0.10 the same memory adds to the rare-target loss (#329): the slow history there is also 0.71 of the ray mean at 256 frames, and 0.85 at 1024.

#290's issue text names the filter as the cause. That diagnosis comes from my first pass and is wrong. The issue should name the slow history's uncut length under the walk.

## 8. Third pass: a significance cut of the slow history against the fast history

Brief: shorten the slow history's length where it differs from the fast history by more than the fast history's error explains. Keep the spread box's clamp, and do not move the box's centre. Write the rule so that both signals could call it. All numbers are on main c62b19407 or a research tree on it, doorway walk, worst of phases 0 to 4.

### 8.1 The rule

[scripts/cutedit.py](scripts/cutedit.py) adds `significanceCut` to `accumulate.glsl`, where both signals could call it, and calls it only from the spread box's specular history in `accumulate_temporal.comp` ([scripts/cut-significance.patch](scripts/cut-significance.patch)):

```glsl
float significanceCut(float slow, float fast, float allowed, float historyLength, float floorLength)
{
    float difference = abs(slow - fast);
    if (!(difference > allowed) || historyLength <= floorLength)
        return historyLength;
    float share = allowed / difference;
    return max(floorLength, historyLength * share * share);
}
...
float fastFrames = min(historyLength + 1.0, fastCapOf(cap));
vec3 fastNext = fast + (sampled - fast) / fastFrames;
float allowed = parameters.clampSigmas * deviations / sqrt(fastFrames) + misregistration;
historyLength = significanceCut(luminance(slow.rgb), luminance(fastNext), allowed, historyLength,
    fastCapOf(cap));
```

where

- `slow` = the slow history's luminance after the spread box's clamp, before this frame's blend.
- `fastNext` = the fast history after this frame's sample, as the blend below will write it.
- `fastFrames` = the frames that `fastNext` holds, at most the fast cap (4).
- `deviations` = the spread box's one-sample deviation: the larger of the 3×3 RMS claimed spread and the noise history.
- `misregistration` = the spread box's jitter allowance.
- `parameters.clampSigmas` = K, the threshold in standard errors of the fast history. The spread box does not use this parameter, so the research tree sets it with `R290_CLAMP`.
- `historyLength` = the slow history's length in frames. The cut multiplies it by (allowed / difference)², but never below the fast cap.

#300's hold and the fit-based place share do not test significance. The hold starts from a hit on a moved surface, and the share weighs two places by their fit. So neither could be reused here. The probes' filter (`screen_probe_temporal.comp`, THE BOX of #258) already has a cut of this shape (section 8.4).

### 8.2 Results

| K | Walk peak / PT, 0.20 / 0.25 (bar 1.0 / 0.73) | Lag glow / PT, 0.20 / 0.25 (≤ main) | Still slow / ray mean, 0.20 / 0.25 | Fringe mottle 0.20 (≤ 0.0742) | Walk / still dark shards (≤ 16) | 0.10 side edge, walk / still (px) |
|---|---|---|---|---|---|---|
| main | 0.32 / 0.27 | 10.7 / 4.6 | 0.685 / 0.680 | 0.0701 | 15 / 6 | 4.97 / 4.94 |
| 3 | 0.37 / 0.27 | 10.7 / 4.6 | 0.790 / 0.735 | 0.0704 | **22** / 6 | 4.98 / 4.94 |
| 2 | 0.48 / 0.30 | 9.1 / 3.9 | 0.909 / 0.859 | 0.0717 | **27** / 12 | 4.99 / 4.84 |
| 1.5 | 0.57 / 0.34 | 7.5 / 3.4 | 0.938 / 0.912 | **0.0754** | **35** / **26** | 5.01 / 4.72 |
| 1 | 0.65 / 0.39 | 5.7 / 2.8 | 0.929 / 0.943 | **0.0909** | **52** / **72** | 5.07 / 4.63 |
| 0 (always cut to the fast cap) | 0.77 / 0.42 | 4.4 / 2.3 | 0.971 / 0.957 | **0.1329** | **98** / **162** | 5.20 / 4.71 |

At K = 2, phase 0 of the whole GlossyFloorRenderTests and RoughReflectionEdgeTests classes passes (43 of 43). The held lags fall from 0.61 / 0.62 / 0.64 to 0.56 / 0.59 / 0.60 frames, the door lag from 0.342 to 0.338, the 0.1 trail from 0.0013 to 0.0011, and the foot grain stays the same or falls ([results/gate-cut-full-p0.txt](results/gate-cut-full-p0.txt)). I did not find the doorway dimming settle test (4 / 7 / 16 and 11 / 15 / 30 frames) in these classes, so I did not run it. The foot speck test is in GlossyFloorRenderTests and passed.

![0.20 crops: main, cut K=2, cut K=0, path trace](media/crop-r51-main-c2-c0-pt.png)

![0.25 crops: main, cut K=2, cut K=0, path trace](media/crop-r64-main-c2-c0-pt.png)

The cut works in the direction the model predicts: one threshold lifts the walk peak, lowers the lag glow and lets the still converge. But it fires on noise. Every K that moves the peak much breaks the dark shard bound first, then the mottle. The shards come from sparse sparkle pixels. There the deviation is the claimed spread of this frame's rays, and the noise history falls within a few frames. So the fast history's error is underestimated in frames without the sparkle, and the cut empties the slow history to a dark fast history.

### 8.3 Why no cut clears the bar

**Corrected in section 9:** the walk's rays do not bring less light. The low walk sample below comes from one window of neighbouring draws, because noise phases 0 to 4 shift the draw index by only 0 to 4 frames. Over far-apart phases the K = 0 walk peak at 0.20 averages the still ray mean. The original text follows.

K = 0 is the ceiling of any cut: every slow history is about 5 frames long. Even then the walk peak is 0.77 / 0.42, against the bar's 1.0 / 0.73. The ray sample at walk frame 79, averaged over phases 0 to 4 ([scripts/walksample.py](scripts/walksample.py), [results/walk-sample-c0.txt](results/walk-sample-c0.txt)), is:

| Roughness | Walk ray sample / PT | Walk slow history / PT (K = 0) | Walk image / PT (K = 0) | Still ray mean / PT |
|---|---|---|---|---|
| 0.20 | 0.47 | 0.77 | 0.72 | 0.93 |
| 0.25 | 0.38 | 0.47 | 0.40 | 0.71 |

Under the walk, the rays themselves deliver about half of what they deliver in the still. The history cannot add light that the rays do not bring. So #290's walk bar needs the resolve's estimate under motion to reach the still's first. A cut can then remove the slow history's memory. Both are needed. This pass did not look into why the walk's rays fall short. Candidates are the block rays that a pixel reuses from earlier frames, and the lobe weights of rays traced from another pose.

For #329 (the 0.1 lamp, for information): at 256 still frames, the slow history over the ray mean is 0.67 to 0.86 for K = 1 to 3, against main's 0.71. The walk peak at 0.1 stays at 0.05, because the rays rarely hit the lamp. The cut does not help #329.

### 8.4 Does the diffuse history have the pair that the rule needs?

Yes, in two places.

- **The probes' pixel history (#327's history), `screen_probe_temporal.comp`.** Each pixel keeps a long history (`Light.long_`: the record's rgb in full floats for the diffuse light), a short history of at most `ShortCap` 4 frames (`Light.short_`: counts words 2 and 3, shared exponents), the short history's noise (`Light.noise`: counts word 1, two halves) and the long history's frames (counts word 0, 10 bits per light). Its rule `blended` (THE BOX, #258) is already a cut of this shape. Where the long history's level leaves the short history's level ± `BoxWidth` (4) × the short history's own noise, the long history's frames fall by the share half width / distance, to `ShortCap` at least. It differs from `significanceCut` in three ways. Its noise is the running mean of the fresh light's own squared steps, not a claimed spread. It limits a sample's rise (`RiseShare` 2), so a sparkle does not enter the short history. It cuts by the share, not by the share squared. #327's lag comes from that box being wide where the probes' light is noisy, so a slow drift never leaves it.
- **The accumulator's diffuse signal, `accumulate_temporal.comp` with `DiffuseLight`.** The fast history keeps the light in rgb and the retained deviation of the samples in alpha (Finch 2009). The slow history keeps the light and the length. So the pair and the fast history's error are both there, and the error is measured from the samples, not claimed.

So one rule could serve both. The probes' `blended` is the more complete version of it: it measures its own noise and limits rises. For #290, a next candidate would port those two parts to the specular cut. A measured noise for the specular fast history needs a channel, because the specular fast history's alpha holds the hit distance. Even so, the cut cannot clear #290's bar until the walk's rays bring the light (section 8.3).

## 9. Fourth pass: do the walk's rays bring less light?

Brief: split the walk's ray deficit (0.47 / 0.38 of the path trace at walk frame 79, against 0.93 / 0.71 for the still ray mean) by ray source, check the weights and the hit's shading under motion, and separate the motion from the phase. Diagnosis only. All numbers are on main c62b19407's shaders, with diagnostic outputs added in research trees.

### 9.1 Tools

- [scripts/diagedit.py](scripts/diagedit.py), mode 0 to 3: the resolve writes, in place of its sample, each source's Σ ω ℓ / Σ ω (mode 1: the pixel's own ray, the four nearest blocks, the footprint, summing to the sample), each source's share of Σ ω (mode 2), or whether the core's set was used and its ray counts (mode 3). Mode 0 is main. The dump also writes the sample of still frames 0 to 7.
- [scripts/bandedit.py](scripts/bandedit.py): the sample's mean over the band (rows 186 to 199, the path trace's peak columns ± 3 at both lamps) for every frame of a 1024-frame still ([results/band](results/band)).
- Far-apart phases: prerolls of 0, 37, 101, 211 and 503 frames ([scripts/wide.sh](scripts/wide.sh), [scripts/widec.sh](scripts/widec.sh)).

### 9.2 The split by source (phases 0 to 4)

[results/split-by-source.txt](results/split-by-source.txt):

| Roughness | | Own ray light / PT | Four nearest blocks | Footprint | Sum | Share of Σ ω, own / near / footprint |
|---|---|---|---|---|---|---|
| 0.20 | walk frame 79 | 0.219 | 0.011 | 0.242 | 0.472 | 0.03 / 0.19 / 0.78 |
| 0.20 | still mean | 0.093 | 0.354 | 0.484 | 0.931 | 0.04 / 0.19 / 0.78 |
| 0.25 | walk frame 79 | 0.000 | 0.140 | 0.218 | 0.358 | 0.00 / 0.18 / 0.82 |
| 0.25 | still mean | 0.000 | 0.329 | 0.386 | 0.715 | 0.00 / 0.19 / 0.81 |

The shares of Σ ω are the same under the walk and in the still, and the core's set is used everywhere (1.00), with the same ray counts (26 to 27). Only the light of the block rays differs. This table alone pointed at the block rays. The next two results show that it is noise.

### 9.3 Motion does not change the rays

The sample is a deterministic function of the draw index and the pose. Phase k + 1 at walk frame 79 and phase k at still frame 0 share the pose and the draw index. One frame carries the walk's motion and history, and the other carries none. Their band means are equal to all printed digits (0.2: 0.50, 0.11, 0.88, 0.70 in both series). So the rays, their weights, the core test and the hit's shading do not depend on the camera's motion or on any history at that pose:

- The weights (item 2) use this frame's chosen pixels, origins and lobes. Every block traces a new ray every frame (`screen_trace_block_rays.glsl`), so no ray is reused from an earlier frame.
- The hit's light (item 3) comes from `hitLight`, which the leaving light pass writes in the same frame from this frame's G-buffer. A lamp hit reads its glow from this frame.
- The speed test (item 4) is therefore moot: the deficit does not scale with speed, because the sample does not depend on motion at all.

### 9.4 The deficit is one window of draws

At 0.20, the band's per-frame mean has a standard deviation of 0.56 of its mean over 1024 still frames, and no autocorrelation (lags 1 to 8: −0.05 to +0.04, [results/band-series-stats.txt](results/band-series-stats.txt)). Its 8-frame window means range from 0.43 to 1.60 of the long mean (10th to 90th percentile 0.76 to 1.27). The band shares a few block rays across its pixels, so its mean averages few independent draws.

Noise phases 0 to 4 shift the draw index by 0 to 4 frames. So their walk frames 79 sit in one window of draws, frames 80 to 84. That window is low at 0.20: its samples average 0.47 of the path trace. The still's frames 0 to 6 continue the same window (0.45 to 0.61), and frame 7 jumps to 1.07.

With far-apart phases (prerolls 0, 37, 101, 211 and 503 frames):

| Roughness | Walk frame 79 sample / PT, by phase | Mean | Still ray mean / PT |
|---|---|---|---|
| 0.20 | 0.17, 0.30, 0.48, 0.35, 1.21 | 0.50 | 0.93 |
| 0.25 | 0.43, 1.99, 0.77, 0.65, 0.75 | 0.92 | 0.71 |

One frame's band value ranges from 0.11 to 1.99, so five frames do not pin its mean: the 0.20 mean is low and the 0.25 mean is high. The history averages over frames, and that shows the expectation better ([results/bar290-wide-phases.txt](results/bar290-wide-phases.txt)):

| Variant | Walk peak / PT at 0.20, by phase | Mean | Walk peak / PT at 0.25, by phase | Mean |
|---|---|---|---|---|
| main, phases 0 to 4 | 0.35, 0.35, 0.33, 0.32, 0.33 | 0.34 | 0.28, 0.28, 0.28, 0.27, 0.28 | 0.28 |
| main, far-apart phases | 0.35, 0.28, 0.24, 0.22, 0.25 | 0.27 | 0.28, 0.24, 0.22, 0.20, 0.24 | 0.24 |
| cut K = 0, phases 0 to 4 | 0.95, 0.84, 0.82, 0.84, 0.77 | 0.84 | 0.59, 0.53, 0.49, 0.51, 0.42 | 0.51 |
| cut K = 0, far-apart phases | 0.95, 0.97, 0.94, 0.77, 1.04 | 0.93 | 0.59, 0.68, 0.49, 0.58, 0.69 | 0.61 |
| cut K = 2, far-apart phases | 0.54, 0.44, 0.40, 0.37, 0.35 | 0.42 | (see the results file) | |

Over far-apart phases, the K = 0 ceiling averages 0.93 at 0.20, which equals the still ray mean. At 0.25 it averages 0.61 of the path trace, against the still ray mean's 0.71 and the still image's lower composite share there. So the walk's rays bring their full light on average, and section 8.3's claim was wrong.

### 9.5 Cause and proposal

Cause: there is no fault in the rays under motion. The walk measure reads one frame's history at a pose where the streak moves. A short history there averages a few draws of a noisy estimate, and a long one lags. Phases 0 to 4 shift the draw index by one frame each, so they sample one window of draws, not five independent ones. That window is low at 0.20.

Proposal (no build yet):

1. **Measure first.** Run the walk measures of #290 over phases whose draw offsets lie far apart, such as prerolls of 0, 37, 101, 211 and 503 frames. State the walk peak bar against the still ray mean, as a mean over the phases with an allowance for the noise of a short history. "Worst of five phases ≥ 1.0 of the path trace" cannot hold for any history short enough to follow the streak. At 0.20 one frame's band mean has a relative standard deviation of 0.56, so a 5-frame mean has about 0.25, and the worst of five such means is near 0.7 of the expectation. Predicted effect: main reads 0.27 / 0.24 mean, the K = 0 ceiling 0.93 / 0.61, and the bar becomes reachable.
2. **Then the cut.** Port the probes' `blended` rule (section 8.4). Its measured noise and rise limit should keep the shards that K = 2 broke. Predicted: a walk peak mean between K = 2's 0.42 and K = 0's 0.93 at 0.20, with the lag glow between 9.1 and 4.4.
3. **Check the other gates' phases.** The same phases 0 to 4 feed the other walk gates (mottle, shards, edges, foot grain). Those average many pixels, so they suffer less, but their "worst of five phases" is one window of draws as well.
