# #235: star light inside a closed box

All measurements ran on aleph (RX 9060 XT, RADV) on 2026-12-12. "Main" is 5b8c739aa. "Fix" is the branch `issue-235-closed-box-star-leak`.

## Cause

The cascades drew their casters with a slope-scaled depth bias of 2.5. That bias moves a caster back from the light by 2.5 times its depth change per texel. A face that the light grazes changes depth fast. The outer face of the box's +X wall, 10 cm thick, meets the star at a cosine of 0.28, so its depth changes by 3.4 texels of depth per texel. In the first cascade's texels of about 6 cm, the bias moved that face back by about 0.5 m. The star's light crosses the wall in 0.39 m. So the moved face lay behind receivers that touch the wall from inside: the inner face of the back wall and the floor along the wall's foot read as lit. The screen probes then gathered that direct light into the rest of the box.

## Change

The cascades take no slope-scaled bias. Their lookup moves along the geometric normal by 3 texels times sin(angle to the light), `ShadowBias.CascadeNormalOffsetTexels`. A lookup h above its receiver's plane clears the plane's taps d texels away when h ≥ d sin(angle to the light). So the offset covers the receiver's own slope out to 3 texels from the lookup. The filter reaches 2.5 texels along a texel axis and 3.54 texels to a corner tap.

| Cascade normal offset | Result |
|---|---|
| 2.5 texels | Acne on lit ground under a sun whose slope runs at 45° to the texel grid (`LitGroundHasNoAcne`) |
| 3 texels | Every Rendering test passes, except the two reference images below |
| 3.54 texels | The shadow's edge steps by 0.241 m where the first two cascades meet, against a bound of 0.216 m (`TheEdgeOfAShadowDoesNotStepWhereTwoCascadesMeet`) |

The tiles keep their slope-scaled bias of 2.5 and their offset of 1 texel. With no slope-scaled bias and an offset of 3 texels, `ALitFloorUnderASpotLightHasNoAcne` (4 cases) and `AShadowMeetsTheBaseOfAThinCasterOnTheFloor` failed. The cascades' margin grows from 4 to 6 texels, so each cascade texel is about 0.6% larger. The tiles' margin stays 4 texels.

## Tests

| Test | Main | Fix |
|---|---|---|
| `TheStarLightsNoPixelInsideAClosedBox`: lit pixels inside the box, probes off, no ambient light | 11 | 0 |
| `TheInsideOfAClosedBoxOnALitFloorStaysDark`: mean light inside the albedo-1 box after 240 frames, closed forms' value 0.0773 | 0.0590 | 0 |

The whole Rendering suite in Checked passes on the fix: 4152 passed, 0 failed, 11 skipped.

## Reference images

Two reference images change, and both get cleaner. The steep front faces of the roof in `puffs-lit.png` and of the red box in `model-parts.png` lose their short acne dashes. The box's floor shadow outline moves by about one pixel, because the cascades' texels grew.

![The roof's front face in puffs-lit.png: main on top, fix below](pictures/puffs-lit-roof-zoom-main-top-fix-bottom.png)

![The red box in model-parts.png: main left, fix right](pictures/model-parts-box-zoom-main-left-fix-right.png)

## The orbit cabin

`scripts/orbit_sun_views.py` writes a script that runs the orbit scene to the time when the sun stands in the cabin's end window (12 × 20,793 ticks). It then films 12 level and 12 downward views, 30° apart, 20 frames each, under the auto exposure. The table compares the last frame of each view, main against fix.

| Views | Mean absolute difference, share of full scale | Pixels that change by more than 4%, of 921,600 |
|---|---|---|
| 12 level views | 0.0018 to 0.0036 | 1 to 111 |
| 12 downward views | 0.0013 to 0.0028 | 0 to 69 |

Most pixels match. The view that changes most shows the #235 leak in the cabin. On main, a blue patch of light lies on the floor at the foot of the wall under the large side window. The fix removes it. The sunlit sliver on the end window's left jamb stays, a little smoother. The jamb faces the sun, so that light is real.

![The orbit cabin, view 1: main left, fix right](pictures/orbit-cabin-main-left-fix-right.jpg)

![The foot of the wall under the large side window: main left, fix right](pictures/orbit-wall-foot-zoom-main-left-fix-right.png)

![The end window's left jamb: main left, fix right](pictures/orbit-end-jamb-zoom-main-left-fix-right.png)

## The deck

The deck film of `scripts/temporal-upscale-timing.json` at 1920 × 1080 differs from main's by a mean of 0.24 levels of 255, with a 99th percentile of 2 levels, over frames 20 to 119.

![The deck, frame 100: main left, fix right](pictures/deck-frame100-main-left-fix-right.jpg)

## Cost

The deck A/B ran 8 interleaved runs of each tree through `tools/ab-timing/ab_run.sh` at 1920 × 1080. The GPU frame span without the capture pass was 8.569 ms on the fix and 8.585 ms on main, −0.016 ms. The runs overlap, so the change is within the noise (`ab-report.txt`). The memory clock behaved the same in both: in every run, 3 or 4 of its samples every 0.5 s stood at 1258 MHz and the rest at 96 MHz (`ab-clocks.txt`).
