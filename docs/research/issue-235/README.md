# #235: star light inside a closed box

All measurements ran on aleph (RX 9060 XT, RADV) on 2026-12-12. "Main" is 5b8c739aa. "Fix" is the branch `issue-235-closed-box-star-leak` at 3db612e03.

## Cause

The cascades drew their casters with a slope-scaled depth bias of 2.5. That bias moves a caster back from the light by 2.5 times its depth change per texel. A face that the light grazes changes depth fast. The outer face of the box's +X wall, 10 cm thick, meets the star at a cosine of 0.28, so its depth changes by 3.4 texels of depth per texel. In the first cascade's texels of about 6 cm, the bias moved that face back by about 0.5 m. The star's light crosses the wall in 0.39 m. So the moved face lay behind receivers that touch the wall from inside: the inner face of the back wall and the floor along the wall's foot read as lit. The screen probes then gathered that direct light into the rest of the box.

## Change

In the cascades, the slope-scaled bias now goes only on faces that the light can fall on. The casters of a one-sided material take the bias in the vertex stage (`src/Tertius.Rendering/Shaders/shadow_caster.glsl`). A vertex whose normal faces the light moves away from it by `ShadowBias.SlopeBias` times the depth change per texel of a plane with that normal. A vertex whose normal faces away keeps its depth. The map keeps the nearer of a closed caster's near face, moved back, and its far face, unmoved. So the bias can never move a caster past its own far side.

The casters of a two-sided material keep the rasterizer's slope-scaled bias on both faces, because the light falls on both. The tiles of the local lights still give the bias to every face. The normal offset stays at main's 1 texel, so a lookup does not move and the edges of the shadows stay where main puts them.

The vertex stage takes the depth change along the plane's steepest slope. That is up to √2 times the rasterizer's largest change along a texel axis. It caps the slope at a cosine of 0.05, about 3° from grazing, so that a vertex of a smooth mesh at the light's terminator does not move to the far side of the map.

## Rejected designs

| Design | Closed box | Why it was rejected |
|---|---|---|
| No slope-scaled bias in the cascades, and a normal offset of 3 texels times sin(angle to the light) | Dark | It moves each lookup on the ground about 3 texels across the map under a low sun, so shadows shortened. Under a sun 12° up, the shadow's edge stepped by 0.573 m at the first cascade seam, against a bound of 0.216 m, and by 16 m at the third. |
| Draw each one-sided caster twice: culled to the faces toward the light with the rasterizer's bias, then culled to the faces away without it | Dark | The deck's shadow maps pass rose from 0.610 to 0.997 ms. |
| One draw, with a fragment stage that writes the biased depth of the faces toward the light (`depth_less`) | Dark | The deck's shadow maps pass rose from 0.608 to 0.959 ms. |

Both rejected ways to split the faces leave the rasterizer's depth-only path. The fragment stage's cost came from cascades 0 and 1 alone: with it in those two cascades only, the pass still rose from 0.612 to 0.958 ms.

## Tests

| Test | Main | Fix |
|---|---|---|
| `TheStarLightsNoPixelInsideAClosedBox`: lit pixels inside the box, probes off, no ambient light | 11 | 0 |
| `TheInsideOfAClosedBoxOnALitFloorStaysDark`: mean light inside the albedo-1 box after 240 frames, closed forms' value 0.0773 | 0.0590 | 0 |

`ShadowTests.TheEdgeOfAShadowDoesNotStepWhereTwoCascadesMeet` now runs under suns 30°, 20° and 12° up. The wall's height follows the sun, so the true edge stays at x = −21.713 m. The steps at seams 0, 1 and 2 equal main's under every sun:

| Sun | Seam 0 | Seam 1 | Seam 2 |
|---|---|---|---|
| Bound | 0.216 m | 0.514 m | 2.81 m |
| 30° | 0.051 m | 0.145 m | 2.564 m |
| 20° | 0.032 m | 0.048 m | 1.049 m |
| 12° | 0.038 m | 0.130 m | 0.816 m |

The whole Rendering suite in Checked passes on the fix: 4165 tests, 4154 passed, 0 failed, 11 skipped.

## Reference images

One reference image changes. In `model-parts.png`, 29 pixels change by more than 10 of 255 levels, along the top and right edges of the red box.

![The red box in model-parts.png: main left, fix right](pictures/model-parts-box-zoom-main-left-fix-right.png)

## The orbit cabin

`scripts/orbit_sun_views.py` writes a script that runs the orbit scene to the time when the sun stands in the cabin's end window (12 × 20,793 ticks). It then films 12 level and 12 downward views, 30° apart, 20 frames each, under the auto exposure. The table compares the last frame of each view, main against fix.

| Views | Mean absolute difference, share of full scale | Pixels that change by more than 4%, of 921,600 |
|---|---|---|
| 12 level views | 0.0017 to 0.0028 | 10 to 1,524 |
| 12 downward views | 0.0012 to 0.0026 | 6 to 296 |

The screen probes' noise makes most of the changes. Where a change has a shape, it is usually a patch of blue light on the floor along a wall's foot, which grows dimmer on the fix. In 8 of the 12 level views, more pixels grow darker than brighter by more than 10 levels. In view 7, the end wall grows a little brighter.

![The orbit cabin, view 1: main left, fix right](pictures/orbit-cabin-main-left-fix-right.jpg)

The patch under the large side window shows the three designs. From left to right: main, the fix, and the rejected normal offset of 3 texels.

![The foot of the wall under the large side window: main, fix and the rejected offset](pictures/orbit-wall-foot-main-fix-offset.png)

The face split with the rasterizer's bias, drawn twice, left all 12 level views identical to main's. So none of this patch's light comes through a wall's far side, which the #235 leak needs. The hull's walls are 0.5 m thick and one-sided. The patch is probably sunlight that grazes the side window's blue glass. The fix probably dims it because the vertex stage takes the depth change along the steepest slope. That gives a larger bias than the rasterizer's to a face whose slope runs at an angle to the texel grid. This report does not settle the patch's cause.

## The deck

The deck film of `scripts/temporal-upscale-timing.json` at 1920 × 1080 differs from main's by a mean of 0.22 levels of 255, with a 99th percentile of 2 levels, over frames 20 to 119.

![The deck, frame 100: main left, fix right](pictures/deck-frame100-main-left-fix-right.jpg)

## Cost

The deck A/B ran 8 interleaved runs of each tree through `tools/ab-timing/ab_run.sh` at 1920 × 1080. The GPU frame span without the capture pass was 8.568 ms on the fix and 8.592 ms on main, −0.024 ms. The runs overlap, so the change is within the noise (`ab-report.txt`). The shadow maps pass is not among the passes that moved. The memory clock behaved the same in both: in every run, 3 or 4 of its samples every 0.5 s stood at 1258 MHz and the rest at 96 MHz (`ab-clocks.txt`).
