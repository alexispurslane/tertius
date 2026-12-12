# Issue #277: soft patches where the Earth's slowly turning light marks the deck's probes

After #270, the deck's glossy floor still showed soft patches of noise as the station turned. The probes' rays met the Earth, which turns 1.19 · 10⁻³ rad per frame as the deck sees it. That is just over `MovedAngle`, 10⁻³ rad per frame, so each such ray marked its cell as moved, and the floor's histories followed their noisy fresh light. This record gives the new rule that decides when a history follows, the measurements that chose it, and the approach that failed. All takes and timings ran on aleph (RX 9060 XT, RADV).

## The rule

A history must follow its fresh light when the light changes faster than the box can carry it. The box (THE BOX in `screen_probe_temporal.comp`) follows a change of the light within its noise. A slow change stays inside the box, and the long history of 48 frames keeps the light still. So the rule measures how fast the light changes, not how fast its source moves.

1. **Each probe ray gives its hit's change.** The change is the share of the hit's light that changes per frame. The hit's light moves by `d` over the larger of the ray's length and the probe's distance from the eye, in rad per frame. Light that moves by a cell's width, 0.443 rad, can change the cell's light whole. So the change is at most that angle over 0.443. A new instance or one whose mesh deforms changes its light whole, by 1.
2. **A ray marks its cell when the change over the long history reaches `FollowFrom`.** The change over the long history is 48 times the change per frame. `FollowFrom` is 0.3. Where the change reaches `FollowFull`, 0.6, the cell is also fast. Each probe keeps 5 words: the mask of its marked cells, the mask of its fast cells, and its band change, the fastest change of its marked cells that are not fast.
3. **Each pixel gets a follow weight per light.** The weight has two parts:
   - the moved share: the share of the probes around the pixel that mark the light, as in #270, divided by 0.5 and capped at 1,
   - the speed: the mean over the marking probes of the change of the cells that the light reads, over the long history, through a smoothstep from 0.3 to 0.6. A probe gives 0.6 where the light reads one of its fast cells, and its band change elsewhere.

   The follow weight is their product, from 0 to 1. The temporal filter blends the light by it, as it blended by the moved share before.

| Source | Change over the long history | Follow weight |
|---|---:|---|
| The Earth on the deck, 1.19 · 10⁻³ rad per frame | 0.13 | 0, no marks |
| A distant light at 2 times the deck's rate | 0.26 | 0, no marks |
| A distant light at 2.5 times the deck's rate | 0.32 | at most 0.013 |
| A distant light at 10 times the deck's rate | 1.3 | 1 |
| A block that slides at 2 m/s a few m from the eye | about 1 | 1 where enough probes see it |

So the Earth no longer marks the deck. The rule does not depend on the station's spin rate: the threshold comes from the cell's width and the long history's length. The tests turn a distant light at 2, 2.5 and 10 times the deck's rate and check both sides.

Any change at or past `FollowFull` follows in full, so a fast cell needs no value of its own. Only the band between 0.3 and 0.6 shares one value per probe. So a slow light keeps its own speed while something else moves fast in the same probe's view. A first draft kept one fastest change per probe for all its cells. Then a black block that swung behind the eye made the reflection of a light at 2.5 times the deck's rate follow in full, and the floor flickered at 0.093, against 0.032 with the fast mask.

## The deck

The deck take is `scripts/temporal-upscale-timing.json` at 1920 × 1080 and exposure −0.04. The pictures show the lower left quarter of the frame, the floor, with main d5d57e2e3 on the left and the fix on the right.

![Frame 60, main left, fix right](pictures/deck-floor-frame60-main-left-fix-right.jpg)

![Frame 100, main left, fix right](pictures/deck-floor-frame100-main-left-fix-right.jpg)

The videos play at game speed, main on the left and the fix on the right:

- `videos/deck-floor-main-left-fix-right.mp4`: the floor's quarter at full size.
- `videos/deck-main-left-fix-right.mp4`: the whole deck at half size.

Two measures of the floor's quarter, both over the means of its 15 × 15 pixel blocks, as a share of the floor's mean light:

- The mottle: the mean change over 4 frames.
- The flicker: the root mean square of each block's second difference from frame to frame, over √6, averaged over the blocks, as the tests measure it. A smooth change of the light drops out of the flicker but not of the mottle.

The spin-stopped take is main with the station's attitude spin set to 0 in a research copy, so the Earth and the sun stand still in the deck's view.

| Take | Mottle | Flicker |
|---|---:|---:|
| main d5d57e2e3 | 0.0131 | 0.00397 |
| main with no motion-apart marks at all | 0.0032 | 0.00069 |
| fix | 0.0032 | 0.00069 |
| spin stopped | 0.0010 | 0.00031 |
| screen probes off, spin on | 0.0015 | 0.00021 |
| screen probes off, spin stopped | 0.0002 | 0.00018 |

The fix gives the floor the mottle and flicker of a deck with no motion-apart marks, and it takes away 90% of main's flicker over the spin-stopped take's. With the probes off, the spin adds 0.0013 to the mottle, the true motion of the light, and almost nothing to the flicker.

The fix's flicker stays 2.2 times the spin-stopped take's. Flicker maps show where (spin stopped at the top, the fix in the middle, main at the bottom, white at 4 times the spin-stopped mean):

![Flicker maps of the floor's quarter: spin stopped, fix, main](pictures/deck-floor-flicker-maps-still-fix-main.jpg)

Main flickers over most of the floor, where the Earth marked the probes. The fix flickers in one region on the middle left, where the floor reflects a darker shape. A deck with no motion-apart marks flickers there the same, so the marks do not cause it. `videos/deck-floor-spin-stopped-left-fix-right.mp4` shows it, spin stopped on the left. Issue #279 follows it up.

The orbit cabin's ceiling (#219's 7-window boil at exposure −2.389354) boils at 0.502 on main and on the fix, with the same value in every window. The orbit's Earth changes by at most 0.03 over the long history, far under `FollowFrom`.

## The tests

`ProbeHistoryRenderTests` turns a glossy metal floor of roughness 0.38, its lamps and the eye past a glowing doorway 25 times as far and as large as before, about 200 m away. Every floor probe so sees the doorway's light move by the turn, as the deck's probes see the Earth's. Two measures:

- The flicker: the root mean square of each 16 × 16 block's second difference from frame to frame, over √6, summed over the blocks as a share of the floor's light. A smooth change drops out, and noise stays. The bound is 1.5 times the flicker of the same view with nothing turning, 0.0384.
- The lag: the angle by which the floor's light-weighted middle column lags the doorway's place, with the lamps off. The bound is 0.04 rad.

| Variant | Flicker at 2× | Lag at 2× | Flicker at 2.5× | Lag at 10× | Block lag |
|---|---:|---:|---:|---:|---:|
| main | 0.180 ✗ | 0.005 rad | | 0.016 rad | 0.46 frames |
| no motion-apart marks | 0.030 | 0.020 rad | | 0.128 rad ✗ | 11.7 frames ✗ |
| one number, share × speed, ramp 0.3 to 0.4 | 0.030 | 0.020 rad | | 0.016 rad | 0.90 frames ✗ |
| two parts, ramp 0.3 to 0.4 | 0.030 | 0.020 rad | 0.074 ✗ | 0.016 rad | 0.46 frames |
| two parts, yes or no at 0.3 | 0.030 | 0.020 rad | 0.161 ✗ | 0.016 rad | 0.46 frames |
| two parts, ramp 0.3 to 0.8 | 0.030 | 0.020 rad | 0.034 | 0.016 rad | 0.48 frames |
| **two parts, ramp 0.3 to 0.6 (the fix)** | **0.030** | **0.020 rad** | **0.032** | **0.016 rad** | **0.46 frames** |

At 2.5 times the deck's rate with the black block swinging behind the eye, the fix flickers at 0.032, and one fastest change per probe flickered at 0.093, against a bound of 0.058.

The block lag is `GlossyFloorRenderTests`' sliding block on the same floor, whose bound is 2 frames, and the held lock-in test's bound is 0.6 frames.

What the table shows:

- **The speed part keeps the slow light calm.** Main follows the light at 2 times the deck's rate and flickers at 4.7 times the still flicker. With no motion-apart marks, the floor cannot follow the light at 10 times the rate.
- **The share part keeps the block's edge following.** With one number, the share times the speed, few probes see the block at the edge of its reflection, so the product fell below the ramp. The block's reflection then lagged by 0.90 frames.
- **The ramp's width keeps a light near the threshold calm.** At a yes-or-no threshold, the probes' marks came and went from frame to frame, and the floor flickered at 4.2 times the still flicker. This is the deck's fault on main, moved to another rate.
- **The ramp's end can lie at 0.6.** The box lags by about 8.5 frames of the turn, so it holds the lag under 0.04 rad up to a change of about 0.5.

The full suite of the screen probes, the glossy floor, the walker trail and the reflected stars, 77 tests, passes. The glossy floor's grain stays 0.0070 and its mottle 0.0513, as on main.

## Two variants that did nothing

- **The contrast of the light around the cell.** A draft weighed each hit's change by the contrast of the last frame's light around its cell. It changed no test and not the deck. A test under a wide even glow showed why. The still floor flickered at 0.0013 there, against 0.0384 under the doorway, and the turning floor flickered the same with and without the contrast. An even light gives the probes little noise, so a history that follows it shows little. The rule leaves the contrast out.
- **A smaller marking threshold.** A draft marked every cell whose change over the long history reached 0.01 and let only the ramp decide. It gave the same tests and the same deck mottle, but the Earth still marked the deck, and the integration ran the marks' tests, which cost 0.22 ms on the deck in #270. The rule marks from `FollowFrom`.

## The approach that failed

Issue #277's first hypothesis weighed the expected change of the hit's light against the fresh light's noise. Its follow weight rose where the change over the long history passed the noise. It could not separate the light at 2 times the deck's rate from the light at 10 times. Where the light moves fast, the box caps the long history's error at its half width, about twice the noise of the moved blend. So the two lights give about the same ratio of error to noise. On the tests of that draft, the floor under the light at 2 times boiled at 0.13 against a bound of 0.105, and the block lagged by 3.65 frames.

## Mutants

| Mutant | Result |
|---|---|
| The speed's ramp replaced by 1 | killed by the 2.5× flicker, 0.161 |
| The marking threshold at a change of 2 | killed by the 10× lag and the block's lag |
| The probe's distance from the eye alone, not the larger of it and the ray's length | killed by the 2× flicker, 0.180 |
| One fastest change per probe for all its cells, in place of the fast mask | killed by the 2.5× flicker with the swinging block, 0.093 |
| The share part dropped | survives: the block lags 0.18 frames, less than with the share |

The share part keeps the edge of an object's reflection smooth from pixel to pixel. Without it, a pixel whose single marking probe sees a fast change would follow in full, and its neighbour, with none, not at all. #270 removed hard-edged tiles of that kind. No test here measures that edge, so the mutant survives.

## Cost

Interleaved A/B on the deck, 5 runs each, `tools/ab-timing/ab_run.sh`, GPU frame span without the capture pass:

| Tree | Median | Runs |
|---|---:|---|
| main d5d57e2e3 | 9.023 ms | 9.001, 9.023, 9.004, 9.055, 9.038 |
| fix | 8.940 ms | 8.992, 8.970, 8.936, 8.927, 8.940 |

The fix is 0.083 ms faster, and every run is faster. The integration takes 0.532 ms instead of 0.570 ms and the temporal filter 0.315 ms instead of 0.355 ms, because the Earth marks no cells and no pixel holds a weight. The rays take 2.161 ms instead of 2.153 ms.
