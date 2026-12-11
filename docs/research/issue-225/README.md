# The screen probes by default (#225)

Since #225 the renderer runs the screen probes of #223 unless `TERTIUS_SCREEN_PROBES=0` turns them off. These stills check that a default run gives the probe side of #223's pictures. All are Release builds on aleph (RX 9060 XT, RADV) at 1920 × 1080, headless, with a frozen world.

| Still | Left | Right |
|---|---|---|
| `exit-cabin-against-223.jpg` | #223's probe side of `stills/exit-cabin-cockpit-floor.jpg`, at −0.016 stops | This branch at default settings, at −0.016 stops |
| `deck-against-223.jpg` | #223's probe side of `videos/deck-walk.mp4`, frame 0, at its settled −3.28 stops | This branch at default settings, from `deck-camera` after 399 ticks, at its settled −3.30 stops |

- The exit cabin: the light is the same on both sides. The back room and the floor left of the rail are as dark as #223's probe side. The person walks, so they stand at another place at this still's tick (200 after `LeaveShip`).
- The deck: the two cameras stand at different places, so the views differ. The floor, the booth and the shuttle take the same light, and the settled exposures differ by 0.02 stops.
- A default still and a still with `TERTIUS_SCREEN_PROBES=1` are the same PNG, byte for byte, in both scenes.
- With `TERTIUS_SCREEN_PROBES=0` the exit cabin shows the light volume's picture again: the white back room of #223's main side, at a settled −0.005 stops.

The scripts: `demo-exit`, `cabin-camera`, the event `LeaveShip` to `person`, then 200 ticks and a capture for the cabin, or 399 ticks, `deck-camera` and a capture for the deck. Run them with `Tertius.Demo --script <file> --headless --out <folder>`, and add `--exposure -0.016` for the fixed exposure.

## The probes' misses and the six slice tests that stay red (#229)

Since #229 a probe ray that leaves the ray scene reads the distant environment: the sky, plus the hemisphere ambient light by the ray's side of the up of the probe's own instance. The hemisphere is in the frame block only without the map. The map holds the ray scene's surfaces and, where none lies, the sky, so the sky is its only distant part, and a miss already read it. A frame that resets every history, such as a camera cut, now clears the probes' buffers as the first frame does. Before, the cells of the view before the cut steered the rays of the frame after it, and the bright view of `dark-and-bright` metered 0.107 stops brighter after a cut than at the start of its own run (−2.393 against −2.286). After the clear, both meter −2.286 stops.

This fixes 3 of the 9 Host tests that the probes failed: the two `lit-box` captures and the exposure after a cut, all lit by the hemisphere alone. The other 6 do not depend on the miss.

`airlock-and-crate-before-after.jpg`: the airlock's `hull` capture (top) and the throw's `aim` capture (bottom), before #229's change (left) and after it (right), at default settings. The orbit scenes use the map, so a miss reads the same sky as before. The crate's capture is the same PNG byte for byte.

| Test | Pixel | Light volume | Probes, before | Probes, after |
|---|---|---|---|---|
| Airlock: the chamber floor | (640, 495) of `hull` | (2, 7, 15) | (0, 0, 0) | (0, 0, 0) |
| Throw: the crate's top | (930, 580) of `aim` | (7, 41, 79) | (0, 0, 0) | (0, 0, 0) |

Both surfaces face up. The ship's +Y points away from Earth, and Earth's limb is 19.8 degrees below the level, so no up-facing surface sees Earth. They take Earth's light only after two bounces, from the hatch frame or the hull, which do take it. The probes give one bounce, so these two tests wait for #227.

`walk-volume-against-probes.jpg`: the walk's `cabin` capture (top) and `turned` capture (bottom), with the light volume (left) and the probes (right).

| Test | What it reads | Light volume | Probes | Diagnosis |
|---|---|---|---|---|
| `FromInsideTheCabinThePersonSeesALampLitFloorAndTheNoseWallAhead` | floor (640, 650), r > 90 | (136, 129, 119) at 4.21 stops | (31, 28, 24) at 1.59 stops | The roof takes Earth's light through the side windows and is now the brightest large area, so the auto exposure falls 2.62 stops. The floor's red over blue is 1.29, warmer than the volume's 1.14. |
| `TheEnclosedDeckStaysLampLitAcrossTheLocalLightGrids` | red − blue > 10 at four floor points | 16 to 17 | 5 to 6 | The same 2.62-stop fall. The ratio of red to blue is 1.24 to 1.32, warmer than the volume's 1.15 to 1.16. |
| `AfterTheQuarterTurnThePortWallFillsTheView` | wall (300, 100), r > 80 | (100, 94, 86) at 4.54 stops | (77, 72, 65) at 4.39 stops | The exposures are within 0.15 stops. The wall takes about 60 % of the volume's light: one bounce from the probes against the volume's many. More bounces are #227. |
| `TheCeilingPanelsSendNoLightToTheRoofAroundThem` | roof beside a panel (540, 40) against (300, 100), Δr ≤ 4 | (100, 94, 86) against (99, 92, 85) | (190, 215, 245) against (85, 105, 150) | No glow leaks from a panel's edge: the roof next to each panel is as blue as the rest, with no warm ring. The roof's light is Earth's, blue, in blotches about 1 m across. The sun stands straight above the ship, so Earth below is lit. From the middle of the roof (y = 3.5 m), the side windows (y = −2.45 m to −1.25 m, x = ±9.5 m) lie 26.6 to 32 degrees down, below the 19.8-degree limb. From near a side wall, the far wall's windows lie 15.2 to 18.8 degrees down, so they show black space. This is why the middle of the roof is bright and its sides are dark. The blotches are the noise of 64 rays per probe against windows that fill a small share of the view. |

All four walk tests assume that "the hull keeps its light out: the lamps light the cabin". The probes show that Earth's light enters through the side windows. The light volume never carried it.

The orchestrator decided on 2026-12-11 that the Earth's light in the cabin is wanted (#219), so three of these tests now measure their intent in a way that the auto exposure's 2.6-stop fall does not break:

- The cabin floor test reads the floor's red over its blue, at least 1.1, and the nose wall's red, above 40. The tone curve lowers red over blue as the image brightens, so both renderers were rendered at the two settled exposures, fixed: at 1.59 stops the floor and deck points read 1.22 to 1.30 under the light volume and 1.28 to 1.32 under the probes, and at 4.21 stops 1.14 to 1.16 and 1.15 to 1.17. The bound lies below all of them. The upper part of the nose wall sees the sunlit Earth through the two nearest side windows, 20 to 28 degrees down, so the wall is no longer lamp-colored.
- The deck test reads red over blue, at least 1.1, at its four points.
- The ceiling panel test moved to `ScreenProbeRenderTests.ACeilingPanelThatHoldsItsLightSendsNoGlowToTheRoofBesideIt`, without the Earth. In the cabin's picture, the Earth's light holds white clouds and blue sea, so red minus blue across the roof spans −151 to +3. A leak made on purpose (the probes' hits counting the glow of an entity that holds a light) raised red beside the panel by only 6 to 37. The Rendering test reads the roof in HDR: 0 beside the panel and 0 away from it, and with the same leak 0.493 against 0.014, 360 times its bound.

The port wall test, the airlock floor and the crate top wait for #227's second bounce.

The eye's ray that finds each probe's instance costs 0.031 ms in the probes' `rays` step (0.387 to 0.418 ms, median of 5 interleaved runs each, `ab_run.sh` on aleph at 1920 × 1080 and 2/3 scale, the walk script). The frame moved 0.023 ms (4.500 to 4.523 ms), within the runs' overlap.
