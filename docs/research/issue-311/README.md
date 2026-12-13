# Issue 311: the balanced blue-noise mask

Status: parked on 2026-12-13. The orchestrator keeps #281's still-shard bound at 0.2 and does not want the few-frame-mean
variant of the clamp.

The branch `research-311-balanced-mask` holds:

- the generator fix in `native/stbn.c` and its tests;
- three tests that no longer depend on one mask's numbers;
- this record.

All measurements below come from research trees on main a5278e5ef, on aleph (RX 9060 XT, RADV). The branch itself sits
on main 5948bfa00 (#313). That change touches direct shadows only, and no number here was taken on it.

## 1. The fault and the fix

The mask has two bytes per texel: the radial byte and the angle byte. The generator's pair energy (`pairEnergy`) joined
the radial bytes' plain difference, up to 255, and the angle bytes' circular difference, up to 128, without
normalizing them. So the radial distance outweighed the angle distance, and the angle byte came out close to white
noise. The fix divides each distance by its own range:

```c
valueWeight[dr][da] = llround(1048576.0 * exp(-sqrt((dr / 255.0) * (dr / 255.0) + (da / 128.0) * (da / 128.0))));
```

where

- `dr` = the radial bytes' difference, 0 to 255.
- `da` = the angle bytes' difference around the circle, 0 to 128.
- `valueWeight[dr][da]` = the value term of a pair, in fixed point with 2^20 for 1.

`BlueNoiseMaskTests` checks each byte alone. Before the fix the angle byte failed the 3 × 3 block test: it hit 3.52
quarter bins per block on average, and white noise hits 4 (1 − 0.75^9) = 3.70. After the fix all 11 tests pass. The new
mask is byte-identical to section 16's `balanced.bin` of `research-281-D2`.

## 2. Round 1: the balanced mask against #281's gate

Main a5278e5ef. Old = main's mask, new = the balanced mask, both at spreadSigmas 1.5. The phases are 0 / 1 / 2.

| Measure | Old | New |
|---|---|---|
| Trail, 0.1 | 0.0014 | 0.0016 to 0.0017 |
| Door lag, 0.2 | 0.394 to 0.397 | 0.417 to 0.422 |
| Still shards, 0.2 | 1 to 2 | 17 |
| Walked shards, 0.2 | 11 / 12 / 18 | 17 / 16 / 20 |
| 0.1 walk edge (px) | 4.46 / 4.60 / 4.56 | 4.72 / 4.57 / 4.58 |
| Fringe mottle, 0.2 | 0.0343 / 0.0379 / 0.0376 | 0.0293 / 0.0310 / 0.0310 |
| Walk edge, 0.2 (px) | 10.77 / 10.63 / 10.64 | 11.11 / 11.14 / 11.17 |

Contact occlusion's 19 tests pass, and the reference images' FLIP means move by at most 0.0003. Five bounds fail, so
round 1 stopped.

## 3. Round 2: spreadSigmas alone

Main a5278e5ef. Each number is the worst of phases 0 to 4. A bound counts as met when the candidate's worst phase is no
worse than main's worst phase. Main = main's mask at 1.5; s132 = the balanced mask at 1.32.

| Measure | Main 1.5 | Balanced 1.32 |
|---|---|---|
| Trail 0.1 (≤ 0.0015) | 0.0015 | 0.0013 |
| Door edge lag 0.2 (≤ 0.4068) | 0.3993 | 0.3849 |
| Still shards 0.1 | 4 | 4 |
| Still shards 0.2 | 2 | 15 (stop) |
| Walked shards 0.1 | 12 | 9 |
| Walked shards 0.2 | 18 | 27 |
| Walk edge 0.1 (px) | 4.71 | 4.65 |
| Still edge 0.1 (px) | 4.85 | 4.95 |
| Walk halo 0.1 | 211 | 206 |
| Still halo 0.1 | 198 | 198 |
| Walk halo 0.2 | 230 | 222 |
| Still halo 0.2 | 250 | 242 |
| Walk edge 0.2 (px) | 10.56 | 11.13 |
| Still edge 0.2 (px) | 11.87 | 11.85 |
| Fringe mottle 0.1 | 0.1533 | 0.1522 |
| Fringe mottle 0.2 | 0.0393 | 0.0336 |
| Foot grain 0.2 | 0.0220 | 0.0216 |
| Held lag 0.1 (frames) | 0.68 | 0.56 |
| Held lag 0.2 (frames) | 0.89 | 0.90 |

The still shards at 0.2 rose from main's 2 to 15, so the search stopped at 1.32.

## 4. Round 3: the clamp traced

Main a5278e5ef. The trace is `TERTIUS_ACCUMULATION_TRACE` with the research layout of layers 5 to 7 (`centred-box.patch`
holds it). "main" = main's mask at 1.5, "bal15" and "bal132" = the balanced mask at 1.5 and 1.32. The harness is
`R311Trace.cs`. It ran inside the test project of a research tree.

R = |history − centre| / E, where the centre is this frame's filtered sample. R_claim takes E = the box's own deviation,
max(claimed spread, noise history). R_meas takes E = the standard deviation of the centre measured over 64 still frames
at the same pixel.

### Still shards at 0.2

| Config | Shards | Clamp acts at shard pixel-frames | Clamp acts on the lit floor | Measured / claimed sd, shards p50 | Same, lit floor p50 |
|---|---|---|---|---|---|
| main | 1 | 0.000 | 0.090 | 1.48 (1 pixel) | 1.06 |
| bal15 | 17 | 0.132 | 0.088 | 1.54 | 1.01 |
| bal132 | 10 | 0.147 | 0.106 | 1.52 | 1.01 |

The shard pixels see sparse sparkles. In most frames their centre is 0 and the claimed spread is 0, and now and then a
sparkle frame brings a large centre. The history length there is 13 to 330 frames. The still frame is 30 to 45 % below
the mean of the next 64 frames. One act of the clamp (main, 0.1, pose 48, shard (209,178)):

| Frame | History | Centre | Half width | Spread | Length | Moved by |
|---|---|---|---|---|---|---|
| 120 | 0.0307 | 0 | 0.0285 | 0 | 30.1 | 0.0011 |
| 123 | 0.0246 | 0 | 0.0233 | 0 | 24.3 | 0.0007 |
| 124 | 0.0229 | 0.264 | 3.91 | 2.61 | 23.2 | 0 |

On a zero frame the box shrinks to ±1.5 noise around 0, so the clamp pulls the history down and the anti-lag shortens
it. On a sparkle frame the box is wide, so the clamp never pulls the history up.

**The cause.** The clamp is symmetric, but at sparse sparkle pixels the centre's frame-to-frame distribution is skewed:
its typical frame lies far below its mean. Each pull moves the history toward the typical frame, which is darker than
the mean. #312 measured 0 still shards with the clamp off. The balanced mask makes the claimed error about 1.5 times too
small at those pixels, and the clamp then acts on 13 to 15 % of their frames. Why the mask does that was not traced.

### Still side edge at 0.1, frames 192 to 255

| Config | Edge (px) | Clamp acts at offsets −1 / 0 / +1 | Length | Half width | Mean move |
|---|---|---|---|---|---|
| main | 4.82 | 0.118 / 0.118 / 0.066 | 37 / 36 / 121 | 0.77 / 0.79 / 0.69 | 0.0080 / 0.0078 / 0.0023 |
| bal15 | 4.90 | 0.110 / 0.118 / 0.060 | 44 / 56 / 143 | 0.77 / 0.79 / 0.70 | 0.0060 / 0.0075 / 0.0029 |
| bal132 | 4.95 | 0.180 / 0.172 / 0.106 | 25 / 32 / 90 | 0.68 / 0.70 / 0.61 | 0.0119 / 0.0137 / 0.0057 |

At the edge the clamp acts on noise in 11 to 18 % of frames, and each act cuts the length from 120 to 350 down to about
30. At 1.32 it acts more, the history is shorter, and the edge widens. At the edge the measured sd is 0.8 to 0.85 times
the claimed one.

### R at each place

| Place | R_claim p50 / p90 / p99 / share > 3 | R_meas p50 / p90 / p99 / share > 3 |
|---|---|---|
| Still shards 0.2 (bal15) | 0.48 / 1.59 / 1.70 / 0.1 % | 0.30 / 1.47 / 4.73 / 2.5 % |
| Lit floor 0.2, still (bal15) | 0.51 / 1.30 / 1.70 / 0.1 % | 0.37 / 1.89 / ∞ / 7.0 % |
| 0.1 still edge (main) | 0.56 / 1.12 / 1.75 / 0 | 0.47 / 1.49 / 3.87 / 2.2 % |
| 0.1 walk edge, frames 80 to 100 (main) | 0.73 / 1.63 / 2.16 / 0 | 0.48 / 1.69 / 3.86 / 2.2 % (still pose's sd) |
| Held block moving, trailing (bal15) | 3.40 / 254 / ∞ / 55 % | |
| Held block moving, leading (bal15) | 1.75 / 5.6 / 10⁴ / 26 % | |
| Held block still (bal15) | 0.59 / 1.25 / 1.88 / 0 | 0.47 / 1.55 / 4.30 / 2.6 % |

∞ marks pixels whose measured sd is 0. The three configs agree to about 0.05 in every row.

The turning-light tests (`AGlossyFloorUnderADistantLightThatTurns*`) run at roughness 0.38. There `glossyShare` is 0,
so the screen trace's history, which holds this clamp, adds nothing to their picture. In their place the doorway's glow
changed with nothing moving, after 96 still frames (main):

| Change | R_claim in the first frame, 0.1: p50 / share > 3 | 0.2: p50 / share > 3 |
|---|---|---|
| Glow × 0.8 | 11.3 / 71 % | 1.67 / 31 % |
| Glow × 0.5 | 28.9 / 85 % | 4.44 / 59 % |
| Glow off | 60.2 / 91 % | 9.24 / 71 % |

Large changes separate from still noise (still R_claim p99 1.7 to 1.9). The 0.1 walk edge does not: its per-pixel R
matches still noise, and its lag shows only as a bias of the mean (signed R averages +0.7 on the dark side and −0.4 to
−0.6 on the lit side). The clamp holds that edge today by acting at R of about 1.5 to 2: #312's clamp-off row gave
5.72 px against 4.71.

### Residuals pooled over 3 × 3

Pooled R = |the sum of (history − centre) over the 3 × 3 neighbors| / sqrt(the sum of E²), with E = max(claimed,
measured). Pooling does not separate the walk edge either, because neighbors share samples and their residuals are
correlated.

| Place | main | bal15 | bal132 |
|---|---|---|---|
| 0.1 walk edge, p50 / p90 / share > 3 | 1.13 / 2.96 / 9.6 % | 1.05 / 2.83 / 8.3 % | 1.04 / 2.72 / 7.2 % |
| 0.1 still edge | 1.08 / 2.54 / 5.4 % | 1.10 / 2.53 / 5.2 % | 1.15 / 2.54 / 5.3 % |
| Lit floor 0.2, still | 0.72 / 2.07 / 2.4 % | 0.71 / 2.02 / 2.1 % | 0.70 / 2.02 / 1.9 % |
| Shard pixels 0.2 | 1.11 / 1.48 / 1.6 % | 0.91 / 1.98 / 1.7 % | 0.73 / 1.74 / 1.3 % |

### Pixel 4111

`AReflectionRayTakesItsDirectionFromTheMaskAndNotFromPcg3d` failed at one floor pixel under the balanced mask. The mask
direction's encoded y there is 57198.4961 before rounding, one float step (1/256) below the boundary at 57198.5. The
tracer's shader and the probe's shader rounded it to codes one step apart. The probe now compares codes with one step
of tolerance.

## 5. Round 4: the box centred on the fast history

Main a5278e5ef. `centred-box.patch` adds the research switch `P311_CENTRE`:

- 0 = main's box, centred on this frame's filtered sample;
- 1 = the box centred on the fast history after this frame's sample (the value that the accumulation stores);
- 2 = 1, and the pull rises from ClampPull at R = spreadSigmas to 1 at R = 4.

The anti-lag's normalizer also reads the new centre. Everything else is main's. `P311_SPREAD` sets spreadSigmas.

Columns: main = main's mask, 1.5, frame centre; s132 = balanced, 1.32, frame centre; c = balanced, fast-history centre;
r = c with the pull ramp. Each number is the worst of phases 0 to 4.

| Measure | main | s132 | c150 | c140 | c132 | r150 | r140 | r132 |
|---|---|---|---|---|---|---|---|---|
| Trail 0.1 (≤ 0.0015) | 0.0015 | 0.0013 | 0.0024 | 0.0022 | 0.0021 | 0.0024 | 0.0022 | 0.0021 |
| Door lag 0.2 (≤ 0.4068) | 0.399 | 0.385 | 0.604 | 0.601 | 0.597 | 0.606 | 0.603 | 0.599 |
| Still shards 0.1 | 4 | 4 | 14 | 19 | 22 | 19 | 22 | 20 |
| Still shards 0.2 | 2 | 15 | 29 | 28 | 37 | 42 | 38 | 41 |
| Walked shards 0.1 | 12 | 9 | 9 | 11 | 15 | 8 | 14 | 13 |
| Walked shards 0.2 | 18 | 27 | 19 | 24 | 25 | 21 | 23 | 25 |
| Walk edge 0.1 (px) | 4.71 | 4.65 | 5.06 | 5.02 | 4.98 | 5.06 | 5.01 | 4.97 |
| Still edge 0.1 (px) | 4.85 | 4.95 | 4.59 | 4.58 | 4.57 | 4.59 | 4.58 | 4.57 |
| Walk halo 0.1 | 211 | 206 | 217 | 217 | 217 | 217 | 217 | 217 |
| Still halo 0.1 | 198 | 198 | 195 | 195 | 195 | 195 | 195 | 195 |
| Walk halo 0.2 | 230 | 222 | 225 | 225 | 222 | 227 | 224 | 222 |
| Still halo 0.2 | 250 | 242 | 227 | 233 | 235 | 228 | 235 | 237 |
| Walk edge 0.2 (px) | 10.56 | 11.13 | 11.25 | 11.24 | 11.23 | 11.25 | 11.24 | 11.23 |
| Fringe mottle 0.1 | 0.153 | 0.152 | 0.179 | 0.176 | 0.173 | 0.176 | 0.174 | 0.170 |
| Fringe mottle 0.2 | 0.0393 | 0.0336 | 0.0411 | 0.0398 | 0.0388 | 0.0409 | 0.0396 | 0.0387 |
| Foot grain 0.2 | 0.022 | 0.0216 | 0.0089 | 0.0097 | 0.0105 | 0.0091 | 0.0100 | 0.0109 |
| Held lag 0.1 (≤ 1.00) | 0.68 | 0.56 | 1.52 | 1.50 | 1.48 | 1.51 | 1.48 | 1.46 |
| Held lag 0.2 (≤ 1.00) | 0.89 | 0.90 | 1.58 | 1.56 | 1.54 | 1.57 | 1.55 | 1.53 |

### Settle after the doorway dims

The level is the mean of the slow history over the floor pixels that reflect the doorway. The settle time is the number
of frames after the change until the level stays within 5 % (and 2 %) of the step to its new level. Each cell is the
worst of phases 0 to 4. bal15 = the balanced mask at 1.5 with the frame centre.

| Change | main | bal15 | c150 | c140 | c132 | r150 | r140 | r132 |
|---|---|---|---|---|---|---|---|---|
| 0.1, off | 4 / 9 | 4 / 9 | 12 / 18 | 11 / 18 | 11 / 17 | 12 / 18 | 11 / 18 | 11 / 17 |
| 0.1, × 0.5 | 7 / 15 | 7 / 13 | 16 / 28 | 15 / 27 | 15 / 26 | 16 / 28 | 15 / 27 | 15 / 27 |
| 0.1, × 0.8 | 16 / 28 | 15 / 24 | 25 / 42 | 24 / 40 | 24 / 39 | 25 / 41 | 24 / 40 | 24 / 39 |
| 0.2, off | 11 / 24 | 11 / 24 | 18 / 32 | 18 / 31 | 17 / 30 | 18 / 32 | 18 / 31 | 17 / 30 |
| 0.2, × 0.5 | 15 / 30 | 16 / 28 | 27 / 48 | 26 / 46 | 25 / 45 | 27 / 48 | 26 / 47 | 25 / 45 |
| 0.2, × 0.8 | 30 / 54 | 29 / 78 | 38 / 66 | 37 / 66 | 36 / 66 | 37 / 66 | 36 / 66 | 35 / 66 |

No width passes. The centred box settles 1.2 to 3 times slower, and it fails trails, door lag, held lag and the 0.1
walk edge. The pull ramp gains at most one frame, because the lag is in the fast history itself.

The centred box also makes the still shards at 0.2 worse. The fast history averages the pixel's own raw sample over
about 4 frames (`FastCap` 4), not the filtered sample. At a sparse sparkle pixel that average is about as skewed as the
9-tap filtered sample. A few-frame mean of the filtered sample would need its own history channel. It was not tested.

Main's settle times above are the bounds that a test of the dimming doorway would take if a clamp change ships: at
0.1, 4, 7 and 16 frames; at 0.2, 11, 15 and 30 frames, to 5 %.

## Files

- `centred-box.patch`: the research switches `P311_CENTRE` and `P311_SPREAD`, and the trace layout of layers 5 to 7. It
  applies to main 5948bfa00.
- `R311Trace.cs`: the trace harness, a partial class of `GlossyFloorRenderTests`. It needs `P300_PREROLL` and the
  research trees' `partial` declaration to compile, and it writes to `R311_OUT`.
