# Issue #270: probe tiles on the deck floor's reflection

Since #258, the deck's glossy floor showed hard-edged squares the size of a probe tile (16 × 16 render pixels) at frame 60, with no change applied. This record gives the bisect, the cause, the fix and its measurements. All takes ran on aleph (RX 9060 XT, RADV).

## Bisect

The deck take is `scripts/temporal-upscale-timing.json` at 1920 × 1080 and exposure −0.04. The pictures show the lower left quarter of frame 60, the floor.

![Frame 60: f286d0d1d (before #253), cc259704d (#253), 4b9ef6718 (#258)](pictures/deck-floor-frame60-f286d0d1d-cc259704d-4b9ef6718.jpg)

| Commit | What it holds | Squares |
|---|---|---|
| f286d0d1d | main before #253 | no |
| cc259704d | #253, the probes' reflection | no |
| 4b9ef6718 | #258, the per-pixel temporal filter and its moved marks | yes |

With the temporal filter told to ignore the moved marks, the squares went away. So the marks drew them.

## What marks the deck

A probe ray marks its cell when its light is new (#258, THE MOVED HITS in `screen_probe_trace.comp`):

- the hit instance is new or its mesh deforms (`RayMoved`), or
- the hit moved apart from the probe's own surface faster than `MovedAngle` = 10⁻³ rad per frame, as the eye sees it.

![Frame 60: main, the RayMoved test alone, the motion-apart test alone](pictures/deck-floor-frame60-main-flagsonly-steponly.jpg)

With the `RayMoved` test alone (middle), the floor showed no squares. With the motion-apart test alone (right), it showed them. A log of each ray instance's step back during the deck film named two instances that moved apart from the deck:

| Instance | Motion per frame | Seen from the deck |
|---|---|---|
| The Earth, about 6.8 · 10⁶ m away | its points step back 8030 m | 1.19 · 10⁻³ rad per frame, over `MovedAngle` |
| The lift, 26 m to 28 m overhead | 0.02 m upward | about 7 · 10⁻⁴ to 10⁻³ rad per frame, at the bar |

The station spins, so the deck sees the Earth turn at the spin rate. That is 1.19 · 10⁻³ rad per frame, four times the 3 · 10⁻⁴ that the orbit cabin sees. Every probe ray that leaves through the deck's opening and meets the Earth marks its cell, in every frame.

## The cause

Two parts of the integration (`screen_probe_integrate.comp`) followed the tiles' edges:

1. **The moved mark.** Main marked a whole light when any probe of the 5 × 5 tiles around the pixel's tile held a marked cell that the light reads. Every pixel of a tile read the same 25 probes, so every pixel of a tile took the same mark. A marked light holds at most 2 frames of history and shows the fresh light's noise. A tile beside it shows its 48-frame history. So the edge between them was a tile's edge.
2. **The probes' tent.** A pixel gathers the probes of the 3 × 3 tiles around its tile, each by a tent of 24 pixels around the probe's pixel. The jitter can put a probe 2 tiles away 17 pixels from the pixel's middle. There the tent still gives it 0.29 of the weight of a probe on the pixel. The pixel lost that probe at the next tile's edge. This seam is older than #258, but the long history hid most of it.

The new test `ProbeHistoryRenderTests.AMovedLightDrawsNoProbeTilesOnTheFloor` measures both. A glowing block swings above the eye's view, where a glossy floor's mirror directions meet it. The test compares the floor's mean change between neighbouring pixels across the tiles' edges with the same change inside the tiles, over 60 frames. A light that follows no tile gives about 1, and the bound is 1.05.

| Code | Matte floor | Metal floor, roughness 0.38 |
|---|---:|---:|
| main 4b9ef6718 | 3.54 | 4.03 |
| main, temporal filter without marks | 3.54 | 2.69 |
| continuous tent of 24 px over 5 × 5 tiles, old mark | 0.97 | 2.38 |
| the fix | 0.86 | 0.98 |

## The fix

1. **The tent is one tile wide (16 pixels).** A probe 2 tiles away then lies at least 17 pixels away, outside the tent, so the 3 × 3 tiles hold every probe that reaches the pixel. A probe's weight falls to 0 before the pixel's tiles let it go. A tent of 24 pixels over the 5 × 5 tiles was continuous too. But it cost 0.11 ms more on the deck, and it mottled the walked floor more (0.059 against 0.051).
2. **Each light has a moved share.** A probe marks a light where its mask holds a cell that marks the light. The share is the weight of the marking probes over the weight of all probes of the 5 × 5 tiles. Each probe weighs a tent of 32 pixels around its pixel times its place, the Gaussian of its distance from the pixel's plane. The 5 × 5 tiles hold a tent of 32 pixels whole. It reaches as far as the spatial filter's 2 passes carry a probe's cells. So the share changes smoothly from pixel to pixel.
3. **The temporal filter mixes by the share.** A light whose share is `MovedFull` = 0.5 or more takes the moved blend (2 frames, no box). A light whose share is 0 takes the long blend with its box. Between them, the filter mixes the two blends by the share over `MovedFull`, the light's weight. Each frame, a light follows by the largest weight of its last 4 frames, as #258's mark held on its frame and the 3 after it. The record keeps the least weight of each of the next 3 frames, 5 bits each (THE HOLD in `screen_probe_temporal.comp`).
4. **The shares ride in the lowest 8 bits** of the irradiance's red and green words, in place of #258's sign bits. The light keeps 15 bits of mantissa, and the per-pixel record stays 16 bytes.
5. **The pixel finds its marking cells once.** It joins the masks of its 25 probes and finds which of those cells mark each light. Then each probe takes two bit tests. With the direction tests per probe, the integration took 0.22 ms more on the deck.

### The choice of MovedFull

At the edge of an object's reflection, only some of the probes see the object. So a light that follows in full only at a share of 1 lags. A lower `MovedFull` narrows the band where a light passes from its long history to its fresh light, and the fresh light's noise shows there.

![Frame 60 with MovedFull 1, 0.5 and 0.25, with the earlier 24-pixel tent](pictures/deck-floor-frame60-full-share-1-0.5-0.25.jpg)

| MovedFull | Lag of a sliding block's reflection, roughness 0.38 | Lag under FSR | Third frame of a new block's reflection | Deck at frame 60 |
|---:|---:|---:|---:|---|
| 1 | 0.88 frames | 1.17 frames | 0.534 | cleanest |
| 0.5 (chosen) | 0.53 frames | 0.78 frames | 0.645 | faint soft patches |
| 0.25 | 0.39 frames | 0.62 frames | 0.688 | soft patches |
| main's whole-tile mark | 0.15 frames | 0.40 frames | 0.718 | tile squares |

The bounds of `GlossyFloorRenderTests` are 2 frames of lag and a third frame of at least 0.5. These takes held a light's largest share in one slot with its age, before the review's fix of the hold (below).

### The hold

The review found that the first hold was not the largest share of the last 4 frames. It kept one share and its age, so a smaller share that came after a larger one was lost, and an object's trailing edge fell back to its long history up to 3 frames early. Its tie of two equal shares also compared two dequantizations of one byte. The record now keeps the least weight of each of the next 3 frames, so each frame follows by the exact largest weight of its last 4 frames. The sliding block's lag fell from 0.53 to 0.46 frames, and from 0.78 to 0.74 under FSR.

#272 then packed each pixel's counts record into 16 bytes, with 12 free bits, and the holds of the two lights fill 30. So each pixel keeps its holds in a word of a holds buffer. A bit of the counts record says whether the holds hold any weight, and the filter reads and writes the holds word only where it does. Deck timing at 2/3 scale on aleph, against main 95d8a4937, 5 runs each:

| Filter variant | Temporal filter step | Over main's 0.317 ms |
|---|---:|---:|
| Holds read at 4 taps and written at every pixel | 0.371 ms | +0.053 ms |
| Holds behind the held bit, 4 taps (the fix) | 0.352 ms | +0.035 ms |
| Holds behind the held bit, only the tap of the largest weight | 0.354 ms | +0.037 ms |
| No holds | 0.322 ms | +0.005 ms |

A read at fewer taps saves nothing. So the rest of the cost probably comes from the second blend that `followed` runs in the frames that the hold keeps following, and not from the reads. Without the holds, the sliding block's lag at roughness 0.38 rose from 0.46 to 0.74 frames, but only the bound of a new block's light at its third frame failed, by 0.011. `AHeldReflectionLetsGoOfTheMovingBlocksOldPlacesWithinItsHold` now bounds that lag at 0.6 frames.

## Results

![Frame 60, main left, fix right](pictures/deck-floor-frame60-main-left-fix-right.jpg)

![Frame 100, main left, fix right](pictures/deck-floor-frame100-main-left-fix-right.jpg)

Videos, at game speed, main left and fix right:

- `videos/deck-floor-main-left-fix-right.mp4`: the floor's quarter at full size.
- `videos/deck-main-left-fix-right.mp4`: the whole deck at half size.

The floor shows no edge that follows the probe grid. Where the Earth's light marks the probes, the floor shows the fresh light's noise as faint soft patches with no edge.

| Measure | main 4b9ef6718 | fix |
|---|---:|---:|
| Edge-to-inside ratio, matte / metal 0.38 | 3.54 / 4.03 | 0.86 / 0.98 |
| Deck GPU frame span, mean of 5 runs | 9.303 ms | 9.377 ms |
| Integration step on the deck | 0.499 ms | 0.567 ms |
| Boarding floor's grain at roughness 0.38 (`GlossyFloorRenderTests`) | 0.0075 | 0.0070 |
| Walked floor's mottle at roughness 0.38 | 0.059 | 0.051 |
| Sliding block's lag, roughness 0.38 / under FSR | 0.15 / 0.40 frames | 0.46 / 0.74 frames |
| Still floors' boil (`ProbeHistoryRenderTests`), matte / metal 0.6 | 0.036 / 0.034 | 0.036 / 0.027 |
| Doorway going dark, matte / metal 0.6 | 17 / 16 frames | 17 / 16 frames |
| Orbit ceiling's 7-window boil, own exposure | 0.479 (standard error 0.019) | 0.484 (0.012) |
| Orbit ceiling's reflection alone (research view 4) | 2.682 (0.081) | 2.719 (0.195) |

All 73 GPU tests of `ProbeLevelRenderTests`, `ScreenProbeRenderTests`, `EnvironmentLightingTests+ReflectedStars`, `WalkerTrailRenderTests`, `ProbeHistoryRenderTests` and `GlossyFloorRenderTests` pass.

## The ceiling's reflection (#219)

The ceiling's reflection is the same reflection as the deck floor's. So the orders asked if the fix lowers its boil of 2.68. It does not. The take is #219's 1200-frame orbit ceiling (`docs/research/issue-243/scripts/rect-lamps-long.json`) at its own exposure, with the Earth's light on. The measure is the 7-window boil of `boil_windows.py` on the crop 1200:300:360:0. Both differences lie inside the standard errors.

The orbit cabin sees the Earth turn at most 3 · 10⁻⁴ rad per frame, under `MovedAngle`. So no ray of the ceiling's probes marks a cell, and the moved share is 0 there, as the old mark was. The narrower tent changes which probes a pixel averages, not how much each probe's light changes from frame to frame. #219's boil comes from the long history's box, which cuts on the cache's slow drift (#219's README, "The map of the boil with #258's filter"). #219 resumes there.

## Open

- The Earth turns 1.19 · 10⁻³ rad per frame past the deck, just over `MovedAngle`. So the deck's floor shows its probes' fresh light where the Earth's light reaches it. A bar a little above the station's spin rate would keep that light with the box. This changes #258's design of the moved hits, so it is a question for a new issue, not for this fix.
