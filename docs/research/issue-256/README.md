# Issue #256: one reflection model, hardware rays only

Before #256, the screen tracer had two reflection models. With the probes on, its rays traced the ray scene with
hardware ray queries (issue #247). With the probes off, the rays marched the screen through the depth pyramid, and a
ray that missed read the environment map of its pixel. PR #256 removed the march. Every reflection ray now traces the
ray scene, with the probes on or off. ARCHITECTURE.md, "Screen probes" and "The screen tracer", describes the model.

All measurements are on aleph (RX 9060 XT, RADV), at the headless demo's default render scale of 2/3.

## Default images

The default settings run the probes, so they already used the hardware rays. Each scene ran three times: main
`53fcace31` twice (main-a, main-b) and the branch at `ea6043f2e` once, 120 frames each. An earlier run against main
`24ac4fbe9`, before the review's fix and the merge, gave the same counts.

| Scene | Frames identical, main-a to main-b | Frames identical, main-a to branch |
|---|---|---|
| Deck | 120 of 120 | 120 of 120 |
| Orbit cabin | 120 of 120 | 120 of 120 |
| Exit cabin | 120 of 120 | 120 of 120 |

## The probes-off switch

| File | What it shows |
|---|---|
| `media/probes-off-deck.mp4` | The deck walk with the probes off, main (screen march) on the left and the branch (hardware rays) on the right, at game speed |
| `media/probes-off-deck-shuttle.mp4` | The same film, cropped to the shuttle's underside |
| `media/probes-off-deck-frame300.png` | Frame 300 of the film, main on the left and the branch on the right |
| `media/shuttle-underside-frame300.png` | Frame 300, cropped to the shuttle's underside |

The film shows main `53fcace31` and the branch at `ea6043f2e`. Each side has its own settled auto exposure, −3.27 to
−3.10 stops on both.

The one visible change is under the shuttle. There, main's march left the screen, missed, and read the bright
environment map. The hardware ray meets the deck that the hull faces, and that deck is in the shuttle's shadow, so
the underside is darker. The rest of the deck matches, because its floor is rough and the tracer skips rough pixels.

The review of PR #339 found that with the probes off, the batch left out the lights near the eye that light a hit off
the screen. The batch now keeps a light whose reach comes within 9.5 m of the eye whenever rays trace the ray scene,
under the probes or the tracer (`ScreenTraceRenderTests.ALampBehindTheCameraStaysInTheFrameWheneverRaysLeaveTheScreen`).
The film comes from the branch after that fix.

With the probes off, a lit hit gets direct light and glow, but no bounce light: the probes' cache address is 0, so
`cachedIrradiance` returns zero. Two render tests in `ScreenProbeRenderTests` prove the hardware rays with the probes
off:

- `AMirrorPointWhoseRayLeavesTheScreenShowsTheGlowingPanelThatItsRayMeets(screenProbes: false)`
- `UnderAnOpenSkyAMirrorFloorWhoseRaysLeaveTheScreenReflectsTheSameSkyWithAndWithoutTheProbes`

## Frame time

The cost was timed with `tools/ab-timing`, interleaved runs of main and the branch under the exclusive GPU lock,
1920 × 1080 output at 2/3 render scale, 120 frames per run. The numbers are the medians of each run's median GPU frame
span without the capture pass. The reports are in `timing/`.

| Scene | main | Runs | main, ms | Branch, ms | Change |
|---|---|---|---|---|---|
| Deck | `53fcace31` | 5 per tree | 8.743 | 8.660 | −0.083 ms (−1.0 %), every run differs |
| Deck | `24ac4fbe9` | 8 per tree | 8.777 | 8.680 | −0.098 ms (−1.1 %), within the noise |
| Exit cabin | `24ac4fbe9` | 8 per tree | 9.906 | 9.866 | −0.040 ms (−0.4 %), within the noise |
| Orbit cabin | `24ac4fbe9` | 8 per tree | 8.785 | 8.693 | −0.092 ms (−1.0 %), within the noise |

The passes that changed:

| Pass | Deck, main `53fcace31` | Deck, branch |
|---|---|---|
| depth pyramid | 0.111 ms | gone |
| pixel slabs | none | 0.045 ms |

On every scene the depth pyramid took 0.109 to 0.118 ms, and the pixel slabs take 0.044 to 0.048 ms, so the removal
frees about 0.065 ms of pass time. The rest of the frame changes by less than the noise. The composite took either
0.162 ms or 0.181 ms per run in both trees, and its shaders did not change, so its +0.018 ms on the deck is the GPU's
state, not the branch. The last line of each report gives the per-pass changes.

## What went

The code commit removes 4504 lines and adds 682 in `src`, `tests` and `tools`:

| Folder | Added | Removed |
|---|---|---|
| `src` | 445 | 2033 |
| `tests` | 237 | 2401 |
| `tools` | 0 | 70 |

- The march: `screen_walk.glsl`, `screen_ray.glsl` and `ScreenRay.cs`. The tracer's two ray shaders,
  `screen_trace_own_rays.comp` and `screen_trace_block_rays.comp`, now always trace the ray scene, so their `_hardware`
  copies are gone.
- The depth pyramid: its four shaders and their include, `PyramidImages`, `PyramidBuild` and `PyramidTail`. Contact
  occlusion was the pyramid's only other reader, and it read only the finest level. One dispatch of `pixel_slab.comp`
  now writes that level to one RG32F image, `RenderTargets.Slabs`. The timing name "depth pyramid" became "pixel slabs".
- The switches: `RendererOptions.HardwareReflections` and the march's settings in `ScreenTraceSetting`, which keeps
  only `MaxRoughness`.
- `tools/sol-walk`, which measured the march's buffer reads.
- The walk tests and their probe shaders, and the pyramid's level tests.

Two tests specified the march's miss fallback to a map, and the branch removes them:
`EnvironmentMapsPerFrameTests.TheReflectionsFallBackToTheMapOfTheirPixel` and
`EnvironmentBoxRenderTests.ABoxLookupDoesNotRecordItsProxyDistanceAsAScreenHit`. A hardware ray meets the real
geometry, so no screen miss reads a map.

The hair card code lost its last reader with the march. Issue #335 decides whether it goes.

## Scripts

| File | What it runs |
|---|---|
| `scripts/deck.json`, `scripts/orbit-cabin.json`, `scripts/exit-cabin.json` | The default stills and the A/B timing of each scene |
| `scripts/deck-walk.json` | The probes-off deck film |
